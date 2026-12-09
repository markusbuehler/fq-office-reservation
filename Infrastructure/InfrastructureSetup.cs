using Azure.Communication.Email;
using Azure.Identity;
using FqOfficeReservation.Application;
using FqOfficeReservation.Web;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace FqOfficeReservation.Infrastructure;

/// <summary>Configuration section "AzureAd" (Entra ID app registration).</summary>
public sealed class EntraOptions
{
    public const string Section = "AzureAd";
    public string Instance { get; set; } = "https://login.microsoftonline.com/";
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public string CallbackPath { get; set; } = "/signin-oidc";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>Everything that needs NuGet packages: database, Entra ID sign-in, e-mail delivery.</summary>
public static class InfrastructureSetup
{
    private static bool UseInMemory(IConfiguration config) =>
        string.Equals(config["Storage:Provider"], "InMemory", StringComparison.OrdinalIgnoreCase);

    public static WebApplicationBuilder AddInfrastructure(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var config = builder.Configuration;
        var isDev = builder.Environment.IsDevelopment();

        // ---- Storage ----
        if (UseInMemory(config))
        {
            services.AddSingleton<IAppStore, InMemoryAppStore>();
        }
        else
        {
            var connectionString = config.GetConnectionString("Default");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:Default fehlt (Azure SQL). Für einen Test ohne Datenbank Storage:Provider=InMemory setzen.");
            services.AddDbContext<AppDbContext>(o => o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(5)));
            services.AddScoped<IAppStore, EfAppStore>();
            // Keys for cookies and guest links survive restarts and scale-out.
            services.AddDataProtection().SetApplicationName("FqOfficeReservation").PersistKeysToDbContext<AppDbContext>();
        }

        // ---- E-mail ----
        services.Configure<EmailOptions>(config.GetSection(EmailOptions.Section));
        var email = config.GetSection(EmailOptions.Section).Get<EmailOptions>() ?? new EmailOptions();
        if (email.IsConfigured)
        {
            if (string.IsNullOrWhiteSpace(email.SenderAddress))
                throw new InvalidOperationException("Email:SenderAddress fehlt (verifizierte Absenderadresse der Azure Communication Services).");
            services.AddSingleton(_ => !string.IsNullOrWhiteSpace(email.AcsConnectionString)
                ? new EmailClient(email.AcsConnectionString)
                : new EmailClient(new Uri(email.AcsEndpoint!), new DefaultAzureCredential()));
            services.AddSingleton<IEmailSender, AcsEmailSender>();
        }
        else
        {
            if (!isDev)
                throw new InvalidOperationException("E-Mail ist nicht konfiguriert: Email:AcsConnectionString oder Email:AcsEndpoint setzen.");
            services.AddSingleton<DevEmailSender>();
            services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<DevEmailSender>());
        }

        // ---- Entra ID (Microsoft sign-in) ----
        var entra = config.GetSection(EntraOptions.Section).Get<EntraOptions>() ?? new EntraOptions();
        if (entra.IsConfigured)
        {
            services.AddAuthentication().AddOpenIdConnect(AppSetup.EntraScheme, "Microsoft", o =>
            {
                // Single-tenant authority: only accounts of the company tenant can sign in.
                o.Authority = $"{entra.Instance.TrimEnd('/')}/{entra.TenantId}/v2.0";
                o.ClientId = entra.ClientId;
                o.ClientSecret = entra.ClientSecret;
                o.CallbackPath = entra.CallbackPath;
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.UsePkce = true;
                o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                o.MapInboundClaims = false;
                o.SaveTokens = false;
                o.Scope.Clear();
                o.Scope.Add("openid");
                o.Scope.Add("profile");
                o.Scope.Add("email");
                o.Events = new OpenIdConnectEvents
                {
                    OnTokenValidated = async ctx =>
                    {
                        var p = ctx.Principal!;
                        var mail = p.FindFirst("email")?.Value ?? p.FindFirst("preferred_username")?.Value;
                        if (string.IsNullOrWhiteSpace(mail))
                        {
                            ctx.Fail("Das Microsoft-Konto liefert keine E-Mail-Adresse.");
                            return;
                        }
                        var users = ctx.HttpContext.RequestServices.GetRequiredService<UserService>();
                        var user = await users.ProvisionEmployeeAsync(mail, p.FindFirst("name")?.Value ?? mail, p.FindFirst("oid")?.Value, ctx.HttpContext.RequestAborted);
                        if (!user.IsActive)
                        {
                            ctx.Fail("Benutzer ist deaktiviert.");
                            return;
                        }
                        // Keep the session cookie small: only our own claims.
                        ctx.Principal = AppClaims.CreatePrincipal(user, "entra");
                    },
                    OnRemoteFailure = ctx =>
                    {
                        ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Entra")
                            .LogWarning(ctx.Failure, "Microsoft-Anmeldung fehlgeschlagen.");
                        ctx.Response.Redirect("/login?error=microsoft");
                        ctx.HandleResponse();
                        return Task.CompletedTask;
                    },
                };
            });
        }
        else if (!isDev)
        {
            builder.Services.AddSingleton<IStartupFilter>(new WarnStartup("AzureAd ist nicht konfiguriert – nur Gast-Anmeldung per E-Mail-Link möglich."));
        }

        return builder;
    }

    public static async Task InitializeInfrastructureAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        if (!UseInMemory(app.Configuration))
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (db.Database.GetMigrations().Any())
            {
                await db.Database.MigrateAsync();
            }
            else
            {
                logger.LogWarning("Keine EF-Migrationen gefunden – Schema wird mit EnsureCreated angelegt. Für Produktion bitte 'dotnet ef migrations add InitialCreate' ausführen.");
                await db.Database.EnsureCreatedAsync();
            }
        }
        await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<IAppStore>());
    }

    private sealed class WarnStartup(string message) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("Startup").LogWarning(message);
            next(app);
        };
    }
}

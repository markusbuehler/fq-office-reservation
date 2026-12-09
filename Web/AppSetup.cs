using FqOfficeReservation.Application;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;

namespace FqOfficeReservation.Web;

public sealed class AuthOptions
{
    public const string Section = "Auth";
    /// <summary>Allows the developer sign-in (any e-mail, no password). Only honoured in the Development environment.</summary>
    public bool DevLogin { get; set; }
    public int GuestLinkMinutes { get; set; } = 20;
}

public static class AppSetup
{
    public const string EntraScheme = "Entra";

    /// <summary>Registers everything that needs no NuGet package: options, services, cookie auth, policies.</summary>
    public static WebApplicationBuilder AddOfficeApp(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.Configure<OfficeOptions>(builder.Configuration.GetSection(OfficeOptions.Section));
        services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.Section));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<OfficeClock>();
        services.AddSingleton<EmailComposer>();
        services.AddHttpContextAccessor();
        services.AddScoped<CurrentUserAccessor>();
        services.AddScoped<IAppLinks, AppLinks>();
        services.AddScoped<Notifier>();
        services.AddScoped<UserService>();
        services.AddScoped<TextService>();
        services.AddScoped<BookingService>();
        services.AddScoped<CheckInService>();

        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                o.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(o =>
            {
                o.Cookie.Name = "fqor.session";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromDays(30);
                o.SlidingExpiration = true;
                o.LoginPath = "/login";
                o.Events.OnRedirectToLogin = ctx =>
                {
                    if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    else ctx.Response.Redirect(ctx.RedirectUri);
                    return Task.CompletedTask;
                };
                o.Events.OnRedirectToAccessDenied = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });

        services.AddScoped<IAuthorizationHandler, AppRoleHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.User, p => p.RequireAuthenticatedUser().AddRequirements(new AppRoleRequirement(AppRole.User)))
            .AddPolicy(Policies.Employee, p => p.RequireAuthenticatedUser().AddRequirements(new AppRoleRequirement(AppRole.Employee)))
            .AddPolicy(Policies.Admin, p => p.RequireAuthenticatedUser().AddRequirements(new AppRoleRequirement(AppRole.Admin)));

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            // App Service terminates TLS in front of the app.
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });
        return builder;
    }

    public static WebApplication UseOfficeApp(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseMiddleware<ErrorMappingMiddleware>();
        app.Use(async (ctx, next) =>
        {
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h["Referrer-Policy"] = "strict-origin-when-cross-origin";
            h["X-Frame-Options"] = "DENY";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            await next();
        });

        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".webmanifest"] = "application/manifest+json";
        var staticOptions = new StaticFileOptions
        {
            ContentTypeProvider = contentTypes,
            OnPrepareResponse = ctx =>
            {
                var path = ctx.Context.Request.Path.Value ?? "";
                ctx.Context.Response.Headers.CacheControl = path.StartsWith("/assets/", StringComparison.Ordinal)
                    ? "public, max-age=31536000, immutable"
                    : "no-cache";
            },
        };
        app.UseStaticFiles(staticOptions);

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<CsrfHeaderMiddleware>();

        app.MapGet("/health", () => Results.Text("OK\n"));
        app.MapAuthEndpoints();
        app.MapApiEndpoints();
        app.MapAdminEndpoints();

        app.Map("/api/{**rest}", () => Results.NotFound());
        app.Map("/auth/{**rest}", () => Results.NotFound());
        app.MapFallbackToFile("index.html", staticOptions);
        return app;
    }
}

/// <summary>
/// The SPA sends "X-CSRF: 1" with every state-changing request. Browsers cannot attach custom headers cross-site without
/// a CORS preflight (which this app never allows), so this blocks cross-site request forgery for the cookie session.
/// </summary>
public sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        var unsafeMethod = !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method));
        if (unsafeMethod && path.StartsWithSegments("/api") && ctx.Request.Headers["X-CSRF"] != "1")
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return ctx.Response.WriteAsJsonAsync(new { error = "Ungültige Anfrage (CSRF-Header fehlt)." });
        }
        return next(ctx);
    }
}

public sealed class ErrorMappingMiddleware(RequestDelegate next, ILogger<ErrorMappingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (Exception ex) when (!ctx.Response.HasStarted && ex is AppValidationException or AppForbiddenException or AppNotFoundException or BadHttpRequestException)
        {
            ctx.Response.Clear();
            ctx.Response.StatusCode = ex switch
            {
                AppValidationException => StatusCodes.Status400BadRequest,
                AppForbiddenException => StatusCodes.Status403Forbidden,
                AppNotFoundException => StatusCodes.Status404NotFound,
                BadHttpRequestException b => b.StatusCode,
                _ => StatusCodes.Status500InternalServerError,
            };
            var message = ex is BadHttpRequestException ? "Ungültige Anfrage." : ex.Message;
            await ctx.Response.WriteAsJsonAsync(new { error = message });
        }
        catch (Exception ex) when (!ctx.Response.HasStarted && ctx.Request.Path.StartsWithSegments("/api"))
        {
            logger.LogError(ex, "Unbehandelter Fehler bei {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
            ctx.Response.Clear();
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await ctx.Response.WriteAsJsonAsync(new { error = "Ein unerwarteter Fehler ist aufgetreten." });
        }
    }
}

using System.Text.Json;
using FqOfficeReservation.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Web;

public static class AuthEndpoints
{
    private const string GuestPurpose = "FqOfficeReservation.GuestLogin.v1";

    public sealed record GuestLinkRequest(string? Email, string? Name, string? ReturnUrl);
    public sealed record DevLoginRequest(string? Email, string? Name, bool Admin, bool HasKey, bool Guest);
    private sealed record GuestToken(string Email, string Name, string ReturnUrl);

    public static string SafeReturnUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal)
            ? url
            : "/";

    public static bool DevLoginEnabled(IServiceProvider sp) =>
        sp.GetRequiredService<IOptions<AuthOptions>>().Value.DevLogin &&
        sp.GetRequiredService<IWebHostEnvironment>().IsDevelopment();

    public static void MapAuthEndpoints(this WebApplication app)
    {
        // Microsoft (Entra ID) sign-in: the SPA navigates here, the OIDC handler redirects to Microsoft.
        app.MapGet("/auth/microsoft", async (HttpContext ctx, string? returnUrl, IAuthenticationSchemeProvider schemes) =>
        {
            if (await schemes.GetSchemeAsync(AppSetup.EntraScheme) is null)
                return Results.Problem("Microsoft-Anmeldung ist nicht konfiguriert.", statusCode: 404);
            return Results.Challenge(new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) }, [AppSetup.EntraScheme]);
        });

        // Guest sign-in step 1: send a time-limited link by e-mail. Always answers the same way (no account enumeration).
        app.MapPost("/api/auth/guest", async (GuestLinkRequest req, IDataProtectionProvider dp, UserService users,
            EmailComposer composer, Notifier notifier, IAppLinks links, IOptions<AuthOptions> authOptions, CancellationToken ct) =>
        {
            var email = req.Email?.Trim() ?? "";
            var name = req.Name?.Trim() ?? "";
            if (!UserService.IsValidEmail(email)) throw new AppValidationException("Bitte eine gültige E-Mail-Adresse angeben.");
            if (name.Length is < 2 or > 100) throw new AppValidationException("Bitte deinen Namen angeben.");
            if (users.IsEmployeeDomain(email))
                throw new AppValidationException("Mitarbeitende melden sich bitte mit «Mit Microsoft anmelden» an.");

            var lifetime = TimeSpan.FromMinutes(Math.Clamp(authOptions.Value.GuestLinkMinutes, 5, 120));
            var protector = dp.CreateProtector(GuestPurpose).ToTimeLimitedDataProtector();
            var payload = JsonSerializer.Serialize(new GuestToken(UserService.NormalizeEmail(email), name, SafeReturnUrl(req.ReturnUrl)));
            var token = protector.Protect(payload, lifetime);
            var link = $"{links.BaseUrl}/auth/guest?token={Uri.EscapeDataString(token)}";
            await notifier.TrySendAsync(composer.GuestLoginLink(email, name, link, lifetime), ct);
            return Results.Ok(new { sent = true });
        });

        // Guest sign-in step 2: the link from the e-mail.
        app.MapGet("/auth/guest", async (HttpContext ctx, string? token, IDataProtectionProvider dp, UserService users, CancellationToken ct) =>
        {
            GuestToken? data = null;
            try
            {
                var protector = dp.CreateProtector(GuestPurpose).ToTimeLimitedDataProtector();
                data = JsonSerializer.Deserialize<GuestToken>(protector.Unprotect(token ?? ""));
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or FormatException)
            {
            }
            if (data is null) return Results.Redirect("/login?error=link");

            var user = await users.ProvisionGuestAsync(data.Email, data.Name, ct);
            if (!user.IsActive) return Results.Redirect("/login?error=inactive");
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.CreatePrincipal(user, "guest-link"));
            return Results.Redirect(SafeReturnUrl(data.ReturnUrl));
        });

        app.MapPost("/api/auth/dev", async (HttpContext ctx, DevLoginRequest req, UserService users, IAppStore store, CancellationToken ct) =>
        {
            if (!DevLoginEnabled(ctx.RequestServices)) return Results.NotFound();
            if (!UserService.IsValidEmail(req.Email)) throw new AppValidationException("Bitte eine gültige E-Mail-Adresse angeben.");
            var name = string.IsNullOrWhiteSpace(req.Name) ? req.Email! : req.Name!;
            var user = req.Guest ? await users.ProvisionGuestAsync(req.Email!, name, ct) : await users.ProvisionEmployeeAsync(req.Email!, name, null, ct);
            if (req.Admin || req.HasKey)
            {
                user.IsAdmin |= req.Admin;
                user.HasKey |= req.HasKey;
                await store.SaveUserAsync(user, ct);
            }
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.CreatePrincipal(user, "dev"));
            return Results.Ok();
        });

        app.MapGet("/api/dev/mails", (HttpContext ctx, IEmailSender sender) =>
        {
            if (!DevLoginEnabled(ctx.RequestServices) || sender is not DevEmailSender dev) return Results.NotFound();
            return Results.Ok(dev.Sent.Select(m => new { m.SentUtc, m.Message.To, m.Message.Cc, m.Message.Subject, m.Message.Text, m.Message.Html }));
        });

        app.MapPost("/api/auth/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok();
        });
    }
}

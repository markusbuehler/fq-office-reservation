using System.Security.Claims;
using FqOfficeReservation.Application;
using FqOfficeReservation.Domain;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Web;

public static class AppClaims
{
    public const string UserId = "uid";
    public const string Method = "login_method";

    public static ClaimsPrincipal CreatePrincipal(AppUser user, string method) =>
        new(new ClaimsIdentity(
        [
            new Claim(UserId, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(Method, method),
        ], CookieAuthenticationDefaults.AuthenticationScheme, ClaimTypes.Name, ClaimTypes.Role));
}

/// <summary>Loads the signed-in user from the store once per request. Flags (key, admin, active) are always current.</summary>
public sealed class CurrentUserAccessor(IHttpContextAccessor http, IAppStore store)
{
    private AppUser? _user;
    private bool _loaded;

    public async Task<AppUser?> GetAsync(CancellationToken ct = default)
    {
        if (_loaded) return _user;
        _loaded = true;
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated == true &&
            Guid.TryParse(principal.FindFirstValue(AppClaims.UserId), out var id))
        {
            var user = await store.GetUserAsync(id, ct);
            _user = user is { IsActive: true } ? user : null;
        }
        return _user;
    }

    public async Task<AppUser> RequireAsync(CancellationToken ct = default) =>
        await GetAsync(ct) ?? throw new AppForbiddenException("Nicht angemeldet.");
}

public enum AppRole
{
    User,
    Employee,
    Admin,
}

public sealed record AppRoleRequirement(AppRole Role) : IAuthorizationRequirement;

public sealed class AppRoleHandler(CurrentUserAccessor current) : AuthorizationHandler<AppRoleRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AppRoleRequirement requirement)
    {
        var user = await current.GetAsync();
        if (user is null) return;
        var ok = requirement.Role switch
        {
            AppRole.User => true,
            AppRole.Employee => !user.IsGuest || user.IsAdmin,
            AppRole.Admin => user.IsAdmin,
            _ => false,
        };
        if (ok) context.Succeed(requirement);
    }
}

public static class Policies
{
    public const string User = "app-user";
    public const string Employee = "app-employee";
    public const string Admin = "app-admin";
}

public sealed class AppLinks(IHttpContextAccessor http, IOptions<OfficeOptions> options) : IAppLinks
{
    public string BaseUrl
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl)) return options.Value.PublicBaseUrl.TrimEnd('/');
            var req = http.HttpContext?.Request;
            return req is null ? "" : $"{req.Scheme}://{req.Host}{req.PathBase}".TrimEnd('/');
        }
    }
}

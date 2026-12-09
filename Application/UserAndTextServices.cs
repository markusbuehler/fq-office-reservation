using System.Net.Mail;
using FqOfficeReservation.Domain;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Application;

public sealed class UserService(IAppStore store, IOptions<OfficeOptions> options)
{
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254) return false;
        return MailAddress.TryCreate(email.Trim(), out var addr) && addr.Address == email.Trim() && addr.Host.Contains('.');
    }

    public bool IsEmployeeDomain(string email)
    {
        var at = email.LastIndexOf('@');
        if (at < 0) return false;
        var domain = email[(at + 1)..].Trim().ToLowerInvariant();
        return options.Value.EmployeeEmailDomains.Any(d => string.Equals(d.Trim().TrimStart('@'), domain, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsBootstrapAdmin(string email) =>
        options.Value.AdminEmails.Any(a => string.Equals(a.Trim(), email, StringComparison.OrdinalIgnoreCase));

    /// <summary>Called after a successful Microsoft sign-in.</summary>
    public async Task<AppUser> ProvisionEmployeeAsync(string email, string displayName, string? entraObjectId, CancellationToken ct = default)
    {
        email = NormalizeEmail(email);
        var user = (entraObjectId is null ? null : await store.FindUserByEntraIdAsync(entraObjectId, ct))
                   ?? await store.FindUserByEmailAsync(email, ct)
                   ?? new AppUser { Email = email };
        user.Email = email;
        user.DisplayName = string.IsNullOrWhiteSpace(displayName) ? email : displayName.Trim();
        user.EntraObjectId = entraObjectId ?? user.EntraObjectId;
        user.IsGuest = false;
        user.LastLoginUtc = DateTime.UtcNow;
        if (IsBootstrapAdmin(email)) user.IsAdmin = true;
        await store.SaveUserAsync(user, ct);
        return user;
    }

    /// <summary>Called after a verified guest e-mail link.</summary>
    public async Task<AppUser> ProvisionGuestAsync(string email, string displayName, CancellationToken ct = default)
    {
        email = NormalizeEmail(email);
        var user = await store.FindUserByEmailAsync(email, ct) ?? new AppUser { Email = email, IsGuest = true };
        if (string.IsNullOrWhiteSpace(user.DisplayName) || user.IsGuest)
            user.DisplayName = string.IsNullOrWhiteSpace(displayName) ? email : displayName.Trim();
        user.LastLoginUtc = DateTime.UtcNow;
        if (IsBootstrapAdmin(email)) user.IsAdmin = true;
        await store.SaveUserAsync(user, ct);
        return user;
    }

    /// <summary>Finds a person to book for; creates a guest record for unknown e-mail addresses.</summary>
    public async Task<AppUser> EnsurePersonAsync(string email, string? displayName, CancellationToken ct = default)
    {
        if (!IsValidEmail(email)) throw new AppValidationException("Bitte eine gültige E-Mail-Adresse angeben.");
        email = NormalizeEmail(email);
        var user = await store.FindUserByEmailAsync(email, ct);
        if (user is not null) return user;
        if (string.IsNullOrWhiteSpace(displayName)) throw new AppValidationException("Bitte den Namen der Person angeben.");
        user = new AppUser { Email = email, DisplayName = displayName.Trim(), IsGuest = !IsEmployeeDomain(email) };
        await store.SaveUserAsync(user, ct);
        return user;
    }

    public async Task<IReadOnlyList<AppUser>> SearchAsync(string? term, int max = 15, CancellationToken ct = default)
    {
        var all = await store.GetUsersAsync(ct);
        term = term?.Trim() ?? "";
        return all.Where(u => u.IsActive && (term.Length == 0 ||
                u.DisplayName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                u.Email.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Take(max).ToList();
    }
}

public sealed record CurrentText(string Key, int Version, string Content);

public sealed class TextService(IAppStore store)
{
    public const string DefaultDeclaration = """
        Ich melde mich hiermit im Büro an und bestätige, dass ich die Verhaltensregeln gelesen habe und einhalte.

        - Ich trage mich beim Verlassen des Büros wieder aus (Auschecken).
        - Ich halte mich nur in den allgemein zugänglichen Bereichen auf.
        - Bei einem Notfall halte ich mich an die Anweisungen der anwesenden Mitarbeitenden und die ausgehängten Fluchtwege.
        - Mir ist bekannt, dass meine Anmeldung (Name, E-Mail, Zeitpunkt) zu Sicherheitszwecken gespeichert wird.
        """;

    public const string DefaultHouseRules = """
        **Bitte diese Vorlage im Admin-Bereich unter «Texte» anpassen.**

        - Den Arbeitsplatz am Ende des Tages aufgeräumt verlassen (Clean Desk).
        - Telefonate und Online-Meetings möglichst in den Besprechungsräumen führen.
        - Geschirr in die Abwaschmaschine räumen.
        - Personen ohne Schlüssel melden sich beim Betreten an und beim Verlassen ab.
        - Wer als letzte Person das Büro verlässt: Fenster schliessen, Licht löschen, Türe abschliessen.
        """;

    public static string DefaultFor(string key) => key switch
    {
        TextKeys.CheckInDeclaration => DefaultDeclaration,
        TextKeys.HouseRules => DefaultHouseRules,
        _ => throw new AppNotFoundException("Unbekannter Text."),
    };

    public async Task<CurrentText> GetAsync(string key, CancellationToken ct = default)
    {
        var latest = await store.GetLatestTextAsync(key, ct);
        return latest is null
            ? new CurrentText(key, 0, DefaultFor(key))
            : new CurrentText(key, latest.Version, latest.Content);
    }

    public async Task<CurrentText> SaveAsync(string key, string content, Guid userId, CancellationToken ct = default)
    {
        _ = DefaultFor(key); // validates key
        content = content.Replace("\r\n", "\n").Trim();
        if (content.Length == 0) throw new AppValidationException("Der Text darf nicht leer sein.");
        if (content.Length > 20_000) throw new AppValidationException("Der Text ist zu lang.");
        var current = await GetAsync(key, ct);
        if (current.Content == content) return current;
        var doc = new TextDocument { Key = key, Version = current.Version + 1, Content = content, UpdatedByUserId = userId };
        await store.AddTextVersionAsync(doc, ct);
        return new CurrentText(key, doc.Version, doc.Content);
    }
}

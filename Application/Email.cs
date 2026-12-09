using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using FqOfficeReservation.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Application;

public sealed record EmailMessage(IReadOnlyList<string> To, IReadOnlyList<string> Cc, string Subject, string Html, string Text);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>Development sender: logs mails and keeps the latest ones in memory (visible under /api/dev/mails in dev mode).</summary>
public sealed class DevEmailSender(ILogger<DevEmailSender> logger) : IEmailSender
{
    private readonly ConcurrentQueue<(DateTime SentUtc, EmailMessage Message)> _sent = new();

    public IReadOnlyList<(DateTime SentUtc, EmailMessage Message)> Sent => _sent.Reverse().ToList();

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        _sent.Enqueue((DateTime.UtcNow, message));
        while (_sent.Count > 50) _sent.TryDequeue(out _);
        logger.LogInformation("DEV-MAIL an {To} (cc {Cc}): {Subject}\n{Text}", string.Join(", ", message.To), string.Join(", ", message.Cc), message.Subject, message.Text);
        return Task.CompletedTask;
    }
}

/// <summary>Sends mails without letting delivery problems break the user's action.</summary>
public sealed class Notifier(IEmailSender sender, ILogger<Notifier> logger)
{
    public async Task<bool> TrySendAsync(EmailMessage message, CancellationToken ct = default)
    {
        try
        {
            await sender.SendAsync(message, ct);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "E-Mail '{Subject}' an {To} konnte nicht gesendet werden.", message.Subject, string.Join(", ", message.To));
            return false;
        }
    }
}

public sealed record BookingMailLine(DateTime Start, DateTime End);

/// <summary>Builds the German HTML + plain text mails.</summary>
public sealed class EmailComposer(IOptions<OfficeOptions> options)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-CH");
    private OfficeOptions O => options.Value;

    public static string FormatDate(DateTime d) => d.ToString("dddd, d. MMMM yyyy", De);
    public static string FormatRange(DateTime s, DateTime e) => $"{s:HH:mm}–{e:HH:mm}";

    public EmailMessage BookingConfirmation(string baseUrl, AppUser person, AppUser bookedBy, Desk desk, Floor? floor,
        IReadOnlyList<BookingMailLine> lines, string? seriesDescription, int skippedCount, string houseRules)
    {
        var subject = lines.Count == 1
            ? $"Reservation bestätigt: {desk.Name}, {lines[0].Start.ToString("ddd d.M.", De)} {FormatRange(lines[0].Start, lines[0].End)}"
            : $"Serienreservation bestätigt: {desk.Name} ({lines.Count} Termine)";

        var b = new MailBuilder(O.Name);
        b.P($"Hallo {person.DisplayName}");
        b.P(bookedBy.Id == person.Id
            ? "deine Pult-Reservation ist bestätigt."
            : $"{bookedBy.DisplayName} hat für dich ein Pult reserviert.");
        b.Facts([
            ("Pult", desk.Name + (string.IsNullOrWhiteSpace(desk.Description) ? "" : $" ({desk.Description})")),
            ("Bereich", floor?.Name ?? "–"),
            .. seriesDescription is null ? Array.Empty<(string, string)>() : [("Serie", seriesDescription)],
        ]);
        b.Heading(lines.Count == 1 ? "Termin" : "Termine");
        b.List(lines.Take(60).Select(l => $"{FormatDate(l.Start)}, {FormatRange(l.Start, l.End)}"));
        if (lines.Count > 60) b.P($"… und {lines.Count - 60} weitere Termine.");
        if (skippedCount > 0) b.P($"{skippedCount} Termin(e) der Serie waren bereits belegt und wurden nicht reserviert.");
        if (person.NeedsCheckIn)
        {
            b.Heading("Check-in beim Betreten des Büros");
            b.P("Du hast keinen Büroschlüssel. Bitte melde dich beim Betreten des Büros an – über den QR-Code beim Eingang oder diesen Link:");
            b.Link($"{baseUrl}/checkin", "Jetzt einchecken");
        }
        b.Rules(houseRules);
        b.Link($"{baseUrl}/meine", "Meine Reservationen verwalten");

        var cc = bookedBy.Id != person.Id ? new[] { bookedBy.Email } : [];
        return new EmailMessage([person.Email], cc, subject, b.Html(), b.Text());
    }

    public EmailMessage BookingCancelled(string baseUrl, AppUser person, AppUser cancelledBy, Desk desk, IReadOnlyList<BookingMailLine> lines)
    {
        var b = new MailBuilder(O.Name);
        b.P($"Hallo {person.DisplayName}");
        b.P(cancelledBy.Id == person.Id
            ? "deine Reservation wurde storniert."
            : $"{cancelledBy.DisplayName} hat deine Reservation storniert.");
        b.Facts([("Pult", desk.Name)]);
        b.List(lines.Take(60).Select(l => $"{FormatDate(l.Start)}, {FormatRange(l.Start, l.End)}"));
        if (lines.Count > 60) b.P($"… und {lines.Count - 60} weitere Termine.");
        b.Link($"{baseUrl}/", "Neues Pult reservieren");
        var subject = lines.Count == 1 ? $"Reservation storniert: {desk.Name}, {lines[0].Start.ToString("ddd d.M.", De)}" : $"Reservationen storniert: {desk.Name} ({lines.Count} Termine)";
        var cc = cancelledBy.Id != person.Id ? new[] { cancelledBy.Email } : [];
        return new EmailMessage([person.Email], cc, subject, b.Html(), b.Text());
    }

    public EmailMessage CheckInConfirmation(string baseUrl, AppUser person, CheckIn checkIn, string declaration, string houseRules, Desk? desk, Booking? booking)
    {
        var b = new MailBuilder(O.Name);
        b.P($"Hallo {person.DisplayName}");
        b.P("du hast dich im Büro angemeldet. Vielen Dank!");
        var facts = new List<(string, string)> { ("Angemeldet", $"{FormatDate(checkIn.CheckedInAt)}, {checkIn.CheckedInAt:HH:mm} Uhr") };
        if (desk is not null && booking is not null) facts.Add(("Pult", $"{desk.Name}, {FormatRange(booking.Start, booking.End)}"));
        b.Facts(facts);
        b.Heading("Von dir akzeptierte Erklärung");
        b.Block(declaration);
        b.Rules(houseRules);
        b.Link($"{baseUrl}/checkin", "Beim Verlassen auschecken");
        return new EmailMessage([person.Email], [], $"Check-in bestätigt – {checkIn.CheckedInAt.ToString("ddd d.M.", De)} {checkIn.CheckedInAt:HH:mm}", b.Html(), b.Text());
    }

    public EmailMessage GuestLoginLink(string email, string name, string link, TimeSpan validFor)
    {
        var b = new MailBuilder(O.Name);
        b.P($"Hallo {name}");
        b.P($"mit diesem Link meldest du dich bei der Büro-Reservation an. Der Link ist {validFor.TotalMinutes:0} Minuten gültig.");
        b.Link(link, "Anmelden");
        b.P("Falls du diese Anmeldung nicht angefordert hast, kannst du diese E-Mail ignorieren.");
        return new EmailMessage([email], [], $"Dein Anmeldelink – {O.Name}", b.Html(), b.Text());
    }

    /// <summary>Very small HTML/text mail builder with inline styles (mail clients ignore style sheets).</summary>
    private sealed class MailBuilder(string officeName)
    {
        private readonly StringBuilder _html = new();
        private readonly StringBuilder _text = new();
        private static string E(string s) => WebUtility.HtmlEncode(s);

        public void P(string text)
        {
            _html.Append($"<p style=\"margin:0 0 14px\">{E(text)}</p>");
            _text.AppendLine(text).AppendLine();
        }

        public void Heading(string text)
        {
            _html.Append($"<h3 style=\"margin:22px 0 8px;font-size:15px;color:#23314c\">{E(text)}</h3>");
            _text.AppendLine(text.ToUpperInvariant()).AppendLine();
        }

        public void Facts(IEnumerable<(string Label, string Value)> facts)
        {
            _html.Append("<table style=\"border-collapse:collapse;margin:0 0 14px\">");
            foreach (var (label, value) in facts)
            {
                _html.Append($"<tr><td style=\"padding:3px 16px 3px 0;color:#5d6d87\">{E(label)}</td><td style=\"padding:3px 0;font-weight:600\">{E(value)}</td></tr>");
                _text.AppendLine($"{label}: {value}");
            }
            _html.Append("</table>");
            _text.AppendLine();
        }

        public void List(IEnumerable<string> items)
        {
            _html.Append("<ul style=\"margin:0 0 14px;padding-left:20px\">");
            foreach (var item in items)
            {
                _html.Append($"<li>{E(item)}</li>");
                _text.AppendLine($"- {item}");
            }
            _html.Append("</ul>");
            _text.AppendLine();
        }

        public void Link(string url, string label)
        {
            _html.Append($"<p style=\"margin:18px 0\"><a href=\"{E(url)}\" style=\"display:inline-block;background:#6250d1;color:#fff;padding:10px 18px;border-radius:9px;text-decoration:none;font-weight:600\">{E(label)}</a></p>");
            _text.AppendLine($"{label}: {url}").AppendLine();
        }

        public void Block(string text)
        {
            _html.Append($"<div style=\"background:#f5f2fd;border-radius:12px;padding:14px 18px;margin:0 0 14px\">{TextFormatter.ToHtml(text)}</div>");
            _text.AppendLine(text.Trim()).AppendLine();
        }

        public void Rules(string rules)
        {
            if (string.IsNullOrWhiteSpace(rules)) return;
            Heading("Verhaltensregeln im Büro");
            Block(rules);
        }

        public string Html() =>
            $"<!doctype html><html><body style=\"margin:0;background:#eff3fc;font:15px/1.6 'Segoe UI',Arial,sans-serif;color:#23314c\">" +
            $"<div style=\"max-width:620px;margin:24px auto;background:#fff;border-radius:18px;padding:28px 32px\">" +
            $"<div style=\"font-weight:700;color:#6250d1;margin-bottom:18px\">{E(officeName)}</div>{_html}</div></body></html>";

        public string Text() => _text.ToString();
    }
}

/// <summary>Converts the admin-entered plain text (paragraphs, "- " bullet lists, **bold**) into safe HTML.</summary>
public static class TextFormatter
{
    public static string ToHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var html = new StringBuilder();
        var blocks = text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            var lines = block.Split('\n').Where(l => l.Trim().Length > 0).ToList();
            if (lines.Count == 0) continue;
            if (lines.All(l => l.TrimStart().StartsWith("- ", StringComparison.Ordinal)))
            {
                html.Append("<ul style=\"margin:0 0 10px;padding-left:20px\">");
                foreach (var l in lines) html.Append("<li>").Append(Inline(l.TrimStart()[2..])).Append("</li>");
                html.Append("</ul>");
            }
            else
            {
                html.Append("<p style=\"margin:0 0 10px\">").Append(string.Join("<br>", lines.Select(Inline))).Append("</p>");
            }
        }
        return html.ToString();
    }

    private static string Inline(string line)
    {
        var encoded = WebUtility.HtmlEncode(line.Trim());
        var parts = encoded.Split("**");
        var sb = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
            sb.Append(i % 2 == 1 && i < parts.Length - 1 ? $"<strong>{parts[i]}</strong>" : (i % 2 == 1 ? "**" + parts[i] : parts[i]));
        return sb.ToString();
    }
}

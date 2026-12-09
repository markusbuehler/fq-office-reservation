using System.Globalization;

namespace FqOfficeReservation.Application;

/// <summary>Configuration section "Office".</summary>
public sealed class OfficeOptions
{
    public const string Section = "Office";
    public const int SlotMinutes = 30;

    public string Name { get; set; } = "FQ Büro";
    /// <summary>IANA or Windows time zone id of the office.</summary>
    public string TimeZone { get; set; } = "Europe/Zurich";
    /// <summary>Earliest bookable time (HH:mm).</summary>
    public string OpenFrom { get; set; } = "06:00";
    /// <summary>Latest booking end (HH:mm).</summary>
    public string OpenTo { get; set; } = "22:00";
    public int MaxDaysAhead { get; set; } = 90;
    public int MaxSeriesDays { get; set; } = 365;
    /// <summary>Public base URL used in e-mails and the entrance QR code, e.g. https://buero.example.ch. Falls back to the request URL.</summary>
    public string? PublicBaseUrl { get; set; }
    /// <summary>These e-mail addresses become administrators on their next sign-in.</summary>
    public List<string> AdminEmails { get; set; } = [];
    /// <summary>E-mail domains of employees (e.g. "firma.ch"). These must sign in with Microsoft instead of the guest link.</summary>
    public List<string> EmployeeEmailDomains { get; set; } = [];

    public TimeOnly OpenFromTime => TimeOnly.ParseExact(OpenFrom, "HH:mm", CultureInfo.InvariantCulture);
    public TimeOnly OpenToTime => OpenTo is "24:00" ? TimeOnly.MaxValue : TimeOnly.ParseExact(OpenTo, "HH:mm", CultureInfo.InvariantCulture);
}

public sealed class OfficeClock(TimeProvider timeProvider, Microsoft.Extensions.Options.IOptions<OfficeOptions> options)
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);

    /// <summary>Current office-local time (Kind = Unspecified).</summary>
    public DateTime Now => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _zone).DateTime, DateTimeKind.Unspecified);
    public DateOnly Today => DateOnly.FromDateTime(Now);

    public DateTime ToUtc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _zone);
}

public static class Slots
{
    public static bool IsOnGrid(TimeOnly t) => t.Second == 0 && t.Millisecond == 0 && t.Minute % OfficeOptions.SlotMinutes == 0;

    public static DateTime Floor(DateTime t) =>
        new(t.Year, t.Month, t.Day, t.Hour, t.Minute / OfficeOptions.SlotMinutes * OfficeOptions.SlotMinutes, 0, t.Kind);

    public static DateTime Ceil(DateTime t)
    {
        var floor = Floor(t);
        return floor == t ? t : floor.AddMinutes(OfficeOptions.SlotMinutes);
    }

    public static bool TryParseTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}

public static class Recurrence
{
    public static int Mask(IEnumerable<DayOfWeek> days) => days.Aggregate(0, (m, d) => m | (1 << (int)d));
    public static bool Contains(int mask, DayOfWeek day) => (mask & (1 << (int)day)) != 0;

    private static DateOnly WeekStart(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>All dates between start and end (inclusive) on the given weekdays, every <paramref name="intervalWeeks"/> weeks (counted from the week of start).</summary>
    public static IEnumerable<DateOnly> Expand(DateOnly start, DateOnly end, int intervalWeeks, int daysMask)
    {
        if (intervalWeeks < 1) intervalWeeks = 1;
        var firstWeek = WeekStart(start);
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            var week = (WeekStart(d).DayNumber - firstWeek.DayNumber) / 7;
            if (week % intervalWeeks == 0 && Contains(daysMask, d.DayOfWeek))
                yield return d;
        }
    }

    private static readonly string[] GermanDays = ["So", "Mo", "Di", "Mi", "Do", "Fr", "Sa"];

    public static string Describe(int intervalWeeks, int mask)
    {
        var days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Where(d => Contains(mask, d)).Select(d => GermanDays[(int)d]);
        var every = intervalWeeks <= 1 ? "jede Woche" : $"alle {intervalWeeks} Wochen";
        return $"{string.Join(", ", days)} – {every}";
    }
}

/// <summary>Business rule violation; reported to the client as HTTP 400 with the (German) message.</summary>
public sealed class AppValidationException(string message) : Exception(message);

/// <summary>The current user may not perform this action (HTTP 403).</summary>
public sealed class AppForbiddenException(string message = "Keine Berechtigung.") : Exception(message);

/// <summary>Entity not found (HTTP 404).</summary>
public sealed class AppNotFoundException(string message = "Nicht gefunden.") : Exception(message);

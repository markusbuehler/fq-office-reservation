using FqOfficeReservation.Domain;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Application;

/// <summary>Provides the public base URL (no trailing slash) for links in e-mails.</summary>
public interface IAppLinks
{
    string BaseUrl { get; }
}

public sealed record RecurrenceRequest(int IntervalWeeks, int DaysMask, DateOnly Until);

public sealed record BookingRequest(
    Guid DeskId,
    DateOnly Date,
    TimeOnly From,
    TimeOnly To,
    Guid? ForUserId = null,
    string? ForEmail = null,
    string? ForName = null,
    RecurrenceRequest? Recurrence = null);

public sealed record Occurrence(DateTime Start, DateTime End, string? Conflict);

public sealed record BookingPreview(AppUser Person, Desk Desk, IReadOnlyList<Occurrence> Occurrences)
{
    public int FreeCount => Occurrences.Count(o => o.Conflict is null);
}

public sealed record BookingResult(IReadOnlyList<Booking> Created, IReadOnlyList<Occurrence> Skipped, Guid? SeriesId, bool MailSent);

public sealed record DeskDay(Desk Desk, AppUser? PermanentUser, IReadOnlyList<Booking> Bookings);

public sealed class BookingService(
    IAppStore store,
    OfficeClock clock,
    UserService users,
    TextService texts,
    EmailComposer composer,
    Notifier notifier,
    IAppLinks links,
    IOptions<OfficeOptions> options)
{
    private OfficeOptions O => options.Value;

    private static string ConflictText(BookingConflict c, IReadOnlyDictionary<Guid, AppUser> people) => c.Kind switch
    {
        ConflictKind.DeskTaken => people.TryGetValue(c.Existing.UserId, out var u)
            ? $"Pult belegt ({u.DisplayName}, {c.Existing.Start:HH:mm}–{c.Existing.End:HH:mm})"
            : $"Pult belegt ({c.Existing.Start:HH:mm}–{c.Existing.End:HH:mm})",
        _ => $"Person hat bereits ein anderes Pult reserviert ({c.Existing.Start:HH:mm}–{c.Existing.End:HH:mm})",
    };

    private async Task<(AppUser Person, Desk Desk, List<Booking> Candidates, List<Occurrence> Past)> PrepareAsync(AppUser actor, BookingRequest req, CancellationToken ct)
    {
        var desk = await store.GetDeskAsync(req.DeskId, ct) ?? throw new AppNotFoundException("Pult nicht gefunden.");
        if (!desk.IsActive) throw new AppValidationException($"Pult {desk.Name} ist nicht verfügbar.");
        if (desk.PermanentUserId is not null) throw new AppValidationException($"Pult {desk.Name} ist fest vergeben und kann nicht reserviert werden.");

        // Person
        AppUser person;
        if (req.ForUserId is { } forId && forId != actor.Id)
        {
            if (actor.IsGuest) throw new AppForbiddenException("Gäste können nur für sich selbst reservieren.");
            person = await store.GetUserAsync(forId, ct) ?? throw new AppNotFoundException("Person nicht gefunden.");
        }
        else if (!string.IsNullOrWhiteSpace(req.ForEmail) && !string.Equals(UserService.NormalizeEmail(req.ForEmail), actor.Email, StringComparison.OrdinalIgnoreCase))
        {
            if (actor.IsGuest) throw new AppForbiddenException("Gäste können nur für sich selbst reservieren.");
            person = await users.EnsurePersonAsync(req.ForEmail, req.ForName, ct);
        }
        else
        {
            person = actor;
        }
        if (!person.IsActive) throw new AppValidationException($"{person.DisplayName} ist deaktiviert.");

        // Times
        if (!Slots.IsOnGrid(req.From) || !Slots.IsOnGrid(req.To))
            throw new AppValidationException($"Reservationen sind nur in {OfficeOptions.SlotMinutes}-Minuten-Schritten möglich.");
        if (req.From >= req.To) throw new AppValidationException("Die Endzeit muss nach der Startzeit liegen.");
        if (req.From < O.OpenFromTime || req.To > O.OpenToTime)
            throw new AppValidationException($"Reservationen sind zwischen {O.OpenFrom} und {O.OpenTo} möglich.");

        var today = clock.Today;
        var now = clock.Now;
        var nowSlot = Slots.Floor(now);

        IEnumerable<DateOnly> dates;
        if (req.Recurrence is { } r)
        {
            if (r.DaysMask == 0) throw new AppValidationException("Bitte mindestens einen Wochentag wählen.");
            if (r.IntervalWeeks is < 1 or > 8) throw new AppValidationException("Das Intervall muss zwischen 1 und 8 Wochen liegen.");
            if (r.Until < req.Date) throw new AppValidationException("Das Enddatum der Serie liegt vor dem Startdatum.");
            if (r.Until > today.AddDays(O.MaxSeriesDays)) throw new AppValidationException($"Serien sind maximal {O.MaxSeriesDays} Tage im Voraus möglich.");
            dates = Recurrence.Expand(req.Date, r.Until, r.IntervalWeeks, r.DaysMask);
        }
        else
        {
            if (req.Date > today.AddDays(O.MaxDaysAhead)) throw new AppValidationException($"Reservationen sind maximal {O.MaxDaysAhead} Tage im Voraus möglich.");
            dates = [req.Date];
        }

        var candidates = new List<Booking>();
        var past = new List<Occurrence>();
        foreach (var date in dates)
        {
            var start = date.ToDateTime(req.From);
            var end = date.ToDateTime(req.To);
            if (start < nowSlot && end > nowSlot)
                start = nowSlot; // already started today: book from the current half hour on
            if (start < nowSlot)
            {
                past.Add(new Occurrence(start, end, "Liegt in der Vergangenheit"));
                continue;
            }
            candidates.Add(new Booking { DeskId = desk.Id, UserId = person.Id, CreatedByUserId = actor.Id, Start = start, End = end });
        }
        if (candidates.Count == 0)
            throw new AppValidationException(req.Recurrence is null ? "Der gewählte Zeitraum liegt in der Vergangenheit." : "Die Serie enthält keine zukünftigen Termine.");
        if (candidates.Count > 400) throw new AppValidationException("Die Serie enthält zu viele Termine (max. 400).");
        return (person, desk, candidates, past);
    }

    public async Task<BookingPreview> PreviewAsync(AppUser actor, BookingRequest req, CancellationToken ct = default)
    {
        var (person, desk, candidates, past) = await PrepareAsync(actor, req, ct);
        var from = candidates.Min(c => c.Start);
        var to = candidates.Max(c => c.End);
        var existing = (await store.GetBookingsAsync(new BookingQuery(from, to, DeskId: desk.Id), ct))
            .Concat(await store.GetBookingsAsync(new BookingQuery(from, to, UserId: person.Id), ct))
            .DistinctBy(b => b.Id).ToList();
        var conflicts = ConflictChecker.Find(candidates, existing);
        var people = (await store.GetUsersAsync(conflicts.Select(c => c.Existing.UserId), ct)).ToDictionary(u => u.Id);
        var byId = conflicts.ToDictionary(c => c.Candidate.Id);
        var occurrences = candidates
            .Select(c => new Occurrence(c.Start, c.End, byId.TryGetValue(c.Id, out var conflict) ? ConflictText(conflict, people) : null))
            .Concat(past).OrderBy(o => o.Start).ToList();
        return new BookingPreview(person, desk, occurrences);
    }

    public async Task<BookingResult> CreateAsync(AppUser actor, BookingRequest req, CancellationToken ct = default)
    {
        var (person, desk, candidates, past) = await PrepareAsync(actor, req, ct);
        BookingSeries? series = null;
        if (req.Recurrence is { } r)
        {
            series = new BookingSeries
            {
                DeskId = desk.Id, UserId = person.Id, CreatedByUserId = actor.Id,
                StartDate = req.Date, EndDate = r.Until, StartTime = req.From, EndTime = req.To,
                IntervalWeeks = r.IntervalWeeks, DaysMask = r.DaysMask,
            };
            foreach (var c in candidates) c.SeriesId = series.Id;
        }

        var result = await store.AddBookingsAsync(series, candidates, ct);
        var people = (await store.GetUsersAsync(result.Conflicts.Select(c => c.Existing.UserId), ct)).ToDictionary(u => u.Id);
        var skipped = result.Conflicts.Select(c => new Occurrence(c.Candidate.Start, c.Candidate.End, ConflictText(c, people))).ToList();

        if (result.Added.Count == 0)
        {
            if (series is null && skipped.Count == 1) throw new AppValidationException($"Nicht möglich: {skipped[0].Conflict}.");
            throw new AppValidationException("Keiner der Termine ist frei – es wurde nichts reserviert.");
        }

        var floor = await store.GetFloorAsync(desk.FloorId, ct);
        var rules = await texts.GetAsync(TextKeys.HouseRules, ct);
        var mail = composer.BookingConfirmation(links.BaseUrl, person, actor, desk, floor,
            result.Added.Select(b => new BookingMailLine(b.Start, b.End)).ToList(),
            series is null ? null : Recurrence.Describe(series.IntervalWeeks, series.DaysMask) + $", bis {series.EndDate:dd.MM.yyyy}",
            skipped.Count, rules.Content);
        var sent = await notifier.TrySendAsync(mail, ct);
        return new BookingResult(result.Added, skipped.Concat(past.Where(_ => series is not null)).OrderBy(o => o.Start).ToList(), series?.Id, sent);
    }

    private static bool CanManage(AppUser actor, Booking b) => actor.IsAdmin || b.UserId == actor.Id || b.CreatedByUserId == actor.Id;

    /// <summary>Cancels one booking. A booking that is already running is shortened to the current slot instead.</summary>
    public async Task CancelAsync(AppUser actor, Guid bookingId, CancellationToken ct = default)
    {
        var booking = await store.GetBookingAsync(bookingId, ct) ?? throw new AppNotFoundException("Reservation nicht gefunden.");
        if (!CanManage(actor, booking)) throw new AppForbiddenException();
        if (booking.Status != BookingStatus.Active) return;
        var now = clock.Now;
        if (booking.End <= now) throw new AppValidationException("Vergangene Reservationen können nicht storniert werden.");
        await CancelOrShortenAsync(actor, [booking], notify: true, ct);
    }

    /// <summary>Cancels all future occurrences of a series (optionally from a given date on).</summary>
    public async Task<int> CancelSeriesAsync(AppUser actor, Guid seriesId, DateOnly? fromDate, CancellationToken ct = default)
    {
        var series = await store.GetSeriesAsync(seriesId, ct) ?? throw new AppNotFoundException("Serie nicht gefunden.");
        if (!actor.IsAdmin && series.UserId != actor.Id && series.CreatedByUserId != actor.Id) throw new AppForbiddenException();
        var now = clock.Now;
        var from = fromDate is { } d && d.ToDateTime(TimeOnly.MinValue) > now ? d.ToDateTime(TimeOnly.MinValue) : now;
        var bookings = (await store.GetBookingsAsync(new BookingQuery(From: from, SeriesId: seriesId), ct)).ToList();
        if (bookings.Count == 0) return 0;
        await CancelOrShortenAsync(actor, bookings, notify: true, ct);
        return bookings.Count;
    }

    internal async Task CancelOrShortenAsync(AppUser actor, IReadOnlyList<Booking> bookings, bool notify, CancellationToken ct)
    {
        var now = clock.Now;
        var nowCeil = Slots.Ceil(now);
        foreach (var b in bookings)
        {
            if (b.Start < now && nowCeil < b.End && nowCeil > b.Start)
            {
                b.End = nowCeil; // running: release the rest of the booking
            }
            else
            {
                b.Status = BookingStatus.Cancelled;
                b.CancelledUtc = DateTime.UtcNow;
                b.CancelledByUserId = actor.Id;
            }
        }
        await store.UpdateBookingsAsync(bookings, ct);
        if (!notify) return;

        foreach (var group in bookings.GroupBy(b => (b.UserId, b.DeskId)))
        {
            var person = await store.GetUserAsync(group.Key.UserId, ct);
            var desk = await store.GetDeskAsync(group.Key.DeskId, ct);
            if (person is null || desk is null) continue;
            var mail = composer.BookingCancelled(links.BaseUrl, person, actor, desk, group.Select(b => new BookingMailLine(b.Start, b.End)).ToList());
            await notifier.TrySendAsync(mail, ct);
        }
    }

    public async Task<IReadOnlyList<DeskDay>> GetDayAsync(DateOnly date, Guid? floorId, CancellationToken ct = default)
    {
        var desks = await store.GetDesksAsync(floorId, ct);
        var from = date.ToDateTime(TimeOnly.MinValue);
        var bookings = await store.GetBookingsAsync(new BookingQuery(from, from.AddDays(1)), ct);
        var permanentIds = desks.Where(d => d.PermanentUserId is not null).Select(d => d.PermanentUserId!.Value);
        var permanent = (await store.GetUsersAsync(permanentIds, ct)).ToDictionary(u => u.Id);
        var byDesk = bookings.ToLookup(b => b.DeskId);
        return desks.Select(d => new DeskDay(d,
            d.PermanentUserId is { } pid && permanent.TryGetValue(pid, out var pu) ? pu : null,
            byDesk[d.Id].OrderBy(b => b.Start).ToList())).ToList();
    }
}

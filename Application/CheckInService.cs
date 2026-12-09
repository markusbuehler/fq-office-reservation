using FqOfficeReservation.Domain;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Application;

public sealed record CheckInStatus(
    bool NeedsCheckIn,
    CheckIn? Active,
    IReadOnlyList<Booking> TodayBookings,
    CurrentText Declaration,
    IReadOnlyList<Desk> FreeDesksNow,
    DateTime Now);

public sealed record CheckInRequest(int DeclarationVersion, Guid? DeskId, TimeOnly? Until, string Source);

public sealed record PresenceEntry(AppUser User, CheckIn? CheckIn, IReadOnlyList<Booking> Bookings);

public sealed class CheckInService(
    IAppStore store,
    OfficeClock clock,
    TextService texts,
    BookingService bookings,
    EmailComposer composer,
    Notifier notifier,
    IAppLinks links,
    IOptions<OfficeOptions> options)
{
    private async Task<CheckIn?> GetActiveAsync(Guid userId, CancellationToken ct)
    {
        var today = clock.Today.ToDateTime(TimeOnly.MinValue);
        var list = await store.GetCheckInsAsync(today, today.AddDays(1), userId, ct);
        return list.LastOrDefault(c => c.CheckedOutAt is null);
    }

    public async Task<CheckInStatus> GetStatusAsync(AppUser user, CancellationToken ct = default)
    {
        var now = clock.Now;
        var today = clock.Today.ToDateTime(TimeOnly.MinValue);
        var todayBookings = await store.GetBookingsAsync(new BookingQuery(today, today.AddDays(1), UserId: user.Id), ct);
        var declaration = await texts.GetAsync(TextKeys.CheckInDeclaration, ct);

        // Desks free from now until (at least) the next slot
        var slotStart = Slots.Floor(now);
        var slotEnd = slotStart.AddMinutes(OfficeOptions.SlotMinutes);
        var desks = await store.GetDesksAsync(null, ct);
        var busy = (await store.GetBookingsAsync(new BookingQuery(slotStart, slotEnd), ct)).Select(b => b.DeskId).ToHashSet();
        var free = desks.Where(d => d.IsActive && d.PermanentUserId is null && !busy.Contains(d.Id)).ToList();

        return new CheckInStatus(user.NeedsCheckIn, await GetActiveAsync(user.Id, ct), todayBookings, declaration, free, now);
    }

    public async Task<(CheckIn CheckIn, Booking? Booking, bool MailSent)> CheckInAsync(AppUser user, CheckInRequest req, CancellationToken ct = default)
    {
        var declaration = await texts.GetAsync(TextKeys.CheckInDeclaration, ct);
        if (req.DeclarationVersion != declaration.Version)
            throw new AppValidationException("Die Erklärung wurde inzwischen geändert. Bitte lies sie erneut und bestätige sie.");

        var existing = await GetActiveAsync(user.Id, ct);
        if (existing is not null) return (existing, null, false);

        var now = clock.Now;
        Booking? booking = null;
        if (req.DeskId is { } deskId)
        {
            var until = req.Until ?? options.Value.OpenToTime;
            var start = Slots.Floor(now);
            var result = await bookings.CreateAsync(user,
                new BookingRequest(deskId, DateOnly.FromDateTime(start), TimeOnly.FromDateTime(start), until), ct);
            booking = result.Created[0];
        }
        else
        {
            // Link a booking that is running now or starts within the next hour
            var todays = await store.GetBookingsAsync(new BookingQuery(now, now.AddHours(1), UserId: user.Id), ct);
            booking = todays.FirstOrDefault();
        }

        var checkIn = new CheckIn
        {
            UserId = user.Id,
            CheckedInAt = now,
            DeclarationVersion = declaration.Version,
            BookingId = booking?.Id,
            Source = req.Source is "qr" ? "qr" : "app",
        };
        await store.SaveCheckInAsync(checkIn, ct);

        var desk = booking is null ? null : await store.GetDeskAsync(booking.DeskId, ct);
        var rules = await texts.GetAsync(TextKeys.HouseRules, ct);
        var sent = await notifier.TrySendAsync(composer.CheckInConfirmation(links.BaseUrl, user, checkIn, declaration.Content, rules.Content, desk, booking), ct);
        return (checkIn, booking, sent);
    }

    /// <summary>Checks out and releases the remainder of today's running/later bookings of the person.</summary>
    public async Task<CheckIn?> CheckOutAsync(AppUser user, bool releaseDesk, CancellationToken ct = default)
    {
        var active = await GetActiveAsync(user.Id, ct);
        var now = clock.Now;
        if (active is not null)
        {
            active.CheckedOutAt = now;
            await store.SaveCheckInAsync(active, ct);
        }
        if (releaseDesk)
        {
            var endOfDay = clock.Today.ToDateTime(TimeOnly.MinValue).AddDays(1);
            var running = (await store.GetBookingsAsync(new BookingQuery(now, endOfDay, UserId: user.Id), ct))
                .Where(b => b.Start <= now).ToList();
            if (running.Count > 0) await bookings.CancelOrShortenAsync(user, running, notify: false, ct);
        }
        return active;
    }

    public async Task<IReadOnlyList<PresenceEntry>> GetPresenceAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = to.ToDateTime(TimeOnly.MinValue).AddDays(1);
        var checkIns = await store.GetCheckInsAsync(start, end, null, ct);
        var dayBookings = await store.GetBookingsAsync(new BookingQuery(start, end), ct);
        var userIds = checkIns.Select(c => c.UserId).Concat(dayBookings.Select(b => b.UserId)).Distinct();
        var people = (await store.GetUsersAsync(userIds, ct)).ToDictionary(u => u.Id);

        var entries = new List<PresenceEntry>();
        foreach (var c in checkIns)
            if (people.TryGetValue(c.UserId, out var u))
                entries.Add(new PresenceEntry(u, c, dayBookings.Where(b => b.UserId == u.Id && DateOnly.FromDateTime(b.Start) == DateOnly.FromDateTime(c.CheckedInAt)).ToList()));

        var covered = entries.Select(e => (e.User.Id, DateOnly.FromDateTime(e.CheckIn!.CheckedInAt))).ToHashSet();
        foreach (var g in dayBookings.GroupBy(b => (b.UserId, Day: DateOnly.FromDateTime(b.Start))))
            if (!covered.Contains((g.Key.UserId, g.Key.Day)) && people.TryGetValue(g.Key.UserId, out var u))
                entries.Add(new PresenceEntry(u, null, g.ToList()));

        return entries.OrderBy(e => e.CheckIn?.CheckedInAt ?? e.Bookings.Min(b => b.Start)).ToList();
    }
}

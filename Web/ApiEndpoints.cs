using FqOfficeReservation.Application;
using FqOfficeReservation.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace FqOfficeReservation.Web;

public sealed record UserDto(Guid Id, string Name, string Email, bool IsGuest, bool HasKey, bool IsAdmin, bool IsActive, DateTime? LastLoginUtc)
{
    public static UserDto From(AppUser u) => new(u.Id, u.DisplayName, u.Email, u.IsGuest, u.HasKey, u.IsAdmin, u.IsActive, u.LastLoginUtc);
}

public sealed record PersonDto(Guid Id, string Name);
public sealed record FloorDto(Guid Id, string Name, int SortOrder, bool HasPlan, int PlanVersion);
public sealed record DeskDto(Guid Id, Guid FloorId, string Name, string? Description, double X, double Y, double Width, double Height, bool IsActive, PersonDto? PermanentUser);
public sealed record BookingDto(Guid Id, Guid DeskId, string? DeskName, Guid UserId, string? UserName, Guid CreatedByUserId, string? CreatedByName,
    DateTime Start, DateTime End, Guid? SeriesId, bool IsMine, bool CanCancel);
public sealed record OccurrenceDto(DateTime Start, DateTime End, string? Conflict);
public sealed record CheckInDto(Guid Id, DateTime CheckedInAt, DateTime? CheckedOutAt, int DeclarationVersion, Guid? BookingId, string Source);

public sealed record RecurrenceDto(int IntervalWeeks, int[] Weekdays, string Until);
public sealed record BookingRequestDto(Guid DeskId, string Date, string From, string To, Guid? ForUserId, string? ForEmail, string? ForName, RecurrenceDto? Recurrence)
{
    public BookingRequest ToRequest()
    {
        if (!Slots.TryParseDate(Date, out var date)) throw new AppValidationException("Ungültiges Datum.");
        if (!Slots.TryParseTime(From, out var from) || !Slots.TryParseTime(To, out var to)) throw new AppValidationException("Ungültige Zeit.");
        RecurrenceRequest? rec = null;
        if (Recurrence is { } r)
        {
            if (!Slots.TryParseDate(r.Until, out var until)) throw new AppValidationException("Ungültiges Enddatum der Serie.");
            if (r.Weekdays.Any(d => d is < 0 or > 6)) throw new AppValidationException("Ungültiger Wochentag.");
            rec = new RecurrenceRequest(r.IntervalWeeks, Application.Recurrence.Mask(r.Weekdays.Select(d => (DayOfWeek)d)), until);
        }
        return new BookingRequest(DeskId, date, from, to, ForUserId, ForEmail, ForName, rec);
    }
}

public sealed record CheckInRequestDto(int DeclarationVersion, Guid? DeskId, string? Until, string? Source);
public sealed record CheckOutRequestDto(bool ReleaseDesk);

public static class ApiEndpoints
{
    public static DeskDto ToDto(Desk d, AppUser? permanent) =>
        new(d.Id, d.FloorId, d.Name, d.Description, d.X, d.Y, d.Width, d.Height, d.IsActive,
            permanent is null ? null : new PersonDto(permanent.Id, permanent.DisplayName));

    public static FloorDto ToDto(Floor f) => new(f.Id, f.Name, f.SortOrder, f.HasPlan, f.PlanVersion);

    public static CheckInDto? ToDto(CheckIn? c) =>
        c is null ? null : new CheckInDto(c.Id, c.CheckedInAt, c.CheckedOutAt, c.DeclarationVersion, c.BookingId, c.Source);

    /// <summary>Guests only see names in their own bookings.</summary>
    public static BookingDto ToDto(Booking b, AppUser viewer, IReadOnlyDictionary<Guid, AppUser> people, IReadOnlyDictionary<Guid, Desk>? desks, DateTime now)
    {
        var mine = b.UserId == viewer.Id || b.CreatedByUserId == viewer.Id;
        var showNames = !viewer.IsGuest || mine || viewer.IsAdmin;
        return new BookingDto(b.Id, b.DeskId, desks is not null && desks.TryGetValue(b.DeskId, out var d) ? d.Name : null,
            b.UserId, showNames && people.TryGetValue(b.UserId, out var u) ? u.DisplayName : null,
            b.CreatedByUserId, showNames && people.TryGetValue(b.CreatedByUserId, out var c) ? c.DisplayName : null,
            b.Start, b.End, b.SeriesId, b.UserId == viewer.Id,
            (mine || viewer.IsAdmin) && b.End > now);
    }

    public static void MapApiEndpoints(this WebApplication app)
    {
        app.MapGet("/api/config", async (HttpContext ctx, IOptions<OfficeOptions> office, OfficeClock clock, IAuthenticationSchemeProvider schemes) =>
        {
            var o = office.Value;
            return Results.Ok(new
            {
                officeName = o.Name,
                openFrom = o.OpenFrom,
                openTo = o.OpenTo,
                slotMinutes = OfficeOptions.SlotMinutes,
                maxDaysAhead = o.MaxDaysAhead,
                maxSeriesDays = o.MaxSeriesDays,
                today = clock.Today.ToString("yyyy-MM-dd"),
                now = clock.Now,
                microsoftLogin = await schemes.GetSchemeAsync(AppSetup.EntraScheme) is not null,
                devLogin = AuthEndpoints.DevLoginEnabled(ctx.RequestServices),
                employeeDomains = o.EmployeeEmailDomains,
            });
        });

        var api = app.MapGroup("/api").RequireAuthorization(Policies.User);

        api.MapGet("/me", async (CurrentUserAccessor current) => UserDto.From(await current.RequireAsync()));

        api.MapGet("/floors", async (IAppStore store, CancellationToken ct) =>
            (await store.GetFloorsAsync(ct)).Select(ToDto));

        api.MapGet("/floors/{id:guid}/plan", async (Guid id, IAppStore store, HttpContext ctx, CancellationToken ct) =>
        {
            var plan = await store.GetFloorPlanAsync(id, ct);
            if (plan is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable"; // URL carries ?v=PlanVersion
            ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            return Results.File(plan.Data, plan.ContentType);
        });

        api.MapGet("/day", async (string? date, Guid? floorId, CurrentUserAccessor current, BookingService bookings, IAppStore store, OfficeClock clock, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var day = Slots.TryParseDate(date, out var d) ? d : clock.Today;
            var desks = await bookings.GetDayAsync(day, floorId, ct);
            var all = desks.SelectMany(x => x.Bookings).ToList();
            var people = (await store.GetUsersAsync(all.SelectMany(b => new[] { b.UserId, b.CreatedByUserId }).Distinct(), ct)).ToDictionary(u => u.Id);
            var now = clock.Now;
            return Results.Ok(new
            {
                date = day.ToString("yyyy-MM-dd"),
                desks = desks.Select(x => ToDto(x.Desk, null) with
                {
                    // Guests see that a desk is permanently assigned, but not to whom.
                    PermanentUser = x.PermanentUser is null ? null : (me.IsGuest && x.PermanentUser.Id != me.Id ? new PersonDto(Guid.Empty, "fest vergeben") : new PersonDto(x.PermanentUser.Id, x.PermanentUser.DisplayName)),
                }),
                bookings = all.Select(b => ToDto(b, me, people, null, now)),
            });
        });

        api.MapPost("/bookings/preview", async (BookingRequestDto dto, CurrentUserAccessor current, BookingService bookings, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var preview = await bookings.PreviewAsync(me, dto.ToRequest(), ct);
            return Results.Ok(new
            {
                person = new PersonDto(preview.Person.Id, preview.Person.DisplayName),
                desk = preview.Desk.Name,
                freeCount = preview.FreeCount,
                occurrences = preview.Occurrences.Select(o => new OccurrenceDto(o.Start, o.End, o.Conflict)),
            });
        });

        api.MapPost("/bookings", async (BookingRequestDto dto, CurrentUserAccessor current, BookingService bookings, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var result = await bookings.CreateAsync(me, dto.ToRequest(), ct);
            return Results.Ok(new
            {
                created = result.Created.Select(b => new { b.Id, b.Start, b.End }),
                skipped = result.Skipped.Select(o => new OccurrenceDto(o.Start, o.End, o.Conflict)),
                seriesId = result.SeriesId,
                mailSent = result.MailSent,
            });
        });

        api.MapGet("/bookings/mine", async (CurrentUserAccessor current, IAppStore store, OfficeClock clock, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var now = clock.Now;
            var from = clock.Today.ToDateTime(TimeOnly.MinValue);
            var list = (await store.GetBookingsAsync(new BookingQuery(From: from, UserId: me.Id), ct))
                .Concat(await store.GetBookingsAsync(new BookingQuery(From: from, CreatedByUserId: me.Id), ct))
                .DistinctBy(b => b.Id).OrderBy(b => b.Start).ToList();
            var people = (await store.GetUsersAsync(list.SelectMany(b => new[] { b.UserId, b.CreatedByUserId }).Distinct(), ct)).ToDictionary(u => u.Id);
            var desks = (await store.GetDesksAsync(null, ct)).ToDictionary(d => d.Id);
            return list.Select(b => ToDto(b, me, people, desks, now));
        });

        api.MapDelete("/bookings/{id:guid}", async (Guid id, CurrentUserAccessor current, BookingService bookings, CancellationToken ct) =>
        {
            await bookings.CancelAsync(await current.RequireAsync(ct), id, ct);
            return Results.Ok();
        });

        api.MapDelete("/series/{id:guid}", async (Guid id, string? from, CurrentUserAccessor current, BookingService bookings, CancellationToken ct) =>
        {
            DateOnly? fromDate = Slots.TryParseDate(from, out var f) ? f : null;
            var count = await bookings.CancelSeriesAsync(await current.RequireAsync(ct), id, fromDate, ct);
            return Results.Ok(new { cancelled = count });
        });

        api.MapGet("/users/search", async (string? q, UserService users, CancellationToken ct) =>
            (await users.SearchAsync(q, 15, ct)).Select(u => new { u.Id, name = u.DisplayName, u.Email, u.IsGuest }))
            .RequireAuthorization(Policies.Employee);

        api.MapGet("/checkin", async (CurrentUserAccessor current, CheckInService checkIns, IAppStore store, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var s = await checkIns.GetStatusAsync(me, ct);
            var desks = (await store.GetDesksAsync(null, ct)).ToDictionary(d => d.Id);
            var people = new Dictionary<Guid, AppUser> { [me.Id] = me };
            return Results.Ok(new
            {
                needsCheckIn = s.NeedsCheckIn,
                active = ToDto(s.Active),
                todayBookings = s.TodayBookings.Select(b => ToDto(b, me, people, desks, s.Now)),
                declaration = new { s.Declaration.Version, s.Declaration.Content },
                freeDesks = s.FreeDesksNow.Select(d => new { d.Id, d.Name, d.FloorId, d.Description }),
                now = s.Now,
            });
        });

        api.MapPost("/checkin", async (CheckInRequestDto dto, CurrentUserAccessor current, CheckInService checkIns, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            TimeOnly? until = null;
            if (!string.IsNullOrEmpty(dto.Until))
                until = Slots.TryParseTime(dto.Until, out var u) ? u : throw new AppValidationException("Ungültige Zeit.");
            var (checkIn, booking, mailSent) = await checkIns.CheckInAsync(me, new CheckInRequest(dto.DeclarationVersion, dto.DeskId, until, dto.Source ?? "app"), ct);
            return Results.Ok(new { checkIn = ToDto(checkIn), bookingId = booking?.Id, mailSent });
        });

        api.MapPost("/checkout", async (CheckOutRequestDto dto, CurrentUserAccessor current, CheckInService checkIns, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var c = await checkIns.CheckOutAsync(me, dto.ReleaseDesk, ct);
            return Results.Ok(new { checkIn = ToDto(c) });
        });
    }
}

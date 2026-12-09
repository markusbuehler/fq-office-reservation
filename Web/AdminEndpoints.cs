using System.Globalization;
using System.Text;
using FqOfficeReservation.Application;
using FqOfficeReservation.Domain;

namespace FqOfficeReservation.Web;

public sealed record AdminUserCreateDto(string? Email, string? Name, bool HasKey, bool IsAdmin);
public sealed record AdminUserUpdateDto(string? Name, bool HasKey, bool IsAdmin, bool IsActive);
public sealed record FloorEditDto(string? Name, int SortOrder);
public sealed record DeskEditDto(Guid? Id, string? Name, string? Description, double X, double Y, double Width, double Height, bool IsActive, Guid? PermanentUserId);
public sealed record DeskLayoutDto(List<DeskEditDto> Desks, bool CancelAffectedBookings);
public sealed record TextEditDto(string? Content);

public static class AdminEndpoints
{
    private const long MaxPlanBytes = 8 * 1024 * 1024;

    private static string? DetectImageType(byte[] data)
    {
        if (data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return "image/png";
        if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "image/jpeg";
        if (data.Length > 12 && Encoding.ASCII.GetString(data, 0, 4) == "RIFF" && Encoding.ASCII.GetString(data, 8, 4) == "WEBP") return "image/webp";
        return null;
    }

    public static void MapAdminEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);

        // ---- Users ----
        admin.MapGet("/users", async (IAppStore store, CancellationToken ct) =>
            (await store.GetUsersAsync(ct)).Select(UserDto.From));

        admin.MapPost("/users", async (AdminUserCreateDto dto, IAppStore store, UserService users, CancellationToken ct) =>
        {
            if (!UserService.IsValidEmail(dto.Email)) throw new AppValidationException("Bitte eine gültige E-Mail-Adresse angeben.");
            if (string.IsNullOrWhiteSpace(dto.Name)) throw new AppValidationException("Bitte einen Namen angeben.");
            if (await store.FindUserByEmailAsync(UserService.NormalizeEmail(dto.Email!), ct) is not null)
                throw new AppValidationException("Diese E-Mail-Adresse existiert bereits.");
            var user = await users.EnsurePersonAsync(dto.Email!, dto.Name, ct);
            user.HasKey = dto.HasKey;
            user.IsAdmin = dto.IsAdmin;
            await store.SaveUserAsync(user, ct);
            return UserDto.From(user);
        });

        admin.MapPut("/users/{id:guid}", async (Guid id, AdminUserUpdateDto dto, IAppStore store, CurrentUserAccessor current, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            var user = await store.GetUserAsync(id, ct) ?? throw new AppNotFoundException("Benutzer nicht gefunden.");
            if (user.Id == me.Id && (!dto.IsAdmin || !dto.IsActive))
                throw new AppValidationException("Du kannst dir die Admin-Rechte nicht selbst entziehen.");
            if (!string.IsNullOrWhiteSpace(dto.Name)) user.DisplayName = dto.Name.Trim();
            user.HasKey = dto.HasKey;
            user.IsAdmin = dto.IsAdmin;
            user.IsActive = dto.IsActive;
            await store.SaveUserAsync(user, ct);
            return UserDto.From(user);
        });

        // ---- Floors ----
        admin.MapPost("/floors", async (FloorEditDto dto, IAppStore store, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Name)) throw new AppValidationException("Bitte einen Namen angeben.");
            var floor = new Floor { Name = dto.Name.Trim(), SortOrder = dto.SortOrder };
            await store.SaveFloorAsync(floor, ct);
            return ApiEndpoints.ToDto(floor);
        });

        admin.MapPut("/floors/{id:guid}", async (Guid id, FloorEditDto dto, IAppStore store, CancellationToken ct) =>
        {
            var floor = await store.GetFloorAsync(id, ct) ?? throw new AppNotFoundException();
            if (string.IsNullOrWhiteSpace(dto.Name)) throw new AppValidationException("Bitte einen Namen angeben.");
            floor.Name = dto.Name.Trim();
            floor.SortOrder = dto.SortOrder;
            await store.SaveFloorAsync(floor, ct);
            return ApiEndpoints.ToDto(floor);
        });

        admin.MapDelete("/floors/{id:guid}", async (Guid id, IAppStore store, OfficeClock clock, CancellationToken ct) =>
        {
            var desks = await store.GetDesksAsync(id, ct);
            var now = clock.Now;
            foreach (var d in desks)
                if ((await store.GetBookingsAsync(new BookingQuery(From: now, DeskId: d.Id), ct)).Count > 0)
                    throw new AppValidationException($"Pult {d.Name} hat noch zukünftige Reservationen. Bitte zuerst die Pulte entfernen.");
            if ((await store.GetFloorsAsync(ct)).Count <= 1) throw new AppValidationException("Der letzte Bereich kann nicht gelöscht werden.");
            await store.DeleteFloorAsync(id, ct);
            return Results.Ok();
        });

        admin.MapPut("/floors/{id:guid}/plan", async (Guid id, IFormFile file, IAppStore store, CancellationToken ct) =>
        {
            _ = await store.GetFloorAsync(id, ct) ?? throw new AppNotFoundException();
            if (file.Length == 0 || file.Length > MaxPlanBytes) throw new AppValidationException("Das Bild muss kleiner als 8 MB sein.");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var data = ms.ToArray();
            var type = DetectImageType(data) ?? throw new AppValidationException("Bitte ein PNG-, JPG- oder WebP-Bild hochladen (PDF bitte vorher als Bild exportieren).");
            await store.SetFloorPlanAsync(id, new FloorPlanImage { FloorId = id, Data = data, ContentType = type }, ct);
            return ApiEndpoints.ToDto((await store.GetFloorAsync(id, ct))!);
        }).DisableAntiforgery(); // protected by the X-CSRF header check

        admin.MapDelete("/floors/{id:guid}/plan", async (Guid id, IAppStore store, CancellationToken ct) =>
        {
            await store.SetFloorPlanAsync(id, null, ct);
            return Results.Ok();
        });

        admin.MapGet("/floors/{id:guid}/desks", async (Guid id, IAppStore store, CancellationToken ct) =>
            (await store.GetDesksAsync(id, ct)).Select(d => new DeskEditDto(d.Id, d.Name, d.Description, d.X, d.Y, d.Width, d.Height, d.IsActive, d.PermanentUserId)));

        admin.MapPut("/floors/{id:guid}/desks", async (Guid id, DeskLayoutDto dto, IAppStore store, OfficeClock clock,
            BookingService bookings, CurrentUserAccessor current, CancellationToken ct) =>
        {
            var me = await current.RequireAsync(ct);
            _ = await store.GetFloorAsync(id, ct) ?? throw new AppNotFoundException();
            var existing = (await store.GetDesksAsync(id, ct)).ToDictionary(d => d.Id);
            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var save = new List<Desk>();
            foreach (var e in dto.Desks)
            {
                var name = e.Name?.Trim() ?? "";
                if (name.Length is 0 or > 40) throw new AppValidationException("Jedes Pult braucht einen Namen (max. 40 Zeichen).");
                if (!names.Add(name)) throw new AppValidationException($"Der Pultname «{name}» kommt mehrfach vor.");
                if (e.PermanentUserId is { } pu && await store.GetUserAsync(pu, ct) is null) throw new AppValidationException($"Unbekannte Person bei Pult {name}.");
                var desk = e.Id is { } did && existing.TryGetValue(did, out var found) ? found : new Desk { FloorId = id };
                desk.Name = name;
                desk.Description = string.IsNullOrWhiteSpace(e.Description) ? null : e.Description.Trim();
                desk.Width = Math.Clamp(e.Width, 1, 50);
                desk.Height = Math.Clamp(e.Height, 1, 50);
                desk.X = Math.Clamp(e.X, 0, 100 - desk.Width);
                desk.Y = Math.Clamp(e.Y, 0, 100 - desk.Height);
                desk.IsActive = e.IsActive;
                desk.PermanentUserId = e.PermanentUserId;
                save.Add(desk);
            }
            var keep = save.Select(d => d.Id).ToHashSet();
            var delete = existing.Keys.Where(k => !keep.Contains(k)).ToList();

            // Future bookings that would become invalid: deleted, deactivated or permanently assigned desks.
            var now = clock.Now;
            var affected = new List<Booking>();
            foreach (var d in save.Where(d => !d.IsActive || d.PermanentUserId is not null).Select(d => d.Id).Concat(delete))
                affected.AddRange(await store.GetBookingsAsync(new BookingQuery(From: now, DeskId: d), ct));
            if (affected.Count > 0 && !dto.CancelAffectedBookings)
                return Results.Conflict(new
                {
                    error = $"{affected.Count} zukünftige Reservation(en) betreffen entfernte, deaktivierte oder fest vergebene Pulte. Sie werden storniert und die Personen per E-Mail informiert.",
                    affected = affected.Count,
                });
            if (affected.Count > 0) await bookings.CancelOrShortenAsync(me, affected, notify: true, ct);

            await store.SaveDesksAsync(save, delete, ct);
            return Results.Ok(new { saved = save.Count, deleted = delete.Count, cancelled = affected.Count });
        });

        // ---- Texts ----
        admin.MapGet("/texts", async (TextService texts, CancellationToken ct) =>
        {
            var list = new List<CurrentText>();
            foreach (var key in TextKeys.All) list.Add(await texts.GetAsync(key, ct));
            return list;
        });

        admin.MapPut("/texts/{key}", async (string key, TextEditDto dto, TextService texts, CurrentUserAccessor current, CancellationToken ct) =>
            await texts.SaveAsync(key, dto.Content ?? "", (await current.RequireAsync(ct)).Id, ct));

        // ---- Presence ----
        admin.MapGet("/presence", async (string? from, string? to, CheckInService checkIns, IAppStore store, OfficeClock clock, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, clock);
            var entries = await checkIns.GetPresenceAsync(f, t, ct);
            var desks = (await store.GetDesksAsync(null, ct)).ToDictionary(d => d.Id);
            return entries.Select(e => new
            {
                user = new { e.User.Id, name = e.User.DisplayName, e.User.Email, e.User.IsGuest, e.User.HasKey },
                checkIn = ApiEndpoints.ToDto(e.CheckIn),
                bookings = e.Bookings.Select(b => new { b.Id, b.Start, b.End, desk = desks.TryGetValue(b.DeskId, out var d) ? d.Name : "?" }),
            });
        });

        admin.MapGet("/presence.csv", async (string? from, string? to, CheckInService checkIns, IAppStore store, OfficeClock clock, CancellationToken ct) =>
        {
            var (f, t) = Range(from, to, clock);
            var entries = await checkIns.GetPresenceAsync(f, t, ct);
            var desks = (await store.GetDesksAsync(null, ct)).ToDictionary(d => d.Id);
            var sb = new StringBuilder("Datum;Name;E-Mail;Gast;Schlüssel;Check-in;Check-out;Pult;Reservation\r\n");
            static string Q(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
            foreach (var e in entries)
            {
                var day = e.CheckIn?.CheckedInAt ?? e.Bookings.Min(b => b.Start);
                sb.Append(string.Join(';',
                    day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Q(e.User.DisplayName), Q(e.User.Email),
                    e.User.IsGuest ? "ja" : "nein", e.User.HasKey ? "ja" : "nein",
                    e.CheckIn?.CheckedInAt.ToString("HH:mm") ?? "", e.CheckIn?.CheckedOutAt?.ToString("HH:mm") ?? "",
                    Q(string.Join(", ", e.Bookings.Select(b => desks.TryGetValue(b.DeskId, out var d) ? d.Name : "?").Distinct())),
                    Q(string.Join(", ", e.Bookings.Select(b => $"{b.Start:HH:mm}-{b.End:HH:mm}"))))).Append("\r\n");
            }
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", $"anwesenheit_{f:yyyy-MM-dd}_{t:yyyy-MM-dd}.csv");
        });

        admin.MapGet("/checkin-url", (IAppLinks links) => Results.Ok(new { url = $"{links.BaseUrl}/checkin?src=qr" }));
    }

    private static (DateOnly From, DateOnly To) Range(string? from, string? to, OfficeClock clock)
    {
        var f = Slots.TryParseDate(from, out var fd) ? fd : clock.Today;
        var t = Slots.TryParseDate(to, out var td) ? td : f;
        if (t < f) (f, t) = (t, f);
        if (t.DayNumber - f.DayNumber > 366) throw new AppValidationException("Der Zeitraum darf maximal ein Jahr umfassen.");
        return (f, t);
    }
}

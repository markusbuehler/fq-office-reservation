using System.Text.Json;
using FqOfficeReservation.Domain;

namespace FqOfficeReservation.Application;

/// <summary>
/// Thread-safe in-memory store for demo mode and local tests. Data is lost on restart.
/// Returns deep copies so callers cannot mutate stored state by accident (same contract as the EF store).
/// </summary>
public sealed class InMemoryAppStore : IAppStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, AppUser> _users = [];
    private readonly Dictionary<Guid, Floor> _floors = [];
    private readonly Dictionary<Guid, FloorPlanImage> _plans = [];
    private readonly Dictionary<Guid, Desk> _desks = [];
    private readonly Dictionary<Guid, Booking> _bookings = [];
    private readonly Dictionary<Guid, BookingSeries> _series = [];
    private readonly Dictionary<Guid, CheckIn> _checkIns = [];
    private readonly List<TextDocument> _texts = [];

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value))!;
    private static List<T> CopyAll<T>(IEnumerable<T> values) => values.Select(Copy).ToList();

    private T Locked<T>(Func<T> action)
    {
        lock (_gate) return action();
    }

    private Task Run(Action action)
    {
        lock (_gate) action();
        return Task.CompletedTask;
    }

    public Task<AppUser?> GetUserAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _users.TryGetValue(id, out var u) ? Copy(u) : null));

    public Task<AppUser?> FindUserByEmailAsync(string email, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _users.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)) is { } u ? Copy(u) : null));

    public Task<AppUser?> FindUserByEntraIdAsync(string objectId, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _users.Values.FirstOrDefault(u => u.EntraObjectId == objectId) is { } u ? Copy(u) : null));

    public Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AppUser>>(Locked(() => CopyAll(_users.Values.OrderBy(u => u.DisplayName))));

    public Task<IReadOnlyList<AppUser>> GetUsersAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var set = ids.ToHashSet();
        return Task.FromResult<IReadOnlyList<AppUser>>(Locked(() => CopyAll(_users.Values.Where(u => set.Contains(u.Id)))));
    }

    public Task SaveUserAsync(AppUser user, CancellationToken ct = default) => Run(() =>
    {
        if (_users.Values.Any(u => u.Id != user.Id && string.Equals(u.Email, user.Email, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("E-mail address already in use.");
        _users[user.Id] = Copy(user);
    });

    public Task<IReadOnlyList<Floor>> GetFloorsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Floor>>(Locked(() => CopyAll(_floors.Values.OrderBy(f => f.SortOrder).ThenBy(f => f.Name))));

    public Task<Floor?> GetFloorAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _floors.TryGetValue(id, out var f) ? Copy(f) : null));

    public Task SaveFloorAsync(Floor floor, CancellationToken ct = default) => Run(() => _floors[floor.Id] = Copy(floor));

    public Task DeleteFloorAsync(Guid id, CancellationToken ct = default) => Run(() =>
    {
        _floors.Remove(id);
        _plans.Remove(id);
        foreach (var desk in _desks.Values.Where(d => d.FloorId == id).ToList())
            _desks.Remove(desk.Id);
    });

    public Task<FloorPlanImage?> GetFloorPlanAsync(Guid floorId, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _plans.TryGetValue(floorId, out var p) ? Copy(p) : null));

    public Task SetFloorPlanAsync(Guid floorId, FloorPlanImage? image, CancellationToken ct = default) => Run(() =>
    {
        if (!_floors.TryGetValue(floorId, out var floor)) return;
        if (image is null)
            _plans.Remove(floorId);
        else
            _plans[floorId] = Copy(image);
        floor.HasPlan = image is not null;
        floor.PlanVersion++;
    });

    public Task<IReadOnlyList<Desk>> GetDesksAsync(Guid? floorId = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Desk>>(Locked(() => CopyAll(_desks.Values
            .Where(d => floorId is null || d.FloorId == floorId)
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))));

    public Task<Desk?> GetDeskAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _desks.TryGetValue(id, out var d) ? Copy(d) : null));

    public Task SaveDesksAsync(IReadOnlyList<Desk> desks, IReadOnlyList<Guid> deleteIds, CancellationToken ct = default) => Run(() =>
    {
        foreach (var id in deleteIds) _desks.Remove(id);
        foreach (var desk in desks) _desks[desk.Id] = Copy(desk);
    });

    public Task<IReadOnlyList<Booking>> GetBookingsAsync(BookingQuery q, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Booking>>(Locked(() => CopyAll(Filter(q).OrderBy(b => b.Start))));

    private IEnumerable<Booking> Filter(BookingQuery q) => _bookings.Values.Where(b =>
        (q.IncludeCancelled || b.Status == BookingStatus.Active) &&
        (q.From is null || b.End > q.From) &&
        (q.To is null || b.Start < q.To) &&
        (q.DeskId is null || b.DeskId == q.DeskId) &&
        (q.UserId is null || b.UserId == q.UserId) &&
        (q.CreatedByUserId is null || b.CreatedByUserId == q.CreatedByUserId) &&
        (q.SeriesId is null || b.SeriesId == q.SeriesId));

    public Task<Booking?> GetBookingAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _bookings.TryGetValue(id, out var b) ? Copy(b) : null));

    public Task<BookingWriteResult> AddBookingsAsync(BookingSeries? series, IReadOnlyList<Booking> candidates, CancellationToken ct = default) =>
        Task.FromResult(Locked(() =>
        {
            if (candidates.Count == 0) return new BookingWriteResult([], []);
            var from = candidates.Min(c => c.Start);
            var to = candidates.Max(c => c.End);
            var desks = candidates.Select(c => c.DeskId).ToHashSet();
            var users = candidates.Select(c => c.UserId).ToHashSet();
            var existing = _bookings.Values.Where(b => b.Status == BookingStatus.Active && b.Start < to && b.End > from &&
                (desks.Contains(b.DeskId) || users.Contains(b.UserId))).ToList();
            var conflicts = ConflictChecker.Find(candidates, existing);
            var conflictIds = conflicts.Select(c => c.Candidate.Id).ToHashSet();
            var added = candidates.Where(c => !conflictIds.Contains(c.Id)).ToList();
            if (series is not null && added.Count > 0) _series[series.Id] = Copy(series);
            foreach (var booking in added) _bookings[booking.Id] = Copy(booking);
            return new BookingWriteResult(CopyAll(added), conflicts);
        }));

    public Task UpdateBookingsAsync(IReadOnlyList<Booking> bookings, CancellationToken ct = default) => Run(() =>
    {
        foreach (var b in bookings) _bookings[b.Id] = Copy(b);
    });

    public Task<BookingSeries?> GetSeriesAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _series.TryGetValue(id, out var s) ? Copy(s) : null));

    public Task<IReadOnlyList<CheckIn>> GetCheckInsAsync(DateTime from, DateTime to, Guid? userId = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CheckIn>>(Locked(() => CopyAll(_checkIns.Values
            .Where(c => c.CheckedInAt >= from && c.CheckedInAt < to && (userId is null || c.UserId == userId))
            .OrderBy(c => c.CheckedInAt))));

    public Task SaveCheckInAsync(CheckIn checkIn, CancellationToken ct = default) => Run(() => _checkIns[checkIn.Id] = Copy(checkIn));

    public Task<TextDocument?> GetLatestTextAsync(string key, CancellationToken ct = default) =>
        Task.FromResult(Locked(() => _texts.Where(t => t.Key == key).OrderByDescending(t => t.Version).FirstOrDefault() is { } t ? Copy(t) : null));

    public Task AddTextVersionAsync(TextDocument document, CancellationToken ct = default) => Run(() => _texts.Add(Copy(document)));
}

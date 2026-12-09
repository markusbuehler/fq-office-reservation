using FqOfficeReservation.Domain;

namespace FqOfficeReservation.Application;

public sealed record BookingQuery(
    DateTime? From = null,
    DateTime? To = null,
    Guid? DeskId = null,
    Guid? UserId = null,
    Guid? CreatedByUserId = null,
    Guid? SeriesId = null,
    bool IncludeCancelled = false);

public sealed record BookingWriteResult(IReadOnlyList<Booking> Added, IReadOnlyList<BookingConflict> Conflicts);

/// <summary>
/// Persistence boundary. Implemented by the EF Core store (Azure SQL) and an in-memory store (demo/tests).
/// Implementations must not hand out tracked/shared instances: callers may mutate returned objects freely
/// and persist them with the Save/Update methods.
/// </summary>
public interface IAppStore
{
    // Users
    Task<AppUser?> GetUserAsync(Guid id, CancellationToken ct = default);
    Task<AppUser?> FindUserByEmailAsync(string email, CancellationToken ct = default);
    Task<AppUser?> FindUserByEntraIdAsync(string objectId, CancellationToken ct = default);
    Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AppUser>> GetUsersAsync(IEnumerable<Guid> ids, CancellationToken ct = default);
    Task SaveUserAsync(AppUser user, CancellationToken ct = default);

    // Floors
    Task<IReadOnlyList<Floor>> GetFloorsAsync(CancellationToken ct = default);
    Task<Floor?> GetFloorAsync(Guid id, CancellationToken ct = default);
    Task SaveFloorAsync(Floor floor, CancellationToken ct = default);
    Task DeleteFloorAsync(Guid id, CancellationToken ct = default);
    Task<FloorPlanImage?> GetFloorPlanAsync(Guid floorId, CancellationToken ct = default);
    /// <summary>Stores or (with null) removes the plan image and updates the floor's HasPlan/PlanVersion.</summary>
    Task SetFloorPlanAsync(Guid floorId, FloorPlanImage? image, CancellationToken ct = default);

    // Desks
    Task<IReadOnlyList<Desk>> GetDesksAsync(Guid? floorId = null, CancellationToken ct = default);
    Task<Desk?> GetDeskAsync(Guid id, CancellationToken ct = default);
    /// <summary>Inserts/updates the given desks and deletes the ones listed in <paramref name="deleteIds"/>.</summary>
    Task SaveDesksAsync(IReadOnlyList<Desk> desks, IReadOnlyList<Guid> deleteIds, CancellationToken ct = default);

    // Bookings
    Task<IReadOnlyList<Booking>> GetBookingsAsync(BookingQuery query, CancellationToken ct = default);
    Task<Booking?> GetBookingAsync(Guid id, CancellationToken ct = default);
    /// <summary>
    /// Atomically re-checks conflicts against stored active bookings and inserts every candidate without conflict
    /// (plus the series, if given and at least one booking was added).
    /// </summary>
    Task<BookingWriteResult> AddBookingsAsync(BookingSeries? series, IReadOnlyList<Booking> candidates, CancellationToken ct = default);
    Task UpdateBookingsAsync(IReadOnlyList<Booking> bookings, CancellationToken ct = default);
    Task<BookingSeries?> GetSeriesAsync(Guid id, CancellationToken ct = default);

    // Check-ins
    Task<IReadOnlyList<CheckIn>> GetCheckInsAsync(DateTime from, DateTime to, Guid? userId = null, CancellationToken ct = default);
    Task SaveCheckInAsync(CheckIn checkIn, CancellationToken ct = default);

    // Texts
    Task<TextDocument?> GetLatestTextAsync(string key, CancellationToken ct = default);
    Task AddTextVersionAsync(TextDocument document, CancellationToken ct = default);
}

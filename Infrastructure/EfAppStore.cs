using System.Data;
using FqOfficeReservation.Application;
using FqOfficeReservation.Domain;
using Microsoft.EntityFrameworkCore;

namespace FqOfficeReservation.Infrastructure;

/// <summary>
/// EF Core implementation of <see cref="IAppStore"/> (Azure SQL). Reads are untracked and the change tracker is cleared
/// after every write, so callers can freely mutate and re-save returned objects.
/// </summary>
public sealed class EfAppStore(AppDbContext db) : IAppStore
{
    private async Task SaveAsync(CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    // ---- Users ----
    public Task<AppUser?> GetUserAsync(Guid id, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);

    public Task<AppUser?> FindUserByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == normalized, ct);
    }

    public Task<AppUser?> FindUserByEntraIdAsync(string objectId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.EntraObjectId == objectId, ct);

    public async Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default) =>
        await db.Users.AsNoTracking().OrderBy(u => u.DisplayName).ToListAsync(ct);

    public async Task<IReadOnlyList<AppUser>> GetUsersAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToListAsync(ct);
    }

    public async Task SaveUserAsync(AppUser user, CancellationToken ct = default)
    {
        user.Email = user.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Id == user.Id, ct)) db.Users.Update(user);
        else db.Users.Add(user);
        await SaveAsync(ct);
    }

    // ---- Floors ----
    public async Task<IReadOnlyList<Floor>> GetFloorsAsync(CancellationToken ct = default) =>
        await db.Floors.AsNoTracking().OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToListAsync(ct);

    public Task<Floor?> GetFloorAsync(Guid id, CancellationToken ct = default) =>
        db.Floors.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);

    public async Task SaveFloorAsync(Floor floor, CancellationToken ct = default)
    {
        if (await db.Floors.AnyAsync(f => f.Id == floor.Id, ct)) db.Floors.Update(floor);
        else db.Floors.Add(floor);
        await SaveAsync(ct);
    }

    public async Task DeleteFloorAsync(Guid id, CancellationToken ct = default)
    {
        await db.Floors.Where(f => f.Id == id).ExecuteDeleteAsync(ct); // desks and plan cascade
        db.ChangeTracker.Clear();
    }

    public Task<FloorPlanImage?> GetFloorPlanAsync(Guid floorId, CancellationToken ct = default) =>
        db.FloorPlans.AsNoTracking().FirstOrDefaultAsync(p => p.FloorId == floorId, ct);

    public async Task SetFloorPlanAsync(Guid floorId, FloorPlanImage? image, CancellationToken ct = default)
    {
        var floor = await db.Floors.FirstOrDefaultAsync(f => f.Id == floorId, ct);
        if (floor is null) return;
        var existing = await db.FloorPlans.FirstOrDefaultAsync(p => p.FloorId == floorId, ct);
        if (image is null)
        {
            if (existing is not null) db.FloorPlans.Remove(existing);
        }
        else if (existing is not null)
        {
            existing.Data = image.Data;
            existing.ContentType = image.ContentType;
        }
        else
        {
            db.FloorPlans.Add(new FloorPlanImage { FloorId = floorId, Data = image.Data, ContentType = image.ContentType });
        }
        floor.HasPlan = image is not null;
        floor.PlanVersion++;
        await SaveAsync(ct);
    }

    // ---- Desks ----
    public async Task<IReadOnlyList<Desk>> GetDesksAsync(Guid? floorId = null, CancellationToken ct = default)
    {
        var q = db.Desks.AsNoTracking();
        if (floorId is { } f) q = q.Where(d => d.FloorId == f);
        return await q.OrderBy(d => d.Name).ToListAsync(ct);
    }

    public Task<Desk?> GetDeskAsync(Guid id, CancellationToken ct = default) =>
        db.Desks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task SaveDesksAsync(IReadOnlyList<Desk> desks, IReadOnlyList<Guid> deleteIds, CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (deleteIds.Count > 0)
            {
                var del = deleteIds.ToList();
                await db.Desks.Where(d => del.Contains(d.Id)).ExecuteDeleteAsync(ct);
            }
            var ids = desks.Select(d => d.Id).ToList();
            var existing = (await db.Desks.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
            foreach (var d in desks)
            {
                if (existing.Contains(d.Id)) db.Desks.Update(d);
                else db.Desks.Add(d);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        });
    }

    // ---- Bookings ----
    public async Task<IReadOnlyList<Booking>> GetBookingsAsync(BookingQuery q, CancellationToken ct = default)
    {
        var query = db.Bookings.AsNoTracking();
        if (!q.IncludeCancelled) query = query.Where(b => b.Status == BookingStatus.Active);
        if (q.From is { } from) query = query.Where(b => b.End > from);
        if (q.To is { } to) query = query.Where(b => b.Start < to);
        if (q.DeskId is { } desk) query = query.Where(b => b.DeskId == desk);
        if (q.UserId is { } user) query = query.Where(b => b.UserId == user);
        if (q.CreatedByUserId is { } creator) query = query.Where(b => b.CreatedByUserId == creator);
        if (q.SeriesId is { } series) query = query.Where(b => b.SeriesId == series);
        return await query.OrderBy(b => b.Start).ToListAsync(ct);
    }

    public Task<Booking?> GetBookingAsync(Guid id, CancellationToken ct = default) =>
        db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);

    public async Task<BookingWriteResult> AddBookingsAsync(BookingSeries? series, IReadOnlyList<Booking> candidates, CancellationToken ct = default)
    {
        if (candidates.Count == 0) return new BookingWriteResult([], []);
        var from = candidates.Min(c => c.Start);
        var to = candidates.Max(c => c.End);
        var deskIds = candidates.Select(c => c.DeskId).Distinct().ToList();
        var userIds = candidates.Select(c => c.UserId).Distinct().ToList();

        // Serializable: the conflict check and the insert are atomic, so two people cannot grab the same slot.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var existing = await db.Bookings.AsNoTracking()
                .Where(b => b.Status == BookingStatus.Active && b.Start < to && b.End > from &&
                            (deskIds.Contains(b.DeskId) || userIds.Contains(b.UserId)))
                .ToListAsync(ct);
            var conflicts = ConflictChecker.Find(candidates, existing);
            var conflictIds = conflicts.Select(c => c.Candidate.Id).ToHashSet();
            var added = candidates.Where(c => !conflictIds.Contains(c.Id)).ToList();
            if (series is not null && added.Count > 0) db.Series.Add(series);
            db.Bookings.AddRange(added);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
            return new BookingWriteResult(added, conflicts);
        });
    }

    public async Task UpdateBookingsAsync(IReadOnlyList<Booking> bookings, CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        db.Bookings.UpdateRange(bookings);
        await SaveAsync(ct);
    }

    public Task<BookingSeries?> GetSeriesAsync(Guid id, CancellationToken ct = default) =>
        db.Series.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);

    // ---- Check-ins ----
    public async Task<IReadOnlyList<CheckIn>> GetCheckInsAsync(DateTime from, DateTime to, Guid? userId = null, CancellationToken ct = default)
    {
        var q = db.CheckIns.AsNoTracking().Where(c => c.CheckedInAt >= from && c.CheckedInAt < to);
        if (userId is { } u) q = q.Where(c => c.UserId == u);
        return await q.OrderBy(c => c.CheckedInAt).ToListAsync(ct);
    }

    public async Task SaveCheckInAsync(CheckIn checkIn, CancellationToken ct = default)
    {
        if (await db.CheckIns.AnyAsync(c => c.Id == checkIn.Id, ct)) db.CheckIns.Update(checkIn);
        else db.CheckIns.Add(checkIn);
        await SaveAsync(ct);
    }

    // ---- Texts ----
    public Task<TextDocument?> GetLatestTextAsync(string key, CancellationToken ct = default) =>
        db.Texts.AsNoTracking().Where(t => t.Key == key).OrderByDescending(t => t.Version).FirstOrDefaultAsync(ct);

    public async Task AddTextVersionAsync(TextDocument document, CancellationToken ct = default)
    {
        db.Texts.Add(document);
        await SaveAsync(ct);
    }
}

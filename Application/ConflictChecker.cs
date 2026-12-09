using FqOfficeReservation.Domain;

namespace FqOfficeReservation.Application;

public enum ConflictKind
{
    DeskTaken,
    PersonAlreadyBooked,
}

public sealed record BookingConflict(Booking Candidate, Booking Existing, ConflictKind Kind);

public static class ConflictChecker
{
    /// <summary>
    /// Returns a conflict for every candidate that overlaps an existing active booking on the same desk,
    /// or an existing active booking of the same person on another desk. Candidates are also checked against each other.
    /// </summary>
    public static IReadOnlyList<BookingConflict> Find(IReadOnlyList<Booking> candidates, IEnumerable<Booking> existing)
    {
        var accepted = existing.Where(b => b.Status == BookingStatus.Active).ToList();
        var conflicts = new List<BookingConflict>();
        foreach (var candidate in candidates.OrderBy(c => c.Start))
        {
            BookingConflict? conflict = null;
            foreach (var other in accepted)
            {
                if (other.Id == candidate.Id || !other.Overlaps(candidate.Start, candidate.End))
                    continue;
                if (other.DeskId == candidate.DeskId)
                {
                    conflict = new BookingConflict(candidate, other, ConflictKind.DeskTaken);
                    break;
                }
                if (other.UserId == candidate.UserId)
                {
                    conflict = new BookingConflict(candidate, other, ConflictKind.PersonAlreadyBooked);
                    break;
                }
            }
            if (conflict is null)
                accepted.Add(candidate);
            else
                conflicts.Add(conflict);
        }
        return conflicts;
    }
}

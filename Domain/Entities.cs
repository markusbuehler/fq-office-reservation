namespace FqOfficeReservation.Domain;

/// <summary>A person who can sign in or be booked for. Employees come from Entra ID, guests sign in via e-mail link.</summary>
public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool IsGuest { get; set; }
    /// <summary>Key holders do not need to check in when entering the office.</summary>
    public bool HasKey { get; set; }
    public bool IsAdmin { get; set; }
    public bool IsActive { get; set; } = true;
    public string? EntraObjectId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginUtc { get; set; }

    public bool NeedsCheckIn => !HasKey;
}

public sealed class Floor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public bool HasPlan { get; set; }
    /// <summary>Incremented whenever the plan image changes (cache busting).</summary>
    public int PlanVersion { get; set; }
}

public sealed class FloorPlanImage
{
    public Guid FloorId { get; set; }
    public byte[] Data { get; set; } = [];
    public string ContentType { get; set; } = "image/png";
}

public sealed class Desk
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FloorId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Position and size in percent of the floor plan (0–100).</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 8;
    public double Height { get; set; } = 6;
    public bool IsActive { get; set; } = true;
    /// <summary>If set, the desk is permanently reserved for this user and cannot be booked.</summary>
    public Guid? PermanentUserId { get; set; }
}

public enum BookingStatus
{
    Active = 0,
    Cancelled = 1,
}

/// <summary>A desk booking. Start and End are office-local times on a 30 minute grid, always on the same day.</summary>
public sealed class Booking
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeskId { get; set; }
    /// <summary>The person sitting at the desk.</summary>
    public Guid UserId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public Guid? SeriesId { get; set; }
    public BookingStatus Status { get; set; } = BookingStatus.Active;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CancelledUtc { get; set; }
    public Guid? CancelledByUserId { get; set; }

    public bool Overlaps(DateTime start, DateTime end) => Start < end && End > start;
}

public sealed class BookingSeries
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeskId { get; set; }
    public Guid UserId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int IntervalWeeks { get; set; } = 1;
    /// <summary>Bit mask of weekdays: bit (1 &lt;&lt; (int)DayOfWeek).</summary>
    public int DaysMask { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Registration of a person without key when entering the office.</summary>
public sealed class CheckIn
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public DateTime CheckedInAt { get; set; }
    public DateTime? CheckedOutAt { get; set; }
    /// <summary>Version of the declaration text the person accepted.</summary>
    public int DeclarationVersion { get; set; }
    public Guid? BookingId { get; set; }
    /// <summary>"qr" or "app".</summary>
    public string Source { get; set; } = "app";
}

/// <summary>Versioned, admin-editable text (check-in declaration, house rules).</summary>
public sealed class TextDocument
{
    public string Key { get; set; } = "";
    public int Version { get; set; }
    public string Content { get; set; } = "";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

public static class TextKeys
{
    public const string CheckInDeclaration = "checkin-declaration";
    public const string HouseRules = "house-rules";
    public static readonly string[] All = [CheckInDeclaration, HouseRules];
}

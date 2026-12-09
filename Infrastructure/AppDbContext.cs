using FqOfficeReservation.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FqOfficeReservation.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Floor> Floors => Set<Floor>();
    public DbSet<FloorPlanImage> FloorPlans => Set<FloorPlanImage>();
    public DbSet<Desk> Desks => Set<Desk>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingSeries> Series => Set<BookingSeries>();
    public DbSet<CheckIn> CheckIns => Set<CheckIn>();
    public DbSet<TextDocument> Texts => Set<TextDocument>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.ToTable("Users");
            e.Ignore(u => u.NeedsCheckIn);
            e.Property(u => u.Email).HasMaxLength(254).IsRequired();
            e.Property(u => u.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(u => u.EntraObjectId).HasMaxLength(64);
            e.HasIndex(u => u.Email).IsUnique();
            e.HasIndex(u => u.EntraObjectId);
        });

        b.Entity<Floor>(e =>
        {
            e.ToTable("Floors");
            e.Property(f => f.Name).HasMaxLength(100).IsRequired();
        });

        b.Entity<FloorPlanImage>(e =>
        {
            e.ToTable("FloorPlans");
            e.HasKey(p => p.FloorId);
            e.Property(p => p.ContentType).HasMaxLength(50).IsRequired();
            e.HasOne<Floor>().WithOne().HasForeignKey<FloorPlanImage>(p => p.FloorId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Desk>(e =>
        {
            e.ToTable("Desks");
            e.Property(d => d.Name).HasMaxLength(40).IsRequired();
            e.Property(d => d.Description).HasMaxLength(200);
            e.HasOne<Floor>().WithMany().HasForeignKey(d => d.FloorId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => d.FloorId);
        });

        // Bookings keep their history even if a desk is removed later, so no foreign keys to desks/users.
        b.Entity<Booking>(e =>
        {
            e.ToTable("Bookings");
            e.Property(x => x.Status).HasConversion<int>();
            e.HasIndex(x => new { x.DeskId, x.Start, x.End });
            e.HasIndex(x => new { x.UserId, x.Start });
            e.HasIndex(x => new { x.CreatedByUserId, x.Start });
            e.HasIndex(x => x.SeriesId);
        });

        b.Entity<BookingSeries>(e => e.ToTable("BookingSeries"));

        b.Entity<CheckIn>(e =>
        {
            e.ToTable("CheckIns");
            e.Property(c => c.Source).HasMaxLength(10);
            e.HasIndex(c => c.CheckedInAt);
            e.HasIndex(c => new { c.UserId, c.CheckedInAt });
        });

        b.Entity<TextDocument>(e =>
        {
            e.ToTable("Texts");
            e.HasKey(t => new { t.Key, t.Version });
            e.Property(t => t.Key).HasMaxLength(50);
        });
    }
}

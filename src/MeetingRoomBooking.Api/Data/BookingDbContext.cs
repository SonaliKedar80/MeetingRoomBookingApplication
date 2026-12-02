using MeetingRoomBooking.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace MeetingRoomBooking.Api.Data;

public class BookingDbContext(DbContextOptions<BookingDbContext> options) : DbContext(options)
{
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Booking> Bookings => Set<Booking>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQL Server datetime2 has no notion of "kind"; everything stored is UTC,
        // so stamp DateTimeKind.Utc on the way out (JSON then serialises with a trailing "Z").
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");

        modelBuilder.Entity<Room>(room =>
        {
            room.ToTable("Rooms");
            room.HasKey(r => r.Id).HasName("PK_Rooms");
            room.Property(r => r.Id).ValueGeneratedNever();
            room.Property(r => r.Name).HasMaxLength(100).IsRequired();
            room.HasIndex(r => r.Name).IsUnique().HasDatabaseName("UX_Rooms_Name");

            room.HasData(SeedData.Rooms);
        });

        modelBuilder.Entity<Booking>(booking =>
        {
            booking.ToTable("Bookings", t =>
            {
                t.HasCheckConstraint("CK_Bookings_EndAfterStart", "[EndTimeUtc] > [StartTimeUtc]");
                t.HasCheckConstraint("CK_Bookings_UserNameNotBlank", "LEN(LTRIM(RTRIM([UserName]))) > 0");
            });
            booking.HasKey(b => b.Id).HasName("PK_Bookings");

            booking.Property(b => b.UserName).HasMaxLength(100).IsRequired();
            booking.Property(b => b.StartTimeUtc).HasColumnType("datetime2(0)");
            booking.Property(b => b.EndTimeUtc).HasColumnType("datetime2(0)");
            booking.Property(b => b.CreatedAtUtc).HasColumnType("datetime2(3)");
            booking.Property(b => b.CancelledAtUtc).HasColumnType("datetime2(3)");

            booking.HasOne(b => b.Room)
                .WithMany(r => r.Bookings)
                .HasForeignKey(b => b.RoomId)
                .HasConstraintName("FK_Bookings_Rooms_RoomId")
                .OnDelete(DeleteBehavior.Restrict);

            // Serves both the overlap check (RoomId + time range) and the "bookings for a day" query.
            // Filtered to active rows so cancelled bookings never participate.
            booking.HasIndex(b => new { b.RoomId, b.StartTimeUtc })
                .HasDatabaseName("IX_Bookings_RoomId_StartTimeUtc_Active")
                .HasFilter("[IsCancelled] = 0")
                .IncludeProperties(b => new { b.EndTimeUtc, b.UserName });
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

using System.Data;
using MeetingRoomBooking.Api.Contracts;
using MeetingRoomBooking.Api.Data;
using MeetingRoomBooking.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace MeetingRoomBooking.Api.Services;

public abstract record CreateBookingResult
{
    public sealed record Created(BookingResponse Booking) : CreateBookingResult;
    public sealed record RoomNotFound(int RoomId) : CreateBookingResult;
    public sealed record Conflict(BookingResponse Existing) : CreateBookingResult;
}

public enum CancelBookingResult { Cancelled, AlreadyCancelled, NotFound }

public sealed class BookingService(BookingDbContext db, TimeProvider clock)
{
    public async Task<IReadOnlyList<RoomResponse>> GetRoomsAsync(CancellationToken ct) =>
        await db.Rooms.AsNoTracking()
            .OrderBy(r => r.Id)
            .Select(r => new RoomResponse(r.Id, r.Name, r.Capacity))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<BookingResponse>> GetActiveBookingsForDayAsync(DateOnly dayUtc, int? roomId, CancellationToken ct)
    {
        var from = dayUtc.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var query = db.Bookings.AsNoTracking()
            .Where(b => !b.IsCancelled && b.StartTimeUtc >= from);

        // DateOnly.MaxValue has no representable next midnight. Every datetime from that
        // midnight onward necessarily belongs to the requested final calendar day.
        if (dayUtc != DateOnly.MaxValue)
        {
            var to = from.AddDays(1);
            query = query.Where(b => b.StartTimeUtc < to);
        }

        if (roomId is not null) query = query.Where(b => b.RoomId == roomId);

        var bookings = await query
            .OrderBy(b => b.RoomId).ThenBy(b => b.StartTimeUtc)
            .ToListAsync(ct);
        return bookings.Select(ToResponse).ToList();
    }

    public async Task<BookingResponse?> GetBookingAsync(int id, CancellationToken ct)
    {
        var booking = await db.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);
        return booking is null ? null : ToResponse(booking);
    }

    /// <summary>
    /// Creates a booking with a database-enforced "no overlap" guarantee.
    ///
    /// Concurrency mechanism: inside a transaction we take an UPDATE lock on the target room's row in
    /// dbo.Rooms (UPDLOCK, HOLDLOCK, ROWLOCK). U locks are mutually exclusive, so every writer for the same
    /// room queues on that one row; the overlap check and the INSERT therefore run strictly one at a time per
    /// room, and the second of two simultaneous overlapping requests sees the first one's committed row and is
    /// rejected. Writers for different rooms lock different rows and run in parallel. Every create acquires
    /// that single lock first, so the pattern cannot deadlock with itself.
    /// </summary>
    public async Task<CreateBookingResult> CreateAsync(ValidatedBooking request, CancellationToken ct)
    {
        // With EnableRetryOnFailure, a user transaction must run inside the execution strategy
        // so that a transient failure retries the whole unit of work.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async Task<CreateBookingResult> () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            var lockedRoomIds = await db.Database
                .SqlQuery<int>($"SELECT [Id] AS [Value] FROM [dbo].[Rooms] WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [Id] = {request.RoomId}")
                .ToListAsync(ct);
            if (lockedRoomIds.Count == 0)
                return new CreateBookingResult.RoomNotFound(request.RoomId);

            // Half-open intervals [start, end): adjacent bookings (10:00-11:00 and 11:00-12:00) do not overlap.
            var clash = await db.Bookings.AsNoTracking()
                .Where(b => b.RoomId == request.RoomId
                            && !b.IsCancelled
                            && b.StartTimeUtc < request.EndTimeUtc
                            && b.EndTimeUtc > request.StartTimeUtc)
                .OrderBy(b => b.StartTimeUtc)
                .FirstOrDefaultAsync(ct);
            if (clash is not null)
                return new CreateBookingResult.Conflict(ToResponse(clash));

            var booking = new Booking
            {
                RoomId = request.RoomId,
                UserName = request.UserName,
                StartTimeUtc = request.StartTimeUtc,
                EndTimeUtc = request.EndTimeUtc,
                CreatedAtUtc = TruncateToMilliseconds(clock.GetUtcNow().UtcDateTime),
            };
            db.Bookings.Add(booking);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new CreateBookingResult.Created(ToResponse(booking));
        });
    }

    /// <summary>Soft-cancels a booking. Cancelling only frees time, so it needs no room lock.</summary>
    public async Task<CancelBookingResult> CancelAsync(int id, CancellationToken ct)
    {
        var now = TruncateToMilliseconds(clock.GetUtcNow().UtcDateTime);
        var updated = await db.Bookings
            .Where(b => b.Id == id && !b.IsCancelled)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.IsCancelled, true)
                .SetProperty(b => b.CancelledAtUtc, now), ct);

        if (updated == 1) return CancelBookingResult.Cancelled;
        return await db.Bookings.AnyAsync(b => b.Id == id, ct)
            ? CancelBookingResult.AlreadyCancelled
            : CancelBookingResult.NotFound;
    }

    // Audit columns are datetime2(3); truncate up front so the POST response matches what a later GET returns.
    private static DateTime TruncateToMilliseconds(DateTime value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    private static BookingResponse ToResponse(Booking b) =>
        new(b.Id, b.RoomId, b.UserName, b.StartTimeUtc, b.EndTimeUtc, b.CreatedAtUtc);
}

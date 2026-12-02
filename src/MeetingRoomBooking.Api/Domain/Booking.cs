namespace MeetingRoomBooking.Api.Domain;

/// <summary>
/// A reservation of a room for a half-open time range [StartTimeUtc, EndTimeUtc) on a single UTC calendar day.
/// All DateTime values are UTC (DateTimeKind.Utc is stamped by the DbContext on read).
/// </summary>
public class Booking
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }

    public required string UserName { get; set; }
    public DateTime StartTimeUtc { get; set; }
    public DateTime EndTimeUtc { get; set; }

    public bool IsCancelled { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
}

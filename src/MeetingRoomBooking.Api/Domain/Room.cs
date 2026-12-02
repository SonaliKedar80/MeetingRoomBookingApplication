namespace MeetingRoomBooking.Api.Domain;

public class Room
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int Capacity { get; set; }

    public List<Booking> Bookings { get; set; } = [];
}

using MeetingRoomBooking.Api.Domain;

namespace MeetingRoomBooking.Api.Data;

public static class SeedData
{
    public static readonly Room[] Rooms =
    [
        new() { Id = 1, Name = "Boardroom", Capacity = 12 },
        new() { Id = 2, Name = "Focus Room", Capacity = 4 },
        new() { Id = 3, Name = "Collaboration Hub", Capacity = 8 },
    ];
}

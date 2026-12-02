using System.Net;
using System.Net.Http.Json;
using MeetingRoomBooking.Api.Contracts;
using MeetingRoomBooking.Api.Tests.Infrastructure;

namespace MeetingRoomBooking.Api.Tests;

public sealed class RoomsEndpointTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task GetRooms_ReturnsTheThreeSeededRooms()
    {
        var response = await Client.GetAsync("/api/rooms", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rooms = await response.Content.ReadFromJsonAsync<List<RoomResponse>>(TestContext.Current.CancellationToken);
        Assert.Equal(
            [
                new RoomResponse(1, "Boardroom", 12),
                new RoomResponse(2, "Focus Room", 4),
                new RoomResponse(3, "Collaboration Hub", 8),
            ],
            rooms);
    }
}

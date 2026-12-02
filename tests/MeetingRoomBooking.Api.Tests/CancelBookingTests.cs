using System.Net;
using MeetingRoomBooking.Api.Tests.Infrastructure;

namespace MeetingRoomBooking.Api.Tests;

public sealed class CancelBookingTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Cancel_SoftCancelsTheBooking_AndHidesItFromTheDayView()
    {
        var ct = TestContext.Current.CancellationToken;
        var booking = await CreateBookingAsync(Boardroom, "10:00", "11:00");

        var response = await Client.DeleteAsync($"/api/bookings/{booking.Id}", ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var stored = Assert.Single(await BookingsInDatabaseAsync());
        Assert.True(stored.IsCancelled);
        Assert.NotNull(stored.CancelledAtUtc);
        Assert.Equal("[]", await Client.GetStringAsync($"/api/bookings?date={Day:yyyy-MM-dd}", ct));
    }

    [Fact]
    public async Task Cancel_FreesTheSlot_SoTheExactSameSlotCanBeBookedAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        var original = await CreateBookingAsync(Boardroom, "10:00", "11:00", "Alice");
        Assert.Equal(HttpStatusCode.Conflict, (await PostBookingAsync(Booking(Boardroom, "10:00", "11:00", "Bob"), ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/bookings/{original.Id}", ct)).StatusCode);
        var rebooked = await PostBookingAsync(Booking(Boardroom, "10:00", "11:00", "Bob"), ct);

        Assert.Equal(HttpStatusCode.Created, rebooked.StatusCode);
        var rows = await BookingsInDatabaseAsync();
        Assert.Equal(2, rows.Count);
        Assert.True(rows.Single(b => b.UserName == "Alice").IsCancelled);
        Assert.False(rows.Single(b => b.UserName == "Bob").IsCancelled);
    }

    [Fact]
    public async Task Cancel_IsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var booking = await CreateBookingAsync(Boardroom, "10:00", "11:00");

        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/bookings/{booking.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/bookings/{booking.Id}", ct)).StatusCode);
    }

    [Fact]
    public async Task Cancel_UnknownBooking_Returns404()
    {
        var response = await Client.DeleteAsync("/api/bookings/999999", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

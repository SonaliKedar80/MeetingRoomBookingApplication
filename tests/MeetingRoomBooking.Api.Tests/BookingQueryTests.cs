using System.Net;
using System.Net.Http.Json;
using MeetingRoomBooking.Api.Contracts;
using MeetingRoomBooking.Api.Tests.Infrastructure;

namespace MeetingRoomBooking.Api.Tests;

public sealed class BookingQueryTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task GetBookings_ReturnsOnlyActiveBookingsOnTheRequestedUtcDay()
    {
        var ct = TestContext.Current.CancellationToken;
        var nextDay = Day.AddDays(1);

        var kept = await CreateBookingAsync(Boardroom, "09:00", "10:00");
        var otherRoom = await CreateBookingAsync(FocusRoom, "00:00", "00:30");
        var cancelled = await CreateBookingAsync(CollaborationHub, "12:00", "13:00");
        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync($"/api/bookings/{cancelled.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await PostBookingAsync(Booking(Boardroom, "09:00", "10:00", day: nextDay), ct)).StatusCode);

        var bookings = await Client.GetFromJsonAsync<List<BookingResponse>>($"/api/bookings?date={Day:yyyy-MM-dd}", ct);

        Assert.Equal([kept.Id, otherRoom.Id], bookings!.Select(b => b.Id));
        Assert.All(bookings!, b => Assert.Equal(DateTimeKind.Utc, b.StartTimeUtc.Kind));
    }

    [Fact]
    public async Task GetBookings_CanBeFilteredByRoom()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateBookingAsync(Boardroom, "09:00", "10:00");
        var focus = await CreateBookingAsync(FocusRoom, "09:00", "10:00");

        var bookings = await Client.GetFromJsonAsync<List<BookingResponse>>(
            $"/api/bookings?date={Day:yyyy-MM-dd}&roomId={FocusRoom}", ct);

        Assert.Equal([focus.Id], bookings!.Select(b => b.Id));
    }

    [Fact]
    public async Task GetBookings_OnMaximumDateDoesNotOverflow()
    {
        var response = await Client.GetAsync("/api/bookings?date=9999-12-31", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<List<BookingResponse>>(TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task GetBookings_ReturnsTimesAsUtcIsoStrings()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateBookingAsync(Boardroom, "10:00", "11:00");

        var json = await Client.GetStringAsync($"/api/bookings?date={Day:yyyy-MM-dd}", ct);

        Assert.Contains("\"startTimeUtc\":\"2030-01-15T10:00:00Z\"", json);
        Assert.Contains("\"endTimeUtc\":\"2030-01-15T11:00:00Z\"", json);
    }

    [Theory]
    [InlineData("/api/bookings")]
    [InlineData("/api/bookings?date=")]
    [InlineData("/api/bookings?date=15-01-2030")]
    [InlineData("/api/bookings?date=2030-02-30")]
    public async Task GetBookings_WithMissingOrInvalidDate_Returns400(string url)
    {
        var response = await Client.GetAsync(url, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetBookingById_ReturnsBookingOr404()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = await CreateBookingAsync(Boardroom, "10:00", "11:00", "Dana");

        var found = await Client.GetFromJsonAsync<BookingResponse>($"/api/bookings/{created.Id}", ct);
        Assert.Equal(created, found);

        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/bookings/999999", ct)).StatusCode);
    }
}

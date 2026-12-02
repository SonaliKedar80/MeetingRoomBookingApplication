using System.Net;
using System.Net.Http.Json;
using MeetingRoomBooking.Api.Contracts;
using MeetingRoomBooking.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MeetingRoomBooking.Api.Tests;

public sealed class CreateBookingTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Create_ValidBooking_Returns201WithLocation_AndPersistsIt()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await PostBookingAsync(Booking(Boardroom, "10:00", "11:00", "  Alice  "), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<BookingResponse>(ct);
        Assert.Equal($"/api/bookings/{body!.Id}", response.Headers.Location?.AbsolutePath);
        Assert.Equal("Alice", body.UserName);

        var stored = Assert.Single(await BookingsInDatabaseAsync());
        Assert.Equal(Boardroom, stored.RoomId);
        Assert.Equal("Alice", stored.UserName);
        Assert.Equal(new DateTime(2030, 1, 15, 10, 0, 0, DateTimeKind.Utc), stored.StartTimeUtc);
        Assert.Equal(new DateTime(2030, 1, 15, 11, 0, 0, DateTimeKind.Utc), stored.EndTimeUtc);
        Assert.False(stored.IsCancelled);
    }

    [Theory]
    [InlineData("10:00", "11:00")] // identical
    [InlineData("10:30", "11:30")] // overlaps the end
    [InlineData("09:30", "10:30")] // overlaps the start
    [InlineData("10:15", "10:45")] // inside
    [InlineData("09:00", "12:00")] // surrounds
    public async Task Create_OverlappingBookingInSameRoom_Returns409_AndDoesNotPersist(string start, string end)
    {
        var ct = TestContext.Current.CancellationToken;
        var existing = await CreateBookingAsync(Boardroom, "10:00", "11:00", "Alice");

        var response = await PostBookingAsync(Booking(Boardroom, start, end, "Bob"), ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.Equal("Time slot already booked", problem!.Title);
        Assert.Contains("10:00 to 11:00 UTC", problem.Detail);

        var stored = Assert.Single(await BookingsInDatabaseAsync());
        Assert.Equal(existing.Id, stored.Id);
    }

    [Fact]
    public async Task Create_AdjacentBookings_AreBothAccepted_AndPersisted()
    {
        var ct = TestContext.Current.CancellationToken;

        var first = await PostBookingAsync(Booking(Boardroom, "10:00", "11:00"), ct);
        var after = await PostBookingAsync(Booking(Boardroom, "11:00", "12:00"), ct);
        var before = await PostBookingAsync(Booking(Boardroom, "09:00", "10:00"), ct);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, after.StatusCode);
        Assert.Equal(HttpStatusCode.Created, before.StatusCode);
        Assert.Equal(3, (await BookingsInDatabaseAsync()).Count(b => !b.IsCancelled));
    }

    [Fact]
    public async Task Create_SameTimeInDifferentRooms_IsAllowed()
    {
        await CreateBookingAsync(Boardroom, "10:00", "11:00");
        await CreateBookingAsync(FocusRoom, "10:00", "11:00");
        await CreateBookingAsync(CollaborationHub, "10:00", "11:00");

        Assert.Equal(3, (await BookingsInDatabaseAsync()).Select(b => b.RoomId).Distinct().Count());
    }

    [Fact]
    public async Task Create_LastSlotOfTheDayEndingAtMidnight_IsAllowed()
    {
        var response = await PostBookingAsync(new
        {
            roomId = Boardroom,
            userName = "Night Owl",
            startTimeUtc = "2030-01-15T23:00:00Z",
            endTimeUtc = "2030-01-16T00:00:00Z",
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public static TheoryData<string, string, string, string> InvalidTimeRanges => new()
    {
        { "end equals start", "2030-01-15T10:00:00Z", "2030-01-15T10:00:00Z", "endTimeUtc" },
        { "end before start", "2030-01-15T11:00:00Z", "2030-01-15T10:00:00Z", "endTimeUtc" },
        { "spans two UTC days", "2030-01-15T23:00:00Z", "2030-01-16T01:00:00Z", "endTimeUtc" },
        { "spans several days", "2030-01-15T10:00:00Z", "2030-01-17T10:00:00Z", "endTimeUtc" },
        { "start not UTC", "2030-01-15T12:00:00+02:00", "2030-01-15T11:00:00Z", "startTimeUtc" },
        { "end not UTC", "2030-01-15T10:00:00Z", "2030-01-15T07:00:00-05:00", "endTimeUtc" },
        { "seconds not allowed", "2030-01-15T10:00:30Z", "2030-01-15T11:00:00Z", "startTimeUtc" },
    };

    [Theory]
    [MemberData(nameof(InvalidTimeRanges))]
    public async Task Create_InvalidTimeRange_Returns400_AndDoesNotPersist(string _, string start, string end, string errorField)
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await PostBookingAsync(new { roomId = Boardroom, userName = "Alice", startTimeUtc = start, endTimeUtc = end }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ct);
        Assert.Contains(errorField, problem!.Errors.Keys);
        Assert.Empty(await BookingsInDatabaseAsync());
    }

    [Fact]
    public async Task Create_MissingFields_Returns400WithAllFieldErrors()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await PostBookingAsync(new { userName = "   " }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(ct);
        Assert.Equal(["endTimeUtc", "roomId", "startTimeUtc", "userName"], problem!.Errors.Keys.Order());
        Assert.Empty(await BookingsInDatabaseAsync());
    }

    [Fact]
    public async Task Create_ForUnknownRoom_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await PostBookingAsync(Booking(roomId: 42, "10:00", "11:00"), ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await BookingsInDatabaseAsync());
    }
}

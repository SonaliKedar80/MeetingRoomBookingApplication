using System.Net.Http.Json;
using MeetingRoomBooking.Api.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MeetingRoomBooking.Api.Tests.Infrastructure;

/// <summary>
/// Base for API tests. Every test starts with an empty dbo.Bookings table (rooms stay seeded).
/// Tests in the collection run sequentially, so resets never race with another test.
/// </summary>
[Collection(ApiCollection.Name)]
public abstract class ApiTestBase(ApiFactory factory) : IAsyncLifetime
{
    protected const int Boardroom = 1;
    protected const int FocusRoom = 2;
    protected const int CollaborationHub = 3;

    /// <summary>A fixed future UTC day so tests are independent of "today".</summary>
    protected static readonly DateOnly Day = new(2030, 1, 15);

    protected ApiFactory Factory { get; } = factory;
    protected HttpClient Client { get; } = factory.CreateClient();

    public async ValueTask InitializeAsync() => await Factory.ResetBookingsAsync();

    public ValueTask DisposeAsync()
    {
        Client.Dispose();
        return ValueTask.CompletedTask;
    }

    protected static string Utc(DateOnly day, string time) => $"{day:yyyy-MM-dd}T{time}:00Z";

    protected static object Booking(int roomId, string start, string end, string userName = "Alice", DateOnly? day = null) => new
    {
        roomId,
        userName,
        startTimeUtc = Utc(day ?? Day, start),
        endTimeUtc = Utc(day ?? Day, end),
    };

    protected Task<HttpResponseMessage> PostBookingAsync(object body, CancellationToken ct = default) =>
        Client.PostAsJsonAsync("/api/bookings", body, ct);

    protected async Task<BookingResponse> CreateBookingAsync(int roomId, string start, string end, string userName = "Alice")
    {
        var response = await PostBookingAsync(Booking(roomId, start, end, userName));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    /// <summary>Reads straight from the database (not through the API) to assert persisted state.</summary>
    protected async Task<List<Domain.Booking>> BookingsInDatabaseAsync()
    {
        await using var db = Factory.CreateDbContext();
        return await db.Bookings.AsNoTracking().OrderBy(b => b.Id).ToListAsync();
    }
}

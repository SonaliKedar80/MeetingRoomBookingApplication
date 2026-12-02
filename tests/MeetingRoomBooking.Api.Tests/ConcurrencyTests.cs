using System.Net;
using MeetingRoomBooking.Api.Tests.Infrastructure;

namespace MeetingRoomBooking.Api.Tests;

/// <summary>
/// Fires requests at the same instant against the real API and real SQL Server.
/// A shared TaskCompletionSource acts as a starting gate: every request is fully prepared on its
/// own thread-pool thread and then released together, so the requests genuinely race inside the server.
/// </summary>
public sealed class ConcurrencyTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task TwoSimultaneousOverlappingRequests_ExactlyOneSucceeds_AndOnlyOneIsPersisted()
    {
        var responses = await FireSimultaneouslyAsync(
            Booking(Boardroom, "10:00", "11:00", "Alice"),
            Booking(Boardroom, "10:30", "11:30", "Bob"));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        Assert.Single(await BookingsInDatabaseAsync(), b => !b.IsCancelled);
    }

    [Fact]
    public async Task ManySimultaneousRequestsForTheSameSlot_ExactlyOneSucceeds_RepeatedRounds()
    {
        // Repeat to make a lucky pass (no real overlap in timing) very unlikely.
        for (var round = 0; round < 10; round++)
        {
            await Factory.ResetBookingsAsync();

            var requests = Enumerable.Range(0, 12)
                .Select(i => Booking(Boardroom, "14:00", "15:00", $"User {i}"))
                .ToArray();
            var responses = await FireSimultaneouslyAsync(requests);

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(requests.Length - 1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            Assert.Single(await BookingsInDatabaseAsync(), b => !b.IsCancelled);
        }
    }

    [Fact]
    public async Task SimultaneousRequestsForDifferentRooms_AllSucceed()
    {
        var responses = await FireSimultaneouslyAsync(
            Booking(Boardroom, "10:00", "11:00"),
            Booking(FocusRoom, "10:00", "11:00"),
            Booking(CollaborationHub, "10:00", "11:00"));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(3, (await BookingsInDatabaseAsync()).Count);
    }

    [Fact]
    public async Task SimultaneousAdjacentRequestsInTheSameRoom_AllSucceed()
    {
        var responses = await FireSimultaneouslyAsync(
            Booking(Boardroom, "09:00", "10:00"),
            Booking(Boardroom, "10:00", "11:00"),
            Booking(Boardroom, "11:00", "12:00"));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(3, (await BookingsInDatabaseAsync()).Count);
    }

    private async Task<HttpResponseMessage[]> FireSimultaneouslyAsync(params object[] bodies)
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var ready = new CountdownEvent(bodies.Length);

        var tasks = bodies.Select(body => Task.Run(async () =>
        {
            var content = System.Net.Http.Json.JsonContent.Create(body);
            await content.LoadIntoBufferAsync(ct);
            ready.Signal();
            await gate.Task;
            return await Client.PostAsync("/api/bookings", content, ct);
        }, ct)).ToArray();

        ready.Wait(ct);   // every request is prepared and parked at the gate
        gate.SetResult(); // release them all at once
        return await Task.WhenAll(tasks);
    }
}

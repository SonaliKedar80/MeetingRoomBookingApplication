namespace MeetingRoomBooking.Api.Contracts;

public sealed record RoomResponse(int Id, string Name, int Capacity);

public sealed record BookingResponse(
    int Id,
    int RoomId,
    string UserName,
    DateTime StartTimeUtc,
    DateTime EndTimeUtc,
    DateTime CreatedAtUtc);

/// <summary>
/// Times are bound as DateTimeOffset so a non-UTC offset can be rejected explicitly
/// instead of being silently converted.
/// </summary>
public sealed record CreateBookingRequest(
    int? RoomId,
    string? UserName,
    DateTimeOffset? StartTimeUtc,
    DateTimeOffset? EndTimeUtc);

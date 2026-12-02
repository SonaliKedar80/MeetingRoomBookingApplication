using MeetingRoomBooking.Api.Contracts;

namespace MeetingRoomBooking.Api.Services;

public sealed record ValidatedBooking(int RoomId, string UserName, DateTime StartTimeUtc, DateTime EndTimeUtc);

public static class BookingValidator
{
    public const int UserNameMaxLength = 100;

    /// <summary>
    /// Validates request shape and time rules. Returns field errors (ProblemDetails "errors" shape) or a normalised booking.
    /// Rules:
    ///  - start/end are required and expressed in UTC (offset "Z" / +00:00)
    ///  - whole-minute precision
    ///  - end strictly after start
    ///  - the booking sits on one UTC calendar day (ending at exactly 00:00 the next day is allowed, e.g. 23:00-00:00)
    /// </summary>
    public static (ValidatedBooking? Booking, Dictionary<string, string[]> Errors) Validate(CreateBookingRequest request)
    {
        var errors = new Dictionary<string, List<string>>();
        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list)) errors[field] = list = [];
            list.Add(message);
        }

        if (request.RoomId is null or <= 0) Add("roomId", "A room must be selected.");

        var userName = request.UserName?.Trim();
        if (string.IsNullOrEmpty(userName)) Add("userName", "Your name is required.");
        else if (userName.Length > UserNameMaxLength) Add("userName", $"Name must be at most {UserNameMaxLength} characters.");

        ValidateTime(request.StartTimeUtc, "startTimeUtc", "Start time", Add);
        ValidateTime(request.EndTimeUtc, "endTimeUtc", "End time", Add);

        if (!errors.ContainsKey("startTimeUtc") && !errors.ContainsKey("endTimeUtc"))
        {
            var start = request.StartTimeUtc!.Value.UtcDateTime;
            var end = request.EndTimeUtc!.Value.UtcDateTime;

            if (end <= start)
                Add("endTimeUtc", "End time must be after start time.");
            else if (end.AddTicks(-1).Date != start.Date)
                Add("endTimeUtc", "A booking must start and end on the same UTC calendar day.");
        }

        if (errors.Count > 0)
            return (null, errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));

        return (new ValidatedBooking(
            request.RoomId!.Value,
            userName!,
            DateTime.SpecifyKind(request.StartTimeUtc!.Value.UtcDateTime, DateTimeKind.Utc),
            DateTime.SpecifyKind(request.EndTimeUtc!.Value.UtcDateTime, DateTimeKind.Utc)), []);
    }

    private static void ValidateTime(DateTimeOffset? value, string field, string label, Action<string, string> add)
    {
        if (value is null)
            add(field, $"{label} is required.");
        else if (value.Value.Offset != TimeSpan.Zero)
            add(field, $"{label} must be in UTC (use a \"Z\" or +00:00 offset).");
        else if (value.Value.Ticks % TimeSpan.TicksPerMinute != 0)
            add(field, $"{label} must be a whole minute.");
    }
}

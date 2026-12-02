using System.Globalization;
using MeetingRoomBooking.Api.Contracts;
using MeetingRoomBooking.Api.Services;

namespace MeetingRoomBooking.Api.Endpoints;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapBookingApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/rooms", async (BookingService service, CancellationToken ct) =>
                Results.Ok(await service.GetRoomsAsync(ct)))
            .WithName("ListRooms");

        api.MapGet("/bookings", async (string? date, int? roomId, BookingService service, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(date) ||
                    !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                {
                    return Results.ValidationProblem(
                        new Dictionary<string, string[]> { ["date"] = ["Query parameter 'date' is required as a UTC date in the format yyyy-MM-dd."] },
                        title: "Invalid date");
                }

                return Results.Ok(await service.GetActiveBookingsForDayAsync(day, roomId, ct));
            })
            .WithName("ListBookingsForDay");

        api.MapGet("/bookings/{id:int}", async (int id, BookingService service, CancellationToken ct) =>
                await service.GetBookingAsync(id, ct) is { } booking
                    ? Results.Ok(booking)
                    : Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Booking not found",
                        detail: $"Booking {id} does not exist."))
            .WithName("GetBooking");

        api.MapPost("/bookings", async (CreateBookingRequest request, BookingService service, CancellationToken ct) =>
            {
                var (validated, errors) = BookingValidator.Validate(request);
                if (validated is null)
                    return Results.ValidationProblem(errors, title: "The booking request is invalid");

                return await service.CreateAsync(validated, ct) switch
                {
                    CreateBookingResult.Created created =>
                        Results.CreatedAtRoute("GetBooking", new { id = created.Booking.Id }, created.Booking),

                    CreateBookingResult.RoomNotFound notFound =>
                        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Room not found",
                            detail: $"Room {notFound.RoomId} does not exist."),

                    CreateBookingResult.Conflict conflict =>
                        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Time slot already booked",
                            detail: $"This room is already booked from {conflict.Existing.StartTimeUtc:HH:mm} to " +
                                    $"{conflict.Existing.EndTimeUtc:HH:mm} UTC by {conflict.Existing.UserName}. " +
                                    "Please choose a different time or room.",
                            extensions: new Dictionary<string, object?> { ["conflictingBookingId"] = conflict.Existing.Id }),

                    _ => throw new InvalidOperationException("Unknown create result."),
                };
            })
            .WithName("CreateBooking");

        api.MapDelete("/bookings/{id:int}", async (int id, BookingService service, CancellationToken ct) =>
                await service.CancelAsync(id, ct) switch
                {
                    // Idempotent: cancelling an already-cancelled booking still succeeds.
                    CancelBookingResult.Cancelled or CancelBookingResult.AlreadyCancelled => Results.NoContent(),
                    _ => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Booking not found",
                        detail: $"Booking {id} does not exist."),
                })
            .WithName("CancelBooking");

        return app;
    }
}

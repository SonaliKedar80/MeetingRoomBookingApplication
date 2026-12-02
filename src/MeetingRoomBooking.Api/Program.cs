using MeetingRoomBooking.Api.Data;
using MeetingRoomBooking.Api.Endpoints;
using MeetingRoomBooking.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<BookingDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("MeetingRoomBooking")
            ?? throw new InvalidOperationException("Connection string 'MeetingRoomBooking' is not configured."),
        sql => sql.EnableRetryOnFailure(maxRetryCount: 3)));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<BookingService>();
builder.Services.AddProblemDetails();

// The Angular dev server proxies /api to this host; CORS is only needed if the UI is served from another origin.
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();

// Applies EF Core migrations (creates the database, tables, constraints and the 3 seeded rooms).
if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<BookingDbContext>().Database.MigrateAsync();
}

app.MapBookingApi();

app.Run();

public partial class Program;

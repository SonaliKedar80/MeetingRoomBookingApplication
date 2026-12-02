using MeetingRoomBooking.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRoomBooking.Api.Tests.Infrastructure;

/// <summary>
/// Boots the real API against a real, throw-away SQL Server database (LocalDB by default).
/// No in-memory provider: the row locks, constraints and transactions under test are SQL Server's own.
///
/// Override the server with the environment variable MEETINGROOMBOOKING_TEST_SQLSERVER
/// (e.g. "Server=localhost,1433;User Id=sa;Password=..."). The server certificate must be trusted.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string DefaultServer = @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True";

    public string ConnectionString { get; } = new SqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("MEETINGROOMBOOKING_TEST_SQLSERVER") ?? DefaultServer)
    {
        InitialCatalog = $"MeetingRoomBooking_Tests_{Guid.NewGuid():N}",
        // Plenty of pooled connections for the concurrency tests.
        MaxPoolSize = 200,
    }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:MeetingRoomBooking", ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
    }

    public async ValueTask InitializeAsync()
    {
        await CreateDatabaseInCustomDirectoryAsync();

        // Starting the host runs the EF Core migrations, which create the database (if needed), schema and seeded rooms.
        _ = Server;

        // Guard: the app under test must be wired to the throw-away database, never the development one.
        await using var scope = Services.CreateAsyncScope();
        var appDb = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var appDatabase = new SqlConnectionStringBuilder(appDb.Database.GetConnectionString()).InitialCatalog;
        if (appDatabase != new SqlConnectionStringBuilder(ConnectionString).InitialCatalog)
            throw new InvalidOperationException($"API under test is pointed at '{appDatabase}', not the test database.");
    }

    /// <summary>
    /// Optional: MEETINGROOMBOOKING_TEST_DB_DIR places the test database's .mdf/.ldf files in a chosen folder
    /// (useful when the default SQL Server data directory is on a full drive).
    /// </summary>
    private async Task CreateDatabaseInCustomDirectoryAsync()
    {
        var directory = Environment.GetEnvironmentVariable("MEETINGROOMBOOKING_TEST_DB_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;

        Directory.CreateDirectory(directory);
        var name = new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;
        var dataFile = Path.Combine(directory, name + ".mdf").Replace("'", "''");
        var logFile = Path.Combine(directory, name + "_log.ldf").Replace("'", "''");

        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" }.ConnectionString;
        await using var connection = new SqlConnection(master);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"CREATE DATABASE [{name}] ON (NAME = N'{name}', FILENAME = N'{dataFile}') " +
            $"LOG ON (NAME = N'{name}_log', FILENAME = N'{logFile}');";
        await command.ExecuteNonQueryAsync();
    }

    public BookingDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task ResetBookingsAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM [dbo].[Bookings]; DBCC CHECKIDENT ('dbo.Bookings', RESEED, 0);");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "API against SQL Server";
}

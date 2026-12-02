using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace MeetingRoomBooking.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CreateRoomsAndBookings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dbo");

            migrationBuilder.CreateTable(
                name: "Rooms",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Capacity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rooms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Bookings",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RoomId = table.Column<int>(type: "int", nullable: false),
                    UserName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    StartTimeUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    EndTimeUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    IsCancelled = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bookings", x => x.Id);
                    table.CheckConstraint("CK_Bookings_EndAfterStart", "[EndTimeUtc] > [StartTimeUtc]");
                    table.CheckConstraint("CK_Bookings_UserNameNotBlank", "LEN(LTRIM(RTRIM([UserName]))) > 0");
                    table.ForeignKey(
                        name: "FK_Bookings_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "dbo",
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "dbo",
                table: "Rooms",
                columns: new[] { "Id", "Capacity", "Name" },
                values: new object[,]
                {
                    { 1, 12, "Boardroom" },
                    { 2, 4, "Focus Room" },
                    { 3, 8, "Collaboration Hub" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_RoomId_StartTimeUtc_Active",
                schema: "dbo",
                table: "Bookings",
                columns: new[] { "RoomId", "StartTimeUtc" },
                filter: "[IsCancelled] = 0")
                .Annotation("SqlServer:Include", new[] { "EndTimeUtc", "UserName" });

            migrationBuilder.CreateIndex(
                name: "UX_Rooms_Name",
                schema: "dbo",
                table: "Rooms",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Bookings",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Rooms",
                schema: "dbo");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InfraPulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TicketRoutingAndCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "HandlingOfficerAssignedAt",
                table: "Complaints",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "HandlingOfficerId",
                table: "Complaints",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CitizenCalls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ComplaintId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OfficerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CalledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CitizenCalls", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CitizenCalls_AspNetUsers_OfficerId",
                        column: x => x.OfficerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CitizenCalls_Complaints_ComplaintId",
                        column: x => x.ComplaintId,
                        principalTable: "Complaints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Complaints_HandlingOfficerId_Status",
                table: "Complaints",
                columns: new[] { "HandlingOfficerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CitizenCalls_ComplaintId_CalledAt",
                table: "CitizenCalls",
                columns: new[] { "ComplaintId", "CalledAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CitizenCalls_OfficerId_CalledAt",
                table: "CitizenCalls",
                columns: new[] { "OfficerId", "CalledAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_Complaints_AspNetUsers_HandlingOfficerId",
                table: "Complaints",
                column: "HandlingOfficerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Complaints_AspNetUsers_HandlingOfficerId",
                table: "Complaints");

            migrationBuilder.DropTable(
                name: "CitizenCalls");

            migrationBuilder.DropIndex(
                name: "IX_Complaints_HandlingOfficerId_Status",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "HandlingOfficerAssignedAt",
                table: "Complaints");

            migrationBuilder.DropColumn(
                name: "HandlingOfficerId",
                table: "Complaints");
        }
    }
}

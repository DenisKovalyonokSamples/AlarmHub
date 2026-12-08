using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlarmHub.Processing.Infrastructure.Migrations
{
    public partial class AddIncidentClosure : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClosedAt",
                table: "incidents",
                type: "timestamp with time zone",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "incidents");
        }
    }
}

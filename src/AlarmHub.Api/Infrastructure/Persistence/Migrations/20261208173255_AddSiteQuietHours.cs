using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlarmHub.Api.Infrastructure.Persistence.Migrations
{
    public partial class AddSiteQuietHours : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeOnly>(
                name: "QuietHours_End",
                table: "sites",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "QuietHours_Start",
                table: "sites",
                type: "time without time zone",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuietHours_End",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "QuietHours_Start",
                table: "sites");
        }
    }
}

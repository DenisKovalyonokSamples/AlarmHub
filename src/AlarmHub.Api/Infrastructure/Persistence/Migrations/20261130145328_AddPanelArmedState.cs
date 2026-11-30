using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlarmHub.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPanelArmedState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ArmedState",
                table: "panels",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArmedStateChangedAt",
                table: "panels",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ArmedState",
                table: "panels");

            migrationBuilder.DropColumn(
                name: "ArmedStateChangedAt",
                table: "panels");
        }
    }
}

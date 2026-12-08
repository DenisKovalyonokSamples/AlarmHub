using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlarmHub.Notifications.Infrastructure.Migrations
{
    public partial class NotificationPerRecipient : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notifications_IncidentId_Channel",
                table: "notifications");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_IncidentId_Channel_Recipient",
                table: "notifications",
                columns: new[] { "IncidentId", "Channel", "Recipient" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notifications_IncidentId_Channel_Recipient",
                table: "notifications");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_IncidentId_Channel",
                table: "notifications",
                columns: new[] { "IncidentId", "Channel" },
                unique: true);
        }
    }
}

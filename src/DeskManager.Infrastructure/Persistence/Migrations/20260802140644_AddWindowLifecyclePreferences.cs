using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWindowLifecyclePreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FirstRunCompleted",
                table: "AppSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IslandPaused",
                table: "AppSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirstRunCompleted",
                table: "AppSettings");

            migrationBuilder.DropColumn(
                name: "IslandPaused",
                table: "AppSettings");
        }
    }
}

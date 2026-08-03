using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddResourcesRemindersAndSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SortMode = table.Column<int>(type: "INTEGER", nullable: false),
                    StartupEnabled = table.Column<bool>(type: "INTEGER", nullable: true),
                    DefaultReminderOffsetsJson = table.Column<string>(type: "TEXT", nullable: false),
                    ProviderBaseUrl = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    ModelId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CredentialResourceIdentifier = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Reminders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OffsetTicks = table.Column<long>(type: "INTEGER", nullable: false),
                    ScheduledAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    Tag = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Group = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    DeliveryState = table.Column<int>(type: "INTEGER", nullable: false),
                    LastReconciledAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    FailureCategory = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reminders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reminders_Tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Resources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    OriginalPath = table.Column<string>(type: "TEXT", nullable: true),
                    ManagedRelativePath = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    MimeType = table.Column<string>(type: "TEXT", maxLength: 255, nullable: true),
                    SizeBytes = table.Column<long>(type: "INTEGER", nullable: true),
                    Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    LastKnownModifiedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    Availability = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Resources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Resources_Tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reminders_DeliveryState_ScheduledAtUtc",
                table: "Reminders",
                columns: new[] { "DeliveryState", "ScheduledAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Reminders_TaskId_OffsetTicks",
                table: "Reminders",
                columns: new[] { "TaskId", "OffsetTicks" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_ManagedRelativePath",
                table: "Resources",
                column: "ManagedRelativePath",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_TaskId_Id",
                table: "Resources",
                columns: new[] { "TaskId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "Reminders");

            migrationBuilder.DropTable(
                name: "Resources");
        }
    }
}

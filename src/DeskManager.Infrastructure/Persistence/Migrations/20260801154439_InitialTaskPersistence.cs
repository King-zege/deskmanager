using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialTaskPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Tasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    NotesMarkdown = table.Column<string>(type: "TEXT", nullable: true),
                    DeadlineUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    DeadlineTimeZoneId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Urgency = table.Column<int>(type: "INTEGER", nullable: false),
                    Lifecycle = table.Column<int>(type: "INTEGER", nullable: false),
                    ArchiveOutcome = table.Column<int>(type: "INTEGER", nullable: true),
                    ArchivedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    ManualRank = table.Column<double>(type: "REAL", nullable: true),
                    CreatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    Version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TaskChangeEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    OccurredAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    Source = table.Column<int>(type: "INTEGER", nullable: false),
                    SafeChangesJson = table.Column<string>(type: "TEXT", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskChangeEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaskChangeEvents_Tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TimelineNodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    PlannedStartUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    PlannedStartTimeZoneId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    DueAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    DueAtTimeZoneId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimelineNodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TimelineNodes_Tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaskChangeEvents_TaskId_OccurredAtUtc_Id",
                table: "TaskChangeEvents",
                columns: new[] { "TaskId", "OccurredAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_AutomaticSort",
                table: "Tasks",
                columns: new[] { "Lifecycle", "Urgency", "DeadlineUtc", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_CustomSort",
                table: "Tasks",
                columns: new[] { "Lifecycle", "ManualRank", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_TimelineNodes_TaskId_Position",
                table: "TimelineNodes",
                columns: new[] { "TaskId", "Position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaskChangeEvents");

            migrationBuilder.DropTable(
                name: "TimelineNodes");

            migrationBuilder.DropTable(
                name: "Tasks");
        }
    }
}

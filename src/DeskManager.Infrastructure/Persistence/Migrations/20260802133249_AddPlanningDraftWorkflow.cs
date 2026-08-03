using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanningDraftWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Resources_ManagedRelativePath",
                table: "Resources");

            migrationBuilder.AddColumn<bool>(
                name: "ProviderDevelopmentMode",
                table: "AppSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ProviderTimeoutSeconds",
                table: "AppSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "PlanningSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProviderHost = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    ModelId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    UserInput = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    StartedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    FinishedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    RepairAttempts = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorCategory = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ConfirmedAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    ProposalTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ProposalSummary = table.Column<string>(type: "TEXT", nullable: true),
                    ProposalUrgency = table.Column<int>(type: "INTEGER", nullable: true),
                    ProposalDeadlineUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    ProposalWarningsJson = table.Column<string>(type: "TEXT", nullable: false),
                    FinalTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    FinalDescription = table.Column<string>(type: "TEXT", nullable: true),
                    FinalNotesMarkdown = table.Column<string>(type: "TEXT", nullable: true),
                    FinalDeadlineUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    FinalDeadlineTimeZoneId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    FinalUrgency = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanningSessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanningDraftNodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TempId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ModelTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ModelDescription = table.Column<string>(type: "TEXT", nullable: true),
                    ModelPlannedStartUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    ModelDueAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    FinalTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    FinalDescription = table.Column<string>(type: "TEXT", nullable: true),
                    FinalPlannedStartUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    FinalPlannedStartTimeZoneId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    FinalDueAtUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    FinalDueAtTimeZoneId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    Decision = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanningDraftNodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanningDraftNodes_PlanningSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "PlanningSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanningResourceApprovals",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ResourceId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanningResourceApprovals", x => new { x.SessionId, x.ResourceId });
                    table.ForeignKey(
                        name: "FK_PlanningResourceApprovals_PlanningSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "PlanningSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlanningResourceApprovals_Resources_ResourceId",
                        column: x => x.ResourceId,
                        principalTable: "Resources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Resources_ManagedRelativePath",
                table: "Resources",
                column: "ManagedRelativePath");

            migrationBuilder.CreateIndex(
                name: "IX_PlanningDraftNodes_SessionId_Position_Id",
                table: "PlanningDraftNodes",
                columns: new[] { "SessionId", "Position", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanningDraftNodes_SessionId_TempId",
                table: "PlanningDraftNodes",
                columns: new[] { "SessionId", "TempId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanningResourceApprovals_ResourceId",
                table: "PlanningResourceApprovals",
                column: "ResourceId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanningSessions_Status_StartedAtUtc_Id",
                table: "PlanningSessions",
                columns: new[] { "Status", "StartedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanningDraftNodes");

            migrationBuilder.DropTable(
                name: "PlanningResourceApprovals");

            migrationBuilder.DropTable(
                name: "PlanningSessions");

            migrationBuilder.DropIndex(
                name: "IX_Resources_ManagedRelativePath",
                table: "Resources");

            migrationBuilder.DropColumn(
                name: "ProviderDevelopmentMode",
                table: "AppSettings");

            migrationBuilder.DropColumn(
                name: "ProviderTimeoutSeconds",
                table: "AppSettings");

            migrationBuilder.CreateIndex(
                name: "IX_Resources_ManagedRelativePath",
                table: "Resources",
                column: "ManagedRelativePath",
                unique: true);
        }
    }
}

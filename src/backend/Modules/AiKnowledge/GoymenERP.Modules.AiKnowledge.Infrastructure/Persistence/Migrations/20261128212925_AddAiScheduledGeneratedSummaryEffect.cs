using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiScheduledGeneratedSummaryEffect : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiScheduledTasks_Identity",
                schema: "ai",
                table: "ScheduledTasks");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiScheduledTasks_Identity",
                schema: "ai",
                table: "ScheduledTasks",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [TaskId] <> '00000000-0000-0000-0000-000000000000' AND LEN([OwnerActorId]) > 0 AND [Purpose] = 'work.morning-summary.v1' AND [Effect] IN (1, 2) AND [State] BETWEEN 1 AND 4 AND [Version] > 0 AND LEN([ScheduleVersion]) > 0 AND [UpdatedAtUtc] >= [CreatedAtUtc]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ai].[ScheduledTasks] WITH (UPDLOCK, HOLDLOCK) WHERE [Effect] <> 1)
                BEGIN
                    THROW 52375, 'Retained generated summary tasks require AddAiScheduledGeneratedSummaryEffect; use a forward fix.', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiScheduledTasks_Identity",
                schema: "ai",
                table: "ScheduledTasks");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiScheduledTasks_Identity",
                schema: "ai",
                table: "ScheduledTasks",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [TaskId] <> '00000000-0000-0000-0000-000000000000' AND LEN([OwnerActorId]) > 0 AND [Purpose] = 'work.morning-summary.v1' AND [Effect] = 1 AND [State] BETWEEN 1 AND 4 AND [Version] > 0 AND LEN([ScheduleVersion]) > 0 AND [UpdatedAtUtc] >= [CreatedAtUtc]");
        }
    }
}

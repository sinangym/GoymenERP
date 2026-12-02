using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireWorkClosedStateActors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [work].[Tasks] WITH (UPDLOCK, HOLDLOCK)
                    WHERE ([Status] = 2 AND ([ClosedByUserId] IS NULL OR [ClosedByUserId] <> [AssigneeUserId]))
                       OR ([Status] = 3 AND ([ClosedByUserId] IS NULL OR [ClosedByUserId] <> [AssignerUserId])))
                    OR EXISTS (
                        SELECT 1 FROM [work].[AssistantMemoryEntries] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [State] = 2 AND ([EndedByUserId] IS NULL OR [EndedByUserId] <> [OwnerUserId]))
                BEGIN
                    THROW 52451, 'Invalid closed-state actor history exists; RequireWorkClosedStateActors requires an explicit forward repair.', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkTasks_State",
                schema: "work",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkAssistantMemoryEntries_State",
                schema: "work",
                table: "AssistantMemoryEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkTasks_State",
                schema: "work",
                table: "Tasks",
                sql: "([Status] = 1 AND [Version] = 1 AND [ClosedAtUtc] IS NULL AND [ClosedByUserId] IS NULL AND [CancelReason] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [ClosedAtUtc] IS NOT NULL AND [ClosedByUserId] IS NOT NULL AND [ClosedByUserId] = [AssigneeUserId] AND [CancelReason] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [ClosedAtUtc] IS NOT NULL AND [ClosedByUserId] IS NOT NULL AND [ClosedByUserId] = [AssignerUserId] AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkAssistantMemoryEntries_State",
                schema: "work",
                table: "AssistantMemoryEntries",
                sql: "([State] = 1 AND [EndedAtUtc] IS NULL AND [EndedByUserId] IS NULL AND [CloseReason] IS NULL) OR ([State] = 2 AND [EndedAtUtc] IS NOT NULL AND [EndedByUserId] IS NOT NULL AND [EndedByUserId] = [OwnerUserId] AND [CloseReason] IS NULL AND [Version] >= 2) OR ([State] = 3 AND [EndedAtUtc] IS NOT NULL AND [EndedByUserId] IS NOT NULL AND [EndedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [CloseReason] IS NOT NULL AND LEN([CloseReason]) > 0 AND [Version] >= 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [work].[Tasks] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] IN (2, 3))
                    OR EXISTS (SELECT 1 FROM [work].[AssistantMemoryEntries] WITH (UPDLOCK, HOLDLOCK) WHERE [State] = 2)
                BEGIN
                    THROW 52452, 'Closed task or owner-deleted memory history exists; RequireWorkClosedStateActors is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkTasks_State",
                schema: "work",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkAssistantMemoryEntries_State",
                schema: "work",
                table: "AssistantMemoryEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkTasks_State",
                schema: "work",
                table: "Tasks",
                sql: "([Status] = 1 AND [Version] = 1 AND [ClosedAtUtc] IS NULL AND [ClosedByUserId] IS NULL AND [CancelReason] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [ClosedAtUtc] IS NOT NULL AND [ClosedByUserId] = [AssigneeUserId] AND [CancelReason] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [ClosedAtUtc] IS NOT NULL AND [ClosedByUserId] = [AssignerUserId] AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkAssistantMemoryEntries_State",
                schema: "work",
                table: "AssistantMemoryEntries",
                sql: "([State] = 1 AND [EndedAtUtc] IS NULL AND [EndedByUserId] IS NULL AND [CloseReason] IS NULL) OR ([State] = 2 AND [EndedAtUtc] IS NOT NULL AND [EndedByUserId] = [OwnerUserId] AND [CloseReason] IS NULL AND [Version] >= 2) OR ([State] = 3 AND [EndedAtUtc] IS NOT NULL AND [EndedByUserId] IS NOT NULL AND [EndedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [CloseReason] IS NOT NULL AND LEN([CloseReason]) > 0 AND [Version] >= 2)");
        }
    }
}

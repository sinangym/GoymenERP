using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiScheduledTaskStopOutboxPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "OutboxPosition",
                schema: "ai",
                table: "ScheduledTaskEvents",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledTaskEvents_CompanyId_OutboxPosition",
                schema: "ai",
                table: "ScheduledTaskEvents",
                columns: new[] { "CompanyId", "OutboxPosition" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ai].[ScheduledTaskEvents] WITH (UPDLOCK, HOLDLOCK) WHERE [Kind] = 'stopped-authority')
                BEGIN
                    THROW 52369, 'Scheduled-task stop delivery history exists; AddAiScheduledTaskStopOutboxPosition is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropIndex(
                name: "IX_ScheduledTaskEvents_CompanyId_OutboxPosition",
                schema: "ai",
                table: "ScheduledTaskEvents");

            migrationBuilder.DropColumn(
                name: "OutboxPosition",
                schema: "ai",
                table: "ScheduledTaskEvents");
        }
    }
}

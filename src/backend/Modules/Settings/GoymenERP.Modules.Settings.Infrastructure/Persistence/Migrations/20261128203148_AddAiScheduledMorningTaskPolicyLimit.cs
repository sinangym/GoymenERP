using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiScheduledMorningTaskPolicyLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsAiGatewayPolicyVersions_Identity",
                schema: "settings",
                table: "AiGatewayPolicyVersions");

            migrationBuilder.AddColumn<int>(
                name: "MaximumActiveMorningTasks",
                schema: "settings",
                table: "AiGatewayPolicyVersions",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsAiGatewayPolicyVersions_Identity",
                schema: "settings",
                table: "AiGatewayPolicyVersions",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0 AND ([MonthlyUsageCeiling] IS NULL OR [MonthlyUsageCeiling] BETWEEN 0 AND 1000000000000) AND ([MaxUnitsPerRequest] IS NULL OR [MaxUnitsPerRequest] BETWEEN 1 AND 10000000) AND ([MaximumActiveMorningTasks] IS NULL OR [MaximumActiveMorningTasks] > 0) AND [FeatureCount] BETWEEN 0 AND 9 AND [RouteCount] BETWEEN 0 AND 24 AND LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[AiGatewayPolicyVersions] WITH (UPDLOCK, HOLDLOCK)
                           WHERE [MaximumActiveMorningTasks] IS NOT NULL)
                BEGIN
                    THROW 52374, 'Scheduled morning task policy limits exist; AddAiScheduledMorningTaskPolicyLimit is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsAiGatewayPolicyVersions_Identity",
                schema: "settings",
                table: "AiGatewayPolicyVersions");

            migrationBuilder.DropColumn(
                name: "MaximumActiveMorningTasks",
                schema: "settings",
                table: "AiGatewayPolicyVersions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsAiGatewayPolicyVersions_Identity",
                schema: "settings",
                table: "AiGatewayPolicyVersions",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0 AND ([MonthlyUsageCeiling] IS NULL OR [MonthlyUsageCeiling] BETWEEN 0 AND 1000000000000) AND ([MaxUnitsPerRequest] IS NULL OR [MaxUnitsPerRequest] BETWEEN 1 AND 10000000) AND [FeatureCount] BETWEEN 0 AND 9 AND [RouteCount] BETWEEN 0 AND 24 AND LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
        }
    }
}

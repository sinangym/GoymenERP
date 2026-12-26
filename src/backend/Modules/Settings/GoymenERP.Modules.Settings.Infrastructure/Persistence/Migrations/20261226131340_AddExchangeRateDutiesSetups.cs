using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExchangeRateDutiesSetups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProposedBy",
                schema: "settings",
                table: "ExchangeRateApprovalDuties",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExchangeRateDutiesSetups",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BaseVersion = table.Column<long>(type: "bigint", nullable: false),
                    FinanceApproverUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GeneralApproverUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SecondManagerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Decision = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRateDutiesSetups", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_SettingsExchangeRateDutiesSetups_Decision", "([Decision] IS NULL AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Decision] IS NOT NULL AND [DecidedBy] IS NOT NULL AND LEN(LTRIM(RTRIM([DecidedBy]))) > 0 AND [DecidedAtUtc] IS NOT NULL AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0 AND (([Decision] = 'Rejected' AND LEN(LTRIM(RTRIM(ISNULL([DecisionReason], N'')))) > 0) OR ([Decision] = 'Approved' AND [DecidedBy] <> [StartedBy] AND [DecidedBy] <> CONVERT(nvarchar(36), [FinanceApproverUserId]) AND [DecidedBy] <> CONVERT(nvarchar(36), [GeneralApproverUserId]) AND [DecidedBy] <> CONVERT(nvarchar(36), [SecondManagerUserId]))))");
                    table.CheckConstraint("CK_SettingsExchangeRateDutiesSetups_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND (([Kind] = 'Initial' AND [BaseVersion] = 0) OR ([Kind] = 'Recovery' AND [BaseVersion] > 0))");
                    table.CheckConstraint("CK_SettingsExchangeRateDutiesSetups_People", "[FinanceApproverUserId] <> '00000000-0000-0000-0000-000000000000' AND [GeneralApproverUserId] <> '00000000-0000-0000-0000-000000000000' AND [SecondManagerUserId] <> '00000000-0000-0000-0000-000000000000' AND [StartedBy] <> CONVERT(nvarchar(36), [FinanceApproverUserId]) AND [StartedBy] <> CONVERT(nvarchar(36), [GeneralApproverUserId])");
                    table.CheckConstraint("CK_SettingsExchangeRateDutiesSetups_Start", "LEN(LTRIM(RTRIM([StartedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[StartedAtUtc]) = 0");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsExchangeRateApprovalDuties_Proposer",
                schema: "settings",
                table: "ExchangeRateApprovalDuties",
                sql: "[ProposedBy] IS NULL OR (LEN(LTRIM(RTRIM([ProposedBy]))) > 0 AND [ProposedBy] <> [PublishedBy] AND [TemporaryUntil] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "UX_SettingsExchangeRateDutiesSetups_Approved",
                schema: "settings",
                table: "ExchangeRateDutiesSetups",
                columns: new[] { "CompanyId", "BaseVersion" },
                unique: true,
                filter: "[Decision] = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "UX_SettingsExchangeRateDutiesSetups_Waiting",
                schema: "settings",
                table: "ExchangeRateDutiesSetups",
                column: "CompanyId",
                unique: true,
                filter: "[Decision] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a setup says which two people opened the duties, and a duties row names who started it; an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[ExchangeRateDutiesSetups] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [settings].[ExchangeRateApprovalDuties] WITH (UPDLOCK, HOLDLOCK) WHERE [ProposedBy] IS NOT NULL)
                BEGIN
                    THROW 52785, 'An exchange rate duties setup exists; AddExchangeRateDutiesSetups is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ExchangeRateDutiesSetups",
                schema: "settings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsExchangeRateApprovalDuties_Proposer",
                schema: "settings",
                table: "ExchangeRateApprovalDuties");

            migrationBuilder.DropColumn(
                name: "ProposedBy",
                schema: "settings",
                table: "ExchangeRateApprovalDuties");
        }
    }
}

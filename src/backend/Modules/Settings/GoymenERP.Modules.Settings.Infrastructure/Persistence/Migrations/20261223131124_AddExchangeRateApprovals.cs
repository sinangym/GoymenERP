using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExchangeRateApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExchangeRateApprovalDuties",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    FinanceApproverUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GeneralApproverUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SecondManagerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemporaryUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    PublishedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRateApprovalDuties", x => new { x.CompanyId, x.Version });
                    table.CheckConstraint("CK_SettingsExchangeRateApprovalDuties_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovalDuties_People", "[FinanceApproverUserId] <> '00000000-0000-0000-0000-000000000000' AND [GeneralApproverUserId] <> '00000000-0000-0000-0000-000000000000' AND [SecondManagerUserId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovalDuties_Publication", "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovalDuties_Temporary", "[TemporaryUntil] IS NULL OR [Version] > 1");
                });

            migrationBuilder.CreateTable(
                name: "ExchangeRateApprovals",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    CurrencyCode = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Decision = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Duty = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DutiesVersion = table.Column<long>(type: "bigint", nullable: false),
                    ChangedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    NewRate = table.Column<decimal>(type: "decimal(28,10)", precision: 28, scale: 10, nullable: false),
                    PreviousRate = table.Column<decimal>(type: "decimal(28,10)", precision: 28, scale: 10, nullable: true),
                    PreviousProvenance = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    PreviousRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRateApprovals", x => new { x.CompanyId, x.RecordId });
                    table.CheckConstraint("CK_SettingsExchangeRateApprovals_Currency", "LEN([CurrencyCode]) = 3 AND [CurrencyCode] NOT LIKE '%[^A-Z]%' AND [CurrencyCode] <> 'TRY'");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovals_Decision", "[Decision] IN ('Approved', 'Rejected') AND [Duty] IN ('Finance', 'General')");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovals_Independent", "LEN(LTRIM(RTRIM([DecidedBy]))) > 0 AND LEN(LTRIM(RTRIM([ChangedBy]))) > 0 AND [DecidedBy] <> [ChangedBy] AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovals_Rates", "[NewRate] > 0 AND (([PreviousRate] IS NULL AND [PreviousProvenance] IS NULL AND [PreviousRecordId] IS NULL) OR ([PreviousRate] IS NOT NULL AND [PreviousRate] > 0 AND [PreviousProvenance] IN ('Official', 'Manual') AND [PreviousProvenance] IS NOT NULL AND [PreviousRecordId] IS NOT NULL))");
                    table.CheckConstraint("CK_SettingsExchangeRateApprovals_RejectionReason", "[Decision] <> 'Rejected' OR LEN(LTRIM(RTRIM(ISNULL([Reason], N'')))) > 0");
                    table.ForeignKey(
                        name: "FK_ExchangeRateApprovals_ExchangeRateApprovalDuties_CompanyId_DutiesVersion",
                        columns: x => new { x.CompanyId, x.DutiesVersion },
                        principalSchema: "settings",
                        principalTable: "ExchangeRateApprovalDuties",
                        principalColumns: new[] { "CompanyId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExchangeRateApprovals_ExchangeRateRecords_CompanyId_RecordId",
                        columns: x => new { x.CompanyId, x.RecordId },
                        principalSchema: "settings",
                        principalTable: "ExchangeRateRecords",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRateApprovals_CompanyId_Date",
                schema: "settings",
                table: "ExchangeRateApprovals",
                columns: new[] { "CompanyId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRateApprovals_CompanyId_DutiesVersion",
                schema: "settings",
                table: "ExchangeRateApprovals",
                columns: new[] { "CompanyId", "DutiesVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: the duties and decisions say whose independent approval opened a manual rate; an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[ExchangeRateApprovals]) OR EXISTS (SELECT 1 FROM [settings].[ExchangeRateApprovalDuties])
                BEGIN
                    THROW 52719, 'An exchange rate approval or a published approval duty exists; AddExchangeRateApprovals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ExchangeRateApprovals",
                schema: "settings");

            migrationBuilder.DropTable(
                name: "ExchangeRateApprovalDuties",
                schema: "settings");
        }
    }
}

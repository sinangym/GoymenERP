using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExchangeRateHalfDayApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExchangeRateHalfDayApprovals",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Decision = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Duty = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DutiesVersion = table.Column<long>(type: "bigint", nullable: false),
                    ChangedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PreviousState = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    NewState = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRateHalfDayApprovals", x => new { x.CompanyId, x.RecordId });
                    table.CheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_Decision", "[Decision] IN ('Approved', 'Rejected') AND [Duty] IN ('Finance', 'General')");
                    table.CheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_Independent", "LEN(LTRIM(RTRIM([DecidedBy]))) > 0 AND LEN(LTRIM(RTRIM([ChangedBy]))) > 0 AND [DecidedBy] <> [ChangedBy] AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0");
                    table.CheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_RejectionReason", "[Decision] <> 'Rejected' OR LEN(LTRIM(RTRIM(ISNULL([Reason], N'')))) > 0");
                    table.CheckConstraint("CK_SettingsExchangeRateHalfDayApprovals_States", "[NewState] IN ('FullDay', 'HalfDay') AND [PreviousState] IN ('FullDay', 'HalfDay', 'Undetermined')");
                    table.ForeignKey(
                        name: "FK_ExchangeRateHalfDayApprovals_ExchangeRateApprovalDuties_CompanyId_DutiesVersion",
                        columns: x => new { x.CompanyId, x.DutiesVersion },
                        principalSchema: "settings",
                        principalTable: "ExchangeRateApprovalDuties",
                        principalColumns: new[] { "CompanyId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExchangeRateHalfDayApprovals_ExchangeRateRecords_CompanyId_RecordId",
                        columns: x => new { x.CompanyId, x.RecordId },
                        principalSchema: "settings",
                        principalTable: "ExchangeRateRecords",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRateHalfDayApprovals_CompanyId_Date",
                schema: "settings",
                table: "ExchangeRateHalfDayApprovals",
                columns: new[] { "CompanyId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRateHalfDayApprovals_CompanyId_DutiesVersion",
                schema: "settings",
                table: "ExchangeRateHalfDayApprovals",
                columns: new[] { "CompanyId", "DutiesVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a decision says whose independent approval opened (or closed) a manual day mark; an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[ExchangeRateHalfDayApprovals] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52772, 'An exchange rate half-day approval exists; AddExchangeRateHalfDayApprovals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ExchangeRateHalfDayApprovals",
                schema: "settings");
        }
    }
}

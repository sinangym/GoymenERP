using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddForeignJournalLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                type: "decimal(19,8)",
                precision: 19,
                scale: 8,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ForeignAmount",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ForeignCurrencyId",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RateDate",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RateSource",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "RateType",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                type: "decimal(19,8)",
                precision: 19,
                scale: 8,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ForeignAmount",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ForeignCurrencyId",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RateDate",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RateSource",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "RateType",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRate",
                schema: "accounting",
                table: "JournalLines",
                type: "decimal(19,8)",
                precision: 19,
                scale: 8,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ForeignAmount",
                schema: "accounting",
                table: "JournalLines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ForeignCurrencyId",
                schema: "accounting",
                table: "JournalLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RateDate",
                schema: "accounting",
                table: "JournalLines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RateSource",
                schema: "accounting",
                table: "JournalLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "RateType",
                schema: "accounting",
                table: "JournalLines",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "JournalDraftLineRateChanges",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftKind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftVersion = table.Column<long>(type: "bigint", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    OldRate = table.Column<decimal>(type: "decimal(19,8)", precision: 19, scale: 8, nullable: false),
                    NewRate = table.Column<decimal>(type: "decimal(19,8)", precision: 19, scale: 8, nullable: false),
                    OldRateDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NewRateDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OldRateType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    NewRateType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OldRateSource = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    NewRateSource = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ChangedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalDraftLineRateChanges", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_JournalDraftLineRateChanges_Content", "[DraftKind] IN (N'normal', N'source-voucher') AND [DraftVersion] >= 1 AND [LineNumber] >= 1 AND [OldRate] > 0 AND [NewRate] > 0 AND LEN([OldRateType]) > 0 AND LEN([NewRateType]) > 0 AND LEN([Reason]) > 0 AND [OldRateSource] IN (N'settings-rate', N'source-document', N'manual') AND [NewRateSource] IN (N'settings-rate', N'source-document', N'manual') AND ([OldRate] <> [NewRate] OR [OldRateDate] <> [NewRateDate] OR [OldRateType] <> [NewRateType] OR [OldRateSource] <> [NewRateSource]) AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' AND [ChangedBy] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_JournalDraftLineRateChanges_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDraftLines_Foreign",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines",
                sql: "([ForeignCurrencyId] IS NULL AND [ForeignAmount] IS NULL AND [ExchangeRate] IS NULL AND [RateDate] IS NULL AND [RateType] IS NULL AND [RateSource] IS NULL) OR ([ForeignCurrencyId] IS NOT NULL AND [ForeignAmount] IS NOT NULL AND [ExchangeRate] IS NOT NULL AND [RateDate] IS NOT NULL AND [RateType] IS NOT NULL AND [RateSource] IS NOT NULL AND [ForeignCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ForeignCurrencyId] <> '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a' AND [ForeignAmount] > 0 AND [ExchangeRate] > 0 AND LEN([RateType]) > 0 AND [RateSource] IN (N'settings-rate', N'source-document', N'manual'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NormalJournalDraftLines_Foreign",
                schema: "accounting",
                table: "NormalJournalDraftLines",
                sql: "([ForeignCurrencyId] IS NULL AND [ForeignAmount] IS NULL AND [ExchangeRate] IS NULL AND [RateDate] IS NULL AND [RateType] IS NULL AND [RateSource] IS NULL) OR ([ForeignCurrencyId] IS NOT NULL AND [ForeignAmount] IS NOT NULL AND [ExchangeRate] IS NOT NULL AND [RateDate] IS NOT NULL AND [RateType] IS NOT NULL AND [RateSource] IS NOT NULL AND [ForeignCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ForeignCurrencyId] <> '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a' AND [ForeignAmount] > 0 AND [ExchangeRate] > 0 AND LEN([RateType]) > 0 AND [RateSource] IN (N'settings-rate', N'source-document', N'manual'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalLines_Foreign",
                schema: "accounting",
                table: "JournalLines",
                sql: "([ForeignCurrencyId] IS NULL AND [ForeignAmount] IS NULL AND [ExchangeRate] IS NULL AND [RateDate] IS NULL AND [RateType] IS NULL AND [RateSource] IS NULL) OR ([ForeignCurrencyId] IS NOT NULL AND [ForeignAmount] IS NOT NULL AND [ExchangeRate] IS NOT NULL AND [RateDate] IS NOT NULL AND [RateType] IS NOT NULL AND [RateSource] IS NOT NULL AND [ForeignCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ForeignCurrencyId] <> '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a' AND [ForeignAmount] > 0 AND [ExchangeRate] > 0 AND LEN([RateType]) > 0 AND [RateSource] IN (N'settings-rate', N'source-document', N'manual'))");

            migrationBuilder.CreateIndex(
                name: "IX_JournalDraftLineRateChanges_CompanyId_DraftKind_DraftId_DraftVersion_LineNumber",
                schema: "accounting",
                table: "JournalDraftLineRateChanges",
                columns: new[] { "CompanyId", "DraftKind", "DraftId", "DraftVersion", "LineNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[JournalDraftLineRateChanges] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[JournalLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ForeignCurrencyId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [accounting].[NormalJournalDraftLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ForeignCurrencyId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentVoucherDraftLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ForeignCurrencyId] IS NOT NULL)
                BEGIN
                    THROW 52716, 'Voucher lines with a foreign amount or rate changes exist; AddForeignJournalLines is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "JournalDraftLineRateChanges",
                schema: "accounting");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDraftLines_Foreign",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NormalJournalDraftLines_Foreign",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalLines_Foreign",
                schema: "accounting",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropColumn(
                name: "ForeignAmount",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropColumn(
                name: "ForeignCurrencyId",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropColumn(
                name: "RateDate",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropColumn(
                name: "RateSource",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropColumn(
                name: "RateType",
                schema: "accounting",
                table: "SourceDocumentVoucherDraftLines");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropColumn(
                name: "ForeignAmount",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropColumn(
                name: "ForeignCurrencyId",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropColumn(
                name: "RateDate",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropColumn(
                name: "RateSource",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropColumn(
                name: "RateType",
                schema: "accounting",
                table: "NormalJournalDraftLines");

            migrationBuilder.DropColumn(
                name: "ExchangeRate",
                schema: "accounting",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "ForeignAmount",
                schema: "accounting",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "ForeignCurrencyId",
                schema: "accounting",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "RateDate",
                schema: "accounting",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "RateSource",
                schema: "accounting",
                table: "JournalLines");

            migrationBuilder.DropColumn(
                name: "RateType",
                schema: "accounting",
                table: "JournalLines");
        }
    }
}

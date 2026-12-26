using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOpeningLedgerDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // FNS-D310: an opening item recorded before this migration has no approved ledger day, and none is guessed for it.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItems] WITH (UPDLOCK, HOLDLOCK) WHERE [SourceKind] IN ('opening.receivable-invoice.v1', 'opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.dishonoured-instrument-receivable.v1'))
                BEGIN
                    THROW 52791, 'Opening batch items are already recorded without a ledger day; AddOpeningLedgerDay does not guess one (forward fix).', 1;
                END;
                """);

            migrationBuilder.AddColumn<DateOnly>(
                name: "LedgerOn",
                schema: "finance",
                table: "OpenItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "OpeningCutoffOn",
                schema: "finance",
                table: "OpenItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExcludedAtUtc",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExcludedBy",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "ExcludedReason",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExcludedAtUtc",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExcludedBy",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "ExcludedReason",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OpeningLateLedgerDecisions",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchKind = table.Column<int>(type: "int", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    ContentSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    BatchVersion = table.Column<long>(type: "bigint", nullable: false),
                    BatchPreparedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LedgerOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    NotInOpening = table.Column<bool>(type: "bit", nullable: false),
                    AppliedLastDay = table.Column<DateOnly>(type: "date", nullable: false),
                    AppliedLastDayVersion = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ProposedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ProposeKeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ProposePayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ProposeCorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecideKeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: true),
                    DecidePayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: true),
                    DecideCorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningLateLedgerDecisions", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_OpeningLateLedgerDecisions_State", "[BatchKind] IN (1, 2) AND [LineNumber] >= 1 AND [Sequence] >= 1 AND [Version] >= 1 AND [BatchVersion] >= 1 AND [NotInOpening] = 1 AND [LedgerOn] > '0001-01-01' AND [AppliedLastDay] > '0001-01-01' AND [AppliedLastDayVersion] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [DecideKeyHash] IS NULL AND [DecidePayloadHash] IS NULL AND [DecideCorrelationId] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [ProposedBy] AND [DecidedBy] <> [BatchPreparedBy] AND [DecideKeyHash] IS NOT NULL AND [DecidePayloadHash] IS NOT NULL AND [DecideCorrelationId] IS NOT NULL AND ([Status] = 2 OR [DecisionReason] IS NOT NULL)))");
                    table.CheckConstraint("CK_OpeningLateLedgerDecisions_Text", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([ProposedBy]) > 0 AND LEN([BatchPreparedBy]) > 0 AND LEN([ContentSha256]) = 64 AND LEN([ProposeKeyHash]) = 64 AND LEN([ProposePayloadHash]) = 64 AND LEN([ProposeCorrelationId]) > 0 AND ([DecisionReason] IS NULL OR LEN(LTRIM(RTRIM([DecisionReason]))) > 0) AND ([DecideKeyHash] IS NULL OR LEN([DecideKeyHash]) = 64) AND ([DecidePayloadHash] IS NULL OR LEN([DecidePayloadHash]) = 64)");
                    table.ForeignKey(
                        name: "FK_OpeningLateLedgerDecisions_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_LedgerDay",
                schema: "finance",
                table: "OpenItems",
                sql: "([SourceKind] IN ('opening.receivable-invoice.v1', 'opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.dishonoured-instrument-receivable.v1') AND [LedgerOn] IS NOT NULL AND [OpeningCutoffOn] IS NOT NULL AND [OpeningCutoffOn] > '0001-01-01' AND [LedgerOn] >= [OpeningCutoffOn]) OR ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.dishonoured-instrument-receivable.v1') AND [LedgerOn] IS NULL AND [OpeningCutoffOn] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InstrumentOpeningBatchLines_Exclusion",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                sql: "([ExcludedReason] IS NULL AND [ExcludedBy] IS NULL AND [ExcludedAtUtc] IS NULL) OR ([Released] = 1 AND [ExcludedReason] IS NOT NULL AND LEN(LTRIM(RTRIM([ExcludedReason]))) > 0 AND [ExcludedBy] IS NOT NULL AND LEN([ExcludedBy]) > 0 AND [ExcludedAtUtc] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Exclusion",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "([ExcludedReason] IS NULL AND [ExcludedBy] IS NULL AND [ExcludedAtUtc] IS NULL) OR ([Released] = 1 AND [ExcludedReason] IS NOT NULL AND LEN(LTRIM(RTRIM([ExcludedReason]))) > 0 AND [ExcludedBy] IS NOT NULL AND LEN([ExcludedBy]) > 0 AND [ExcludedAtUtc] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningLateLedgerDecisions_CompanyId_BatchKind_BatchId_LineNumber_Sequence",
                schema: "finance",
                table: "OpeningLateLedgerDecisions",
                columns: new[] { "CompanyId", "BatchKind", "BatchId", "LineNumber", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_OpeningLateLedgerDecisions_DecideKey",
                schema: "finance",
                table: "OpeningLateLedgerDecisions",
                columns: new[] { "CompanyId", "DecideKeyHash" },
                unique: true,
                filter: "[DecideKeyHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_OpeningLateLedgerDecisions_OpenProposal",
                schema: "finance",
                table: "OpeningLateLedgerDecisions",
                columns: new[] { "CompanyId", "BatchKind", "BatchId", "LineNumber" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_OpeningLateLedgerDecisions_ProposeKey",
                schema: "finance",
                table: "OpeningLateLedgerDecisions",
                columns: new[] { "CompanyId", "ProposeKeyHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a stored ledger day, a late-day decision or the reason of a line taken out would be lost.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpeningLateLedgerDecisions] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItems] WITH (UPDLOCK, HOLDLOCK) WHERE [LedgerOn] IS NOT NULL OR [OpeningCutoffOn] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ExcludedReason] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[InstrumentOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ExcludedReason] IS NOT NULL)
                BEGIN
                    THROW 52790, 'An opening item carries a ledger day, a late ledger day was proposed or an opening line was taken out with a reason; AddOpeningLedgerDay is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "OpeningLateLedgerDecisions",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InstrumentOpeningBatchLines_Exclusion",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Exclusion",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExcludedAtUtc",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExcludedBy",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExcludedReason",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExcludedAtUtc",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExcludedBy",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExcludedReason",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_LedgerDay",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.DropColumn(
                name: "LedgerOn",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.DropColumn(
                name: "OpeningCutoffOn",
                schema: "finance",
                table: "OpenItems");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FNS-D208/D213/D215/D221: a virman recorded from now on (same currency or currency exchange) waits for one decision by
    /// another person (<c>RequiresApproval</c>); <c>CashTransferDecisions</c> keeps that one decision, and a rejection is the
    /// virman's own reversal dated the rejection day; <c>CashExchangeBookValueReversals</c> is the counter record of an
    /// approved book value whose exchange was rejected (FNS-D223, the original stays). Existing transfers keep <c>RequiresApproval = 0</c>: they count as
    /// approved and never wait (FNS-D222). Down is forward-fix: it refuses (THROW
    /// 52590) while any decision or any virman recorded under the rule exists, because dropping either would erase a
    /// recorded approval state or a reversal that moved money.
    /// </summary>
    public partial class AddCashTransferApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RequiresApproval",
                schema: "finance",
                table: "CashTransfers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CashTransferDecisions",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Decision = table.Column<int>(type: "int", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReversalOccurredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashTransferDecisions", x => x.Id);
                    table.CheckConstraint("CK_CashTransferDecisions_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [TransferId] <> '00000000-0000-0000-0000-000000000000' AND LEN([RecordedBy]) > 0 AND LEN([DecidedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2 AND (([Decision] = 2 AND [ReversalOccurredOn] IS NULL AND [Reason] IS NULL) OR ([Decision] = 3 AND [ReversalOccurredOn] IS NOT NULL AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0))");
                    table.ForeignKey(
                        name: "FK_CashTransferDecisions_CashTransfers_CompanyId_TransferId",
                        columns: x => new { x.CompanyId, x.TransferId },
                        principalSchema: "finance",
                        principalTable: "CashTransfers",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashTransferDecisions_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_CashTransfers_RequiresApproval",
                schema: "finance",
                table: "CashTransfers",
                sql: "[RequiresApproval] = 0 OR [Kind] IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_CashTransferDecisions_Reversal",
                schema: "finance",
                table: "CashTransferDecisions",
                columns: new[] { "CompanyId", "Decision", "ReversalOccurredOn" });

            migrationBuilder.CreateIndex(
                name: "UX_CashTransferDecisions_Transfer",
                schema: "finance",
                table: "CashTransferDecisions",
                columns: new[] { "CompanyId", "TransferId" },
                unique: true);

            migrationBuilder.CreateTable(
                name: "CashExchangeBookValueReversals",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferDecisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReversalOccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ReversedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashExchangeBookValueReversals", x => new { x.CompanyId, x.ProposalId });
                    table.CheckConstraint("CK_CashExchangeBookValueReversals_Shape", "[ProposalId] <> '00000000-0000-0000-0000-000000000000' AND [TransferId] <> '00000000-0000-0000-0000-000000000000' AND [TransferDecisionId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ReversedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_CashExchangeBookValueReversals_CashExchangeBookValueDecisions_CompanyId_ProposalId",
                        columns: x => new { x.CompanyId, x.ProposalId },
                        principalSchema: "finance",
                        principalTable: "CashExchangeBookValueDecisions",
                        principalColumns: new[] { "CompanyId", "ProposalId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CashExchangeBookValueReversals_CashTransferDecisions_TransferDecisionId",
                        column: x => x.TransferDecisionId,
                        principalSchema: "finance",
                        principalTable: "CashTransferDecisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_CashExchangeBookValueReversals_Transfer",
                schema: "finance",
                table: "CashExchangeBookValueReversals",
                columns: new[] { "CompanyId", "TransferId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CashExchangeBookValueReversals_TransferDecision",
                schema: "finance",
                table: "CashExchangeBookValueReversals",
                column: "TransferDecisionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CashTransferDecisions])
                    OR EXISTS (SELECT 1 FROM [finance].[CashTransfers] WHERE [RequiresApproval] = 1)
                    OR EXISTS (SELECT 1 FROM [finance].[CashExchangeBookValueReversals])
                BEGIN
                    THROW 52590, 'Cash transfer approvals or virmans waiting for approval exist; AddCashTransferApprovals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CashExchangeBookValueReversals",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CashTransferDecisions",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CashTransfers_RequiresApproval",
                schema: "finance",
                table: "CashTransfers");

            migrationBuilder.DropColumn(
                name: "RequiresApproval",
                schema: "finance",
                table: "CashTransfers");
        }
    }
}

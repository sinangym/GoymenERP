using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFinanceRejectionReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FinanceRejectionReversals",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RejectedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RejectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReversalOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceRejectionReversals", x => new { x.CompanyId, x.EventId });
                    table.CheckConstraint("CK_FinanceRejectionReversals_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EventId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> '00000000-0000-0000-0000-000000000000' AND [RecordedBy] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> [RecordedBy]");
                    table.CheckConstraint("CK_FinanceRejectionReversals_Kind", "[SourceKind] IN ('expense-payment')");
                    table.CheckConstraint("CK_FinanceRejectionReversals_Reason", "LEN([Reason]) > 0");
                    table.CheckConstraint("CK_FinanceRejectionReversals_Status", "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] = 3 AND [ProposalId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_FinanceRejectionReversals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceRejectionReversals_JournalReversalProposals_CompanyId_ProposalId",
                        columns: x => new { x.CompanyId, x.ProposalId },
                        principalSchema: "accounting",
                        principalTable: "JournalReversalProposals",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_ProposalId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                columns: new[] { "CompanyId", "ProposalId" },
                unique: true,
                filter: "[ProposalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_SourceKind_SourceId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                columns: new[] { "CompanyId", "SourceKind", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                columns: new[] { "CompanyId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a received Finance rejection is a business fact (and may own a reversal proposal); it is never
            // dropped by a rollback. An empty table rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52618, 'Finance rejection reversals exist; AddFinanceRejectionReversals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "FinanceRejectionReversals",
                schema: "accounting");
        }
    }
}

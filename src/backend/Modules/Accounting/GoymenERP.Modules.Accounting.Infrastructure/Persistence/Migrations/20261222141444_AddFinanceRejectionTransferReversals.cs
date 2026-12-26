using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// S9b / FNS-D220/D221/D223/D227/D229: virman, exchange and exchange book value rejections (kinds, parent row, status 6)
    /// and the one-time re-read's progress table. Down refuses with THROW 52620 while a rejection row the S9a schema cannot
    /// hold exists (forward fix); the re-read's progress rows are not protected: without them the re-read simply runs again,
    /// idempotently, after the next Up.
    /// </summary>
    public partial class AddFinanceRejectionTransferReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddColumn<Guid>(
                name: "ParentEventId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FinanceRejectionReplays",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ReadCount = table.Column<int>(type: "int", nullable: false),
                    HandledCount = table.Column<int>(type: "int", nullable: false),
                    RefusedCount = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceRejectionReplays", x => x.CompanyId);
                    table.CheckConstraint("CK_FinanceRejectionReplays_Completion", "[CompletedAtUtc] IS NULL OR [CompletedAtUtc] >= [StartedAtUtc]");
                    table.CheckConstraint("CK_FinanceRejectionReplays_Counts", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ReadCount] >= 0 AND [HandledCount] >= 0 AND [RefusedCount] >= 0 AND [HandledCount] + [RefusedCount] <= [ReadCount]");
                    table.ForeignKey(
                        name: "FK_FinanceRejectionReplays_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_ParentEventId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                columns: new[] { "CompanyId", "ParentEventId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Parent",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([ParentEventId] IS NULL AND [SourceKind] <> 'cash-exchange-book-value') OR ([ParentEventId] IS NOT NULL AND [SourceKind] = 'cash-exchange-book-value' AND [ParentEventId] <> [EventId])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR ([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] = 'cash-exchange')");

            migrationBuilder.AddForeignKey(
                name: "FK_FinanceRejectionReversals_FinanceRejectionReversals_CompanyId_ParentEventId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                columns: new[] { "CompanyId", "ParentEventId" },
                principalSchema: "accounting",
                principalTable: "FinanceRejectionReversals",
                principalColumns: new[] { "CompanyId", "EventId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [SourceKind] <> 'expense-payment' OR [ParentEventId] IS NOT NULL OR [Status] = 6)
                BEGIN
                    THROW 52620, 'Virman or exchange rejections exist; AddFinanceRejectionTransferReversals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_FinanceRejectionReversals_FinanceRejectionReversals_CompanyId_ParentEventId",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropTable(
                name: "FinanceRejectionReplays",
                schema: "accounting");

            migrationBuilder.DropIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_ParentEventId",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Parent",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ParentEventId",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[SourceKind] IN ('expense-payment')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL)");
        }
    }
}

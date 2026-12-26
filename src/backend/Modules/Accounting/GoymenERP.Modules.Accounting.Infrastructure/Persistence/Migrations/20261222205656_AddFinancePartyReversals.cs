using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// S9p: Finance party movement reversals (party payment first) as rows of the finance-rejection reversal table: the
    /// reversal movement and both versions, the original's recorder (FNS-D237), the amount and currency the reversal takes back (S9p part 2, fail-closed against a
    /// partial reversal), the party kinds and one row per reversal
    /// movement. Down refuses with THROW 52623 while any party reversal row exists (forward fix); an empty store rolls back.
    /// </summary>
    public partial class AddFinancePartyReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Identity",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalPreparedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversesPreparedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversesRecordedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OriginalPreparedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OriginalRecordedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OriginalSourceVersion",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReversalAmount",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalCurrencyId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalSourceId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReversalSourceVersion",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_ReversalSourceId",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                columns: new[] { "CompanyId", "ReversalSourceId" },
                unique: true,
                filter: "[ReversalSourceId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Identity",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EventId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> '00000000-0000-0000-0000-000000000000' AND [RecordedBy] <> '00000000-0000-0000-0000-000000000000' AND ([RejectedBy] <> [RecordedBy] OR [SourceKind] IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value', 'party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Party",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([SourceKind] IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset') AND [ParentEventId] IS NULL AND [ReversalSourceId] IS NOT NULL AND [ReversalSourceId] <> '00000000-0000-0000-0000-000000000000' AND [ReversalSourceId] <> [SourceId] AND [ReversalSourceVersion] > 0 AND [OriginalSourceVersion] > 0 AND [RejectedBy] = [RecordedBy] AND ([OriginalRecordedBy] IS NULL OR [OriginalRecordedBy] <> '00000000-0000-0000-0000-000000000000') AND [ReversalAmount] > 0 AND [ReversalCurrencyId] IS NOT NULL AND [ReversalCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND ([Status] NOT IN (3,5) OR [OriginalRecordedBy] IS NOT NULL) AND ([OriginalPreparedBy] IS NULL OR [SourceKind] = 'party-bank-receipt' AND [OriginalPreparedBy] <> '00000000-0000-0000-0000-000000000000') AND ([Status] NOT IN (3,5) OR [SourceKind] <> 'party-bank-receipt' OR [OriginalPreparedBy] IS NOT NULL) AND ([ReversesRecordedBy] IS NULL OR [ReversesRecordedBy] <> '00000000-0000-0000-0000-000000000000') AND ([ReversesPreparedBy] IS NULL OR [ReversesPreparedBy] <> '00000000-0000-0000-0000-000000000000') AND ([ReversalPreparedBy] IS NULL OR [ReversalPreparedBy] <> '00000000-0000-0000-0000-000000000000')) OR ([SourceKind] NOT IN ('party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset') AND [ReversalSourceId] IS NULL AND [ReversalSourceVersion] IS NULL AND [OriginalSourceVersion] IS NULL AND [OriginalRecordedBy] IS NULL AND [OriginalPreparedBy] IS NULL AND [ReversesRecordedBy] IS NULL AND [ReversesPreparedBy] IS NULL AND [ReversalPreparedBy] IS NULL AND [ReversalAmount] IS NULL AND [ReversalCurrencyId] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [ReversalSourceId] IS NOT NULL OR [SourceKind] LIKE 'party-%')
                BEGIN
                    THROW 52623, 'Finance party reversals exist; AddFinancePartyReversals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "IX_FinanceRejectionReversals_CompanyId_ReversalSourceId",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Identity",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Party",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversalPreparedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversesPreparedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversesRecordedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "OriginalPreparedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "OriginalRecordedBy",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "OriginalSourceVersion",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversalAmount",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversalCurrencyId",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversalSourceId",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.DropColumn(
                name: "ReversalSourceVersion",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Identity",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EventId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> '00000000-0000-0000-0000-000000000000' AND [RecordedBy] <> '00000000-0000-0000-0000-000000000000' AND [RejectedBy] <> [RecordedBy]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value')");
        }
    }
}

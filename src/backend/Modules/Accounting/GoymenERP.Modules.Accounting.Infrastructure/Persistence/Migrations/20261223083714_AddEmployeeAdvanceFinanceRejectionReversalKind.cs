using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FNS-D252: a rejected employee advance gets a rejection reversal row of kind employee-advance. Down refuses with
    /// THROW 52682 while any such row exists (forward fix); an empty store rolls back.
    /// Status 6 (NoOriginalJournal) is allowed for employee-advance as for cash-exchange; Down restores the cash-exchange-only check.
    /// </summary>
    public partial class AddEmployeeAdvanceFinanceRejectionReversalKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value', 'party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset', 'employee-advance')");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR ([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] IN ('cash-exchange', 'employee-advance'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK) WHERE [SourceKind] = N'employee-advance')
                BEGIN
                    THROW 52682, 'Employee advance rejection reversals exist; AddEmployeeAdvanceFinanceRejectionReversalKind is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Kind",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "[SourceKind] IN ('expense-payment', 'cash-transfer', 'cash-exchange', 'cash-exchange-book-value', 'party-payment', 'party-cash-receipt', 'party-bank-receipt', 'party-offset')");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL) OR ([Status] = 6 AND [ProposalId] IS NULL AND [SourceKind] = 'cash-exchange')");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopeBankStatementTransferMatchesToAccountLegs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_BankStatementMatches_ActiveRecord",
                schema: "finance",
                table: "BankStatementMatches");

            migrationBuilder.CreateIndex(
                name: "UX_BankStatementMatches_ActiveRecord",
                schema: "finance",
                table: "BankStatementMatches",
                columns: new[] { "CompanyId", "CandidateKind", "RecordId" },
                unique: true,
                filter: "[ReversalId] IS NULL AND [CandidateKind] <> 4");

            migrationBuilder.CreateIndex(
                name: "UX_BankStatementMatches_ActiveTransferLeg",
                schema: "finance",
                table: "BankStatementMatches",
                columns: new[] { "CompanyId", "BankAccountId", "RecordId" },
                unique: true,
                filter: "[ReversalId] IS NULL AND [CandidateKind] = 4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [finance].[BankStatementMatches]
                    WHERE [ReversalId] IS NULL AND [CandidateKind] = 4
                    GROUP BY [CompanyId], [CandidateKind], [RecordId]
                    HAVING COUNT_BIG(*) > 1)
                BEGIN
                    THROW 52491, 'Both transfer bank legs are reconciled; ScopeBankStatementTransferMatchesToAccountLegs requires a forward fix.', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "UX_BankStatementMatches_ActiveRecord",
                schema: "finance",
                table: "BankStatementMatches");

            migrationBuilder.DropIndex(
                name: "UX_BankStatementMatches_ActiveTransferLeg",
                schema: "finance",
                table: "BankStatementMatches");

            migrationBuilder.CreateIndex(
                name: "UX_BankStatementMatches_ActiveRecord",
                schema: "finance",
                table: "BankStatementMatches",
                columns: new[] { "CompanyId", "CandidateKind", "RecordId" },
                unique: true,
                filter: "[ReversalId] IS NULL");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNonCashCreditActuals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CreditMovements_Bank",
                schema: "finance",
                table: "CreditMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CreditMovements_Kind",
                schema: "finance",
                table: "CreditMovements");

            migrationBuilder.CreateIndex(
                name: "IX_CreditMovements_CompanyId_SourceIdentityHash",
                schema: "finance",
                table: "CreditMovements",
                columns: new[] { "CompanyId", "SourceIdentityHash" },
                unique: true,
                filter: "[Kind] IN (5,6) AND [Status] IN (1,2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CreditMovements_Bank",
                schema: "finance",
                table: "CreditMovements",
                sql: "([BankAccountId] IS NULL AND [BankAmountText] IS NULL AND [Kind] <> 6) OR ([BankAccountId] IS NOT NULL AND [BankAmountText] IS NOT NULL AND [Kind] IN (1,2,5,6))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CreditMovements_Kind",
                schema: "finance",
                table: "CreditMovements",
                sql: "[Kind] IN (1,2,3,4,5,6)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CreditMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [Kind] IN (5,6))
                BEGIN
                    THROW 52362, 'Source non-cash compensation or repayment exists; AddNonCashCreditActuals is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropIndex(
                name: "IX_CreditMovements_CompanyId_SourceIdentityHash",
                schema: "finance",
                table: "CreditMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CreditMovements_Bank",
                schema: "finance",
                table: "CreditMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CreditMovements_Kind",
                schema: "finance",
                table: "CreditMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CreditMovements_Bank",
                schema: "finance",
                table: "CreditMovements",
                sql: "([BankAccountId] IS NULL AND [BankAmountText] IS NULL) OR ([BankAccountId] IS NOT NULL AND [BankAmountText] IS NOT NULL AND [Kind] IN (1,2))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CreditMovements_Kind",
                schema: "finance",
                table: "CreditMovements",
                sql: "[Kind] IN (1,2,3,4)");
        }
    }
}

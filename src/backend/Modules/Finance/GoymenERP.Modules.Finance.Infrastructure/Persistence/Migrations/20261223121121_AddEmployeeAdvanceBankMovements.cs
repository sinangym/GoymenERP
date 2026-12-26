using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeAdvanceBankMovements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankConfirmations_Identity",
                schema: "finance",
                table: "BankConfirmations");

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                schema: "finance",
                table: "EmployeeAdvances",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Purpose",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "[Purpose] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] IN (1, 2) AND [SourceKind] IN (1, 0) AND [Version] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims",
                sql: "[Direction] IN (1,2) AND [SourceKind] IN (1,2,3,4,5,6,7,8) AND LEN([AmountText]) > 0 AND LEN([EvidenceVersion]) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankConfirmations_Identity",
                schema: "finance",
                table: "BankConfirmations",
                sql: "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceKind] IN (1,2,3,4,5,6,7,8) AND [Direction] IN (1,2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (FNS-D258): a bank advance movement, a travel advance or a bank number / claim of an advance movement is a
            // money fact the narrower checks could not hold; while one exists the migration is not rolled back.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [SourceKind] = 0)
                    OR EXISTS (SELECT 1 FROM [finance].[EmployeeAdvances] WITH (UPDLOCK, HOLDLOCK) WHERE [Purpose] <> 1)
                    OR EXISTS (SELECT 1 FROM [finance].[BankConfirmations] WITH (UPDLOCK, HOLDLOCK) WHERE [SourceKind] = 8)
                    OR EXISTS (SELECT 1 FROM [finance].[BankTransactionClaims] WITH (UPDLOCK, HOLDLOCK) WHERE [SourceKind] = 8)
                BEGIN
                    THROW 52690, 'Bank or travel employee advances exist; AddEmployeeAdvanceBankMovements is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Purpose",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankConfirmations_Identity",
                schema: "finance",
                table: "BankConfirmations");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] IN (1, 2) AND [SourceKind] = 1 AND [Version] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims",
                sql: "[Direction] IN (1,2) AND [SourceKind] IN (1,2,3,4,5,6,7) AND LEN([AmountText]) > 0 AND LEN([EvidenceVersion]) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankConfirmations_Identity",
                schema: "finance",
                table: "BankConfirmations",
                sql: "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceKind] IN (1,2,3,4,5,6,7) AND [Direction] IN (1,2)");
        }
    }
}

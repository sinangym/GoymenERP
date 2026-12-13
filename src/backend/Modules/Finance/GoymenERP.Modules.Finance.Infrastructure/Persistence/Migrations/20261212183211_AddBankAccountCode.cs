using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// YOL-D118 (SINAN-CEVAP #1189 7657376509, item 4): the bank account's optional short code, unique per company over
    /// every account that has one (filtered unique index), which the opening cheque/note file names a bank account by.
    /// Existing rows keep NULL (nothing is backfilled). Down refuses (THROW 52577) while any bank account carries a code
    /// (forward fix); a store without codes rolls back.
    /// </summary>
    public partial class AddBankAccountCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Code",
                schema: "finance",
                table: "BankAccounts",
                type: "varchar(32)",
                unicode: false,
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_BankAccounts_CompanyId_Code",
                schema: "finance",
                table: "BankAccounts",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankAccounts_Code",
                schema: "finance",
                table: "BankAccounts",
                sql: "[Code] IS NULL OR (LEN([Code]) > 0 AND DATALENGTH([Code]) = LEN([Code]) AND LEFT([Code], 1) <> ' ')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[BankAccounts] WHERE [Code] IS NOT NULL)
                BEGIN
                    THROW 52577, 'A bank account carries a code; AddBankAccountCode is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "UX_BankAccounts_CompanyId_Code",
                schema: "finance",
                table: "BankAccounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankAccounts_Code",
                schema: "finance",
                table: "BankAccounts");

            migrationBuilder.DropColumn(
                name: "Code",
                schema: "finance",
                table: "BankAccounts");
        }
    }
}

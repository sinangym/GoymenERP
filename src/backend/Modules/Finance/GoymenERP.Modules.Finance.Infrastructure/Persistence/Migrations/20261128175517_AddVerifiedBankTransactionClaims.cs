using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVerifiedBankTransactionClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BankTransactionClaims",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdentityHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceKind = table.Column<int>(type: "int", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    TransactionOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    EvidenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvidenceVersion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankTransactionClaims", x => new { x.CompanyId, x.BankAccountId, x.IdentityHash });
                    table.CheckConstraint("CK_BankTransactionClaims_Amount", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
                    table.CheckConstraint("CK_BankTransactionClaims_Facts", "[Direction] IN (1,2) AND [SourceKind] IN (1,2,3,4,5,6) AND LEN([AmountText]) > 0 AND LEN([EvidenceVersion]) > 0");
                    table.CheckConstraint("CK_BankTransactionClaims_Identity", "LEN([IdentityHash]) = 64 AND [IdentityHash] NOT LIKE '%[^0-9A-F]%'");
                    table.ForeignKey(
                        name: "FK_BankTransactionClaims_BankAccounts_CompanyId_BankAccountId",
                        columns: x => new { x.CompanyId, x.BankAccountId },
                        principalSchema: "finance",
                        principalTable: "BankAccounts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BankTransactionClaims_CompanyId_SourceKind_SourceId_BankAccountId",
                schema: "finance",
                table: "BankTransactionClaims",
                columns: new[] { "CompanyId", "SourceKind", "SourceId", "BankAccountId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[BankTransactionClaims] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52363, 'Verified bank transaction claims exist; AddVerifiedBankTransactionClaims is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "BankTransactionClaims",
                schema: "finance");
        }
    }
}

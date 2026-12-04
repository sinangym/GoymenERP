using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyPartyAccountPurchaseIntegrationCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalPurchaseIntegrationCode",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                columns: new[] { "CompanyId", "ExternalPurchaseIntegrationCode" },
                unique: true,
                filter: "[ExternalPurchaseIntegrationCode] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // KIM-D92 forward fix: a stored Mikro purchase (supplier) code would be lost with the column.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[CompanyPartyAccounts] WHERE [ExternalPurchaseIntegrationCode] IS NOT NULL)
                BEGIN
                    THROW 52545, 'A company party account holds a Mikro purchase integration code; AddCompanyPartyAccountPurchaseIntegrationCode is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "UX_CompanyPartyAccounts_ExternalPurchaseIntegrationCode",
                schema: "counterparty",
                table: "CompanyPartyAccounts");

            migrationBuilder.DropColumn(
                name: "ExternalPurchaseIntegrationCode",
                schema: "counterparty",
                table: "CompanyPartyAccounts");
        }
    }
}

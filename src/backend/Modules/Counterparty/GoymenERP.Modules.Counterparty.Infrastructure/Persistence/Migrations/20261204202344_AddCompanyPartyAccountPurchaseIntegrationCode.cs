using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// KIM-D92: the account's existing Mikro code is its sales (customer) code; the purchase (supplier) code is a new column
    /// with its own filtered unique index in the company. KIM-D102 (Sinan 2026-12-04): Up moves the stored codes by the same
    /// role rule as the opening file (KIM-D92, KIM-D101), in one statement: an account with the Supplier role gets its code as
    /// the purchase code; it keeps it as the sales code only when it also has the Customer role; an account with neither role
    /// keeps it as the sales code (EK3). The purchase index exists before the copy, and the sales codes it copies are already
    /// unique in the company. A moved account gets a new version, so an editor holding the old one is refused. No audit event
    /// is written: a migration has no actor (the BackfillDraftBuyerTax precedent); this migration and its PR are the record.
    /// Rollback: Down refuses (52545) while any purchase code is stored, so after a move the way back is a forward fix.
    /// </summary>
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

            // KIM-D102: the role rule of KIM-D92/KIM-D101 (Roles: Customer = 1, Supplier = 2). The right-hand side reads the
            // row before the update, so both fields take the code as it was stored.
            migrationBuilder.Sql("""
                UPDATE [counterparty].[CompanyPartyAccounts]
                SET [ExternalPurchaseIntegrationCode] = [ExternalIntegrationCode],
                    [ExternalIntegrationCode] = CASE WHEN [Roles] & 1 = 1 THEN [ExternalIntegrationCode] ELSE NULL END,
                    [Version] = [Version] + 1,
                    [UpdatedAtUtc] = SYSUTCDATETIME()
                WHERE [ExternalIntegrationCode] IS NOT NULL
                  AND [ExternalPurchaseIntegrationCode] IS NULL
                  AND [Roles] & 2 = 2;
                """);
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

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BindUnorderedBaseCostSharesToInvoiceLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_PurchaseInvoiceReceiptCostEffects",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoiceReceiptCostEffects_CompanyId_AcceptanceId_SourceEventId",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PurchaseInvoiceReceiptCostEffects",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects",
                columns: new[] { "CompanyId", "SourceEventId", "AcceptanceId", "InvoiceLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceReceiptCostEffects_CompanyId_AcceptanceId_SourceEventId_InvoiceLineId",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects",
                columns: new[] { "CompanyId", "AcceptanceId", "SourceEventId", "InvoiceLineId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [inventory].[PurchaseInvoiceReceiptCostEffects] WITH (UPDLOCK, HOLDLOCK)
                    GROUP BY [CompanyId], [SourceEventId], [AcceptanceId]
                    HAVING COUNT_BIG(*) > 1)
                BEGIN
                    THROW 52492, 'Distinct fiscal line cost shares exist; BindUnorderedBaseCostSharesToInvoiceLines requires a forward fix.', 1;
                END;
                """);

            migrationBuilder.DropPrimaryKey(
                name: "PK_PurchaseInvoiceReceiptCostEffects",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoiceReceiptCostEffects_CompanyId_AcceptanceId_SourceEventId_InvoiceLineId",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PurchaseInvoiceReceiptCostEffects",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects",
                columns: new[] { "CompanyId", "SourceEventId", "AcceptanceId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceReceiptCostEffects_CompanyId_AcceptanceId_SourceEventId",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects",
                columns: new[] { "CompanyId", "AcceptanceId", "SourceEventId" },
                unique: true);
        }
    }
}

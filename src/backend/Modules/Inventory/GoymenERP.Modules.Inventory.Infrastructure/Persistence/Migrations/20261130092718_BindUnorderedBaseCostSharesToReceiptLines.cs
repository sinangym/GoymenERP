using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BindUnorderedBaseCostSharesToReceiptLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
                columns: new[] { "CompanyId", "SourceEventId", "AcceptanceId", "InvoiceLineId", "MovementId", "MovementLineNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceReceiptCostEffects_CompanyId_AcceptanceId_SourceEventId_InvoiceLineId_MovementId_MovementLineNumber",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects",
                columns: new[] { "CompanyId", "AcceptanceId", "SourceEventId", "InvoiceLineId", "MovementId", "MovementLineNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [inventory].[PurchaseInvoiceReceiptCostEffects] WITH (UPDLOCK, HOLDLOCK)
                    GROUP BY [CompanyId], [SourceEventId], [AcceptanceId], [InvoiceLineId]
                    HAVING COUNT_BIG(*) > 1)
                BEGIN
                    THROW 52539, 'Distinct physical receipt line cost shares exist; BindUnorderedBaseCostSharesToReceiptLines requires a forward fix.', 1;
                END;
                """);

            migrationBuilder.DropPrimaryKey(
                name: "PK_PurchaseInvoiceReceiptCostEffects",
                schema: "inventory",
                table: "PurchaseInvoiceReceiptCostEffects");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoiceReceiptCostEffects_CompanyId_AcceptanceId_SourceEventId_InvoiceLineId_MovementId_MovementLineNumber",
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
    }
}

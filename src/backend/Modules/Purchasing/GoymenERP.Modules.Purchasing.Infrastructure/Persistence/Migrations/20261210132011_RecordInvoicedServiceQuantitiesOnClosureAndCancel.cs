using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecordInvoicedServiceQuantitiesOnClosureAndCancel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "InvoicedServiceQuantity",
                schema: "purchasing",
                table: "PurchaseOrderLineClosureEvents",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoicedServiceLinesJson",
                schema: "purchasing",
                table: "PurchaseOrderCancellationHistory",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLineClosureEvents_InvoicedService",
                schema: "purchasing",
                table: "PurchaseOrderLineClosureEvents",
                sql: "[InvoicedServiceQuantity] IS NULL OR ([InvoicedServiceQuantity] > 0 AND [Closed] = 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderCancellationHistory_InvoicedService",
                schema: "purchasing",
                table: "PurchaseOrderCancellationHistory",
                sql: "[InvoicedServiceLinesJson] IS NULL OR ISJSON([InvoicedServiceLinesJson]) = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SINAN-CEVAP 7581557712 (#1293 B review 3 P1-1): forward fix — a closure or cancel that held back an invoiced service
            // quantity is replayed from these columns; without them the order could not be rebuilt. An empty store (or one with only
            // NULLs) still rolls back. The guard reads keep their range locks until the drop.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrderLineClosureEvents] WITH (UPDLOCK, HOLDLOCK) WHERE [InvoicedServiceQuantity] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrderCancellationHistory] WITH (UPDLOCK, HOLDLOCK) WHERE [InvoicedServiceLinesJson] IS NOT NULL)
                    THROW 52555, 'Held-back invoiced service quantities require a forward fix; RecordInvoicedServiceQuantitiesOnClosureAndCancel is not rolled back.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLineClosureEvents_InvoicedService",
                schema: "purchasing",
                table: "PurchaseOrderLineClosureEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderCancellationHistory_InvoicedService",
                schema: "purchasing",
                table: "PurchaseOrderCancellationHistory");

            migrationBuilder.DropColumn(
                name: "InvoicedServiceQuantity",
                schema: "purchasing",
                table: "PurchaseOrderLineClosureEvents");

            migrationBuilder.DropColumn(
                name: "InvoicedServiceLinesJson",
                schema: "purchasing",
                table: "PurchaseOrderCancellationHistory");
        }
    }
}

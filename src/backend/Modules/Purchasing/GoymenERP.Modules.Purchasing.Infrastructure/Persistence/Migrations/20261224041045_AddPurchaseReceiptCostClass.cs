using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseReceiptCostClass : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CostClass",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatchLabels",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatchLabels_CostClass",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatchLabels",
                sql: "[CostClass] IS NULL OR [CostClass] COLLATE Latin1_General_100_BIN2 IN (N'Trade', N'Production')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The orderless receipt keeps the class inside its record, which the code before this migration refuses to read.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[PurchaseGoodsReceiptBatchLabels] WITH (UPDLOCK, HOLDLOCK) WHERE [CostClass] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [purchasing].[UnorderedPhysicalReceipts] WITH (UPDLOCK, HOLDLOCK) WHERE [RecordJson] LIKE N'%"costClass":%')
                BEGIN
                    THROW 52774, 'Receipts with a picked cost class exist; AddPurchaseReceiptCostClass is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatchLabels_CostClass",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatchLabels");

            migrationBuilder.DropColumn(
                name: "CostClass",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatchLabels");
        }
    }
}

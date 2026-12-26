using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseInvoiceClosure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_IncomingInvoiceRevisions_Snapshot",
                schema: "purchasing",
                table: "IncomingInvoiceRevisions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_IncomingInvoiceRevisions_Snapshot",
                schema: "purchasing",
                table: "IncomingInvoiceRevisions",
                sql: "[Version] > 0 AND [Status] IN (1,2,3,4,5) AND ISJSON([SnapshotJson]) = 1");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Decision",
                schema: "purchasing",
                table: "PurchaseSupplierReturns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Decision",
                schema: "purchasing",
                table: "PurchaseSupplierReturns",
                sql: "([CostBasis] IN (1,3) AND [Status] = 2 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([CostBasis] = 2 AND [Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([CostBasis] = 2 AND [Status] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR ([CostBasis] = 2 AND [Status] = 3 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Status",
                schema: "purchasing",
                table: "PurchaseSupplierReturns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Status",
                schema: "purchasing",
                table: "PurchaseSupplierReturns",
                sql: "[Status] IN (1, 2, 3) AND [CostBasis] IN (1, 2, 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[IncomingInvoiceRevisions] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 5)
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseSupplierReturns] WITH (UPDLOCK, HOLDLOCK) WHERE [CostBasis] = 3)
                BEGIN
                    THROW 52692, 'Closed purchase invoices or returns at the order price exist; AddPurchaseInvoiceClosure is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_IncomingInvoiceRevisions_Snapshot",
                schema: "purchasing",
                table: "IncomingInvoiceRevisions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_IncomingInvoiceRevisions_Snapshot",
                schema: "purchasing",
                table: "IncomingInvoiceRevisions",
                sql: "[Version] > 0 AND [Status] IN (1,2,3,4) AND ISJSON([SnapshotJson]) = 1");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Decision",
                schema: "purchasing",
                table: "PurchaseSupplierReturns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Decision",
                schema: "purchasing",
                table: "PurchaseSupplierReturns",
                sql: "([CostBasis] = 1 AND [Status] = 2 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([CostBasis] = 2 AND [Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([CostBasis] = 2 AND [Status] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR ([CostBasis] = 2 AND [Status] = 3 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Status",
                schema: "purchasing",
                table: "PurchaseSupplierReturns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseSupplierReturns_Status",
                schema: "purchasing",
                table: "PurchaseSupplierReturns",
                sql: "[Status] IN (1, 2, 3) AND [CostBasis] IN (1, 2)");
        }
    }
}

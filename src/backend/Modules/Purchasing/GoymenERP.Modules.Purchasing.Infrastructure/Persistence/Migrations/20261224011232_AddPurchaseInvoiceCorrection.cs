using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseInvoiceCorrection : Migration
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
                sql: "[Version] > 0 AND [Status] IN (1,2,3,4,5,6) AND ISJSON([SnapshotJson]) = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[IncomingInvoiceRevisions] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 6)
                BEGIN
                    THROW 52760, 'Purchase invoices that wait for a corrected one exist; AddPurchaseInvoiceCorrection is not rolled back (forward fix).', 1;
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
                sql: "[Version] > 0 AND [Status] IN (1,2,3,4,5) AND ISJSON([SnapshotJson]) = 1");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KeepPurchaseInvoiceCostReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TRIGGER [inventory].[TR_PurchaseInvoiceCostReversals_Immutable]
                ON [inventory].[PurchaseInvoiceCostReversals] AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 52753, 'Purchase invoice cost reversals are immutable; use a reviewed forward correction.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing is lost with the trigger: every row stays.
            migrationBuilder.Sql("DROP TRIGGER [inventory].[TR_PurchaseInvoiceCostReversals_Immutable];");
        }
    }
}

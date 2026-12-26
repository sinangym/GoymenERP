using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// SAT-D320 (3): the last pieces of a label may leave with a definite shipment at a lower scale weight; the kilograms that
    /// stay have no piece, and a stock count takes them to zero. Pieces without kilograms stay impossible everywhere.
    /// </summary>
    public partial class AllowShipmentWeightResidue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Balances_PieceCount",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Balances_PieceCount",
                schema: "inventory",
                table: "Balances",
                sql: "[PieceCount] IS NULL OR ([PieceCount] = 0 AND [QuantityKg] >= 0) OR ([PieceCount] > 0 AND [QuantityKg] > 0)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockCounts_PieceCount",
                schema: "inventory",
                table: "StockCounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockCounts_PieceCount",
                schema: "inventory",
                table: "StockCounts",
                sql: "([BookPieceCount] IS NULL AND [CountedPieceCount] IS NULL) OR ([BookPieceCount] IS NOT NULL AND [CountedPieceCount] IS NOT NULL AND (([BookPieceCount] = 0 AND [BookKg] = 0) OR ([BookPieceCount] > 0 AND [BookKg] > 0) OR ([BookPieceCount] = 0 AND [BookKg] > 0 AND [CountedPieceCount] = 0 AND [CountedKg] = 0)) AND (([CountedPieceCount] = 0 AND [CountedKg] = 0) OR ([CountedPieceCount] > 0 AND [CountedKg] > 0)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [inventory].[Balances] WHERE [PieceCount] = 0 AND [QuantityKg] > 0)
                    OR EXISTS (SELECT 1 FROM [inventory].[StockCounts] WHERE [BookPieceCount] = 0 AND [BookKg] > 0)
                BEGIN
                    THROW 52663, 'Kilograms left without a piece by a definite shipment (or their stock count) exist; AllowShipmentWeightResidue is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Balances_PieceCount",
                schema: "inventory",
                table: "Balances");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Balances_PieceCount",
                schema: "inventory",
                table: "Balances",
                sql: "[PieceCount] IS NULL OR ([PieceCount] = 0 AND [QuantityKg] = 0) OR ([PieceCount] > 0 AND [QuantityKg] > 0)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockCounts_PieceCount",
                schema: "inventory",
                table: "StockCounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockCounts_PieceCount",
                schema: "inventory",
                table: "StockCounts",
                sql: "([BookPieceCount] IS NULL AND [CountedPieceCount] IS NULL) OR ([BookPieceCount] IS NOT NULL AND [CountedPieceCount] IS NOT NULL AND (([BookPieceCount] = 0 AND [BookKg] = 0) OR ([BookPieceCount] > 0 AND [BookKg] > 0)) AND (([CountedPieceCount] = 0 AND [CountedKg] = 0) OR ([CountedPieceCount] > 0 AND [CountedKg] > 0)))");
        }
    }
}

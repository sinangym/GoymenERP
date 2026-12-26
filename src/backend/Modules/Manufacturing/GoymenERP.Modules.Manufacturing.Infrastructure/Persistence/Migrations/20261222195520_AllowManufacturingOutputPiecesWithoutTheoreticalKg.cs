using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// AK-7 (URT-D112): a counted output of a product whose card gives no kg per piece is stored with its pieces and weighed
    /// kg and without a theoretical figure. Only the check constraint widens; no row changes. <c>Down</c> refuses
    /// (<c>THROW 52658</c>) while such an output exists (forward fix), and narrows the check freely otherwise.
    /// </summary>
    public partial class AllowManufacturingOutputPiecesWithoutTheoreticalKg : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Facts_OutputPieces",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Facts_OutputPieces",
                schema: "manufacturing",
                table: "Facts",
                sql: "([OutputPieceCount] IS NULL AND [OutputTheoreticalKgPerPiece] IS NULL AND [OutputTheoreticalKgPerPieceSource] IS NULL) OR ([OutputPieceCount] IS NOT NULL AND [Kind] = 3 AND [OutputClass] IN (1, 2, 3, 4) AND [OutputPieceCount] > 0 AND (([OutputTheoreticalKgPerPiece] IS NULL AND [OutputTheoreticalKgPerPieceSource] IS NULL) OR ([OutputTheoreticalKgPerPiece] IS NOT NULL AND [OutputTheoreticalKgPerPieceSource] IS NOT NULL AND [OutputTheoreticalKgPerPiece] > 0 AND LEN([OutputTheoreticalKgPerPieceSource]) > 0)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The narrower check cannot hold a counted output without a theoretical figure, and none may be invented for it.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [manufacturing].[Facts]
                        WHERE [OutputPieceCount] IS NOT NULL AND [OutputTheoreticalKgPerPiece] IS NULL)
                    THROW 52658, 'Counted manufacturing outputs without a theoretical kg per piece exist; AllowManufacturingOutputPiecesWithoutTheoreticalKg is not rolled back (forward fix).', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Facts_OutputPieces",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Facts_OutputPieces",
                schema: "manufacturing",
                table: "Facts",
                sql: "([OutputPieceCount] IS NULL AND [OutputTheoreticalKgPerPiece] IS NULL AND [OutputTheoreticalKgPerPieceSource] IS NULL) OR ([OutputPieceCount] IS NOT NULL AND [OutputTheoreticalKgPerPiece] IS NOT NULL AND [OutputTheoreticalKgPerPieceSource] IS NOT NULL AND [Kind] = 3 AND [OutputClass] IN (1, 2, 3, 4) AND [OutputPieceCount] > 0 AND [OutputTheoreticalKgPerPiece] > 0 AND LEN([OutputTheoreticalKgPerPieceSource]) > 0)");
        }
    }
}

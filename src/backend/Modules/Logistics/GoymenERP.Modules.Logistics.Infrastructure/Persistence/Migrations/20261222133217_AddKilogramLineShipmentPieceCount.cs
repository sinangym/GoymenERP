using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddKilogramLineShipmentPieceCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PieceCount",
                schema: "logistics",
                table: "LoadingShares",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PieceCount",
                schema: "logistics",
                table: "DispatchNoteLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PieceCount",
                schema: "logistics",
                table: "CustomerReturns",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_PieceCount",
                schema: "logistics",
                table: "LoadingShares",
                sql: "[PieceCount] IS NULL OR ([PieceCount] > 0 AND [Kind] = 2 AND [QuantityKg] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DispatchNoteLines_PieceCount",
                schema: "logistics",
                table: "DispatchNoteLines",
                sql: "[PieceCount] IS NULL OR [PieceCount] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_PieceCount",
                schema: "logistics",
                table: "CustomerReturns",
                sql: "[PieceCount] IS NULL OR [PieceCount] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a recorded piece count is a physical fact and must not be dropped.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[LoadingShares] WHERE [PieceCount] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [logistics].[DispatchNoteLines] WHERE [PieceCount] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [logistics].[CustomerReturns] WHERE [PieceCount] IS NOT NULL)
                BEGIN
                    THROW 52650, 'Kilogram line piece counts exist; AddKilogramLineShipmentPieceCount is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_PieceCount",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DispatchNoteLines_PieceCount",
                schema: "logistics",
                table: "DispatchNoteLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_PieceCount",
                schema: "logistics",
                table: "CustomerReturns");

            migrationBuilder.DropColumn(
                name: "PieceCount",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropColumn(
                name: "PieceCount",
                schema: "logistics",
                table: "DispatchNoteLines");

            migrationBuilder.DropColumn(
                name: "PieceCount",
                schema: "logistics",
                table: "CustomerReturns");
        }
    }
}

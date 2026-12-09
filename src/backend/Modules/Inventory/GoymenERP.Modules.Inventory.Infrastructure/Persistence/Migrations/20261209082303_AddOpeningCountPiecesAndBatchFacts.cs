using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B5 (KIM-D90, KIM-D128, YOL-D82): an opening count line keeps its counted pieces, and an opening batch line keeps the
    /// Mikro comparison code, the pieces, the theoretical-weight flag, the owner of stock the company does not own and the
    /// counter's note. Down is a forward-fix guard (THROW 52552, used by no other migration): it refuses while any recorded
    /// count line or batch line carries one of these facts, since dropping them would lose what was counted and approved.
    /// </summary>
    public partial class AddOpeningCountPiecesAndBatchFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PieceCount",
                schema: "inventory",
                table: "OpeningCountLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MikroStockCode",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Note",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerCompanyAccountId",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerPartyId",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PieceCount",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TheoreticalWeight",
                schema: "inventory",
                table: "OpeningBatchLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningCountLines_Pieces",
                schema: "inventory",
                table: "OpeningCountLines",
                sql: "[PieceCount] IS NULL OR [PieceCount] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBatchLines_CountFacts",
                schema: "inventory",
                table: "OpeningBatchLines",
                sql: "([PieceCount] IS NULL OR [PieceCount] > 0) AND (([OwnerPartyId] IS NULL AND [OwnerCompanyAccountId] IS NULL) OR ([OwnerPartyId] IS NOT NULL AND [OwnerCompanyAccountId] IS NOT NULL AND [OwnerPartyId] <> '00000000-0000-0000-0000-000000000000' AND [OwnerCompanyAccountId] <> '00000000-0000-0000-0000-000000000000')) AND ([TheoreticalWeight] = 0 OR LEN([Note]) > 0) AND ([Note] IS NULL OR LEN([Note]) > 0) AND ([MikroStockCode] IS NULL OR LEN([MikroStockCode]) > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[OpeningCountLines] WHERE [PieceCount] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [inventory].[OpeningBatchLines] WHERE [PieceCount] IS NOT NULL
                        OR [MikroStockCode] IS NOT NULL OR [TheoreticalWeight] = 1 OR [OwnerPartyId] IS NOT NULL OR [Note] IS NOT NULL)
                BEGIN
                    THROW 52552, 'Opening counts or batch lines carry pieces, owners or notes; AddOpeningCountPiecesAndBatchFacts is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningCountLines_Pieces",
                schema: "inventory",
                table: "OpeningCountLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBatchLines_CountFacts",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "PieceCount",
                schema: "inventory",
                table: "OpeningCountLines");

            migrationBuilder.DropColumn(
                name: "MikroStockCode",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "Note",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "OwnerCompanyAccountId",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "OwnerPartyId",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "PieceCount",
                schema: "inventory",
                table: "OpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "TheoreticalWeight",
                schema: "inventory",
                table: "OpeningBatchLines");
        }
    }
}

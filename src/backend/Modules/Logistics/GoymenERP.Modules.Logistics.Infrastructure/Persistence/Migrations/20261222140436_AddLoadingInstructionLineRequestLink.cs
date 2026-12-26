using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadingInstructionLineRequestLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsIndependentShipment",
                schema: "logistics",
                table: "LoadingInstructionLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesShipmentRequestId",
                schema: "logistics",
                table: "LoadingInstructionLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingInstructionLines_RequestLink",
                schema: "logistics",
                table: "LoadingInstructionLines",
                sql: "[SalesShipmentRequestId] IS NULL OR ([SalesShipmentRequestId] <> '00000000-0000-0000-0000-000000000000' AND [IsIndependentShipment] = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // S29 forward fix: a recorded request link or independent-shipment declaration is what Sales attributes shipments by;
            // dropping it would silently turn linked shipments into independent ones. Refuse while any line carries one.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[LoadingInstructionLines]
                           WHERE [SalesShipmentRequestId] IS NOT NULL OR [IsIndependentShipment] = 1)
                BEGIN
                    THROW 52638, 'Loading instruction lines carry a recorded shipment request link or an independent-shipment declaration; AddLoadingInstructionLineRequestLink is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingInstructionLines_RequestLink",
                schema: "logistics",
                table: "LoadingInstructionLines");

            migrationBuilder.DropColumn(
                name: "IsIndependentShipment",
                schema: "logistics",
                table: "LoadingInstructionLines");

            migrationBuilder.DropColumn(
                name: "SalesShipmentRequestId",
                schema: "logistics",
                table: "LoadingInstructionLines");
        }
    }
}

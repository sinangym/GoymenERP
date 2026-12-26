using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransferSubcontractOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SubcontractOrderId",
                schema: "inventory",
                table: "TransferDispatches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferDispatches_SubcontractOrder",
                schema: "inventory",
                table: "TransferDispatches",
                sql: "[SubcontractOrderId] IS NULL OR [SubcontractOrderId] <> '00000000-0000-0000-0000-000000000000'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[TransferDispatches] WHERE [SubcontractOrderId] IS NOT NULL)
                BEGIN
                    THROW 52681, 'Goods left on a subcontract order; AddTransferSubcontractOrder is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferDispatches_SubcontractOrder",
                schema: "inventory",
                table: "TransferDispatches");

            migrationBuilder.DropColumn(
                name: "SubcontractOrderId",
                schema: "inventory",
                table: "TransferDispatches");
        }
    }
}

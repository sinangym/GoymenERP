using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseServiceProductLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UnitIsMeasure",
                schema: "purchasing",
                table: "PurchaseRequestLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsService",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "UnitIsMeasure",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "InvoiceServiceLineBindings",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderVersion = table.Column<long>(type: "bigint", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(24,6)", precision: 24, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceServiceLineBindings", x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.OrderId, x.OrderLineId });
                    table.CheckConstraint("CK_InvoiceServiceLineBindings_Source", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceLineId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' AND [OrderVersion] > 0 AND [Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_InvoiceServiceLineBindings_IncomingInvoices_CompanyId_InvoiceId",
                        columns: x => new { x.CompanyId, x.InvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoices",
                        principalColumns: new[] { "CompanyId", "InvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceServiceLineBindings_PurchaseOrderLines_CompanyId_OrderId_OrderLineId",
                        columns: x => new { x.CompanyId, x.OrderId, x.OrderLineId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrderLines",
                        principalColumns: new[] { "CompanyId", "OrderId", "LineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseRequestLines_UnitKind",
                schema: "purchasing",
                table: "PurchaseRequestLines",
                sql: "[UnitIsKilogram] = 0 OR [UnitIsMeasure] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_Service",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                sql: "[IsService] = 0 OR ([Kind] = 1 AND [Accepted] = 0 AND [DefinitiveReturned] = 0 AND [TheoreticalKilogramsPerUnit] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_UnitKind",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                sql: "([UnitIsKilogram] = 0 OR [UnitIsMeasure] = 0) AND ([UnitIsMeasure] = 0 OR [IsService] = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceServiceLineBindings_OrderLine",
                schema: "purchasing",
                table: "InvoiceServiceLineBindings",
                columns: new[] { "CompanyId", "OrderId", "OrderLineId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // B2c-2: forward fix — a service (HZM) purchase line, a service measure (saat) or a service-line invoice binding
            // would lose its meaning without these columns; an empty store still rolls back. #1293 A P3-3: the guard reads keep
            // their range locks (UPDLOCK, HOLDLOCK) like the 52373/52376 guards, so no row can commit between the guard and the drop.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[InvoiceServiceLineBindings] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrderLines] WITH (UPDLOCK, HOLDLOCK) WHERE [IsService] = 1 OR [UnitIsMeasure] = 1)
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseRequestLines] WITH (UPDLOCK, HOLDLOCK) WHERE [UnitIsMeasure] = 1)
                    THROW 52554, 'Purchase service product lines require a forward fix; AddPurchaseServiceProductLines is not rolled back.', 1;
                """);

            migrationBuilder.DropTable(
                name: "InvoiceServiceLineBindings",
                schema: "purchasing");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseRequestLines_UnitKind",
                schema: "purchasing",
                table: "PurchaseRequestLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_Service",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_UnitKind",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "UnitIsMeasure",
                schema: "purchasing",
                table: "PurchaseRequestLines");

            migrationBuilder.DropColumn(
                name: "IsService",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "UnitIsMeasure",
                schema: "purchasing",
                table: "PurchaseOrderLines");
        }
    }
}

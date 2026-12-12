using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B2c-3 (SINAN-CEVAP 2026-12-09/10 on Issue #1189, comments 7567469098 item 2 and 7592231410): a service (HZM) order line is
    /// invoiced without a dispatch note. The four dispatch columns of an invoice line become nullable — all set (a shipment
    /// share) or all null with <c>ServiceUnitIsKilogram</c> set (a service line), <c>CK_InvoiceLines_Source</c> — the active
    /// shipment index skips service lines, an index by order line serves the cap sum, and a cancellation keeps the service
    /// quantities that stayed invoiced (<c>InvoicedServiceLinesJson</c>). Up keeps every existing row as it is. Down refuses
    /// (52556, used by no other migration) while a service invoice line or such a cancellation exists (forward fix).
    /// </summary>
    public partial class AllowServiceLineInvoicing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_InvoiceLines_ActiveShipment",
                schema: "sales",
                table: "InvoiceLines");

            SalesServiceLineInvoiceGuards.DropLineChecks(migrationBuilder);

            migrationBuilder.AlterColumn<Guid>(
                name: "ShipmentId",
                schema: "sales",
                table: "InvoiceLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<int>(
                name: "NoteLineNo",
                schema: "sales",
                table: "InvoiceLines",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<string>(
                name: "DispatchNoteNumber",
                schema: "sales",
                table: "InvoiceLines",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(64)",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<Guid>(
                name: "DispatchNoteId",
                schema: "sales",
                table: "InvoiceLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            SalesServiceLineInvoiceGuards.AddLineChecks(migrationBuilder);

            migrationBuilder.AddColumn<bool>(
                name: "ServiceUnitIsKilogram",
                schema: "sales",
                table: "InvoiceLines",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoicedServiceLinesJson",
                schema: "sales",
                table: "DraftCancellations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_CompanyId_SalesOrderLineId",
                schema: "sales",
                table: "InvoiceLines",
                columns: new[] { "CompanyId", "SalesOrderLineId" });

            migrationBuilder.CreateIndex(
                name: "UX_InvoiceLines_ActiveShipment",
                schema: "sales",
                table: "InvoiceLines",
                columns: new[] { "CompanyId", "ShipmentId" },
                unique: true,
                filter: "[ReleasedAtUtc] IS NULL AND [ShipmentId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InvoiceLines_Source",
                schema: "sales",
                table: "InvoiceLines",
                sql: "([ShipmentId] IS NOT NULL AND [DispatchNoteId] IS NOT NULL AND [DispatchNoteNumber] IS NOT NULL AND [NoteLineNo] IS NOT NULL AND [ServiceUnitIsKilogram] IS NULL) OR ([ShipmentId] IS NULL AND [DispatchNoteId] IS NULL AND [DispatchNoteNumber] IS NULL AND [NoteLineNo] IS NULL AND [TheoreticalKg] IS NULL AND [ActualKg] IS NULL AND [ServiceUnitIsKilogram] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DraftCancellations_InvoicedServiceLines",
                schema: "sales",
                table: "DraftCancellations",
                sql: "[InvoicedServiceLinesJson] IS NULL OR ISJSON([InvoicedServiceLinesJson]) = 1");

            // The service line's unit flag is as immutable as the rest of an invoice line.
            migrationBuilder.Sql(SalesServiceLineInvoiceGuards.InvoiceLineGuardWithServiceLinesSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SalesServiceLineInvoiceGuards.DownGuardSql);

            migrationBuilder.Sql(SalesPieceLineKilogramGuards.InvoiceLineGuardWithKilogramsSql);

            migrationBuilder.DropIndex(
                name: "IX_InvoiceLines_CompanyId_SalesOrderLineId",
                schema: "sales",
                table: "InvoiceLines");

            migrationBuilder.DropIndex(
                name: "UX_InvoiceLines_ActiveShipment",
                schema: "sales",
                table: "InvoiceLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InvoiceLines_Source",
                schema: "sales",
                table: "InvoiceLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DraftCancellations_InvoicedServiceLines",
                schema: "sales",
                table: "DraftCancellations");

            migrationBuilder.DropColumn(
                name: "ServiceUnitIsKilogram",
                schema: "sales",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "InvoicedServiceLinesJson",
                schema: "sales",
                table: "DraftCancellations");

            SalesServiceLineInvoiceGuards.DropLineChecks(migrationBuilder);

            migrationBuilder.AlterColumn<Guid>(
                name: "ShipmentId",
                schema: "sales",
                table: "InvoiceLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "NoteLineNo",
                schema: "sales",
                table: "InvoiceLines",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "DispatchNoteNumber",
                schema: "sales",
                table: "InvoiceLines",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "DispatchNoteId",
                schema: "sales",
                table: "InvoiceLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            SalesServiceLineInvoiceGuards.AddLineChecks(migrationBuilder);

            migrationBuilder.CreateIndex(
                name: "UX_InvoiceLines_ActiveShipment",
                schema: "sales",
                table: "InvoiceLines",
                columns: new[] { "CompanyId", "ShipmentId" },
                unique: true,
                filter: "[ReleasedAtUtc] IS NULL");
        }
    }
}

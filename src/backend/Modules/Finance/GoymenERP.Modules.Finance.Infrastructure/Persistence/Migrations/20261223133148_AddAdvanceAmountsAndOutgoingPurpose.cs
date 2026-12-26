using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdvanceAmountsAndOutgoingPurpose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "PaymentAllocations",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "ManualBankPayments",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "GivenInstruments",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                schema: "finance",
                table: "GivenInstruments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "Allocations",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            // inceleme: the chosen purpose is 1, 2 or 3 (FinanceOutgoingPurposeV1) or none.
            migrationBuilder.AddCheckConstraint(
                name: "CK_GivenInstruments_Purpose",
                schema: "finance",
                table: "GivenInstruments",
                sql: "[Purpose] IS NULL OR [Purpose] IN (1,2,3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Purpose",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[Purpose] IS NULL OR [Purpose] IN (1,2,3)");

            migrationBuilder.CreateTable(
                name: "InvoicePurchaseOrders",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurchaseOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoicePurchaseOrders", x => new { x.CompanyId, x.InvoiceId, x.PurchaseOrderId });
                    table.CheckConstraint("CK_InvoicePurchaseOrders_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_InvoicePurchaseOrders_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D150/D166/D253: a frozen advance amount, a chosen purpose or an invoice's orders are recorded facts
            // (Accounting posted from them; the linked-advance rule reads them). Refuse while any is set (forward fix); an
            // empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ReceiptDrafts] WITH (UPDLOCK, HOLDLOCK) WHERE [AdvanceAmountText] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [finance].[ManualBankPayments] WITH (UPDLOCK, HOLDLOCK) WHERE [AdvanceAmountText] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [finance].[GivenInstruments] WITH (UPDLOCK, HOLDLOCK) WHERE [AdvanceAmountText] IS NOT NULL OR [Purpose] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentMovements] WITH (UPDLOCK, HOLDLOCK)
                              WHERE [AdvanceAmountText] IS NOT NULL OR [Purpose] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [finance].[Allocations] WITH (UPDLOCK, HOLDLOCK) WHERE [AdvanceAmountText] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [finance].[PaymentAllocations] WITH (UPDLOCK, HOLDLOCK) WHERE [AdvanceAmountText] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [finance].[InvoicePurchaseOrders] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52689, 'An advance amount, an outgoing purpose or an invoice order is recorded; AddAdvanceAmountsAndOutgoingPurpose is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_GivenInstruments_Purpose",
                schema: "finance",
                table: "GivenInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Purpose",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropTable(
                name: "InvoicePurchaseOrders",
                schema: "finance");

            migrationBuilder.DropColumn(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "GivenInstruments");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "finance",
                table: "GivenInstruments");

            migrationBuilder.DropColumn(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "AdvanceAmountText",
                schema: "finance",
                table: "Allocations");
        }
    }
}

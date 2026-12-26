using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// AG-080: the supplier return invoice, the physical return share it bills and its attempts, and the outbox's fourth message type.
    /// Pure DDL; no existing return is linked. Down refuses (THROW 52624) while any of these records or events exists.
    /// </summary>
    public partial class AddSupplierReturnInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages");

            migrationBuilder.CreateTable(
                name: "SupplierReturnInvoiceAttempts",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RefusalJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierReturnInvoiceAttempts", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_SupplierReturnInvoiceAttempts_Result", "([SnapshotJson] IS NOT NULL AND ISJSON([SnapshotJson]) = 1 AND [RefusalJson] IS NULL) OR ([SnapshotJson] IS NULL AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)");
                    table.ForeignKey(
                        name: "FK_SupplierReturnInvoiceAttempts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierReturnInvoices",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    PayableAmount = table.Column<decimal>(type: "decimal(24,6)", precision: 24, scale: 6, nullable: true),
                    OfficialDocumentNo = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Ettn = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PreparedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ApprovedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierReturnInvoices", x => new { x.CompanyId, x.ReturnInvoiceId });
                    table.CheckConstraint("CK_SupplierReturnInvoices_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ReturnInvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [SupplierPartyId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0 AND LEN([PreparedBy]) > 0 AND ISJSON([SnapshotJson]) = 1");
                    table.CheckConstraint("CK_SupplierReturnInvoices_State", "[Status] IN (1,2,3,4,5) AND ([PayableAmount] IS NULL OR [PayableAmount] > 0) AND ([ApprovedBy] IS NULL OR (LEN([ApprovedBy]) > 0 AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2)) AND ([Status] <> 1 OR [ApprovedBy] IS NULL) AND ([Status] NOT IN (2,3,4) OR ([ApprovedBy] IS NOT NULL AND [PayableAmount] IS NOT NULL)) AND (([Status] IN (3,4) AND [OfficialDocumentNo] IS NOT NULL AND LEN([OfficialDocumentNo]) > 0) OR ([Status] NOT IN (3,4) AND [OfficialDocumentNo] IS NULL AND [Ettn] IS NULL)) AND ([Ettn] IS NULL OR [Ettn] <> '00000000-0000-0000-0000-000000000000')");
                    table.ForeignKey(
                        name: "FK_SupplierReturnInvoices_IncomingInvoices_CompanyId_OriginalInvoiceId",
                        columns: x => new { x.CompanyId, x.OriginalInvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoices",
                        principalColumns: new[] { "CompanyId", "InvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierReturnInvoiceShares",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierReturnLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalInvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupplierReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoodsAcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(24,6)", precision: 24, scale: 6, nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierReturnInvoiceShares", x => new { x.CompanyId, x.ReturnInvoiceId, x.SupplierReturnLineId, x.OriginalInvoiceLineId });
                    table.CheckConstraint("CK_SupplierReturnInvoiceShares_Share", "[SupplierReturnLineId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalInvoiceLineId] <> '00000000-0000-0000-0000-000000000000' AND [GoodsAcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [Quantity] > 0 AND [QuantityKg] > 0");
                    table.ForeignKey(
                        name: "FK_SupplierReturnInvoiceShares_IncomingInvoices_CompanyId_OriginalInvoiceId",
                        columns: x => new { x.CompanyId, x.OriginalInvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoices",
                        principalColumns: new[] { "CompanyId", "InvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierReturnInvoiceShares_PurchaseSupplierReturns_CompanyId_SupplierReturnId",
                        columns: x => new { x.CompanyId, x.SupplierReturnId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseSupplierReturns",
                        principalColumns: new[] { "CompanyId", "ReturnId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierReturnInvoiceShares_SupplierReturnInvoices_CompanyId_ReturnInvoiceId",
                        columns: x => new { x.CompanyId, x.ReturnInvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "SupplierReturnInvoices",
                        principalColumns: new[] { "CompanyId", "ReturnInvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages",
                sql: "[EventType] IN ('purchasing.order-line.closed.v1', 'purchasing.order-line.revived.v1', 'purchasing.invoice.finalized.v1', 'purchasing.supplier-return-invoice.finalized.v1')");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturnInvoices_OriginalInvoice",
                schema: "purchasing",
                table: "SupplierReturnInvoices",
                columns: new[] { "CompanyId", "OriginalInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "UX_SupplierReturnInvoices_Ettn",
                schema: "purchasing",
                table: "SupplierReturnInvoices",
                columns: new[] { "CompanyId", "Ettn" },
                unique: true,
                filter: "[Ettn] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_SupplierReturnInvoices_OfficialDocumentNo",
                schema: "purchasing",
                table: "SupplierReturnInvoices",
                columns: new[] { "CompanyId", "OfficialDocumentNo" },
                unique: true,
                filter: "[OfficialDocumentNo] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturnInvoiceShares_CompanyId_OriginalInvoiceId",
                schema: "purchasing",
                table: "SupplierReturnInvoiceShares",
                columns: new[] { "CompanyId", "OriginalInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturnInvoiceShares_GoodsAcceptance",
                schema: "purchasing",
                table: "SupplierReturnInvoiceShares",
                columns: new[] { "CompanyId", "GoodsAcceptanceId" });

            migrationBuilder.CreateIndex(
                name: "UX_SupplierReturnInvoiceShares_LivingShare",
                schema: "purchasing",
                table: "SupplierReturnInvoiceShares",
                columns: new[] { "CompanyId", "SupplierReturnId", "SupplierReturnLineId", "OriginalInvoiceLineId" },
                unique: true,
                filter: "[Released] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[SupplierReturnInvoices] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [purchasing].[SupplierReturnInvoiceAttempts] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [purchasing].[OutboxMessages] WITH (UPDLOCK, HOLDLOCK) WHERE [EventType] = 'purchasing.supplier-return-invoice.finalized.v1')
                BEGIN
                    THROW 52624, 'Supplier return invoices, their attempts or events exist; AddSupplierReturnInvoices is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "SupplierReturnInvoiceAttempts",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "SupplierReturnInvoiceShares",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "SupplierReturnInvoices",
                schema: "purchasing");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages",
                sql: "[EventType] IN ('purchasing.order-line.closed.v1', 'purchasing.order-line.revived.v1', 'purchasing.invoice.finalized.v1')");
        }
    }
}

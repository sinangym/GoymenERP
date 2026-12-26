using System;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// AG-109 (DEC-SAL-003, K-04): the versioned shipment requests of Sales order lines — the line ledger, its append-only request
    /// revisions and the attempts. Pure DDL in Up. Down is a forward fix: it refuses (THROW 52622) while any request is recorded.
    /// The target model and the <c>[DbContext]</c>/<c>[Migration]</c> attributes are in the generated <c>.Designer.cs</c> (R17).
    /// </summary>
    public partial class AddShipmentRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShipmentRequestLedgers",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentRequestLedgers", x => new { x.CompanyId, x.OrderLineId });
                    table.CheckConstraint("CK_ShipmentRequestLedgers_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [UnitId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_ShipmentRequestLedgers_Quantity", SalesDbContext.ShipmentRequestLedgerQuantityConstraint);
                    table.CheckConstraint("CK_ShipmentRequestLedgers_Text", "LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_ShipmentRequestLedgers_Drafts_CompanyId_OrderId",
                        columns: x => new { x.CompanyId, x.OrderId },
                        principalSchema: "sales",
                        principalTable: "Drafts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShipmentRequestLedgers_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShipmentRequestRevisions",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Delta = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RequestedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DeliveryAddress = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Change = table.Column<int>(type: "int", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ShippedBefore = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentRequestRevisions", x => new { x.CompanyId, x.RequestId, x.Revision });
                    table.CheckConstraint("CK_ShipmentRequestRevisions_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [RequestId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_ShipmentRequestRevisions_Facts", SalesDbContext.ShipmentRequestRevisionFactsConstraint);
                    table.ForeignKey(
                        name: "FK_ShipmentRequestRevisions_ShipmentRequestLedgers_CompanyId_OrderLineId",
                        columns: x => new { x.CompanyId, x.OrderLineId },
                        principalSchema: "sales",
                        principalTable: "ShipmentRequestLedgers",
                        principalColumns: new[] { "CompanyId", "OrderLineId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShipmentRequestRevisions_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShipmentRequestAttempts",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RefusalJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentRequestAttempts", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_ShipmentRequestAttempts_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
                    table.CheckConstraint("CK_ShipmentRequestAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
                    table.CheckConstraint("CK_ShipmentRequestAttempts_Command", SalesDbContext.ShipmentRequestAttemptCommandConstraint);
                    table.CheckConstraint("CK_ShipmentRequestAttempts_Outcome", SalesDbContext.ShipmentRequestAttemptOutcomeConstraint);
                    table.ForeignKey(
                        name: "FK_ShipmentRequestAttempts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentRequestLedgers_Order",
                schema: "sales",
                table: "ShipmentRequestLedgers",
                columns: new[] { "CompanyId", "OrderId" });

            migrationBuilder.CreateIndex(
                name: "UX_ShipmentRequestRevisions_Sequence",
                schema: "sales",
                table: "ShipmentRequestRevisions",
                columns: new[] { "CompanyId", "OrderLineId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentRequestRevisions_Order",
                schema: "sales",
                table: "ShipmentRequestRevisions",
                columns: new[] { "CompanyId", "OrderId" });

            // A9: the revisions and attempts are append-only in SQL too.
            migrationBuilder.Sql("""
                CREATE TRIGGER [sales].[TR_ShipmentRequestRevisions_RejectMutation]
                ON [sales].[ShipmentRequestRevisions]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 52636, 'Sales shipment request revisions are append-only.', 1;
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER [sales].[TR_ShipmentRequestAttempts_RejectMutation]
                ON [sales].[ShipmentRequestAttempts]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 52637, 'Sales shipment request attempt records are immutable.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[ShipmentRequestLedgers])
                    OR EXISTS (SELECT 1 FROM [sales].[ShipmentRequestAttempts])
                BEGIN
                    THROW 52622, 'Sales shipment requests are recorded; AddShipmentRequests is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(name: "ShipmentRequestRevisions", schema: "sales");
            migrationBuilder.DropTable(name: "ShipmentRequestAttempts", schema: "sales");
            migrationBuilder.DropTable(name: "ShipmentRequestLedgers", schema: "sales");
        }
    }
}

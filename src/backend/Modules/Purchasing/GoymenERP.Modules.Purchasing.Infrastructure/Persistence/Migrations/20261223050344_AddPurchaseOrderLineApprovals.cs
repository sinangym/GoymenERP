using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseOrderLineApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurchaseOrderLineApprovalEvents",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderVersionAfter = table.Column<long>(type: "bigint", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Decision = table.Column<bool>(type: "bit", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Step = table.Column<int>(type: "int", nullable: true),
                    Approved = table.Column<bool>(type: "bit", nullable: true),
                    Outcome = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    PreparedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrderLineApprovalEvents", x => new { x.CompanyId, x.OrderId, x.OrderVersionAfter });
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalEvents_Department", "([Kind] = 2 AND [DepartmentId] IS NOT NULL AND [DepartmentId] <> '00000000-0000-0000-0000-000000000000') OR ([Kind] IN (1, 3) AND [DepartmentId] IS NULL)");
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalEvents_Event", "([Decision] = 0 AND [Kind] IN (2, 3) AND [Step] IS NULL AND [Approved] IS NULL AND [Outcome] IS NULL AND [Reason] IS NULL AND [RecordedBy] COLLATE Latin1_General_100_BIN2 = [PreparedBy] COLLATE Latin1_General_100_BIN2) OR ([Decision] = 1 AND [Step] IS NOT NULL AND (([Kind] = 1 AND [Step] = 1) OR ([Kind] = 2 AND [Step] IN (1, 2)) OR ([Kind] = 3 AND [Step] IN (2, 3))) AND [Approved] IS NOT NULL AND [Outcome] IS NOT NULL AND [Outcome] IN (1, 2, 3) AND ([Outcome] <> 3 OR [Approved] = 0) AND (([Approved] = 1 AND [Reason] IS NULL) OR ([Approved] = 0 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0)) AND [RecordedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2)");
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalEvents_Identity", "[OrderVersionAfter] >= 2 AND LEN([RecordedBy]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_PurchaseOrderLineApprovalEvents_PurchaseOrderLines_CompanyId_OrderId_LineId",
                        columns: x => new { x.CompanyId, x.OrderId, x.LineId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrderLines",
                        principalColumns: new[] { "CompanyId", "OrderId", "LineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLineApprovalEvents_CompanyId_OrderId_LineId",
                schema: "purchasing",
                table: "PurchaseOrderLineApprovalEvents",
                columns: new[] { "CompanyId", "OrderId", "LineId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A dropped line's cancelled quantity and the order's approval are explained only by these rows, so none is ever dropped with the table.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrderLineApprovalEvents] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52667, 'Purchase order line approval steps exist; AddPurchaseOrderLineApprovals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PurchaseOrderLineApprovalEvents",
                schema: "purchasing");
        }
    }
}

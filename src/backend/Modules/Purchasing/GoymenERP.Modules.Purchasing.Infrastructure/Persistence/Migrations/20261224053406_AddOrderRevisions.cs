using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RevisionHistoryJson",
                schema: "purchasing",
                table: "PurchaseOrders",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderRevisionSteps",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StepNo = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    PlanJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderRevisionSteps", x => new { x.CompanyId, x.RevisionId, x.StepNo });
                    table.CheckConstraint("CK_OrderRevisionSteps_Identity", "[RevisionId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
                    table.CheckConstraint("CK_OrderRevisionSteps_Step", "([StepNo] = 1 AND [Kind] = 1 AND [PlanJson] IS NOT NULL AND ISJSON([PlanJson]) = 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0 AND [RequestedBy] IS NULL) OR ([StepNo] = 2 AND [Kind] IN (2, 3) AND [PlanJson] IS NULL AND [RequestedBy] IS NOT NULL AND LEN([RequestedBy]) > 0 AND ([Kind] = 3 OR [ActorId] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2) AND ([Kind] = 2 OR [Reason] IS NOT NULL) AND ([Reason] IS NULL OR LEN([Reason]) > 0))");
                    table.ForeignKey(
                        name: "FK_OrderRevisionSteps_PurchaseOrders_CompanyId_OrderId",
                        columns: x => new { x.CompanyId, x.OrderId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrders",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrders_RevisionHistory",
                schema: "purchasing",
                table: "PurchaseOrders",
                sql: "[RevisionHistoryJson] IS NULL OR ISJSON([RevisionHistoryJson]) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_OrderRevisionSteps_CompanyId_IdempotencyKeyHash",
                schema: "purchasing",
                table: "OrderRevisionSteps",
                columns: new[] { "CompanyId", "IdempotencyKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderRevisionSteps_CompanyId_OrderId",
                schema: "purchasing",
                table: "OrderRevisionSteps",
                columns: new[] { "CompanyId", "OrderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a revision is where a line's price and an order's currency come from, and why.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[OrderRevisionSteps] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrders] WITH (UPDLOCK, HOLDLOCK) WHERE [RevisionHistoryJson] IS NOT NULL)
                BEGIN
                    THROW 52778, 'Revisions of approved purchase orders exist; AddOrderRevisions is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "OrderRevisionSteps",
                schema: "purchasing");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrders_RevisionHistory",
                schema: "purchasing",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "RevisionHistoryJson",
                schema: "purchasing",
                table: "PurchaseOrders");
        }
    }
}

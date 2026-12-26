using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesCancellationDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SalesCancellations",
                schema: "manufacturing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SalesOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SalesOrderLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CancelledBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Decision = table.Column<int>(type: "int", nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesCancellations", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_SalesCancellations_Decision", "([Decision] IS NULL AND [DecidedAtUtc] IS NULL AND [DecidedBy] IS NULL) OR ([Decision] BETWEEN 1 AND 3 AND [DecidedAtUtc] IS NOT NULL AND [DecidedAtUtc] >= [CancelledAtUtc] AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0)");
                    table.CheckConstraint("CK_SalesCancellations_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [SalesOrderId] <> '00000000-0000-0000-0000-000000000000' AND [SalesOrderLineId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CancelledBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_SalesCancellations_Plans_CompanyId_PlanId",
                        columns: x => new { x.CompanyId, x.PlanId },
                        principalSchema: "manufacturing",
                        principalTable: "Plans",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesCancellations_CompanyId_CancelledAtUtc",
                schema: "manufacturing",
                table: "SalesCancellations",
                columns: new[] { "CompanyId", "CancelledAtUtc" },
                filter: "[Decision] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SalesCancellations_CompanyId_PlanId",
                schema: "manufacturing",
                table: "SalesCancellations",
                columns: new[] { "CompanyId", "PlanId" },
                unique: true,
                filter: "[Decision] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a planner's waiting or recorded decision would be lost, and held production would start unseen.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [manufacturing].[SalesCancellations])
                BEGIN
                    THROW 52802, 'Production of a cancelled sales order is recorded; AddSalesCancellationDecisions is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "SalesCancellations",
                schema: "manufacturing");
        }
    }
}

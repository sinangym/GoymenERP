using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// YOL-D153: one cancelled purchase invoice whose cost left the average again. Dropping it would count the cancelled invoice's
    /// receipt shares a second time.
    /// </summary>
    public partial class AddPurchaseInvoiceCostReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurchaseInvoiceCostReversals",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CancelledOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CancelledBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseInvoiceCostReversals", x => new { x.CompanyId, x.SourceEventId });
                    table.CheckConstraint("CK_PurchaseInvoiceCostReversals_Values", "[CancellationId] <> '00000000-0000-0000-0000-000000000000' AND LEN([RequestSha256]) = 64 AND ISJSON([ResultJson], OBJECT) = 1 AND LEN([Reason]) > 0 AND LEN([CancelledBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_PurchaseInvoiceCostReversals_PurchaseInvoiceCostApplications_CompanyId_SourceEventId",
                        columns: x => new { x.CompanyId, x.SourceEventId },
                        principalSchema: "inventory",
                        principalTable: "PurchaseInvoiceCostApplications",
                        principalColumns: new[] { "CompanyId", "SourceEventId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceCostReversals_CompanyId_CancellationId",
                schema: "inventory",
                table: "PurchaseInvoiceCostReversals",
                columns: new[] { "CompanyId", "CancellationId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [inventory].[PurchaseInvoiceCostReversals])
                BEGIN
                    THROW 52715, 'Cancelled invoice costs have left the average; AddPurchaseInvoiceCostReversals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PurchaseInvoiceCostReversals",
                schema: "inventory");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RetainPurchaseSupplierConfirmations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplierConfirmations",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderVersion = table.Column<long>(type: "bigint", nullable: false),
                    RecordJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierConfirmations", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_SupplierConfirmations_Record", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [OrderVersion] > 0 AND ISJSON([RecordJson])=1 AND LEN([RecordHash])=64 AND LEN([KeyHash])=64 AND LEN([RequestHash])=64 AND LEN([ActorId])>0 AND LEN([CorrelationId])>0");
                    table.ForeignKey(
                        name: "FK_SupplierConfirmations_PurchaseOrders_CompanyId_OrderId",
                        columns: x => new { x.CompanyId, x.OrderId },
                        principalSchema: "purchasing",
                        principalTable: "PurchaseOrders",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierConfirmations_CompanyId_KeyHash",
                schema: "purchasing",
                table: "SupplierConfirmations",
                columns: new[] { "CompanyId", "KeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierConfirmations_CompanyId_OrderId_OrderVersion_Id",
                schema: "purchasing",
                table: "SupplierConfirmations",
                columns: new[] { "CompanyId", "OrderId", "OrderVersion", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ALS-D13/AI-D41: retained human evidence is never removed by a downgrade.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[SupplierConfirmations] WITH (UPDLOCK, HOLDLOCK))
                    THROW 52190, 'Supplier confirmation history requires a forward fix.', 1;
                """);
            migrationBuilder.DropTable(
                name: "SupplierConfirmations",
                schema: "purchasing");
        }
    }
}

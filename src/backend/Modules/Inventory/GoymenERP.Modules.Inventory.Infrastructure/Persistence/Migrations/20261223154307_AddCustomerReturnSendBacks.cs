using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReturnSendBacks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements");

            migrationBuilder.CreateTable(
                name: "CustomerReturnSendBacks",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SendBackId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Step = table.Column<int>(type: "int", nullable: false),
                    CustomerReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PieceCount = table.Column<int>(type: "int", nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerReturnSendBacks", x => new { x.CompanyId, x.SendBackId, x.Step });
                    table.CheckConstraint("CK_CustomerReturnSendBacks_Values", "[Step] IN (1, 2) AND [QuantityKg] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0) AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_CustomerReturnSendBacks_CustomerReturnStocks_CompanyId_CustomerReturnId",
                        columns: x => new { x.CompanyId, x.CustomerReturnId },
                        principalSchema: "inventory",
                        principalTable: "CustomerReturnStocks",
                        principalColumns: new[] { "CompanyId", "CustomerReturnId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerReturnSendBacks_Movements_CompanyId_MovementId",
                        columns: x => new { x.CompanyId, x.MovementId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements",
                sql: "[Kind] BETWEEN 1 AND 22");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnSendBacks_CompanyId_CustomerReturnId",
                schema: "inventory",
                table: "CustomerReturnSendBacks",
                columns: new[] { "CompanyId", "CustomerReturnId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnSendBacks_CompanyId_MovementId",
                schema: "inventory",
                table: "CustomerReturnSendBacks",
                columns: new[] { "CompanyId", "MovementId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[CustomerReturnSendBacks]) OR EXISTS (SELECT 1 FROM [inventory].[Movements] WHERE [Kind] IN (21, 22))
                BEGIN
                    THROW 52727, 'Rejected customer returns have been sent back; AddCustomerReturnSendBacks is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerReturnSendBacks",
                schema: "inventory");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements",
                sql: "[Kind] BETWEEN 1 AND 20");
        }
    }
}

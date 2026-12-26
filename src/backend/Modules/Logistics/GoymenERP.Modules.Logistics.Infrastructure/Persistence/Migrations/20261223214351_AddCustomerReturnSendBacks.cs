using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReturnSendBacks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerReturnSendBacks",
                schema: "logistics",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SendBackId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuantityUnit = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PieceCount = table.Column<int>(type: "int", nullable: true),
                    MeasuredKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    InventoryMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreateKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreateRequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreateCorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CancelledBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancellationReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CancelKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    CancelRequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    CancelCorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerReturnSendBacks", x => new { x.CompanyId, x.SendBackId });
                    table.CheckConstraint("CK_CustomerReturnSendBacks_Actors", "LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0");
                    table.CheckConstraint("CK_CustomerReturnSendBacks_Quantity", "[QuantityUnit] IN (1, 2) AND [Quantity] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0) AND ([MeasuredKg] IS NULL OR ([QuantityUnit] = 2 AND [MeasuredKg] > 0))");
                    table.CheckConstraint("CK_CustomerReturnSendBacks_State", "([Status] = 1 AND [Version] = 1 AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL AND [CancelKeyHash] IS NULL AND [CancelRequestHash] IS NULL AND [CancelCorrelationId] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL AND [CancellationReason] IS NOT NULL AND [CancelKeyHash] IS NOT NULL AND [CancelRequestHash] IS NOT NULL AND [CancelCorrelationId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_CustomerReturnSendBacks_CustomerReturns_CompanyId_CustomerReturnId",
                        columns: x => new { x.CompanyId, x.CustomerReturnId },
                        principalSchema: "logistics",
                        principalTable: "CustomerReturns",
                        principalColumns: new[] { "CompanyId", "CustomerReturnId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnSendBacks_Return",
                schema: "logistics",
                table: "CustomerReturnSendBacks",
                columns: new[] { "CompanyId", "CustomerReturnId" });

            migrationBuilder.CreateIndex(
                name: "UX_CustomerReturnSendBacks_CancelKey",
                schema: "logistics",
                table: "CustomerReturnSendBacks",
                columns: new[] { "CompanyId", "CancelKeyHash" },
                unique: true,
                filter: "[CancelKeyHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerReturnSendBacks_CreateKey",
                schema: "logistics",
                table: "CustomerReturnSendBacks",
                columns: new[] { "CompanyId", "CreateKeyHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[CustomerReturnSendBacks])
                BEGIN THROW 52728, 'Customer return send-back documents exist; AddCustomerReturnSendBacks is not rolled back (forward fix).', 1; END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerReturnSendBacks",
                schema: "logistics");
        }
    }
}

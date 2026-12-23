using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReturnStocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerReturnStocks",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceShipmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ReturnedPieces = table.Column<int>(type: "int", nullable: true),
                    AcceptedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    AcceptedPieces = table.Column<int>(type: "int", nullable: true),
                    RejectedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RejectedPieces = table.Column<int>(type: "int", nullable: true),
                    SentBackKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SentBackPieces = table.Column<int>(type: "int", nullable: true),
                    ReceivedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerReturnStocks", x => new { x.CompanyId, x.CustomerReturnId });
                    table.CheckConstraint("CK_CustomerReturnStocks_Values", "[ReturnedKg] > 0 AND [AcceptedKg] >= 0 AND [SentBackKg] >= 0 AND [SentBackKg] <= [RejectedKg] AND [AcceptedKg] + [RejectedKg] <= [ReturnedKg] AND [Version] >= 1 AND LEN([ReceivedBy]) > 0 AND (([ReturnedPieces] IS NULL AND [AcceptedPieces] IS NULL AND [RejectedPieces] IS NULL AND [SentBackPieces] IS NULL) OR ([ReturnedPieces] IS NOT NULL AND [AcceptedPieces] IS NOT NULL AND [RejectedPieces] IS NOT NULL AND [SentBackPieces] IS NOT NULL AND [AcceptedPieces] >= 0 AND [SentBackPieces] >= 0 AND [SentBackPieces] <= [RejectedPieces] AND [AcceptedPieces] + [RejectedPieces] <= [ReturnedPieces]))");
                    table.ForeignKey(
                        name: "FK_CustomerReturnStocks_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerReturnStocks_Movements_CompanyId_ReturnMovementId",
                        columns: x => new { x.CompanyId, x.ReturnMovementId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerReturnStockDecisions",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    AcceptedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    AcceptedPieces = table.Column<int>(type: "int", nullable: true),
                    RejectedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    RejectedPieces = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ReleaseMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceivedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerReturnStockDecisions", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CustomerReturnStockDecisions_Values", "[Sequence] >= 1 AND [AcceptedKg] >= 0 AND [RejectedKg] >= 0 AND [AcceptedKg] + [RejectedKg] > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([CorrelationId]) > 0 AND (([AcceptedKg] > 0 AND [ReleaseMovementId] IS NOT NULL) OR ([AcceptedKg] = 0 AND [ReleaseMovementId] IS NULL)) AND LEN([DecidedBy]) > 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ReceivedBy] COLLATE Latin1_General_100_BIN2");
                    table.ForeignKey(
                        name: "FK_CustomerReturnStockDecisions_CustomerReturnStocks_CompanyId_CustomerReturnId",
                        columns: x => new { x.CompanyId, x.CustomerReturnId },
                        principalSchema: "inventory",
                        principalTable: "CustomerReturnStocks",
                        principalColumns: new[] { "CompanyId", "CustomerReturnId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerReturnStockDecisions_Movements_CompanyId_ReleaseMovementId",
                        columns: x => new { x.CompanyId, x.ReleaseMovementId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnStockDecisions_CompanyId_CustomerReturnId_Sequence",
                schema: "inventory",
                table: "CustomerReturnStockDecisions",
                columns: new[] { "CompanyId", "CustomerReturnId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnStockDecisions_CompanyId_ReleaseMovementId",
                schema: "inventory",
                table: "CustomerReturnStockDecisions",
                columns: new[] { "CompanyId", "ReleaseMovementId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnStocks_CompanyId_LabelId",
                schema: "inventory",
                table: "CustomerReturnStocks",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnStocks_CompanyId_ReturnMovementId",
                schema: "inventory",
                table: "CustomerReturnStocks",
                columns: new[] { "CompanyId", "ReturnMovementId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[CustomerReturnStocks])
                BEGIN
                    THROW 52724, 'Customer returns have come in as blocked goods with their decisions; AddCustomerReturnStocks is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerReturnStockDecisions",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CustomerReturnStocks",
                schema: "inventory");
        }
    }
}

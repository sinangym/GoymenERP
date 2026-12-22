using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShipmentCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_Kind",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_PieceCount",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_QuantityKg",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.AddColumn<int>(
                name: "CancelledSharesBefore",
                schema: "logistics",
                table: "LoadingShares",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ShipmentCancellations",
                schema: "logistics",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstructionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShipmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReturnVerifiedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ReturnReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    OfficialDocumentNumber = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    OfficialDocumentIssuedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    InventoryMovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentCancellations", x => new { x.CompanyId, x.CancellationId });
                    table.CheckConstraint("CK_ShipmentCancellations_Decider", "[DecidedBy] IS NULL OR [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2");
                    table.CheckConstraint("CK_ShipmentCancellations_Document", "([OfficialDocumentNumber] IS NULL AND [OfficialDocumentIssuedOn] IS NULL) OR ([OfficialDocumentNumber] IS NOT NULL AND [OfficialDocumentIssuedOn] IS NOT NULL)");
                    table.CheckConstraint("CK_ShipmentCancellations_Identity", "[CancellationId] <> '00000000-0000-0000-0000-000000000000' AND [InstructionId] <> '00000000-0000-0000-0000-000000000000' AND [ShipmentId] <> '00000000-0000-0000-0000-000000000000' AND LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND [Version] >= 1");
                    table.CheckConstraint("CK_ShipmentCancellations_State", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [InventoryMovementId] IS NULL AND [ReturnVerifiedOn] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [InventoryMovementId] IS NOT NULL AND [ReturnVerifiedOn] IS NOT NULL AND [ReturnReference] IS NOT NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [InventoryMovementId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_ShipmentCancellations_LoadingInstructions_CompanyId_InstructionId",
                        columns: x => new { x.CompanyId, x.InstructionId },
                        principalSchema: "logistics",
                        principalTable: "LoadingInstructions",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_Cancelled",
                schema: "logistics",
                table: "LoadingShares",
                sql: "([Kind] = 4 AND [CancelledSharesBefore] IS NOT NULL AND [CancelledSharesBefore] >= [ShareNo]) OR ([Kind] <> 4 AND [CancelledSharesBefore] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_Kind",
                schema: "logistics",
                table: "LoadingShares",
                sql: "([Kind] = 1 AND [Measurement] IN (1, 2) AND [SourceShipmentId] IS NULL) OR ([Kind] = 2 AND [Measurement] IS NULL AND [SourceShipmentId] IS NULL) OR ([Kind] = 3 AND [Measurement] IS NULL AND [SourceShipmentId] IS NOT NULL AND [SourceShipmentId] <> '00000000-0000-0000-0000-000000000000') OR ([Kind] = 4 AND [Measurement] IS NULL AND [SourceShipmentId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_PieceCount",
                schema: "logistics",
                table: "LoadingShares",
                sql: "[PieceCount] IS NULL OR ([PieceCount] > 0 AND [Kind] IN (2, 4) AND [QuantityKg] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_QuantityKg",
                schema: "logistics",
                table: "LoadingShares",
                sql: "[QuantityKg] IS NULL OR ([QuantityKg] > 0 AND [Kind] IN (1, 2, 4))");

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCancellations_CompanyId_InstructionId",
                schema: "logistics",
                table: "ShipmentCancellations",
                columns: new[] { "CompanyId", "InstructionId" });

            migrationBuilder.CreateIndex(
                name: "UX_ShipmentCancellations_Shipment",
                schema: "logistics",
                table: "ShipmentCancellations",
                columns: new[] { "CompanyId", "ShipmentId" },
                unique: true,
                filter: "[Status] <> 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a recorded request or cancelled shipment would lose its meaning.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[ShipmentCancellations])
                    OR EXISTS (SELECT 1 FROM [logistics].[LoadingShares] WHERE [Kind] = 4)
                BEGIN
                    THROW 52632, 'Shipment cancellations are recorded; AddShipmentCancellation is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ShipmentCancellations",
                schema: "logistics");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_Cancelled",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_Kind",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_PieceCount",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingShares_QuantityKg",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.DropColumn(
                name: "CancelledSharesBefore",
                schema: "logistics",
                table: "LoadingShares");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_Kind",
                schema: "logistics",
                table: "LoadingShares",
                sql: "([Kind] = 1 AND [Measurement] IN (1, 2) AND [SourceShipmentId] IS NULL) OR ([Kind] = 2 AND [Measurement] IS NULL AND [SourceShipmentId] IS NULL) OR ([Kind] = 3 AND [Measurement] IS NULL AND [SourceShipmentId] IS NOT NULL AND [SourceShipmentId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_PieceCount",
                schema: "logistics",
                table: "LoadingShares",
                sql: "[PieceCount] IS NULL OR ([PieceCount] > 0 AND [Kind] = 2 AND [QuantityKg] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingShares_QuantityKg",
                schema: "logistics",
                table: "LoadingShares",
                sql: "[QuantityKg] IS NULL OR ([QuantityKg] > 0 AND [Kind] IN (1, 2))");
        }
    }
}

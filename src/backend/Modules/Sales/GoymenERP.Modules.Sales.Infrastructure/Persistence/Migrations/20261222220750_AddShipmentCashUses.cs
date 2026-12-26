using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Peşin sevk ödeme kapısı use ledger. Up: the append-only table (trigger THROW 52655). Down is a forward fix: it refuses
    /// (THROW 52655) while any use is recorded, then drops.
    /// </summary>
    public partial class AddShipmentCashUses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShipmentCashUses",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShipmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    LoadingInstructionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoveredAmount = table.Column<decimal>(type: "decimal(38,8)", precision: 38, scale: 8, nullable: false),
                    WeighingDebtAmount = table.Column<decimal>(type: "decimal(38,8)", precision: 38, scale: 8, nullable: false),
                    ShipmentValueAmount = table.Column<decimal>(type: "decimal(38,8)", precision: 38, scale: 8, nullable: false),
                    ReleasedAmount = table.Column<decimal>(type: "decimal(38,8)", precision: 38, scale: 8, nullable: false),
                    ReversesId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PermissionCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    VehicleHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShipmentCashUses", x => x.Id);
                    table.CheckConstraint("CK_ShipmentCashUses_Shape", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ShipmentId] <> '00000000-0000-0000-0000-000000000000' AND [LoadingInstructionId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [CoveredAmount] >= 0 AND [WeighingDebtAmount] >= 0 AND [ShipmentValueAmount] >= 0 AND [ReleasedAmount] >= 0 AND (([Kind] = 1 AND [ReversesId] IS NULL AND [ReleasedAmount] = 0 AND [VehicleHash] IS NOT NULL AND LEN([VehicleHash]) = 64) OR ([Kind] = 2 AND [ReversesId] IS NOT NULL AND [CoveredAmount] = 0 AND [WeighingDebtAmount] = 0 AND [VehicleHash] IS NULL))");
                    table.ForeignKey(
                        name: "FK_ShipmentCashUses_ShipmentCashUses_ReversesId",
                        column: x => x.ReversesId,
                        principalSchema: "sales",
                        principalTable: "ShipmentCashUses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCashUses_Account",
                schema: "sales",
                table: "ShipmentCashUses",
                columns: new[] { "CompanyId", "CompanyAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCashUses_Instruction",
                schema: "sales",
                table: "ShipmentCashUses",
                columns: new[] { "CompanyId", "LoadingInstructionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentCashUses_ReversesId",
                schema: "sales",
                table: "ShipmentCashUses",
                column: "ReversesId");

            migrationBuilder.CreateIndex(
                name: "UX_ShipmentCashUses_Shipment",
                schema: "sales",
                table: "ShipmentCashUses",
                columns: new[] { "CompanyId", "ShipmentId", "Kind" },
                unique: true);

            migrationBuilder.Sql("""
                CREATE TRIGGER [sales].[TR_ShipmentCashUses_RejectMutation]
                ON [sales].[ShipmentCashUses]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 52655, 'Sales cash shipment uses are append-only.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[ShipmentCashUses])
                BEGIN
                    THROW 52655, 'Sales cash shipment uses are recorded; AddShipmentCashUses is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [sales].[TR_ShipmentCashUses_RejectMutation];");

            migrationBuilder.DropTable(
                name: "ShipmentCashUses",
                schema: "sales");
        }
    }
}

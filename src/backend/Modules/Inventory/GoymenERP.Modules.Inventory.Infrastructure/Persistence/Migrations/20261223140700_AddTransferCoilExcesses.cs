using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransferCoilExcesses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransferCoilExcesses",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubcontractOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoilNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CoilKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    OrderedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PreviouslySentKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    SendingKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ExcessKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferCoilExcesses", x => new { x.CompanyId, x.TransferId, x.LabelId });
                    table.CheckConstraint("CK_TransferCoilExcesses_State", "[SubcontractOrderId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CoilNumber]) > 0 AND LEN([Reason]) > 0 AND [CoilKg] > 0 AND [OrderedKg] >= 0 AND [PreviouslySentKg] >= 0 AND [SendingKg] >= [CoilKg] AND [ExcessKg] > 0 AND [ExcessKg] = [PreviouslySentKg] + [SendingKg] - [OrderedKg] AND [ExcessKg] < [CoilKg]");
                    table.ForeignKey(
                        name: "FK_TransferCoilExcesses_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransferCoilExcesses_TransferDispatches_CompanyId_TransferId",
                        columns: x => new { x.CompanyId, x.TransferId },
                        principalSchema: "inventory",
                        principalTable: "TransferDispatches",
                        principalColumns: new[] { "CompanyId", "TransferId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransferCoilExcesses_CompanyId_LabelId",
                schema: "inventory",
                table: "TransferCoilExcesses",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferCoilExcesses_CompanyId_SubcontractOrderId",
                schema: "inventory",
                table: "TransferCoilExcesses",
                columns: new[] { "CompanyId", "SubcontractOrderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[TransferCoilExcesses])
                BEGIN
                    THROW 52718, 'Coil weights beyond a subcontract order have been recorded; AddTransferCoilExcesses is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "TransferCoilExcesses",
                schema: "inventory");
        }
    }
}

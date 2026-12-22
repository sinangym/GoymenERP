using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerGoodsReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements");

            migrationBuilder.CreateTable(
                name: "CustomerGoodsReceipts",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerPartyVersion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OwnerAccountVersion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: true),
                    WeighingTicketNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerGoodsReceipts", x => x.Id);
                    table.UniqueConstraint("AK_CustomerGoodsReceipts_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CustomerGoodsReceipts_Evidence", "(([DocumentNumber] IS NULL AND [DocumentDate] IS NULL) OR (LEN([DocumentNumber]) > 0 AND [DocumentDate] IS NOT NULL)) AND ([WeighingTicketNumber] IS NULL OR LEN([WeighingTicketNumber]) > 0)");
                    table.CheckConstraint("CK_CustomerGoodsReceipts_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OwnerPartyId] <> '00000000-0000-0000-0000-000000000000' AND [OwnerPartyId] <> [CompanyId] AND [OwnerCompanyAccountId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_CustomerGoodsReceipts_Text", "LEN([OwnerPartyVersion]) > 0 AND LEN([OwnerAccountVersion]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0) AND LEN([PayloadHash]) = 64 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceipts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceipts_Locations_CompanyId_LocationId",
                        columns: x => new { x.CompanyId, x.LocationId },
                        principalSchema: "organization",
                        principalTable: "Locations",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerGoodsReceiptLines",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductCode = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PieceCount = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerGoodsReceiptLines", x => new { x.CompanyId, x.LineId });
                    table.CheckConstraint("CK_CustomerGoodsReceiptLines_Quantity", "[LineNumber] >= 1 AND [QuantityKg] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0)");
                    table.CheckConstraint("CK_CustomerGoodsReceiptLines_Text", "LEN([ProductCode]) > 0 AND LEN([ProductName]) > 0");
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceiptLines_CustomerGoodsReceipts_CompanyId_ReceiptId",
                        columns: x => new { x.CompanyId, x.ReceiptId },
                        principalSchema: "inventory",
                        principalTable: "CustomerGoodsReceipts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceiptLines_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceiptLines_Movements_CompanyId_LineId",
                        columns: x => new { x.CompanyId, x.LineId },
                        principalSchema: "inventory",
                        principalTable: "Movements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerGoodsReceiptReversals",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReversedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerGoodsReceiptReversals", x => new { x.CompanyId, x.LineId });
                    table.CheckConstraint("CK_CustomerGoodsReceiptReversals_Movement", "[MovementId] <> [LineId]");
                    table.CheckConstraint("CK_CustomerGoodsReceiptReversals_Text", "LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([PayloadHash]) = 64 AND LEN([ReversedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceiptReversals_CustomerGoodsReceiptLines_CompanyId_LineId",
                        columns: x => new { x.CompanyId, x.LineId },
                        principalSchema: "inventory",
                        principalTable: "CustomerGoodsReceiptLines",
                        principalColumns: new[] { "CompanyId", "LineId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerGoodsReceiptReversals_Movements_CompanyId_MovementId",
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
                sql: "[Kind] BETWEEN 1 AND 18");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerGoodsReceiptLines_CompanyId_LabelId",
                schema: "inventory",
                table: "CustomerGoodsReceiptLines",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerGoodsReceiptLines_CompanyId_ReceiptId_LineNumber",
                schema: "inventory",
                table: "CustomerGoodsReceiptLines",
                columns: new[] { "CompanyId", "ReceiptId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerGoodsReceiptReversals_CompanyId_MovementId",
                schema: "inventory",
                table: "CustomerGoodsReceiptReversals",
                columns: new[] { "CompanyId", "MovementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerGoodsReceipts_CompanyId_LocationId",
                schema: "inventory",
                table: "CustomerGoodsReceipts",
                columns: new[] { "CompanyId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerGoodsReceipts_CompanyId_RecordedAtUtc_Id",
                schema: "inventory",
                table: "CustomerGoodsReceipts",
                columns: new[] { "CompanyId", "RecordedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a customer's receipt, or a movement kind the older check does not know, is never dropped.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[CustomerGoodsReceipts] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [inventory].[Movements] WITH (UPDLOCK, HOLDLOCK) WHERE [Kind] > 16)
                BEGIN
                    THROW 52633, 'Customer goods receipts or their reversal movements exist; AddCustomerGoodsReceipts is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerGoodsReceiptReversals",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CustomerGoodsReceiptLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "CustomerGoodsReceipts",
                schema: "inventory");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Kind",
                schema: "inventory",
                table: "Movements",
                sql: "[Kind] BETWEEN 1 AND 16");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractProcessings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubcontractProcessings",
                schema: "inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubcontractOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubcontractorPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InputKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    OutputKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ScrapKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    LossKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    LossReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Process = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    TolerancePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                    ToleranceSource = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ClosedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosingReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractProcessings", x => x.Id);
                    table.UniqueConstraint("AK_SubcontractProcessings_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_SubcontractProcessings_Values", "[InputKg] = [OutputKg] + [ScrapKg] + [LossKg] AND [OutputKg] > 0 AND [ScrapKg] >= 0 AND [LossKg] >= 0 AND LEN([DocumentNumber]) > 0 AND (([LossKg] = 0 AND [LossReason] IS NULL) OR ([LossKg] > 0 AND [LossReason] IS NOT NULL AND LEN(LTRIM(RTRIM([LossReason]))) > 0)) AND [TolerancePercent] >= 0 AND LEN([ToleranceSource]) > 0 AND LEN([Process]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND (([Status] IN ('Pending','Recorded') AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL AND [ClosingReason] IS NULL) OR ([Status] IN ('Recorded','Rejected','Reversed') AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL AND LEN(LTRIM(RTRIM([ClosingReason]))) > 0)) AND ([Status] <> 'Recorded' OR [ClosedBy] IS NOT NULL OR [LossKg] * 100 <= [TolerancePercent] * [InputKg]) AND ([Status] NOT IN ('Recorded','Rejected') OR [ClosedBy] IS NULL OR [ClosedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2)");
                });

            migrationBuilder.CreateTable(
                name: "SubcontractServiceInvoiceLines",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubcontractOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NetTl = table.Column<decimal>(type: "decimal(28,8)", precision: 28, scale: 8, nullable: false),
                    IsShared = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractServiceInvoiceLines", x => new { x.CompanyId, x.InvoiceLineId, x.SubcontractOrderId });
                    table.CheckConstraint("CK_SubcontractServiceInvoiceLines_Values", "[NetTl] >= 0 AND [LineNo] >= 1");
                });

            migrationBuilder.CreateTable(
                name: "SubcontractProcessingLines",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    OutputClass = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    PieceCount = table.Column<int>(type: "int", nullable: true),
                    ProductVersion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    HeatNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CoilNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AccountClass = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true),
                    ProductCode = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ProductName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractProcessingLines", x => new { x.CompanyId, x.LineId });
                    table.CheckConstraint("CK_SubcontractProcessingLines_Values", "[LineNumber] >= 1 AND [QuantityKg] > 0 AND ([PieceCount] IS NULL OR [PieceCount] > 0) AND [OutputClass] IN ('Input','GoodProduct','SecondQuality','Scrap') AND (([OutputClass] = 'Input' AND [ProductCode] IS NULL AND [ProductName] IS NULL AND [ProductVersion] IS NULL AND [AccountClass] IS NULL) OR ([OutputClass] <> 'Input' AND [ProductCode] IS NOT NULL AND [ProductName] IS NOT NULL AND [ProductVersion] IS NOT NULL)) AND ([AccountClass] IS NULL OR ([OutputClass] <> 'Scrap' AND [AccountClass] IN ('SemiFinished','FinishedProduced')))");
                    table.ForeignKey(
                        name: "FK_SubcontractProcessingLines_SubcontractProcessings_CompanyId_ProcessingId",
                        columns: x => new { x.CompanyId, x.ProcessingId },
                        principalSchema: "inventory",
                        principalTable: "SubcontractProcessings",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SubcontractProcessingServices",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartNumber = table.Column<int>(type: "int", nullable: false),
                    SubcontractOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShareTl = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LinkedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractProcessingServices", x => new { x.CompanyId, x.InvoiceLineId, x.PartNumber });
                    table.CheckConstraint("CK_SubcontractProcessingServices_Values", "[PartNumber] >= 1 AND [ShareTl] >= 0 AND LEN([LinkedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_SubcontractProcessingServices_SubcontractProcessings_CompanyId_ProcessingId",
                        columns: x => new { x.CompanyId, x.ProcessingId },
                        principalSchema: "inventory",
                        principalTable: "SubcontractProcessings",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubcontractProcessingServices_SubcontractServiceInvoiceLines_CompanyId_InvoiceLineId_SubcontractOrderId",
                        columns: x => new { x.CompanyId, x.InvoiceLineId, x.SubcontractOrderId },
                        principalSchema: "inventory",
                        principalTable: "SubcontractServiceInvoiceLines",
                        principalColumns: new[] { "CompanyId", "InvoiceLineId", "SubcontractOrderId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractProcessingLines_CompanyId_LabelId",
                schema: "inventory",
                table: "SubcontractProcessingLines",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractProcessingLines_CompanyId_ProcessingId_LineNumber",
                schema: "inventory",
                table: "SubcontractProcessingLines",
                columns: new[] { "CompanyId", "ProcessingId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractProcessings_CompanyId_SubcontractOrderId_DocumentNumber",
                schema: "inventory",
                table: "SubcontractProcessings",
                columns: new[] { "CompanyId", "SubcontractOrderId", "DocumentNumber" },
                unique: true,
                filter: "[Status] IN ('Pending','Recorded')");

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractProcessingServices_CompanyId_InvoiceLineId_SubcontractOrderId",
                schema: "inventory",
                table: "SubcontractProcessingServices",
                columns: new[] { "CompanyId", "InvoiceLineId", "SubcontractOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractProcessingServices_CompanyId_ProcessingId",
                schema: "inventory",
                table: "SubcontractProcessingServices",
                columns: new[] { "CompanyId", "ProcessingId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractServiceInvoiceLines_CompanyId_InvoiceId",
                schema: "inventory",
                table: "SubcontractServiceInvoiceLines",
                columns: new[] { "CompanyId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractServiceInvoiceLines_CompanyId_SubcontractOrderId",
                schema: "inventory",
                table: "SubcontractServiceInvoiceLines",
                columns: new[] { "CompanyId", "SubcontractOrderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[SubcontractProcessings])
                    OR EXISTS (SELECT 1 FROM [inventory].[SubcontractServiceInvoiceLines])
                BEGIN
                    THROW 52748, 'Goods processed by a subcontractor or their invoiced services are recorded; AddSubcontractProcessings is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "SubcontractProcessingLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "SubcontractProcessingServices",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "SubcontractProcessings",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "SubcontractServiceInvoiceLines",
                schema: "inventory");
        }
    }
}

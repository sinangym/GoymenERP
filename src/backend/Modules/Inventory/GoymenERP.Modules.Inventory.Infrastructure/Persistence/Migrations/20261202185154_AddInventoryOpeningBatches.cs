using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryOpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OpeningBatches",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ContentSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    LineCount = table.Column<int>(type: "int", nullable: false),
                    TotalKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CountedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ApplyFailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_OpeningBatches_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_OpeningBatches_State", "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [TotalKg] > 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy])) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
                    table.CheckConstraint("CK_OpeningBatches_Text", "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_OpeningBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpeningBatchLines",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    SourceSystem = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LotId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HeatNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CoilNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    QuantityKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningBatchLines", x => new { x.CompanyId, x.BatchId, x.LineNumber });
                    table.CheckConstraint("CK_OpeningBatchLines_Identity", "[LineNumber] > 0 AND [CountId] <> '00000000-0000-0000-0000-000000000000' AND [LabelId] <> '00000000-0000-0000-0000-000000000000' AND [LotId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [QuantityKg] > 0");
                    table.CheckConstraint("CK_OpeningBatchLines_Text", "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([LabelCode]) > 0 AND LEN([ProductVersion]) > 0");
                    table.ForeignKey(
                        name: "FK_OpeningBatchLines_Locations_CompanyId_LocationId",
                        columns: x => new { x.CompanyId, x.LocationId },
                        principalSchema: "organization",
                        principalTable: "Locations",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OpeningBatchLines_OpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "inventory",
                        principalTable: "OpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBatches_CompanyId_ContentSha256",
                schema: "inventory",
                table: "OpeningBatches",
                columns: new[] { "CompanyId", "ContentSha256" });

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBatchLines_CompanyId_LabelId",
                schema: "inventory",
                table: "OpeningBatchLines",
                columns: new[] { "CompanyId", "LabelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBatchLines_CompanyId_LocationId",
                schema: "inventory",
                table: "OpeningBatchLines",
                columns: new[] { "CompanyId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "UX_OpeningBatchLines_ActiveLabelCode",
                schema: "inventory",
                table: "OpeningBatchLines",
                columns: new[] { "CompanyId", "LabelCode" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_OpeningBatchLines_ActiveSource",
                schema: "inventory",
                table: "OpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a submitted or decided opening batch is migration evidence (DEC-MIG-001/002) and is never dropped.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[OpeningBatches] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52540, 'An opening batch exists; AddInventoryOpeningBatches is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "OpeningBatchLines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "OpeningBatches",
                schema: "inventory");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractReturnReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubcontractReturnReviews",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnedKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    IsUnprocessed = table.Column<bool>(type: "bit", nullable: false),
                    SentTransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SentLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SubcontractOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SentKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractReturnReviews", x => new { x.CompanyId, x.TransferId, x.LineId });
                    table.CheckConstraint("CK_SubcontractReturnReviews_Values", "[ReturnedKg] > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND (([SentTransferId] IS NULL AND [SentLineId] IS NULL AND [SubcontractOrderId] IS NULL AND [SentKg] IS NULL AND [IsUnprocessed] = 0) OR ([SentTransferId] IS NOT NULL AND [SentLineId] IS NOT NULL AND [SubcontractOrderId] IS NOT NULL AND [SentKg] IS NOT NULL AND [SentTransferId] <> [TransferId] AND ([IsUnprocessed] = 0 OR [ReturnedKg] <= [SentKg])))");
                    table.ForeignKey(
                        name: "FK_SubcontractReturnReviews_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubcontractReturnReviews_TransferLines_CompanyId_SentTransferId_SentLineId",
                        columns: x => new { x.CompanyId, x.SentTransferId, x.SentLineId },
                        principalSchema: "inventory",
                        principalTable: "TransferLines",
                        principalColumns: new[] { "CompanyId", "TransferId", "LineId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SubcontractReturnReviews_TransferLines_CompanyId_TransferId_LineId",
                        columns: x => new { x.CompanyId, x.TransferId, x.LineId },
                        principalSchema: "inventory",
                        principalTable: "TransferLines",
                        principalColumns: new[] { "CompanyId", "TransferId", "LineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractReturnReviews_CompanyId_LabelId",
                schema: "inventory",
                table: "SubcontractReturnReviews",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractReturnReviews_CompanyId_SentTransferId_SentLineId",
                schema: "inventory",
                table: "SubcontractReturnReviews",
                columns: new[] { "CompanyId", "SentTransferId", "SentLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractReturnReviews_CompanyId_SubcontractOrderId",
                schema: "inventory",
                table: "SubcontractReturnReviews",
                columns: new[] { "CompanyId", "SubcontractOrderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Without the reviews every return would count as sent again and the confirmed right would be lost.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[SubcontractReturnReviews])
                BEGIN
                    THROW 52743, 'Reviewed returns from subcontractors exist; AddSubcontractReturnReviews is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "SubcontractReturnReviews",
                schema: "inventory");
        }
    }
}

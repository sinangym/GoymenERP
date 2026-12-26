using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptAdjustmentWeights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReceiptAdjustmentWeightSteps",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StepNo = table.Column<int>(type: "int", nullable: false),
                    AdjustmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DecisionNo = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    SameWeight = table.Column<bool>(type: "bit", nullable: true),
                    DocumentKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    ScaleKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    LabelKg = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: true),
                    Source = table.Column<int>(type: "int", nullable: true),
                    NeedsApproval = table.Column<bool>(type: "bit", nullable: false),
                    HasDifference = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptAdjustmentWeightSteps", x => new { x.CompanyId, x.AcceptanceId, x.AdjustmentId, x.StepNo });
                    table.CheckConstraint("CK_ReceiptAdjustmentWeightSteps_Figure", "[SameWeight] IS NULL OR ([SameWeight] = 0 AND [Source] IS NOT NULL)");
                    table.CheckConstraint("CK_ReceiptAdjustmentWeightSteps_Step", "[StepNo] >= 1 AND [DecisionNo] >= 1 AND LEN([ActorId]) > 0 AND (([Kind] = 1 AND [SameWeight] IS NOT NULL AND ([DocumentKg] IS NULL OR [DocumentKg] > 0) AND ([ScaleKg] IS NULL OR [ScaleKg] > 0) AND ([LabelKg] IS NULL OR [LabelKg] > 0) AND (([SameWeight] = 1 AND [Source] IS NULL) OR ([SameWeight] = 0 AND [Source] IS NULL AND [NeedsApproval] = 0 AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL) OR ([SameWeight] = 0 AND [NeedsApproval] = 1 AND [Source] IS NOT NULL AND (([Source] = 1 AND [DocumentKg] IS NOT NULL) OR ([Source] = 2 AND [ScaleKg] IS NOT NULL) OR ([Source] = 3 AND [LabelKg] IS NOT NULL))))) OR ([Kind] IN (2,3) AND [SameWeight] IS NULL AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL AND [Source] IS NULL AND [NeedsApproval] = 0 AND [HasDifference] = 0)) AND (([Kind] <> 3 AND [NeedsApproval] = 0) OR ([Reason] IS NOT NULL AND LEN([Reason]) > 0))");
                    table.ForeignKey(
                        name: "FK_ReceiptAdjustmentWeightSteps_Bindings",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId },
                        principalSchema: "purchasing",
                        principalTable: "InvoiceReceiptBindings",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "AcceptanceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptAdjustmentWeightSteps_CompanyId_InvoiceId_InvoiceLineId_AcceptanceId",
                schema: "purchasing",
                table: "ReceiptAdjustmentWeightSteps",
                columns: new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "AcceptanceId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: an entered weight is a person's documented record.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[ReceiptAdjustmentWeightSteps] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52693, 'Documented weights of returned goods exist; AddReceiptAdjustmentWeights is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ReceiptAdjustmentWeightSteps",
                schema: "purchasing");
        }
    }
}

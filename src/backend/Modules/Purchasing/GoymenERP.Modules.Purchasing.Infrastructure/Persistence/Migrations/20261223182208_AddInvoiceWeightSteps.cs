using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceWeightSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages");

            migrationBuilder.CreateTable(
                name: "InvoiceUnorderedWeightSteps",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StepNo = table.Column<int>(type: "int", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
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
                    table.PrimaryKey("PK_InvoiceUnorderedWeightSteps", x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId, x.StepNo });
                    table.CheckConstraint("CK_InvoiceUnorderedWeightSteps_Step", "[StepNo] >= 1 AND [DecisionNo] >= 1 AND LEN([ActorId]) > 0 AND (([Kind] = 1 AND [SameWeight] IS NOT NULL AND ([DocumentKg] IS NULL OR [DocumentKg] > 0) AND ([ScaleKg] IS NULL OR [ScaleKg] > 0) AND ([LabelKg] IS NULL OR [LabelKg] > 0) AND (([SameWeight] = 1 AND [Source] IS NULL) OR ([SameWeight] = 0 AND [Source] IS NULL AND [NeedsApproval] = 0 AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL) OR ([SameWeight] = 0 AND [NeedsApproval] = 1 AND [Source] IS NOT NULL AND (([Source] = 1 AND [DocumentKg] IS NOT NULL) OR ([Source] = 2 AND [ScaleKg] IS NOT NULL) OR ([Source] = 3 AND [LabelKg] IS NOT NULL))))) OR ([Kind] IN (2,3) AND [SameWeight] IS NULL AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL AND [Source] IS NULL AND [NeedsApproval] = 0 AND [HasDifference] = 0)) AND (([Kind] <> 3 AND [NeedsApproval] = 0) OR ([Reason] IS NOT NULL AND LEN([Reason]) > 0))");
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedWeightSteps_ShareBindings",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "InvoiceUnorderedMaterialShareBindings",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceWeightSteps",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StepNo = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_InvoiceWeightSteps", x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.StepNo });
                    table.CheckConstraint("CK_InvoiceWeightSteps_Step", "[StepNo] >= 1 AND [DecisionNo] >= 1 AND LEN([ActorId]) > 0 AND (([Kind] = 1 AND [SameWeight] IS NOT NULL AND ([DocumentKg] IS NULL OR [DocumentKg] > 0) AND ([ScaleKg] IS NULL OR [ScaleKg] > 0) AND ([LabelKg] IS NULL OR [LabelKg] > 0) AND (([SameWeight] = 1 AND [Source] IS NULL) OR ([SameWeight] = 0 AND [Source] IS NULL AND [NeedsApproval] = 0 AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL) OR ([SameWeight] = 0 AND [NeedsApproval] = 1 AND [Source] IS NOT NULL AND (([Source] = 1 AND [DocumentKg] IS NOT NULL) OR ([Source] = 2 AND [ScaleKg] IS NOT NULL) OR ([Source] = 3 AND [LabelKg] IS NOT NULL))))) OR ([Kind] IN (2,3) AND [SameWeight] IS NULL AND [DocumentKg] IS NULL AND [ScaleKg] IS NULL AND [LabelKg] IS NULL AND [Source] IS NULL AND [NeedsApproval] = 0 AND [HasDifference] = 0)) AND (([Kind] <> 3 AND [NeedsApproval] = 0) OR ([Reason] IS NOT NULL AND LEN([Reason]) > 0))");
                    table.ForeignKey(
                        name: "FK_InvoiceWeightSteps_InvoiceReceiptBindings_CompanyId_InvoiceId_InvoiceLineId_AcceptanceId",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId },
                        principalSchema: "purchasing",
                        principalTable: "InvoiceReceiptBindings",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "AcceptanceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages",
                sql: "[EventType] IN ('purchasing.order-line.closed.v1', 'purchasing.order-line.revived.v1', 'purchasing.invoice.finalized.v1', 'purchasing.invoice.weight-share.decided.v1', 'purchasing.supplier-return-invoice.finalized.v1')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [purchasing].[InvoiceWeightSteps] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [purchasing].[InvoiceUnorderedWeightSteps] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [purchasing].[OutboxMessages] WITH (UPDLOCK, HOLDLOCK) WHERE [EventType] = 'purchasing.invoice.weight-share.decided.v1')
                BEGIN
                    THROW 52755, 'Weight answers of purchase invoices exist; AddInvoiceWeightSteps is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "InvoiceUnorderedWeightSteps",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "InvoiceWeightSteps",
                schema: "purchasing");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutboxMessages_EventType",
                schema: "purchasing",
                table: "OutboxMessages",
                sql: "[EventType] IN ('purchasing.order-line.closed.v1', 'purchasing.order-line.revived.v1', 'purchasing.invoice.finalized.v1', 'purchasing.supplier-return-invoice.finalized.v1')");
        }
    }
}

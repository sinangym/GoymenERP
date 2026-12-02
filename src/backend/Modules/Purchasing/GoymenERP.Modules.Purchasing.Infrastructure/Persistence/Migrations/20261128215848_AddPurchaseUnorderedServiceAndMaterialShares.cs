using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseUnorderedServiceAndMaterialShares : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InvoiceUnorderedMaterialShareBindings",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceInvoiceVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AcceptanceVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(24,6)", precision: 24, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceUnorderedMaterialShareBindings", x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId });
                    table.CheckConstraint("CK_InvoiceUnorderedMaterialShareBindings_Source", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ReviewId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ReceiptId] <> '00000000-0000-0000-0000-000000000000' AND [SourceInvoiceVersion] > 0 AND [AcceptanceVersion] > 0 AND [Quantity] > 0 AND LEN([ReviewSha256]) = 64");
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedMaterialShareBindings_IncomingInvoiceRevisions_CompanyId_InvoiceId_SourceInvoiceVersion",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.SourceInvoiceVersion },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoiceRevisions",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedMaterialShareBindings_IncomingInvoices_CompanyId_InvoiceId",
                        columns: x => new { x.CompanyId, x.InvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoices",
                        principalColumns: new[] { "CompanyId", "InvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedMaterialShareBindings_UnorderedCommercialReviews_CompanyId_ReviewId",
                        columns: x => new { x.CompanyId, x.ReviewId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedCommercialReviews",
                        principalColumns: new[] { "CompanyId", "ReviewId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedMaterialShareBindings_UnorderedPhysicalReceipts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedPhysicalReceipts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UnorderedServiceControls",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ControlId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceVersion = table.Column<long>(type: "bigint", nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnorderedServiceControls", x => new { x.CompanyId, x.ControlId });
                    table.CheckConstraint("CK_UnorderedServiceControls_Source", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ControlId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceVersion] > 0 AND LEN([RecordHash]) = 64 AND ISJSON([RecordJson]) = 1 AND LEN([KeyHash]) = 64 AND LEN([RequestHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_UnorderedServiceControls_UnorderedAcceptanceFacts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedAcceptanceFacts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceUnorderedServiceBindings",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceInvoiceVersion = table.Column<long>(type: "bigint", nullable: false),
                    AcceptanceVersion = table.Column<long>(type: "bigint", nullable: false),
                    ControlId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ControlSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Quantity = table.Column<decimal>(type: "decimal(24,6)", precision: 24, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceUnorderedServiceBindings", x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId, x.AcceptanceId, x.AcceptanceLineId });
                    table.CheckConstraint("CK_InvoiceUnorderedServiceBindings_Source", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceLineId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ControlId] <> '00000000-0000-0000-0000-000000000000' AND [SourceInvoiceVersion] > 0 AND [AcceptanceVersion] > 0 AND [Quantity] > 0 AND LEN([ControlSha256]) = 64");
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedServiceBindings_IncomingInvoiceRevisions_CompanyId_InvoiceId_SourceInvoiceVersion",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.SourceInvoiceVersion },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoiceRevisions",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedServiceBindings_IncomingInvoices_CompanyId_InvoiceId",
                        columns: x => new { x.CompanyId, x.InvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoices",
                        principalColumns: new[] { "CompanyId", "InvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedServiceBindings_UnorderedAcceptanceFacts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedAcceptanceFacts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedServiceBindings_UnorderedServiceControls_CompanyId_ControlId",
                        columns: x => new { x.CompanyId, x.ControlId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedServiceControls",
                        principalColumns: new[] { "CompanyId", "ControlId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedMaterialShareBindings_CompanyId_AcceptanceId_AcceptanceLineId",
                schema: "purchasing",
                table: "InvoiceUnorderedMaterialShareBindings",
                columns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedMaterialShareBindings_CompanyId_InvoiceId_SourceInvoiceVersion",
                schema: "purchasing",
                table: "InvoiceUnorderedMaterialShareBindings",
                columns: new[] { "CompanyId", "InvoiceId", "SourceInvoiceVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedMaterialShareBindings_CompanyId_ReviewId",
                schema: "purchasing",
                table: "InvoiceUnorderedMaterialShareBindings",
                columns: new[] { "CompanyId", "ReviewId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedServiceBindings_CompanyId_AcceptanceId_AcceptanceLineId",
                schema: "purchasing",
                table: "InvoiceUnorderedServiceBindings",
                columns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedServiceBindings_CompanyId_ControlId",
                schema: "purchasing",
                table: "InvoiceUnorderedServiceBindings",
                columns: new[] { "CompanyId", "ControlId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedServiceBindings_CompanyId_InvoiceId_SourceInvoiceVersion",
                schema: "purchasing",
                table: "InvoiceUnorderedServiceBindings",
                columns: new[] { "CompanyId", "InvoiceId", "SourceInvoiceVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedServiceControls_CompanyId_AcceptanceId_AcceptanceLineId_AcceptanceVersion",
                schema: "purchasing",
                table: "UnorderedServiceControls",
                columns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId", "AcceptanceVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedServiceControls_CompanyId_KeyHash",
                schema: "purchasing",
                table: "UnorderedServiceControls",
                columns: new[] { "CompanyId", "KeyHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[InvoiceUnorderedMaterialShareBindings] WITH (UPDLOCK, HOLDLOCK))
                OR EXISTS (SELECT 1 FROM [purchasing].[InvoiceUnorderedServiceBindings] WITH (UPDLOCK, HOLDLOCK))
                OR EXISTS (SELECT 1 FROM [purchasing].[UnorderedServiceControls] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52376, 'AddPurchaseUnorderedServiceAndMaterialShares is not rolled back while protected history exists (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "InvoiceUnorderedMaterialShareBindings",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "InvoiceUnorderedServiceBindings",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "UnorderedServiceControls",
                schema: "purchasing");
        }
    }
}

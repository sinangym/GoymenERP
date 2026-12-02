using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnorderedInvoiceReceiptBindings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InvoiceUnorderedReceiptBindings",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceInvoiceVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(24,6)", precision: 24, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceUnorderedReceiptBindings", x => new { x.CompanyId, x.InvoiceId, x.InvoiceLineId });
                    table.CheckConstraint("CK_InvoiceUnorderedReceiptBindings_Source", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ReviewId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ReceiptId] <> '00000000-0000-0000-0000-000000000000' AND [SourceInvoiceVersion] > 0 AND [AcceptanceVersion] > 0 AND [Quantity] > 0 AND LEN([ReviewSha256]) = 64");
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedReceiptBindings_IncomingInvoiceRevisions_CompanyId_InvoiceId_SourceInvoiceVersion",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.SourceInvoiceVersion },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoiceRevisions",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedReceiptBindings_IncomingInvoices_CompanyId_InvoiceId",
                        columns: x => new { x.CompanyId, x.InvoiceId },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoices",
                        principalColumns: new[] { "CompanyId", "InvoiceId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedReceiptBindings_UnorderedCommercialReviews_CompanyId_ReviewId",
                        columns: x => new { x.CompanyId, x.ReviewId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedCommercialReviews",
                        principalColumns: new[] { "CompanyId", "ReviewId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvoiceUnorderedReceiptBindings_UnorderedPhysicalReceipts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedPhysicalReceipts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedReceiptBindings_CompanyId_AcceptanceId_AcceptanceLineId",
                schema: "purchasing",
                table: "InvoiceUnorderedReceiptBindings",
                columns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedReceiptBindings_CompanyId_InvoiceId_SourceInvoiceVersion",
                schema: "purchasing",
                table: "InvoiceUnorderedReceiptBindings",
                columns: new[] { "CompanyId", "InvoiceId", "SourceInvoiceVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceUnorderedReceiptBindings_CompanyId_ReviewId",
                schema: "purchasing",
                table: "InvoiceUnorderedReceiptBindings",
                columns: new[] { "CompanyId", "ReviewId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[InvoiceUnorderedReceiptBindings] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52373, 'Unordered invoice receipt binding history exists; AddUnorderedInvoiceReceiptBindings requires a forward fix.', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "InvoiceUnorderedReceiptBindings",
                schema: "purchasing");
        }
    }
}

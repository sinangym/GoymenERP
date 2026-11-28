using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnorderedCommercialReviewHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UnorderedCommercialReviews",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceVersion = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_UnorderedCommercialReviews", x => new { x.CompanyId, x.ReviewId });
                    table.CheckConstraint("CK_UnorderedCommercialReviews_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ReviewId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceLineId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceVersion] > 0 AND [AcceptanceVersion] > 0");
                    table.CheckConstraint("CK_UnorderedCommercialReviews_Record", "ISJSON([RecordJson]) = 1 AND LEN([RecordHash]) = 64 AND LEN([KeyHash]) = 64 AND LEN([RequestHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_UnorderedCommercialReviews_IncomingInvoiceRevisions_CompanyId_InvoiceId_InvoiceVersion",
                        columns: x => new { x.CompanyId, x.InvoiceId, x.InvoiceVersion },
                        principalSchema: "purchasing",
                        principalTable: "IncomingInvoiceRevisions",
                        principalColumns: new[] { "CompanyId", "InvoiceId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UnorderedCommercialReviews_UnorderedPhysicalReceipts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedPhysicalReceipts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedCommercialReviews_CompanyId_AcceptanceId_AcceptanceLineId",
                schema: "purchasing",
                table: "UnorderedCommercialReviews",
                columns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedCommercialReviews_CompanyId_InvoiceId_InvoiceLineId_InvoiceVersion_AcceptanceId_AcceptanceLineId_AcceptanceVersion",
                schema: "purchasing",
                table: "UnorderedCommercialReviews",
                columns: new[] { "CompanyId", "InvoiceId", "InvoiceLineId", "InvoiceVersion", "AcceptanceId", "AcceptanceLineId", "AcceptanceVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedCommercialReviews_CompanyId_InvoiceId_InvoiceVersion",
                schema: "purchasing",
                table: "UnorderedCommercialReviews",
                columns: new[] { "CompanyId", "InvoiceId", "InvoiceVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedCommercialReviews_CompanyId_KeyHash",
                schema: "purchasing",
                table: "UnorderedCommercialReviews",
                columns: new[] { "CompanyId", "KeyHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[UnorderedCommercialReviews] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52372, 'Unordered commercial review and replay history exists; AddUnorderedCommercialReviewHistory requires a forward fix.', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "UnorderedCommercialReviews",
                schema: "purchasing");
        }
    }
}

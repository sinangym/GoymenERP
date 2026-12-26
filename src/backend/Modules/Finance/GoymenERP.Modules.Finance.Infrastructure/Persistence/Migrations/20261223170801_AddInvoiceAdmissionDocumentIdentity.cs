using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceAdmissionDocumentIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DocumentDate",
                schema: "finance",
                table: "OpenItemSourceBatches",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceDocumentNo",
                schema: "finance",
                table: "OpenItemSourceBatches",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OpenItemSourceBatches_SourceDocumentNo",
                schema: "finance",
                table: "OpenItemSourceBatches",
                columns: new[] { "CompanyId", "SourceDocumentNo" },
                filter: "[SourceDocumentNo] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // YOL-D259 forward fix: an admission receipt that carries its document date or number would lose it.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemSourceBatches]
                    WHERE [DocumentDate] IS NOT NULL OR [SourceDocumentNo] IS NOT NULL)
                BEGIN
                    THROW 52752, 'An invoice admission receipt carries a document date or number; AddInvoiceAdmissionDocumentIdentity is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "IX_OpenItemSourceBatches_SourceDocumentNo",
                schema: "finance",
                table: "OpenItemSourceBatches");

            migrationBuilder.DropColumn(
                name: "DocumentDate",
                schema: "finance",
                table: "OpenItemSourceBatches");

            migrationBuilder.DropColumn(
                name: "SourceDocumentNo",
                schema: "finance",
                table: "OpenItemSourceBatches");
        }
    }
}

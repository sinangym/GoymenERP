using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNormalJournalDraftSupportingDocument : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reason",
                schema: "accounting",
                table: "NormalJournalDrafts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SupportingAttachmentId",
                schema: "accounting",
                table: "NormalJournalDrafts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SupportingDocumentDate",
                schema: "accounting",
                table: "NormalJournalDrafts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportingDocumentNumber",
                schema: "accounting",
                table: "NormalJournalDrafts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportingDocumentType",
                schema: "accounting",
                table: "NormalJournalDrafts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_NormalJournalDrafts_SupportingDocument",
                schema: "accounting",
                table: "NormalJournalDrafts",
                sql: "(([SupportingDocumentType] IS NULL AND [SupportingDocumentNumber] IS NULL AND [SupportingDocumentDate] IS NULL) OR ([SupportingDocumentType] IS NOT NULL AND LEN([SupportingDocumentType]) > 0 AND [SupportingDocumentNumber] IS NOT NULL AND LEN([SupportingDocumentNumber]) > 0 AND [SupportingDocumentDate] IS NOT NULL)) AND ([SupportingAttachmentId] IS NULL OR [SupportingAttachmentId] <> '00000000-0000-0000-0000-000000000000')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D264 A4/C forward fix: a stored supporting document or reason would be lost, so Down refuses while any draft
            // carries one.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[NormalJournalDrafts] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [SupportingDocumentType] IS NOT NULL OR [SupportingDocumentNumber] IS NOT NULL
                        OR [SupportingDocumentDate] IS NOT NULL OR [SupportingAttachmentId] IS NOT NULL OR [Reason] IS NOT NULL)
                BEGIN
                    THROW 52708, 'A normal journal draft carries a supporting document or a reason; AddNormalJournalDraftSupportingDocument is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropColumn(
                name: "Reason",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NormalJournalDrafts_SupportingDocument",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.DropColumn(
                name: "SupportingAttachmentId",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.DropColumn(
                name: "SupportingDocumentDate",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.DropColumn(
                name: "SupportingDocumentNumber",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.DropColumn(
                name: "SupportingDocumentType",
                schema: "accounting",
                table: "NormalJournalDrafts");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountingFiscalClassificationRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FiscalClassificationVersionsJson",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FiscalClassificationRevisions",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RecordJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalClassificationRevisions", x => new { x.CompanyId, x.SourceDocumentId, x.SourceLineId, x.Version });
                    table.CheckConstraint("CK_FiscalClassificationRevisions_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceDocumentId] <> '00000000-0000-0000-0000-000000000000' AND [SourceLineId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
                    table.CheckConstraint("CK_FiscalClassificationRevisions_Record", "ISJSON([RecordJson]) = 1 AND LEN([RecordHash]) = 64");
                    table.ForeignKey(
                        name: "FK_FiscalClassificationRevisions_SourceDocumentAdmissions_CompanyId_SourceDocumentId",
                        columns: x => new { x.CompanyId, x.SourceDocumentId },
                        principalSchema: "accounting",
                        principalTable: "SourceDocumentAdmissions",
                        principalColumns: new[] { "CompanyId", "SourceDocumentId" },
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[FiscalClassificationRevisions] WITH (UPDLOCK, HOLDLOCK))
                   OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentVoucherDrafts] WITH (UPDLOCK, HOLDLOCK)
                              WHERE [FiscalClassificationVersionsJson] IS NOT NULL)
                BEGIN
                    THROW 52367, 'Fiscal classification history or consumed provenance exists; AddAccountingFiscalClassificationRevisions requires a forward fix.', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "FiscalClassificationRevisions",
                schema: "accounting");

            migrationBuilder.DropColumn(
                name: "FiscalClassificationVersionsJson",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");
        }
    }
}

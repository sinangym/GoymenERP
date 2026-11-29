using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountingFiscalCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FiscalCorrections",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceJournalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreparedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SnapshotHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    DecidedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CorrectionJournalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalCorrections", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_FiscalCorrections_Decision", "([Status]=1 AND [Version]=1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [CorrectionJournalId] IS NULL) OR ([Status] IN (2,3) AND [Version]=2 AND [DecidedBy] IS NOT NULL AND [DecidedBy] <> [PreparedBy] AND [DecidedAtUtc] IS NOT NULL AND (([Status]=2 AND [CorrectionJournalId] IS NOT NULL) OR ([Status]=3 AND [CorrectionJournalId] IS NULL)))");
                    table.CheckConstraint("CK_FiscalCorrections_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] IN (1,2) AND [Status] IN (1,2,3)");
                    table.CheckConstraint("CK_FiscalCorrections_Record", "ISJSON([SnapshotJson]) = 1 AND LEN([SnapshotHash]) = 64");
                    table.ForeignKey(
                        name: "FK_FiscalCorrections_Journals_CompanyId_CorrectionJournalId",
                        columns: x => new { x.CompanyId, x.CorrectionJournalId },
                        principalSchema: "accounting",
                        principalTable: "Journals",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FiscalCorrections_Journals_CompanyId_SourceJournalId",
                        columns: x => new { x.CompanyId, x.SourceJournalId },
                        principalSchema: "accounting",
                        principalTable: "Journals",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalCorrections_CompanyId_CorrectionJournalId",
                schema: "accounting",
                table: "FiscalCorrections",
                columns: new[] { "CompanyId", "CorrectionJournalId" });

            migrationBuilder.CreateIndex(
                name: "IX_FiscalCorrections_CompanyId_SourceJournalId_SourceLineId_Status",
                schema: "accounting",
                table: "FiscalCorrections",
                columns: new[] { "CompanyId", "SourceJournalId", "SourceLineId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[FiscalCorrections] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52420, 'Fiscal correction history exists; AddAccountingFiscalCorrections is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "FiscalCorrections",
                schema: "accounting");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Q-19 küçük paket (a): the company's opening cutoff date, one maker-checker row per company. Up is pure DDL. Down first
    /// refuses with THROW 52751 while a definition exists: an approved date is what the opening journal approval and Finance
    /// read, so dropping it would leave them dateless; the rollback is a deliberate forward fix. An empty table rolls back.
    /// </summary>
    public partial class AddOpeningCutoffDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OpeningCutoffDates",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CutoffDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedCutoffDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ProposedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedProposedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningCutoffDates", x => x.CompanyId);
                    table.CheckConstraint("CK_OpeningCutoffDates_Approval", "(([CutoffDate] IS NULL AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedProposedByUserId] IS NULL AND [Status] = N'Proposed') OR ([CutoffDate] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedProposedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ApprovedByUserId] <> [ApprovedProposedByUserId])) AND ([Status] = N'Proposed' OR ([ProposedCutoffDate] = [CutoffDate] AND [ProposedByUserId] = [ApprovedProposedByUserId]))");
                    table.CheckConstraint("CK_OpeningCutoffDates_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [CreatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [UpdatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1");
                    table.CheckConstraint("CK_OpeningCutoffDates_Status", "[Status] IN (N'Proposed', N'Approved')");
                    table.ForeignKey(
                        name: "FK_OpeningCutoffDates_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[OpeningCutoffDates] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52751, 'An opening cutoff date is defined; its table is kept. AddOpeningCutoffDates is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "OpeningCutoffDates",
                schema: "accounting");
        }
    }
}

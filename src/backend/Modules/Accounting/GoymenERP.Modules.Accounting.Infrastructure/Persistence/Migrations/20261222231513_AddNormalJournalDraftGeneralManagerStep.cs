using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNormalJournalDraftGeneralManagerStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_NormalJournalDrafts_Status",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.CreateTable(
                name: "NormalJournalDraftGeneralManagerSteps",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ManagerApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ManagerApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PeriodId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitTl = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    LimitVersion = table.Column<long>(type: "bigint", nullable: false),
                    JournalIsTurkishLira = table.Column<bool>(type: "bit", nullable: false),
                    TotalDebit = table.Column<decimal>(type: "decimal(38,18)", precision: 38, scale: 18, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    DecidedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NormalJournalDraftGeneralManagerSteps", x => new { x.CompanyId, x.DraftId });
                    table.CheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_Facts", "[TotalDebit] >= 0 AND (([LimitTl] IS NULL AND [LimitVersion] = 0) OR ([LimitTl] IS NOT NULL AND [LimitTl] >= 0 AND [LimitVersion] >= 1))");
                    table.CheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' AND [ManagerApprovedBy] <> '00000000-0000-0000-0000-000000000000' AND [PeriodId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_MakerChecker", "[DecidedBy] IS NULL OR ([DecidedBy] <> '00000000-0000-0000-0000-000000000000' AND [DecidedBy] <> [ManagerApprovedBy])");
                    table.CheckConstraint("CK_NormalJournalDraftGeneralManagerSteps_Status", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecisionReason]) > 0)");
                    table.ForeignKey(
                        name: "FK_NormalJournalDraftGeneralManagerSteps_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NormalJournalDraftGeneralManagerSteps_NormalJournalDrafts_CompanyId_DraftId",
                        columns: x => new { x.CompanyId, x.DraftId },
                        principalSchema: "accounting",
                        principalTable: "NormalJournalDrafts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NormalJournalDraftGeneralManagerSteps_Periods_CompanyId_PeriodId",
                        columns: x => new { x.CompanyId, x.PeriodId },
                        principalSchema: "accounting",
                        principalTable: "Periods",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_NormalJournalDrafts_Status",
                schema: "accounting",
                table: "NormalJournalDrafts",
                sql: "([Status] IN (1, 3, 4) AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [PeriodId] IS NULL AND [PostedJournalId] IS NULL) OR ([Status] = 2 AND [ApprovedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ApprovedAtUtc] IS NOT NULL AND [PeriodId] IS NOT NULL AND [PeriodId] <> '00000000-0000-0000-0000-000000000000' AND [PostedJournalId] = [Id])");

            migrationBuilder.CreateIndex(
                name: "IX_NormalJournalDraftGeneralManagerSteps_CompanyId_PeriodId",
                schema: "accounting",
                table: "NormalJournalDraftGeneralManagerSteps",
                columns: new[] { "CompanyId", "PeriodId" });

            migrationBuilder.CreateIndex(
                name: "IX_NormalJournalDraftGeneralManagerSteps_CompanyId_Status",
                schema: "accounting",
                table: "NormalJournalDraftGeneralManagerSteps",
                columns: new[] { "CompanyId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // S26c forward fix: a General Manager step of a normal draft, a draft waiting for or rejected by the General
            // Manager, or a General Manager step of a general (not Finance-linked) reversal proposal would lose its meaning.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[NormalJournalDraftGeneralManagerSteps] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[NormalJournalDrafts] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] IN (3, 4))
                    OR EXISTS (SELECT 1 FROM [accounting].[JournalReversalGeneralManagerSteps] AS [step] WITH (UPDLOCK, HOLDLOCK)
                        WHERE NOT EXISTS (SELECT 1 FROM [accounting].[FinanceRejectionReversals] AS [rejection]
                            WHERE [rejection].[CompanyId] = [step].[CompanyId] AND [rejection].[ProposalId] = [step].[ProposalId]))
                BEGIN
                    THROW 52630, 'A normal journal draft or a general reversal has a General Manager step; AddNormalJournalDraftGeneralManagerStep is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "NormalJournalDraftGeneralManagerSteps",
                schema: "accounting");

            migrationBuilder.DropCheckConstraint(
                name: "CK_NormalJournalDrafts_Status",
                schema: "accounting",
                table: "NormalJournalDrafts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_NormalJournalDrafts_Status",
                schema: "accounting",
                table: "NormalJournalDrafts",
                sql: "([Status] = 1 AND [ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [PeriodId] IS NULL AND [PostedJournalId] IS NULL) OR ([Status] = 2 AND [ApprovedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ApprovedAtUtc] IS NOT NULL AND [PeriodId] IS NOT NULL AND [PeriodId] <> '00000000-0000-0000-0000-000000000000' AND [PostedJournalId] = [Id])");
        }
    }
}

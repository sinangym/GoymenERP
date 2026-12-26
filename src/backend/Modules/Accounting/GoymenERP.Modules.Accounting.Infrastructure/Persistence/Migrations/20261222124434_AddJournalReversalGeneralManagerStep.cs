using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// S26b / FNS-D238: the General Manager step of Finance-rejection reversals (table, proposal status 4, Finance
    /// rejection status 5). Down refuses with THROW 52628 while any of them exists (forward fix).
    /// </summary>
    public partial class AddJournalReversalGeneralManagerStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalReversalProposals_Status",
                schema: "accounting",
                table: "JournalReversalProposals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.CreateTable(
                name: "JournalReversalGeneralManagerSteps",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ManagerApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ManagerApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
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
                    table.PrimaryKey("PK_JournalReversalGeneralManagerSteps", x => new { x.CompanyId, x.ProposalId });
                    table.CheckConstraint("CK_JournalReversalGeneralManagerSteps_Facts", "[TotalDebit] >= 0 AND (([LimitTl] IS NULL AND [LimitVersion] = 0) OR ([LimitTl] IS NOT NULL AND [LimitTl] >= 0 AND [LimitVersion] >= 1))");
                    table.CheckConstraint("CK_JournalReversalGeneralManagerSteps_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposalId] <> '00000000-0000-0000-0000-000000000000' AND [ManagerApprovedBy] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_JournalReversalGeneralManagerSteps_MakerChecker", "[DecidedBy] IS NULL OR ([DecidedBy] <> '00000000-0000-0000-0000-000000000000' AND [DecidedBy] <> [ManagerApprovedBy])");
                    table.CheckConstraint("CK_JournalReversalGeneralManagerSteps_Status", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecisionReason]) > 0)");
                    table.ForeignKey(
                        name: "FK_JournalReversalGeneralManagerSteps_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalReversalGeneralManagerSteps_JournalReversalProposals_CompanyId_ProposalId",
                        columns: x => new { x.CompanyId, x.ProposalId },
                        principalSchema: "accounting",
                        principalTable: "JournalReversalProposals",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalReversalProposals_Status",
                schema: "accounting",
                table: "JournalReversalProposals",
                sql: "([Status] = 1 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [ReversalJournalId] IS NOT NULL AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR ([Status] = 3 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecisionReason]) > 0) OR ([Status] = 4 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] IN (3,5) AND [ProposalId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_JournalReversalGeneralManagerSteps_CompanyId_Status",
                schema: "accounting",
                table: "JournalReversalGeneralManagerSteps",
                columns: new[] { "CompanyId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (FNS-D238): a General Manager step, a proposal waiting for the General Manager and a Finance
            // rejection whose reversal the General Manager rejected are business facts the old checks cannot hold. While
            // any exists nothing is rolled back; an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[JournalReversalGeneralManagerSteps] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[JournalReversalProposals] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 4)
                    OR EXISTS (SELECT 1 FROM [accounting].[FinanceRejectionReversals] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 5)
                BEGIN
                    THROW 52628, 'General Manager reversal steps exist; AddJournalReversalGeneralManagerStep is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "JournalReversalGeneralManagerSteps",
                schema: "accounting");

            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalReversalProposals_Status",
                schema: "accounting",
                table: "JournalReversalProposals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalReversalProposals_Status",
                schema: "accounting",
                table: "JournalReversalProposals",
                sql: "([Status] = 1 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [ReversalJournalId] IS NOT NULL AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL) OR ([Status] = 3 AND [ReversalJournalId] IS NULL AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecisionReason]) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceRejectionReversals_Status",
                schema: "accounting",
                table: "FinanceRejectionReversals",
                sql: "([Status] IN (1,2,4) AND [ProposalId] IS NULL) OR ([Status] = 3 AND [ProposalId] IS NOT NULL)");
        }
    }
}

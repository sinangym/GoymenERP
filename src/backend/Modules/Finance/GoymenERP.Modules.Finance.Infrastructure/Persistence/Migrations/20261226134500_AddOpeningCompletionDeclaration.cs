using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// kural: a late line that completes a document already in the opening declares what was paid before the cut-off and its evidence
    /// (<c>PaidBeforeCutoffText</c>, <c>PaidEvidence</c>); the line check then asks for both on a completion line and on no other. Pure
    /// DDL up. Down refuses first (THROW 52769, the late transfer's own number) while a declared completion exists (forward fix).
    /// </summary>
    public partial class AddOpeningCompletionDeclaration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Late",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.AddColumn<string>(
                name: "PaidBeforeCutoffText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "PaidEvidence",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Late",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "(([CompletesBatchId] IS NULL AND [CompletesLineNumber] IS NULL AND [PaidBeforeCutoffText] IS NULL AND [PaidEvidence] IS NULL) OR ([CompletesBatchId] IS NOT NULL AND [CompletesLineNumber] IS NOT NULL AND [CompletesBatchId] <> [BatchId] AND [PaidBeforeCutoffText] IS NOT NULL AND LEN([PaidBeforeCutoffText]) > 0 AND [PaidBeforeCutoffText] NOT LIKE '%[^0-9.]%' AND [PaidEvidence] IS NOT NULL AND LEN(LTRIM(RTRIM([PaidEvidence]))) > 0)) AND (([LateAcceptedBy] IS NULL AND [LateAcceptedAtUtc] IS NULL AND [LateAcceptanceReason] IS NULL) OR ([LateAcceptedBy] IS NOT NULL AND [LateAcceptedAtUtc] IS NOT NULL AND [LateAcceptanceReason] IS NOT NULL AND LEN(LTRIM(RTRIM([LateAcceptedBy]))) > 0 AND LEN(LTRIM(RTRIM([LateAcceptanceReason]))) > 0))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [PaidBeforeCutoffText] IS NOT NULL OR [PaidEvidence] IS NOT NULL)
                BEGIN
                    THROW 52769, 'Declared late opening completions exist; AddOpeningCompletionDeclaration is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Late",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "PaidBeforeCutoffText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "PaidEvidence",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Late",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "(([CompletesBatchId] IS NULL AND [CompletesLineNumber] IS NULL) OR ([CompletesBatchId] IS NOT NULL AND [CompletesLineNumber] IS NOT NULL AND [CompletesBatchId] <> [BatchId])) AND (([LateAcceptedBy] IS NULL AND [LateAcceptedAtUtc] IS NULL AND [LateAcceptanceReason] IS NULL) OR ([LateAcceptedBy] IS NOT NULL AND [LateAcceptedAtUtc] IS NOT NULL AND [LateAcceptanceReason] IS NOT NULL AND LEN(LTRIM(RTRIM([LateAcceptedBy]))) > 0 AND LEN(LTRIM(RTRIM([LateAcceptanceReason]))) > 0))");
        }
    }
}

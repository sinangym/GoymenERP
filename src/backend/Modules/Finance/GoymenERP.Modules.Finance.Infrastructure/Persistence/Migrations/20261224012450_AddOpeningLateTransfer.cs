using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// kural + YOL-D152 + YOL-D264: the late ("ek") opening batches of open items and cheques/notes. An open item
    /// line may name the opening line whose document it completes (<c>CompletesBatchId</c> / <c>CompletesLineNumber</c>, a
    /// self reference; once per completed line, <c>UX_OpenItemOpeningBatchLines_Completion</c>; such a line is outside the
    /// source and document indexes); a line of either batch may carry its after-last-day acceptance (who, when, why); both
    /// batches gain status 4 (waiting for a period decision, with its reason). Pure DDL up; Down refuses (52769) while a
    /// completion line, an accepted late line or a waiting batch exists (forward fix).
    /// </summary>
    public partial class AddOpeningLateTransfer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveDocument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatches_State",
                schema: "finance",
                table: "OpenItemOpeningBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InstrumentOpeningBatches_State",
                schema: "finance",
                table: "InstrumentOpeningBatches");

            migrationBuilder.AddColumn<Guid>(
                name: "CompletesBatchId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CompletesLineNumber",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LateAcceptanceReason",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LateAcceptedAtUtc",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LateAcceptedBy",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "LateAcceptanceReason",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LateAcceptedAtUtc",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LateAcceptedBy",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveDocument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "CompanyAccountId", "OpenItemSourceKind", "DocumentNumber" },
                unique: true,
                filter: "[Released] = 0 AND [CompletesBatchId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0 AND [CompletesBatchId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_Completion",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "CompletesBatchId", "CompletesLineNumber" },
                unique: true,
                filter: "[CompletesBatchId] IS NOT NULL AND [Released] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Late",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "(([CompletesBatchId] IS NULL AND [CompletesLineNumber] IS NULL) OR ([CompletesBatchId] IS NOT NULL AND [CompletesLineNumber] IS NOT NULL AND [CompletesBatchId] <> [BatchId])) AND (([LateAcceptedBy] IS NULL AND [LateAcceptedAtUtc] IS NULL AND [LateAcceptanceReason] IS NULL) OR ([LateAcceptedBy] IS NOT NULL AND [LateAcceptedAtUtc] IS NOT NULL AND [LateAcceptanceReason] IS NOT NULL AND LEN(LTRIM(RTRIM([LateAcceptedBy]))) > 0 AND LEN(LTRIM(RTRIM([LateAcceptanceReason]))) > 0))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatches_State",
                schema: "finance",
                table: "OpenItemOpeningBatches",
                sql: "[Version] >= 1 AND [Status] IN (1, 2, 3, 4) AND [TemplateKind] IN (1, 2) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [ReceiptId] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [ReceiptId] IS NOT NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [ReceiptId] IS NULL) OR ([Status] = 4 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [DecisionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([DecisionReason]))) > 0 AND [ReceiptId] IS NULL)) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InstrumentOpeningBatchLines_Late",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                sql: "([LateAcceptedBy] IS NULL AND [LateAcceptedAtUtc] IS NULL AND [LateAcceptanceReason] IS NULL) OR ([LateAcceptedBy] IS NOT NULL AND [LateAcceptedAtUtc] IS NOT NULL AND [LateAcceptanceReason] IS NOT NULL AND LEN(LTRIM(RTRIM([LateAcceptedBy]))) > 0 AND LEN(LTRIM(RTRIM([LateAcceptanceReason]))) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InstrumentOpeningBatches_State",
                schema: "finance",
                table: "InstrumentOpeningBatches",
                sql: "[Version] >= 1 AND [Status] IN (1, 2, 3, 4) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy]) OR ([Status] = 4 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [DecisionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([DecisionReason]))) > 0)) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");

            migrationBuilder.AddForeignKey(
                name: "FK_OpenItemOpeningBatchLines_OpenItemOpeningBatchLines_CompanyId_CompletesBatchId_CompletesLineNumber",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "CompletesBatchId", "CompletesLineNumber" },
                principalSchema: "finance",
                principalTable: "OpenItemOpeningBatchLines",
                principalColumns: new[] { "CompanyId", "BatchId", "LineNumber" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CompletesBatchId] IS NOT NULL OR [LateAcceptedBy] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[InstrumentOpeningBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [LateAcceptedBy] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatches] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 4)
                    OR EXISTS (SELECT 1 FROM [finance].[InstrumentOpeningBatches] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 4)
                BEGIN
                    THROW 52769, 'Late opening completions, late acceptances or batches waiting for a period decision exist; AddOpeningLateTransfer is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_OpenItemOpeningBatchLines_OpenItemOpeningBatchLines_CompanyId_CompletesBatchId_CompletesLineNumber",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveDocument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropIndex(
                name: "UX_OpenItemOpeningBatchLines_Completion",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Late",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatches_State",
                schema: "finance",
                table: "OpenItemOpeningBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InstrumentOpeningBatchLines_Late",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InstrumentOpeningBatches_State",
                schema: "finance",
                table: "InstrumentOpeningBatches");

            migrationBuilder.DropColumn(
                name: "CompletesBatchId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "CompletesLineNumber",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "LateAcceptanceReason",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "LateAcceptedAtUtc",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "LateAcceptedBy",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "LateAcceptanceReason",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "LateAcceptedAtUtc",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "LateAcceptedBy",
                schema: "finance",
                table: "InstrumentOpeningBatchLines");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveDocument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "CompanyAccountId", "OpenItemSourceKind", "DocumentNumber" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatches_State",
                schema: "finance",
                table: "OpenItemOpeningBatches",
                sql: "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [TemplateKind] IN (1, 2) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [ReceiptId] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [ReceiptId] IS NOT NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [ReceiptId] IS NULL)) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InstrumentOpeningBatches_State",
                schema: "finance",
                table: "InstrumentOpeningBatches",
                sql: "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy])) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
        }
    }
}

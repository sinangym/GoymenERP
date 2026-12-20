using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// SINAN-CEVAP Issue #1189 7884498226 (option A): the manual bank payment's "send for approval" step. Up adds the
    /// submitted status (3) to the status check, the submitter and submission time columns and their shape check; existing
    /// rows are not marked retroactively (a draft keeps no submission; an approved or recorded payment may have none). The
    /// Down refuses (THROW 52598) while a submitted payment or a recorded submission exists (forward fix).
    /// </summary>
    public partial class AddManualBankPaymentSubmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAtUtc",
                schema: "finance",
                table: "ManualBankPayments",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubmittedBy",
                schema: "finance",
                table: "ManualBankPayments",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR ([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR ([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [BankResultConfirmed] = 1) OR ([Status] = 3 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_Submission",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "([Status] = 0 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([Status] = 3 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL) OR ([Status] IN (1, 2) AND (([SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] <> [SubmittedBy])))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ManualBankPayments] WHERE [Status] = 3 OR [SubmittedBy] IS NOT NULL OR [SubmittedAtUtc] IS NOT NULL)
                BEGIN
                    THROW 52598, 'A submitted manual bank payment or a recorded submission exists; AddManualBankPaymentSubmission is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Submission",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "SubmittedAtUtc",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "SubmittedBy",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR ([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR ([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [BankResultConfirmed] = 1)");
        }
    }
}

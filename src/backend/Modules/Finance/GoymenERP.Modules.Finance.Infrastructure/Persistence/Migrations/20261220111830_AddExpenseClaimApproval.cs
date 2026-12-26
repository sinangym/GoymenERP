using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpenseClaimApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_Status",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_Submitted",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.AddColumn<Guid>(
                name: "ApprovalPolicyId",
                schema: "finance",
                table: "ExpenseClaims",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ApprovalPolicyVersion",
                schema: "finance",
                table: "ExpenseClaims",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ApprovedAtUtc",
                schema: "finance",
                table: "ExpenseClaims",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedBy",
                schema: "finance",
                table: "ExpenseClaims",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FirstApprovedAtUtc",
                schema: "finance",
                table: "ExpenseClaims",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FirstApprovedBy",
                schema: "finance",
                table: "ExpenseClaims",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RejectedAtUtc",
                schema: "finance",
                table: "ExpenseClaims",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectedBy",
                schema: "finance",
                table: "ExpenseClaims",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                schema: "finance",
                table: "ExpenseClaims",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_ApprovalPolicy",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "([ApprovalPolicyId] IS NULL AND [ApprovalPolicyVersion] IS NULL) OR ([ApprovalPolicyId] IS NOT NULL AND [ApprovalPolicyVersion] IS NOT NULL AND [ApprovalPolicyVersion] >= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_Approved",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "([Status] = 4 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL) OR ([Status] <> 4 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_FirstApproved",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "([Status] IN (3, 4, 5, 2) AND [FirstApprovedBy] IS NOT NULL AND [FirstApprovedAtUtc] IS NOT NULL) OR ([FirstApprovedBy] IS NULL AND [FirstApprovedAtUtc] IS NULL AND [Status] <> 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_Rejected",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "([Status] = 5 AND [RejectedBy] IS NOT NULL AND [RejectedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0) OR ([Status] <> 5 AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_Status",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "[Status] IN (0, 1, 2, 3, 4, 5)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_Submitted",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "([Status] = 0 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([Status] IN (1, 3, 4, 5) AND [SubmittedBy] IS NOT NULL AND [SubmittedAtUtc] IS NOT NULL) OR [Status] = 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ExpenseClaims]
                           WHERE [Status] IN (3, 4, 5) OR [FirstApprovedBy] IS NOT NULL OR [ApprovalPolicyId] IS NOT NULL)
                BEGIN
                    THROW 52615, 'Expense claim decisions exist; AddExpenseClaimApproval is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_ApprovalPolicy",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_Approved",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_FirstApproved",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_Rejected",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_Status",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaims_Submitted",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "ApprovalPolicyId",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "ApprovalPolicyVersion",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "ApprovedAtUtc",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "FirstApprovedAtUtc",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "FirstApprovedBy",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "RejectedAtUtc",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "RejectedBy",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                schema: "finance",
                table: "ExpenseClaims");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_Status",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "[Status] IN (0, 1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaims_Submitted",
                schema: "finance",
                table: "ExpenseClaims",
                sql: "([Status] = 0 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([Status] = 1 AND [SubmittedBy] IS NOT NULL AND [SubmittedAtUtc] IS NOT NULL) OR [Status] = 2");
        }
    }
}

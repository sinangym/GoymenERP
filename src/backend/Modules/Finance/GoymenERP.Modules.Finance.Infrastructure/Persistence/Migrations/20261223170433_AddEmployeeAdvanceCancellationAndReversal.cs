using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FNS-D252: an approved, unpaid advance may be cancelled (status 3) and an approved cash payment from the wrong account
    /// reversed (movement status 4, version 3). Down refuses with THROW 52735 while a cancellation or a reversal exists.
    /// </summary>
    public partial class AddEmployeeAdvanceCancellationAndReversal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Status",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                schema: "finance",
                table: "EmployeeAdvances",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAtUtc",
                schema: "finance",
                table: "EmployeeAdvances",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelledBy",
                schema: "finance",
                table: "EmployeeAdvances",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "ReversalReason",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReversedAtUtc",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReversedBy",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "([Status] IN (1, 3) AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedOn] IS NOT NULL AND (([ReceivableSourceKind] IS NULL AND [DueOn] IS NOT NULL AND [DueOn] > [ApprovedOn] AND [PolicyVersion] IS NOT NULL AND [PolicyVersion] >= 1 AND [PolicyLimitText] IS NOT NULL AND LEN([PolicyLimitText]) > 0 AND [PolicyOpenDays] IS NOT NULL AND [PolicyOpenDays] >= 1 AND [OpenBalanceAtApprovalText] IS NOT NULL AND LEN([OpenBalanceAtApprovalText]) > 0) OR ([ReceivableSourceKind] IS NOT NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL))) OR ([Status] NOT IN (1, 3) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedOn] IS NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Cancelled",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "([Status] = 3 AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL AND [CancelReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancelReason]))) > 0 AND [ReceivableSourceKind] IS NULL AND [RemainingText] = [AmountText]) OR ([Status] <> 3 AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancelReason] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Status",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "[Status] IN (0, 1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn]) OR ([Status] = 4 AND [Version] = 3 AND [Kind] = 1 AND [SourceKind] = 1 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] IN (1, 2, 3) AND [SourceKind] IN (1, 0) AND [Version] IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Reversed",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "([Status] = 4 AND [ReversedBy] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL AND [ReversalReason] IS NOT NULL AND LEN(LTRIM(RTRIM([ReversalReason]))) > 0) OR ([Status] <> 4 AND [ReversedBy] IS NULL AND [ReversedAtUtc] IS NULL AND [ReversalReason] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (FNS-D252): a cancelled advance or a reversed payment is a fact the narrower checks could not hold; while
            // one exists the migration is not rolled back.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[EmployeeAdvances] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 3)
                    OR EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 4)
                BEGIN
                    THROW 52735, 'Cancelled employee advances or reversed advance payments exist; AddEmployeeAdvanceCancellationAndReversal is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Cancelled",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Status",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Reversed",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropColumn(
                name: "CancelledBy",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropColumn(
                name: "ReversalReason",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropColumn(
                name: "ReversedAtUtc",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropColumn(
                name: "ReversedBy",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "([Status] = 1 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedOn] IS NOT NULL AND (([ReceivableSourceKind] IS NULL AND [DueOn] IS NOT NULL AND [DueOn] > [ApprovedOn] AND [PolicyVersion] IS NOT NULL AND [PolicyVersion] >= 1 AND [PolicyLimitText] IS NOT NULL AND LEN([PolicyLimitText]) > 0 AND [PolicyOpenDays] IS NOT NULL AND [PolicyOpenDays] >= 1 AND [OpenBalanceAtApprovalText] IS NOT NULL AND LEN([OpenBalanceAtApprovalText]) > 0) OR ([ReceivableSourceKind] IS NOT NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL))) OR ([Status] <> 1 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedOn] IS NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Status",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "[Status] IN (0, 1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] IN (1, 2, 3) AND [SourceKind] IN (1, 0) AND [Version] IN (1, 2)");
        }
    }
}

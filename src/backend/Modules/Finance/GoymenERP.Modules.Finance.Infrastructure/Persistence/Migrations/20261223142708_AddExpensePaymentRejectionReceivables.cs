using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpensePaymentRejectionReceivables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaimCashPayments_Decision",
                schema: "finance",
                table: "ExpenseClaimCashPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.AddColumn<Guid>(
                name: "PayeeEmployeeId",
                schema: "finance",
                table: "ExpensePayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PayeeKind",
                schema: "finance",
                table: "ExpensePayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayeePartyAccountId",
                schema: "finance",
                table: "ExpensePayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayeePartyId",
                schema: "finance",
                table: "ExpensePayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Disposition",
                schema: "finance",
                table: "ExpensePaymentRejections",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "ReceivableAdvanceId",
                schema: "finance",
                table: "ExpensePaymentRejections",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReceivableOn",
                schema: "finance",
                table: "ExpenseClaimCashPayments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReceivableSourceId",
                schema: "finance",
                table: "EmployeeAdvances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReceivableSourceKind",
                schema: "finance",
                table: "EmployeeAdvances",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayments_PayeeParty",
                schema: "finance",
                table: "ExpensePayments",
                columns: new[] { "CompanyId", "PayeePartyId", "PayeePartyAccountId" },
                filter: "[PayeePartyId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpensePayments_Payee",
                schema: "finance",
                table: "ExpensePayments",
                sql: "([PayeeKind] IS NULL AND [PayeeEmployeeId] IS NULL AND [PayeePartyId] IS NULL AND [PayeePartyAccountId] IS NULL) OR ([PayeeKind] = 1 AND [PayeeEmployeeId] IS NOT NULL AND [PayeeEmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [PayeePartyId] IS NULL AND [PayeePartyAccountId] IS NULL) OR ([PayeeKind] = 2 AND [PayeeEmployeeId] IS NULL AND [PayeePartyId] IS NOT NULL AND [PayeePartyId] <> '00000000-0000-0000-0000-000000000000' AND [PayeePartyAccountId] IS NOT NULL AND [PayeePartyAccountId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentRejections_CompanyId_ReceivableAdvanceId",
                schema: "finance",
                table: "ExpensePaymentRejections",
                columns: new[] { "CompanyId", "ReceivableAdvanceId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpensePaymentRejections_Disposition",
                schema: "finance",
                table: "ExpensePaymentRejections",
                sql: "([Disposition] = 1 AND [ReceivableAdvanceId] IS NULL) OR ([Disposition] = 2 AND ([ReceivableAdvanceId] IS NULL OR [ReceivableAdvanceId] <> '00000000-0000-0000-0000-000000000000'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaimCashPayments_Decision",
                schema: "finance",
                table: "ExpenseClaimCashPayments",
                sql: "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL AND [ReceivableOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL AND [ReceivableOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND (([ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn] AND [ReceivableOn] IS NULL) OR ([ReversalOn] IS NULL AND [ReceivableOn] IS NOT NULL AND [ReceivableOn] >= [OccurredOn])))");

            migrationBuilder.CreateIndex(
                name: "UX_EmployeeAdvances_ReceivableSource",
                schema: "finance",
                table: "EmployeeAdvances",
                columns: new[] { "CompanyId", "ReceivableSourceKind", "ReceivableSourceId" },
                unique: true,
                filter: "[ReceivableSourceId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "([Status] = 1 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedOn] IS NOT NULL AND (([ReceivableSourceKind] IS NULL AND [DueOn] IS NOT NULL AND [DueOn] > [ApprovedOn] AND [PolicyVersion] IS NOT NULL AND [PolicyVersion] >= 1 AND [PolicyLimitText] IS NOT NULL AND LEN([PolicyLimitText]) > 0 AND [PolicyOpenDays] IS NOT NULL AND [PolicyOpenDays] >= 1 AND [OpenBalanceAtApprovalText] IS NOT NULL AND LEN([OpenBalanceAtApprovalText]) > 0) OR ([ReceivableSourceKind] IS NOT NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL))) OR ([Status] <> 1 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedOn] IS NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Receivable",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "([ReceivableSourceKind] IS NULL AND [ReceivableSourceId] IS NULL) OR ([ReceivableSourceKind] IN (1, 2) AND [ReceivableSourceId] IS NOT NULL AND [ReceivableSourceId] <> '00000000-0000-0000-0000-000000000000' AND [Status] = 1 AND [Purpose] = 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] IN (1, 2, 3) AND [SourceKind] IN (1, 0) AND [Version] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Receivable",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] <> 3 OR ([Status] = 2 AND [Version] = 2)");

            migrationBuilder.AddForeignKey(
                name: "FK_ExpensePaymentRejections_EmployeeAdvances_CompanyId_ReceivableAdvanceId",
                schema: "finance",
                table: "ExpensePaymentRejections",
                columns: new[] { "CompanyId", "ReceivableAdvanceId" },
                principalSchema: "finance",
                principalTable: "EmployeeAdvances",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (FNS-D249): a payee, a rejection into a receivable, an employee receivable or its opening movement is a
            // money fact the narrower checks could not hold; while one exists the migration is not rolled back.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ExpensePayments] WITH (UPDLOCK, HOLDLOCK) WHERE [PayeeKind] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[ExpensePaymentRejections] WITH (UPDLOCK, HOLDLOCK) WHERE [Disposition] <> 1)
                    OR EXISTS (SELECT 1 FROM [finance].[ExpenseClaimCashPayments] WITH (UPDLOCK, HOLDLOCK) WHERE [ReceivableOn] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[EmployeeAdvances] WITH (UPDLOCK, HOLDLOCK) WHERE [ReceivableSourceKind] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [Kind] = 3)
                BEGIN
                    THROW 52722, 'Expense payees or rejected-payment receivables exist; AddExpensePaymentRejectionReceivables is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_ExpensePaymentRejections_EmployeeAdvances_CompanyId_ReceivableAdvanceId",
                schema: "finance",
                table: "ExpensePaymentRejections");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePayments_PayeeParty",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpensePayments_Payee",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePaymentRejections_CompanyId_ReceivableAdvanceId",
                schema: "finance",
                table: "ExpensePaymentRejections");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpensePaymentRejections_Disposition",
                schema: "finance",
                table: "ExpensePaymentRejections");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpenseClaimCashPayments_Decision",
                schema: "finance",
                table: "ExpenseClaimCashPayments");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeAdvances_ReceivableSource",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvances_Receivable",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Receivable",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropColumn(
                name: "PayeeEmployeeId",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropColumn(
                name: "PayeeKind",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropColumn(
                name: "PayeePartyAccountId",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropColumn(
                name: "PayeePartyId",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropColumn(
                name: "Disposition",
                schema: "finance",
                table: "ExpensePaymentRejections");

            migrationBuilder.DropColumn(
                name: "ReceivableAdvanceId",
                schema: "finance",
                table: "ExpensePaymentRejections");

            migrationBuilder.DropColumn(
                name: "ReceivableOn",
                schema: "finance",
                table: "ExpenseClaimCashPayments");

            migrationBuilder.DropColumn(
                name: "ReceivableSourceId",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.DropColumn(
                name: "ReceivableSourceKind",
                schema: "finance",
                table: "EmployeeAdvances");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpenseClaimCashPayments_Decision",
                schema: "finance",
                table: "ExpenseClaimCashPayments",
                sql: "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvances_Approved",
                schema: "finance",
                table: "EmployeeAdvances",
                sql: "([Status] = 1 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedOn] IS NOT NULL AND [DueOn] IS NOT NULL AND [DueOn] > [ApprovedOn] AND [PolicyVersion] IS NOT NULL AND [PolicyVersion] >= 1 AND [PolicyLimitText] IS NOT NULL AND LEN([PolicyLimitText]) > 0 AND [PolicyOpenDays] IS NOT NULL AND [PolicyOpenDays] >= 1 AND [OpenBalanceAtApprovalText] IS NOT NULL AND LEN([OpenBalanceAtApprovalText]) > 0) OR ([Status] <> 1 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedOn] IS NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Kind",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[Kind] IN (1, 2) AND [SourceKind] IN (1, 0) AND [Version] IN (1, 2)");
        }
    }
}

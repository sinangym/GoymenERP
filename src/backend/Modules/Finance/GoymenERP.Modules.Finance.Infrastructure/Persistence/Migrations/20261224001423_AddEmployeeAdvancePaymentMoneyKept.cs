using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// kural FNS-D284: an advance payment rejected after its money left (cash, or bank with its confirmed number) keeps
    /// its money with the employee (movement status 5, MoneyKeptOn, no reversal day); a refund carries its reason (RecordReason);
    /// a rejected refund never entered the account, so it has no reversal day. Down refuses with THROW 52768 while any of them
    /// exists.
    /// </summary>
    public partial class AddEmployeeAdvancePaymentMoneyKept : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.AddColumn<DateOnly>(
                name: "MoneyKeptOn",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecordReason",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND (([ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn]) OR ([Kind] = 2 AND [ReversalOn] IS NULL))) OR ([Status] = 4 AND [Version] = 3 AND [Kind] = 1 AND [SourceKind] = 1 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn]) OR ([Status] = 5 AND [Version] = 2 AND [Kind] = 1 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_MoneyKept",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "([Status] = 5 AND [MoneyKeptOn] IS NOT NULL AND [MoneyKeptOn] >= [OccurredOn]) OR ([Status] <> 5 AND [MoneyKeptOn] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_RecordReason",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "[RecordReason] IS NULL OR ([Kind] = 2 AND LEN(LTRIM(RTRIM([RecordReason]))) > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (FNS-D284): a payment whose money stayed with the employee, a refund's reason or a rejected refund without a
            // reversal day is a fact the narrower table could not hold; while one exists the migration is not rolled back.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceMovements] WITH (UPDLOCK, HOLDLOCK) WHERE [Status] = 5 OR [RecordReason] IS NOT NULL
                    OR ([Status] = 3 AND [Kind] = 2 AND [ReversalOn] IS NULL))
                BEGIN
                    THROW 52768, 'Advance payments rejected with their money kept, refund reasons or refunds rejected without a reversal exist; AddEmployeeAdvancePaymentMoneyKept is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_MoneyKept",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_RecordReason",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropColumn(
                name: "MoneyKeptOn",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.DropColumn(
                name: "RecordReason",
                schema: "finance",
                table: "EmployeeAdvanceMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmployeeAdvanceMovements_Decision",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                sql: "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn]) OR ([Status] = 4 AND [Version] = 3 AND [Kind] = 1 AND [SourceKind] = 1 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn])");
        }
    }
}

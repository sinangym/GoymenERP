using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// E-35 (FNS-D204, FNS-D206..D209): the treasury kind (Bank 0, the default of every older row; Cash 1) of a manual payment, a
    /// manual receipt and their money events and payment reversals, and the post-record second-person state of a cash receipt
    /// (FNS-D207). Pure DDL up; Down refuses (52587, used by no other migration) while any cash movement or receipt approval
    /// state exists (forward fix).
    /// </summary>
    public partial class AddCashTreasuryMovements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ApprovalStatus",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ApprovedAtUtc",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedBy",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<int>(
                name: "TreasuryKind",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEvents",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEventReversals",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TreasuryKind",
                schema: "finance",
                table: "MoneyEvents",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TreasuryKind",
                schema: "finance",
                table: "ManualBankPayments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptDrafts_PendingCashApproval",
                schema: "finance",
                table: "ReceiptDrafts",
                columns: new[] { "CompanyId", "ApprovalStatus", "RecordedAtUtc", "Id" },
                filter: "[ApprovalStatus] = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReceiptDrafts_Approval",
                schema: "finance",
                table: "ReceiptDrafts",
                sql: "([ApprovalStatus] IS NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR ([TreasuryKind] = 1 AND [Stage] = 1 AND [ApprovalStatus] IN (1, 3) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL) OR ([TreasuryKind] = 1 AND [Stage] = 1 AND [ApprovalStatus] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [RecordedBy] IS NOT NULL AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReceiptDrafts_TreasuryKind",
                schema: "finance",
                table: "ReceiptDrafts",
                sql: "[TreasuryKind] = 0 OR ([TreasuryKind] = 1 AND [BankReference] IS NULL AND [PosCommissionAmountText] IS NULL AND [PosBankNetAmountText] IS NULL AND [PosCommissionBearer] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutgoingMoneyEvents_TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEvents",
                sql: "[TreasuryKind] IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutgoingMoneyEventReversals_TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEventReversals",
                sql: "[TreasuryKind] IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MoneyEvents_TreasuryKind",
                schema: "finance",
                table: "MoneyEvents",
                sql: "[TreasuryKind] = 0 OR ([TreasuryKind] = 1 AND [PosCommissionAmountText] IS NULL AND [PosBankNetAmountText] IS NULL AND [PosCommissionBearer] IS NULL AND [Kind] IN (1, 2))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_TreasuryKind",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "[TreasuryKind] = 0 OR ([TreasuryKind] = 1 AND [BankReference] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the kind would turn a cash movement into a bank one; dropping the approval state would lose who approved a
            // cash receipt. Refuse while any such row exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ManualBankPayments] WHERE [TreasuryKind] <> 0)
                    OR EXISTS (SELECT 1 FROM [finance].[OutgoingMoneyEvents] WHERE [TreasuryKind] <> 0)
                    OR EXISTS (SELECT 1 FROM [finance].[OutgoingMoneyEventReversals] WHERE [TreasuryKind] <> 0)
                    OR EXISTS (SELECT 1 FROM [finance].[ReceiptDrafts] WHERE [TreasuryKind] <> 0 OR [ApprovalStatus] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[MoneyEvents] WHERE [TreasuryKind] <> 0)
                BEGIN
                    THROW 52587, 'A cash payment or cash receipt exists; AddCashTreasuryMovements is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "IX_ReceiptDrafts_PendingCashApproval",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReceiptDrafts_Approval",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReceiptDrafts_TreasuryKind",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OutgoingMoneyEvents_TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OutgoingMoneyEventReversals_TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEventReversals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MoneyEvents_TreasuryKind",
                schema: "finance",
                table: "MoneyEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_TreasuryKind",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "ApprovalStatus",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "ApprovedAtUtc",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "TreasuryKind",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEvents");

            migrationBuilder.DropColumn(
                name: "TreasuryKind",
                schema: "finance",
                table: "OutgoingMoneyEventReversals");

            migrationBuilder.DropColumn(
                name: "TreasuryKind",
                schema: "finance",
                table: "MoneyEvents");

            migrationBuilder.DropColumn(
                name: "TreasuryKind",
                schema: "finance",
                table: "ManualBankPayments");
        }
    }
}

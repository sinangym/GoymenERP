using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Refund cancel/reject slice (S10 tren): the closure facts (ClosedBy, ClosedAtUtc, ClosedReason) and the widened status
    /// check (3 = Cancelled by the preparer, 4 = Rejected by another person). Pure DDL up; Down refuses with THROW 52729 while a
    /// cancelled or rejected row exists (forward fix).
    /// </summary>
    public partial class AddManualBankPaymentClosure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClosedAtUtc",
                schema: "finance",
                table: "ManualBankPayments",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedBy",
                schema: "finance",
                table: "ManualBankPayments",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "ClosedReason",
                schema: "finance",
                table: "ManualBankPayments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_Closure",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "([Status] IN (3, 4)) OR ([ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL AND [ClosedReason] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR ([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0) OR ([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [BankResultConfirmed] = 1) OR ([Status] = 3 AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL AND [ClosedBy] COLLATE Latin1_General_100_BIN2 = [PreparedBy] COLLATE Latin1_General_100_BIN2 AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0 AND (([ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND ([ClosedReason] IS NULL OR LEN([ClosedReason]) > 0)) OR ([ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [ClosedReason] IS NOT NULL AND LEN([ClosedReason]) > 0))) OR ([Status] = 4 AND [ClosedBy] IS NOT NULL AND LEN([ClosedBy]) > 0 AND [ClosedAtUtc] IS NOT NULL AND [ClosedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2 AND [ClosedReason] IS NOT NULL AND LEN([ClosedReason]) > 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [BankResultConfirmed] = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Refund cancel/reject slice: forward fix. A cancelled or rejected request would lose its status and closure facts.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ManualBankPayments] WHERE [Status] IN (3, 4) OR [ClosedBy] IS NOT NULL)
                BEGIN
                    THROW 52729, 'Cancelled or rejected manual payment requests exist; AddManualBankPaymentClosure is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Closure",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Status",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "ClosedAtUtc",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "ClosedBy",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "ClosedReason",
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

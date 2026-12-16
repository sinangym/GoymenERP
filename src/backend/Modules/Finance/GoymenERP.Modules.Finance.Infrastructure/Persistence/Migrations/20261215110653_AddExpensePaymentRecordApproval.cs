using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpensePaymentRecordApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpensePayments_Status",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.AddColumn<int>(
                name: "RecordApproval",
                schema: "finance",
                table: "ExpensePayments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExpensePaymentRejections",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<int>(type: "int", nullable: false),
                    TreasuryAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RejectedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RejectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpensePaymentRejections", x => x.Id);
                    table.CheckConstraint("CK_ExpensePaymentRejections_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceKind] IN (0, 1) AND LEN([AmountText]) > 0 AND LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([RejectedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2");
                    table.ForeignKey(
                        name: "FK_ExpensePaymentRejections_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExpensePaymentRejections_ExpensePayments_CompanyId_PaymentId",
                        columns: x => new { x.CompanyId, x.PaymentId },
                        principalSchema: "finance",
                        principalTable: "ExpensePayments",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpensePayments_Status",
                schema: "finance",
                table: "ExpensePayments",
                sql: "([RecordApproval] IS NULL AND (([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR ([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR ([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [PaymentConfirmed] = 1))) OR ([RecordApproval] IS NOT NULL AND (([Status] = 0 AND [RecordApproval] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR ([Status] = 2 AND [RecordApproval] IN (1, 3) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [PaymentConfirmed] = 1) OR ([Status] = 2 AND [RecordApproval] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [ApprovedBy] <> [RecordedBy] AND [RecordedAtUtc] IS NOT NULL AND [PaymentConfirmed] = 1)))");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePaymentRejections_Account",
                schema: "finance",
                table: "ExpensePaymentRejections",
                columns: new[] { "CompanyId", "SourceKind", "TreasuryAccountId", "OccurredOn" });

            migrationBuilder.CreateIndex(
                name: "UX_ExpensePaymentRejections_Payment",
                schema: "finance",
                table: "ExpensePaymentRejections",
                columns: new[] { "CompanyId", "PaymentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ExpensePaymentRejections])
                BEGIN
                    THROW 52596, 'An expense payment rejection exists; AddExpensePaymentRecordApproval is not rolled back (forward fix).', 1;
                END;
                IF EXISTS (SELECT 1 FROM [finance].[ExpensePayments] WHERE [RecordApproval] IS NOT NULL)
                BEGIN
                    THROW 52597, 'A record-first expense payment exists; AddExpensePaymentRecordApproval is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ExpensePaymentRejections",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExpensePayments_Status",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.DropColumn(
                name: "RecordApproval",
                schema: "finance",
                table: "ExpensePayments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExpensePayments_Status",
                schema: "finance",
                table: "ExpensePayments",
                sql: "([Status] = 0 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR ([Status] = 1 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NULL AND [RecordedAtUtc] IS NULL AND [PaymentConfirmed] = 0) OR ([Status] = 2 AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedBy] <> [PreparedBy] AND [RecordedBy] IS NOT NULL AND LEN([RecordedBy]) > 0 AND [RecordedAtUtc] IS NOT NULL AND [PaymentConfirmed] = 1)");
        }
    }
}

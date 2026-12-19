using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyCardPayableSpends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyCardSpends_Shape",
                schema: "finance",
                table: "CompanyCardSpends");

            migrationBuilder.AlterColumn<Guid>(
                name: "ExpenseItemId",
                schema: "finance",
                table: "CompanyCardSpends",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<DateOnly>(
                name: "CancelledOn",
                schema: "finance",
                table: "CompanyCardSpends",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayableOpenItemId",
                schema: "finance",
                table: "CompanyCardSpends",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCardSpends_PayableOpenItem",
                schema: "finance",
                table: "CompanyCardSpends",
                columns: new[] { "CompanyId", "PayableOpenItemId" },
                filter: "[PayableOpenItemId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyCardSpends_Shape",
                schema: "finance",
                table: "CompanyCardSpends",
                sql: "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CardId] <> '00000000-0000-0000-0000-000000000000' AND (([ExpenseItemId] IS NOT NULL AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' AND [PayableOpenItemId] IS NULL) OR ([ExpenseItemId] IS NULL AND [PayableOpenItemId] IS NOT NULL AND [PayableOpenItemId] <> '00000000-0000-0000-0000-000000000000')) AND ([CancelledOn] IS NULL OR [Status] = 2) AND ([PayableOpenItemId] IS NULL OR [Status] = 1 OR [CancelledOn] IS NOT NULL) AND [Version] >= 1 AND LEN([DocumentReference]) > 0 AND LEN([SpenderUserId]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%' AND (([Status] = 1 AND [CancelReason] IS NULL AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL) OR ([Status] = 2 AND [StatementId] IS NULL AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0 AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL))");

            migrationBuilder.AddForeignKey(
                name: "FK_CompanyCardSpends_OpenItems_CompanyId_PayableOpenItemId",
                schema: "finance",
                table: "CompanyCardSpends",
                columns: new[] { "CompanyId", "PayableOpenItemId" },
                principalSchema: "finance",
                principalTable: "OpenItems",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D201 KK-1b forward-fix: a supplier invoice paid by the company card closed a payable; dropping the link (or making
            // the expense type mandatory again) loses that closing, so the Down refuses while such a spend exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CompanyCardSpends] WHERE [PayableOpenItemId] IS NOT NULL OR [CancelledOn] IS NOT NULL)
                BEGIN
                    THROW 52594, 'A company card payment of a supplier invoice exists; AddCompanyCardPayableSpends is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_CompanyCardSpends_OpenItems_CompanyId_PayableOpenItemId",
                schema: "finance",
                table: "CompanyCardSpends");

            migrationBuilder.DropIndex(
                name: "IX_CompanyCardSpends_PayableOpenItem",
                schema: "finance",
                table: "CompanyCardSpends");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyCardSpends_Shape",
                schema: "finance",
                table: "CompanyCardSpends");

            migrationBuilder.DropColumn(
                name: "CancelledOn",
                schema: "finance",
                table: "CompanyCardSpends");

            migrationBuilder.DropColumn(
                name: "PayableOpenItemId",
                schema: "finance",
                table: "CompanyCardSpends");

            migrationBuilder.AlterColumn<Guid>(
                name: "ExpenseItemId",
                schema: "finance",
                table: "CompanyCardSpends",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyCardSpends_Shape",
                schema: "finance",
                table: "CompanyCardSpends",
                sql: "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CardId] <> '00000000-0000-0000-0000-000000000000' AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND LEN([DocumentReference]) > 0 AND LEN([SpenderUserId]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%' AND (([Status] = 1 AND [CancelReason] IS NULL AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL) OR ([Status] = 2 AND [StatementId] IS NULL AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0 AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL))");
        }
    }
}

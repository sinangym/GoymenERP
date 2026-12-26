using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierReturnRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ReceiptDrafts_Purpose",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.AddColumn<Guid>(
                name: "RefundsReturnId",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptDrafts_RefundsReturn",
                schema: "finance",
                table: "ReceiptDrafts",
                columns: new[] { "CompanyId", "RefundsReturnId" },
                filter: "[RefundsReturnId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReceiptDrafts_Purpose",
                schema: "finance",
                table: "ReceiptDrafts",
                sql: "([Purpose] IS NULL AND [RefundsAdvanceId] IS NULL AND [RefundsReturnId] IS NULL AND [PurposeChosenBy] IS NULL AND [ConfirmedOpenAdvanceText] IS NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 1 AND [RefundsAdvanceId] IS NULL AND [RefundsReturnId] IS NULL AND [PurposeChosenBy] IS NOT NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 2 AND [RefundsAdvanceId] IS NOT NULL AND [RefundsReturnId] IS NULL AND [PurposeChosenBy] IS NOT NULL AND [ConfirmedOpenAdvanceText] IS NULL AND [PosCommissionBearer] IS NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 3 AND [RefundsAdvanceId] IS NULL AND [RefundsReturnId] IS NOT NULL AND [PurposeChosenBy] IS NOT NULL AND [ConfirmedOpenAdvanceText] IS NULL AND [PosCommissionBearer] IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_ReceiptDrafts_CustomerReturnCredits_CompanyId_RefundsReturnId",
                schema: "finance",
                table: "ReceiptDrafts",
                columns: new[] { "CompanyId", "RefundsReturnId" },
                principalSchema: "finance",
                principalTable: "CustomerReturnCredits",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D312: which supplier return a receipt paid is a recorded fact (the receivable left and Accounting's posting
            // follow it). Refuse while any is set (forward fix); an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ReceiptDrafts] WITH (UPDLOCK, HOLDLOCK) WHERE [RefundsReturnId] IS NOT NULL OR [Purpose] = 3)
                BEGIN
                    THROW 52798, 'A supplier return refund is recorded; AddSupplierReturnRefund is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ReceiptDrafts_CustomerReturnCredits_CompanyId_RefundsReturnId",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropIndex(
                name: "IX_ReceiptDrafts_RefundsReturn",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReceiptDrafts_Purpose",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "RefundsReturnId",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReceiptDrafts_Purpose",
                schema: "finance",
                table: "ReceiptDrafts",
                sql: "([Purpose] IS NULL AND [RefundsAdvanceId] IS NULL AND [PurposeChosenBy] IS NULL AND [ConfirmedOpenAdvanceText] IS NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 1 AND [RefundsAdvanceId] IS NULL AND [PurposeChosenBy] IS NOT NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 2 AND [RefundsAdvanceId] IS NOT NULL AND [PurposeChosenBy] IS NOT NULL AND [ConfirmedOpenAdvanceText] IS NULL AND [PosCommissionBearer] IS NULL)");
        }
    }
}

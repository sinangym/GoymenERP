using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptPurposeAndAdvanceRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConfirmedOpenAdvanceText",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "varchar(max)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PurposeChosenBy",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RefundsAdvanceId",
                schema: "finance",
                table: "ReceiptDrafts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptDrafts_RefundsAdvance",
                schema: "finance",
                table: "ReceiptDrafts",
                columns: new[] { "CompanyId", "RefundsAdvanceId" },
                filter: "[RefundsAdvanceId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReceiptDrafts_Purpose",
                schema: "finance",
                table: "ReceiptDrafts",
                sql: "([Purpose] IS NULL AND [RefundsAdvanceId] IS NULL AND [PurposeChosenBy] IS NULL AND [ConfirmedOpenAdvanceText] IS NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 1 AND [RefundsAdvanceId] IS NULL AND [PurposeChosenBy] IS NOT NULL) OR ([Purpose] IS NOT NULL AND [Purpose] = 2 AND [RefundsAdvanceId] IS NOT NULL AND [PurposeChosenBy] IS NOT NULL AND [ConfirmedOpenAdvanceText] IS NULL AND [PosCommissionBearer] IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_ReceiptDrafts_ManualBankPayments_CompanyId_RefundsAdvanceId",
                schema: "finance",
                table: "ReceiptDrafts",
                columns: new[] { "CompanyId", "RefundsAdvanceId" },
                principalSchema: "finance",
                principalTable: "ManualBankPayments",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D263: what a person said a receipt is for, and which advance it paid back, are recorded facts (the advance's
            // remainder and Accounting's posting follow them). Refuse while any is set (forward fix); an empty store rolls back
            // freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ReceiptDrafts] WITH (UPDLOCK, HOLDLOCK) WHERE [Purpose] IS NOT NULL OR [RefundsAdvanceId] IS NOT NULL)
                BEGIN
                    THROW 52700, 'A receipt purpose or an advance refund is recorded; AddReceiptPurposeAndAdvanceRefund is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ReceiptDrafts_ManualBankPayments_CompanyId_RefundsAdvanceId",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropIndex(
                name: "IX_ReceiptDrafts_RefundsAdvance",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReceiptDrafts_Purpose",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "ConfirmedOpenAdvanceText",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "PurposeChosenBy",
                schema: "finance",
                table: "ReceiptDrafts");

            migrationBuilder.DropColumn(
                name: "RefundsAdvanceId",
                schema: "finance",
                table: "ReceiptDrafts");
        }
    }
}

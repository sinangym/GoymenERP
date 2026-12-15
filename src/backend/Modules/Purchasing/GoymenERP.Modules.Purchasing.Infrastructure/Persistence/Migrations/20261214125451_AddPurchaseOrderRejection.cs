using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// KLN-D130 (Sinan #1189 7698644929): a Draft purchase order's rejection mark — RejectedBy, RejectedAtUtc and RejectionReason, the
    /// last rejection only — and ApprovalReturnHistoryJson, the append-only rejection/resubmission steps the store replays so every
    /// version step is rebuilt. All four columns are nullable and every existing order stays unmarked (all null); no stored row is
    /// changed. Checks keep the mark complete or absent, only on a Draft, beside its history, and never by the order's preparer
    /// (binary collation); the history is a JSON array.
    /// <para>
    /// Down refuses (<c>THROW 52557</c>, used by no other migration) while any order carries a mark or a recorded step: such an order
    /// cannot be represented before this migration — its version steps could not be replayed and a marked order would silently turn
    /// approvable (forward fix). Otherwise it drops the checks and the columns.
    /// </para>
    /// </summary>
    public partial class AddPurchaseOrderRejection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovalReturnHistoryJson",
                schema: "purchasing",
                table: "PurchaseOrders",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RejectedAtUtc",
                schema: "purchasing",
                table: "PurchaseOrders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectedBy",
                schema: "purchasing",
                table: "PurchaseOrders",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                schema: "purchasing",
                table: "PurchaseOrders",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrders_ApprovalReturnHistory",
                schema: "purchasing",
                table: "PurchaseOrders",
                sql: "[ApprovalReturnHistoryJson] IS NULL OR (ISJSON([ApprovalReturnHistoryJson]) = 1 AND LEFT([ApprovalReturnHistoryJson], 1) = N'[')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrders_Rejection",
                schema: "purchasing",
                table: "PurchaseOrders",
                sql: "([RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL) OR ([RejectedBy] IS NOT NULL AND LEN([RejectedBy]) > 0 AND [RejectedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 AND [Status] = 1 AND [ApprovalReturnHistoryJson] IS NOT NULL AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> COALESCE([CurrentPreparedBy], [CreatedBy]) COLLATE Latin1_General_100_BIN2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrders] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [RejectedBy] IS NOT NULL OR [RejectedAtUtc] IS NOT NULL OR [RejectionReason] IS NOT NULL
                        OR [ApprovalReturnHistoryJson] IS NOT NULL)
                BEGIN
                    THROW 52557, 'Purchase orders with a rejection mark or rejection history exist; AddPurchaseOrderRejection is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrders_ApprovalReturnHistory",
                schema: "purchasing",
                table: "PurchaseOrders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrders_Rejection",
                schema: "purchasing",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "ApprovalReturnHistoryJson",
                schema: "purchasing",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "RejectedAtUtc",
                schema: "purchasing",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "RejectedBy",
                schema: "purchasing",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                schema: "purchasing",
                table: "PurchaseOrders");
        }
    }
}

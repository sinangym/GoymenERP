using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// İP-17 K1c (Sinan karar 2, seçenek kartı 20 Aralık 2026): the state check accepts the typed queue reason
    /// <c>counterparty_role_undetermined</c>. Up is DDL only; Down refuses with THROW 52675 while a row waits with it (forward fix).
    /// </summary>
    public partial class QueueMikroExportRoleUndetermined : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows",
                sql: "([Status] = 1 AND [QueueReason] IS NULL AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 5 AND [QueueReason] IN (N'source_kind_unclassified', N'owner_undefined', N'owner_is_mikro', N'owner_not_effective', N'account_plan_missing', N'account_unmapped', N'counterparty_code_missing', N'counterparty_unresolved', N'original_not_in_mikro', N'counterparty_role_undetermined') AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 2 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 3 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NOT NULL AND [RejectionReason] IS NULL) OR ([Status] = 4 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: the old state check cannot hold a row waiting with the K1c reason.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[MikroExportRows] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [QueueReason] = N'counterparty_role_undetermined')
                BEGIN
                    THROW 52675, 'Mikro export rows wait with counterparty_role_undetermined; QueueMikroExportRoleUndetermined is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows",
                sql: "([Status] = 1 AND [QueueReason] IS NULL AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 5 AND [QueueReason] IN (N'source_kind_unclassified', N'owner_undefined', N'owner_is_mikro', N'owner_not_effective', N'account_plan_missing', N'account_unmapped', N'counterparty_code_missing', N'counterparty_unresolved', N'original_not_in_mikro') AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 2 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 3 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NOT NULL AND [RejectionReason] IS NULL) OR ([Status] = 4 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NOT NULL)");
        }
    }
}

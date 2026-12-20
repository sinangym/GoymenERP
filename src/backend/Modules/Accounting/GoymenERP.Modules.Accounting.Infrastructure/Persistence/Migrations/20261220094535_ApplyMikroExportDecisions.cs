using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplyMikroExportDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_MikroExportRows_MikroVoucherNo",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.AddColumn<int>(
                name: "AccountingYear",
                schema: "accounting",
                table: "MikroExportRows",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // İP-17 K1b (#1189 7884027915 item 4): existing rows take their accounting date's year before the check is added.
            migrationBuilder.Sql("""
                UPDATE [accounting].[MikroExportRows] SET [AccountingYear] = DATEPART(year, [AccountingDate]);
                """);

            migrationBuilder.CreateTable(
                name: "MikroExportOwnerHistory",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Owner = table.Column<int>(type: "int", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MikroExportOwnerHistory", x => new { x.CompanyId, x.SourceKind, x.Version });
                    table.CheckConstraint("CK_MikroExportOwnerHistory_Record", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([SourceKind]) > 0 AND [Owner] IN (1,2) AND [Version] >= 1 AND [UpdatedBy] <> '00000000-0000-0000-0000-000000000000' AND LEN([Reason]) > 0");
                    table.ForeignKey(
                        name: "FK_MikroExportOwnerHistory_MikroExportOwners_CompanyId_SourceKind",
                        columns: x => new { x.CompanyId, x.SourceKind },
                        principalSchema: "accounting",
                        principalTable: "MikroExportOwners",
                        principalColumns: new[] { "CompanyId", "SourceKind" },
                        onDelete: ReferentialAction.Restrict);
                });

            // İP-17 K1b (item 1): the current owner row is the first history version of its source kind.
            migrationBuilder.Sql("""
                INSERT INTO [accounting].[MikroExportOwnerHistory]
                    ([CompanyId], [SourceKind], [Version], [Owner], [EffectiveFrom], [UpdatedBy], [UpdatedAtUtc], [Reason])
                SELECT [CompanyId], [SourceKind], [Version], [Owner], [EffectiveFrom], [UpdatedBy], [UpdatedAtUtc], [Reason]
                FROM [accounting].[MikroExportOwners];
                """);

            migrationBuilder.CreateIndex(
                name: "UX_MikroExportRows_Year_MikroVoucherNo",
                schema: "accounting",
                table: "MikroExportRows",
                columns: new[] { "CompanyId", "AccountingYear", "MikroVoucherNo" },
                unique: true,
                filter: "[MikroVoucherNo] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MikroExportRows_AccountingYear",
                schema: "accounting",
                table: "MikroExportRows",
                sql: "[AccountingYear] = DATEPART(year, [AccountingDate])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows",
                sql: "([Status] = 1 AND [QueueReason] IS NULL AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 5 AND [QueueReason] IN (N'source_kind_unclassified', N'owner_undefined', N'owner_is_mikro', N'owner_not_effective', N'account_plan_missing', N'account_unmapped', N'counterparty_code_missing', N'counterparty_unresolved', N'original_not_in_mikro') AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 2 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 3 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NOT NULL AND [RejectionReason] IS NULL) OR ([Status] = 4 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: the company-wide unique index cannot come back while one number is used in two years (52673), and
            // the old state check and the dropped history cannot hold a new queue reason or an earlier owner version (52674).
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[MikroExportRows] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [MikroVoucherNo] IS NOT NULL GROUP BY [CompanyId], [MikroVoucherNo] HAVING COUNT(*) > 1)
                BEGIN
                    THROW 52673, 'A Mikro voucher number is used in more than one year; ApplyMikroExportDecisions is not rolled back (forward fix).', 1;
                END;
                IF EXISTS (SELECT 1 FROM [accounting].[MikroExportRows] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [QueueReason] IN (N'counterparty_unresolved', N'original_not_in_mikro'))
                    OR EXISTS (SELECT 1 FROM [accounting].[MikroExportOwnerHistory] AS h WITH (UPDLOCK, HOLDLOCK)
                        WHERE NOT EXISTS (SELECT 1 FROM [accounting].[MikroExportOwners] AS o
                            WHERE o.[CompanyId] = h.[CompanyId] AND o.[SourceKind] = h.[SourceKind] AND o.[Version] = h.[Version]))
                BEGIN
                    THROW 52674, 'Mikro export rows wait with a K1b queue reason or earlier owner versions exist; ApplyMikroExportDecisions is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "MikroExportOwnerHistory",
                schema: "accounting");

            migrationBuilder.DropIndex(
                name: "UX_MikroExportRows_Year_MikroVoucherNo",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MikroExportRows_AccountingYear",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.DropColumn(
                name: "AccountingYear",
                schema: "accounting",
                table: "MikroExportRows");

            migrationBuilder.CreateIndex(
                name: "UX_MikroExportRows_MikroVoucherNo",
                schema: "accounting",
                table: "MikroExportRows",
                columns: new[] { "CompanyId", "MikroVoucherNo" },
                unique: true,
                filter: "[MikroVoucherNo] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MikroExportRows_State",
                schema: "accounting",
                table: "MikroExportRows",
                sql: "([Status] = 1 AND [QueueReason] IS NULL AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 5 AND [QueueReason] IN (N'source_kind_unclassified', N'owner_undefined', N'owner_is_mikro', N'owner_not_effective', N'account_plan_missing', N'account_unmapped', N'counterparty_code_missing') AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 2 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 3 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NOT NULL AND [RejectionReason] IS NULL) OR ([Status] = 4 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NOT NULL)");
        }
    }
}

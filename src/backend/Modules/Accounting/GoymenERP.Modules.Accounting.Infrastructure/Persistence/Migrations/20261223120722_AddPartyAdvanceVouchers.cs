using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPartyAdvanceVouchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.AddColumn<decimal>(
                name: "AdvanceAmount",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Advance",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[AdvanceAmount] IS NULL OR ([DocumentKind] IN (N'party-payment', N'party-cash-receipt') AND [AdvanceAmount] >= 0 AND [AdvanceAmount] <= [DocumentPayable])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[DocumentKind] NOT IN (N'customer-instrument', N'given-instrument', N'party-offset', N'party-offset-reversal', N'party-cash-receipt', N'party-payment', N'employee-advance', N'company-card-spend', N'weighing-difference', N'weighing-difference-reversal', N'advance-allocation') OR ([DocumentVat] = 0 AND [DocumentWithholding] = 0 AND [DocumentPayable] = [DocumentNet] AND [DocumentNet] > 0 AND [FunctionalVat] = 0 AND [FunctionalWithholding] = 0 AND [FunctionalPayable] = [FunctionalNet] AND [FunctionalNet] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance') OR ([Purpose] = N'party-advance' AND [MappingKey] IN (N'customer-advance', N'supplier-advance', N'customer-receivable', N'supplier-payable')) OR ([Purpose] = N'weighing-difference' AND [MappingKey] IN (N'weighing-difference-stock', N'weighing-difference-counter'))) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[PostingAccountMappingRows] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [Purpose] = N'party-advance')
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentAdmissions] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DocumentKind] = N'advance-allocation')
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentVoucherDrafts] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DocumentKind] = N'advance-allocation' OR [AdvanceAmount] IS NOT NULL)
                BEGIN
                    THROW 52687, 'Advance allocations, vouchers with a known advance part or the advance account mapping exist; AddPartyAdvanceVouchers is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Advance",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropColumn(
                name: "AdvanceAmount",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[DocumentKind] NOT IN (N'customer-instrument', N'given-instrument', N'party-offset', N'party-offset-reversal', N'party-cash-receipt', N'party-payment', N'employee-advance', N'company-card-spend', N'weighing-difference', N'weighing-difference-reversal') OR ([DocumentVat] = 0 AND [DocumentWithholding] = 0 AND [DocumentPayable] = [DocumentNet] AND [DocumentNet] > 0 AND [FunctionalVat] = 0 AND [FunctionalWithholding] = 0 AND [FunctionalPayable] = [FunctionalNet] AND [FunctionalNet] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance') OR ([Purpose] = N'weighing-difference' AND [MappingKey] IN (N'weighing-difference-stock', N'weighing-difference-counter'))) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");
        }
    }
}

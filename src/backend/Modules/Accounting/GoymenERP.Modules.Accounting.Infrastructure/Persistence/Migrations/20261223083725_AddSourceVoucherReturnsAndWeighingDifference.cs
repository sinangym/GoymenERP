using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSourceVoucherReturnsAndWeighingDifference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_SourceDocumentVoucherDrafts_Source",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Owner",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.AddColumn<string>(
                name: "ReturnReason",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_SourceDocumentVoucherDrafts_Source",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                columns: new[] { "CompanyId", "SourceDocumentId" },
                unique: true,
                filter: "[Status] <> 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[DocumentKind] NOT IN (N'customer-instrument', N'given-instrument', N'party-offset', N'party-offset-reversal', N'party-cash-receipt', N'party-payment', N'employee-advance', N'company-card-spend', N'weighing-difference', N'weighing-difference-reversal') OR ([DocumentVat] = 0 AND [DocumentWithholding] = 0 AND [DocumentPayable] = [DocumentNet] AND [DocumentNet] > 0 AND [FunctionalVat] = 0 AND [FunctionalWithholding] = 0 AND [FunctionalPayable] = [FunctionalNet] AND [FunctionalNet] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Owner",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "([DocumentKind] IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment') AND [EmployeeId] IS NOT NULL AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] IS NULL) OR ([DocumentKind] IN (N'weighing-difference', N'weighing-difference-reversal') AND [PartyId] IS NULL AND [EmployeeId] IS NULL) OR ([DocumentKind] NOT IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment', N'weighing-difference', N'weighing-difference-reversal') AND [PartyId] IS NOT NULL AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [EmployeeId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Return",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[ReturnReason] IS NULL OR ([Status] = 3 AND LEN([ReturnReason]) > 0 AND [DocumentKind] IN (N'expense-claim-offset', N'expense-claim-payment'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance') OR ([Purpose] = N'weighing-difference' AND [MappingKey] IN (N'weighing-difference-stock', N'weighing-difference-counter'))) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[PostingAccountMappingRows] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [Purpose] = N'weighing-difference')
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentAdmissions] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DocumentKind] IN (N'weighing-difference', N'weighing-difference-reversal'))
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentVoucherDrafts] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DocumentKind] IN (N'weighing-difference', N'weighing-difference-reversal') OR [ReturnReason] IS NOT NULL)
                BEGIN
                    THROW 52670, 'Returned vouchers, weighing-difference documents or their account mapping exist; AddSourceVoucherReturnsAndWeighingDifference is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropIndex(
                name: "UX_SourceDocumentVoucherDrafts_Source",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Owner",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Return",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropColumn(
                name: "ReturnReason",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.CreateIndex(
                name: "UX_SourceDocumentVoucherDrafts_Source",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                columns: new[] { "CompanyId", "SourceDocumentId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[DocumentKind] NOT IN (N'customer-instrument', N'given-instrument', N'party-offset', N'party-offset-reversal', N'party-cash-receipt', N'party-payment', N'employee-advance', N'company-card-spend') OR ([DocumentVat] = 0 AND [DocumentWithholding] = 0 AND [DocumentPayable] = [DocumentNet] AND [DocumentNet] > 0 AND [FunctionalVat] = 0 AND [FunctionalWithholding] = 0 AND [FunctionalPayable] = [FunctionalNet] AND [FunctionalNet] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Owner",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "([DocumentKind] IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment') AND [EmployeeId] IS NOT NULL AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] IS NULL) OR ([DocumentKind] NOT IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment') AND [PartyId] IS NOT NULL AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [EmployeeId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance')) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");
        }
    }
}

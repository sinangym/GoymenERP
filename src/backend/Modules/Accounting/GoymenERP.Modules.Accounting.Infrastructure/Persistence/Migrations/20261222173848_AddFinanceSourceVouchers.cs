using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFinanceSourceVouchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Identity",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceJournalSources_Source",
                schema: "accounting",
                table: "FinanceJournalSources");

            migrationBuilder.AlterColumn<Guid>(
                name: "PartyId",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "EmployeeId",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OwnerProfileId",
                schema: "accounting",
                table: "SourceDocumentAdmissions",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "OwnerProfileVersion",
                schema: "accounting",
                table: "SourceDocumentAdmissions",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "RequestJson",
                schema: "accounting",
                table: "SourceDocumentAdmissions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CostCenterDepartmentId",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ExpenseItemId",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TreasuryAccountId",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[DocumentKind] NOT IN (N'customer-instrument', N'given-instrument', N'party-offset', N'party-offset-reversal', N'party-cash-receipt', N'party-payment', N'employee-advance', N'company-card-spend') OR ([DocumentVat] = 0 AND [DocumentWithholding] = 0 AND [DocumentPayable] = [DocumentNet] AND [DocumentNet] > 0 AND [FunctionalVat] = 0 AND [FunctionalWithholding] = 0 AND [FunctionalPayable] = [FunctionalNet] AND [FunctionalNet] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Identity",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [SourceDocumentId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [SourceActorId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [FinalizedVersion] >= 1 AND [MappingVersion] >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Owner",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "([DocumentKind] IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment') AND [EmployeeId] IS NOT NULL AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] IS NULL) OR ([DocumentKind] NOT IN (N'employee-advance', N'expense-claim-offset', N'expense-claim-payment') AND [PartyId] IS NOT NULL AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [EmployeeId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentAdmissions_OwnerProfile",
                schema: "accounting",
                table: "SourceDocumentAdmissions",
                sql: "([OwnerProfileId] IS NULL AND [OwnerProfileVersion] IS NULL) OR ([OwnerProfileId] IS NOT NULL AND LEN([OwnerProfileId]) > 0 AND [OwnerProfileVersion] IS NOT NULL AND LEN([OwnerProfileVersion]) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentAdmissions_Request",
                schema: "accounting",
                table: "SourceDocumentAdmissions",
                sql: "[RequestJson] IS NULL OR ISJSON([RequestJson]) = 1");

            migrationBuilder.CreateIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                columns: new[] { "CompanyId", "MappingVersion", "Purpose", "MappingKey", "ItemType", "LinePurpose", "IsExport", "VatRateCode", "TreasuryAccountId", "ExpenseItemId", "CostCenterDepartmentId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_FinanceSelector",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'treasury' AND [TreasuryAccountId] IS NOT NULL AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' AND [ExpenseItemId] IS NULL AND [CostCenterDepartmentId] IS NULL) OR ([Purpose] = N'expense-item' AND [ExpenseItemId] IS NOT NULL AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' AND ([CostCenterDepartmentId] IS NULL OR [CostCenterDepartmentId] <> '00000000-0000-0000-0000-000000000000') AND [TreasuryAccountId] IS NULL) OR ([Purpose] NOT IN (N'treasury', N'expense-item') AND [TreasuryAccountId] IS NULL AND [ExpenseItemId] IS NULL AND [CostCenterDepartmentId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance')) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceJournalSources_Source",
                schema: "accounting",
                table: "FinanceJournalSources",
                sql: "[SourceKind] IN (N'finance.expense-payment.recorded.v1', N'finance.cash-transfer.recorded.v1', N'finance.cash-exchange.recorded.v1', N'finance.cash-exchange.book-value-approved.v1', N'finance.manual-receipt.recorded.v1') AND LEN([SourceVersion]) > 0 AND LEN([OwnerProfileId]) > 0 AND LEN([OwnerProfileVersion]) > 0 AND LEN([AmountText]) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[PostingAccountMappingRows] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [Purpose] NOT IN (N'sales-invoice', N'purchase-invoice', N'cost-of-goods-sold')
                            OR [TreasuryAccountId] IS NOT NULL OR [ExpenseItemId] IS NOT NULL OR [CostCenterDepartmentId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentAdmissions] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DocumentKind] NOT IN (N'sales-invoice', N'purchase-invoice', N'sales-return-invoice')
                            OR [RequestJson] IS NOT NULL OR [OwnerProfileId] IS NOT NULL OR [OwnerProfileVersion] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [accounting].[SourceDocumentVoucherDrafts] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DocumentKind] NOT IN (N'sales-invoice', N'purchase-invoice', N'sales-return-invoice') OR [EmployeeId] IS NOT NULL OR [PartyId] IS NULL)
                    OR EXISTS (SELECT 1 FROM [accounting].[FinanceJournalSources] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [SourceKind] = N'finance.manual-receipt.recorded.v1')
                BEGIN
                    THROW 52625, 'Finance source vouchers, their account mapping or frozen waiting content exist; AddFinanceSourceVouchers is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_FinanceAmounts",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Identity",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Owner",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentAdmissions_OwnerProfile",
                schema: "accounting",
                table: "SourceDocumentAdmissions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceDocumentAdmissions_Request",
                schema: "accounting",
                table: "SourceDocumentAdmissions");

            migrationBuilder.DropIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_FinanceSelector",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinanceJournalSources_Source",
                schema: "accounting",
                table: "FinanceJournalSources");

            migrationBuilder.DropColumn(
                name: "EmployeeId",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts");

            migrationBuilder.DropColumn(
                name: "OwnerProfileId",
                schema: "accounting",
                table: "SourceDocumentAdmissions");

            migrationBuilder.DropColumn(
                name: "OwnerProfileVersion",
                schema: "accounting",
                table: "SourceDocumentAdmissions");

            migrationBuilder.DropColumn(
                name: "RequestJson",
                schema: "accounting",
                table: "SourceDocumentAdmissions");

            migrationBuilder.DropColumn(
                name: "CostCenterDepartmentId",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropColumn(
                name: "ExpenseItemId",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropColumn(
                name: "TreasuryAccountId",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.AlterColumn<Guid>(
                name: "PartyId",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceDocumentVoucherDrafts_Identity",
                schema: "accounting",
                table: "SourceDocumentVoucherDrafts",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [SourceDocumentId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [SourceActorId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [FinalizedVersion] >= 1 AND [MappingVersion] >= 1");

            migrationBuilder.CreateIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                columns: new[] { "CompanyId", "MappingVersion", "Purpose", "MappingKey", "ItemType", "LinePurpose", "IsExport", "VatRateCode" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinanceJournalSources_Source",
                schema: "accounting",
                table: "FinanceJournalSources",
                sql: "[SourceKind] IN (N'finance.expense-payment.recorded.v1', N'finance.cash-transfer.recorded.v1', N'finance.cash-exchange.recorded.v1', N'finance.cash-exchange.book-value-approved.v1') AND LEN([SourceVersion]) > 0 AND LEN([OwnerProfileId]) > 0 AND LEN([OwnerProfileVersion]) > 0 AND LEN([AmountText]) > 0");
        }
    }
}

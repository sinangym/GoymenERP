using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingSourceDocumentAdmissionV1Tests
{
    [Theory]
    [InlineData("mikro", AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro)]
    [InlineData("unknown", AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown)]
    [InlineData("undefined-value", AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown)]
    [InlineData("unreadable", AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown)]
    [InlineData("default-port", AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown)]
    [InlineData("no-port", AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown)]
    public async Task An_invoice_the_ERP_does_not_own_is_kept_with_its_content_and_gets_one_draft_only_when_the_record_says_ERP(string state, string reason)
    {
        foreach (var purchase in new[] { false, true })
        {
            var request = purchase ? Purchase() : Valid();
            var harness = new Harness();
            if (purchase) harness.Mappings.ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice;
            harness.Owners = state switch
            {
                "no-port" => null,
                "default-port" => new UndefinedAccountingVoucherOwnerReadPortV1(),
                "unreadable" => new SyntheticVoucherOwner { Unreadable = true },
                _ => new SyntheticVoucherOwner { Kinds = { [request.DocumentKind] = state switch
                    { "mikro" => AccountingVoucherOwnerV1.Mikro, "unknown" => AccountingVoucherOwnerV1.Unknown, _ => (AccountingVoucherOwnerV1)99 } } },
            };

            foreach (var answer in new[] { await harness.AdmitAsync(request), await harness.AdmitAsync(request) })
            {
                Assert.Equal((reason, true, true), (answer.Reason, answer.Retryable, answer.Parked));
            }

            Assert.Empty(await harness.DraftsAsync());
            Assert.NotNull(Assert.Single(await harness.AdmissionsAsync()).RequestJson);

            harness.Owners = new SyntheticVoucherOwner();
            Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await harness.AdmitAsync(request)).Outcome);
            harness.Owners = null;
            Assert.True((await harness.AdmitAsync(request)).IsReplay);
            Assert.Single(await harness.DraftsAsync());
        }
    }

    [Theory]
    [InlineData(AccountingSourceDocumentKindsV1.SalesInvoice, true)]
    [InlineData(AccountingSourceDocumentKindsV1.PurchaseInvoice, true)]
    [InlineData(AccountingSourceDocumentKindsV1.SalesReturnInvoice, true)]
    [InlineData(AccountingSourceDocumentKindsV1.SupplierReturnInvoice, true)]
    [InlineData(AccountingSourceDocumentKindsV1.PartyCashReceipt, false)]
    [InlineData(AccountingSourceDocumentKindsV1.PartyBankReceipt, false)]
    [InlineData(AccountingSourceDocumentKindsV1.PartyPayment, false)]
    [InlineData(AccountingSourceDocumentKindsV1.PartyOffset, false)]
    [InlineData(AccountingSourceDocumentKindsV1.PartyOffsetReversal, false)]
    [InlineData(AccountingSourceDocumentKindsV1.CustomerInstrument, false)]
    [InlineData(AccountingSourceDocumentKindsV1.GivenInstrument, false)]
    [InlineData(AccountingSourceDocumentKindsV1.CompanyCardSpend, false)]
    [InlineData(AccountingSourceDocumentKindsV1.EmployeeAdvance, false)]
    [InlineData(AccountingSourceDocumentKindsV1.ExpenseClaimOffset, false)]
    [InlineData(AccountingSourceDocumentKindsV1.ExpenseClaimPayment, false)]
    [InlineData("stock-class-transfer", true)]
    [InlineData(null, false)]
    public async Task Only_invoices_and_returns_ask_who_makes_their_voucher(string? kind, bool asks)
    {
        Assert.Equal(asks, AccountingVoucherOwnerRulesV1.Asks(kind));
        var reason = await AccountingVoucherOwnerRulesV1.HoldReasonAsync(null, Company, kind!, new DateOnly(2027, 1, 1), CancellationToken.None);
        Assert.Equal(asks ? AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown : null, reason);
    }
}

using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078/AG-080: a card spend and a supplier return are received and held with their content; no side, account or draft. SENTETIK data.</summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private const string Card = "finance.company-card.";
    private static readonly Guid Item = Guid.Parse("a7800000-0000-4000-8000-0000000000e1");

    [Theory]
    [InlineData("spend-recorded.v1", "Expense", null)]
    [InlineData("payable-spend-recorded.v1", "SupplierPayable", null)]
    [InlineData("spend-cancelled.v1", "Expense", "1")]
    public async Task A_card_event_is_held_with_its_content_and_no_account_is_asked(string type, string kind, string? cancels)
    {
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]));

        await new AccountingCompanyCardSpendInboxConsumerV1(rig.Service, Context()).HandleAsync(CardEvent(Card + type, kind, cancels), CancellationToken.None);

        var held = Held(rig);
        Assert.Equal((AccountingSourceDocumentKindsV1.CompanyCardSpend, "card", Treasury, cancels, "250.00"), (held.DocumentKind,
            held.Finance!.TreasuryKind, held.Finance.TreasuryAccountId, held.Finance.ReversesSourceVersion, held.FunctionalTotals.Payable));
        Assert.Equal(kind == "Expense" ? new("Expense", Item, null, null) : new AccountingFinanceCardSpendV1("SupplierPayable", null, Item, Item),
            held.Finance.Card);
        Assert.Empty(rig.Questions);
    }

    [Theory]
    [InlineData("spend-recorded.v1", "SupplierPayable", null)]
    [InlineData("payable-spend-recorded.v1", "Expense", null)]
    [InlineData("spend-cancelled.v1", "Expense", null)]
    [InlineData("spend-recorded.v1", "Expense", "1")]
    [InlineData("spend-recorded.v1", "Other", null)]
    public void A_card_event_that_contradicts_its_own_type_is_refused(string type, string kind, string? cancels) =>
        Assert.Equal("invalid_payload", Assert.Throws<OutboxPermanentFailureException>(() =>
            AccountingCompanyCardSpendInboxConsumerV1.Read(CardEvent(Card + type, kind, cancels), Context())).Code);

    /// <summary>100 USD at 40: the document keeps its own amounts, its lines and its TL amounts.</summary>
    [Theory]
    [InlineData(false, "100", "20")]
    [InlineData(true, "4000", "800")]
    public async Task A_supplier_return_is_held_with_its_lines_under_its_own_document(bool foreign, string net, string vat)
    {
        var rig = new Rig(null);

        await new AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1(rig.Service, Context()).HandleAsync(ReturnEvent(foreign), CancellationToken.None);

        // M-01: no owner is recorded for supplier returns, so that is asked before the posting rule.
        var held = Held(rig, AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown);
        Assert.Equal((AccountingSourceDocumentKindsV1.SupplierReturnInvoice, "100", net), (held.DocumentKind, held.DocumentTotals.Net, held.FunctionalTotals.Net));
        Assert.Equal(new AccountingSourceDocumentLineV1(1, "RawMaterial", "Stock", null, "20", net, vat, "0"), Assert.Single(held.Lines));
        Assert.Equal("SENTETIK-IADE-1", held.OfficialInvoiceNo);
    }

    [Theory]
    [InlineData("\"withholding\":0,\"payable\"", "\"payable\"", "invalid_payload")]
    [InlineData("\"finalizedBy\":\"a7800000-0000-4000-8000-0000000000aa\"", "\"finalizedBy\":\"\"", "finalized_by_missing")]
    public void A_supplier_return_with_a_missing_fact_is_refused(string from, string to, string code)
    {
        var sent = ReturnEvent(foreign: false);
        Assert.Contains(from, sent.PayloadJson, StringComparison.Ordinal);
        Assert.Equal(code, Assert.Throws<OutboxPermanentFailureException>(() => AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1.Read(
            sent with { PayloadJson = sent.PayloadJson.Replace(from, to, StringComparison.Ordinal) }, Context())).Code);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Held(Rig rig,
        string reason = AccountingSourceDocumentAdmissionReasonsV1.PostingRulePending)
    {
        var write = Assert.Single(rig.Writes);
        Assert.Equal((AccountingSourceDocumentAdmissionStatusV1.Waiting, reason),
            (write.Status, write.ReasonCode));
        Assert.Null(write.Draft);
        return AccountingWaitingSourceDocumentV1.Thaw(write.WaitingRequestJson, Company, write.Request.SourceDocumentId)!;
    }

    private static CompanyContext Context()
    {
        var company = new CompanyContext();
        company.Set(Company);
        return company;
    }

    private static WorkInboxEventV1 CardEvent(string type, string kind, string? cancels)
    {
        var id = Guid.NewGuid();
        var expense = kind == "SupplierPayable" ? "null" : $"\"{Item}\"";
        var payable = kind == "SupplierPayable"
            ? $$"""{"openItemId":"{{Item}}","openItemSourceKind":"purchase-invoice","openItemSourceId":"{{Item}}","partyId":"{{Item}}","companyAccountId":"{{Item}}","openItemVersion":"2"}"""
            : "null";
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{Company}}","sourceKind":"company-card-spend","spendId":"a7800000-0000-4000-8000-000000000020",
            "spendVersion":"{{(cancels is null ? 1 : 2)}}","cardId":"{{Treasury}}","cardBankPartyId":"a7800000-0000-4000-8000-000000000003",
            "cardBankCompanyAccountId":"a7800000-0000-4000-8000-000000000004","kind":"{{kind}}","expenseItemId":{{expense}},"payable":{{payable}},
            "money":{"amount":"250.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},"tlEquivalent":{"state":"NotApplicable","amount":"250.00"},
            "economicDay":"2026-12-22","recordedAtUtc":"2026-12-22T09:00:00+00:00","recordedBy":"a7800000-0000-4000-8000-0000000000aa",
            "cancelsSpendVersion":{{(cancels is null ? "null" : $"\"{cancels}\"")}}}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, id, Company, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-corr", null);
    }

    private static WorkInboxEventV1 ReturnEvent(bool foreign)
    {
        var rate = foreign ? "\"rate\":40,\"functionalNet\":4000,\"functionalVat\":800,\"functionalWithholding\":0,\"functionalPayable\":4800," : string.Empty;
        var line = foreign ? ",\"functionalNet\":4000,\"functionalVat\":800,\"functionalWithholding\":0" : string.Empty;
        var json = $$"""
            {"returnInvoiceId":"a7800000-0000-4000-8000-000000000030","version":4,"companyId":"{{Company}}","partyId":"a7800000-0000-4000-8000-000000000003",
            "currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a",{{rate}}"net":100,"vat":20,"withholding":0,"payable":120,"officialDocumentNo":"SENTETIK-IADE-1",
            "officialDocumentDate":"2026-12-22","finalizedBy":"a7800000-0000-4000-8000-0000000000aa",
            "lines":[{"lineNo":1,"itemType":"RawMaterial","linePurpose":"Stock","vatPercent":20,"net":100,"vat":20,"withholding":0{{line}}}]}
            """;
        return new(AccountingSupplierReturnInvoiceFinalizedInboxV1.SourceName, Guid.NewGuid(), Company,
            AccountingSupplierReturnInvoiceFinalizedInboxV1.EventType, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-corr", null);
    }
}

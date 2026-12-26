using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid MovementCash = Guid.Parse("a7800000-0000-4000-8000-0000000000c1");
    private static readonly Guid MovementBank = Guid.Parse("a7800000-0000-4000-8000-0000000000b1");

    /// <summary>
    /// AG-078: a 1,000 cash receipt and a 480,000 bank payment wait with their content, become one draft each when their accounts are
    /// mapped, and stay one draft when the same movement is delivered again under another event id, also twice at once.
    /// </summary>
    [SqlServerFact]
    public async Task A_cash_receipt_and_a_party_payment_wait_for_their_accounts_and_then_become_one_draft_each()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "480000.00");
        Assert.Equal(2, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions
            WHERE Status = 1 AND ReasonCode = N'mapping_pending' AND RequestJson IS NOT NULL AND OwnerProfileId = N'SENTETIK-profile'
            """));

        await ActivateMovementMappingAsync(run);

        await Task.WhenAll(DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00"),
            DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00"));
        Assert.Equal(new Counts(2, 2, 4, 4), await run.CountsAsync(CompanyA));
        Assert.Equal(4, await run.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts d
            JOIN accounting.SourceDocumentVoucherDraftLines l ON l.CompanyId = d.CompanyId AND l.DraftId = d.Id
            WHERE d.Status = 1 AND d.MappingVersion = 2 AND (
                (d.DocumentKind = N'party-cash-receipt' AND l.Amount = 1000 AND
                    ((l.MappingKey = N'cash' AND l.Side = 1 AND l.AccountId = '{Export601}') OR (l.MappingKey = N'party' AND l.Side = 2 AND l.AccountId = '{Receivable120}')))
                OR (d.DocumentKind = N'party-payment' AND l.Amount = 480000 AND
                    ((l.MappingKey = N'bank' AND l.Side = 2 AND l.AccountId = '{Expense770}') OR (l.MappingKey = N'party' AND l.Side = 1 AND l.AccountId = '{Payable320}'))))
            """));
    }

    /// <summary>
    /// AG-078: a row that waited before its content was stored is not offered by an activation. The next delivery of the same movement
    /// stores the content once, another amount does not, and the following activation turns it into one draft.
    /// </summary>
    [SqlServerFact]
    public async Task A_document_that_waited_without_its_content_takes_it_from_the_next_delivery_and_is_then_booked_once()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");
        await run.ExecuteAsync("UPDATE accounting.SourceDocumentAdmissions SET RequestJson = NULL");

        await Assert.ThrowsAnyAsync<Exception>(() => DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1001.00"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE RequestJson IS NOT NULL"));

        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE Status = 1 AND AttemptCount = 2 "
            + "AND ISJSON(RequestJson) = 1"));

        await ActivateMovementMappingAsync(run);
        Assert.Equal(new Counts(1, 1, 2, 3), await run.CountsAsync(CompanyA));
    }

    /// <summary>
    /// AG-078: another cash account, an unknown TL amount and a rejected receipt never become a draft and are held; the same movement with
    /// another amount is refused.
    /// </summary>
    [SqlServerFact]
    public async Task A_movement_without_its_own_account_or_TL_amount_and_a_rejection_are_held_and_a_changed_amount_is_refused()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await ActivateMovementMappingAsync(run);
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");
        await DeliverMovementAsync(run, "receipt", "Cash", Guid.NewGuid(), "10.00", source: Guid.NewGuid());
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "20.00", tl: false);
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00", source: Guid.NewGuid(), reversed: true);

        Assert.Equal(new Counts(4, 1, 2, 4), await run.CountsAsync(CompanyA));
        Assert.Equal(3, await run.ScalarAsync<int>("""
            SELECT COUNT(DISTINCT ReasonCode) FROM accounting.SourceDocumentAdmissions
            WHERE Status = 1 AND RequestJson IS NOT NULL AND ReasonCode IN (N'mapping_pending', N'finance_tl_pending', N'finance_reversal_pending')
            """));
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict, (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "900.00"))).Code);
        Assert.Equal(new Counts(4, 1, 2, 4), await run.CountsAsync(CompanyA));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));
    }

    /// <summary>
    /// FNS-D259: a 100 USD payment waits without a TL amount. When Finance knows 4,200 TL, two people retry at once and one draft of exactly
    /// 4,200 TL is made; another amount, or a changed USD amount, is refused afterwards.
    /// </summary>
    [SqlServerFact]
    public async Task A_foreign_payment_waits_for_its_TL_amount_and_then_becomes_one_draft_of_exactly_that_amount()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "100.00", tl: false, currency: ForeignMovementCurrency);
        Assert.Equal(new Counts(1, 0, 0, 1), await run.CountsAsync(CompanyA));
        var held = AccountingWaitingSourceDocumentV1.Thaw(await run.ScalarAsync<string>("SELECT RequestJson FROM accounting.SourceDocumentAdmissions"),
            CompanyA, await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions"))!;
        var amountOnly = held with { FunctionalTotals = new("4200", "0", "0", "4200") };
        var known = amountOnly with { Finance = amountOnly.Finance! with { Rate = new("42.00", new(2026, 11, 7), "SENTETIK-selling", "settings-rate") } };

        // FNS-D267: the TL amount without its rate books nothing, and the held content does not change.
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending, (await OfferAsync(amountOnly)).Reason);
        Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending, AccountingWaitingSourceDocumentV1.Freeze(held)),
            (await run.ScalarAsync<string>("SELECT ReasonCode FROM accounting.SourceDocumentAdmissions"),
                await run.ScalarAsync<string>("SELECT RequestJson FROM accounting.SourceDocumentAdmissions")));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict,
            (await OfferAsync(known with { DocumentTotals = new("101.00", "0", "0", "101.00") })).Reason);
        await Task.WhenAll(OfferAsync(known), OfferAsync(known));
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await OfferAsync(known)).Outcome);

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Equal((100m, 4200m), (await run.ScalarAsync<decimal>("SELECT DocumentPayable FROM accounting.SourceDocumentVoucherDrafts"),
            await run.ScalarAsync<decimal>("SELECT FunctionalPayable FROM accounting.SourceDocumentVoucherDrafts")));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDraftLines WHERE Amount = 4200"));
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict,
            (await OfferAsync(known with { FunctionalTotals = new("4300", "0", "0", "4300") })).Reason);

        var posted = await ApproveVoucher(run, await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts"), _ => Task.CompletedTask);
        Assert.All(posted.Lines, line => Assert.Equal(("100", "42", "SENTETIK-selling"), (line.Foreign!.Amount, line.Foreign.Rate, line.Foreign.RateType)));
        foreach (var table in new[] { "SourceDocumentVoucherDraftLines", "JournalLines" })
        {
            Assert.Equal(2, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.{table} WHERE ForeignCurrencyId = '{ForeignMovementCurrency}' "
                + "AND ForeignAmount = 100 AND ExchangeRate = 42 AND RateDate = '2026-11-07' AND RateType = N'SENTETIK-selling' AND RateSource = N'settings-rate'"));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE Debit = 4200 AND Credit = 0"));

        async Task<AccountingSourceDocumentAdmissionAnswerV1> OfferAsync(AccountingSourceDocumentAdmissionRequestV1 request)
        {
            AccountingSourceDocumentAdmissionAnswerV1? answer = null;
            await WithAdmissionAsync(run, loseAnswer: false, async (admission, _) => answer = await admission.AdmitAsync(request));
            return answer!;
        }
    }

    private const string ForeignMovementCurrency = "a7800000-0000-4000-8000-0000000000e1";

    /// <summary>
    /// AG-078: the draft is committed but its answer is lost, so the delivery fails. The same event and the same movement under another
    /// event id then add nothing. A card spend and a supplier return are held once, without a draft.
    /// </summary>
    [SqlServerFact]
    public async Task A_lost_answer_after_the_commit_never_makes_a_second_draft_and_documents_without_a_rule_are_held_once()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await ActivateMovementMappingAsync(run);
        var lost = Guid.NewGuid();
        await Assert.ThrowsAsync<TimeoutException>(() =>
            DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00", eventId: lost, loseAnswer: true));
        Assert.Equal(new Counts(1, 1, 2, 1), await run.CountsAsync(CompanyA));

        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00", eventId: lost);
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");
        Assert.Equal(new Counts(1, 1, 2, 1), await run.CountsAsync(CompanyA));

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingCompanyCardSpendInboxConsumerV1(admission, company).HandleAsync(
                new(AccountingFinancePartyMovementEventV1.SourceName, lost, CompanyA, AccountingCompanyCardSpendInboxV1.SpendRecorded, 1, $$"""
                    {"eventId":"{{lost}}","companyId":"{{CompanyA}}","sourceKind":"company-card-spend","spendId":"{{MovementBank}}","spendVersion":"1",
                    "cardId":"{{MovementBank}}","cardBankPartyId":"{{MovementBank}}","cardBankCompanyAccountId":"{{MovementBank}}","kind":"Expense",
                    "expenseItemId":"{{MovementBank}}","payable":null,"money":{"amount":"250.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},
                    "tlEquivalent":{"state":"NotApplicable","amount":"250.00"},"economicDay":"2026-11-08","recordedBy":"a7800000-0000-4000-8000-0000000000aa",
                    "cancelsSpendVersion":null}
                    """, DateTimeOffset.UnixEpoch, "SENTETIK-card", null), CancellationToken.None));
            await WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1(admission, company).HandleAsync(
                new(AccountingSupplierReturnInvoiceFinalizedInboxV1.SourceName, lost, CompanyA, AccountingSupplierReturnInvoiceFinalizedInboxV1.EventType, 1, $$"""
                    {"returnInvoiceId":"{{MovementBank}}","version":1,"companyId":"{{CompanyA}}","partyId":"{{MovementBank}}",
                    "currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a","net":100,"vat":20,"withholding":0,"payable":120,"officialDocumentNo":"SENTETIK-IADE-1",
                    "officialDocumentDate":"2026-11-08","finalizedBy":"a7800000-0000-4000-8000-0000000000aa",
                    "lines":[{"lineNo":1,"itemType":"RawMaterial","linePurpose":"Stock","vatPercent":20,"net":100,"vat":20,"withholding":0}]}
                    """, DateTimeOffset.UnixEpoch, "SENTETIK-return", null), CancellationToken.None));
        }

        // Each is held once with its content. The ERP writes both vouchers here; without that record the return waits for its owner (unit test).
        foreach (var (kind, reason) in new[] { ("company-card-spend", "posting_rule_pending"), ("supplier-return-invoice", "posting_rule_pending") })
        {
            Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = @k", ("@k", kind)),
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = @k AND ReasonCode = @r "
                    + "AND Status = 1 AND RequestJson IS NOT NULL", ("@k", kind), ("@r", reason))));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
    }

    /// <summary>
    /// FNS-D259 (first lock): <c>NotApplicable</c> is a TL movement's own amount. A USD cash receipt whose event says so has no TL
    /// amount: it waits with <c>finance_tl_pending</c> and gets no draft, like a USD payment whose TL equivalent is pending or known in
    /// another state. The same receipt in TL still becomes its one draft of 1000. Synthetic data.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D259_a_USD_party_movement_saying_NotApplicable_waits_for_TL_with_no_draft_and_a_TL_one_still_drafts()
    {
        const string usd = "a7800000-0000-4000-8000-0000000000d1";
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await ActivateMovementMappingAsync(run);

        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00", currency: usd);
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "480.00", currency: usd, tlState: "Pending");
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "480.00", source: Guid.Parse("a7800000-0000-4000-8000-0000000000b2"),
            currency: usd, tlState: "Fixed", tlAmount: "16800.00");

        Assert.Equal(3, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions
            WHERE Status = 1 AND ReasonCode = N'finance_tl_pending' AND VoucherDraftId IS NULL
                AND DocumentKind IN (N'party-cash-receipt', N'party-payment')
            """));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));

        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00", source: Guid.Parse("a7800000-0000-4000-8000-0000000000b3"));
        Assert.Equal(1, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts d
            WHERE d.DocumentKind = N'party-cash-receipt' AND d.CurrencyId = '9e60dcf0-f4bd-5bca-b464-f9a2db98e31a' AND d.FunctionalPayable = 1000
                AND 2 = (SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDraftLines l WHERE l.DraftId = d.Id AND l.Amount = 1000)
            """));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
    }

    private static Task ActivateMovementMappingAsync(Run run) => ActivateMovementMappingAsync(run,
        new { purpose = "treasury", mappingKey = "cash", accountId = Export601, treasuryAccountId = MovementCash },
        new { purpose = "treasury", mappingKey = "bank", accountId = Expense770, treasuryAccountId = MovementBank },
        new { purpose = "party-cash-receipt", mappingKey = "party", accountId = Receivable120 },
        new { purpose = "party-payment", mappingKey = "party", accountId = Payable320 });

    private static async Task ActivateMovementMappingAsync(Run run, params object[] rows)
    {
        using var preparer = run.Client(Preparer);
        using var prepare = Command(HttpMethod.Post, MappingsPath, Key("movement-prepare"));
        prepare.Content = JsonContent.Create(new
        {
            expectedLatestMappingVersion = 1,
            effectiveFrom = "2026-11-01",
            rows,
        });
        using (var prepared = await preparer.SendAsync(prepare))
        {
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        }

        using var checker = run.Client(Checker);
        using var activate = Command(HttpMethod.Post, $"{MappingsPath}/2/activation", Key("movement-activate"));
        activate.Content = JsonContent.Create(new { expectedVersion = 1, expectedActiveMappingVersion = 1 });
        using var activated = await checker.SendAsync(activate);
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
    }

    private static async Task DeliverMovementAsync(Run run, string kind, string treasury, Guid account, string amount, Guid? source = null,
        bool tl = true, bool reversed = false, Guid? eventId = null, bool loseAnswer = false, Guid? reverses = null, string added = "",
        string currency = "9e60dcf0-f4bd-5bca-b464-f9a2db98e31a", string? tlState = null, string? tlAmount = null)
    {
        var id = eventId ?? Guid.NewGuid();
        var sourceId = source ?? (kind == "receipt" ? MovementCash : MovementBank);
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{CompanyA}}","sourceKind":"{{kind}}","sourceId":"{{sourceId}}","sourceVersion":"1",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004",
            "treasury":{"kind":"{{treasury}}","accountId":"{{account}}"},"money":{"amount":"{{amount}}","currencyId":"{{currency}}"},
            "tlEquivalent":{{(tlState is not null ? $$"""{"state":"{{tlState}}","amount":{{(tlAmount is null ? "null" : $"\"{tlAmount}\"")}}}""" : tl ? $$"""{"state":"NotApplicable","amount":"{{amount}}"}""" : """{"state":"Pending","amount":null}""")}},
            "economicDay":"2026-11-08","recordedAtUtc":"2026-11-08T09:00:00+00:00","recordedBy":"a7800000-0000-4000-8000-0000000000aa",
            "profile":{"profileId":"SENTETIK-profile","version":"4"},
            "reversesSourceId":{{(reversed ? $"\"{reverses ?? MovementCash}\"" : "null")}},"reversesSourceVersion":{{(reversed ? "\"1\"" : "null")}}{{added}}}
            """;
        await WithAdmissionAsync(run, loseAnswer, (admission, company) => new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(
            new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA, $"finance.party-{kind}.{(reversed ? "reversed" : "recorded")}.v1", 1,
                json, DateTimeOffset.UnixEpoch, "SENTETIK-movement", null), CancellationToken.None));
    }

    private static async Task WithAdmissionAsync(Run run, bool loseAnswer, Func<IAccountingSourceDocumentAdmissionPortV1, ICompanyContext, Task> deliver)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        IAccountingSourceDocumentAdmissionPortV1 admission = new AccountingSourceDocumentAdmissionServiceV1(
            scope.ServiceProvider.GetRequiredService<IAccountingSourceDocumentAdmissionStoreV1>(),
            scope.ServiceProvider.GetRequiredService<IAccountingPostingAccountMappingResolverV1>(), new HostAuthority(), company,
            scope.ServiceProvider.GetRequiredService<ICorrelationContext>(),
            financeAccounts: scope.ServiceProvider.GetRequiredService<IAccountingFinanceDocumentAccountReaderV1>(), voucherOwners: run.Owners);
        await deliver(loseAnswer ? new LostAnswer(admission) : admission, company);
    }

    /// <summary>The admission commits, then its answer never arrives.</summary>
    private sealed class LostAnswer(IAccountingSourceDocumentAdmissionPortV1 inner) : IAccountingSourceDocumentAdmissionPortV1
    {
        public async Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitAsync(AccountingSourceDocumentAdmissionRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            await inner.AdmitAsync(request, cancellationToken);
            throw new TimeoutException("SENTETIK lost answer");
        }
    }
}

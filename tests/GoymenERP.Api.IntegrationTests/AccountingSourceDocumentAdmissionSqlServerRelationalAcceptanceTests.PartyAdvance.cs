using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D150: advances on their own accounts, on a real SQL Server. All data is SENTETIK.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// 100,000 paid to a supplier, 40,000 of it an advance: bank 100,000 credit, party 60,000 and advance 40,000 debit. Closing 25,000 of
    /// the advance moves it to the party once, also when delivered twice at once; its release is a second document with opposite sides.
    /// </summary>
    [SqlServerFact]
    public async Task An_advance_part_and_its_allocation_and_release_are_booked_once_each_on_the_mapped_accounts()
    {
        await using var run = await StartAdvanceAsync();
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "100000.00", added: Part("supplier-payment", "40000.00"));

        await Task.WhenAll(DeliverAllocationAsync(run, 1), DeliverAllocationAsync(run, 1));
        await DeliverAllocationAsync(run, 2);

        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Equal(7, await run.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts d
            JOIN accounting.SourceDocumentVoucherDraftLines l ON l.CompanyId = d.CompanyId AND l.DraftId = d.Id
            WHERE (d.DocumentKind = N'party-payment' AND d.AdvanceAmount = 40000 AND (
                    (l.MappingKey = N'bank' AND l.Side = 2 AND l.Amount = 100000) OR (l.MappingKey = N'party' AND l.Side = 1 AND l.Amount = 60000)
                    OR (l.MappingKey = N'supplier-advance' AND l.Side = 1 AND l.Amount = 40000 AND l.AccountId = '{Export601}')))
                OR (d.DocumentKind = N'advance-allocation' AND d.AdvanceAmount IS NULL AND l.Amount = 25000 AND (
                    (l.MappingKey = N'supplier-payable' AND l.Side = d.FinalizedVersion AND l.AccountId = '{Payable320}')
                    OR (l.MappingKey = N'supplier-advance' AND l.Side = 3 - d.FinalizedVersion AND l.AccountId = '{Export601}')))
            """));
    }

    /// <summary>
    /// An offset that closed an advance has no voucher of its own, so its approved reversal has nothing to turn around: the row closes in
    /// either order and nobody waits for it. The release books the reverse on the day it was reversed and names the offset's first day.
    /// </summary>
    [SqlServerFact]
    public async Task The_reversal_of_an_offset_booked_by_its_allocation_closes_in_either_order_and_the_release_is_booked_on_its_own_day()
    {
        await using var run = await StartAdvanceAsync();
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "100000.00", added: Part("supplier-payment", "60000.00"));
        Guid reversedFirst = Guid.Parse("a7800000-0000-4000-8000-0000000000b1"), allocatedFirst = Guid.Parse("a7800000-0000-4000-8000-0000000000b9");
        var events = new[] { reversedFirst, allocatedFirst }.Select(offset => PartyOffsetReversal(Guid.NewGuid(), offset, Guid.NewGuid(), "1")).ToArray();

        await Reverse(events[0]);
        Assert.Equal("WaitingOriginal", (await ListedPartyAsync(run, events[0].EventId, AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind)).Status);
        Assert.Equal("finance_reversal_pending", Assert.Single(await Waiting(run, CompanyA)).ReasonCode);
        await DeliverAllocationAsync(run, 1);
        await DeliverAllocationAsync(run, 1, allocation: allocatedFirst);
        await Reverse(events[1]);
        await Reverse(events[0]);

        foreach (var sent in events)
            Assert.Equal(("NoOriginalJournal", (Guid?)null), await ListedPartyAsync(run, sent.EventId, AccountingFinanceRejectionReversalInboxV1.PartyOffsetKind));
        Assert.Empty(await Waiting(run, CompanyA));
        Assert.Equal((2, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE ProposalId IS NULL"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals")));

        await DeliverAllocationAsync(run, 2, releasedOn: "2026-11-20");
        await DeliverAllocationAsync(run, 2, allocation: allocatedFirst);
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var vouchers = await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListAsync();
        DateOnly first = new(2026, 11, 8), released = new(2026, 11, 20);
        Assert.Equal([(reversedFirst, 1L, first, (DateOnly?)null), (reversedFirst, 2L, released, first), (allocatedFirst, 1L, first, null), (allocatedFirst, 2L, first, first)],
            vouchers.Where(row => row.DocumentKind == AccountingSourceDocumentKindsV1.AdvanceAllocation).OrderBy(row => row.InvoiceId).ThenBy(row => row.FinalizedVersion)
                .Select(row => (row.InvoiceId, row.FinalizedVersion, row.DocumentDate, row.OffsetDay)));

        async Task Reverse(WorkInboxEventV1 sent)
        {
            await WithAdmissionAsync(run, loseAnswer: false, (admission, company) =>
                new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(sent, CancellationToken.None));
            await DeliverPartyReversalAsync(run, sent);
        }
    }

    /// <summary>Nobody chose what the payment is for: no voucher, a visible waiting row. Its allocation waits for that voucher too.</summary>
    [SqlServerFact]
    public async Task A_payment_without_a_chosen_purpose_and_an_allocation_without_its_advance_voucher_wait_visibly()
    {
        await using var run = await StartAdvanceAsync();
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "100000.00", added: Part("unspecified", null));
        await DeliverAllocationAsync(run, 1);

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Equal(["advance_source_pending", "payment_purpose_pending"], (await Waiting(run, CompanyA)).Select(row => row.ReasonCode).Order());
    }

    /// <summary>FNS-D263: the advance has its voucher, yet the money beyond it closes nothing on 340/159; it is stored and waits.</summary>
    [SqlServerFact]
    public async Task An_allocation_of_money_beyond_a_returned_advance_is_kept_waiting_and_books_nothing()
    {
        await using var run = await StartAdvanceAsync();
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "100000.00", added: Part("supplier-payment", "40000.00"));
        await DeliverAllocationAsync(run, 1, "advance-refund-excess");

        var waiting = Assert.Single(await Waiting(run, CompanyA));
        Assert.Equal(("advance-allocation", "advance_refund_excess_pending"), (waiting.DocumentKind, waiting.ReasonCode));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
    }

    /// <summary>
    /// A bank receipt with a known advance is held with every account mapped, and the path of the person who prepares a receipt's voucher
    /// answers no rule for it: that path would credit all of it to the party. Finance is not even read.
    /// </summary>
    [SqlServerFact]
    public async Task A_bank_receipt_with_a_known_advance_is_held_and_its_prepared_voucher_path_is_closed()
    {
        await using var run = await StartAdvanceAsync();
        await DeliverMovementAsync(run, "receipt", "Bank", MovementBank, "10000.00", source: MovementCash, added: Part("customer-receipt", "2500.00"));

        var waiting = Assert.Single(await Waiting(run, CompanyA));
        Assert.Equal(("party-bank-receipt", "advance_rule_pending", null), (waiting.DocumentKind, waiting.ReasonCode, waiting.OriginalVoucher));
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-advance", null, SourceChannels.Web, null, null);
        var rules = new FinanceNormalJournalRuleResolverV1(scope.ServiceProvider.GetRequiredService<AccountingDbContext>(),
            new ApprovedNormalJournalSourceBindingCatalogV1([]), new NoPackageKind(),
            scope.ServiceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>(), OwnerRead.Create<IManualReceiptService>(null),
            null, null, company, new MovementPerson(Guid.NewGuid()), correlation);
        var held = await rules.AnswerAsync(CompanyA, MovementCash, NormalJournalSourceKindsV1.RecordedManualReceipt, "1", "SENTETIK-profile", "4",
            SettingsCurrencyIdentitiesV1.TurkishLira, CancellationToken.None);
        Assert.Equal((null, "advance_rule_pending"), (held.Rule, held.WaitingReason));

        // Another receipt is not held: it goes on to Finance's own read, which this seam refuses.
        await Assert.ThrowsAsync<NotSupportedException>(() => rules.AnswerAsync(CompanyA, MovementBank, NormalJournalSourceKindsV1.RecordedManualReceipt,
            "1", "SENTETIK-profile", "4", SettingsCurrencyIdentitiesV1.TurkishLira, CancellationToken.None));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
    }

    [SqlServerFact]
    public async Task A_bank_receipt_without_a_TL_amount_waits_in_sight_and_its_preparation_is_refused()
    {
        await using var run = await StartAdvanceAsync();
        await DeliverMovementAsync(run, "receipt", "Bank", MovementBank, "1000.00", source: MovementCash, tl: false);
        await DeliverMovementAsync(run, "receipt", "Bank", MovementBank, "2000.00", source: MovementBank);

        var waiting = Assert.Single(await Waiting(run, CompanyA));
        Assert.Equal(("party-bank-receipt", "finance_tl_pending", null), (waiting.DocumentKind, waiting.ReasonCode, waiting.OriginalVoucher));
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-foreign", null, SourceChannels.Web, null, null);
        var rules = new FinanceNormalJournalRuleResolverV1(scope.ServiceProvider.GetRequiredService<AccountingDbContext>(),
            new ApprovedNormalJournalSourceBindingCatalogV1([]), new NoPackageKind(),
            scope.ServiceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>(), OwnerRead.Create<IManualReceiptService>(null),
            null, null, company, new MovementPerson(Guid.NewGuid()), correlation);
        var held = await rules.AnswerAsync(CompanyA, MovementCash, NormalJournalSourceKindsV1.RecordedManualReceipt, "1", "SENTETIK-profile", "4",
            SettingsCurrencyIdentitiesV1.TurkishLira, CancellationToken.None);
        Assert.Equal((null, "finance_tl_pending"), (held.Rule, held.WaitingReason));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
    }

    [SqlServerFact]
    public async Task The_party_advance_migrations_Down_passes_with_an_old_payment_and_refuses_while_a_known_advance_part_exists()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await ActivateMovementMappingAsync(run);
        var guard = Assert.IsType<SqlOperation>(new AddPartyAdvanceVouchers().DownOperations[0]).Sql;
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "480000.00");
        await run.ExecuteAsync(guard);

        await run.ExecuteAsync("UPDATE accounting.SourceDocumentVoucherDrafts SET AdvanceAmount = 0");
        Assert.Equal(52687, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() =>
            run.ExecuteAsync("UPDATE accounting.SourceDocumentVoucherDrafts SET AdvanceAmount = 480000.01"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE AdvanceAmount = 0"));

        await run.ExecuteAsync("UPDATE accounting.SourceDocumentVoucherDrafts SET AdvanceAmount = NULL");
        await DeliverAllocationAsync(run, 1);
        Assert.Equal(52687, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    private static async Task<Run> StartAdvanceAsync()
    {
        var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await ActivateMovementMappingAsync(run,
            new { purpose = "treasury", mappingKey = "bank", accountId = Expense770, treasuryAccountId = MovementBank },
            new { purpose = "party-payment", mappingKey = "party", accountId = Payable320 },
            new { purpose = "party-advance", mappingKey = "supplier-advance", accountId = Export601 },
            new { purpose = "party-advance", mappingKey = "supplier-payable", accountId = Payable320 });
        return run;
    }

    private static string Part(string purpose, string? advance) =>
        $",\"purpose\":\"{purpose}\"" + (advance is null ? "" : $",\"advanceAmount\":\"{advance}\"");

    private static async Task DeliverAllocationAsync(Run run, int version, string direction = "supplier-advance", Guid? allocation = null,
        string? releasedOn = null)
    {
        var id = Guid.NewGuid();
        var json = $$"""
            {"eventId":"{{id}}","companyId":"{{CompanyA}}","allocationId":"{{allocation?.ToString() ?? "a7800000-0000-4000-8000-0000000000b1"}}","allocationVersion":{{version}},
            "source":{"kind":"payment","id":"{{MovementBank}}","version":1},"direction":"{{direction}}",
            "openItemId":"a7800000-0000-4000-8000-0000000000b2","invoiceId":null,"partyId":"a7800000-0000-4000-8000-000000000003",
            "companyAccountId":"a7800000-0000-4000-8000-000000000004","money":{"amount":"25000.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},
            "tlEquivalent":{"state":"NotApplicable","amount":"25000.00"},"economicDay":"2026-11-08","recordedAtUtc":"2026-11-08T09:00:00+00:00",
            "recordedBy":"a7800000-0000-4000-8000-0000000000aa","reason":null,"releasesAllocationId":null{{(releasedOn is null ? "" : $",\"releasedOn\":\"{releasedOn}\"")}}}
            """;
        await WithAdmissionAsync(run, false, (admission, company) => new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(
            new(AccountingFinancePartyMovementEventV1.SourceName, id, CompanyA,
                version == 1 ? AccountingAdvanceAllocationEventV1.Applied : AccountingAdvanceAllocationEventV1.Released, 1, json,
                DateTimeOffset.UnixEpoch, "SENTETIK-allocation", null), CancellationToken.None));
    }
}

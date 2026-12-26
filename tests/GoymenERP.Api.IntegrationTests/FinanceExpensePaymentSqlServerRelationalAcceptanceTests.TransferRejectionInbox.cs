using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9b end to end on real SQL Server and the real host composition, for the two transfer counter events: Finance's own
/// rejection of a recorded same-currency virman (<c>finance.cash-transfer.rejection-reversed.v1</c>) and of a recorded
/// currency exchange with an approved book value (<c>finance.cash-exchange.rejection-reversed.v1</c>) writes the event to the
/// Finance outbox; the Work dispatcher (invoked by the test only, <c>Enabled = false</c>) hands it to the registered
/// <see cref="AccountingFinanceRejectionReversalInboxConsumerV1"/>. Exactly one rejection row per original and one reversal
/// proposal per posted original; a second dispatch and a direct redelivery add nothing; no reversal journal is written.
/// Accounting's posted originals and their posted Finance drafts are seeded (synthetic accounts). Finance actors are user
/// ids, as Accounting reads them (FNS-D237). SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    private static readonly Guid InboxRecorder = Guid.Parse("ae9b0000-0000-4000-8000-000000000001");
    private static readonly Guid InboxRejecter = Guid.Parse("ae9b0000-0000-4000-8000-000000000002");
    private static readonly Guid InboxReversalChecker = Guid.Parse("ae9b0000-0000-4000-8000-000000000003");
    private static readonly Guid InboxAccountant = Guid.Parse("ae9b0000-0000-4000-8000-000000000004");

    [SqlServerFact]
    public async Task Virman_rejection_event_reaches_accounting_through_the_dispatcher_as_one_proposal_and_a_redelivery_adds_nothing()
    {
        await using var run = await Run.StartAsync();
        var (period, day) = await InboxOpenBusinessMonthAsync(run);
        var virman = await InboxRecordedVirmanAsync(run, "inbox-virman");
        var journal = await InboxPostOriginalAsync(run, virman.Id, period, day);
        await InboxRejectTransferAsync(run, virman, "inbox-virman-reject");

        var counter = await InboxCounterEventAsync(run, virman.Id, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed);
        var reversalOn = await InboxReversalDayAsync(run, virman.Id);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));

        var dispatcher = InboxDispatcher(run);
        Assert.True((await dispatcher.RunOnceAsync(default)).Delivered >= 1);
        await AssertOne();
        Assert.Equal(1, await InboxDeliveriesAsync(run, counter, WorkOutboxDeliveryStatus.Delivered));

        // Dispatch again (the cursor has passed the event) and redeliver the persisted event to the registered consumer.
        await dispatcher.RunOnceAsync(default);
        await InboxRedeliverAsync(run, counter);
        await AssertOne();
        Assert.Equal(1, await InboxDeliveriesAsync(run, counter, null));

        async Task AssertOne()
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals f JOIN accounting.JournalReversalProposals p "
                + "ON p.CompanyId=f.CompanyId AND p.Id=f.ProposalId WHERE f.CompanyId=@c AND f.EventId=@e AND f.SourceKind=N'cash-transfer' "
                + "AND f.SourceId=@s AND f.ParentEventId IS NULL AND f.Status=@proposed AND f.RejectedBy=@x AND f.RecordedBy=@r "
                + "AND f.ReversalOn=@d AND p.SourceJournalId=@j AND p.Status=1 AND p.ProposedByUserId=@x AND p.AccountingDate=@d",
                ("@c", CompanyA), ("@e", counter), ("@s", virman.Id), ("@proposed", (int)AccountingFinanceRejectionReversalStatusV1.Proposed),
                ("@x", InboxRejecter), ("@r", InboxRecorder), ("@j", journal), ("@d", reversalOn.ToDateTime(TimeOnly.MinValue))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Kind=2"));
        }
    }

    [SqlServerFact]
    public async Task Exchange_rejection_event_reaches_accounting_through_the_dispatcher_as_one_book_value_proposal_and_a_redelivery_adds_nothing()
    {
        // FNS-D221/D223/D226: recording an exchange alone is not postable, so the exchange's own row has no original
        // (NoOriginalJournal, no proposal); the approved book value Finance turned around is its own row with its own proposal.
        await using var run = await Run.StartAsync();
        var (period, day) = await InboxOpenBusinessMonthAsync(run);
        var (exchange, bookValue) = await InboxRecordedExchangeAsync(run, "inbox-exchange");
        var journal = await InboxPostOriginalAsync(run, bookValue, period, day);
        await InboxRejectTransferAsync(run, exchange, "inbox-exchange-reject");

        var counter = await InboxCounterEventAsync(run, exchange.Id, FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed);
        var reversalOn = await InboxReversalDayAsync(run, exchange.Id);
        var bookValueRow = AccountingStore.BookValueRowId(counter, bookValue);

        var dispatcher = InboxDispatcher(run);
        Assert.True((await dispatcher.RunOnceAsync(default)).Delivered >= 1);
        await AssertOne();
        Assert.Equal(1, await InboxDeliveriesAsync(run, counter, WorkOutboxDeliveryStatus.Delivered));

        await dispatcher.RunOnceAsync(default);
        await InboxRedeliverAsync(run, counter);
        await AssertOne();
        Assert.Equal(1, await InboxDeliveriesAsync(run, counter, null));

        async Task AssertOne()
        {
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'cash-exchange' "
                + "AND SourceId=@s AND ParentEventId IS NULL AND Status=@none AND ProposalId IS NULL AND RejectedBy=@x AND RecordedBy=@r",
                ("@c", CompanyA), ("@e", counter), ("@s", exchange.Id),
                ("@none", (int)AccountingFinanceRejectionReversalStatusV1.NoOriginalJournal), ("@x", InboxRejecter), ("@r", InboxRecorder)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals f JOIN accounting.JournalReversalProposals p "
                + "ON p.CompanyId=f.CompanyId AND p.Id=f.ProposalId WHERE f.CompanyId=@c AND f.EventId=@b AND f.ParentEventId=@e "
                + "AND f.SourceKind=N'cash-exchange-book-value' AND f.SourceId=@v AND f.Status=@proposed AND f.RejectedBy=@x "
                + "AND f.RecordedBy=@r AND p.SourceJournalId=@j AND p.Status=1 AND p.ProposedByUserId=@x AND p.AccountingDate=@d",
                ("@c", CompanyA), ("@b", bookValueRow), ("@e", counter), ("@v", bookValue),
                ("@proposed", (int)AccountingFinanceRejectionReversalStatusV1.Proposed), ("@x", InboxRejecter), ("@r", InboxRecorder),
                ("@j", journal), ("@d", reversalOn.ToDateTime(TimeOnly.MinValue))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Kind=2"));
        }
    }

    /// <summary>
    /// The fixed synthetic rejection instant of every transfer rejection in these facts: the expense payment's record-first
    /// decision instant (2026-12-15 09:00 UTC, 12:00 in Europe/Istanbul), so Finance dates every reversal on
    /// <see cref="RecordFirstRejectionDay"/> whatever the calendar says and both modules see the same December 2026.
    /// </summary>
    private static readonly DateTimeOffset InboxRejectedAt = RecordFirstDecidedAt;

    /// <summary>The month before the fixed rejection day (November 2026), for the facts whose original is posted earlier.</summary>
    private static readonly DateOnly InboxPreviousMonthStart = new(2026, 11, 1);

    /// <summary>The fixed rejection day (<see cref="RecordFirstRejectionDay"/>, the day Finance dates the reversal on) and its open month.</summary>
    private static async Task<(Guid Period, DateOnly Day)> InboxOpenBusinessMonthAsync(Run run)
    {
        var day = RecordFirstRejectionDay;
        var start = new DateOnly(day.Year, day.Month, 1);
        return (await InboxOpenPeriodAsync(run, start, start.AddMonths(1).AddDays(-1)), day);
    }

    /// <summary>An open Accounting period through the real maker/checker period store (synthetic actors).</summary>
    private static async Task<Guid> InboxOpenPeriodAsync(Run run, DateOnly start, DateOnly end)
    {
        await using var scope = OpenCarry(run, CarryChecker);
        await scope.Db.Database.MigrateAsync();
        var id = Guid.NewGuid();
        var (proposed, _) = await scope.Store.ProposePeriodAsync(id, start, end, CarryMaker,
            CarryMetadata(CarryMaker, AccountingPermissionManifestV1.PeriodsPropose));
        await scope.Store.ApprovePeriodAsync(id, proposed.Version, CarryChecker,
            CarryMetadata(CarryChecker, AccountingPermissionManifestV1.PeriodsApprove));
        return id;
    }

    /// <summary>One posted synthetic journal and the posted Finance normal draft of <paramref name="sourceId"/> that names it.</summary>
    private static async Task<Guid> InboxPostOriginalAsync(Run run, Guid sourceId, Guid period, DateOnly day)
    {
        Guid journal;
        await using (var scope = OpenCarry(run, CarryChecker))
        {
            // kural: a journal that is not in TL states the rate of every line; without it the store writes nothing.
            var foreign = new AccountingForeignAmountV1(Currency, 100m, 40m, day, "SENTETIK", "settings-rate");
            var posted = await scope.Store.ReceiveAsync(new PostingRequest("SENTETIK-inbox-consumer", "SENTETIK-inbox-" + sourceId.ToString("N"),
                Guid.NewGuid(), new SourceReference(CompanyA, Guid.NewGuid(), "SENTETIK-transfer"), "SENTETIK-rule-1", Currency,
                new PostingDates(day, day, null, new DateTimeOffset(day.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero)),
                [
                    new ProposedLine("SENTETIK-debit", new AccountRef(CompanyA, Guid.NewGuid()), PostingSide.Debit, 100m),
                    new ProposedLine("SENTETIK-credit", new AccountRef(CompanyA, Guid.NewGuid()), PostingSide.Credit, 100m),
                ]), period, CarryMetadata(CarryChecker, "SENTETIK.accounting.post"), [foreign, foreign], CancellationToken.None);
            Assert.Equal(PostingOutcomeKind.Posted, posted.Kind);
            journal = posted.Journal!.Id;
        }

        await InboxSeedDraftAsync(run, sourceId, journal, period, day);
        return journal;
    }

    /// <summary>
    /// A synthetic Finance normal draft of the source, dated on <paramref name="day"/>: posted as the given journal when a
    /// period is given (its id is the journal's), else a bare draft row that only the S9a WaitingOriginal read sees.
    /// </summary>
    private static Task InboxSeedDraftAsync(Run run, Guid sourceId, Guid id, Guid? period, DateOnly day) => run.ExecuteAsync(
        "INSERT INTO accounting.NormalJournalDrafts (Id, CompanyId, Status, Version, ContentHash, PreparedByUserId, PreparedAtUtc, " +
        "ApprovedByUserId, ApprovedAtUtc, PeriodId, PostedJournalId, Consumer, MessageId, SourceId, PostingPurpose, PostingRuleVersion, " +
        "CurrencyId, TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, AccountPlanSourceVersion, AccountPlanSourceSha256, " +
        "AccountPlanApprovedByUserId, AccountPlanApprovedAtUtc, PostingRuleApprovedByUserId, PostingRuleApprovedAtUtc, CreatedAtUtc, UpdatedAtUtc) " +
        "VALUES (@id, @c, 2, 1, REPLICATE('A',64), @maker, SYSUTCDATETIME(), @approver, SYSUTCDATETIME(), @period, @id, N'SENTETIK', " +
        "@message, @source, N'SENTETIK-transfer', N'1', @currency, @day, @day, NULL, SYSUTCDATETIME(), N'1', REPLICATE('B',64), " +
        "@maker, SYSUTCDATETIME(), @maker, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME())",
        ("@id", id), ("@c", CompanyA), ("@maker", CarryMaker), ("@approver", CarryChecker), ("@period", (object?)period ?? DBNull.Value),
        ("@message", "SENTETIK-" + id.ToString("N")), ("@source", sourceId), ("@currency", Currency),
        ("@day", day.ToDateTime(TimeOnly.MinValue)));

    /// <summary>
    /// A recorded same-currency virman to a new bank, recorded by <see cref="InboxRecorder"/>; it waits for approval. Without
    /// <paramref name="funded"/> it comes from a new bank funded here (the run's one opening: its keys are fixed).
    /// </summary>
    private static async Task<CashTransferView> InboxRecordedVirmanAsync(Run run, string name, Guid? funded = null)
    {
        var from = funded ?? await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK " + name + " A");
        var to = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK " + name + " B");
        if (funded is null) await run.FundBankAsync(from, "500");
        return await run.RecordVirmanAsync(from, to, "100.00", name, InboxRecorder.ToString("D"));
    }

    /// <summary>A recorded currency exchange (recorded by <see cref="InboxRecorder"/>) and its approved book value id.</summary>
    private static async Task<(CashTransferView Exchange, Guid BookValue)> InboxRecordedExchangeAsync(Run run, string key)
    {
        var recorded = await run.RecordBookValueExchangeAsync(key, InboxRecorder.ToString("D"));
        CashExchangeBookValueViewV1 approved;
        await using (var maker = run.OpenBookValue("SENTETIK-book-maker"))
            approved = (await maker.Service.ProposeAsync(maker.Context, Key(key + "-book"), BookRequest(recorded), default)).Resource!;
        await using (var checker = run.OpenBookValue("SENTETIK-book-checker"))
            approved = (await checker.Service.DecideAsync(checker.Context, Key(key + "-book-approve"),
                new(approved.Id, "1", true, null), default)).Resource!;
        Assert.Equal(CashExchangeBookValueStatusV1.Approved, approved.Status);
        return (recorded, approved.Id);
    }

    /// <summary>
    /// Finance's real rejection of the recorded transfer by <see cref="InboxRejecter"/> (another person), decided at the fixed
    /// <see cref="InboxRejectedAt"/>.
    /// </summary>
    private static async Task InboxRejectTransferAsync(Run run, CashTransferView transfer, string key)
    {
        await using var checker = run.OpenTransferApprovals(InboxRejecter.ToString("D"), clock: new FixedRecordFirstClock(InboxRejectedAt));
        var result = await checker.Service.RejectAsync(checker.Context, Key(key),
            new(transfer.Id, transfer.Version, "SENTETIK yanlis hesap"), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
    }

    private static Task<Guid> InboxCounterEventAsync(Run run, Guid aggregate, string eventType) => run.ScalarAsync<Guid>(
        "SELECT Id FROM finance.OutboxMessages WHERE AggregateId=@id AND EventType=@t", ("@id", aggregate), ("@t", eventType));

    /// <summary>The reversal day Finance stored with the rejection (the company business day of the decision).</summary>
    private static async Task<DateOnly> InboxReversalDayAsync(Run run, Guid transfer) => DateOnly.FromDateTime(await run.ScalarAsync<DateTime>(
        "SELECT ReversalOccurredOn FROM finance.CashTransferDecisions WHERE TransferId=@t AND Decision=3", ("@t", transfer)));

    /// <summary>
    /// The Work dispatcher over the real host's sources and consumers; manual invocation only, never enabled by configuration.
    /// The planned opening order is admission first, then the dispatcher, so this helper opens the Accounting admission switch
    /// of the test host before it hands out the dispatcher: while that switch is closed C's hold (bd11b706) does not read
    /// <c>finance.outbox.v1</c> at all, and the closed-switch behaviour has its own fact (RejectionReversalDispatch, phase (a)).
    /// </summary>
    private static WorkOutboxDispatcher InboxDispatcher(Run run)
    {
        run.Factory.Services.GetRequiredService<IOptionsMonitor<GoymenERP.Api.AccountingRuntime.AccountingInvoiceJournalHostOptions>>()
            .CurrentValue.InboxAdmissionEnabled = true;
        return new(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                Enabled = false, BatchSize = 50, MaxAttempts = 3, InitialBackoff = TimeSpan.FromSeconds(1),
                MaxBackoff = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
            }), TimeProvider.System, NullLogger<WorkOutboxDispatcher>.Instance);
    }

    /// <summary>The rejection consumer's delivery rows of the message (any status when <paramref name="status"/> is null).</summary>
    private static Task<int> InboxDeliveriesAsync(Run run, Guid message, WorkOutboxDeliveryStatus? status) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n AND MessageId=@m AND (@s IS NULL OR Status=@s)",
        ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", message),
        ("@s", status is { } value ? (object)(int)value : DBNull.Value));

    /// <summary>Hands the persisted Finance event, read by the registered source, to the registered rejection consumer again.</summary>
    private static async Task InboxRedeliverAsync(Run run, Guid message)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var source = Assert.Single(scope.ServiceProvider.GetServices<IOutboxSourceV1>(),
            item => item.SourceName == AccountingFinanceRejectionReversalInboxV1.SourceName);
        var envelope = Assert.Single(await source.ReadAfterAsync(null, 50, default), item => item.MessageId == message);
        var consumer = Assert.Single(scope.ServiceProvider.GetServices<IOutboxConsumerV1>(),
            item => item.ConsumerName == AccountingFinanceRejectionReversalInboxV1.ConsumerName);
        await consumer.HandleAsync(envelope, default);
    }

    /// <summary>
    /// The real Accounting store over the host's scoped context, with a synthetic General Manager limit far above any amount
    /// here and the journal currency as the company's one TRY candidate, so the manager's approval posts the reversal.
    /// </summary>
    private static AccountingStore InboxReversalStore(IServiceProvider provider)
    {
        var company = provider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        return new AccountingStore(provider.GetRequiredService<AccountingDbContext>(), company,
            provider.GetRequiredService<IAuditEventCollector>(), TimeProvider.System,
            new AccountingAmountScaleVerifier(new SyntheticSettings(CompanyA)),
            generalManagerLimits: new InboxGmLimit(), generalManagerCurrencies: new InboxCurrencies());
    }

    private static async Task<AccountingJournalReversalProposalV1> InboxApproveReversalAsync(Run run, Guid proposal, Guid checker)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        return await InboxReversalStore(scope.ServiceProvider).ApproveAndReverseAsync(proposal, 1, checker, _ => Task.CompletedTask,
            CarryMetadata(checker, AccountingJournalReversalPermissionNamesV1.Approve));
    }

    /// <summary>The accountant's S9a-2 proposal for a waiting rejection (open period and date chosen by the accountant).</summary>
    private static async Task<AccountingFinanceRejectionViewV1> InboxAccountantProposesAsync(Run run, Guid eventId, Guid period, DateOnly day)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        return await InboxReversalStore(scope.ServiceProvider).ProposeFinanceRejectionReversalAsync(eventId,
            new(Guid.NewGuid(), period, day, day, null, "SENTETIK muhasebe secimi"), InboxAccountant, _ => Task.CompletedTask,
            CarryMetadata(InboxAccountant, AccountingJournalReversalPermissionNamesV1.Propose));
    }

    private sealed class InboxGmLimit : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, 9_999_999_999m, 1));
    }

    private sealed class InboxCurrencies : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(Currency, "TRY", "SENTETIK TL")]);
    }
}

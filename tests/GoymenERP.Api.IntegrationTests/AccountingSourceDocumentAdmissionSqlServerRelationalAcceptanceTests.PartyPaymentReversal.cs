using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9p on real SQL Server: a Finance party payment reversal (envelopes built to the shared reader's contract, the outbox row
/// written the way the Finance producer writes it) becomes exactly one reversal journal through the finance-rejection
/// reversal consumer, while the admission keeps the same event as <c>finance_reversal_pending</c> without a draft. SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid PartyOriginalRecorder = Guid.Parse("a7900000-0000-4000-8000-0000000000aa");
    private static readonly Guid PartyReverser = Guid.Parse("a7900000-0000-4000-8000-0000000000ab");
    private static readonly DateOnly PartyReversalDay = new(2026, 11, 12);

    [SqlServerFact]
    public async Task Party_payment_reversal_of_a_posted_original_posts_one_reversal_excludes_reverser_and_recorder_and_keeps_the_admission_pending()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        var guard = Assert.IsType<SqlOperation>(new AddFinancePartyReversals().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (original, journal) = await PostedOriginalPaymentAsync(run);
        var reversal = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var envelope = PartyPaymentReversal(eventId, original, reversal);

        // Both Accounting consumers receive the event: the admission holds it, only the reversal consumer turns it around.
        await WithAdmissionAsync(run, loseAnswer: false, (admission, company) =>
            new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(envelope, CancellationToken.None));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND DocumentKind=N'party-payment' AND InvoiceId=@r " +
            "AND Status=1 AND ReasonCode=N'finance_reversal_pending' AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@r",
            ("@c", CompanyA), ("@r", reversal)));
        var proposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'party-payment' " +
            "AND SourceId=@o AND OriginalSourceVersion=1 AND ReversalSourceId=@r AND ReversalSourceVersion=1 AND Status=3 " +
            "AND RejectedBy=@x AND RecordedBy=@x AND OriginalRecordedBy=@by",
            ("@c", CompanyA), ("@e", eventId), ("@o", original), ("@r", reversal), ("@x", PartyReverser), ("@by", PartyOriginalRecorder));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND SourceJournalId=@j AND ProposedByUserId=@x " +
            "AND AccountingDate=@d AND Status=1", ("@c", CompanyA), ("@p", proposal), ("@j", journal), ("@x", PartyReverser),
            ("@d", PartyReversalDay.ToDateTime(TimeOnly.MinValue))));
        var pending = Assert.Single(await PartyLinksAsync(run, reversal));
        Assert.Equal((original, 1L, "Proposed", (Guid?)proposal, "Pending", (Guid?)null),
            (pending.ReversesSourceId, pending.ReversesSourceVersion, pending.Status, pending.ProposalId, pending.ProposalStatus, pending.ReversalJournalId));

        foreach (var excluded in new[] { PartyReverser, PartyOriginalRecorder })
        {
            var refused = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => ApproveSourceReversal(run, proposal, excluded));
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, refused.Code);
        }
        var reversed = await ApproveSourceReversal(run, proposal, ReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j",
            ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM (SELECT AccountId FROM accounting.JournalLines WHERE CompanyId=@c AND JournalId IN (@j,@r) " +
            "GROUP BY AccountId HAVING SUM(Debit-Credit)<>0) net", ("@c", CompanyA), ("@j", journal), ("@r", reversed.ReversalJournalId!.Value)));
        var approved = Assert.Single(await PartyLinksAsync(run, reversal, Guid.NewGuid()));
        Assert.Equal(("Approved", reversed.ReversalJournalId), (approved.ProposalStatus, approved.ReversalJournalId));
        // The admission's row of the reversal is still the same pending row: nothing was written to it.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND InvoiceId=@r AND Status=1 " +
            "AND ReasonCode=N'finance_reversal_pending' AND VoucherDraftId IS NULL", ("@c", CompanyA), ("@r", reversal)));

        var kept = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52623, kept.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Party_payment_reversal_before_its_original_waits_visibly_leaves_the_draft_untouched_and_the_voucher_approval_proposes_once()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        var original = Guid.NewGuid();
        var reversal = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var envelope = PartyPaymentReversal(eventId, original, reversal);

        // Not admitted yet, then a draft: the reversal waits for its original and is listed.
        await DeliverPartyReversalAsync(run, envelope);
        await DeliverOriginalPaymentAsync(run, original);
        var draft = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@o AND Status=1",
            ("@c", CompanyA), ("@o", original));
        var rowVersion = await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@d",
            ("@c", CompanyA), ("@d", draft));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(rowVersion, await run.ScalarAsync<byte[]>("SELECT RowVersion FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@d",
            ("@c", CompanyA), ("@d", draft)));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var listed = Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionStoreV1>().ListFinanceRejectionsAsync(),
                x => x.EventId == eventId);
            Assert.Equal(("WaitingOriginal", "party-payment", original, (Guid?)null), (listed.Status, listed.SourceKind, listed.SourceId, listed.ProposalId));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));

        var posted = await ApproveVoucher(run, draft, _ => Task.CompletedTask);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals f JOIN accounting.JournalReversalProposals p ON p.CompanyId=f.CompanyId AND p.Id=f.ProposalId " +
            "WHERE f.CompanyId=@c AND f.EventId=@e AND f.Status=3 AND f.OriginalRecordedBy=@by AND p.SourceJournalId=@j AND p.Status=1 " +
            "AND p.ProposedByUserId=@x AND p.AccountingDate=@d",
            ("@c", CompanyA), ("@e", eventId), ("@by", PartyOriginalRecorder), ("@j", posted.JournalId!.Value), ("@x", PartyReverser),
            ("@d", PartyReversalDay.ToDateTime(TimeOnly.MinValue))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND Id=@d AND Status=2 AND JournalId=@d",
            ("@c", CompanyA), ("@d", draft)));
        await DeliverPartyReversalAsync(run, envelope);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Party_payment_reversals_queued_before_dispatch_lost_answers_redeliveries_and_new_event_ids_keep_one_row_and_one_proposal_each()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        await using (var finance = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                         sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema)).Options, CompanyContextOf(CompanyA)))
            await finance.Database.MigrateAsync();
        var (lostOriginal, _) = await PostedOriginalPaymentAsync(run);
        var (queuedOriginal, _) = await PostedOriginalPaymentAsync(run);
        var lost = PartyPaymentReversal(Guid.NewGuid(), lostOriginal, Guid.NewGuid());
        var queuedReversal = Guid.NewGuid();
        var queued = PartyPaymentReversal(Guid.NewGuid(), queuedOriginal, queuedReversal);

        // The row commits, then the answer is lost: the delivery fails and is retried later by the dispatcher.
        await Assert.ThrowsAsync<TimeoutException>(() => DeliverPartyReversalAsync(run, lost, loseAnswer: true));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));

        // Both events sit in Finance's outbox (as the producer writes them) before any dispatch. The admission's own inbox gate is
        // open too, so the same dispatch also hands both events to the admission, which holds them as pending.
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        foreach (var message in new[] { lost, queued }) await QueueFinanceOutboxAsync(run, message);
        var dispatcher = new WorkOutboxDispatcher(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                // Manual test invocation only; no hosted service, no configuration or production activation.
                Enabled = false, BatchSize = 50, MaxAttempts = 3, InitialBackoff = TimeSpan.FromSeconds(1),
                MaxBackoff = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
            }), TimeProvider.System, NullLogger<WorkOutboxDispatcher>.Instance);
        await dispatcher.RunOnceAsync(default);
        await dispatcher.RunOnceAsync(default);
        foreach (var message in new[] { lost, queued })
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM work.OutboxDeliveries WHERE CompanyId=@c AND ConsumerName=@n AND MessageId=@m AND Status=@s",
                ("@c", CompanyA), ("@n", AccountingFinanceRejectionReversalInboxV1.ConsumerName), ("@m", message.EventId),
                ("@s", (int)WorkOutboxDeliveryStatus.Delivered)));

        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND DocumentKind=N'party-payment' AND Status=1 " +
            "AND ReasonCode=N'finance_reversal_pending' AND VoucherDraftId IS NULL", ("@c", CompanyA)));

        // A direct redelivery and the same movement republished under a new event id replay.
        await DeliverPartyReversalAsync(run, queued);
        await DeliverPartyReversalAsync(run, PartyPaymentReversal(Guid.NewGuid(), queuedOriginal, queuedReversal));

        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND SourceKind=N'party-payment' AND Status=3", ("@c", CompanyA)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e", ("@c", CompanyA), ("@e", queued.EventId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Party_payment_reversal_of_another_version_waits_for_review_and_on_a_closed_day_waits_for_the_accountants_open_period()
    {
        await using var run = await Run.StartAsync(withMapping: true); await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        var (versioned, _) = await PostedOriginalPaymentAsync(run);
        var (closedDay, journal) = await PostedOriginalPaymentAsync(run);

        var review = PartyPaymentReversal(Guid.NewGuid(), versioned, Guid.NewGuid(), originalVersion: "2");
        await DeliverPartyReversalAsync(run, review);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=4 AND ProposalId IS NULL " +
            "AND OriginalSourceVersion=2", ("@c", CompanyA), ("@e", review.EventId)));

        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE accounting.Periods SET Status=2, ClosedByUserId=@u, ClosedAtUtc=SYSUTCDATETIME(), Version=Version+1, UpdatedAtUtc=SYSUTCDATETIME() " +
            "WHERE CompanyId=@c AND StartsOn='2026-11-01'; SELECT @@ROWCOUNT;", ("@u", VoucherChecker), ("@c", CompanyA)));
        var waiting = PartyPaymentReversal(Guid.NewGuid(), closedDay, Guid.NewGuid());
        await DeliverPartyReversalAsync(run, waiting);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=2 AND ProposalId IS NULL " +
            "AND OriginalRecordedBy=@by", ("@c", CompanyA), ("@e", waiting.EventId), ("@by", PartyOriginalRecorder)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c", ("@c", CompanyA)));
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var listed = await scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionStoreV1>().ListFinanceRejectionsAsync();
            Assert.Equal(AccountingStore.PartyOriginalVersionReviewReason, Assert.Single(listed, x => x.EventId == review.EventId).ReviewReason);
            Assert.Equal("WaitingPeriod", Assert.Single(listed, x => x.EventId == waiting.EventId).Status);
        }

        var december = Guid.NewGuid();
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var periods = scope.ServiceProvider.GetRequiredService<IAccountingPeriodStore>();
            var maker = Request(CompanyA).SourceActorId;
            var (created, _) = await periods.ProposePeriodAsync(december, new(2026, 12, 1), new(2026, 12, 31), maker, VoucherMetadata(maker));
            await periods.ApprovePeriodAsync(december, created.Version, VoucherChecker, VoucherMetadata(VoucherChecker));
        }
        var chosen = new DateOnly(2026, 12, 3);
        var view = await ProposeFinanceRejectionOnSql(run, CompanyA, waiting.EventId, null, december, chosen);
        Assert.Equal("Proposed", view.Status);
        await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() => ApproveSourceReversal(run, view.ProposalId!.Value, PartyOriginalRecorder));
        var reversed = await ApproveSourceReversal(run, view.ProposalId!.Value, ReversalChecker);
        Assert.Equal(AccountingJournalReversalProposalStatusV1.Approved, reversed.Status);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j AND PeriodId=@p",
            ("@c", CompanyA), ("@j", journal), ("@p", december)));
    }

    /// <summary>One Finance payment (1,000 by bank) admitted as a draft and approved by the voucher checker: its id and journal.</summary>
    private static async Task<(Guid Original, Guid Journal)> PostedOriginalPaymentAsync(Run run)
    {
        var original = Guid.NewGuid();
        await DeliverOriginalPaymentAsync(run, original);
        var draft = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId=@c AND InvoiceId=@o AND Status=1",
            ("@c", CompanyA), ("@o", original));
        var posted = await ApproveVoucher(run, draft, _ => Task.CompletedTask);
        return (original, posted.JournalId!.Value);
    }

    private static Task DeliverOriginalPaymentAsync(Run run, Guid original) =>
        WithAdmissionAsync(run, loseAnswer: false, (admission, company) => new AccountingFinancePartyMovementInboxConsumerV1(admission, company).HandleAsync(
            PartyPaymentEvent(Guid.NewGuid(), AccountingFinancePartyMovementEventV1.PaymentRecorded, original, null, "1", new DateOnly(2026, 11, 8),
                PartyOriginalRecorder), CancellationToken.None));

    private static WorkInboxEventV1 PartyPaymentReversal(Guid eventId, Guid original, Guid reversal, string originalVersion = "1") =>
        PartyPaymentEvent(eventId, AccountingFinancePartyMovementEventV1.PaymentReversed, reversal, original, originalVersion, PartyReversalDay, PartyReverser);

    /// <summary>A party payment event exactly as the shared reader reads it (Finance's published V1 keys).</summary>
    private static WorkInboxEventV1 PartyPaymentEvent(Guid eventId, string eventType, Guid sourceId, Guid? reverses, string reversesVersion,
        DateOnly day, Guid recordedBy)
    {
        var json = $$"""
            {"eventId":"{{eventId}}","companyId":"{{CompanyA}}","sourceKind":"payment","sourceId":"{{sourceId}}","sourceVersion":"1",
            "partyId":"a7800000-0000-4000-8000-000000000003","companyAccountId":"a7800000-0000-4000-8000-000000000004",
            "treasury":{"kind":"Bank","accountId":"{{MovementBank}}"},"money":{"amount":"1000.00","currencyId":"9e60dcf0-f4bd-5bca-b464-f9a2db98e31a"},
            "tlEquivalent":{"state":"NotApplicable","amount":"1000.00"},"economicDay":"{{day:yyyy-MM-dd}}","recordedAtUtc":"{{day:yyyy-MM-dd}}T09:00:00+00:00",
            "recordedBy":"{{recordedBy}}","profile":{"profileId":"SENTETIK-profile","version":"4"},
            "reversesSourceId":{{(reverses is { } id ? $"\"{id}\"" : "null")}},"reversesSourceVersion":{{(reverses is null ? "null" : $"\"{reversesVersion}\"")}}}
            """;
        return new(AccountingFinancePartyMovementEventV1.SourceName, eventId, CompanyA, eventType, 1, json,
            new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), "SENTETIK-party-reversal", null);
    }

    private static async Task DeliverPartyReversalAsync(Run run, WorkInboxEventV1 envelope, bool loseAnswer = false)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var store = scope.ServiceProvider.GetRequiredService<IAccountingFinanceRejectionReversalStoreV1>();
        await new AccountingFinanceRejectionReversalInboxConsumerV1(loseAnswer ? new LostPartyAnswer(store) : store, company)
            .HandleAsync(envelope, CancellationToken.None);
    }

    /// <summary>The Finance producer's row: event id, company, source (reversal id, version 1), type, schema 1, payload, time, correlation.</summary>
    private static async Task QueueFinanceOutboxAsync(Run run, WorkInboxEventV1 envelope) => Assert.Equal(1, await run.ScalarAsync<int>(
        "INSERT INTO finance.OutboxMessages (Id, CompanyId, AggregateId, AggregateVersion, EventType, SchemaVersion, PayloadJson, OccurredAtUtc, " +
        "CorrelationId, CausationId) VALUES (@id, @c, JSON_VALUE(@p, '$.sourceId'), 1, @t, 1, @p, @at, @corr, NULL); SELECT @@ROWCOUNT;",
        ("@id", envelope.EventId), ("@c", envelope.CompanyId), ("@t", envelope.EventType), ("@p", envelope.PayloadJson), ("@at", envelope.OccurredAtUtc),
        ("@corr", envelope.CorrelationId)));

    private static async Task<IReadOnlyList<AccountingFinancePartyReversalLinkV1>> PartyLinksAsync(Run run, params Guid[] reversals)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<IAccountingFinancePartyReversalLinkReaderV1>().ReadPartyReversalLinksAsync(reversals);
    }

    private static CompanyContext CompanyContextOf(Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return context;
    }

    /// <summary>The rejection row commits, then its answer never arrives.</summary>
    private sealed class LostPartyAnswer(IAccountingFinanceRejectionReversalStoreV1 inner) : IAccountingFinanceRejectionReversalStoreV1
    {
        public async Task<AccountingFinanceRejectionReversalStatusV1> AcceptAsync(AccountingFinanceRejectionV1 rejection,
            CancellationToken cancellationToken = default)
        {
            await inner.AcceptAsync(rejection, cancellationToken);
            throw new TimeoutException("SENTETIK lost answer");
        }
    }
}

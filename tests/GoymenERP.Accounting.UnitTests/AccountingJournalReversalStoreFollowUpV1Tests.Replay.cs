using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9b / FNS-D227/D229: the one-time re-read of Finance's outbox through the read-only source port, over the real consumer
/// and store (in-memory provider; the SQL Server suite covers the same paths on real SQL).
/// </summary>
public sealed partial class AccountingJournalReversalStoreFollowUpV1Tests
{
    [Fact]
    public async Task The_rejection_re_read_hands_every_stored_rejection_event_once_records_completion_and_a_second_run_reads_nothing_again()
    {
        var book = await Book.CreateAsync();
        var outbox = new FakeFinanceOutbox();
        var journals = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            var journal = await book.PostDistinctSourceAsync($"s9b-replay-{index}");
            var transfer = Guid.NewGuid();
            await book.SeedDraftAsync(transfer, postedJournalId: journal.Id);
            journals.Add(journal.Id);
            outbox.Add(book.Company, FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
                FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false)));
            if (index < 2) outbox.Add(book.Company, Unrelated(book.Company));
        }
        await using var host = book.ReplayHost(outbox, [book.Company]);

        var first = await host.Replay.RunOnceAsync(2, CancellationToken.None);

        Assert.Equal((1, 1, 0, 5, 3, 0), (first.Companies, first.Completed, first.Failed, first.Read, first.Handled, first.Refused));
        Assert.True(first.AllCompleted);
        Assert.Equal(3, await book.RejectionCountAsync());
        Assert.Equal(3, await book.ProposalCountAsync());
        foreach (var journal in journals) Assert.Equal(1, await book.ProposalsOfJournalAsync(journal));
        var replay = await book.ReplayRowAsync(book.Company);
        Assert.Equal(("p0005", 5, 3, 0), (replay!.Position, replay.ReadCount, replay.HandledCount, replay.RefusedCount));
        Assert.NotNull(replay.CompletedAtUtc);
        Assert.Equal(1, book.Audit.CountFor(book.Company));

        var second = await host.Replay.RunOnceAsync(2, CancellationToken.None);
        Assert.Equal((1, 0, 0), (second.Completed, second.Read, second.Handled));
        Assert.Equal("p0005", outbox.LastAfter);
        Assert.Equal(3, await book.ProposalCountAsync());
        Assert.Equal(replay.CompletedAtUtc, (await book.ReplayRowAsync(book.Company))!.CompletedAtUtc);
        Assert.Equal(1, book.Audit.CountFor(book.Company));
    }

    [Fact]
    public async Task The_rejection_re_read_interrupted_part_way_resumes_from_its_stored_page_loses_no_event_and_doubles_none()
    {
        var book = await Book.CreateAsync();
        var outbox = new FakeFinanceOutbox();
        var journals = new List<Guid>();
        for (var index = 0; index < 5; index++)
        {
            var journal = await book.PostDistinctSourceAsync($"s9b-interrupt-{index}");
            var transfer = Guid.NewGuid();
            await book.SeedDraftAsync(transfer, postedJournalId: journal.Id);
            journals.Add(journal.Id);
            outbox.Add(book.Company, FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
                FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false)));
        }
        var faults = new ReplayFaults { FailAdvanceNumber = 2 };
        await using var host = book.ReplayHost(outbox, [book.Company], faults);

        // Run 1: page 2 is handled but the process "crashes" before its progress is stored.
        var crashed = await host.Replay.RunOnceAsync(2, CancellationToken.None);
        Assert.Equal((1, 0), (crashed.Failed, crashed.Completed));
        var afterCrash = await book.ReplayRowAsync(book.Company);
        Assert.Equal("p0002", afterCrash!.Position);
        Assert.Null(afterCrash.CompletedAtUtc);
        Assert.Equal(4, await book.RejectionCountAsync());

        // Run 2: cancelled while reading the third page; nothing is recorded as complete.
        using (var cancel = new CancellationTokenSource())
        {
            outbox.CancelWhenAfter = ("p0004", cancel);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Replay.RunOnceAsync(2, cancel.Token));
        }
        outbox.CancelWhenAfter = null;
        var afterCancel = await book.ReplayRowAsync(book.Company);
        Assert.Equal("p0004", afterCancel!.Position);
        Assert.Null(afterCancel.CompletedAtUtc);

        // Run 3: completes; every event once, one proposal per journal, completion recorded once.
        var done = await host.Replay.RunOnceAsync(2, CancellationToken.None);
        Assert.True(done.AllCompleted);
        Assert.Equal(5, await book.RejectionCountAsync());
        Assert.Equal(5, await book.ProposalCountAsync());
        foreach (var journal in journals) Assert.Equal(1, await book.ProposalsOfJournalAsync(journal));
        var final = await book.ReplayRowAsync(book.Company);
        Assert.Equal("p0005", final!.Position);
        Assert.NotNull(final.CompletedAtUtc);
        Assert.Equal(1, book.Audit.CountFor(book.Company));
        Assert.True((await host.Replay.RunOnceAsync(2, CancellationToken.None)).AllCompleted);
        Assert.Equal(1, book.Audit.CountFor(book.Company));
    }

    [Fact]
    public async Task A_rejection_event_delivered_by_the_dispatcher_and_by_the_re_read_in_either_order_keeps_one_row_and_one_proposal_per_original()
    {
        var book = await Book.CreateAsync();
        var outbox = new FakeFinanceOutbox();
        var virmanJournal = await book.PostDistinctSourceAsync("s9b-both-virman");
        var transfer = Guid.NewGuid();
        await book.SeedDraftAsync(transfer, postedJournalId: virmanJournal.Id);
        var virman = FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false));
        var bookValueJournal = await book.PostDistinctSourceAsync("s9b-both-exchange");
        var exchangeTransfer = Guid.NewGuid();
        var bookValueId = Guid.NewGuid();
        await book.SeedDraftAsync(bookValueId, postedJournalId: bookValueJournal.Id);
        var exchange = FinanceTransferRejectionEventsV1.Exchange(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(book.Company, exchangeTransfer, Recorder, Rejecter, RejectionDay, exchange: true),
            FinanceTransferRejectionEventsV1.BookValue(book.Company, bookValueId, exchangeTransfer));
        outbox.Add(book.Company, virman);
        outbox.Add(book.Company, exchange);
        await using var host = book.ReplayHost(outbox, [book.Company]);

        // The dispatcher delivered the virman first; the re-read delivers both; then the dispatcher delivers the exchange.
        await book.HandleAsync(virman);
        Assert.True((await host.Replay.RunOnceAsync(10, CancellationToken.None)).AllCompleted);
        await book.HandleAsync(exchange);
        await book.HandleAsync(virman);

        Assert.Equal(3, await book.RejectionCountAsync());
        Assert.Equal(2, await book.ProposalCountAsync());
        Assert.Equal(1, await book.ProposalsOfJournalAsync(virmanJournal.Id));
        Assert.Equal(1, await book.ProposalsOfJournalAsync(bookValueJournal.Id));
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.Proposed, (await book.RejectionRowAsync(virman.EventId)).Status);
        Assert.Equal((int)AccountingFinanceRejectionReversalStatusV1.Proposed,
            (await book.RejectionRowAsync(AccountingStore.BookValueRowId(exchange.EventId, bookValueId))).Status);
        var replay = await book.ReplayRowAsync(book.Company);
        Assert.Equal((2, 2, 0), (replay!.ReadCount, replay.HandledCount, replay.RefusedCount));
    }

    [Fact]
    public async Task The_rejection_re_read_walks_only_active_companies_hands_each_company_only_its_own_events_and_records_refusals_without_stopping()
    {
        var book = await Book.CreateAsync();
        var outbox = new FakeFinanceOutbox();
        var pending = Guid.NewGuid();
        var empty = Guid.NewGuid();
        var journal = await book.PostSourceAsync("SENTETIK-company-own");
        var transfer = Guid.NewGuid();
        await book.SeedDraftAsync(transfer, postedJournalId: journal.Id);
        var foreignEvent = FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(empty, Guid.NewGuid(), Recorder, Rejecter, RejectionDay, exchange: false));
        var broken = FinanceTransferRejectionEventsV1.Envelope(Guid.NewGuid(), book.Company,
            AccountingFinanceRejectionReversalInboxV1.CashTransferRejectionReversed, "{\"eventId\":\"not-a-guid\"}");
        // A source that wrongly hands another company's event in this company's page: the consumer refuses it.
        outbox.Add(book.Company, foreignEvent);
        outbox.Add(book.Company, broken);
        outbox.Add(book.Company, FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(book.Company, transfer, Recorder, Rejecter, RejectionDay, exchange: false)));
        outbox.Add(pending, FinanceTransferRejectionEventsV1.Virman(Guid.NewGuid(),
            FinanceTransferRejectionEventsV1.Transfer(pending, Guid.NewGuid(), Recorder, Rejecter, RejectionDay, exchange: false)));
        await using var host = book.ReplayHost(outbox, [book.Company, pending, empty], setupPending: [pending]);

        var summary = await host.Replay.RunOnceAsync(10, CancellationToken.None);

        Assert.Equal((2, 2, 0, 3, 1, 2), (summary.Companies, summary.Completed, summary.Failed, summary.Read, summary.Handled, summary.Refused));
        Assert.Equal(1, await book.RejectionCountAsync());
        var own = await book.ReplayRowAsync(book.Company);
        Assert.Equal((3, 1, 2), (own!.ReadCount, own.HandledCount, own.RefusedCount));
        Assert.Equal(1, book.Audit.CountFor(foreignEvent.EventId));
        Assert.Equal(1, book.Audit.CountFor(broken.EventId));
        var emptyRow = await book.ReplayRowAsync(empty);
        Assert.Equal((0, (string?)null), (emptyRow!.ReadCount, emptyRow.Position));
        Assert.NotNull(emptyRow.CompletedAtUtc);
        Assert.Null(await book.ReplayRowAsync(pending));
        Assert.Equal(0, await book.RejectionCountAsync(empty));
        Assert.DoesNotContain(pending, outbox.ReadCompanies);
    }

    [Fact]
    public async Task A_re_read_progress_move_from_a_stale_position_is_refused_and_changes_nothing()
    {
        var book = await Book.CreateAsync();
        await using (var scope = book.Open(Maker))
            await scope.Store.AdvanceReplayAsync(book.Company, null, "p0002", 2, 0, [], reachedEnd: false);

        await using (var scope = book.Open(Maker))
            await Assert.ThrowsAsync<AccountingFinanceRejectionReplayRaceException>(() =>
                scope.Store.AdvanceReplayAsync(book.Company, null, "p0004", 2, 0, [], reachedEnd: true));
        var row = await book.ReplayRowAsync(book.Company);
        Assert.Equal(("p0002", 2, (DateTimeOffset?)null), (row!.Position, row.ReadCount, row.CompletedAtUtc));
    }

    private static WorkInboxEventV1 Unrelated(Guid companyId) => FinanceTransferRejectionEventsV1.Envelope(Guid.NewGuid(), companyId,
        "finance.cash-transfer.recorded.v1", "{}");

    private sealed class ReplayFaults
    {
        public int FailAdvanceNumber { get; set; }
        public int Advances;
    }

    private sealed class FailingReplayStore(IAccountingFinanceRejectionReplayStoreV1 inner, ReplayFaults faults)
        : IAccountingFinanceRejectionReplayStoreV1
    {
        public Task<AccountingFinanceRejectionReplayStateV1> ReadReplayAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            inner.ReadReplayAsync(companyId, cancellationToken);

        public Task AdvanceReplayAsync(Guid companyId, string? expectedPosition, string? nextPosition, int read, int handled,
            IReadOnlyList<AccountingFinanceRejectionReplayRefusalV1> refused, bool reachedEnd, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref faults.Advances) == faults.FailAdvanceNumber)
                throw new InvalidOperationException("SENTETIK crash before the page's progress is stored.");
            return inner.AdvanceReplayAsync(companyId, expectedPosition, nextPosition, read, handled, refused, reachedEnd, cancellationToken);
        }
    }

    /// <summary>A Finance outbox per company, ordered by position "p0001"…; it reads only the ambient company's bucket.</summary>
    private sealed class FakeFinanceOutbox
    {
        private readonly List<(Guid Owner, OutboxMessageEnvelopeV1 Message)> items = [];
        public string? LastAfter { get; private set; }
        public List<Guid> ReadCompanies { get; } = [];
        public (string After, CancellationTokenSource Cancel)? CancelWhenAfter { get; set; }

        public void Add(Guid owner, WorkInboxEventV1 e) => items.Add((owner, new OutboxMessageEnvelopeV1(e.SourceName, e.EventId,
            e.CompanyId, e.EventType, e.Version, e.PayloadJson, e.OccurredAtUtc, e.CorrelationId, e.CausationId,
            "p" + (items.Count(x => x.Owner == owner) + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture))));

        public IReadOnlyList<OutboxMessageEnvelopeV1> Read(Guid company, string? after, int max, CancellationToken token)
        {
            LastAfter = after;
            ReadCompanies.Add(company);
            if (CancelWhenAfter is { } cancel && cancel.After == after)
            {
                cancel.Cancel.Cancel();
                token.ThrowIfCancellationRequested();
            }
            return [.. items.Where(x => x.Owner == company && (after is null || string.CompareOrdinal(x.Message.Position, after) > 0))
                .Select(x => x.Message).Take(max)];
        }
    }

    private sealed class FakeFinanceSource(FakeFinanceOutbox outbox, ICompanyContext company) : IOutboxSourceV1
    {
        public string SourceName => AccountingFinanceRejectionReversalInboxV1.SourceName;

        public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken) =>
            Task.FromResult(outbox.Read(company.CompanyId, afterPosition, maxCount, cancellationToken));
    }

    private sealed class FixedDirectory(IReadOnlyList<Guid> companies) : IOutboxCompanyDirectoryV1
    {
        public Task<IReadOnlyList<Guid>> ListCompanyIdsAsync(CancellationToken cancellationToken) => Task.FromResult(companies);
    }

    private sealed class FixedLifecycle(IReadOnlySet<Guid> setupPending) : ICompanyLifecycleReadPortV1
    {
        public Task<CompanyLifecycleViewV1?> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<CompanyLifecycleViewV1?>(new(companyId,
                setupPending.Contains(companyId) ? CompanyLifecycleStateV1.SetupPending : CompanyLifecycleStateV1.Active, true, 1));
    }

    private sealed class ReplayHost(ServiceProvider provider, AccountingFinanceRejectionReplayV1 replay) : IAsyncDisposable
    {
        public AccountingFinanceRejectionReplayV1 Replay { get; } = replay;
        public ValueTask DisposeAsync() => provider.DisposeAsync();
    }

    private sealed partial class Book
    {
        public ReplayHost ReplayHost(FakeFinanceOutbox outbox, IReadOnlyList<Guid> companies, ReplayFaults? faults = null,
            IReadOnlyList<Guid>? setupPending = null)
        {
            var services = new ServiceCollection();
            services.AddScoped<ICompanyContext, CompanyContext>();
            services.AddSingleton<IOutboxCompanyDirectoryV1>(new FixedDirectory(companies));
            services.AddSingleton<ICompanyLifecycleReadPortV1>(new FixedLifecycle(new HashSet<Guid>(setupPending ?? [])));
            services.AddScoped<IOutboxSourceV1>(provider => new FakeFinanceSource(outbox, provider.GetRequiredService<ICompanyContext>()));
            services.AddScoped(provider => new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
                .UseInMemoryDatabase(database, root)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options, provider.GetRequiredService<ICompanyContext>()));
            services.AddScoped(provider => new AccountingStore(provider.GetRequiredService<AccountingDbContext>(),
                provider.GetRequiredService<ICompanyContext>(), Audit, new FixedTimeProvider(Now),
                new AccountingAmountScaleVerifier(SyntheticSettings.Scale(Company, 2))));
            services.AddScoped<IAccountingFinanceRejectionReversalStoreV1>(provider => provider.GetRequiredService<AccountingStore>());
            services.AddScoped<IAccountingFinanceRejectionReplayStoreV1>(provider => faults is null
                ? provider.GetRequiredService<AccountingStore>()
                : new FailingReplayStore(provider.GetRequiredService<AccountingStore>(), faults));
            services.AddScoped<AccountingFinanceRejectionReversalInboxConsumerV1>();
            var provider = services.BuildServiceProvider();
            return new ReplayHost(provider, new AccountingFinanceRejectionReplayV1(provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<AccountingFinanceRejectionReplayV1>.Instance));
        }

        public Task<int> ProposalsOfJournalAsync(Guid journalId) =>
            ReadAsync(dbContext => dbContext.JournalReversalProposals.CountAsync(x => x.SourceJournalId == journalId));

        public async Task<AccountingFinanceRejectionReplayRow?> ReplayRowAsync(Guid companyId)
        {
            var context = new CompanyContext();
            context.Set(companyId);
            await using var dbContext = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
                .UseInMemoryDatabase(database, root).Options, context);
            return await dbContext.FinanceRejectionReplays.AsNoTracking().SingleOrDefaultAsync();
        }

        public async Task<int> RejectionCountAsync(Guid companyId)
        {
            var context = new CompanyContext();
            context.Set(companyId);
            await using var dbContext = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
                .UseInMemoryDatabase(database, root).Options, context);
            return await dbContext.FinanceRejectionReversals.CountAsync();
        }
    }
}

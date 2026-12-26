using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9b / FNS-D220/D221/D223/D227/D229 on real SQL Server: virman and exchange rejections (the book value part row and its
/// checks), the one-time re-read's progress and idempotency, and the forward-fix Down guard (THROW 52620).
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly JsonSerializerOptions FinanceWebJson = new(JsonSerializerDefaults.Web);

    [SqlServerFact]
    public async Task Transfer_rejection_migration_Down_passes_with_only_expense_rejections_and_refuses_while_an_exchange_rejection_exists()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddFinanceRejectionTransferReversals().DownOperations[0]).Sql;
        var (exchangeJournal, bookValueJournal, day) = await TwoPostedVoucherJournals(run);
        var transfer = Guid.NewGuid();
        var bookValueId = Guid.NewGuid();
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", exchangeJournal));
        await SeedPostedNormalDraft(run, transfer, exchangeJournal, period);
        await SeedPostedNormalDraft(run, bookValueId, bookValueJournal, period);

        // Harmless: an expense rejection (the S9a schema holds it) and re-read progress rows.
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.WaitingOriginal,
            await AcceptFinanceRejection(run, FinanceRejection(Guid.NewGuid(), day)));
        await run.ExecuteAsync("INSERT INTO accounting.FinanceRejectionReplays (CompanyId, Position, ReadCount, HandledCount, RefusedCount, StartedAtUtc, CompletedAtUtc, UpdatedAtUtc) "
            + "VALUES ('" + CompanyA.ToString("D") + "', N'p1', 1, 1, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME())");
        await run.ExecuteAsync(guard);

        var eventId = Guid.NewGuid();
        var envelope = ExchangeRejectionEnvelope(eventId, transfer, day, bookValueId);
        await HandleFinanceRejectionOnSql(run, envelope);
        await HandleFinanceRejectionOnSql(run, envelope);

        var bookValueRow = GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingStore.BookValueRowId(eventId, bookValueId);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind='cash-exchange' AND SourceId=@t AND ParentEventId IS NULL AND Status=3",
            ("@c", CompanyA), ("@e", eventId), ("@t", transfer)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@r AND SourceKind='cash-exchange-book-value' AND SourceId=@b AND ParentEventId=@e AND Status=3",
            ("@c", CompanyA), ("@r", bookValueRow), ("@b", bookValueId), ("@e", eventId)));
        foreach (var journal in new[] { exchangeJournal, bookValueJournal })
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.JournalReversalProposals p JOIN accounting.FinanceRejectionReversals f ON f.CompanyId=p.CompanyId AND f.ProposalId=p.Id "
                + "WHERE p.CompanyId=@c AND p.SourceJournalId=@j AND p.AccountingDate=@d AND p.ProposedByUserId=@r AND p.Status=1",
                ("@c", CompanyA), ("@j", journal), ("@d", day.ToDateTime(TimeOnly.MinValue)), ("@r", FinanceRejecter)));
        var bookValueProposal = await run.ScalarAsync<Guid>(
            "SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@r", ("@c", CompanyA), ("@r", bookValueRow));
        foreach (var excluded in new[] { FinanceRecorder, FinanceRejecter })
        {
            var refused = await Assert.ThrowsAsync<AccountingJournalReversalPolicyExceptionV1>(() =>
                ApproveSourceReversal(run, bookValueProposal, excluded));
            Assert.Equal(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, refused.Code);
        }

        // The checks: a book value part needs its parent; status 6 belongs only to an exchange's own row.
        var orphan = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE accounting.FinanceRejectionReversals SET ParentEventId=NULL WHERE CompanyId='" + CompanyA.ToString("D") + "' AND SourceKind='cash-exchange-book-value'"));
        Assert.Equal(547, orphan.Number);
        var wrongStatus = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE accounting.FinanceRejectionReversals SET Status=6, ProposalId=NULL WHERE CompanyId='" + CompanyA.ToString("D") + "' AND SourceKind='expense-payment'"));
        Assert.Equal(547, wrongStatus.Number);

        var kept = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52620, kept.Number);
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Finance_rejection_re_read_on_SQL_resumes_after_a_crash_and_with_the_dispatcher_keeps_one_row_and_one_proposal_per_event()
    {
        await using var run = await Run.StartAsync(true); await OpenVoucherPeriod(run);
        var (virmanJournal, otherJournal, day) = await TwoPostedVoucherJournals(run);
        var period = await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", virmanJournal));
        var transfer = Guid.NewGuid();
        var otherTransfer = Guid.NewGuid();
        await SeedPostedNormalDraft(run, transfer, virmanJournal, period);
        await SeedPostedNormalDraft(run, otherTransfer, otherJournal, period);
        var virman = VirmanRejectionEnvelope(Guid.NewGuid(), transfer, day);
        var other = VirmanRejectionEnvelope(Guid.NewGuid(), otherTransfer, day);
        var exchange = ExchangeRejectionEnvelope(Guid.NewGuid(), Guid.NewGuid(), day, null);
        var messages = new[] { virman, ReplayEnvelope(Guid.NewGuid(), "finance.cash-transfer.recorded.v1", "{}"), other, exchange }
            .Select((x, i) => new OutboxMessageEnvelopeV1(x.SourceName, x.EventId, x.CompanyId, x.EventType, x.Version, x.PayloadJson,
                x.OccurredAtUtc, x.CorrelationId, x.CausationId, (i + 1).ToString("D20", System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
        // The dispatcher delivered the virman before the re-read.
        await HandleFinanceRejectionOnSql(run, virman);

        var failAdvance = 2;
        var crashed = await ReplayOnSql(run, messages, failAdvance).RunOnceAsync(2, CancellationToken.None);
        Assert.Equal((1, 0), (crashed.Failed, crashed.Completed));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReplays WHERE CompanyId=@c AND Position=@p AND CompletedAtUtc IS NULL",
            ("@c", CompanyA), ("@p", 2.ToString("D20", System.Globalization.CultureInfo.InvariantCulture))));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));

        var done = await ReplayOnSql(run, messages, null).RunOnceAsync(2, CancellationToken.None);
        Assert.True(done.AllCompleted);
        // The dispatcher delivers the exchange again after the re-read: nothing changes.
        await HandleFinanceRejectionOnSql(run, exchange);
        Assert.True((await ReplayOnSql(run, messages, null).RunOnceAsync(2, CancellationToken.None)).AllCompleted);

        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND Status=6 AND ProposalId IS NULL",
            ("@c", CompanyA), ("@e", exchange.EventId)));
        foreach (var journal in new[] { virmanJournal, otherJournal })
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND SourceJournalId=@j", ("@c", CompanyA), ("@j", journal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReplays WHERE CompanyId=@c AND Position=@p AND CompletedAtUtc IS NOT NULL",
            ("@c", CompanyA), ("@p", 4.ToString("D20", System.Globalization.CultureInfo.InvariantCulture))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId=@c AND EventType='accounting.finance-rejection-replay.completed.v1'",
            ("@c", CompanyA)));
    }

    private static async Task<(Guid First, Guid Second, DateOnly Day)> TwoPostedVoucherJournals(Run run)
    {
        var journals = new List<Guid>();
        foreach (var n in new[] { 1, 2 })
        {
            var invoice = n == 1 ? Invoice : Guid.NewGuid();
            var admitted = await run.AdmitAsync(CompanyA, Request(CompanyA) with
            {
                InvoiceId = invoice, SourceDocumentId = n == 1 ? SourceDocument : Guid.NewGuid(),
                IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoice, 1),
            });
            journals.Add((await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask)).JournalId!.Value);
        }
        var day = await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals WHERE CompanyId=@c AND Id=@j",
            ("@c", CompanyA), ("@j", journals[0]));
        return (journals[0], journals[1], DateOnly.FromDateTime(day));
    }

    private static CashTransferView RejectedTransfer(Guid transferId, DateOnly day, bool exchange)
    {
        var lira = Guid.NewGuid();
        var preparation = new CashTransferPreparation(exchange ? CashTransferKind.CurrencyExchange : CashTransferKind.SameCurrency,
            CashTransferAccountKind.Cash, Guid.NewGuid(), new MoneyText("100.00", exchange ? Guid.NewGuid() : lira),
            new ProfileReference("SENTETIK", "1"), CashTransferAccountKind.Bank, Guid.NewGuid(), new MoneyText(exchange ? "3500.00" : "100.00", lira),
            new ProfileReference("SENTETIK", "1"), null, day.AddDays(-1), null, null, null);
        return new CashTransferView(transferId, CompanyA, preparation, FinanceRecorder.ToString("D"),
            new DateTimeOffset(day.AddDays(-1).ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero), true, "1",
            Approval: new CashTransferApprovalView(CashTransferApprovalStatusV1.Rejected, FinanceRejecter.ToString("D"),
                new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), "SENTETIK yanlış hesap", day));
    }

    private static WorkInboxEventV1 VirmanRejectionEnvelope(Guid eventId, Guid transferId, DateOnly day) => ReplayEnvelope(eventId,
        AccountingFinanceRejectionReversalInboxV1.CashTransferRejectionReversed,
        JsonSerializer.Serialize(new FinanceCashTransferRejectionReversedV1(eventId, RejectedTransfer(transferId, day, false)), FinanceWebJson));

    private static WorkInboxEventV1 ExchangeRejectionEnvelope(Guid eventId, Guid transferId, DateOnly day, Guid? bookValueId) =>
        ReplayEnvelope(eventId, AccountingFinanceRejectionReversalInboxV1.CashExchangeRejectionReversed, JsonSerializer.Serialize(
            new FinanceCashExchangeRejectionReversedV1(eventId, RejectedTransfer(transferId, day, true), bookValueId is not { } id ? null
                : new CashExchangeBookValueViewV1(id, CompanyA, transferId, "1", new string('a', 64), "3400.00",
                    new CashExchangeBookValueEvidenceV1(Guid.NewGuid(), 1, new string('b', 64)), "SENTETIK", Guid.NewGuid().ToString("D"),
                    DateTimeOffset.Parse("2026-11-01T08:00:00Z"), CashExchangeBookValueStatusV1.Approved, "2", Guid.NewGuid().ToString("D"),
                    DateTimeOffset.Parse("2026-11-01T09:00:00Z"), null)), FinanceWebJson));

    private static WorkInboxEventV1 ReplayEnvelope(Guid eventId, string eventType, string json) => new(
        AccountingFinanceRejectionReversalInboxV1.SourceName, eventId, CompanyA, eventType, 1, json,
        DateTimeOffset.Parse("2026-11-10T09:00:00Z"), "SENTETIK-transfer-rejection", null);

    private static async Task HandleFinanceRejectionOnSql(Run run, WorkInboxEventV1 envelope)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        await scope.ServiceProvider.GetRequiredService<AccountingFinanceRejectionReversalInboxConsumerV1>().HandleAsync(envelope, CancellationToken.None);
    }

    /// <summary>
    /// The real re-read over the host's real Accounting store and consumer on SQL; only the Finance source, the company directory
    /// and the lifecycle read are synthetic (no Finance table is seeded), and the progress store may fail its n-th move.
    /// </summary>
    private static AccountingFinanceRejectionReplayV1 ReplayOnSql(Run run, OutboxMessageEnvelopeV1[] messages, int? failAdvance) =>
        new(new OverridingScopeFactory(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(), messages, failAdvance),
            NullLogger<AccountingFinanceRejectionReplayV1>.Instance);

    private sealed class OverridingScopeFactory(IServiceScopeFactory inner, OutboxMessageEnvelopeV1[] messages, int? failAdvance)
        : IServiceScopeFactory
    {
        private readonly OutboxMessageEnvelopeV1[] messages = messages;
        private readonly int? failAdvance = failAdvance;
        private int advances;

        public IServiceScope CreateScope() => new OverridingScope(inner.CreateScope(), this);

        private sealed class OverridingScope(IServiceScope scope, OverridingScopeFactory owner) : IServiceScope, IAsyncDisposable, IServiceProvider
        {
            public IServiceProvider ServiceProvider => this;

            public object? GetService(Type serviceType)
            {
                if (serviceType == typeof(IOutboxCompanyDirectoryV1)) return new Directory();
                if (serviceType == typeof(ICompanyLifecycleReadPortV1)) return new Lifecycle();
                if (serviceType == typeof(IEnumerable<IOutboxSourceV1>)) return new IOutboxSourceV1[] { new Source(owner.messages) };
                if (serviceType == typeof(IAccountingFinanceRejectionReplayStoreV1))
                    return new Failing((IAccountingFinanceRejectionReplayStoreV1)scope.ServiceProvider.GetRequiredService(serviceType), owner);
                return scope.ServiceProvider.GetService(serviceType);
            }

            public void Dispose() => scope.Dispose();

            public ValueTask DisposeAsync() => scope is IAsyncDisposable async ? async.DisposeAsync() : ValueTask.CompletedTask;
        }

        private sealed class Directory : IOutboxCompanyDirectoryV1
        {
            public Task<IReadOnlyList<Guid>> ListCompanyIdsAsync(CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlyList<Guid>>([CompanyA]);
        }

        private sealed class Lifecycle : ICompanyLifecycleReadPortV1
        {
            public Task<CompanyLifecycleViewV1?> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
                Task.FromResult<CompanyLifecycleViewV1?>(new(companyId, CompanyLifecycleStateV1.Active, true, 1));
        }

        private sealed class Source(OutboxMessageEnvelopeV1[] messages) : IOutboxSourceV1
        {
            public string SourceName => AccountingFinanceRejectionReversalInboxV1.SourceName;

            public Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlyList<OutboxMessageEnvelopeV1>>([.. messages
                    .Where(x => afterPosition is null || string.CompareOrdinal(x.Position, afterPosition) > 0).Take(maxCount)]);
        }

        private sealed class Failing(IAccountingFinanceRejectionReplayStoreV1 store, OverridingScopeFactory owner) : IAccountingFinanceRejectionReplayStoreV1
        {
            public Task<AccountingFinanceRejectionReplayStateV1> ReadReplayAsync(Guid companyId, CancellationToken cancellationToken = default) =>
                store.ReadReplayAsync(companyId, cancellationToken);

            public Task AdvanceReplayAsync(Guid companyId, string? expectedPosition, string? nextPosition, int read, int handled,
                IReadOnlyList<AccountingFinanceRejectionReplayRefusalV1> refused, bool reachedEnd, CancellationToken cancellationToken = default) =>
                Interlocked.Increment(ref owner.advances) == owner.failAdvance
                    ? throw new InvalidOperationException("SENTETIK crash before the page's progress is stored.")
                    : store.AdvanceReplayAsync(companyId, expectedPosition, nextPosition, read, handled, refused, reachedEnd, cancellationToken);
        }
    }
}

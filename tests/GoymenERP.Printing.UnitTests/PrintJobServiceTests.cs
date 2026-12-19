using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Domain;
using GoymenERP.Modules.Printing.Infrastructure;
using GoymenERP.Modules.Printing.Infrastructure.Dispatch;
using GoymenERP.Modules.Printing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Printing.UnitTests;

/// <summary>
/// AG-112/AG-113 service behaviour in memory (SENTETIK / NOT_ENV; not SQL evidence — the filtered unique index and the
/// check constraints need the real-SQL facts listed in the hand-off). Written in the belge-yazdirma slice; NOT RUN there.
/// </summary>
public sealed class PrintJobServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid Document = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Payment = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid OtherPayment = Guid.Parse("66666666-6666-4666-8666-666666666666");

    [Fact]
    public async Task The_same_document_becomes_one_automatic_job_however_often_it_arrives()
    {
        var run = new Run();
        await using var scope = run.Scope();

        var first = await scope.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        var redelivered = await scope.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        var resaved = await scope.Service.EnqueueAsync(Request(Payment, "3"), CancellationToken.None);
        var secondRecord = await scope.Service.EnqueueAsync(Request(OtherPayment, "1"), CancellationToken.None);

        Assert.Equal(AutomaticPrintIntakeOutcomeV1.Queued, first.Outcome);
        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, redelivered.Outcome);
        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, resaved.Outcome);
        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, secondRecord.Outcome);
        Assert.All(new[] { redelivered, resaved, secondRecord }, result => Assert.Equal(first.JobId, result.JobId));
        await using var verify = run.Database();
        var job = Assert.Single(await verify.Jobs.ToListAsync());
        Assert.Equal((int)PrintJobStatus.Queued, job.Status);
        Assert.Equal((int)PrintJobOrigin.Automatic, job.Origin);
        Assert.Equal((int)PrintContentMode.OriginalOnly, job.ContentMode);
        Assert.Equal(1, job.Copies);
        Assert.Equal(Company, job.CompanyId);
        Assert.Single(await verify.JobEvents.ToListAsync());
        Assert.Single(run.Audit, audit => audit.EventType == "printing.job.queued.v1");
    }

    [Fact]
    public async Task A_dispatch_sends_the_original_once_and_sent_is_not_printed()
    {
        var run = new Run();
        await using var scope = run.Scope();
        var queued = await scope.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);

        var dispatched = await scope.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print",
            "corr-1", null, CancellationToken.None);
        var again = await scope.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print",
            "corr-1", null, CancellationToken.None);

        Assert.True(dispatched);
        Assert.False(again);
        var request = Assert.Single(run.Printer.Requests);
        Assert.Equal(PrintContentMode.OriginalOnly, request.ContentMode);
        Assert.Equal(1, request.Copies);
        Assert.Equal(Document, request.DocumentId);
        Assert.Equal("4", request.DocumentVersion);
        Assert.Equal(1, request.Attempt);
        Assert.Equal(Run.PrinterKey, request.PrinterKey);
        await using var verify = run.Database();
        var job = await verify.Jobs.SingleAsync();
        Assert.Equal((int)PrintJobStatus.Sent, job.Status);
        Assert.NotNull(job.SentAtUtc);
        Assert.Null(job.PrintedAtUtc);
        Assert.Null(job.DispatchClaimedAtUtc);
        Assert.Equal(new[] { (int)PrintJobEventKind.Queued, (int)PrintJobEventKind.Sent },
            await verify.JobEvents.OrderBy(step => step.Sequence).Select(step => step.Kind).ToArrayAsync());
    }

    [Theory]
    [InlineData(PrintDispatchOutcomeV1.Unavailable, PrintFailureCodes.PrinterUnavailable)]
    [InlineData(PrintDispatchOutcomeV1.Rejected, PrintFailureCodes.PrinterRejected)]
    public async Task A_printer_failure_is_recorded_visibly_and_never_thrown(PrintDispatchOutcomeV1 answer, string code)
    {
        var run = new Run();
        run.Printer.NextOutcome = answer;
        await using var scope = run.Scope();
        var queued = await scope.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);

        Assert.True(await scope.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1",
            null, CancellationToken.None));

        await using var verify = run.Database();
        var job = await verify.Jobs.SingleAsync();
        Assert.Equal((int)PrintJobStatus.Failed, job.Status);
        Assert.Equal(code, job.FailureCode);
        Assert.NotNull(job.FailedAtUtc);
        Assert.Single(run.Audit, audit => audit.EventType == "printing.job.failed.v1");
    }

    [Fact]
    public async Task A_throwing_printer_adapter_is_a_recorded_dispatch_error()
    {
        var run = new Run(new ThrowingPrinter());
        await using var scope = run.Scope();
        var queued = await scope.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);

        Assert.True(await scope.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1",
            null, CancellationToken.None));

        await using var verify = run.Database();
        Assert.Equal(PrintFailureCodes.DispatchError, (await verify.Jobs.SingleAsync()).FailureCode);
    }

    [Fact]
    public async Task Without_a_printer_target_the_job_fails_visibly_and_the_port_is_not_called()
    {
        var run = new Run(printerKey: null);
        await using var scope = run.Scope();
        var queued = await scope.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);

        await scope.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);

        Assert.Empty(run.Printer.Requests);
        await using var verify = run.Database();
        var job = await verify.Jobs.SingleAsync();
        Assert.Equal((int)PrintJobStatus.Failed, job.Status);
        Assert.Equal(PrintFailureCodes.PrinterTargetMissing, job.FailureCode);
    }

    [Fact]
    public async Task A_retry_requeues_a_failed_job_once_and_its_replay_sends_nothing_more()
    {
        var run = new Run();
        run.Printer.NextOutcome = PrintDispatchOutcomeV1.Unavailable;
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);
        run.Printer.NextOutcome = PrintDispatchOutcomeV1.Accepted;
        await using var clerk = run.Scope("clerk", PrintingPermissionNamesV1.JobsRetry);
        var failed = await Job(run);

        var retried = await clerk.Service.RetryAsync(Metadata("retry-1"), new(queued.JobId, failed.Version.ToString(
            System.Globalization.CultureInfo.InvariantCulture)), CancellationToken.None);
        var replay = await clerk.Service.RetryAsync(Metadata("retry-1"), new(queued.JobId, failed.Version.ToString(
            System.Globalization.CultureInfo.InvariantCulture)), CancellationToken.None);

        Assert.Equal(PrintCommandOutcomeV1.Succeeded, retried.Outcome);
        Assert.Equal(PrintJobStatus.Sent, retried.Job!.Status);
        Assert.True(replay.IsReplay);
        Assert.Equal(2, run.Printer.Requests.Count);
        Assert.Equal(2, run.Printer.Requests[^1].Attempt);
        await using var verify = run.Database();
        Assert.Single(await verify.Jobs.ToListAsync());
        Assert.Single(run.Audit, audit => audit.EventType == "printing.job.retry-requested.v1");
    }

    [Fact]
    public async Task A_sent_or_printed_job_is_not_retried()
    {
        var run = new Run();
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);
        await using var clerk = run.Scope("clerk", PrintingPermissionNamesV1.JobsRetry);
        var sent = await Job(run);

        var refused = await clerk.Service.RetryAsync(Metadata("retry-sent"), new(queued.JobId, Version(sent)),
            CancellationToken.None);

        Assert.Equal(PrintCommandOutcomeV1.ValidationFailed, refused.Outcome);
        Assert.Equal(PrintCommandCodesV1.NotRetryable, refused.Code);
        Assert.Single(run.Printer.Requests);
    }

    [Fact]
    public async Task A_reprint_needs_its_own_permission_and_a_reason_and_is_a_new_job()
    {
        var run = new Run();
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);
        var original = await Job(run);
        await using var retryOnly = run.Scope("clerk", PrintingPermissionNamesV1.JobsRetry, PrintingPermissionNamesV1.JobsRead);
        await using var reprinter = run.Scope("chief", PrintingPermissionNamesV1.JobsReprint);

        var denied = await retryOnly.Service.ReprintAsync(Metadata("reprint-denied"),
            new(queued.JobId, Version(original), "Kâğıt sıkıştı"), CancellationToken.None);
        var noReason = await reprinter.Service.ReprintAsync(Metadata("reprint-empty"),
            new(queued.JobId, Version(original), "  "), CancellationToken.None);
        var reprinted = await reprinter.Service.ReprintAsync(Metadata("reprint-ok"),
            new(queued.JobId, Version(original), "Kâğıt sıkıştı"), CancellationToken.None);

        Assert.Equal(PrintCommandOutcomeV1.Denied, denied.Outcome);
        Assert.Equal(PrintCommandOutcomeV1.ValidationFailed, noReason.Outcome);
        Assert.Equal(PrintCommandCodesV1.ReasonRequired, noReason.Code);
        Assert.Equal(PrintCommandOutcomeV1.Succeeded, reprinted.Outcome);
        Assert.Equal(PrintJobOrigin.ManualReprint, reprinted.Job!.Origin);
        Assert.Equal(queued.JobId, reprinted.Job.ReprintOfJobId);
        Assert.Equal("Kâğıt sıkıştı", reprinted.Job.ReprintReason);
        Assert.Equal("chief", reprinted.Job.RequestedBy);
        await using var verify = run.Database();
        var jobs = await verify.Jobs.ToListAsync();
        Assert.Equal(2, jobs.Count);
        Assert.Equal(original.Version, jobs.Single(job => job.Id == queued.JobId).Version);
        Assert.Null(jobs.Single(job => job.Id != queued.JobId).TriggerKey);
        Assert.Equal(2, run.Printer.Requests.Count);
        Assert.Single(run.Audit, audit => audit.EventType == "printing.job.reprint-requested.v1" && audit.Reason == "Kâğıt sıkıştı");
    }

    [Fact]
    public async Task Printed_is_a_separate_confirmation_of_a_sent_job_only()
    {
        var run = new Run();
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await using var confirmer = run.Scope("clerk", PrintingPermissionNamesV1.JobsConfirm);
        var stillQueued = await Job(run);

        var early = await confirmer.Service.RecordPhysicalOutcomeAsync(Metadata("confirm-early"),
            new(queued.JobId, Version(stillQueued), true), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);
        var sent = await Job(run);
        var printed = await confirmer.Service.RecordPhysicalOutcomeAsync(Metadata("confirm-printed"),
            new(queued.JobId, Version(sent), true), CancellationToken.None);

        Assert.Equal(PrintCommandOutcomeV1.ValidationFailed, early.Outcome);
        Assert.Equal(PrintCommandCodesV1.NotSent, early.Code);
        Assert.Equal(PrintCommandOutcomeV1.Succeeded, printed.Outcome);
        Assert.Equal(PrintJobStatus.Printed, printed.Job!.Status);
        Assert.NotNull(printed.Job.PrintedAtUtc);
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_changes_nothing()
    {
        var run = new Run();
        run.Printer.NextOutcome = PrintDispatchOutcomeV1.Unavailable;
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);
        await using var clerk = run.Scope("clerk", PrintingPermissionNamesV1.JobsRetry);

        var stale = await clerk.Service.RetryAsync(Metadata("retry-stale"), new(queued.JobId, "1"), CancellationToken.None);

        Assert.Equal(PrintCommandOutcomeV1.VersionConflict, stale.Outcome);
        await using var verify = run.Database();
        Assert.Equal((int)PrintJobStatus.Failed, (await verify.Jobs.SingleAsync()).Status);
    }

    [Fact]
    public async Task Another_company_neither_sees_nor_changes_the_job()
    {
        var run = new Run();
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await using var outsider = run.Scope("outsider", OtherCompany, PrintingPermissionNamesV1.JobsRead,
            PrintingPermissionNamesV1.JobsRetry);

        var detail = await outsider.Service.DetailAsync(queued.JobId, CancellationToken.None);
        var list = await outsider.Service.ListAsync(null, null, CancellationToken.None);
        var retry = await outsider.Service.RetryAsync(Metadata("retry-outsider"), new(queued.JobId, "1"), CancellationToken.None);

        Assert.Equal(PrintReadOutcomeV1.NotFound, detail.Outcome);
        Assert.Empty(list.Resource!.Items);
        Assert.Equal(PrintCommandOutcomeV1.NotFound, retry.Outcome);
    }

    [Fact]
    public async Task Without_the_read_permission_the_queue_is_denied()
    {
        var run = new Run();
        await using var stranger = run.Scope("stranger", PrintingPermissionNamesV1.JobsRetry);

        Assert.Equal(PrintReadOutcomeV1.Denied, (await stranger.Service.ListAsync(null, null, CancellationToken.None)).Outcome);
        Assert.Equal(PrintReadOutcomeV1.Denied, (await stranger.Service.DetailAsync(Guid.NewGuid(), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task The_history_lists_every_step_in_order()
    {
        var run = new Run();
        run.Printer.NextOutcome = PrintDispatchOutcomeV1.Unavailable;
        await using var system = run.Scope();
        var queued = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(queued.JobId, "inbox.printing.receipt-auto-print", "corr-1", null,
            CancellationToken.None);
        run.Printer.NextOutcome = PrintDispatchOutcomeV1.Accepted;
        await using var clerk = run.Scope("clerk", PrintingPermissionNamesV1.JobsRetry, PrintingPermissionNamesV1.JobsRead);
        await clerk.Service.RetryAsync(Metadata("retry-history"), new(queued.JobId, Version(await Job(run))), CancellationToken.None);

        var detail = await clerk.Service.DetailAsync(queued.JobId, CancellationToken.None);

        Assert.Equal(PrintReadOutcomeV1.Found, detail.Outcome);
        Assert.Equal(new[] { PrintJobEventKind.Queued, PrintJobEventKind.Failed, PrintJobEventKind.RetryRequested, PrintJobEventKind.Sent },
            detail.Resource!.History.Select(step => step.Kind).ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4 }, detail.Resource.History.Select(step => step.Sequence).ToArray());
    }

    private static AutomaticPrintRequestV1 Request(Guid source, string sourceVersion) => new(Company,
        PrintTriggers.ReceiptSubmittedForApproval, "finance.manual-bank-payment", source, sourceVersion, Document, "4",
        "maker", Guid.NewGuid(), "corr-" + sourceVersion, null);

    private static PrintCommandMetadataV1 Metadata(string key) => new(key, "corr-" + key, null);

    private static async Task<PrintJobRow> Job(Run run)
    {
        await using var verify = run.Database();
        return await verify.Jobs.AsNoTracking().OrderBy(job => job.QueuedAtUtc).FirstAsync();
    }

    private static string Version(PrintJobRow row) => row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private sealed class Run(IPrinterDispatchPortV1? printer = null, string? printerKey = Run.PrinterKey)
    {
        public const string PrinterKey = "muhasebe";
        private readonly string databaseName = $"printing-{Guid.NewGuid():N}";

        public RecordingPrinterDispatchAdapterV1 Printer { get; } = new();

        public List<AuditEventDraft> Audit { get; } = [];

        public PrintingDbContext Database(Guid? companyId = null)
        {
            var company = new CompanyContext();
            company.Set(companyId ?? Company);
            return new PrintingDbContext(new DbContextOptionsBuilder<PrintingDbContext>()
                .UseInMemoryDatabase(databaseName).Options, company);
        }

        public ServiceScope Scope() => Create("system", Company, []);

        public ServiceScope Scope(string actor, params string[] permissions) => Create(actor, Company, permissions);

        public ServiceScope Scope(string actor, Guid companyId, params string[] permissions) =>
            Create(actor, companyId, permissions);

        private ServiceScope Create(string actor, Guid companyId, string[] permissions)
        {
            var company = new CompanyContext();
            company.Set(companyId);
            var collector = new AuditEventCollector();
            var database = new PrintingDbContext(new DbContextOptionsBuilder<PrintingDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
            var service = new PrintJobService(database, company, new User(actor, companyId), new Authority(permissions),
                new RecordingCollector(collector, Audit), printer ?? Printer, new PrintingOptionsV1(printerKey),
                TimeProvider.System);
            return new ServiceScope(database, service);
        }
    }

    private sealed class ServiceScope(PrintingDbContext database, PrintJobService service) : IAsyncDisposable
    {
        public PrintJobService Service => service;

        public ValueTask DisposeAsync() => database.DisposeAsync();
    }

    /// <summary>Forwards to the real collector (the interceptor writes the rows) and keeps a copy for assertions.</summary>
    private sealed class RecordingCollector(AuditEventCollector inner, List<AuditEventDraft> copies) : IAuditEventCollector
    {
        public void Enqueue(AuditEventDraft auditEvent)
        {
            inner.Enqueue(auditEvent);
            copies.Add(auditEvent);
        }
    }

    private sealed class User(string actor, Guid companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public string? UserId => actor;

        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { companyId };

        public bool CanAccessCompany(Guid company) => AllowedCompanyIds.Contains(company);
    }

    private sealed class Authority(IReadOnlyCollection<string> granted) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(granted.Contains(permission)
            ? new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SENTETIK-PRINT" }, new HashSet<Guid>(),
                new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);
    }

    private sealed class ThrowingPrinter : IPrinterDispatchPortV1
    {
        public Task<PrintDispatchResultV1> SendAsync(PrintDispatchRequestV1 request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("SENTETIK yazıcı hatası");
    }
}

using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Domain;
using GoymenERP.Modules.Printing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Printing.UnitTests;

/// <summary>
/// Sinan R9: "one automatic job per document" and "one open job at a time" are two separate guarantees. Each of the six
/// cases below is its own example. In none of them is a second physical copy produced on its own; only a queued job that
/// was never claimed is cancelled. Written in the belge-yazdirma slice; NOT compiled or run there.
/// </summary>
public sealed partial class PrintJobServiceTests
{
    private const string Dispatcher = "inbox.printing.receipt-auto-print";

    [Fact]
    public async Task Guarantee_1_the_first_automatic_job_is_created_once_and_sent_once()
    {
        var run = new Run();
        await using var system = run.Scope();

        var first = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(first.JobId, Dispatcher, "corr-1", null, CancellationToken.None);
        var redelivered = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        var dispatchedAgain = await system.Service.DispatchIfQueuedAsync(redelivered.JobId, Dispatcher, "corr-1", null,
            CancellationToken.None);

        Assert.Equal(AutomaticPrintIntakeOutcomeV1.Queued, first.Outcome);
        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, redelivered.Outcome);
        Assert.Equal(first.JobId, redelivered.JobId);
        Assert.False(dispatchedAgain);
        Assert.Single(run.Printer.Requests);
        await using var verify = run.Database();
        Assert.Equal((int)PrintJobStatus.Sent, (await verify.Jobs.SingleAsync()).Status);
    }

    [Fact]
    public async Task Guarantee_2_a_cancelled_never_claimed_job_is_not_printed_and_not_replaced_automatically()
    {
        var run = new Run();
        await using var system = run.Scope();
        var job = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);

        var cancelled = await system.Service.CancelQueuedForSourceAsync(Cancel(Payment), CancellationToken.None);
        var dispatched = await system.Service.DispatchIfQueuedAsync(job.JobId, Dispatcher, "corr-1", null, CancellationToken.None);
        var resubmitted = await system.Service.EnqueueAsync(Request(Payment, "3"), CancellationToken.None);

        Assert.Equal(new CancelQueuedPrintResultV1(1, 0), cancelled);
        Assert.False(dispatched);
        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, resubmitted.Outcome);
        Assert.Empty(run.Printer.Requests);
        await using var verify = run.Database();
        var row = await verify.Jobs.SingleAsync();
        Assert.Equal((int)PrintJobStatus.Cancelled, row.Status);
        Assert.Equal(0, row.AttemptCount);
    }

    [Fact]
    public async Task Guarantee_3_a_late_automatic_event_after_a_completed_manual_first_print_adds_no_job()
    {
        var run = new Run();
        await using var clerk = run.Scope("clerk", PrintingPermissionNamesV1.DocumentsPrintFirst, PrintingPermissionNamesV1.JobsConfirm);
        await using var system = run.Scope();
        var manual = await clerk.Service.PrintDocumentFirstAsync(Metadata("g3-first"), First("Dekont sonradan geldi"),
            CancellationToken.None);
        await clerk.Service.RecordPhysicalOutcomeAsync(Metadata("g3-printed"), new(manual.Job!.Id, manual.Job.Version, true),
            CancellationToken.None);

        var late = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);

        Assert.Equal(AutomaticPrintIntakeOutcomeV1.DocumentAlreadyPrinted, late.Outcome);
        Assert.Equal(manual.Job.Id, late.JobId);
        Assert.Single(run.Printer.Requests);
        await using var verify = run.Database();
        var only = await verify.Jobs.SingleAsync();
        Assert.Equal((int)PrintJobOrigin.ManualFirstPrint, only.Origin);
        Assert.Equal((int)PrintJobStatus.Printed, only.Status);
        Assert.Null(only.TriggerKey);
    }

    [Fact]
    public async Task Guarantee_4_an_uncertain_dispatch_is_never_cancelled_or_printed_again_on_its_own()
    {
        var run = new Run();
        await using var system = run.Scope();
        var job = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await using (var claim = run.Database())
        {
            // A dispatch claimed the job and its answer was lost: the page may already be on paper.
            var row = await claim.Jobs.SingleAsync();
            row.DispatchClaimedAtUtc = DateTimeOffset.UtcNow;
            row.AttemptCount = 1;
            row.Version++;
            await claim.SaveChangesAsync();
        }

        var cancel = await system.Service.CancelQueuedForSourceAsync(Cancel(Payment), CancellationToken.None);
        var redispatch = await system.Service.DispatchIfQueuedAsync(job.JobId, Dispatcher, "corr-1", null, CancellationToken.None);
        var redelivered = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await using var chief = run.Scope("chief", PrintingPermissionNamesV1.JobsReprint, PrintingPermissionNamesV1.DocumentsPrintFirst);
        var uncertain = await Job(run);
        var reprint = await chief.Service.ReprintAsync(Metadata("g4-reprint"), new(job.JobId, Version(uncertain), "Kâğıt sıkıştı"),
            CancellationToken.None);
        var first = await chief.Service.PrintDocumentFirstAsync(Metadata("g4-first"), First("Dekont sonradan geldi"),
            CancellationToken.None);

        Assert.Equal(new CancelQueuedPrintResultV1(0, 1), cancel);
        Assert.False(redispatch);
        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, redelivered.Outcome);
        Assert.Equal(PrintCommandCodesV1.DocumentPending, reprint.Code);
        Assert.Equal(PrintCommandCodesV1.DocumentPending, first.Code);
        Assert.Empty(run.Printer.Requests);
        await using var verify = run.Database();
        var row2 = await verify.Jobs.SingleAsync();
        Assert.Equal((int)PrintJobStatus.Queued, row2.Status);
        Assert.NotNull(row2.DispatchClaimedAtUtc);
    }

    [Fact]
    public async Task Guarantee_5_a_changed_document_version_gets_no_second_automatic_job_only_a_reasoned_first_print()
    {
        var run = new Run();
        await using var system = run.Scope();
        await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        // The submission changed before anything was sent: its queued job is stopped.
        await system.Service.CancelQueuedForSourceAsync(Cancel(Payment), CancellationToken.None);

        var newVersion = await system.Service.EnqueueAsync(Request(Payment, "3") with { DocumentVersion = "5" }, CancellationToken.None);
        await using var clerk = run.Scope("clerk", PrintingPermissionNamesV1.DocumentsPrintFirst);
        var manual = await clerk.Service.PrintDocumentFirstAsync(Metadata("g5-first"),
            First("Yeni dekont sürümü kontrol edildi") with { DocumentVersion = "5" }, CancellationToken.None);

        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, newVersion.Outcome);
        Assert.Equal(PrintCommandOutcomeV1.Succeeded, manual.Outcome);
        var sent = Assert.Single(run.Printer.Requests);
        Assert.Equal("5", sent.DocumentVersion);
        Assert.Equal(PrintContentMode.OriginalOnly, sent.ContentMode);
        await using var verify = run.Database();
        Assert.Equal(1, await verify.Jobs.CountAsync(job => job.Origin == (int)PrintJobOrigin.Automatic));
    }

    [Fact]
    public async Task Guarantee_6_a_reprint_is_a_separate_reasoned_job_and_the_only_way_to_a_second_copy()
    {
        var run = new Run();
        await using var system = run.Scope();
        var job = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        await system.Service.DispatchIfQueuedAsync(job.JobId, Dispatcher, "corr-1", null, CancellationToken.None);
        await using var chief = run.Scope("chief", PrintingPermissionNamesV1.JobsReprint, PrintingPermissionNamesV1.JobsConfirm);
        await chief.Service.RecordPhysicalOutcomeAsync(Metadata("g6-printed"), new(job.JobId, Version(await Job(run)), true),
            CancellationToken.None);
        var printed = await Job(run);

        var redelivered = await system.Service.EnqueueAsync(Request(Payment, "2"), CancellationToken.None);
        var noReason = await chief.Service.ReprintAsync(Metadata("g6-empty"), new(job.JobId, Version(printed), ""), CancellationToken.None);
        var reprint = await chief.Service.ReprintAsync(Metadata("g6-reprint"), new(job.JobId, Version(printed), "Muhasebe kopyası yırtıldı"),
            CancellationToken.None);

        Assert.Equal(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, redelivered.Outcome);
        Assert.Equal(PrintCommandCodesV1.ReasonRequired, noReason.Code);
        Assert.Equal(PrintJobOrigin.ManualReprint, reprint.Job!.Origin);
        Assert.Equal(job.JobId, reprint.Job.ReprintOfJobId);
        Assert.Equal(2, run.Printer.Requests.Count);
        Assert.Single(run.Audit, audit => audit.EventType == "printing.job.reprint-requested.v1"
            && audit.Reason == "Muhasebe kopyası yırtıldı");
        await using var verify = run.Database();
        Assert.Equal(1, await verify.Jobs.CountAsync(row => row.Origin == (int)PrintJobOrigin.Automatic));
        Assert.Equal(1, await verify.Jobs.CountAsync(row => row.Origin == (int)PrintJobOrigin.ManualReprint));
    }
}

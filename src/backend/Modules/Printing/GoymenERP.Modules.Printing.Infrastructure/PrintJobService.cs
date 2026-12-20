using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Domain;
using GoymenERP.Modules.Printing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Printing.Infrastructure;

/// <summary>The print module's configuration (OPEN-PRINT-02: the routing rule is not decided; one target key for now).</summary>
public sealed record PrintingOptionsV1(string? AutomaticReceiptPrinterKey)
{
    public const string AutomaticReceiptPrinterKeyName = "Printing:AutomaticReceiptPrinterKey";
}

/// <summary>
/// AG-112 / AG-113: the print queue. Every step is its own save with its history row and its audit event in that save;
/// "queued", "sent" and "printed" are three different facts (K-05). The automatic intake writes at most one job per
/// (company, trigger, document) — guarded by the filtered unique index, not only by this code. A dispatch first CLAIMS the
/// queued job under its expected version, then asks the printer port once, then records the answer; two dispatchers can
/// never both send the same attempt. A printer answer is never thrown: a failure is recorded, visible and retryable, and
/// nothing here touches a finance record (the module reads and writes only its own schema).
/// </summary>
public sealed class PrintJobService(
    PrintingDbContext database,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    IAuditEventCollector auditEvents,
    IPrinterDispatchPortV1 printer,
    PrintingOptionsV1 options,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null,
    IPrintDocumentVerificationPortV1? documents = null) : IPrintJobServiceV1, IAutomaticPrintIntakeV1
{
    public const string RetryCommand = "printing.job.retry";
    public const string ReprintCommand = "printing.job.reprint";
    public const string PhysicalOutcomeCommand = "printing.job.physical-outcome";
    public const string FirstPrintCommand = "printing.document.print-first";

    /// <summary>A manual first print is not bound to a source version (the record may have moved on since).</summary>
    public const string UnpinnedSourceVersion = "unpinned";
    public const string SystemActorType = "System";
    public const string UserActorType = "User";
    public const int PageSize = 50;

    private const string EntityType = "Printing.PrintJob";
    private const int MaximumIdempotencyKeyLength = 128;
    private const int MaximumVersionLength = 40;
    private const int MaximumCorrelationLength = 128;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PrintReadResultV1<PrintJobPageV1>> ListAsync(PrintJobStatus? status, string? cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (status is { } given && !Enum.IsDefined(given)) return new(PrintReadOutcomeV1.NotFound, null);
        long? before = null;
        if (cursor is not null)
        {
            if (!long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1
                || parsed.ToString(CultureInfo.InvariantCulture) != cursor)
                return new(PrintReadOutcomeV1.NotFound, null);
            before = parsed;
        }

        var scope = await RequireAsync(PrintingPermissionNamesV1.JobsRead, cancellationToken);
        if (scope is null) return new(PrintReadOutcomeV1.Denied, null);
        var query = database.Jobs.AsNoTracking();
        if (status is { } wanted) query = query.Where(row => row.Status == (int)wanted);
        if (before is { } number) query = query.Where(row => row.Number < number);
        var rows = await query.OrderByDescending(row => row.Number).Take(PageSize + 1).ToListAsync(cancellationToken);
        if (await RequireStillAsync(scope, PrintingPermissionNamesV1.JobsRead, cancellationToken) is false)
            return new(PrintReadOutcomeV1.Denied, null);
        var page = rows.Take(PageSize).ToArray();
        var next = rows.Count > PageSize ? page[^1].Number.ToString(CultureInfo.InvariantCulture) : null;
        return new(PrintReadOutcomeV1.Found, new PrintJobPageV1(scope.CompanyId, [.. page.Select(View)], next));
    }

    public async Task<PrintReadResultV1<PrintJobDetailV1>> DetailAsync(Guid jobId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (jobId == Guid.Empty) return new(PrintReadOutcomeV1.NotFound, null);
        var scope = await RequireAsync(PrintingPermissionNamesV1.JobsRead, cancellationToken);
        if (scope is null) return new(PrintReadOutcomeV1.Denied, null);
        var row = await database.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
        List<PrintJobEventRow> history = row is null
            ? new List<PrintJobEventRow>()
            : await database.JobEvents.AsNoTracking().Where(step => step.JobId == jobId)
                .OrderBy(step => step.Sequence).ToListAsync(cancellationToken);
        if (await RequireStillAsync(scope, PrintingPermissionNamesV1.JobsRead, cancellationToken) is false)
            return new(PrintReadOutcomeV1.Denied, null);
        if (row is null || row.CompanyId != scope.CompanyId) return new(PrintReadOutcomeV1.NotFound, null);
        return new(PrintReadOutcomeV1.Found, new PrintJobDetailV1(View(row), [.. history.Select(EventView)]));
    }

    public async Task<PrintCommandResultV1> RetryAsync(PrintCommandMetadataV1 metadata, RetryPrintJobRequestV1 request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        var start = await BeginCommandAsync(RetryCommand, PrintingPermissionNamesV1.JobsRetry, metadata, request,
            request.JobId, request.ExpectedVersion, cancellationToken);
        if (start.Answer is { } early) return early;
        var (scope, keyHash, payloadHash, row) = (start.Scope!, start.KeyHash!, start.PayloadHash!, start.Row!);
        if (!PrintJobTransitions.CanRetry((PrintJobStatus)row.Status, row.DispatchClaimedAtUtc is not null))
            return await TerminalAsync(scope, metadata, RetryCommand, keyHash, payloadHash, row.Id,
                Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.NotRetryable), cancellationToken);
        // R8 (5): another open job of the same document must be resolved first (a failed job re-queued would be a second).
        if (row.Status == (int)PrintJobStatus.Failed && await OpenJobExistsAsync(scope, row.DocumentId, row.Id, cancellationToken))
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.DocumentPending);

        var now = clock.GetUtcNow();
        var before = AuditJson(row);
        var versionBefore = row.Version;
        row.Status = (int)PrintJobStatus.Queued;
        row.DispatchClaimedAtUtc = null;
        row.FailureCode = null;
        row.FailedAtUtc = null;
        row.SentAtUtc = null;
        row.Version = checked(row.Version + 1);
        await AddEventAsync(row, PrintJobEventKind.RetryRequested, UserActorType, scope.ActorId, now, null,
            metadata.CorrelationId, cancellationToken);
        Audit(row, "printing.job.retry-requested.v1", "Retry", versionBefore, before, UserActorType, scope.ActorId,
            PrintingPermissionNamesV1.JobsRetry, scope.RoleCodes, "Başarısız veya yanıtsız baskı işi yeniden kuyruğa alındı.",
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey);
        var result = Succeeded(metadata, row);
        AddCommand(scope, RetryCommand, keyHash, payloadHash, row.Id, result, now);
        if (await SaveCommandAsync(scope, metadata, RetryCommand, keyHash, payloadHash, cancellationToken) is { } conflict)
            return conflict;
        await DispatchIfQueuedAsync(row.Id, scope.ActorId, UserActorType, metadata.CorrelationId, metadata.CausationId,
            cancellationToken);
        return await FreshAsync(result, row.Id, cancellationToken);
    }

    public async Task<PrintCommandResultV1> ReprintAsync(PrintCommandMetadataV1 metadata, ReprintPrintJobRequestV1 request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        var start = await BeginCommandAsync(ReprintCommand, PrintingPermissionNamesV1.JobsReprint, metadata, request,
            request.JobId, request.ExpectedVersion, cancellationToken);
        if (start.Answer is { } early) return early;
        var (scope, keyHash, payloadHash, original) = (start.Scope!, start.KeyHash!, start.PayloadHash!, start.Row!);
        if (PrintReprintReason.Normalize(request.Reason) is not { } reason)
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.ReasonRequired);
        // R8 (5): no second print while a job of the same document is queued or sent without an outcome.
        if (await OpenJobExistsAsync(scope, original.DocumentId, null, cancellationToken))
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.DocumentPending);

        var now = clock.GetUtcNow();
        var row = new PrintJobRow
        {
            CompanyId = scope.CompanyId,
            Id = Guid.NewGuid(),
            Version = 1,
            Status = (int)PrintJobStatus.Queued,
            Origin = (int)PrintJobOrigin.ManualReprint,
            Trigger = original.Trigger,
            TriggerKey = null,
            SourceKind = original.SourceKind,
            SourceId = original.SourceId,
            SourceVersion = original.SourceVersion,
            SourceEventId = null,
            DocumentId = original.DocumentId,
            DocumentVersion = original.DocumentVersion,
            ContentMode = (int)PrintContentMode.OriginalOnly,
            Copies = 1,
            PrinterKey = original.PrinterKey ?? Target(),
            AttemptCount = 0,
            ReprintOfJobId = original.Id,
            ReprintReason = reason,
            RequestedBy = scope.ActorId,
            RequestedByType = UserActorType,
            QueuedAtUtc = now,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
        };
        database.Jobs.Add(row);
        database.JobEvents.Add(NewEvent(row, 1, PrintJobEventKind.ReprintRequested, UserActorType, scope.ActorId, now, reason,
            metadata.CorrelationId));
        Audit(row, "printing.job.reprint-requested.v1", "Reprint", null, "{}", UserActorType, scope.ActorId,
            PrintingPermissionNamesV1.JobsReprint, scope.RoleCodes, reason, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey);
        var result = Succeeded(metadata, row);
        AddCommand(scope, ReprintCommand, keyHash, payloadHash, row.Id, result, now);
        if (await SaveCommandAsync(scope, metadata, ReprintCommand, keyHash, payloadHash, cancellationToken) is { } conflict)
            return conflict;
        await DispatchIfQueuedAsync(row.Id, scope.ActorId, UserActorType, metadata.CorrelationId, metadata.CausationId,
            cancellationToken);
        return await FreshAsync(result, row.Id, cancellationToken);
    }

    public async Task<PrintCommandResultV1> RecordPhysicalOutcomeAsync(PrintCommandMetadataV1 metadata,
        RecordPhysicalOutcomeRequestV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        var start = await BeginCommandAsync(PhysicalOutcomeCommand, PrintingPermissionNamesV1.JobsConfirm, metadata, request,
            request.JobId, request.ExpectedVersion, cancellationToken);
        if (start.Answer is { } early) return early;
        var (scope, keyHash, payloadHash, row) = (start.Scope!, start.KeyHash!, start.PayloadHash!, start.Row!);
        if (row.Status != (int)PrintJobStatus.Sent)
            return await TerminalAsync(scope, metadata, PhysicalOutcomeCommand, keyHash, payloadHash, row.Id,
                Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.NotSent), cancellationToken);

        var now = clock.GetUtcNow();
        var before = AuditJson(row);
        var versionBefore = row.Version;
        if (request.Printed)
        {
            row.Status = (int)PrintJobStatus.Printed;
            row.PrintedAtUtc = now;
        }
        else
        {
            row.Status = (int)PrintJobStatus.Failed;
            row.FailedAtUtc = now;
            row.FailureCode = PrintFailureCodes.ReportedNotPrinted;
        }

        row.Version = checked(row.Version + 1);
        await AddEventAsync(row, request.Printed ? PrintJobEventKind.Printed : PrintJobEventKind.Failed, UserActorType,
            scope.ActorId, now, request.Printed ? null : PrintFailureCodes.ReportedNotPrinted, metadata.CorrelationId,
            cancellationToken);
        Audit(row, request.Printed ? "printing.job.printed.v1" : "printing.job.failed.v1",
            request.Printed ? "ConfirmPrinted" : "ReportNotPrinted", versionBefore, before, UserActorType, scope.ActorId,
            PrintingPermissionNamesV1.JobsConfirm, scope.RoleCodes,
            request.Printed ? "Fiziksel baskı yazıcı başında teyit edildi." : "Gönderilen iş basılmadı olarak bildirildi.",
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey);
        var result = Succeeded(metadata, row);
        AddCommand(scope, PhysicalOutcomeCommand, keyHash, payloadHash, row.Id, result, now);
        return await SaveCommandAsync(scope, metadata, PhysicalOutcomeCommand, keyHash, payloadHash, cancellationToken)
            ?? result;
    }

    public async Task<PrintCommandResultV1> PrintDocumentFirstAsync(PrintCommandMetadataV1 metadata,
        ManualFirstPrintRequestV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!ValidMetadata(metadata))
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.IdempotencyKeyInvalid);
        if (request.DocumentId == Guid.Empty || request.SourceId == Guid.Empty || request.SourceKind is null
            || !PrintingReceiptInboxContractV1.SourceKinds.Contains(request.SourceKind) || !Text(request.DocumentVersion, MaximumVersionLength))
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.RequestInvalid);
        var scope = await RequireAsync(PrintingPermissionNamesV1.DocumentsPrintFirst, cancellationToken);
        if (scope is null) return Refused(metadata, PrintCommandOutcomeV1.Denied, null);
        var keyHash = Sha256(metadata.IdempotencyKey);
        var payloadHash = Sha256(JsonSerializer.Serialize(request, Json));
        if (await PriorAsync(scope, metadata, FirstPrintCommand, keyHash, payloadHash, cancellationToken) is { } prior) return prior;
        if (PrintReprintReason.Normalize(request.Reason) is not { } reason)
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.ReasonRequired);

        var statuses = await database.Jobs.AsNoTracking().Where(job => job.DocumentId == request.DocumentId)
            .Select(job => job.Status).ToListAsync(cancellationToken);
        if (await RequireStillAsync(scope, PrintingPermissionNamesV1.DocumentsPrintFirst, cancellationToken) is false)
            return Refused(metadata, PrintCommandOutcomeV1.Denied, null);
        if (statuses.Any(status => PrintJobTransitions.BlocksAnotherPrint((PrintJobStatus)status)))
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.DocumentPending);
        // Only jobs stopped before any dispatch (Cancelled) leave the document unprinted; anything else needs a reprint.
        if (statuses.Any(status => status != (int)PrintJobStatus.Cancelled))
            return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.DocumentAlreadyPrinted);

        // R8 (4)/(5): the original is verified NOW with the actor's own vault read (owner, company, version, scan, access).
        if (documents is null) return Refused(metadata, PrintCommandOutcomeV1.Unavailable, null);
        PrintDocumentVerificationV1 verified;
        try
        {
            verified = await documents.VerifyOriginalAsync(request.DocumentId, request.DocumentVersion, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            verified = PrintDocumentVerificationV1.Unavailable;
        }

        if (await RequireStillAsync(scope, PrintingPermissionNamesV1.DocumentsPrintFirst, cancellationToken) is false)
            return Refused(metadata, PrintCommandOutcomeV1.Denied, null);
        switch (verified)
        {
            case PrintDocumentVerificationV1.Verified:
                break;
            case PrintDocumentVerificationV1.NotFound:
                return Refused(metadata, PrintCommandOutcomeV1.NotFound, null);
            case PrintDocumentVerificationV1.Denied:
                return Refused(metadata, PrintCommandOutcomeV1.Denied, null);
            case PrintDocumentVerificationV1.NotVerified:
                return Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.DocumentNotVerified);
            default:
                return Refused(metadata, PrintCommandOutcomeV1.Unavailable, null);
        }

        var now = clock.GetUtcNow();
        var row = new PrintJobRow
        {
            CompanyId = scope.CompanyId,
            Id = Guid.NewGuid(),
            Version = 1,
            Status = (int)PrintJobStatus.Queued,
            Origin = (int)PrintJobOrigin.ManualFirstPrint,
            Trigger = PrintTriggers.ManualFirstPrint,
            TriggerKey = null,
            SourceKind = request.SourceKind,
            SourceId = request.SourceId,
            SourceVersion = UnpinnedSourceVersion,
            SourceEventId = null,
            DocumentId = request.DocumentId,
            DocumentVersion = request.DocumentVersion,
            ContentMode = (int)PrintContentMode.OriginalOnly,
            Copies = 1,
            PrinterKey = Target(),
            AttemptCount = 0,
            ReprintOfJobId = null,
            ReprintReason = reason,
            RequestedBy = scope.ActorId,
            RequestedByType = UserActorType,
            QueuedAtUtc = now,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
        };
        database.Jobs.Add(row);
        database.JobEvents.Add(NewEvent(row, 1, PrintJobEventKind.FirstPrintRequested, UserActorType, scope.ActorId, now, reason,
            metadata.CorrelationId));
        Audit(row, "printing.job.first-print-requested.v1", "PrintFirst", null, "{}", UserActorType, scope.ActorId,
            PrintingPermissionNamesV1.DocumentsPrintFirst, scope.RoleCodes, reason, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey);
        var result = Succeeded(metadata, row);
        AddCommand(scope, FirstPrintCommand, keyHash, payloadHash, row.Id, result, now);
        // UX_PrintJobs_OpenPerDocument refuses a concurrent second open job of the document at save.
        if (await SaveCommandAsync(scope, metadata, FirstPrintCommand, keyHash, payloadHash, cancellationToken) is { } conflict)
            return conflict;
        await DispatchIfQueuedAsync(row.Id, scope.ActorId, UserActorType, metadata.CorrelationId, metadata.CausationId,
            cancellationToken);
        return await FreshAsync(result, row.Id, cancellationToken);
    }

    public async Task<CancelQueuedPrintResultV1> CancelQueuedForSourceAsync(CancelQueuedPrintRequestV1 request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || request.CompanyId != companyContext.CompanyId
            || request.SourceId == Guid.Empty || request.SourceEventId == Guid.Empty || !Text(request.SourceKind, 100)
            || !Text(request.CorrelationId, MaximumCorrelationLength) || request.CausationId is { Length: > MaximumCorrelationLength })
            throw new InvalidOperationException("Baskı durdurma isteği geçersiz veya şirket bağlamı dışında.");
        var companyId = request.CompanyId;
        DropStaleTracking();
        var rows = await database.Jobs.Where(job => job.SourceKind == request.SourceKind && job.SourceId == request.SourceId
            && job.Origin == (int)PrintJobOrigin.Automatic && job.Status == (int)PrintJobStatus.Queued).ToListAsync(cancellationToken);
        Fence(companyId);
        var actor = "inbox." + PrintingReceiptInboxContractV1.ConsumerName;
        var now = clock.GetUtcNow();
        var cancelled = 0;
        var kept = 0;
        foreach (var row in rows)
        {
            if (!PrintJobTransitions.CanCancel((PrintJobStatus)row.Status, row.DispatchClaimedAtUtc is not null))
            {
                // A claimed dispatch may already be on paper: its trace stays and a person resolves it.
                kept++;
                continue;
            }

            var before = AuditJson(row);
            var versionBefore = row.Version;
            row.Status = (int)PrintJobStatus.Cancelled;
            row.CancelledAtUtc = now;
            row.FailureCode = PrintFailureCodes.SubmissionSuperseded;
            row.Version = checked(row.Version + 1);
            await AddEventAsync(row, PrintJobEventKind.Cancelled, SystemActorType, actor, now, PrintFailureCodes.SubmissionSuperseded,
                request.CorrelationId, cancellationToken);
            Audit(row, "printing.job.cancelled.v1", "Cancel", versionBefore, before, SystemActorType, actor, actor, [],
                "Gönderim güncelliğini yitirdi; gönderilmemiş baskı işi durduruldu.", request.CorrelationId,
                request.CausationId ?? request.SourceEventId.ToString("D"), request.SourceEventId.ToString("D") + ":" + row.Id.ToString("D"));
            cancelled++;
        }

        if (cancelled == 0) return new(0, kept);
        try
        {
            Fence(companyId);
            await database.SaveChangesAsync(cancellationToken);
            return new(cancelled, kept);
        }
        catch
        {
            // A concurrent dispatch claimed a job in between: nothing is stopped; the inbox retries and re-measures.
            Reset();
            throw;
        }
    }

    public async Task<AutomaticPrintIntakeResultV1> EnqueueAsync(AutomaticPrintRequestV1 request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || request.CompanyId != companyContext.CompanyId
            || !PrintTriggers.IsKnown(request.Trigger) || request.SourceId == Guid.Empty || request.DocumentId == Guid.Empty
            || request.SourceEventId == Guid.Empty || !Text(request.SourceKind, 100) || !Text(request.SourceVersion, MaximumVersionLength)
            || !Text(request.DocumentVersion, MaximumVersionLength) || !Text(request.RequestedBy, 128)
            || !Text(request.CorrelationId, MaximumCorrelationLength) || request.CausationId is { Length: > MaximumCorrelationLength })
            throw new InvalidOperationException("Otomatik baskı isteği geçersiz veya şirket bağlamı dışında.");

        var companyId = request.CompanyId;
        var key = PrintTriggerKey.For(companyId, request.Trigger, request.DocumentId);
        var existing = await database.Jobs.AsNoTracking().Where(row => row.TriggerKey == key)
            .Select(row => (Guid?)row.Id).SingleOrDefaultAsync(cancellationToken);
        Fence(companyId);
        if (existing is { } known) return new(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, known);
        var open = await database.Jobs.AsNoTracking().Where(job => job.DocumentId == request.DocumentId
                && (job.Status == (int)PrintJobStatus.Queued || job.Status == (int)PrintJobStatus.Sent))
            .Select(job => (Guid?)job.Id).FirstOrDefaultAsync(cancellationToken);
        Fence(companyId);
        if (open is { } busy) return new(AutomaticPrintIntakeOutcomeV1.DocumentBusy, busy);
        // R9: a document that a person already printed (manual first print or reprint, sent/printed/failed) gets no
        // automatic job from a late event — no second physical copy is produced on its own.
        var handled = await database.Jobs.AsNoTracking().Where(job => job.DocumentId == request.DocumentId
                && job.Status != (int)PrintJobStatus.Cancelled)
            .Select(job => (Guid?)job.Id).FirstOrDefaultAsync(cancellationToken);
        Fence(companyId);
        if (handled is { } earlier) return new(AutomaticPrintIntakeOutcomeV1.DocumentAlreadyPrinted, earlier);

        var now = clock.GetUtcNow();
        var row = new PrintJobRow
        {
            CompanyId = companyId,
            Id = Guid.NewGuid(),
            Version = 1,
            Status = (int)PrintJobStatus.Queued,
            Origin = (int)PrintJobOrigin.Automatic,
            Trigger = request.Trigger,
            TriggerKey = key,
            SourceKind = request.SourceKind,
            SourceId = request.SourceId,
            SourceVersion = request.SourceVersion,
            SourceEventId = request.SourceEventId,
            DocumentId = request.DocumentId,
            DocumentVersion = request.DocumentVersion,
            ContentMode = (int)PrintContentMode.OriginalOnly,
            Copies = 1,
            PrinterKey = Target(),
            AttemptCount = 0,
            RequestedBy = request.RequestedBy,
            RequestedByType = SystemActorType,
            QueuedAtUtc = now,
            CorrelationId = request.CorrelationId,
            CausationId = request.CausationId,
        };
        var systemActor = "inbox." + PrintingReceiptInboxContractV1.ConsumerName;
        database.Jobs.Add(row);
        database.JobEvents.Add(NewEvent(row, 1, PrintJobEventKind.Queued, SystemActorType, systemActor, now, null,
            request.CorrelationId));
        Audit(row, "printing.job.queued.v1", "Queue", null, "{}", SystemActorType, systemActor, systemActor, [],
            "Onaya gönderilen kaydın asıl dekontu bir kez otomatik baskı kuyruğuna alındı.", request.CorrelationId,
            request.CausationId ?? request.SourceEventId.ToString("D"), request.SourceEventId.ToString("D"));
        try
        {
            Fence(companyId);
            await database.SaveChangesAsync(cancellationToken);
            return new(AutomaticPrintIntakeOutcomeV1.Queued, row.Id);
        }
        catch (DbUpdateException)
        {
            // A concurrent delivery of the same document won the unique index: answer its job, write nothing more.
            Reset();
            var winner = await database.Jobs.AsNoTracking().Where(job => job.TriggerKey == key)
                .Select(job => (Guid?)job.Id).SingleOrDefaultAsync(cancellationToken);
            Fence(companyId);
            if (winner is { } id) return new(AutomaticPrintIntakeOutcomeV1.AlreadyQueued, id);
            // Or a concurrent manual print of the same document won the open-job index: no automatic job is added.
            var busyNow = await database.Jobs.AsNoTracking().Where(job => job.DocumentId == request.DocumentId
                    && (job.Status == (int)PrintJobStatus.Queued || job.Status == (int)PrintJobStatus.Sent))
                .Select(job => (Guid?)job.Id).FirstOrDefaultAsync(cancellationToken);
            Fence(companyId);
            if (busyNow is { } other) return new(AutomaticPrintIntakeOutcomeV1.DocumentBusy, other);
            throw;
        }
        catch
        {
            Reset();
            throw;
        }
    }

    public Task<bool> DispatchIfQueuedAsync(Guid jobId, string actorId, string correlationId, string? causationId,
        CancellationToken cancellationToken) =>
        DispatchIfQueuedAsync(jobId, actorId, SystemActorType, correlationId, causationId, cancellationToken);

    private async Task<bool> DispatchIfQueuedAsync(Guid jobId, string actorId, string actorType, string correlationId,
        string? causationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || jobId == Guid.Empty
            || !Text(actorId, 128) || !Text(correlationId, MaximumCorrelationLength)) return false;
        var companyId = companyContext.CompanyId;

        // 1. Claim: only a queued, unclaimed job; the expected version makes a second dispatcher lose here.
        DropStaleTracking();
        var row = await database.Jobs.SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
        Fence(companyId);
        if (row is null || row.Status != (int)PrintJobStatus.Queued || row.DispatchClaimedAtUtc is not null)
        {
            Reset();
            return false;
        }

        var claimedAt = clock.GetUtcNow();
        row.DispatchClaimedAtUtc = claimedAt;
        row.AttemptCount = checked(row.AttemptCount + 1);
        row.Version = checked(row.Version + 1);
        try
        {
            Fence(companyId);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            Reset();
            return false;
        }

        // 2. Ask the printer port once. No target, no adapter or any exception is a recorded failure, never a throw.
        PrintDispatchResultV1 answer;
        string? failure = null;
        if (row.PrinterKey is not { Length: > 0 } target)
        {
            answer = new(PrintDispatchOutcomeV1.Unavailable);
            failure = PrintFailureCodes.PrinterTargetMissing;
        }
        else
        {
            try
            {
                answer = await printer.SendAsync(new PrintDispatchRequestV1(row.CompanyId, row.Id, row.AttemptCount, target,
                    row.DocumentId, row.DocumentVersion, PrintContentMode.OriginalOnly, row.Copies), cancellationToken)
                    ?? new PrintDispatchResultV1(PrintDispatchOutcomeV1.Unavailable);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The claim stays: the job reads "kuyrukta, gönderim yanıtsız" and a person may retry it.
                Reset();
                throw;
            }
            catch (Exception)
            {
                answer = new(PrintDispatchOutcomeV1.Unavailable);
                failure = PrintFailureCodes.DispatchError;
            }
        }

        // 3. Record the answer on the claimed version.
        var now = clock.GetUtcNow();
        var before = AuditJson(row);
        var versionBefore = row.Version;
        row.DispatchClaimedAtUtc = null;
        if (answer.Outcome == PrintDispatchOutcomeV1.Accepted)
        {
            row.Status = (int)PrintJobStatus.Sent;
            row.SentAtUtc = now;
        }
        else
        {
            row.Status = (int)PrintJobStatus.Failed;
            row.FailedAtUtc = now;
            row.FailureCode = failure ?? (answer.Outcome == PrintDispatchOutcomeV1.Rejected
                ? PrintFailureCodes.PrinterRejected : PrintFailureCodes.PrinterUnavailable);
        }

        row.Version = checked(row.Version + 1);
        var sent = row.Status == (int)PrintJobStatus.Sent;
        await AddEventAsync(row, sent ? PrintJobEventKind.Sent : PrintJobEventKind.Failed, actorType, actorId, now,
            sent ? null : row.FailureCode, correlationId, cancellationToken);
        Audit(row, sent ? "printing.job.sent.v1" : "printing.job.failed.v1", sent ? "Send" : "Fail", versionBefore, before,
            actorType, actorId, actorType == SystemActorType ? actorId : PrintingPermissionNamesV1.JobsRetry, [],
            sent ? "Yazıcı işi kabul etti; bu fiziksel baskı teyidi değildir." : "Baskı işi yazıcıya gönderilemedi.",
            correlationId, causationId, row.Id.ToString("D") + ":" + row.AttemptCount.ToString(CultureInfo.InvariantCulture));
        try
        {
            Fence(companyId);
            await database.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // The claim stays recorded; the job is visible as queued with an unanswered dispatch and can be retried.
            Reset();
            return false;
        }
    }

    private async Task<CommandStart> BeginCommandAsync<TRequest>(string command, string permission,
        PrintCommandMetadataV1 metadata, TRequest request, Guid jobId, string? expectedVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ValidMetadata(metadata))
            return new(Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.IdempotencyKeyInvalid));
        if (jobId == Guid.Empty || expectedVersion is null || expectedVersion.Length > MaximumVersionLength)
            return new(Refused(metadata, PrintCommandOutcomeV1.ValidationFailed, PrintCommandCodesV1.RequestInvalid));
        var scope = await RequireAsync(permission, cancellationToken);
        if (scope is null) return new(Refused(metadata, PrintCommandOutcomeV1.Denied, null));
        var keyHash = Sha256(metadata.IdempotencyKey);
        var payloadHash = Sha256(JsonSerializer.Serialize(request, Json));
        if (await PriorAsync(scope, metadata, command, keyHash, payloadHash, cancellationToken) is { } prior)
            return new(prior);
        var row = await database.Jobs.SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
        if (await RequireStillAsync(scope, permission, cancellationToken) is false)
        {
            Reset();
            return new(Refused(metadata, PrintCommandOutcomeV1.Denied, null));
        }

        if (row is null || row.CompanyId != scope.CompanyId)
        {
            Reset();
            return new(Refused(metadata, PrintCommandOutcomeV1.NotFound, null));
        }

        if (VersionText(row.Version) != expectedVersion)
            return new(await TerminalAsync(scope, metadata, command, keyHash, payloadHash, row.Id,
                Refused(metadata, PrintCommandOutcomeV1.VersionConflict, PrintCommandCodesV1.VersionConflict),
                cancellationToken));
        return new(null, scope, keyHash, payloadHash, row);
    }

    private async Task<PrintCommandResultV1?> PriorAsync(Scope scope, PrintCommandMetadataV1 metadata, string command,
        string keyHash, string payloadHash, CancellationToken cancellationToken)
    {
        var prior = await database.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Command == command && row.KeyHash == keyHash, cancellationToken);
        Fence(scope.CompanyId);
        if (prior is null) return null;
        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, scope.ActorId, StringComparison.Ordinal))
            return Refused(metadata, PrintCommandOutcomeV1.IdempotencyConflict, null);
        var stored = JsonSerializer.Deserialize<PrintCommandResultV1>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı baskı komut sonucu okunamadı.");
        return stored with { IsReplay = true };
    }

    /// <summary>A refusal that names an existing job (version conflict, wrong state) is stored so its key replays it.</summary>
    private async Task<PrintCommandResultV1> TerminalAsync(Scope scope, PrintCommandMetadataV1 metadata, string command,
        string keyHash, string payloadHash, Guid jobId, PrintCommandResultV1 result, CancellationToken cancellationToken)
    {
        Reset();
        AddCommand(scope, command, keyHash, payloadHash, jobId, result, clock.GetUtcNow());
        return await SaveCommandAsync(scope, metadata, command, keyHash, payloadHash, cancellationToken) ?? result;
    }

    private async Task<PrintCommandResultV1?> SaveCommandAsync(Scope scope, PrintCommandMetadataV1 metadata, string command,
        string keyHash, string payloadHash, CancellationToken cancellationToken)
    {
        try
        {
            Fence(scope.CompanyId);
            await database.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException)
        {
            Reset();
            return await PriorAsync(scope, metadata, command, keyHash, payloadHash, cancellationToken)
                ?? Refused(metadata, PrintCommandOutcomeV1.VersionConflict, PrintCommandCodesV1.ConcurrentChange);
        }
        catch
        {
            Reset();
            throw;
        }
    }

    private async Task<bool> OpenJobExistsAsync(Scope scope, Guid documentId, Guid? except, CancellationToken cancellationToken)
    {
        var open = await database.Jobs.AsNoTracking().AnyAsync(job => job.DocumentId == documentId
            && (except == null || job.Id != except)
            && (job.Status == (int)PrintJobStatus.Queued || job.Status == (int)PrintJobStatus.Sent), cancellationToken);
        Fence(scope.CompanyId);
        return open;
    }

    private async Task<PrintCommandResultV1> FreshAsync(PrintCommandResultV1 result, Guid jobId,
        CancellationToken cancellationToken)
    {
        var row = await database.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
        return row is null ? result : result with { Job = View(row) };
    }

    private void AddCommand(Scope scope, string command, string keyHash, string payloadHash, Guid? jobId,
        PrintCommandResultV1 result, DateTimeOffset now) => database.Commands.Add(new PrintCommandRow
    {
        CompanyId = scope.CompanyId,
        Command = command,
        KeyHash = keyHash,
        ActorId = scope.ActorId,
        PayloadHash = payloadHash,
        JobId = jobId,
        ResultJson = JsonSerializer.Serialize(result, Json),
        RecordedAtUtc = now,
    });

    private async Task AddEventAsync(PrintJobRow row, PrintJobEventKind kind, string actorType, string actorId,
        DateTimeOffset at, string? detail, string correlationId, CancellationToken cancellationToken)
    {
        var last = await database.JobEvents.AsNoTracking().Where(step => step.JobId == row.Id)
            .Select(step => (int?)step.Sequence).MaxAsync(cancellationToken);
        database.JobEvents.Add(NewEvent(row, (last ?? 0) + 1, kind, actorType, actorId, at, detail, correlationId));
    }

    private static PrintJobEventRow NewEvent(PrintJobRow row, int sequence, PrintJobEventKind kind, string actorType,
        string actorId, DateTimeOffset at, string? detail, string correlationId) => new()
    {
        CompanyId = row.CompanyId,
        JobId = row.Id,
        Sequence = sequence,
        Kind = (int)kind,
        StatusAfter = row.Status,
        ActorType = actorType,
        ActorId = actorId,
        AtUtc = at,
        Detail = detail,
        CorrelationId = correlationId,
    };

    private void Audit(PrintJobRow row, string eventType, string operation, long? versionBefore, string before,
        string actorType, string actorId, string permissionCode, IReadOnlyCollection<string> roleCodes, string reason,
        string correlationId, string? causationId, string idempotencyKey) => auditEvents.Enqueue(new AuditEventDraft(
        row.CompanyId,
        eventType,
        EntityType,
        row.Id.ToString("D"),
        operation,
        versionBefore,
        row.Version,
        actorType == SystemActorType ? AuditActorTypes.System : AuditActorTypes.User,
        actorId,
        permissionCode,
        roleCodes,
        before,
        AuditJson(row),
        reason,
        null,
        AuditAiInvolvement.None,
        null,
        actorType == SystemActorType ? SourceChannels.System : SourceChannels.Web,
        null,
        null,
        correlationId,
        causationId,
        idempotencyKey));

    private async Task<Scope?> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId) || !companyContext.IsResolved
            || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            return null;
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !Matches(companyId, actorId)) return null;
        return new Scope(companyId, actorId, [.. granted.RoleCodes.Order(StringComparer.Ordinal)]);
    }

    private async Task<bool> RequireStillAsync(Scope scope, string permission, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(permission, cancellationToken);
        return current is not null && current.CompanyId == scope.CompanyId
            && string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal);
    }

    private bool Matches(Guid companyId, string actorId) => companyContext.IsResolved && companyContext.CompanyId == companyId
        && currentUser.IsAuthenticated && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && currentUser.CanAccessCompany(companyId);

    private void Fence(Guid companyId)
    {
        if (!companyContext.IsResolved || companyId == Guid.Empty || companyContext.CompanyId != companyId)
            throw new InvalidOperationException("Baskı kaydının şirket bağlamı değişti.");
    }

    /// <summary>
    /// Claim and cancel decisions must read the job as stored NOW. A tracked row from an earlier step of the same scope
    /// (e.g. the intake's insert) would answer from memory and miss another dispatcher's claim. With nothing pending,
    /// the tracker is cleared so the next query reads fresh; pending work of the caller is never discarded.
    /// </summary>
    private void DropStaleTracking()
    {
        if (!database.ChangeTracker.HasChanges()) database.ChangeTracker.Clear();
    }

    private void Reset()
    {
        database.ChangeTracker.Clear();
        auditOwner?.DiscardPending();
    }

    private string? Target() => string.IsNullOrWhiteSpace(options.AutomaticReceiptPrinterKey)
        ? null : options.AutomaticReceiptPrinterKey.Trim();

    private static bool ValidMetadata(PrintCommandMetadataV1 metadata) =>
        !string.IsNullOrWhiteSpace(metadata.IdempotencyKey) && metadata.IdempotencyKey.Length <= MaximumIdempotencyKeyLength
        && string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
        && Text(metadata.CorrelationId, MaximumCorrelationLength) && metadata.CausationId is not { Length: > MaximumCorrelationLength };

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum;

    private static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);

    private static PrintCommandResultV1 Succeeded(PrintCommandMetadataV1 metadata, PrintJobRow row) =>
        new(PrintCommandOutcomeV1.Succeeded, View(row), false, metadata.CorrelationId, null);

    private static PrintCommandResultV1 Refused(PrintCommandMetadataV1 metadata, PrintCommandOutcomeV1 outcome, string? code) =>
        new(outcome, null, false, metadata.CorrelationId ?? string.Empty, code);

    internal static PrintJobViewV1 View(PrintJobRow row) => new(
        row.Id,
        row.CompanyId,
        (PrintJobStatus)row.Status,
        (PrintJobOrigin)row.Origin,
        row.Trigger,
        row.SourceKind,
        row.SourceId,
        row.DocumentId,
        row.DocumentVersion,
        row.PrinterKey,
        row.AttemptCount,
        row.DispatchClaimedAtUtc is not null,
        row.FailureCode,
        row.ReprintOfJobId,
        row.ReprintReason,
        row.RequestedBy,
        row.QueuedAtUtc,
        row.SentAtUtc,
        row.PrintedAtUtc,
        row.FailedAtUtc,
        row.CancelledAtUtc,
        VersionText(row.Version));

    private static PrintJobEventViewV1 EventView(PrintJobEventRow row) => new(
        row.Sequence,
        (PrintJobEventKind)row.Kind,
        (PrintJobStatus)row.StatusAfter,
        row.ActorType,
        row.ActorId,
        row.AtUtc,
        row.Detail);

    private static string AuditJson(PrintJobRow row) => JsonSerializer.Serialize(View(row), Json);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);

    private sealed record CommandStart(
        PrintCommandResultV1? Answer,
        Scope? Scope = null,
        string? KeyHash = null,
        string? PayloadHash = null,
        PrintJobRow? Row = null);
}

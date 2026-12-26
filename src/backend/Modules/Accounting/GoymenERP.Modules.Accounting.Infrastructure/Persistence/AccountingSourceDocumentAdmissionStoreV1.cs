using System.Globalization;
using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// B-04b: the admission store of the source document acceptance port. Every write is ONE <c>SaveChanges</c> of the active
/// company: the admission row (the attempt record and, once final, the terminal refusal record), the draft voucher with
/// its lines when admitted, and the audit event. The draft goes only to Accounting's own tables; the open period that
/// covers the document date (if any) is stamped on it, otherwise it carries none ("dönem bekliyor", KLN-D15). A lost
/// race (the same key, the unique indexes or the row version) surfaces as <see cref="AccountingStoreCodes.ConcurrentChange"/>.
/// </summary>
public sealed class AccountingSourceDocumentAdmissionStoreV1(
    AccountingDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider)
    : IAccountingSourceDocumentAdmissionStoreV1, IAccountingWaitingSourceDocumentReadV1, IAccountingWaitingRetryAuditV1
{
    private const int OpenPeriod = 1;
    private const int DraftStatus = 1;
    private const string EntityType = "Accounting.SourceDocumentAdmission";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<AccountingSourceDocumentAdmissionRecordV1?> FindAdmissionAsync(
        string keyHash,
        string documentKind,
        Guid invoiceId,
        long finalizedVersion,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        ArgumentException.ThrowIfNullOrWhiteSpace(keyHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentKind);
        await RequireNotCancelled(documentKind, invoiceId, finalizedVersion, cancellationToken);
        var rows = await dbContext.SourceDocumentAdmissions.AsNoTracking()
            .Where(row => row.IdempotencyKeyHash == keyHash
                || (row.DocumentKind == documentKind && row.InvoiceId == invoiceId && row.FinalizedVersion == finalizedVersion))
            .ToListAsync(cancellationToken);
        var found = rows.FirstOrDefault(row => string.Equals(row.IdempotencyKeyHash, keyHash, StringComparison.Ordinal))
            ?? rows.FirstOrDefault();
        return found is null ? null : Restore(found);
    }

    public async Task<AccountingSourceDocumentAdmissionRecordV1> WriteAsync(
        AccountingSourceDocumentAdmissionWriteV1 write,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        RequireCompany();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            await RequireNotCancelled(write.Request.DocumentKind, write.Request.InvoiceId, write.Request.FinalizedVersion, cancellationToken);
            var result = await WriteCoreAsync(write, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        // Any of the four deadlock shapes, also when a nested store already wrapped it (module classifier).
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception)
            || exception is AccountingStoreException { InnerException: { } inner } && AccountingStore.IsPeriodTransactionDeadlock(inner))
        {
            // SQL Server has already rolled back a deadlock victim; do not replace the retryable failure with a second rollback error.
            dbContext.ChangeTracker.Clear();
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Source cancellation or admission won the concurrent transaction.");
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task RequireNotCancelled(string kind, Guid invoiceId, long version, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var cancelled = await dbContext.SourceInvoiceCancellations.AsNoTracking().AnyAsync(x => x.DocumentKind == kind
            && x.InvoiceId == invoiceId && x.FinalizedVersion == version, cancellationToken);
        if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Şirket bağlamı değişti.");
        if (cancelled) throw new AccountingStoreException(AccountingSourceDocumentAdmissionReasonsV1.SourceCancelled,
            "Kaynak fatura iptal edilmiştir; gecikmiş kesinleştirme yeni fiş oluşturmaz.");
    }

    private async Task<AccountingSourceDocumentAdmissionRecordV1> WriteCoreAsync(
        AccountingSourceDocumentAdmissionWriteV1 write, CancellationToken cancellationToken)
    {
        RequireCompany();
        ArgumentNullException.ThrowIfNull(write);
        RequireMetadata(write.Metadata);
        var request = write.Request ?? throw new ArgumentException("A request is required.", nameof(write));
        if (request.CompanyId != companyContext.CompanyId)
        {
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch,
                "The admission is not for the active company.");
        }

        if (write.ExpectedVersion < 0 || write.KeyHash is not { Length: 64 } || write.RequestHash is not { Length: 64 }
            || string.IsNullOrWhiteSpace(write.ReasonCode)
            || (write.Status == AccountingSourceDocumentAdmissionStatusV1.Admitted) != (write.Draft is not null))
        {
            throw new ArgumentException("A consistent admission write is required.", nameof(write));
        }

        var now = timeProvider.GetUtcNow();
        var companyId = companyContext.CompanyId;
        // AG-078: read inside the Serializable write, so a rejection cannot slip in between and leave an approvable draft.
        if (write.Draft is not null && AccountingEmployeeAdvanceRejectionV1.RejectionOf(request) is { } rejection
            && await dbContext.SourceDocumentAdmissions.AsNoTracking()
                .AnyAsync(row => row.CompanyId == companyId && row.SourceDocumentId == rejection, cancellationToken))
        {
            write = write with
            {
                Status = AccountingSourceDocumentAdmissionStatusV1.Waiting, Draft = null,
                ReasonCode = AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending,
                WaitingRequestJson = AccountingWaitingSourceDocumentV1.Freeze(request),
            };
        }

        // FNS-D249: the expense voucher was read before this transaction; a reversal proposed since then leaves nothing to close.
        if (write.Draft is { } receivable && request.DocumentKind == AccountingSourceDocumentKindsV1.RejectedExpenseReceivable)
        {
            await AccountingRejectedExpenseReceivableGuardV1.LockAsync(dbContext, companyId, request.InvoiceId, cancellationToken);
            var standing = await AccountingPostingAccountMappingStoreV1.ReadStandingExpenseAsync(dbContext, request.InvoiceId, cancellationToken);
            if (!AccountingRejectedExpenseReceivableV1.StillCloses([.. receivable.Lines.Select(line =>
                new AccountingPostedExpenseLineV1(line.MappingKey, line.Side, line.AccountId, line.Amount))], standing))
            {
                write = write with
                {
                    Status = AccountingSourceDocumentAdmissionStatusV1.Waiting, Draft = null,
                    ReasonCode = AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending,
                    WaitingRequestJson = AccountingWaitingSourceDocumentV1.Freeze(request),
                };
            }
        }

        if (AccountingEmployeeAdvanceRejectionV1.OriginalOf(request) is { } original)
        {
            await CloseRejectedDraftAsync(original, write.Metadata, now, cancellationToken);
        }

        var existing = await dbContext.SourceDocumentAdmissions
            .SingleOrDefaultAsync(row => row.SourceDocumentId == request.SourceDocumentId, cancellationToken);
        // The same Serializable admission key is held by classification writers. A newly created revision cannot
        // slip between plan resolution and the actual voucher write, including a previously absent revision.
        if (write.Draft is not null)
        {
            var revisions = await dbContext.FiscalClassificationRevisions.AsNoTracking()
                .Where(x => x.SourceDocumentId == request.SourceDocumentId).GroupBy(x => x.SourceLineId)
                .Select(group => new { SourceLineId = group.Key, Version = group.Max(x => x.Version) }).ToListAsync(cancellationToken);
            var expected = write.Draft.FiscalClassificationVersions;
            if (revisions.Any(x => expected is null || !expected.TryGetValue(x.SourceLineId, out var version) || version != x.Version)
                || expected is not null && expected.Any(pair => pair.Value != (revisions.SingleOrDefault(x => x.SourceLineId == pair.Key)?.Version ?? 0)))
                throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Classification revision changed before voucher creation.");
        }
        AccountingSourceDocumentAdmissionRow row;
        string before;
        long? versionBefore;
        if (write.ExpectedVersion == 0)
        {
            if (existing is not null)
            {
                throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                    "The source document was admitted by another write first; nothing was stored.");
            }

            row = new AccountingSourceDocumentAdmissionRow
            {
                CompanyId = companyId,
                SourceDocumentId = request.SourceDocumentId,
                DocumentKind = request.DocumentKind,
                InvoiceId = request.InvoiceId,
                FinalizedVersion = request.FinalizedVersion,
                IdempotencyKeyHash = write.KeyHash,
                RequestHash = write.RequestHash,
                SourceActorId = request.SourceActorId,
                RequestJson = write.WaitingRequestJson,
                OwnerProfileId = request.Finance?.OwnerProfileId,
                OwnerProfileVersion = request.Finance?.OwnerProfileVersion,
                Version = 1,
                AttemptCount = 1,
                FirstAttemptedAtUtc = now,
                CreatedAtUtc = now,
            };
            dbContext.SourceDocumentAdmissions.Add(row);
            before = "{}";
            versionBefore = null;
        }
        else
        {
            row = existing ?? throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The waiting admission is gone; nothing was stored.");
            if (row.Version != write.ExpectedVersion
                || row.Status != (int)AccountingSourceDocumentAdmissionStatusV1.Waiting)
            {
                throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                    "The admission changed first; nothing was stored.");
            }

            if ((!string.Equals(row.RequestHash, write.RequestHash, StringComparison.Ordinal)
                    && (row.ReasonCode is not (AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending
                            or AccountingSourceDocumentAdmissionReasonsV1.FinanceTlPending
                            or AccountingSourceDocumentAdmissionReasonsV1.FinanceRatePending)
                        || !string.Equals(row.RequestHash, write.ReplacedRequestHash, StringComparison.Ordinal)))
                || !string.Equals(row.IdempotencyKeyHash, write.KeyHash, StringComparison.Ordinal))
            {
                throw new AccountingStoreException(AccountingSourceDocumentStoreCodesV1.ContentConflict,
                    "The key was used with other document content.");
            }

            before = AuditJson(row);
            versionBefore = row.Version;
            // A row that waited before its content was stored takes it from the next offer: the same hash proves the same content.
            if ((row.RequestJson is null || !string.Equals(row.RequestHash, write.RequestHash, StringComparison.Ordinal))
                && write.WaitingRequestJson is not null)
            {
                row.RequestJson = write.WaitingRequestJson;
            }

            row.RequestHash = write.RequestHash;
            row.Version += 1;
            row.AttemptCount = checked(row.AttemptCount + 1);
        }

        row.Status = (int)write.Status;
        row.ReasonCode = write.ReasonCode;
        row.LastAttemptedAtUtc = now;
        row.CorrelationId = write.Metadata.CorrelationId;
        row.UpdatedAtUtc = now;
        if (write.Draft is { } draft)
        {
            row.VoucherDraftId = draft.DraftId;
            await AddDraftAsync(request, draft, now, cancellationToken);
            AddPreparation(row, write.Preparation, now);
        }

        var (eventType, operation, reason) = write.Status switch
        {
            AccountingSourceDocumentAdmissionStatusV1.Admitted => ("accounting.source-document-admission.admitted.v1",
                "Admit", "Kaynak belge icin taslak fis olusturuldu"),
            AccountingSourceDocumentAdmissionStatusV1.Waiting => ("accounting.source-document-admission.waiting.v1",
                "Wait", "Kaynak belge hesap eslemesi bekliyor"),
            _ => ("accounting.source-document-admission.refused.v1", "Refuse", "Kaynak belge kabul edilmedi"),
        };
        Audit(write.Metadata, row, eventType, operation, versionBefore, before, AuditJson(row), reason);
        await SaveAsync(cancellationToken);
        return Restore(row);
    }

    /// <summary>A posted voucher stays as it is; only an open draft of the rejected movement is closed, once, by the system: Finance's event closes it.</summary>
    private async Task CloseRejectedDraftAsync(Guid original, AccountingCommandMetadata metadata, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var draft = await dbContext.SourceDocumentVoucherDrafts.SingleOrDefaultAsync(
            row => row.CompanyId == companyId && row.SourceDocumentId == original && row.Status == DraftStatus, cancellationToken);
        if (draft is null)
        {
            return;
        }

        // The reversal path may have stored the rejection first; with its only draft closed and no other voucher there is nothing to turn around.
        var movement = draft.InvoiceId;
        var kind = draft.DocumentKind;
        if (!await dbContext.SourceDocumentVoucherDrafts.AnyAsync(row => row.CompanyId == companyId && row.DocumentKind == kind
            && row.InvoiceId == movement && row.Id != draft.Id && row.Status != AccountingSourceVoucherDraftStatusV1.Closed, cancellationToken))
        {
            var waiting = await dbContext.FinanceRejectionReversals.Where(row => row.CompanyId == companyId && row.SourceKind == kind
                && row.SourceId == movement && row.Status == (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal).ToListAsync(cancellationToken);
            RequireCompany();
            AccountingStore.FinishClosedAdvanceRejections(waiting, auditEvents, metadata, now);
        }

        var version = draft.Version;
        draft.Status = AccountingSourceVoucherDraftStatusV1.Closed;
        draft.Version = checked(version + 1);
        draft.UpdatedAtUtc = now;
        auditEvents.Enqueue(new AuditEventDraft(companyId, "accounting.source-voucher.source-rejected.v1", "Accounting.SourceVoucher",
            draft.Id.ToString("D"), "CloseRejectedSource", version, draft.Version, AuditActorTypes.System, metadata.ActorId,
            metadata.PermissionCode, metadata.RoleCodes, JsonSerializer.Serialize(new { status = DraftStatus }, Json),
            JsonSerializer.Serialize(new { status = AccountingSourceVoucherDraftStatusV1.Closed, sourceDocumentId = original }, Json),
            AccountingEmployeeAdvanceRejectionV1.ClosedReasonOf(draft.DocumentKind), null, AuditAiInvolvement.None, null, metadata.SourceChannel,
            metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
    }

    /// <summary>The person's command records and audit event share the draft's transaction: no draft exists without its preparer, or the reverse.</summary>
    private void AddPreparation(AccountingSourceDocumentAdmissionRow row, AccountingSourceDocumentPreparationV1? preparation, DateTimeOffset now)
    {
        if (preparation is null)
        {
            return;
        }

        RequireMetadata(preparation.Person);
        dbContext.Commands.AddRange(preparation.Commands.Select(record => new AccountingCommandRow
        {
            CompanyId = row.CompanyId,
            CommandName = record.CommandName,
            IdempotencyKeyHash = record.IdempotencyKeyHash,
            ActorId = record.ActorId,
            PayloadHash = record.RequestHash,
            ResultJson = record.ResultJson,
            CorrelationId = record.OriginalCorrelationId,
            RecordedAtUtc = now,
        }));
        var person = preparation.Person;
        auditEvents.Enqueue(new AuditEventDraft(row.CompanyId, preparation.EventType, "Accounting.SourceVoucher", row.VoucherDraftId!.Value.ToString("D"),
            preparation.Operation, null, 1, AuditActorTypes.User, person.ActorId, person.PermissionCode, person.RoleCodes, "{}",
            preparation.ContentJson, preparation.Reason, null, AuditAiInvolvement.None, null, person.SourceChannel, person.ClientIpAddress,
            person.UserAgent, person.CorrelationId, person.CausationId, person.IdempotencyKey));
    }

    private async Task AddDraftAsync(
        AccountingSourceDocumentAdmissionRequestV1 request,
        AccountingSourceDocumentVoucherDraftV1 draft,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var periodId = await dbContext.Periods.AsNoTracking()
            .Where(period => period.Status == OpenPeriod && period.StartsOn <= request.DocumentDate
                && period.EndsOn >= request.DocumentDate)
            .Select(period => (Guid?)period.Id)
            .FirstOrDefaultAsync(cancellationToken);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Net, out var documentNet);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Vat, out var documentVat);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Withholding, out var documentWithholding);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.DocumentTotals.Payable, out var documentPayable);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.FunctionalTotals.Net, out var functionalNet);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.FunctionalTotals.Vat, out var functionalVat);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.FunctionalTotals.Withholding, out var functionalWithholding);
        _ = AccountingSourceDocumentAmountsV1.TryParse(request.FunctionalTotals.Payable, out var functionalPayable);
        dbContext.SourceDocumentVoucherDrafts.Add(new AccountingSourceDocumentVoucherDraftRow
        {
            CompanyId = companyId,
            Id = draft.DraftId,
            DocumentKind = request.DocumentKind,
            SourceDocumentId = request.SourceDocumentId,
            InvoiceId = request.InvoiceId,
            FinalizedVersion = request.FinalizedVersion,
            SourceActorId = request.SourceActorId,
            PartyId = request.PartyId == Guid.Empty ? null : request.PartyId,
            EmployeeId = request.Finance?.EmployeeId,
            CurrencyId = request.CurrencyId,
            ExchangeRate = request.ExchangeRate,
            DocumentDate = request.DocumentDate,
            DueDate = request.DueDate,
            PeriodId = periodId,
            MappingVersion = draft.MappingVersion,
            FiscalClassificationVersionsJson = draft.FiscalClassificationVersions is { Count: > 0 }
                ? JsonSerializer.Serialize(draft.FiscalClassificationVersions, Json) : null,
            Status = DraftStatus,
            OfficialInvoiceNo = request.OfficialInvoiceNo,
            DocumentNet = documentNet,
            DocumentVat = documentVat,
            DocumentWithholding = documentWithholding,
            DocumentPayable = documentPayable,
            AdvanceAmount = request.Finance?.AdvanceAmount is { } advance ? decimal.Parse(advance, CultureInfo.InvariantCulture) : null,
            FunctionalNet = functionalNet,
            FunctionalVat = functionalVat,
            FunctionalWithholding = functionalWithholding,
            FunctionalPayable = functionalPayable,
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        foreach (var line in draft.Lines)
        {
            var row = new AccountingSourceDocumentVoucherDraftLineRow
            {
                CompanyId = companyId,
                DraftId = draft.DraftId,
                LineNumber = line.LineNumber,
                MappingKey = line.MappingKey,
                Side = line.Side,
                AccountId = line.AccountId,
                Amount = line.Amount,
                SourceLineNumber = line.SourceLineNumber,
                VatRateCode = line.VatRateCode,
            };
            AccountingForeignLines.Write(row, line.Foreign);
            dbContext.SourceDocumentVoucherDraftLines.Add(row);
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "Another write changed the same admission first; nothing was stored.", exception);
        }
        catch (DbUpdateException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The same key or document was admitted by another write first; nothing was stored.", exception);
        }
    }

    private void Audit(
        AccountingCommandMetadata metadata,
        AccountingSourceDocumentAdmissionRow row,
        string eventType,
        string operation,
        long? versionBefore,
        string before,
        string after,
        string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            row.CompanyId,
            eventType,
            EntityType,
            row.SourceDocumentId.ToString("D"),
            operation,
            versionBefore,
            row.Version,
            AuditActorTypes.User,
            metadata.ActorId,
            metadata.PermissionCode,
            metadata.RoleCodes,
            before,
            after,
            reason,
            null,
            AuditAiInvolvement.None,
            null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));

    public async Task<bool> RecordRequestAsync(Guid sourceDocumentId, AccountingCommandMetadata person, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var companyId = companyContext.CompanyId;
        RequireCompany();
        var row = await dbContext.SourceDocumentAdmissions.AsNoTracking()
            .Where(x => x.SourceDocumentId == sourceDocumentId && x.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting)
            .StillWaiting(dbContext.InventoryCostSources).NotCancelled(dbContext.SourceInvoiceCancellations)
            .WithoutPostedFinanceReversal(dbContext, companyId)
            .Select(x => new { x.DocumentKind, x.Version }).SingleOrDefaultAsync(cancellationToken);
        RequireCompany();
        if (row is null)
        {
            return false;
        }

        auditEvents.Enqueue(new AuditEventDraft(companyId, "accounting.source-voucher.waiting-retry-requested.v1", EntityType,
            sourceDocumentId.ToString("D"), "RetryRequested", row.Version, row.Version, AuditActorTypes.User, person.ActorId, person.PermissionCode,
            person.RoleCodes, "{}", JsonSerializer.Serialize(new { row.DocumentKind }, Json),
            "Bekleyen belgenin yeniden denenmesi istendi; sonucu belgenin kendi kaydındadır.", null, AuditAiInvolvement.None, null,
            person.SourceChannel, person.ClientIpAddress, person.UserAgent, person.CorrelationId, person.CausationId, person.IdempotencyKey));
        await SaveAsync(cancellationToken);
        return true;
    }

    public async Task<string?> ReadHeldRequestAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default)
    {
        RequireCompany();
        return await dbContext.SourceDocumentAdmissions.AsNoTracking()
            .Where(row => row.SourceDocumentId == sourceDocumentId && row.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting)
            // AG-078: a taken back movement whose reversal journal is posted is not offered again (no new attempt is written).
            .WithoutPostedFinanceReversal(dbContext, companyContext.CompanyId)
            .NotCancelled(dbContext.SourceInvoiceCancellations).Select(row => row.RequestJson).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken = default)
    {
        RequireCompany();
        return await dbContext.SourceDocumentAdmissions.AsNoTracking()
            .Where(row => row.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting && row.RequestJson != null
                // A held sales cost is offered to the cost queue by its own events, never to the voucher admission.
                && row.DocumentKind != AccountingWaitingInventoryCostV1.DocumentKind
                // A held stock event has no voucher rule yet, so a new mapping offers it to nobody.
                && row.ReasonCode != AccountingStockEventHoldV1.WeighingDifferencePending && row.ReasonCode != AccountingStockEventHoldV1.ReturnSendBackPending
                // M-01: a new mapping changes nothing for a document whose voucher is made in Mikro.
                && row.ReasonCode != AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro)
            .NotCancelled(dbContext.SourceInvoiceCancellations)
            .WithoutPostedFinanceReversal(dbContext, companyContext.CompanyId)
            .OrderBy(row => row.FirstAttemptedAtUtc).ThenBy(row => row.SourceDocumentId)
            .Select(row => row.SourceDocumentId).ToListAsync(cancellationToken);
    }

    private void RequireCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch,
                "Source document admissions require the active company context.");
        }
    }

    private static void RequireMetadata(AccountingCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(metadata.ActorId) || string.IsNullOrWhiteSpace(metadata.PermissionCode)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel) || metadata.RoleCodes is null)
        {
            throw new ArgumentException("Admission writes require actor, permission, correlation and idempotency metadata.",
                nameof(metadata));
        }
    }

    private static AccountingSourceDocumentAdmissionRecordV1 Restore(AccountingSourceDocumentAdmissionRow row) =>
        new AccountingSourceDocumentAdmissionRecordV1(row.SourceDocumentId, row.DocumentKind, row.InvoiceId, row.FinalizedVersion, row.IdempotencyKeyHash,
            row.RequestHash, (AccountingSourceDocumentAdmissionStatusV1)row.Status, row.ReasonCode, row.VoucherDraftId,
            row.AttemptCount, row.Version, row.CorrelationId, row.RequestJson is not null);

    private static string AuditJson(AccountingSourceDocumentAdmissionRow row) =>
        JsonSerializer.Serialize(new
        {
            row.SourceDocumentId,
            row.DocumentKind,
            row.InvoiceId,
            row.FinalizedVersion,
            status = ((AccountingSourceDocumentAdmissionStatusV1)row.Status).ToString(),
            row.ReasonCode,
            row.VoucherDraftId,
            row.AttemptCount,
            row.Version,
            row.SourceActorId,
        }, Json);
}

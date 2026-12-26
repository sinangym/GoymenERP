using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// The Sales draft store of the server-resolved company (SALES-P2). One call is one save: the
/// header, the lines with their owner snapshots, the delivery slices, the attempt record, the
/// number counter and the audit event commit together or not at all.
/// <list type="bullet">
/// <item><b>Company:</b> a draft of any other company than the resolved context is refused before
/// anything is read (<see cref="SalesDraftStoreCodes.CompanyContextMismatch"/>); every read runs
/// under the tenant filter, so another company's draft is null, never 403.</item>
/// <item><b>Replay (ADR-011 §2–§4, R3):</b> (company, <see cref="SalesDraftCommands.CreateV1"/>,
/// uppercase SHA-256 of the trimmed idempotency key) is the attempt identity; the raw key is never
/// stored. The same key with the same canonical request hash and the same actor answers the first
/// stored draft; another hash or another actor is <see cref="SalesDraftStoreCodes.SameKeyPayloadMismatch"/>
/// — one definite refusal that discloses nothing of the stored result nor whose key it is; a key of
/// another company is invisible. Authority is the caller's
/// check before the replay is read (§5). The key must still be canonical text (no surrounding
/// whitespace) so that the hash the caller reasons about is the hash stored.</item>
/// <item><b>Number:</b> the company's counter row gives the technical document number under a
/// concurrency token; the number is display text, not an official document (Ö8), and no gap-free
/// guarantee is made — a lost race leaves its number unused.</item>
/// <item><b>Race:</b> two attempts with the same key that both pass the lookup collide on the
/// attempt key; the loser gets <see cref="SalesDraftStoreCodes.ConcurrentChange"/>, nothing of it
/// is stored, and its retry answers from the winner.</item>
/// <item><b>Domain decides:</b> the caller builds the draft through the domain with the owners'
/// snapshots (Product eligibility, Settings unit and money profiles) already in hand; the store
/// validates nothing about them again and stores only what the domain accepted. A stored draft is
/// rebuilt through the same domain rules, so a corrupt row is refused, not repaired.</item>
/// </list>
/// </summary>
public sealed partial class SalesStore(
    SalesDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider,
    ISalesSubcontractWeighingCommitReadPortV1? subcontractWeighingCommitRead = null,
    IAuditTransactionWriterV1? officialCancellationAuditWriter = null,
    // S16: the host's sales order line lock (KLN-D65 pattern), resolved by DI from Program.cs when registered.
    GoymenERP.BuildingBlocks.Concurrency.ISalesOrderLineSerializationLockBinderV1? salesLineLocks = null,
    ISalesInvoiceShipmentCommitReadPortV1? invoiceShipmentCommitRead = null) : ISalesShipmentInvoiceReadV1, ISalesOrderDraftStore, ISalesRequestStore, ISalesQuoteStore
{
    // Receipt joins share the owner's binary identity contract across Audit and Sales columns.
    private const string ReceiptIdentityCollation = SalesDbContext.IdentityCollation;
    // Read-only original decision receipt evidence, distinct from original-key lookups in SQL diagnostics.
    internal const string OriginalDecisionReceiptQueryTag = "sales.original-decision-receipt";
    private const string DraftEntityType = "Sales.OrderDraft";
    private const int ActorMaximumLength = 128;
    private const int KeyMaximumLength = 200;
    private const int DefaultPageSize = 50;
    private const int MaximumPageSize = 100;
    private const int AttemptOutcomeRecorded = 1;
    private const int AttemptOutcomeRefused = 2;

    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<SalesDraftStoreResult> StoreDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        Func<string, SalesOrderDraft> build, CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(build);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        var companyId = RequireResolvedCompany();

        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == SalesDraftCommands.CreateV1 && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (attempt is not null)
        {
            // ADR-011 §3: the stored result is disclosed to the same content of the same actor only;
            // another actor gets exactly the answer another content gets, so nothing is disclosed.
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } draftId)
            {
                // ADR-011 §7: the key holds a recorded terminal refusal; the caller replays it through FindReplayAsync.
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(draftId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStoreResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        var now = timeProvider.GetUtcNow();
        var counter = await dbContext.DraftNumbers.SingleOrDefaultAsync(cancellationToken);
        long number;
        if (counter is null)
        {
            number = 1;
            dbContext.DraftNumbers.Add(new DraftNumberRow { CompanyId = companyId, Next = 2, Version = 1, UpdatedAtUtc = now });
        }
        else
        {
            number = counter.Next;
            counter.Next = checked(counter.Next + 1);
            counter.Version = checked(counter.Version + 1);
            counter.UpdatedAtUtc = now;
        }

        var draft = build(DocumentNo(now, number)) ?? throw new ArgumentException("Taslak kurulmadı.", nameof(build));
        RequireCompany(draft.CompanyId);
        draft.RequireStorable();
        if (await dbContext.Drafts.AsNoTracking().AnyAsync(row => row.Id == draft.Id, cancellationToken))
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu taslak kimliği şirketin başka bir taslağında kullanılıyor.");
        }

        AddDraft(draft, envelope, now);
        // D2: the aggregate returned from the create carries its creator the way every later read does (the row's CreatedBy IS
        // the envelope's actor, written by SalesDraftRows.Add just above).
        draft.RestoreCreator(envelope.ActorId);
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = SalesDraftCommands.CreateV1,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        Audit(envelope, companyId, draft, now);
        await SaveAsync(cancellationToken);
        return new SalesDraftStoreResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    public async Task<SalesDraftReplay?> FindReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        CancellationToken cancellationToken = default, string commandName = SalesDraftCommands.CreateV1)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(commandName);
        RequirePriceFloorApprovalCommand(envelope, requestHash, commandName, writes: false);
        RequireDiscountApprovalCommand(envelope, requestHash, commandName, writes: false);
        RequireRemainderDecisionCommand(envelope, requestHash, commandName, writes: false);
        RequireContractDiscountDecisionCommand(envelope, requestHash, commandName, writes: false);
        if (ownedCustomerReturnDecision is not null) RequireCustomerReturnDecisionCommand(envelope, requestHash, commandName, writes: false);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        }

        if (attempt.Outcome == AttemptOutcomeRecorded && attempt.DraftId is { } draftId)
        {
            var stored = await FindDraftAsync(draftId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftReplay(stored, null, attempt.CorrelationId, ReplayResult(attempt));
        }

        var refusal = attempt.RefusalJson is null ? null : JsonSerializer.Deserialize<SalesDraftTerminalRefusal>(attempt.RefusalJson, Json);
        if (refusal is null || refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null)
        {
            throw new InvalidOperationException("Kayıtlı terminal ret okunamadı.");
        }

        return new SalesDraftReplay(null, refusal, attempt.CorrelationId);
    }

    public async Task RecordRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, SalesDraftTerminalRefusal refusal,
        CancellationToken cancellationToken = default, string commandName = SalesDraftCommands.CreateV1, Guid? draftId = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(refusal);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        RequirePriceFloorApprovalCommand(envelope, requestHash, commandName, writes: true);
        RequireDiscountApprovalCommand(envelope, requestHash, commandName, writes: true);
        RequireRemainderDecisionCommand(envelope, requestHash, commandName, writes: true);
        RequireContractDiscountDecisionCommand(envelope, requestHash, commandName, writes: true);
        if (ownedCustomerReturnDecision is not null) RequireCustomerReturnDecisionCommand(envelope, requestHash, commandName, writes: true);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var companyId = RequireResolvedCompany();
        if (refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null
            || refusal.Errors.Any(error => error is null || string.IsNullOrWhiteSpace(error.Field) || string.IsNullOrWhiteSpace(error.Code)))
        {
            throw new ArgumentException("Terminal ret bir durum, bir kod ve tam alan hataları taşır.", nameof(refusal));
        }

        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var existingAttempt = await dbContext.DraftAttempts.AsNoTracking()
            .AnyAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        if (existingAttempt)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar zaten bir deneme taşıyor; tekrar onu alır.");
        }

        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = envelope.ActorId.Trim(),
            Outcome = AttemptOutcomeRefused,
            DraftId = draftId,
            RefusalJson = JsonSerializer.Serialize(refusal, Json),
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });
        if (ownedRemainderDecision is not null) await SaveRemainderDecisionAsync(cancellationToken, refusal);
        else if (ownedDiscountApproval is not null) await SaveDiscountApprovalAsync(cancellationToken, refusal);
        else await SavePriceFloorApprovalAsync(cancellationToken, refusal);
    }

    public Task<SalesDraftStateResult?> UpdateDraftStateAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        CancellationToken cancellationToken = default, SalesOrderRiskAssessment? riskWarning = null) =>
        UpdateDraftStateCoreAsync(envelope, requestHash, commandName, draftId, mutate, audit, null, cancellationToken, riskWarning);

    public async Task<SalesDraftStateResult?> UpdateDraftDecisionWithFenceAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> freshDecisionFence,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction = null,
        CancellationToken cancellationToken = default, SalesOrderRiskAssessment? riskWarning = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(freshDecisionFence);
        if (commandName is not (SalesDraftCommands.ApproveV1 or SalesDraftCommands.RejectV1))
            throw new ArgumentException("Fresh decision fence is for native approval/rejection only.", nameof(commandName));
        if (commandName == SalesDraftCommands.RejectV1 && withinTransaction is not null)
            throw new ArgumentException("Rejection does not release future demand.", nameof(withinTransaction));
        // Own the command's clean transaction, including replay. Refuse caller state outside the clearing catch.
        if (System.Transactions.Transaction.Current is not null || !dbContext.Database.IsRelational()
            || dbContext.Database.CurrentTransaction is not null || dbContext.ChangeTracker.HasChanges()
            || officialCancellationAuditWriter?.HasPendingDrafts == true)
            throw new InvalidOperationException("A guarded order decision requires its own clean Sales transaction.");
        try
        {
            return await UpdateDraftStateCoreAsync(envelope, requestHash, commandName, draftId, mutate, audit, withinTransaction,
                cancellationToken, riskWarning, freshDecisionFence: freshDecisionFence);
        }
        catch
        {
            // Core's owned transaction has rolled back header, participant work, attempt and audit together.
            // A reused context must not return post-Save values after a refused precommit fence.
            dbContext.ChangeTracker.Clear();
            officialCancellationAuditWriter?.DiscardPending();
            throw;
        }
    }

    public Task<SalesDraftStateResult?> UpdateDraftStateStagedAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction,
        Func<SalesOrderDraft, DateTimeOffset, CancellationToken, Task> stage, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (commandName != SalesDraftCommands.RecordCustomerAcceptanceV1)
            throw new ArgumentException("Yalnız müşteri kabulü aynı kayda eşlik eden satırları taşır.", nameof(commandName));
        return UpdateDraftStateCoreAsync(envelope, requestHash, commandName, draftId, mutate, audit, withinTransaction,
            cancellationToken, null, stage);
    }

    public Task<SalesDraftStateResult?> UpdateDraftStateWithTransactionAsync(SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate,
        SalesDraftStateAudit audit,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task> withinTransaction,
        CancellationToken cancellationToken = default, SalesOrderRiskAssessment? riskWarning = null)
    {
        ArgumentNullException.ThrowIfNull(withinTransaction);
        if (commandName is not (SalesDraftCommands.ApproveV1 or SalesDraftCommands.RecordCustomerAcceptanceV1))
            throw new ArgumentException("Talep bırakma yalnız revizyonun son onay/kabul adımına katılır.", nameof(commandName));
        return UpdateDraftStateCoreAsync(envelope, requestHash, commandName, draftId, mutate, audit, withinTransaction,
            cancellationToken, riskWarning);
    }

    private async Task<SalesDraftStateResult?> UpdateDraftStateCoreAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid draftId, Action<SalesOrderDraft, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, int?, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction,
        CancellationToken cancellationToken, SalesOrderRiskAssessment? riskWarning,
        Func<SalesOrderDraft, DateTimeOffset, CancellationToken, Task>? stage = null,
        Func<SalesOrderDraft, CancellationToken, Task>? freshDecisionFence = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        if (!SalesDraftCommands.IsStateCommand(commandName))
        {
            throw new ArgumentException("Yalnız onay ekseni komutları bir taslağın durumunu değiştirir.", nameof(commandName));
        }

        if (riskWarning is not null)
        {
            RequireRiskWarning(commandName, riskWarning);
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Durum komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            // ADR-011 §3/§4: the same content of the same actor answers the stored record as it is now; anything else is one 409.
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            if (freshDecisionFence is not null) await freshDecisionFence(stored, cancellationToken);
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        // The header is tracked (its version is the concurrency token of this write); the lines are read as before.
        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        var before = new { state = draft.ApprovalState.ToString(), version = draft.Version, approval = draft.Approval, customerAcceptance = draft.CustomerAcceptance,
            customerRejection = draft.CurrentRevisionCustomerRejection };
        var rejectionsBefore = draft.CustomerRejections.Count;
        var marginCostsBefore = draft.MarginCosts.Count;
        var kilogramsPerUnitBefore = draft.KilogramsPerUnitSnapshots.Count;
        var versionBefore = draft.Version;
        var linesBefore = LineRevisionStates(draft);
        var previouslyAcceptedRevision = draft.CustomerAcceptance?.Revision;
        if (freshDecisionFence is not null) await freshDecisionFence(draft, cancellationToken);
        await using var transaction = withinTransaction is null && freshDecisionFence is null
            ? null : await BeginCancellationTransactionAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        // The domain decides: the expected version, the allowed transition and the reason bound. A
        // refusal leaves the tracked row untouched (nothing below has run) and is the caller's to answer.
        mutate(draft, now);
        if (commandName is SalesDraftCommands.SubmitV1 or SalesDraftCommands.ApproveV1)
        {
            // No 160 (belt and braces): an order converted from a quote moves towards approval only while the quote's requests
            // are all still approved.
            await RequireSourceRequestsApprovedAsync(row.SourceQuoteId, cancellationToken);
        }

        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId)
        {
            throw new InvalidOperationException("Onay geçişi tam olarak bir sürüm ilerletir ve taslağı değiştirmez.");
        }

        if (withinTransaction is not null)
            await withinTransaction(draft, previouslyAcceptedRevision, transaction!.GetDbTransaction(), cancellationToken);

        // SAT-D211 (EK36): only an internal rejection moves lines — it reverts the rejected revision's removals.
        var reverted = RequireLineRevisionChanges(draft, linesBefore, lineRevision: null,
            revertedRevision: commandName == SalesDraftCommands.RejectV1 ? draft.Revision : null);
        if (reverted.Count > 0)
        {
            var revertedRows = await dbContext.DraftLines.Where(line => line.DraftId == draftId).ToListAsync(cancellationToken);
            if (freshDecisionFence is not null) await freshDecisionFence(draft, cancellationToken);
            WriteLineRevisionColumns(draft, revertedRows);
        }
        else if (freshDecisionFence is not null) await freshDecisionFence(draft, cancellationToken);

        AppendMarginCosts(draft, marginCostsBefore);
        AppendKilogramsPerUnit(draft, kilogramsPerUnitBefore);
        // YOL-D259: a withdrawn draft is terminal, so it frees the old order lines it carried over in this same save
        // (IsActive 1 → 0, the trigger's only allowed change) — a corrected order may claim them, as after a cancellation.
        if (commandName == SalesDraftCommands.WithdrawV1 && draft.ApprovalState == InternalApprovalState.Withdrawn)
        {
            foreach (var claim in await dbContext.DraftLegacyLineClaims
                         .Where(candidate => candidate.DraftId == draftId && candidate.IsActive).ToListAsync(cancellationToken))
            {
                claim.IsActive = false;
            }
        }

        row.ApprovalState = (int)draft.ApprovalState;
        row.SubmittedBy = draft.Approval.SubmittedBy;
        row.SubmittedAtUtc = draft.Approval.SubmittedAtUtc;
        row.DecidedBy = draft.Approval.DecidedBy;
        row.DecidedAtUtc = draft.Approval.DecidedAtUtc;
        row.RejectionReason = draft.Approval.RejectionReason;
        row.CustomerAcceptedRevision = draft.CustomerAcceptance?.Revision;
        row.CustomerAcceptedBy = draft.CustomerAcceptance?.AcceptedBy;
        row.CustomerAcceptedAtUtc = draft.CustomerAcceptance?.AcceptedAtUtc;
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        // SAT-D115: a customer rejection appends exactly one row (only under its own command); nothing else of the history moves.
        var rejectionAdded = draft.CustomerRejections.Count - rejectionsBefore;
        if (rejectionAdded != (commandName == SalesDraftCommands.RecordCustomerRejectionV1 ? 1 : 0))
        {
            throw new InvalidOperationException("Müşteri reddi yalnız kendi komutuyla ve tam bir kayıt olarak eklenir.");
        }

        if (rejectionAdded == 1)
        {
            var rejection = draft.CustomerRejections[^1];
            dbContext.DraftCustomerRejections.Add(new DraftCustomerRejectionRow
            {
                CompanyId = companyId,
                DraftId = draft.Id,
                Revision = rejection.Revision,
                RejectedBy = rejection.RejectedBy,
                RejectedAtUtc = rejection.RejectedAtUtc,
                Reason = rejection.Reason,
                DraftVersion = draft.Version,
                CorrelationId = envelope.CorrelationId.Trim(),
            });
        }

        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new { state = draft.ApprovalState.ToString(), version = draft.Version, approval = draft.Approval, customerAcceptance = draft.CustomerAcceptance,
                customerRejection = draft.CurrentRevisionCustomerRejection,
                // SAT-D211: the lines the rejection brought back / took out (omitted when none).
                revertedLines = reverted.Count == 0 ? null : reverted,
                marginCosts = draft.MarginCosts.Skip(marginCostsBefore).ToArray(),
                kilogramsPerUnit = draft.KilogramsPerUnitSnapshots.Skip(kilogramsPerUnitBefore).ToArray() }, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        if (riskWarning is not null)
        {
            // F-018 / plan S1 (FNS-D27(3)): the order's limit warning, appended in the same save as the transition it warned.
            AppendRiskWarning(envelope, companyId, commandName, draft, riskWarning, now);
        }

        if (stage is not null)
        {
            // WP13 / SAT-D471: the owner's rows of the same act (the signed approval) join this save — together or not at all.
            await stage(draft, now, cancellationToken);
        }

        await SaveAsync(cancellationToken);
        if (freshDecisionFence is not null) await freshDecisionFence(draft, cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>
    /// K3 Head B: the commercial revision, one save. The same key rules as a state command; the header AND
    /// the line rows are tracked; the domain decides (expected version, state, every line, the rules, the
    /// no-change refusal) and returns the archived approved snapshot when it made one, whose rows are written
    /// beside the header's revision/approval axis and the lines' commercial columns — together with the
    /// attempt record and the audit event, or nothing at all.
    /// </summary>
    public Task<SalesDraftStateResult?> ReviseDraftCommercialAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, SalesDraftReplayResult?>? replayResult = null)
    {
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireCommand(commandName);
        if (commandName is not (SalesDraftCommands.ReviseCommercialV1 or SalesDraftCommands.ReviseSubcontractTaxV1 or SalesDraftCommands.ApprovePriceFloorExceptionsV1
            or SalesDraftCommands.ApproveDiscountExceptionsV1))
        {
            throw new ArgumentException("Yalnız fiyat revizyonu komutu satırların ticari alanlarını değiştirir.", nameof(commandName));
        }

        return ReviseLinesAsync(envelope, requestHash, commandName, draftId, mutate, audit,
            (_, writeCancellationToken) => beforeWrite(writeCancellationToken), CommercialPicture,
            replayResult ?? (static _ => null), cancellationToken);
    }

    /// <summary>
    /// DEC-SAL-002: the quantity revision, one save — the commercial revision's shape (the same core below). The header AND
    /// the line rows are tracked; <paramref name="beforeWrite"/> receives the draft as read (the caller's fences, the domain's
    /// preconditions and the owners' links); the domain decides and returns the archived approved snapshot (with its reason)
    /// when it made one; the lines' quantity columns change beside the header — no slice, schedule or commercial value moves
    /// (checked).
    /// </summary>
    public Task<SalesDraftStateResult?> ReviseDraftQuantityAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.ReviseQuantityV1)
        {
            throw new ArgumentException("Yalnız miktar revizyonu komutu satırların miktarını değiştirir.", nameof(commandName));
        }

        return ReviseLinesAsync(envelope, requestHash, commandName, draftId, mutate, audit, beforeWrite, QuantityPicture,
            static _ => null, cancellationToken);
    }

    /// <summary>
    /// The one core of both line revisions: the key rules of a state command, the tracked header and lines, the caller's
    /// last word, the domain's mutation, the archived rows, the header's axis and revision, the line columns the command
    /// owns, the attempt and the audit event — one save, or nothing at all.
    /// </summary>
    private async Task<SalesDraftStateResult?> ReviseLinesAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, Func<SalesOrderDraft, object> picture,
        Func<SalesOrderDraft, SalesDraftReplayResult?> replayResult, CancellationToken cancellationToken)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequirePriceFloorApprovalCommand(envelope, requestHash, commandName, writes: true);
        RequireDiscountApprovalCommand(envelope, requestHash, commandName, writes: true);
        RequireRemainderDecisionCommand(envelope, requestHash, commandName, writes: true);
        RequireContractDiscountDecisionCommand(envelope, requestHash, commandName, writes: true);
        if (ownedCustomerReturnDecision is not null) RequireCustomerReturnDecisionCommand(envelope, requestHash, commandName, writes: true);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Revizyon komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId, ReplayResult(attempt));
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        // The line rows are tracked here so the command's own columns can change in this save (the guard admits only those).
        var lineRows = await dbContext.DraftLines.Where(line => line.DraftId == draftId).OrderBy(line => line.LineNo).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        // SAT-D553 / ASSUMPTION-SATD553-1: the discount and price-floor approvals read the order's writers in this command.
        if (commandName is SalesDraftCommands.ApproveDiscountExceptionsV1 or SalesDraftCommands.ApprovePriceFloorExceptionsV1)
        {
            var history = await ReadExceptionHistoryAsync(row, draft, cancellationToken);
            draft.UseOrderWriters([.. await OrderWritersAsync(row, cancellationToken), .. history.OrderWide], history.ByLine);
        }

        await beforeWrite(draft, cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var before = picture(draft);
        var versionBefore = draft.Version;
        var activeBefore = draft.Lines.ToDictionary(line => line.Id, line => (line.QuantityText, line.Commercial, line.Tax));
        var allBefore = draft.AllLines.Select(line => line.Id).ToHashSet();
        var linesBefore = LineRevisionStates(draft);
        var commercialById = draft.AllLines.ToDictionary(line => line.Id, line => line.Commercial);
        var quantityById = draft.AllLines.ToDictionary(line => line.Id, line => line.QuantityText);
        var certificateById = draft.AllLines.ToDictionary(line => line.Id, line => line.CertificateRequest);
        var serviceBefore = draft.Lines.Where(line => line.IsServiceLine).ToDictionary(line => line.Id, line => line.Quantity.Value);
        var now = timeProvider.GetUtcNow();
        var archived = mutate(draft, now);
        var result = replayResult(draft);
        var resultRequired = StoresReplayResult(commandName);
        if (resultRequired != (result is not null))
        {
            throw new InvalidOperationException("Yalnız taban fiyat ve iskonto istisnası onayları eksiksiz bir tekrar sonucu kaydeder.");
        }
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId)
        {
            throw new InvalidOperationException("Satır revizyonu tam olarak bir sürüm ilerletir ve taslağı değiştirmez.");
        }

        // Each command moves only its own columns: a price revision never a quantity, a quantity revision never a price.
        var quantityCommand = commandName == SalesDraftCommands.ReviseQuantityV1;
        var lineCommand = commandName == SalesDraftCommands.ReviseLinesV1;
        // SAT-D167 (EK24): a line revision only adds lines and passivates active ones — every line that stays keeps its quantity,
        // commercial fields and tax; a removed line keeps them too; nothing passive comes back.
        var added = draft.AllLines.Where(line => !allBefore.Contains(line.Id)).ToArray();
        // SAT-D211: opening the next revision of a customer-rejected one reverts its removals (after its archive).
        var changed = RequireLineRevisionChanges(draft, linesBefore, lineCommand ? draft.Revision : null, archived?.Revision);
        if (lineCommand
                ? draft.AllLines.Any(line => activeBefore.TryGetValue(line.Id, out var was)
                        && (!string.Equals(was.QuantityText, line.QuantityText, StringComparison.Ordinal) || was.Commercial != line.Commercial
                            || !Equals(was.Tax, line.Tax)))
                    || added.Any(line => line.IsRemoved || line.AddedInRevision != draft.Revision)
                    || added.Length + changed.Count == 0
                : quantityCommand ? draft.AllLines.Any(line => commercialById.TryGetValue(line.Id, out var was) && was != line.Commercial
                        && !DropsDiscountApprovalOnIncrease(was, line, quantityById[line.Id])) || added.Length > 0
                : draft.AllLines.Any(line => quantityById.TryGetValue(line.Id, out var was) && !string.Equals(was, line.QuantityText, StringComparison.Ordinal))
                    || added.Length > 0
            // SAT-D556: only a quantity revision moves a stored line's certificate request.
            || !quantityCommand && draft.AllLines.Any(line => certificateById.TryGetValue(line.Id, out var was)
                && !string.Equals(was, line.CertificateRequest, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Satır revizyonu yalnız kendi komutunun alanlarını değiştirir.");
        }

        // B2c-3: a lowered or removed service line is checked against its active invoiced quantity under the invoice counter.
        if (quantityCommand || lineCommand)
        {
            await RequireServiceRevisionFloorAsync(companyId, draft, serviceBefore, now, cancellationToken);
        }

        if (archived is not null)
        {
            AddArchiveRows(companyId, draft, archived, envelope);
        }

        row.Revision = draft.Revision;
        row.ApprovalState = (int)draft.ApprovalState;
        row.SubmittedBy = draft.Approval.SubmittedBy;
        row.SubmittedAtUtc = draft.Approval.SubmittedAtUtc;
        row.DecidedBy = draft.Approval.DecidedBy;
        row.DecidedAtUtc = draft.Approval.DecidedAtUtc;
        row.RejectionReason = draft.Approval.RejectionReason;
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        foreach (var lineRow in lineRows)
        {
            // SAT-D167: a removed (passive) line's row is matched too; its values do not move, so nothing of it is written.
            var line = draft.AllLines.Single(candidate => candidate.LineNo == lineRow.LineNo);
            if (lineCommand)
            {
                // SAT-D167: a line command moves only the revision columns (written below for every command).
            }
            else if (quantityCommand)
            {
                // Assigned only when the value moved: a value-equal line keeps its stored text and stays unmodified.
                if (lineRow.Quantity != line.Quantity.Value || !string.Equals(lineRow.QuantityText, line.QuantityText, StringComparison.Ordinal))
                {
                    lineRow.Quantity = line.Quantity.Value;
                    lineRow.QuantityText = line.QuantityText;
                }

                // SAT-D553 (a): an increase dropped the line's discount approval (checked above): only the pricing detail moves.
                if (commercialById[line.Id] != line.Commercial)
                {
                    lineRow.PricingJson = SalesLinePricingJson.Serialize(line.Commercial);
                }

                // SAT-D556: the certificate request the revision changed (assigned only when it moved).
                if (!string.Equals(lineRow.CertificateRequest, line.CertificateRequest, StringComparison.Ordinal))
                {
                    lineRow.CertificateRequest = line.CertificateRequest;
                }
            }
            else
            {
                lineRow.UnitPrice = line.Commercial.UnitPrice;
                lineRow.PriceUnitId = line.Commercial.PriceUnitId;
                lineRow.DiscountPercent = line.Commercial.DiscountPercent;
                lineRow.PricingJson = SalesLinePricingJson.Serialize(line.Commercial);
                // MOD-03 → Sales: assigned only when the snapshot moved (a value-equal one keeps its stored JSON).
                if (!Equals(SalesTaxJson.RestoreLine(lineRow.TaxJson), line.Tax))
                {
                    lineRow.TaxJson = SalesTaxJson.SerializeLine(line.Tax);
                }
            }
        }

        // SAT-D167 / SAT-D211: the removal, replacement and reinstatement columns the domain moved (checked above).
        WriteLineRevisionColumns(draft, lineRows);
        foreach (var line in added)
        {
            // SAT-D167: the added line's row and slices, exactly as a create writes a line (with its added revision).
            SalesDraftRows.AddLine(dbContext, draft, line);
        }

        AddAttemptAndAudit(companyId, keyHash, actorId, commandName, requestHash, envelope, draft, result, now, audit, versionBefore,
            before, picture(draft));
        if (ownedDiscountApproval is not null) await SaveDiscountApprovalAsync(cancellationToken);
        else await SavePriceFloorApprovalAsync(cancellationToken);
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim(), result);
    }

    /// <summary>
    /// SAT-D167 (EK24): the line revision — the quantity revision's key rules and shape; the domain adds lines and passivates
    /// active ones (no line value moves); the store writes the archive rows, the header axis, the removed lines' passivation
    /// columns and the added lines' rows, with the attempt and the audit event — one save.
    /// </summary>
    public Task<SalesDraftStateResult?> ReviseDraftLinesAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, ApprovedRevisionSnapshot?> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.ReviseLinesV1)
        {
            throw new ArgumentException("Yalnız satır revizyonu komutu satır ekler ya da satırı pasif yapar.", nameof(commandName));
        }

        return ReviseLinesAsync(envelope, requestHash, commandName, draftId, mutate, audit, beforeWrite, LineRevisionPicture,
            static _ => null, cancellationToken);
    }

    /// <summary>One line's revision columns as the aggregate holds them (SAT-D167 / SAT-D211).</summary>
    private sealed record LineRevisionState(Guid LineId, int LineNo, int? RemovedInRevision, Guid? ReplacedByLineId, int? ReinstatedInRevision);

    private static Dictionary<Guid, LineRevisionState> LineRevisionStates(SalesOrderDraft draft) =>
        draft.AllLines.ToDictionary(line => line.Id,
            line => new LineRevisionState(line.Id, line.LineNo, line.RemovedInRevision, line.ReplacedByLineId, line.ReinstatedInRevision));

    /// <summary>
    /// The lines whose revision columns this command moved, refused unless each move is one the command may make: a removal in
    /// <paramref name="lineRevision"/> (a line command's own revision; an active line goes passive), or — SAT-D211 (EK36) — the revert
    /// of the rejected <paramref name="revertedRevision"/> (a line it removed comes back, a replacement it added goes passive).
    /// </summary>
    private static IReadOnlyList<LineRevisionState> RequireLineRevisionChanges(SalesOrderDraft draft,
        IReadOnlyDictionary<Guid, LineRevisionState> before, int? lineRevision, int? revertedRevision)
    {
        var changed = new List<LineRevisionState>();
        foreach (var line in draft.AllLines)
        {
            if (!before.TryGetValue(line.Id, out var was))
            {
                continue; // an added line: written whole by the line command (checked by the caller)
            }

            var now = new LineRevisionState(line.Id, line.LineNo, line.RemovedInRevision, line.ReplacedByLineId, line.ReinstatedInRevision);
            if (now == was)
            {
                continue;
            }

            var removedNow = was.RemovedInRevision is null && now.RemovedInRevision is { } removedIn && now.ReinstatedInRevision == was.ReinstatedInRevision
                && (removedIn == lineRevision || (removedIn == revertedRevision && now.ReplacedByLineId is null));
            var reinstated = was.RemovedInRevision is { } wasRemoved && wasRemoved == revertedRevision && now.RemovedInRevision is null
                && now.ReplacedByLineId is null && now.ReinstatedInRevision == wasRemoved;
            if (!removedNow && !reinstated)
            {
                throw new InvalidOperationException("Satırın revizyon durumu yalnız kendi komutunun kaldırmasıyla ya da reddin geri almasıyla değişir.");
            }

            changed.Add(now);
        }

        return changed;
    }

    /// <summary>
    /// SAT-D553 (a): the one commercial change a quantity revision may carry — a grown line's discount and floor approvals dropped, its price,
    /// discount and the check itself (who wrote it, when, against which limit) unchanged.
    /// </summary>
    private static bool DropsDiscountApprovalOnIncrease(CommercialDraftFields was, SalesOrderDraftLine line, string quantityBefore) =>
        (was.DiscountCheck is { IsApproved: true } || was.FloorException is { IsApproved: true })
        && line.Commercial == SalesOrderDraft.WithoutExceptionApprovals(was)
        && decimal.TryParse(quantityBefore, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var before)
        && line.Quantity.Value > before;

    /// <summary>SAT-D167 / SAT-D211: writes each tracked line row's revision columns where the aggregate moved them (the guard checks).</summary>
    private static void WriteLineRevisionColumns(SalesOrderDraft draft, IEnumerable<DraftLineRow> lineRows)
    {
        foreach (var lineRow in lineRows)
        {
            var line = draft.AllLines.Single(candidate => candidate.LineNo == lineRow.LineNo);
            if (lineRow.RemovedInRevision != line.RemovedInRevision)
            {
                lineRow.RemovedInRevision = line.RemovedInRevision;
            }

            if (lineRow.ReplacedByLineId != line.ReplacedByLineId)
            {
                lineRow.ReplacedByLineId = line.ReplacedByLineId;
            }

            if (lineRow.ReinstatedInRevision != line.ReinstatedInRevision)
            {
                lineRow.ReinstatedInRevision = line.ReinstatedInRevision;
            }
        }
    }

    /// <summary>
    /// SAT-D562: the people excluded on every line of this order: its preparer (the actors of its successful create) and, for an order
    /// converted from a quote, the quote's author and everyone who revised it up to the converted revision. A source quote that cannot
    /// be read refuses the approval (never a silent empty list). Price writers and quantity raisers are per line, from the history
    /// (<see cref="ReadExceptionHistoryAsync"/>).
    /// </summary>
    private async Task<IReadOnlyList<string>> OrderWritersAsync(DraftRow row, CancellationToken cancellationToken)
    {
        var writers = await dbContext.DraftAttempts.AsNoTracking()
            .Where(attempt => attempt.DraftId == row.Id && attempt.Outcome == AttemptOutcomeRecorded && attempt.CommandName == SalesDraftCommands.CreateV1)
            .Select(attempt => attempt.ActorId).Distinct().ToListAsync(cancellationToken);
        if (row.SourceQuoteId is { } quoteId)
        {
            var quote = await dbContext.Quotes.AsNoTracking().Where(candidate => candidate.Id == quoteId)
                .Select(candidate => new { candidate.CreatedBy }).SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("Siparişin kaynak teklifi okunamadı; iskonto ve fiyat onayı yazanları bilmeden verilmez.");
            var upTo = row.SourceQuoteRevision ?? int.MaxValue;
            writers.Add(quote.CreatedBy);
            writers.AddRange(await dbContext.QuoteRevisions.AsNoTracking()
                .Where(revision => revision.QuoteId == quoteId && revision.Revision <= upTo).Select(revision => revision.RevisedBy)
                .ToListAsync(cancellationToken));
        }

        return writers.AsReadOnly();
    }

    /// <summary>SAT-D167: the audit picture of a line revision — revision, approval axis, every line (active and passive) and the reason.</summary>
    internal static object LineRevisionPicture(SalesOrderDraft draft) => new
    {
        revision = draft.Revision,
        state = draft.ApprovalState.ToString(),
        approval = draft.Approval,
        supersededReason = draft.ArchivedRevisions.Count == 0 ? null : draft.ArchivedRevisions[^1].Reason,
        lines = draft.AllLines.Select(line => new
        {
            line.LineNo, line.Id, line.Product.ProductId, line.Product.ProductVersion, line.OrderUnit.UnitId, quantity = line.QuantityText,
            line.Commercial.UnitPrice, line.Commercial.PriceUnitId, line.Commercial.DiscountPercent, line.ItemType,
            line.AddedInRevision, line.RemovedInRevision, line.ReplacedByLineId, line.ReinstatedInRevision,
        }).ToArray(),
    };

    /// <summary>
    /// The archived approved revision as it stood — its row, its lines and (API-04) the header it was approved with — written
    /// BEFORE the header advances, in the same save. Every archive written since <c>AddDraftHeaderRevisions</c> carries its header.
    /// </summary>
    private void AddArchiveRows(Guid companyId, SalesOrderDraft draft, ApprovedRevisionSnapshot archived, SalesDraftWriteEnvelope envelope)
    {
        var header = archived.Header ?? throw new InvalidOperationException("Arşivlenen onaylı revizyonun başlığı yok.");
        dbContext.DraftRevisions.Add(new DraftRevisionRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            Revision = archived.Revision,
            SubmittedBy = archived.Approval.SubmittedBy ?? throw new InvalidOperationException("Onaylı revizyonun göndereni yok."),
            SubmittedAtUtc = archived.Approval.SubmittedAtUtc ?? throw new InvalidOperationException("Onaylı revizyonun gönderim zamanı yok."),
            ApprovedBy = archived.Approval.DecidedBy ?? throw new InvalidOperationException("Onaylı revizyonun onaylayanı yok."),
            ApprovedAtUtc = archived.Approval.DecidedAtUtc ?? throw new InvalidOperationException("Onaylı revizyonun onay zamanı yok."),
            MoneyProfileId = archived.MoneyProfileId,
            MoneyProfileVersion = archived.MoneyProfileVersion,
            MoneyScale = archived.MoneyScale,
            ArchivedAtUtc = archived.ArchivedAtUtc,
            ArchivedBy = archived.ArchivedBy,
            CorrelationId = envelope.CorrelationId.Trim(),
            Reason = archived.Reason,
        });
        foreach (var line in archived.Lines)
        {
            dbContext.DraftRevisionLines.Add(new DraftRevisionLineRow
            {
                CompanyId = companyId,
                DraftId = draft.Id,
                Revision = archived.Revision,
                LineNo = line.LineNo,
                LineId = line.LineId,
                ProductId = line.ProductId,
                ProductVersion = line.ProductVersion,
                OrderUnitId = line.OrderUnitId,
                QuantityText = line.QuantityText,
                UnitPrice = line.Commercial.UnitPrice,
                PriceUnitId = line.Commercial.PriceUnitId,
                DiscountPercent = line.Commercial.DiscountPercent,
                PricingJson = SalesLinePricingJson.Serialize(line.Commercial),
                TaxJson = SalesTaxJson.SerializeLine(line.Tax),
                CertificateRequest = line.CertificateRequest ?? GoymenERP.BuildingBlocks.Certificates.MaterialCertificateRequestsV1.NotSpecified,
            });
        }

        dbContext.DraftRevisionHeaders.Add(new DraftRevisionHeaderRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            Revision = archived.Revision,
            PartyId = header.PartyId,
            CompanyAccountId = header.CompanyAccountId,
            CurrencyId = header.CurrencyId,
            DeliveryAddressId = header.DeliveryAddress?.Id,
            DeliveryAddressVersion = header.DeliveryAddress?.ExpectedVersion,
            ContactId = header.Contact?.Id,
            ContactVersion = header.Contact?.ExpectedVersion,
            SalesOwnerUserId = header.SalesOwnerUserId,
            DueTermsJson = SalesDueTermsJson.Serialize(header.DueTerms),
            BuyerTaxJson = SalesTaxJson.SerializeBuyer(header.BuyerTax),
            IsSubcontractService = header.IsSubcontractService,
        });
    }

    /// <summary>The attempt record and the ADR-009 audit event of a revision command, added to the same save.</summary>
    private void AddAttemptAndAudit(Guid companyId, string keyHash, string actorId, string commandName, string requestHash,
        SalesDraftWriteEnvelope envelope, SalesOrderDraft draft, SalesDraftReplayResult? result, DateTimeOffset now,
        SalesDraftStateAudit audit, long versionBefore, object before, object after)
    {
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            ResultJson = result is null ? null : JsonSerializer.Serialize(result, Json),
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(after, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
    }

    private static SalesDraftReplayResult? ReplayResult(DraftAttemptRow attempt)
    {
        if (attempt.ResultJson is null)
        {
            return null;
        }

        if (attempt.Outcome != AttemptOutcomeRecorded
            || !StoresReplayResult(attempt.CommandName)
            || attempt.DraftId is not { } draftId)
        {
            throw new InvalidOperationException("Kayıtlı tekrar sonucu bu komut ve sonuç türüyle uyumlu değil.");
        }

        var result = JsonSerializer.Deserialize<SalesDraftReplayResult>(attempt.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı tekrar sonucu okunamadı.");
        if (result.Visible.Draft.Id != draftId || result.Withheld.Draft.Id != draftId
            || result.Visible.Draft.CompanyId != attempt.CompanyId || result.Withheld.Draft.CompanyId != attempt.CompanyId
            || !ReplaySummariesMatch(result.Visible.Draft, result.Withheld.Draft)
            || result.Visible.Lines.Count != result.Withheld.Lines.Count
            || result.Visible.Lines.Any(line => line.PriceDisclosure != SalesPriceDisclosure.Visible)
            || result.Withheld.Lines.Any(line => line.PriceDisclosure != SalesPriceDisclosure.Withheld
                || line.UnitPrice is not null || line.PriceUnitId is not null || line.DiscountPercent is not null)
            || !result.Visible.Lines.Select(line => line.LineId).SequenceEqual(result.Withheld.Lines.Select(line => line.LineId)))
        {
            throw new InvalidOperationException("Kayıtlı tekrar sonucu eksik veya taslak kimliğiyle uyumsuz.");
        }

        return result;
    }

    /// <summary>
    /// The commands whose first complete answer is kept in both price visibility variants (CK_DraftAttempts_Result): the
    /// price-floor exception approval (PL04) and the API-12 discount exception approval, its shape.
    /// </summary>
    internal static bool StoresReplayResult(string commandName) =>
        commandName is SalesDraftCommands.ApprovePriceFloorExceptionsV1 or SalesDraftCommands.ApproveDiscountExceptionsV1;

    internal static bool ReplaySummariesMatch(SalesOrderDraftSummaryView left, SalesOrderDraftSummaryView right) =>
        left.Id == right.Id
        && left.CompanyId == right.CompanyId
        && string.Equals(left.DocumentNo, right.DocumentNo, StringComparison.Ordinal)
        && string.Equals(left.Kind, right.Kind, StringComparison.Ordinal)
        && string.Equals(left.State, right.State, StringComparison.Ordinal)
        && string.Equals(left.Version, right.Version, StringComparison.Ordinal)
        && string.Equals(left.Revision, right.Revision, StringComparison.Ordinal)
        && left.PartyId == right.PartyId
        && left.CompanyAccountId == right.CompanyAccountId
        && left.CurrencyId == right.CurrencyId
        && left.BusinessDate == right.BusinessDate
        && left.CreatedAtUtc == right.CreatedAtUtc
        && left.LineCount == right.LineCount
        && string.Equals(left.ApprovalState, right.ApprovalState, StringComparison.Ordinal)
        && left.CommercialStage == right.CommercialStage
        && SameProductSnapshots(left.ProductSnapshots, right.ProductSnapshots);

    private static bool SameProductSnapshots(
        IReadOnlyList<SalesOrderDraftProductSnapshotViewV1>? left,
        IReadOnlyList<SalesOrderDraftProductSnapshotViewV1>? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            var visible = left[index];
            var withheld = right[index];
            if (visible.ProductId != withheld.ProductId
                || !string.Equals(visible.ProductVersion, withheld.ProductVersion, StringComparison.Ordinal)
                || !string.Equals(visible.ProductCode, withheld.ProductCode, StringComparison.Ordinal)
                || !string.Equals(visible.ProductName, withheld.ProductName, StringComparison.Ordinal)
                || visible.OrderUnitId != withheld.OrderUnitId
                || !string.Equals(visible.OrderUnitCode, withheld.OrderUnitCode, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// DEC-SAL-003: the delivery-schedule update, one save — the commercial revision's key rules and shape. The header is
    /// tracked (only its version and UpdatedAtUtc move; the guard admits nothing else); the domain decides and returns the
    /// recorded schedule, which is APPENDED (one schedule row + one date row per line and per existing slice) together with
    /// the attempt record and the audit event carrying the dates before and after — or nothing at all. No existing line or
    /// slice row is touched: the dates as created stay as schedule 0.
    /// </summary>
    public async Task<SalesDraftStateResult?> RescheduleDeliveryAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, DeliveryScheduleSnapshot> mutate, SalesDraftStateAudit audit,
        Func<CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.RescheduleDeliveryV1)
        {
            throw new ArgumentException("Yalnız termin güncellemesi komutu taslağın termin tarihlerini değiştirir.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Termin komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        await beforeWrite(cancellationToken);
        var before = Schedule(draft);
        var versionBefore = draft.Version;
        var revisionBefore = draft.Revision;
        var approvalBefore = (draft.ApprovalState, draft.Approval);
        var now = timeProvider.GetUtcNow();
        var recorded = mutate(draft, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || draft.Revision != revisionBefore || (draft.ApprovalState, draft.Approval) != approvalBefore
            || recorded is null || recorded.ScheduleNo != draft.DeliverySchedules.Count || recorded.ChangedBy is null
            || recorded.ChangedAtUtc is null)
        {
            throw new InvalidOperationException("Termin güncellemesi tam olarak bir sürüm ilerletir; revizyonu ve onay eksenini değiştirmez.");
        }

        dbContext.DraftDeliverySchedules.Add(new DraftDeliveryScheduleRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            ScheduleNo = recorded.ScheduleNo,
            RequestedDeliveryDate = recorded.RequestedDeliveryDate,
            ChangedBy = recorded.ChangedBy,
            ChangedAtUtc = recorded.ChangedAtUtc.Value,
            DraftVersion = draft.Version,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        foreach (var line in recorded.Lines)
        {
            dbContext.DraftDeliveryScheduleDates.Add(new DraftDeliveryScheduleDateRow
            {
                CompanyId = companyId,
                DraftId = draft.Id,
                ScheduleNo = recorded.ScheduleNo,
                LineNo = line.LineNo,
                SliceNo = 0,
                SliceId = null,
                RequestedDeliveryDate = line.RequestedDeliveryDate,
            });
            foreach (var slice in line.Slices)
            {
                dbContext.DraftDeliveryScheduleDates.Add(new DraftDeliveryScheduleDateRow
                {
                    CompanyId = companyId,
                    DraftId = draft.Id,
                    ScheduleNo = recorded.ScheduleNo,
                    LineNo = line.LineNo,
                    SliceNo = slice.SliceNo,
                    SliceId = slice.SliceId,
                    RequestedDeliveryDate = slice.RequestedDeliveryDate,
                });
            }
        }

        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(Schedule(draft), Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>
    /// DEC-SAL-005 / AT-007: the cancellation of an approved order, one save — the delivery schedule's key rules and shape. The
    /// header is tracked; <paramref name="beforeWrite"/> (the caller's fences and the impact read afresh from the owners) runs
    /// on the draft as read and answers the impact to keep; the domain decides (version, state, reason) and returns the facts.
    /// The cancellation row is APPENDED beside the header's lifecycle state and version, the attempt record and the audit event
    /// (the facts and the impact) — or nothing at all. No line, revision, schedule or approval column changes (checked).
    /// X1 (KLN-D28): with <paramref name="withinTransaction"/> the store opens one ReadCommitted transaction on its own
    /// connection after <paramref name="beforeWrite"/>; the owners' work (the future allocations' release) runs in it, then the
    /// mutation and the single save, then the commit. A refusal anywhere disposes the transaction (rollback): no release stays
    /// without its cancellation and no cancellation without its release. A non-relational provider or an already open
    /// transaction refuses before anything runs (fail-closed).
    /// </summary>
    public async Task<SalesDraftStateResult?> CancelDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, CancellationImpactSnapshot, DateTimeOffset, CancellationFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task<CancellationImpactSnapshot>> beforeWrite,
        Func<SalesOrderDraft, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction = null,
        CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.CancelV1)
        {
            throw new ArgumentException("Yalnız iptal komutu siparişin yaşam döngüsünü değiştirir.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("İptal komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        var impact = await beforeWrite(draft, cancellationToken)
            ?? throw new InvalidOperationException("İptal, kullanıcının gördüğü etki önizlemesi olmadan kaydedilmez.");
        await using var transaction = withinTransaction is null ? null : await BeginCancellationTransactionAsync(cancellationToken);
        if (transaction is not null)
        {
            await withinTransaction!(draft, transaction.GetDbTransaction(), cancellationToken);
        }

        var before = new { state = draft.State.ToString(), approvalState = draft.ApprovalState.ToString(), revision = draft.Revision, version = draft.Version };
        var versionBefore = draft.Version;
        var revisionBefore = draft.Revision;
        var approvalBefore = (draft.ApprovalState, draft.Approval);
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, impact, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || draft.Revision != revisionBefore || (draft.ApprovalState, draft.Approval) != approvalBefore
            || draft.State != SalesDraftState.Cancelled || facts is null || draft.Cancellation != facts || facts.Impact != impact)
        {
            throw new InvalidOperationException("İptal tam olarak bir sürüm ilerletir; revizyonu, onay eksenini ve satırları değiştirmez.");
        }

        // B2c-3: what the cancellation keeps as invoiced of each service line is checked again under the invoice counter.
        await RequireServiceLinesStillInvoicedAsync(companyId, draft,
            (facts.InvoicedServiceLines ?? []).ToDictionary(item => item.LineId, item => item.Quantity), now, cancellationToken);

        var impactJson = JsonSerializer.Serialize(new { token = facts.Impact.Token, sources = facts.Impact.Sources }, Json);
        dbContext.DraftCancellations.Add(new DraftCancellationRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            Revision = facts.Revision,
            CancelledBy = facts.CancelledBy,
            CancelledAtUtc = facts.CancelledAtUtc,
            Reason = facts.Reason,
            DraftVersion = draft.Version,
            ImpactToken = facts.Impact.Token,
            ImpactJson = impactJson,
            CorrelationId = envelope.CorrelationId.Trim(),
            InvoicedServiceLinesJson = InvoicedServiceLinesJson(facts),
        });
        row.State = (int)draft.State;
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        if (row.SourceQuoteId is { } sourceQuoteId)
        {
            // SAT-D72: the cancelled order no longer holds the requests its source quote covered — in this same save the quote's
            // links are released (IsActive 1 → 0, the write guard's only allowed change), so a NEW quote may cover them and be
            // converted again. The source quote stays Converted with this order (No 162: one order per quote, unchanged).
            foreach (var link in await dbContext.QuoteRequests
                         .Where(candidate => candidate.QuoteId == sourceQuoteId && candidate.IsActive).ToListAsync(cancellationToken))
            {
                link.IsActive = false;
            }
        }

        // YOL-D259: the cancelled order frees the old order lines it carried over (IsActive 1 → 0, the trigger's only allowed
        // change) in this same save, so a corrected order may claim them.
        foreach (var claim in await dbContext.DraftLegacyLineClaims
                     .Where(candidate => candidate.DraftId == row.Id && candidate.IsActive).ToListAsync(cancellationToken))
        {
            claim.IsActive = false;
        }

        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new
            {
                state = draft.State.ToString(),
                approvalState = draft.ApprovalState.ToString(),
                revision = draft.Revision,
                version = draft.Version,
                cancellation = new { facts.CancelledBy, facts.CancelledAtUtc, facts.Reason },
                impact = new { token = facts.Impact.Token, sources = facts.Impact.Sources },
            }, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>
    /// X1: the cancellation's own transaction on this context's connection — only on a relational provider and only when no
    /// transaction is already open (the cancellation never joins a transaction it does not own).
    /// </summary>
    private async Task<IDbContextTransaction> BeginCancellationTransactionAsync(CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("İptal, sahibin aynı işlemdeki işi için kendi SQL işlemini açamıyor; hiçbir şey kaydedilmedi.");
        }

        return await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
    }

    /// <summary>
    /// No 30 / SAT-D12: the force-closure of an approved order, one save — the cancellation's key rules and shape. The header is
    /// tracked; <paramref name="beforeWrite"/> (the caller's fences, the domain's preconditions and the impact read afresh from
    /// the owners) runs on the draft as read and answers the plan to keep (the confirmed impact and every line's shipped total);
    /// the domain decides (version, state, reason, the closed remainders) and returns the facts. The closure row is APPENDED
    /// beside the header's lifecycle state and version, the attempt record and the audit event (the facts, the impact and every
    /// line's closed remainder) — or nothing at all. No line, revision, schedule or approval column changes (checked); no stock
    /// or money event and no other module's record is written. The order's line locks (ascending) are taken BEFORE the impact is
    /// read and held to the commit, as for the user closure.
    /// </summary>
    public async Task<SalesDraftStateResult?> ForceCloseDraftAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, SalesForceClosurePlan, DateTimeOffset, ForceClosureFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task<SalesForceClosurePlan>> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, CancellationToken, Task>? withinTransaction = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.ForceCloseV1)
        {
            throw new ArgumentException("Yalnız zorla kapatma komutu siparişi kapatır.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Zorla kapatma komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        await using var endTransaction = await BeginLineLockedAsync(draft.AllLines.Select(line => line.Id), cancellationToken);
        var plan = await beforeWrite(draft, cancellationToken)
            ?? throw new InvalidOperationException("Zorla kapatma, kullanıcının gördüğü etki önizlemesi olmadan kaydedilmez.");
        if (withinTransaction is not null)
        {
            // A11: the bound shares go back in this command's own transaction.
            await withinTransaction(draft, cancellationToken);
        }

        var before = new { state = draft.State.ToString(), approvalState = draft.ApprovalState.ToString(), revision = draft.Revision, version = draft.Version };
        var versionBefore = draft.Version;
        var revisionBefore = draft.Revision;
        var approvalBefore = (draft.ApprovalState, draft.Approval);
        var quantitiesBefore = draft.Lines.Select(line => (line.Id, line.QuantityText)).ToArray();
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, plan, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || draft.Revision != revisionBefore || (draft.ApprovalState, draft.Approval) != approvalBefore
            || draft.State != SalesDraftState.Closed || facts is null || draft.ForceClosure != facts || facts.Impact != plan.Impact
            || !quantitiesBefore.SequenceEqual(draft.Lines.Select(line => (line.Id, line.QuantityText))))
        {
            throw new InvalidOperationException("Zorla kapatma tam olarak bir sürüm ilerletir; revizyonu, onay eksenini ve satır miktarlarını değiştirmez.");
        }

        // B2c-3: a service line's "shipped" total at the closure is what active invoices held; checked again under the counter.
        var serviceLineIds = draft.ServiceLines.Select(line => line.Id).ToHashSet();
        await RequireServiceLinesStillInvoicedAsync(companyId, draft,
            facts.Lines.Where(line => serviceLineIds.Contains(line.LineId)).ToDictionary(line => line.LineId,
                line => decimal.Parse(line.Shipped, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture)),
            now, cancellationToken);

        var impactJson = JsonSerializer.Serialize(new { token = facts.Impact.Token, sources = facts.Impact.Sources }, Json);
        var linesJson = JsonSerializer.Serialize(facts.Lines, Json);
        dbContext.DraftForceClosures.Add(new DraftForceClosureRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            Revision = facts.Revision,
            ClosedBy = facts.ClosedBy,
            ClosedAtUtc = facts.ClosedAtUtc,
            Reason = facts.Reason,
            DraftVersion = draft.Version,
            ImpactToken = facts.Impact.Token,
            ImpactJson = impactJson,
            LinesJson = linesJson,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        row.State = (int)draft.State;
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new
            {
                state = draft.State.ToString(),
                approvalState = draft.ApprovalState.ToString(),
                revision = draft.Revision,
                version = draft.Version,
                forceClosure = new { facts.ClosedBy, facts.ClosedAtUtc, facts.Reason },
                impact = new { token = facts.Impact.Token, sources = facts.Impact.Sources },
                lines = facts.Lines,
            }, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        if (endTransaction is not null)
        {
            await endTransaction.CommitAsync(cancellationToken);
        }
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    public async Task<SalesDraftStateResult?> ApproveOverDeliveryAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, OverDeliveryApprovalInput, DateTimeOffset, OverDeliveryApprovalFacts> mutate,
        SalesDraftStateAudit audit, Func<SalesOrderDraft, CancellationToken, Task<OverDeliveryApprovalInput>> beforeWrite,
        CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.ApproveOverDeliveryV1)
        {
            throw new ArgumentException("Yalnız fazla teslim onayı komutu fazla teslim onayı kaydeder.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Fazla teslim onayı komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        var input = await beforeWrite(draft, cancellationToken)
            ?? throw new InvalidOperationException("Fazla teslim onayı, sahibinden yeniden okunan sevk toplamı olmadan kaydedilmez.");
        var versionBefore = draft.Version;
        var stateBefore = (draft.State, draft.Revision, draft.ApprovalState, draft.Approval);
        var approvalsBefore = draft.OverDeliveryApprovals.Count;
        var quantitiesBefore = draft.Lines.Select(line => (line.Id, line.QuantityText)).ToArray();
        var before = new { state = draft.State.ToString(), approvalState = draft.ApprovalState.ToString(), revision = draft.Revision, version = draft.Version };
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, input, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || (draft.State, draft.Revision, draft.ApprovalState, draft.Approval) != stateBefore
            || facts is null || draft.OverDeliveryApprovals.Count != approvalsBefore + 1 || draft.OverDeliveryApprovals[^1] != facts
            || facts.LineId != input.LineId
            || !quantitiesBefore.SequenceEqual(draft.Lines.Select(line => (line.Id, line.QuantityText))))
        {
            throw new InvalidOperationException("Fazla teslim onayı tam olarak bir sürüm ilerletir ve yalnız bir onay kaydı ekler; yaşam döngüsünü, onay eksenini ve satırları değiştirmez.");
        }

        var line = draft.Lines.Single(candidate => candidate.Id == facts.LineId);
        dbContext.DraftOverDeliveryApprovals.Add(new DraftOverDeliveryApprovalRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            LineId = facts.LineId,
            LineNo = line.LineNo,
            ApprovalNo = facts.ApprovalNo,
            BasisRevision = facts.BasisRevision,
            Ordered = facts.Ordered,
            ApprovedShipped = facts.ApprovedShipped,
            ApprovedBy = facts.ApprovedBy,
            ApprovedAtUtc = facts.ApprovedAtUtc,
            DraftVersion = draft.Version,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new
            {
                state = draft.State.ToString(),
                approvalState = draft.ApprovalState.ToString(),
                revision = draft.Revision,
                version = draft.Version,
                overDeliveryApproval = new
                {
                    facts.LineId, line.LineNo, facts.ApprovalNo, facts.BasisRevision, facts.Ordered, facts.ApprovedShipped,
                    facts.ApprovedBy, facts.ApprovedAtUtc, shippedBy = input.ShippedBy.Order(StringComparer.Ordinal).ToArray(),
                },
            }, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    public async Task<SalesDraftStateResult?> CloseLineAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, LineClosureInput, DateTimeOffset, LineClosureFacts> mutate,
        SalesDraftStateAudit audit, Func<SalesOrderDraft, CancellationToken, Task<LineClosureInput>> beforeWrite,
        CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, CancellationToken, Task>? withinTransaction = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        if (commandName != SalesDraftCommands.CloseLineV1)
        {
            throw new ArgumentException("Yalnız satır kapatma komutu satır kapatması kaydeder.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Satır kapatma komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        var input = await beforeWrite(draft, cancellationToken)
            ?? throw new InvalidOperationException("Satır kapatma, sahibinden yeniden okunan sevk toplamı olmadan kaydedilmez.");

        // A11: the bound shares go back in this command's own transaction (the cancellation's ReadCommitted transaction shape).
        await using var endTransaction = withinTransaction is null ? null : await BeginCancellationTransactionAsync(cancellationToken);
        if (endTransaction is not null)
        {
            await withinTransaction!(draft, cancellationToken);
        }

        var versionBefore = draft.Version;
        var stateBefore = (draft.State, draft.Revision, draft.ApprovalState, draft.Approval);
        var closuresBefore = draft.LineClosures.Count;
        var quantitiesBefore = draft.Lines.Select(line => (line.Id, line.QuantityText)).ToArray();
        var before = new { state = draft.State.ToString(), approvalState = draft.ApprovalState.ToString(), revision = draft.Revision, version = draft.Version };
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, input, now);
        if (draft.Version != versionBefore + 1 || draft.Id != row.Id || draft.CompanyId != companyId
            || (draft.State, draft.Revision, draft.ApprovalState, draft.Approval) != stateBefore
            || facts is null || draft.LineClosures.Count != closuresBefore + 1 || draft.LineClosures[^1] != facts
            || facts.LineId != input.LineId
            || !quantitiesBefore.SequenceEqual(draft.Lines.Select(line => (line.Id, line.QuantityText))))
        {
            throw new InvalidOperationException("Satır kapatma tam olarak bir sürüm ilerletir ve yalnız bir kapatma kaydı ekler; yaşam döngüsünü, onay eksenini ve satırları değiştirmez.");
        }

        var line = draft.Lines.Single(candidate => candidate.Id == facts.LineId);
        dbContext.DraftLineClosures.Add(new DraftLineClosureRow
        {
            CompanyId = companyId,
            DraftId = draft.Id,
            LineId = facts.LineId,
            LineNo = line.LineNo,
            BasisRevision = facts.BasisRevision,
            Ordered = facts.Ordered,
            ShippedAtClosure = facts.ShippedAtClosure,
            CancelledRemainder = facts.CancelledRemainder,
            Band = (int)facts.Band,
            ClosedBy = facts.ClosedBy,
            ClosedAtUtc = facts.ClosedAtUtc,
            DraftVersion = draft.Version,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new
            {
                state = draft.State.ToString(),
                approvalState = draft.ApprovalState.ToString(),
                revision = draft.Revision,
                version = draft.Version,
                lineClosure = new
                {
                    facts.LineId, line.LineNo, facts.BasisRevision, facts.Ordered, facts.ShippedAtClosure, facts.CancelledRemainder,
                    band = facts.Band.ToString(), facts.ClosedBy, facts.ClosedAtUtc, shippedBy = input.ShippedBy.Order(StringComparer.Ordinal).ToArray(),
                },
            }, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        if (endTransaction is not null)
        {
            await endTransaction.CommitAsync(cancellationToken);
        }
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>
    /// Partial delivery (user decision 2026-09-30): one remainder change step, one save — the cancellation's key rules and
    /// shape. The header and the line rows are tracked; <paramref name="beforeWrite"/> (the caller's fences, the domain's
    /// preconditions and the owners' floor read afresh) runs on the draft as read; the domain decides and returns the change.
    /// A request APPENDS its row; a decision APPENDS its decision row and, when approved, moves exactly that line's quantity
    /// columns — with the header's version, the attempt record and the audit event, or nothing at all. The approval axis, the
    /// revision, every other line, the slices and the commercial columns do not move (checked).
    /// </summary>
    public async Task<SalesDraftStateResult?> ChangeRemainderAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid draftId, Func<SalesOrderDraft, DateTimeOffset, RemainderChangeFacts> mutate, SalesDraftStateAudit audit,
        Func<SalesOrderDraft, CancellationToken, Task> beforeWrite, CancellationToken cancellationToken = default,
        Func<SalesOrderDraft, System.Data.IDbTransaction, CancellationToken, Task>? withinTransaction = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(beforeWrite);
        if (withinTransaction is not null && commandName != SalesDraftCommands.ApproveRemainderChangeV1)
            throw new ArgumentException("Only an approved remainder change releases future demand.", nameof(withinTransaction));
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (ownedCustomerReturnDecision is not null || contractDiscountDecisionReadFence is not null)
            throw new InvalidOperationException("Selected return decision or contract read cannot dispatch a foreign draft mutation.");
        RequireCommand(commandName);
        RequireRemainderDecisionCommand(envelope, requestHash, commandName, writes: true);
        RequireContractDiscountDecisionCommand(envelope, requestHash, commandName, writes: true);
        if (ownedCustomerReturnDecision is not null) RequireCustomerReturnDecisionCommand(envelope, requestHash, commandName, writes: true);
        if (!SalesDraftCommands.IsRemainderCommand(commandName))
        {
            throw new ArgumentException("Yalnız kalan değişikliği komutları satır kalanını değiştirir.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Kalan değişikliği komutunun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var attempt = await dbContext.DraftAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        if (attempt is not null)
        {
            if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                    "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
            }

            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.DraftId is not { } recordedId)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindDraftAsync(recordedId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının taslağı bulunamadı.");
            return new SalesDraftStateResult(stored, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (draftId == Guid.Empty)
        {
            return null;
        }

        await RemainderDecisionReadFenceAsync(cancellationToken);
        var row = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        // The line rows are tracked so an approved change can move its line's quantity columns in this save (the guard admits only those).
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var lineRows = await dbContext.DraftLines.Where(line => line.DraftId == draftId).OrderBy(line => line.LineNo).ToListAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var draft = (await RestoreAsync([row], cancellationToken)).Single();
        await RemainderDecisionReadFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        await beforeWrite(draft, cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var before = Remainders(draft);
        var versionBefore = draft.Version;
        var revisionBefore = draft.Revision;
        var approvalBefore = (draft.ApprovalState, draft.Approval);
        var commercialBefore = draft.Lines.Select(line => line.Commercial).ToArray();
        var quantitiesBefore = draft.Lines.Select(line => line.QuantityText).ToArray();
        var countBefore = draft.RemainderChanges.Count;
        var now = timeProvider.GetUtcNow();
        var facts = mutate(draft, now);
        var requesting = commandName == SalesDraftCommands.RequestRemainderChangeV1;
        var moved = draft.Lines.Where((line, index) => !string.Equals(line.QuantityText, quantitiesBefore[index], StringComparison.Ordinal)).ToArray();
        var consistent = facts is not null && draft.Version == versionBefore + 1 && draft.Id == row.Id && draft.CompanyId == companyId
            && draft.Revision == revisionBefore && (draft.ApprovalState, draft.Approval) == approvalBefore
            && draft.Lines.Select(line => line.Commercial).SequenceEqual(commercialBefore)
            && draft.RemainderChanges.Count == (requesting ? countBefore + 1 : countBefore)
            && ReferenceEquals(draft.RemainderChanges[^1], facts)
            && (requesting
                ? facts.Decision is null && moved.Length == 0
                : facts.Decision is { } decided && (decided.Outcome == RemainderChangeState.Approved
                    ? moved.All(line => line.Id == facts.Request.LineId)
                    : moved.Length == 0));
        if (!consistent)
        {
            throw new InvalidOperationException("Kalan değişikliği tam olarak bir sürüm ilerletir; onay eksenini, revizyonu ve başka satırı değiştirmez.");
        }

        // S15: the owner's release in the same SQL transaction, after the domain decided and before anything is staged.
        await using var ownTransaction = withinTransaction is null || ownedRemainderDecision is not null
            ? null : await BeginCancellationTransactionAsync(cancellationToken);
        if (withinTransaction is not null)
        {
            if (ownTransaction is not null)
            {
                await withinTransaction(draft, ownTransaction.GetDbTransaction(), cancellationToken);
            }
            else
            {
                await RemainderDecisionReadFenceAsync(cancellationToken);
                var boundary = dbContext.Database.CurrentTransaction
                    ?? throw new InvalidOperationException("Satır kalanı kararı sınırı açık bir SQL işlemi taşımıyor; hiçbir şey kaydedilmedi.");
                // The boundary commits a recorded terminal answer: a refused release is rolled back to here first, so no owner
                // write of this attempt survives beside it.
                await boundary.CreateSavepointAsync(RemainderReleaseSavepoint, cancellationToken);
                try
                {
                    await withinTransaction(draft, boundary.GetDbTransaction(), cancellationToken);
                }
                catch (Exception failure)
                {
                    // A13: a deadlock victim (1205) or a doomed transaction has no savepoint left to return to. The original
                    // failure goes to the boundary's own retry / 409 / 503 path unchanged — never hidden behind a rollback error.
                    if (DeadlockIn(failure) is { } deadlock)
                    {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(deadlock).Throw();
                    }

                    if (boundary.GetDbTransaction() is { Connection: null })
                    {
                        throw;
                    }

                    try
                    {
                        await boundary.RollbackToSavepointAsync(RemainderReleaseSavepoint, CancellationToken.None);
                    }
                    catch (Exception rollback) when (rollback is not OperationCanceledException)
                    {
                        // The transaction can no longer roll back to the savepoint (doomed): the original failure is the answer.
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    }

                    throw;
                }

                await RemainderDecisionReadFenceAsync(cancellationToken);
            }
        }

        var request = facts!.Request;
        if (requesting)
        {
            dbContext.DraftRemainderChanges.Add(new DraftRemainderChangeRow
            {
                CompanyId = companyId,
                DraftId = draft.Id,
                ChangeNo = request.ChangeNo,
                Revision = request.Revision,
                LineNo = request.LineNo,
                LineId = request.LineId,
                Kind = (int)request.Kind,
                OrderedQuantityText = request.OrderedQuantityText,
                RequestedQuantity = request.RequestedQuantity,
                RequestedQuantityText = request.RequestedQuantityText,
                Reason = request.Reason,
                RequestedBy = request.RequestedBy,
                RequestedAtUtc = request.RequestedAtUtc,
                LoadedQuantity = request.Floor.Loaded,
                ShippedQuantity = request.Floor.Shipped,
                DeliveredQuantity = request.Floor.Delivered,
                DraftVersion = draft.Version,
                CorrelationId = envelope.CorrelationId.Trim(),
            });
        }
        else
        {
            var decision = facts.Decision!;
            dbContext.DraftRemainderDecisions.Add(new DraftRemainderDecisionRow
            {
                CompanyId = companyId,
                DraftId = draft.Id,
                ChangeNo = request.ChangeNo,
                Outcome = (int)decision.Outcome,
                DecidedBy = decision.DecidedBy,
                DecidedAtUtc = decision.DecidedAtUtc,
                Reason = decision.Reason,
                ResultQuantity = decision.ResultQuantity,
                ResultQuantityText = decision.ResultQuantityText,
                LoadedQuantity = decision.Floor?.Loaded,
                ShippedQuantity = decision.Floor?.Shipped,
                DeliveredQuantity = decision.Floor?.Delivered,
                DraftVersion = draft.Version,
                CorrelationId = envelope.CorrelationId.Trim(),
            });
            foreach (var line in moved)
            {
                var lineRow = lineRows.Single(candidate => candidate.LineNo == line.LineNo);
                lineRow.Quantity = line.Quantity.Value;
                lineRow.QuantityText = line.QuantityText;
            }
        }

        row.Version = draft.Version;
        row.UpdatedAtUtc = draft.UpdatedAtUtc;
        dbContext.DraftAttempts.Add(new DraftAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            DraftId = draft.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            DraftEntityType,
            draft.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json),
            JsonSerializer.Serialize(new { remainder = Remainders(draft), change = RemainderAudit(facts) }, Json),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        if (ownedRemainderDecision is not null) await SaveRemainderDecisionAsync(cancellationToken);
        else await SaveAsync(cancellationToken);
        if (ownTransaction is not null) await ownTransaction.CommitAsync(cancellationToken);
        return new SalesDraftStateResult(draft, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>S15: the savepoint a remainder approval's future-supply release rolls back to inside the decision boundary.</summary>
    private const string RemainderReleaseSavepoint = "SalesRemainderRelease";

    /// <summary>A13: the deadlock-victim SqlException (1205) anywhere in <paramref name="failure"/>'s chain, wrapped or aggregated.</summary>
    /// Every wrapper depth is walked (the raw SqlException, the save's DbUpdateException and either one inside EF Core's
    /// InvalidOperationException), at most 16 deep; the boundary then reads the raw 1205 as a lost race (retry / 409 / 503).
    internal static Microsoft.Data.SqlClient.SqlException? DeadlockIn(Exception? failure)
    {
        var depth = 0;
        for (Exception? current = failure; current is not null; current = current.InnerException)
        {
            if (++depth > 16)
            {
                return null;
            }

            if (current is Microsoft.Data.SqlClient.SqlException { Number: 1205 } sql)
            {
                return sql;
            }

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    if (DeadlockIn(inner) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            }
        }

        return null;
    }

    /// <summary>The audit picture of the lines' remainders: every line's quantity text and remainder state, and the version.</summary>
    private static object Remainders(SalesOrderDraft draft) => new
    {
        version = draft.Version,
        lines = draft.Lines.Select(line => new { line.LineNo, line.Id, quantity = line.QuantityText, remainder = line.Remainder.ToString() }).ToArray(),
    };

    /// <summary>The audit picture of one remainder change: the request with the owner's floor it was asked on, and the decision.</summary>
    private static object RemainderAudit(RemainderChangeFacts facts) => new
    {
        facts.Request.ChangeNo,
        facts.Request.LineId,
        kind = facts.Request.Kind.ToString(),
        state = facts.State.ToString(),
        facts.Request.OrderedQuantityText,
        facts.Request.RequestedQuantityText,
        facts.Request.Reason,
        requestFloor = facts.Request.Floor,
        decision = facts.Decision is null ? null : new
        {
            facts.Decision.DecidedBy,
            facts.Decision.Reason,
            facts.Decision.ResultQuantityText,
            floor = facts.Decision.Floor,
        },
    };

    /// <summary>The audit picture of a draft's delivery dates: the header's, every line's and every slice's (id, quantity, date).</summary>
    private static object Schedule(SalesOrderDraft draft) => new
    {
        schedule = draft.DeliverySchedules.Count,
        requestedDeliveryDate = draft.Header.RequestedDeliveryDate,
        lines = draft.Lines.Select(line => new
        {
            line.LineNo,
            line.RequestedDeliveryDate,
            slices = line.RequestedDeliverySlices.Select(slice => new { slice.SliceId, slice.QuantityText, slice.RequestedDeliveryDate }).ToArray(),
        }).ToArray(),
    };

    /// <summary>
    /// DEC-SAL-002: the audit picture of a draft's ordered quantities — revision, approval axis, every line's quantity text and,
    /// after an archive, the reason the last approved revision was superseded.
    /// </summary>
    internal static object QuantityPicture(SalesOrderDraft draft) => new
    {
        revision = draft.Revision,
        state = draft.ApprovalState.ToString(),
        approval = draft.Approval,
        supersededReason = draft.ArchivedRevisions.Count == 0 ? null : draft.ArchivedRevisions[^1].Reason,
        lines = draft.Lines.Select(line => new { line.LineNo, line.Id, quantity = line.QuantityText }).ToArray(),
    };

    /// <summary>The audit picture of a draft's commercial surface: revision, approval axis and every line's fields.</summary>
    internal static object CommercialPicture(SalesOrderDraft draft) => new
    {
        revision = draft.Revision,
        state = draft.ApprovalState.ToString(),
        approval = draft.Approval,
        lines = draft.Lines.Select(line => new
        {
            line.LineNo, line.Commercial.UnitPrice, line.Commercial.PriceUnitId, line.Commercial.DiscountPercent,
            // AT-018 / AT-021: the reference, the visible adjustments and the net in the audit trail.
            line.Commercial.Reference, line.Commercial.DiscountAmount, line.Commercial.SurchargePercent, line.Commercial.SurchargeAmount,
            line.Commercial.FloorException,
            // SAT-D2 / API-12: the discount-limit check (who set the discount, the limit applied, the approval).
            line.Commercial.DiscountCheck,
            netUnitPrice = SalesLinePriceCalculator.NetUnitPriceText(line.Commercial),
            // MOD-03 → Sales (SAT-D93/D97): the line's tax snapshot, with the override's reason when the salesperson changed it.
            tax = line.Tax,
        }).ToArray(),
    };

    public async Task<SalesOrderDraft?> FindDraftAsync(Guid draftId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var row = await dbContext.Drafts.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == draftId, cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        return row is null ? null : (await RestoreAsync([row], cancellationToken)).Single();
    }

    public async Task<SalesDraftPage> ListDraftsAsync(int pageSize, string? cursor, RecordVisibilityV1 visibility, CancellationToken cancellationToken = default,
        InternalApprovalState? approvalState = null)
    {
        var companyId = RequireResolvedCompany();
        if (pageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), $"Sayfa boyutu 1–{MaximumPageSize} olmalıdır (varsayılan {DefaultPageSize}).");
        }

        var query = dbContext.Drafts.AsNoTracking().VisibleTo(visibility);
        if (approvalState is { } state)
        {
            if (!Enum.IsDefined(state))
            {
                throw new ArgumentOutOfRangeException(nameof(approvalState));
            }

            var stateValue = (int)state;
            query = query.Where(row => row.ApprovalState == stateValue);
        }

        if (cursor is not null)
        {
            var (createdAtUtc, id) = ListCursor.Decode(cursor, companyId);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc || (row.CreatedAtUtc == createdAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        var drafts = await RestoreAsync(page, cancellationToken);
        var last = page.LastOrDefault();
        return new SalesDraftPage(drafts, hasMore && last is not null ? ListCursor.Encode(companyId, last.CreatedAtUtc, last.Id) : null);
    }

    /// <summary>
    /// MOD-01 / API-06: the open approved orders of one customer account, under the tenant filter (and the company again,
    /// explicitly), oldest first, rebuilt through the domain like every read. Untracked; writes nothing.
    /// </summary>
    public async Task<IReadOnlyList<SalesOrderDraft>> ListOpenApprovedOrdersAsync(Guid partyId, Guid companyAccountId, int take,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        if (partyId == Guid.Empty || companyAccountId == Guid.Empty)
        {
            return [];
        }

        var open = (int)SalesDraftState.Draft;
        var approved = (int)InternalApprovalState.Approved;
        var rows = await dbContext.Drafts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                && row.State == open
                && (row.ApprovalState == approved
                    || dbContext.DraftRevisions.Any(revision => revision.CompanyId == companyId && revision.DraftId == row.Id)))
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        return await RestoreAsync(rows, cancellationToken);
    }

    private void AddDraft(SalesOrderDraft draft, SalesDraftWriteEnvelope envelope, DateTimeOffset now)
    {
        // The row mapping lives in SalesDraftRows (one mapping for the store and the gated fixture store).
        SalesDraftRows.Add(dbContext, draft, envelope.ActorId, envelope.CorrelationId);
        _ = now;
    }

    /// <summary>Rebuilds stored drafts through the domain: every rule of a new draft holds again, and the stored version must be the one the rebuild reaches.</summary>
    private async Task<IReadOnlyList<SalesOrderDraft>> RestoreAsync(IReadOnlyList<DraftRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var ids = rows.Select(row => row.Id).ToArray();
        var marginCostRows = await dbContext.DraftMarginCosts.AsNoTracking().Where(cost => ids.Contains(cost.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var kilogramsPerUnitRows = await dbContext.DraftLineKilogramsPerUnit.AsNoTracking().Where(item => ids.Contains(item.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var lines = await dbContext.DraftLines.AsNoTracking().Where(line => ids.Contains(line.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var slices = await dbContext.DraftDeliverySlices.AsNoTracking().Where(slice => ids.Contains(slice.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var revisions = await dbContext.DraftRevisions.AsNoTracking().Where(revision => ids.Contains(revision.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var revisionLines = await dbContext.DraftRevisionLines.AsNoTracking().Where(line => ids.Contains(line.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var revisionHeaders = await dbContext.DraftRevisionHeaders.AsNoTracking().Where(header => ids.Contains(header.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var schedules = await dbContext.DraftDeliverySchedules.AsNoTracking().Where(schedule => ids.Contains(schedule.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var scheduleDates = await dbContext.DraftDeliveryScheduleDates.AsNoTracking().Where(date => ids.Contains(date.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var cancellations = await dbContext.DraftCancellations.AsNoTracking().Where(cancellation => ids.Contains(cancellation.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var forceClosures = await dbContext.DraftForceClosures.AsNoTracking().Where(closure => ids.Contains(closure.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var userClosures = await dbContext.DraftUserClosures.AsNoTracking().Where(closure => ids.Contains(closure.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        // SAT-D538: the recorded conversions to cash (at most one per draft), under the same fences.
        var cashConversions = await dbContext.DraftCashConversions.AsNoTracking().Where(conversion => ids.Contains(conversion.DraftId)).ToListAsync(cancellationToken);
        // YOL-D259: the old order lines each order carries over (active or released by a cancellation), in the same read.
        var legacyClaims = await dbContext.DraftLegacyLineClaims.AsNoTracking().Where(claim => ids.Contains(claim.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var remainderChanges = await dbContext.DraftRemainderChanges.AsNoTracking().Where(change => ids.Contains(change.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var remainderDecisions = await dbContext.DraftRemainderDecisions.AsNoTracking().Where(decision => ids.Contains(decision.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var customerRejections = await dbContext.DraftCustomerRejections.AsNoTracking().Where(rejection => ids.Contains(rejection.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var overDeliveryApprovals = await dbContext.DraftOverDeliveryApprovals.AsNoTracking().Where(approval => ids.Contains(approval.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var lineClosures = await dbContext.DraftLineClosures.AsNoTracking().Where(closure => ids.Contains(closure.DraftId)).ToListAsync(cancellationToken);
        await PriceFloorApprovalFenceAsync(cancellationToken);
        await DiscountApprovalFenceAsync(cancellationToken);
        await OverDeliveryRequestApprovalFenceAsync(cancellationToken);
        await RiskExceptionDecisionFenceAsync(cancellationToken);
        await ContractDiscountDecisionFenceAsync(cancellationToken);
        await RemainderDecisionReadFenceAsync(cancellationToken);
        var drafts = new List<SalesOrderDraft>(rows.Count);
        foreach (var row in rows)
        {
            var header = new SalesDraftHeader(row.PartyId, row.CompanyAccountId, row.CurrencyId, row.BusinessDate,
                row.RequestedDeliveryDate, row.Note,
                Reference(row.DeliveryAddressId, row.DeliveryAddressVersion), Reference(row.ContactId, row.ContactVersion),
                Reference(row.ResponsibleId, row.ResponsibleVersion), Reference(row.PaymentTermsId, row.PaymentTermsVersion),
                Reference(row.SourceStrategyId, row.SourceStrategyVersion), Reference(row.PackageId, row.PackageVersion),
                SalesDueTermsJson.Restore(row.DueTermsJson), row.SalesOwnerUserId, SalesTaxJson.RestoreBuyer(row.BuyerTaxJson),
                row.IsSubcontractService);
            var money = new MoneyProfileSnapshot(row.CompanyId, row.CurrencyId, row.MoneyOperation, row.MoneyProfileId,
                row.MoneyProfileVersion, row.MoneyEffectiveOn, row.MoneyIsActive, row.MoneyEffectiveFrom, row.MoneyEffectiveThrough,
                row.MoneyScale);
            var draft = SalesOrderDraft.Create(row.Id, row.CompanyId, row.DocumentNo, header, money, row.CreatedAtUtc,
                row.CustomerAcceptanceRequired);
            // SAT-D541 (a): the kilogram identity (Settings unit contract), as on create — not persisted.
            draft.UseKilogramUnit(GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsUnitIdentitiesV1.Kilogram);
            foreach (var line in lines.Where(line => line.DraftId == row.Id).OrderBy(line => line.LineNo))
            {
                var lineSlices = slices.Where(slice => slice.DraftId == row.Id && slice.LineNo == line.LineNo)
                    .OrderBy(slice => slice.SliceNo)
                    .Select(slice => new DeliverySliceInput(slice.SliceId, slice.OrderUnitId, slice.QuantityText, slice.Quantity,
                        slice.RequestedDeliveryDate))
                    .ToArray();
                var input = new SalesDraftLineInput(
                    line.LineId,
                    new ProductSnapshot(line.ProductId, line.ProductVersion, line.ProductCode, line.ProductName, line.ProductEffectiveOn,
                        SalesStockUnitColumns.Restore(line.StockUnitCompanyId, line.StockUnitId, line.StockUnitProfileId, line.StockUnitProfileVersion),
                        new UnitBindingSnapshot(line.SalesUnitCompanyId, line.SalesUnitId, line.SalesUnitProfileId, line.SalesUnitProfileVersion),
                        new UnitBindingSnapshot(line.OrderUnitBindingCompanyId, line.OrderUnitBindingUnitId, line.OrderUnitBindingProfileId,
                            line.OrderUnitBindingProfileVersion)),
                    new UnitProfileSnapshot(line.OrderUnitCompanyId, line.OrderUnitId, line.OrderUnitCode, line.OrderUnitDimensionCode,
                        line.OrderUnitProfileId, line.OrderUnitProfileVersion, line.OrderUnitIsKilogram, line.OrderUnitProfileScale,
                        line.OrderUnitScale, line.OrderUnitIsActive, line.OrderUnitEffectiveFrom, line.OrderUnitEffectiveThrough),
                    line.QuantityText,
                    line.Quantity,
                    line.RequestedDeliveryDate,
                    line.Note,
                    SalesLinePricingJson.Restore(line.UnitPrice, line.PriceUnitId, line.DiscountPercent, line.PricingJson),
                    lineSlices, SalesTaxJson.RestoreLine(line.TaxJson), line.ItemType, line.CertificateRequest);
                // SAT-D167 (EK24): a line a line revision added is rebuilt without a version step (the revision was one step).
                var restored = line.AddedInRevision is { } addedIn
                    ? draft.RestoreAddedLine(input, addedIn)
                    : draft.RestoreLine(draft.Version, input, row.UpdatedAtUtc);
                if (restored.LineNo != line.LineNo)
                {
                    throw new InvalidOperationException("Kayıtlı satır numaraları taslağın satır sırasıyla uyuşmuyor.");
                }
            }

            // SAT-D211 (EK36): a recorded reinstatement (a rejection reverted the line's removal) — restored first, while every line
            // is still active, since a reinstated line may have been removed again by a later revision.
            foreach (var line in lines.Where(line => line.DraftId == row.Id && line.ReinstatedInRevision is not null).OrderBy(line => line.LineNo))
            {
                draft.RestoreReinstatement(line.LineId, line.ReinstatedInRevision!.Value);
            }

            // SAT-D167 (EK24): the removed (passive) lines leave the active lines after every line is rebuilt (numbers kept).
            foreach (var line in lines.Where(line => line.DraftId == row.Id && line.RemovedInRevision is not null).OrderBy(line => line.LineNo))
            {
                draft.RestoreLineRemoval(line.LineId, line.RemovedInRevision!.Value, line.ReplacedByLineId);
            }

            // K3 Head B: the revision number and the archived approved revisions, oldest first; a history that does not fit is refused.
            // D2: the creator is restored so "one's OWN draft" is a fact of the aggregate, measured on the server.
            draft.RestoreCreator(row.CreatedBy);
            if (row.SourceQuoteId is { } sourceQuoteId)
            {
                // SAT-D152 (EK21): an order converted from a quote keeps the quote's customer; the domain refuses a customer change.
                draft.RestoreSourceQuote(sourceQuoteId);
            }

            draft.RestoreRevision(row.Revision);
            foreach (var archived in revisions.Where(revision => revision.DraftId == row.Id).OrderBy(revision => revision.Revision))
            {
                draft.RestoreArchivedRevision(new ApprovedRevisionSnapshot(archived.Revision,
                    new ApprovalFacts(archived.SubmittedBy, archived.SubmittedAtUtc, archived.ApprovedBy, archived.ApprovedAtUtc, null),
                    archived.MoneyProfileId, archived.MoneyProfileVersion, archived.MoneyScale, archived.ArchivedAtUtc, archived.ArchivedBy,
                    [.. revisionLines.Where(line => line.DraftId == row.Id && line.Revision == archived.Revision).OrderBy(line => line.LineNo)
                        .Select(line => new RevisionLineSnapshot(line.LineId, line.LineNo, line.ProductId, line.ProductVersion, line.OrderUnitId,
                            line.QuantityText, SalesLinePricingJson.Restore(line.UnitPrice, line.PriceUnitId, line.DiscountPercent, line.PricingJson),
                            SalesTaxJson.RestoreLine(line.TaxJson), line.CertificateRequest))],
                    archived.Reason,
                    // API-04: every archive has its header row (AddDraftHeaderRevisions backfilled the older ones); none is refused.
                    RevisionHeader(revisionHeaders.SingleOrDefault(header => header.DraftId == row.Id && header.Revision == archived.Revision)
                        ?? throw new InvalidOperationException("Kayıtlı onaylı revizyonun başlığı yok."))));
            }

            // DEC-SAL-003: every recorded delivery schedule, oldest first, BEFORE the approval axis (its version floor counts
            // them). The last one's dates become the draft's current dates; a history that does not fit is refused.
            foreach (var schedule in schedules.Where(schedule => schedule.DraftId == row.Id).OrderBy(schedule => schedule.ScheduleNo))
            {
                var dates = scheduleDates.Where(date => date.DraftId == row.Id && date.ScheduleNo == schedule.ScheduleNo).ToArray();
                draft.RestoreDeliverySchedule(new DeliveryScheduleSnapshot(schedule.ScheduleNo, schedule.RequestedDeliveryDate,
                    schedule.ChangedBy, schedule.ChangedAtUtc,
                    [.. dates.Where(date => date.SliceNo == 0).OrderBy(date => date.LineNo).Select(date => new LineScheduleSnapshot(
                        draft.AllLines.SingleOrDefault(line => line.LineNo == date.LineNo)?.Id
                            ?? throw new InvalidOperationException("Kayıtlı termin satırı taslakta yok."),
                        date.LineNo,
                        date.RequestedDeliveryDate,
                        [.. dates.Where(slice => slice.LineNo == date.LineNo && slice.SliceNo >= 1).OrderBy(slice => slice.SliceNo)
                            .Select(slice => new SliceScheduleSnapshot(
                                slice.SliceId ?? throw new InvalidOperationException("Kayıtlı termin diliminin kimliği yok."),
                                slice.SliceNo,
                                draft.AllLines.Single(line => line.LineNo == date.LineNo).RequestedDeliverySlices
                                    .ElementAtOrDefault(slice.SliceNo - 1)?.QuantityText
                                    ?? throw new InvalidOperationException("Kayıtlı termin dilimi satırda yok."),
                                slice.RequestedDeliveryDate ?? throw new InvalidOperationException("Kayıtlı termin diliminin tarihi yok.")))]))]));
            }

            // Partial delivery: every recorded remainder change with its decision, oldest first, BEFORE the approval axis (its
            // version floor counts one step per request and one per decision). The line rows already carry the approved
            // quantities; a history that does not fit is refused, not repaired.
            foreach (var change in remainderChanges.Where(change => change.DraftId == row.Id).OrderBy(change => change.ChangeNo))
            {
                var decision = remainderDecisions.SingleOrDefault(candidate => candidate.DraftId == row.Id && candidate.ChangeNo == change.ChangeNo);
                draft.RestoreRemainderChange(RemainderChange(change, decision));
            }

            if (remainderDecisions.Any(decision => decision.DraftId == row.Id
                    && remainderChanges.All(change => change.DraftId != row.Id || change.ChangeNo != decision.ChangeNo)))
            {
                throw new InvalidOperationException("Kayıtlı kalan kararı isteği olmadan duruyor.");
            }

            // SAT-D17: every recorded line closure in recorded order (its draft version), BEFORE the approval axis (its version floor
            // counts them) and BEFORE the force-closure (whose snapshot of a closed line is its closure's own triple); the stored line
            // position must be the line's.
            foreach (var closure in lineClosures.Where(candidate => candidate.DraftId == row.Id).OrderBy(candidate => candidate.DraftVersion))
            {
                if (draft.Lines.SingleOrDefault(line => line.Id == closure.LineId)?.LineNo != closure.LineNo)
                {
                    throw new InvalidOperationException("Kayıtlı satır kapatmasının satır sırası siparişin satırıyla uyuşmuyor.");
                }

                draft.RestoreLineClosure(new LineClosureFacts(closure.LineId, closure.BasisRevision, closure.Ordered,
                    closure.ShippedAtClosure, closure.CancelledRemainder, (DeliveryToleranceBand)closure.Band, closure.ClosedBy,
                    closure.ClosedAtUtc));
            }

            // DEC-SAL-005: the recorded cancellation, BEFORE the approval axis (its version floor counts it as one step). The
            // header's lifecycle state and the appended row must agree: a cancelled header without its row, or a row beside a
            // Draft header, is refused, not repaired.
            var cancellation = cancellations.SingleOrDefault(candidate => candidate.DraftId == row.Id);
            // No 30 / SAT-D12: the same for the recorded force-closure — a closed header without its row, or a row beside any
            // other lifecycle state, is refused, not repaired.
            var forceClosure = forceClosures.SingleOrDefault(candidate => candidate.DraftId == row.Id);
            // SAT-D32: a closed header carries EXACTLY ONE closure record — the force-closure's or the user closure's — never
            // none and never both; a closure row beside any other lifecycle state is refused, not repaired.
            var userClosure = userClosures.SingleOrDefault(candidate => candidate.DraftId == row.Id);
            if ((row.State == (int)SalesDraftState.Cancelled) != (cancellation is not null)
                || (row.State == (int)SalesDraftState.Closed) != (forceClosure is not null || userClosure is not null)
                || (forceClosure is not null && userClosure is not null)
                || row.State is not ((int)SalesDraftState.Draft or (int)SalesDraftState.Cancelled or (int)SalesDraftState.Closed))
            {
                throw new InvalidOperationException("Kayıtlı yaşam döngüsü durumu ile iptal, zorla kapatma ya da kullanıcı kapatması kaydı uyuşmuyor.");
            }

            if (cancellation is not null)
            {
                draft.RestoreCancellation(new CancellationFacts(cancellation.Revision, cancellation.CancelledBy, cancellation.CancelledAtUtc,
                    cancellation.Reason, CancellationImpact(cancellation), RestoreInvoicedServiceLines(cancellation.InvoicedServiceLinesJson)));
            }

            if (forceClosure is not null)
            {
                draft.RestoreForceClosure(new ForceClosureFacts(forceClosure.Revision, forceClosure.ClosedBy, forceClosure.ClosedAtUtc,
                    forceClosure.Reason, ForceClosureImpact(forceClosure), ForceClosureLines(forceClosure)));
            }

            if (userClosure is not null)
            {
                // SAT-D32: the recorded user closure, BEFORE the approval axis (its version floor counts the closed lifecycle once).
                draft.RestoreUserClosure(new UserClosureFacts(userClosure.Revision, userClosure.ClosedBy, userClosure.ClosedAtUtc));
            }

            var claims = legacyClaims.Where(claim => claim.DraftId == row.Id).ToList();
            if (claims.Count > 0 || row.LegacyOrderNo is not null)
            {
                // YOL-D259: the header number and every claim name the same old order; a row that disagrees is refused, not repaired.
                if (row.LegacyOrderNo is null || claims.Count == 0 || claims.Any(claim => claim.LegacyOrderNo != row.LegacyOrderNo))
                {
                    throw new InvalidOperationException("Kayıtlı eski sipariş numarası ile eski satır bağları uyuşmuyor.");
                }

                draft.RestoreLegacyReference(new LegacyOrderReference(row.LegacyOrderNo,
                    claims.ToDictionary(claim => claim.LineId, claim => claim.LegacyLineNo)));
            }

            if (cashConversions.SingleOrDefault(candidate => candidate.DraftId == row.Id) is { } cashConversion)
            {
                // SAT-D538: the recorded conversion to cash, BEFORE the approval axis (its version floor counts it once).
                draft.RestoreCashConversion(new CashConversionFacts(cashConversion.Revision, cashConversion.ConvertedBy,
                    cashConversion.ConvertedAtUtc, cashConversion.Reason));
            }

            draft.RestoreCustomerAcceptance(row.CustomerAcceptedRevision is null
                ? null
                : new CustomerAcceptanceFacts(row.CustomerAcceptedRevision.Value,
                    row.CustomerAcceptedBy ?? throw new InvalidOperationException("Kayıtlı müşteri kabul eden kimliği yok."),
                    row.CustomerAcceptedAtUtc ?? throw new InvalidOperationException("Kayıtlı müşteri kabul zamanı yok.")));

            // SAT-D115: every recorded customer rejection, oldest first, BEFORE the approval axis (its version floor counts them).
            foreach (var rejection in customerRejections.Where(candidate => candidate.DraftId == row.Id).OrderBy(candidate => candidate.Revision))
            {
                draft.RestoreCustomerRejection(new CustomerRejectionFacts(rejection.Revision, rejection.RejectedBy, rejection.RejectedAtUtc,
                    rejection.Reason));
            }

            // SAT-D30 / SAT-D213: every recorded over-delivery approval in recorded order (its draft version), BEFORE the approval axis
            // (its version floor counts them); the stored line position must be the line's.
            foreach (var approval in overDeliveryApprovals.Where(candidate => candidate.DraftId == row.Id).OrderBy(candidate => candidate.DraftVersion))
            {
                if (draft.Lines.SingleOrDefault(line => line.Id == approval.LineId)?.LineNo != approval.LineNo)
                {
                    throw new InvalidOperationException("Kayıtlı fazla teslim onayının satır sırası siparişin satırıyla uyuşmuyor.");
                }

                draft.RestoreOverDeliveryApproval(new OverDeliveryApprovalFacts(approval.LineId, approval.ApprovalNo, approval.BasisRevision,
                    approval.Ordered, approval.ApprovedShipped, approval.ApprovedBy, approval.ApprovedAtUtc));
            }

            // SALES-A1: the stored approval axis, restored without a transition; the facts must fit the state.
            draft.RestoreApproval((InternalApprovalState)row.ApprovalState,
                new ApprovalFacts(row.SubmittedBy, row.SubmittedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.RejectionReason),
                row.Version, row.UpdatedAtUtc);
            if (draft.Version != row.Version)
            {
                throw new InvalidOperationException("Kayıtlı taslağın sürümü satırlarından yeniden kurulan sürümle uyuşmuyor.");
            }

            foreach (var cost in marginCostRows.Where(item => item.DraftId == draft.Id).OrderBy(item => item.Revision))
                draft.RestoreMarginCost(new SalesMarginCostSnapshot(cost.LineId, cost.Revision, cost.ProductId, cost.UnitId, cost.Quantity,
                    cost.CurrencyId, cost.CostPerUnit, cost.UnavailableReason is { } reason ? (SalesLineMarginUnavailableReason)reason : null,
                    cost.SourceProof, cost.RecordedAtUtc,
                    cost.SaleRateCurrencyId is { } saleCurrency && cost.SaleExchangeRate is { } saleRate && cost.SaleRateDay is { } saleDay
                        ? new SalesMarginSaleRate(saleCurrency, saleRate, saleDay)
                        : null));
            RestoreKilogramsPerUnit(draft, kilogramsPerUnitRows);

            drafts.Add(draft);
        }

        return drafts;
    }

    /// <summary>The impact stored with a cancellation: its token (the row's column) and the sources of its JSON; a mismatch is refused.</summary>
    private static CancellationImpactSnapshot CancellationImpact(DraftCancellationRow row)
    {
        var stored = JsonSerializer.Deserialize<StoredImpact>(row.ImpactJson, Json);
        if (stored is null || stored.Sources is null || !string.Equals(stored.Token, row.ImpactToken, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Kayıtlı iptal etkisi okunamadı.");
        }

        return new CancellationImpactSnapshot(row.ImpactToken, [.. stored.Sources]);
    }

    private sealed record StoredImpact(string Token, IReadOnlyList<CancellationImpactEntry> Sources);

    /// <summary>The impact stored with a force-closure: its token (the row's column) and the sources of its JSON; a mismatch is refused.</summary>
    private static ForceClosureImpactSnapshot ForceClosureImpact(DraftForceClosureRow row)
    {
        var stored = JsonSerializer.Deserialize<StoredForceClosureImpact>(row.ImpactJson, Json);
        if (stored is null || stored.Sources is null || stored.Sources.Any(source => source is null)
            || !string.Equals(stored.Token, row.ImpactToken, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Kayıtlı zorla kapatma etkisi okunamadı.");
        }

        return new ForceClosureImpactSnapshot(row.ImpactToken, [.. stored.Sources]);
    }

    /// <summary>The closed remainders stored with a force-closure; the domain's restore checks them against the order's lines.</summary>
    private static IReadOnlyList<ForceClosureLineSnapshot> ForceClosureLines(DraftForceClosureRow row)
    {
        var stored = JsonSerializer.Deserialize<IReadOnlyList<ForceClosureLineSnapshot>>(row.LinesJson, Json);
        if (stored is null || stored.Any(line => line is null))
        {
            throw new InvalidOperationException("Kayıtlı zorla kapatma satırları okunamadı.");
        }

        return stored;
    }

    private sealed record StoredForceClosureImpact(string Token, IReadOnlyList<ForceClosureImpactEntry> Sources);

    /// <summary>A stored remainder change and its decision as the domain's facts; an undefined kind or outcome is refused, not repaired.</summary>
    private static RemainderChangeFacts RemainderChange(DraftRemainderChangeRow change, DraftRemainderDecisionRow? decision)
    {
        if (!Enum.IsDefined((RemainderChangeKind)change.Kind)
            || (decision is not null && decision.Outcome is not ((int)RemainderChangeState.Approved or (int)RemainderChangeState.Rejected)))
        {
            throw new InvalidOperationException("Kayıtlı kalan değişikliğinin türü ya da sonucu tanımsız.");
        }

        var request = new RemainderChangeRequest(change.ChangeNo, change.Revision, change.LineId, change.LineNo, (RemainderChangeKind)change.Kind,
            change.OrderedQuantityText, change.RequestedQuantity, change.RequestedQuantityText, change.Reason, change.RequestedBy,
            change.RequestedAtUtc, new RemainderFloor(change.LoadedQuantity, change.ShippedQuantity, change.DeliveredQuantity));
        return new RemainderChangeFacts(request, decision is null
            ? null
            : new RemainderChangeDecision((RemainderChangeState)decision.Outcome, decision.DecidedBy, decision.DecidedAtUtc, decision.Reason,
                decision.ResultQuantity, decision.ResultQuantityText,
                decision.LoadedQuantity is { } loaded && decision.ShippedQuantity is { } shipped && decision.DeliveredQuantity is { } delivered
                    ? new RemainderFloor(loaded, shipped, delivered)
                    : null));
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // Nothing of the failed write stays tracked: the caller re-reads the key afresh in this scope (ADR-011 §8).
            dbContext.ChangeTracker.Clear();
            throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                "Şirketin numara sayacı ya da taslağı başka bir yazmayla değişti; hiçbir şey kaydedilmedi.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 } sql
                                                   && sql.Message.Contains(SalesDbContext.ActiveLegacyLineClaimIndex, StringComparison.Ordinal))
        {
            // YOL-D259: an old order line is already on another open order (a create that lost or never had the race): a
            // business refusal, not a retryable collision. Nothing of this write stays.
            dbContext.ChangeTracker.Clear();
            throw Refused(SalesDraftStoreCodes.LegacyOrderLineTaken,
                "Bu eski sipariş satırı başka bir açık siparişe bağlı; hiçbir şey kaydedilmedi.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Only unique-key violations are recognised here (the Idempotency / Inventory / Accounting pattern):
            // the attempt key, the document number, the draft id or a line/slice id lost a race. The loser's
            // rows leave the tracker so that the same scope reads the winner's result (FindReplayAsync) afresh.
            dbContext.ChangeTracker.Clear();
            throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                "Kalıcı tekillik kuralı başka bir yazmanın lehine sonuçlandı; hiçbir şey kaydedilmedi.", exception);
        }
    }

    private void Audit(SalesDraftWriteEnvelope envelope, Guid companyId, SalesOrderDraft draft, DateTimeOffset now)
    {
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            "sales.order-draft.created.v1",
            DraftEntityType,
            draft.Id.ToString("D"),
            "Create",
            EntityVersionBefore: null,
            EntityVersionAfter: draft.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            "{}",
            DraftAudit(draft),
            "Satış sipariş taslağı oluşturuldu",
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        _ = now;
    }

    private Guid RequireResolvedCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw Refused(SalesDraftStoreCodes.CompanyContextMismatch, "Aktif şirket bağlamı olmadan satış taslağı işlenmez.");
        }

        return companyContext.CompanyId;
    }

    private void RequireCompany(Guid companyId)
    {
        if (RequireResolvedCompany() != companyId)
        {
            throw Refused(SalesDraftStoreCodes.CompanyContextMismatch, "Taslak aktif şirket bağlamının şirketine ait değil.");
        }
    }

    private static void RequireEnvelope(SalesDraftWriteEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(envelope.ActorId) || string.IsNullOrWhiteSpace(envelope.PermissionCode)
            || string.IsNullOrWhiteSpace(envelope.CorrelationId) || string.IsNullOrWhiteSpace(envelope.SourceChannel)
            || envelope.RoleCodes is null)
        {
            throw new ArgumentException("Taslak yazması aktör, izin, correlation, idempotency ve kanal bilgisi ister.", nameof(envelope));
        }

        // The key is hashed (ADR-011), but only canonical text is accepted: the hash the caller reasons
        // about must be the hash stored, and "k-1 " must never silently become "k-1".
        if (string.IsNullOrWhiteSpace(envelope.IdempotencyKey)
            || !string.Equals(envelope.IdempotencyKey, envelope.IdempotencyKey.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException("Idempotency-Key boş olamaz ve çevresinde boşluk taşıyamaz.", nameof(envelope));
        }

        if (envelope.IdempotencyKey.Length > KeyMaximumLength || envelope.ActorId.Trim().Length > ActorMaximumLength
            || envelope.CorrelationId.Trim().Length > ActorMaximumLength)
        {
            throw Refused(SalesDraftStoreCodes.ValueDoesNotFit, "Idempotency-Key, aktör ya da correlation değeri kayıt alanına sığmıyor.");
        }
    }

    private static void RequireCommand(string commandName)
    {
        if (commandName is not (SalesDraftCommands.CreateV1 or SalesDraftCommands.SubmitV1 or SalesDraftCommands.ApproveV1
            or SalesDraftCommands.RejectV1 or SalesDraftCommands.ReviseCommercialV1 or SalesDraftCommands.ReviseSubcontractTaxV1 or SalesDraftCommands.WithdrawV1
            or SalesDraftCommands.WithdrawRevisionV1
            or SalesDraftCommands.RescheduleDeliveryV1 or SalesDraftCommands.CancelV1 or SalesDraftCommands.ForceCloseV1
            or SalesDraftCommands.CloseV1 or SalesDraftCommands.ConvertToCashV1
            or SalesDraftCommands.ApproveOverDeliveryV1 or SalesDraftCommands.CloseLineV1 or SalesDraftCommands.RecordSourcePlanV1
            or SalesDraftCommands.ReviseQuantityV1 or SalesDraftCommands.ReviseHeaderV1 or SalesDraftCommands.ReviseLinesV1
            or SalesDraftCommands.RequestRemainderChangeV1 or SalesDraftCommands.ApproveRemainderChangeV1
            or SalesDraftCommands.RejectRemainderChangeV1 or SalesDraftCommands.RecordCustomerAcceptanceV1
            or SalesDraftCommands.RecordCustomerRejectionV1
            or SalesDraftCommands.ApprovePriceFloorExceptionsV1 or SalesDraftCommands.ApproveDiscountExceptionsV1
            or SalesQuoteCommands.ConvertV1))
        {
            throw new ArgumentException("Bilinmeyen Sales komut adı.", nameof(commandName));
        }
    }

    private static void RequireHash(string requestHash)
    {
        if (string.IsNullOrWhiteSpace(requestHash) || requestHash.Length != 64
            || requestHash.Any(character => !char.IsAsciiHexDigitLower(character)))
        {
            throw new ArgumentException("İstek hash'i 64 karakterlik küçük harfli sha256 olmalıdır.", nameof(requestHash));
        }
    }

    /// <summary>ADR-011 §2: the uppercase SHA-256 hex of the trimmed key; the raw key is never stored.</summary>
    internal static string IdempotencyKeyHash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())));

    /// <summary>Technical, company-scoped display text; the counter, not the text, is the identity. Not an official document number (Ö8).</summary>
    internal static string DocumentNo(DateTimeOffset now, long number) =>
        string.Create(CultureInfo.InvariantCulture, $"SO-{now.UtcDateTime.Year}-{number:D6}");

    private static OwnerReference? Reference(Guid? id, string? version) =>
        id is { } value && version is not null ? new OwnerReference(value, version) : null;

    private static RevisionHeaderSnapshot RevisionHeader(DraftRevisionHeaderRow row) =>
        new RevisionHeaderSnapshot(row.PartyId, row.CompanyAccountId, row.CurrencyId, Reference(row.DeliveryAddressId, row.DeliveryAddressVersion),
            Reference(row.ContactId, row.ContactVersion), row.SalesOwnerUserId, SalesDueTermsJson.Restore(row.DueTermsJson),
            SalesTaxJson.RestoreBuyer(row.BuyerTaxJson), row.IsSubcontractService);

    private static string DraftAudit(SalesOrderDraft draft) => JsonSerializer.Serialize(new
    {
        draft.Id,
        draft.DocumentNo,
        kind = draft.Kind.ToString(),
        state = draft.State.ToString(),
        approvalState = draft.ApprovalState.ToString(),
        revision = draft.Revision,
        draft.Header.PartyId,
        draft.Header.CompanyAccountId,
        draft.Header.CurrencyId,
        draft.Header.BusinessDate,
        // SAT-D175 (EK25): the "fason" flag is part of the create's audit record.
        subcontractService = draft.IsSubcontractService,
        money = new { draft.Money.Operation, draft.Money.ProfileId, draft.Money.ProfileVersion },
        lines = draft.Lines.Select(line => new
        {
            line.LineNo,
            line.Id,
            line.Product.ProductId,
            line.Product.ProductVersion,
            line.OrderUnit.UnitId,
            quantity = line.QuantityText,
            slices = line.RequestedDeliverySlices.Count,
            // SAT-D176: the confirmed item type. SAT-D195: the manually typed per-kg subcontract price and its unit are in the create's
            // audit (the event names who typed it and when); null on every other line (their price audit is unchanged).
            itemType = line.ItemType,
            subcontractUnitPrice = draft.IsSubcontractService ? line.Commercial.UnitPrice : null,
            subcontractPriceUnitId = draft.IsSubcontractService ? line.Commercial.PriceUnitId : null,
        }),
    }, Json);

    private static SalesDraftStoreException Refused(string code, string message, Exception? inner = null) =>
        new SalesDraftStoreException(code, message, inner);

    /// <summary>
    /// The opaque list cursor (#257): the last row's ordering key, bound to the company that read it.
    /// Malformed, another company's or another ordering's cursor is <see cref="SalesDraftStoreCodes.InvalidCursor"/>.
    /// </summary>
    internal static class ListCursor
    {
        private const string Ordering = "createdAtUtc desc, id desc";

        /// <summary>API-20: the sales request list's ordering label, so a draft cursor never pages the requests (and back).</summary>
        public const string RequestOrdering = "requests: createdAtUtc desc, id desc";

        /// <summary>API-22: the sales quote list's ordering label (a draft or request cursor never pages the quotes).</summary>
        public const string QuoteOrdering = "quotes: createdAtUtc desc, id desc";

        /// <summary>API-32: the sales invoice list's ordering label (no other list's cursor pages the invoices).</summary>
        public const string InvoiceOrdering = "invoices: createdAtUtc desc, id desc";

        /// <summary>D list finding: the customer return list's ordering label (no other list's cursor pages the returns).</summary>
        public const string CustomerReturnOrdering = "customer-returns: createdAtUtc desc, id desc";

        public static string Encode(Guid companyId, DateTimeOffset createdAtUtc, Guid id, string ordering = Ordering) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new Payload(companyId, ordering, createdAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), id), Json)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static (DateTimeOffset CreatedAtUtc, Guid Id) Decode(string cursor, Guid companyId, string ordering = Ordering)
        {
            Payload? payload;
            try
            {
                var padded = cursor.Replace('-', '+').Replace('_', '/');
                padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
                payload = JsonSerializer.Deserialize<Payload>(Encoding.UTF8.GetString(Convert.FromBase64String(padded)), Json);
            }
            catch (Exception exception) when (exception is FormatException or JsonException)
            {
                throw Refused(SalesDraftStoreCodes.InvalidCursor, "Liste imleci çözülemedi.", exception);
            }

            if (payload is null || payload.Company != companyId || !string.Equals(payload.Ordering, ordering, StringComparison.Ordinal)
                || payload.Id == Guid.Empty
                || !DateTimeOffset.TryParseExact(payload.CreatedAtUtc, "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var createdAtUtc))
            {
                throw Refused(SalesDraftStoreCodes.InvalidCursor, "Liste imleci bu şirketin ve bu sıralamanın imleci değil.");
            }

            return (createdAtUtc, payload.Id);
        }

        private sealed record Payload(Guid Company, string Ordering, string CreatedAtUtc, Guid Id);
    }
}

using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Application.Outbox;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain.Quantities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// The Logistics store of the server-resolved company (LOG-4a; the Sales SALES-P2 shape). One call is
/// one save; a stored instruction is rebuilt through the domain in recording order (lines, issue, then
/// every share as the command that recorded it, the weighing at its share position and every dispatch-note step — create, approve,
/// cancel, e-İrsaliye number — in its order), so a corrupt row is refused, not repaired, and the
/// stored version must be the one the rebuild reaches. Block toggles are not an event in this slice
/// (no owner source yet): a blocked line is restored with one block at the end, and a line that was
/// blocked and unblocked cannot be represented — LOG-5 stores the block source's events.
/// </summary>
public sealed partial class LogisticsStore(LogisticsDbContext dbContext, ICompanyContext companyContext, IAuditEventCollector auditEvents, TimeProvider timeProvider,
    IAuditTransactionWriterV1? dispatchNoteAuditWriter = null)
    : ILogisticsInstructionStore, ILogisticsAggregateLoadStoreV1, ILogisticsShipmentRiskGateStoreV1, ILogisticsDispatchNoteApprovalStoreV1
{
    private const string EntityType = "Logistics.LoadingInstruction";
    private const int ActorMaximumLength = 128;
    private const int KeyMaximumLength = 200;
    private const int MaximumPageSize = 100;
    private const int AttemptOutcomeRecorded = 1;
    private const int AttemptOutcomeRefused = 2;
    // decimal(18,3): 15 integer digits and 3 decimals; a value outside is refused before the save, never a provider exception (FİNANS #350 P3-2).
    private const decimal ColumnBound = 1_000_000_000_000_000m;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public Task<LogisticsStoreResult> StoreInstructionAsync(LogisticsWriteEnvelope envelope, string requestHash, DateOnly effectiveOn,
        Func<LoadingInstruction> build, CancellationToken cancellationToken = default,
        IReadOnlyList<LogisticsOrderLineAggregateLimit>? aggregateLimits = null) =>
        StoreInstructionCoreAsync(envelope, requestHash, effectiveOn, build, cancellationToken, aggregateLimits, null);

    private async Task<LogisticsStoreResult> StoreInstructionCoreAsync(LogisticsWriteEnvelope envelope, string requestHash, DateOnly effectiveOn,
        Func<LoadingInstruction> build, CancellationToken cancellationToken,
        IReadOnlyList<LogisticsOrderLineAggregateLimit>? aggregateLimits, IReadOnlyDictionary<Guid, LogisticsSubcontractSourceV1>? sources)
    {
        ArgumentNullException.ThrowIfNull(build);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await FindAttemptAsync(LogisticsCommands.CreateV1, keyHash, cancellationToken);
        if (attempt is not null)
        {
            RequireSameContent(attempt, actorId, requestHash);
            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.InstructionId is not { } recordedId)
            {
                throw Refused(LogisticsStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindInstructionAsync(recordedId, cancellationToken) ?? throw new InvalidOperationException("Kayıtlı denemenin talimatı bulunamadı.");
            return new LogisticsStoreResult(stored, LogisticsWriteOutcome.Replayed, attempt.CorrelationId);
        }

        var instruction = build() ?? throw new ArgumentException("Talimat kurulmadı.", nameof(build));
        if (instruction.CompanyId != companyId)
        {
            throw Refused(LogisticsStoreCodes.CompanyContextMismatch, "Talimat aktif şirket bağlamının şirketine ait değil.");
        }

        if (instruction.Status != LoadingInstructionStatus.Draft || instruction.Lines.Count == 0 || instruction.Shares.Count > 0)
        {
            throw new ArgumentException("Yeni talimat satırlı bir taslaktır; payı olamaz.", nameof(build));
        }

        if (instruction.IsContractProcessingDelivery != (sources is not null)
            || sources is not null && (sources.Count != instruction.Lines.Count || instruction.Lines.Any(line => !sources.ContainsKey(line.Id))))
            throw new InvalidOperationException("Fason talimatın her satırı gerçek owner kaynağıyla birlikte kaydedilir.");

        if (await dbContext.Instructions.AsNoTracking().AnyAsync(row => row.Id == instruction.Id, cancellationToken))
        {
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Bu talimat kimliği şirketin başka bir talimatında kullanılıyor.");
        }

        var limits = aggregateLimits ?? [];
        await using IDbContextTransaction? aggregateTransaction = limits.Count > 0 && dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            await RequireAggregateLimitsAsync(companyId, instruction, limits, cancellationToken);
        }
        catch (Exception exception) when (IsDeadlockVictim(exception))
        {
            throw LostAggregateRead(exception);
        }

        var now = timeProvider.GetUtcNow();
        dbContext.Instructions.Add(new LoadingInstructionRow
        {
            Id = instruction.Id,
            CompanyId = companyId,
            CustomerPartyId = instruction.CustomerPartyId,
            CompanyAccountId = instruction.CompanyAccountId,
            Status = (int)instruction.Status,
            ShipmentKind = (int)instruction.ShipmentKind,
            Version = instruction.Version,
            EffectiveOn = effectiveOn,
            CreatedAtUtc = instruction.CreatedAtUtc,
            UpdatedAtUtc = instruction.UpdatedAtUtc,
            CreatedBy = actorId,
            CorrelationId = envelope.CorrelationId.Trim(),
        });
        var lineNo = 0;
        foreach (var line in instruction.Lines)
        {
            dbContext.Lines.Add(new LoadingInstructionLineRow
            {
                CompanyId = companyId,
                InstructionId = instruction.Id,
                LineNo = ++lineNo,
                LineId = line.Id,
                SourceOrderId = line.Source.OrderId,
                SourceOrderLineId = line.Source.LineId,
                SourceOrderRevision = line.Source.Revision,
                ProductId = line.ProductId,
                UnitId = line.UnitId,
                UnitIsKilogram = line.InstructedQuantity.Unit == QuantityUnit.Kilogram,
                AllocationId = line.AllocationId,
                SalesShipmentRequestId = line.RequestLink.SalesShipmentRequestId,
                IsIndependentShipment = line.RequestLink.IsIndependentShipment,
                SubcontractSourceJson = sources is not null ? JsonSerializer.Serialize(sources[line.Id], Json) : null,
                Instructed = RequireFits(line.InstructedQuantity.Value),
                Loaded = 0m,
                Shipped = 0m,
                Delivered = 0m,
                IsBlocked = line.IsBlocked,
            });
        }

        dbContext.Attempts.Add(Attempt(companyId, LogisticsCommands.CreateV1, keyHash, requestHash, actorId, envelope, instruction.Id, now));
        Audit(envelope, companyId, instruction.Id, "logistics.loading-instruction.created.v1", "Create", null, instruction.Version,
            "{}", Snapshot(instruction, limits), "Yükleme talimatı açıldı");
        await SaveAsync(cancellationToken);
        if (aggregateTransaction is not null)
        {
            await aggregateTransaction.CommitAsync(cancellationToken);
        }
        return new LogisticsStoreResult(new StoredLoadingInstruction(instruction, effectiveOn), LogisticsWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    private async Task RequireAggregateLimitsAsync(Guid companyId, LoadingInstruction instruction,
        IReadOnlyList<LogisticsOrderLineAggregateLimit> limits, CancellationToken cancellationToken)
    {
        if (limits.Count == 0)
        {
            return;
        }

        if (limits.Select(limit => limit.InstructionLineId).Distinct().Count() != limits.Count)
        {
            throw new ArgumentException("Aynı talimat satırı için iki aggregate limit verilemez.", nameof(limits));
        }

        foreach (var group in limits.GroupBy(limit => new { limit.CompanyId, limit.OrderId, limit.OrderLineId, limit.UnitId }))
        {
            var snapshots = group.Select(limit => new
            {
                limit.SalesOrderVersion, limit.MaximumAggregateQuantity, limit.MaximumAggregateQuantityText,
                limit.SourceOwner, limit.SourceId, limit.SourceVersion, limit.EffectiveOn,
            }).Distinct().ToArray();
            if (group.Key.CompanyId != companyId || snapshots.Length != 1 || snapshots[0].MaximumAggregateQuantity <= 0m
                || string.IsNullOrWhiteSpace(snapshots[0].MaximumAggregateQuantityText)
                || string.IsNullOrWhiteSpace(snapshots[0].SourceOwner) || string.IsNullOrWhiteSpace(snapshots[0].SourceId)
                || string.IsNullOrWhiteSpace(snapshots[0].SourceVersion))
            {
                throw new ArgumentException("Aggregate limit snapshot'ı eksik veya kendiyle çelişiyor.", nameof(limits));
            }

            var lineIds = group.Select(limit => limit.InstructionLineId).ToHashSet();
            var newLines = instruction.Lines.Where(line => lineIds.Contains(line.Id)).ToArray();
            if (newLines.Length != lineIds.Count || newLines.Any(line => line.Source.OrderId != group.Key.OrderId
                || line.Source.LineId != group.Key.OrderLineId || line.UnitId != group.Key.UnitId))
            {
                throw new ArgumentException("Aggregate limit talimat satırının Sales bağıyla uyuşmuyor.", nameof(limits));
            }

            var foreignUnit = await dbContext.Lines.AsNoTracking().AnyAsync(row => row.SourceOrderId == group.Key.OrderId
                && row.SourceOrderLineId == group.Key.OrderLineId && row.UnitId != group.Key.UnitId, cancellationToken);
            if (foreignUnit)
            {
                throw new InvalidOperationException("Aynı Sales satırı iki farklı Logistics biriminde aggregate edilemez.");
            }

            // Serializable + IX_LoadingInstructionLines_SourceOrderLine holds the key range while this instruction is inserted.
            // F-020: a cancelled instruction's lines no longer hold instructed quantity (a cancel is one-way, so capacity only frees).
            var current = await ActiveLinesOf(group.Key.OrderId, group.Key.OrderLineId, group.Key.UnitId)
                .SumAsync(row => (decimal?)row.Instructed, cancellationToken) ?? 0m;
            var requested = newLines.Sum(line => line.InstructedQuantity.Value);
            if (current + requested > snapshots[0].MaximumAggregateQuantity)
            {
                throw Refused(LogisticsStoreCodes.AggregateLimitExceeded,
                    "Sales satırının tüm yükleme talimatları toplamı owner-resolved maksimumu aşıyor.");
            }
        }
    }

    public async Task<LogisticsReplay?> FindReplayAsync(LogisticsWriteEnvelope envelope, string requestHash, string commandName,
        CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(commandName);
        RequireResolvedCompany();
        var attempt = await FindAttemptAsync(commandName, IdempotencyKeyHash(envelope.IdempotencyKey), cancellationToken);
        await DispatchApprovalFenceAsync(cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        RequireSameContent(attempt, envelope.ActorId.Trim(), requestHash);
        if (attempt.Outcome == AttemptOutcomeRecorded && attempt.InstructionId is { } instructionId)
        {
            var stored = await FindInstructionAsync(instructionId, cancellationToken) ?? throw new InvalidOperationException("Kayıtlı denemenin talimatı bulunamadı.");
            return new LogisticsReplay(stored, null, attempt.CorrelationId);
        }

        var refusal = attempt.RefusalJson is null ? null : JsonSerializer.Deserialize<LogisticsTerminalRefusal>(attempt.RefusalJson, Json);
        if (refusal is null || refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null
            || !LogisticsPhysicalStockRefusalDetailV1.IsValid(refusal.Status, refusal.Code, refusal.Detail))
        {
            throw new InvalidOperationException("Kayıtlı terminal ret okunamadı.");
        }

        return new LogisticsReplay(null, refusal, attempt.CorrelationId);
    }

    public async Task RecordRefusalAsync(LogisticsWriteEnvelope envelope, string requestHash, string commandName, LogisticsTerminalRefusal refusal,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(commandName);
        var companyId = RequireResolvedCompany();
        if (refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null
            || !LogisticsPhysicalStockRefusalDetailV1.IsValid(refusal.Status, refusal.Code, refusal.Detail)
            || refusal.Errors.Any(error => error is null || string.IsNullOrWhiteSpace(error.Field) || string.IsNullOrWhiteSpace(error.Code)))
        {
            throw new ArgumentException("Terminal ret bir durum, bir kod ve tam alan hataları taşır.", nameof(refusal));
        }

        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        if (await FindAttemptAsync(commandName, keyHash, cancellationToken) is not null)
        {
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Bu anahtar zaten bir deneme taşıyor; tekrar onu alır.");
        }

        var row = Attempt(companyId, commandName, keyHash, requestHash, envelope.ActorId.Trim(), envelope, null, timeProvider.GetUtcNow());
        row.Outcome = AttemptOutcomeRefused;
        row.RefusalJson = JsonSerializer.Serialize(refusal, Json);
        dbContext.Attempts.Add(row);
        await SaveAsync(cancellationToken);
    }

    public async Task<LogisticsStoreResult?> MutateInstructionAsync(LogisticsWriteEnvelope envelope, string requestHash, string commandName,
        Guid instructionId, Action<LoadingInstruction, DateTimeOffset> mutate, LogisticsMutationAudit audit,
        CancellationToken cancellationToken = default) =>
        await MutateInstructionCoreAsync(envelope, requestHash, commandName, instructionId, mutate, audit, null, null, cancellationToken);

    public async Task<LogisticsStoreResult?> MutateInstructionWithShipmentRiskGateAsync(LogisticsWriteEnvelope envelope, string requestHash,
        string commandName, Guid instructionId, Action<LoadingInstruction, DateTimeOffset> mutate, LogisticsMutationAudit audit,
        LogisticsShipmentRiskGateFactsV1 gate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gate);
        if (gate.ShipmentId == Guid.Empty || gate.SalesOrderId == Guid.Empty || gate.LoadingInstructionId != instructionId
            || gate.RiskExceptionNo is < 1 || string.IsNullOrWhiteSpace(gate.Result) || string.IsNullOrWhiteSpace(gate.ExceptionStatus)
            || string.IsNullOrWhiteSpace(gate.ContractVersion))
        {
            throw new ArgumentException("Risk kapısı olgusu bu talimatın kesin sevkini, siparişini ve sonucunu adlandırır.", nameof(gate));
        }

        return await MutateInstructionCoreAsync(envelope, requestHash, commandName, instructionId, mutate, audit, null, gate, cancellationToken);
    }

    public async Task<LogisticsStoreResult?> MutateInstructionWithAggregateLoadLimitAsync(LogisticsWriteEnvelope envelope, string requestHash,
        string commandName, Guid instructionId, Action<LoadingInstruction, DateTimeOffset> mutate, LogisticsMutationAudit audit,
        LogisticsOrderLineAggregateLoadLimit aggregateLoadLimit, CancellationToken cancellationToken = default)
    {
        // The Serializable section's reads can be chosen as the deadlock victim before SaveAsync runs; the core's
        // transaction is already disposed (rolled back) when this filter runs, so the loser gets the same refusal.
        try
        {
            return await MutateInstructionCoreAsync(envelope, requestHash, commandName, instructionId, mutate, audit, aggregateLoadLimit, null,
                cancellationToken);
        }
        catch (Exception exception) when (IsDeadlockVictim(exception))
        {
            throw LostAggregateRead(exception);
        }
    }

    private async Task<LogisticsStoreResult?> MutateInstructionCoreAsync(LogisticsWriteEnvelope envelope, string requestHash, string commandName,
        Guid instructionId, Action<LoadingInstruction, DateTimeOffset> mutate, LogisticsMutationAudit audit,
        LogisticsOrderLineAggregateLoadLimit? aggregateLoadLimit, LogisticsShipmentRiskGateFactsV1? shipmentRiskGate,
        CancellationToken cancellationToken, IReadOnlyList<LogisticsShipmentRiskGateFactsV1>? subcontractGates = null,
        int wholeShipmentCount = 0, IReadOnlyDictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?>? planExcessUses = null)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(commandName);
        if (!LogisticsCommands.IsMutation(commandName))
        {
            throw new ArgumentException("Yalnız yayımlama, pay, kantar tartımı, indirme tartısı ve irsaliye komutları bir talimatı değiştirir.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Komutun audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await FindAttemptAsync(commandName, keyHash, cancellationToken);
        await DispatchApprovalFenceAsync(cancellationToken);
        if (attempt is not null)
        {
            RequireSameContent(attempt, actorId, requestHash);
            if (attempt.Outcome != AttemptOutcomeRecorded || attempt.InstructionId is not { } recordedId)
            {
                throw Refused(LogisticsStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
            }

            var stored = await FindInstructionAsync(recordedId, cancellationToken) ?? throw new InvalidOperationException("Kayıtlı denemenin talimatı bulunamadı.");
            return new LogisticsStoreResult(stored, LogisticsWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (instructionId == Guid.Empty)
        {
            return null;
        }

        await using IDbContextTransaction? aggregateTransaction = (aggregateLoadLimit is not null || planExcessUses is not null) && dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        // The header and the lines are tracked (the header's version is this write's concurrency token); the shares are read as before.
        var row = await dbContext.Instructions.SingleOrDefaultAsync(candidate => candidate.Id == instructionId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var lineRows = await dbContext.Lines.Where(line => line.InstructionId == instructionId).OrderBy(line => line.LineNo).ToListAsync(cancellationToken);
        var shareRows = await dbContext.Shares.AsNoTracking().Where(share => share.InstructionId == instructionId).OrderBy(share => share.ShareNo)
            .ToListAsync(cancellationToken);
        var weighingRow = await dbContext.Weighings.AsNoTracking().SingleOrDefaultAsync(weighing => weighing.InstructionId == instructionId, cancellationToken);
        var correctionRows = await dbContext.WeighingCorrections.AsNoTracking().Where(correction => correction.InstructionId == instructionId)
            .OrderBy(correction => correction.Revision).ToListAsync(cancellationToken);
        var unloadRow = await dbContext.UnloadWeighings.AsNoTracking().SingleOrDefaultAsync(unload => unload.InstructionId == instructionId, cancellationToken);
        // AT-055: the dispatch notes and their lines are tracked too — a lifecycle step writes its columns and releases lines in place.
        var noteRows = await dbContext.DispatchNotes.Where(note => note.InstructionId == instructionId).OrderBy(note => note.NoteNo)
            .ToListAsync(cancellationToken);
        var noteLineRows = await dbContext.DispatchNoteLines.Where(line => line.InstructionId == instructionId)
            .ToListAsync(cancellationToken);
        await ValidatePlanExcessSnapshotAsync(lineRows, shareRows, cancellationToken);
        var instruction = Restore(row, lineRows, shareRows, weighingRow, noteRows, noteLineRows, unloadRow, correctionRows);
        if (wholeShipmentCount > 0 && (!instruction.IsContractProcessingDelivery || commandName != LogisticsSubcontractDeliveryV1.ShipCommand
                || subcontractGates is null || subcontractGates.Count == 0 || shipmentRiskGate is not null))
            throw new InvalidOperationException("Toplu sevk yalnız gerçek fason teslim komutudur.");
        if (aggregateLoadLimit is not null)
        {
            await RequireAggregateLoadLimitAsync(companyId, row.EffectiveOn, instruction, aggregateLoadLimit, cancellationToken);
        }
        var versionBefore = instruction.Version;
        await DispatchApprovalFenceAsync(cancellationToken);
        var before = MutationSnapshot(instruction, aggregateLoadLimit);
        var sharesBefore = instruction.Shares.Count;
        var weighingBefore = instruction.Weighing;
        var correctionsBefore = instruction.WeighingCorrections.ToArray();
        var unloadBefore = instruction.UnloadWeighing;
        var notesBefore = instruction.DispatchNotes.ToArray();
        var stepsBefore = instruction.DispatchSteps;
        var now = timeProvider.GetUtcNow();
        // The domain decides; a refusal leaves the tracked rows untouched (nothing below has run).
        mutate(instruction, now);
        await RequireNewShareIdentitiesAsync(companyId, instruction.Shares.Skip(sharesBefore), cancellationToken);
        await AppendPlanExcessUsesAsync(companyId, instruction, lineRows, instruction.Shares.Skip(sharesBefore).ToArray(),
            planExcessUses, actorId, envelope.CorrelationId, now, cancellationToken);
        var weighingAdded = weighingBefore is null && instruction.Weighing is not null;
        var correctionAdded = instruction.WeighingCorrections.Count == correctionsBefore.Length + 1;
        var unloadAdded = unloadBefore is null && instruction.UnloadWeighing is not null;
        var noteAdded = instruction.DispatchNotes.Count == notesBefore.Length + 1;
        var notesChanged = Enumerable.Range(0, Math.Min(notesBefore.Length, instruction.DispatchNotes.Count))
            .Where(index => !ReferenceEquals(notesBefore[index], instruction.DispatchNotes[index])).ToArray();
        var dispatchStep = noteAdded || notesChanged.Length > 0;
        // AG-081: asking for or rejecting a shipment cancellation records a decision row and changes nothing in the instruction.
        var recordOnly = commandName is LogisticsShipmentCancellationV1.RequestCommand or LogisticsShipmentCancellationV1.RejectCommand;
        var expectedSteps = recordOnly ? 0 : wholeShipmentCount > 0 ? wholeShipmentCount : 1;
        if (instruction.Version != versionBefore + expectedSteps || instruction.Id != row.Id || instruction.CompanyId != companyId
            || instruction.Shares.Count > sharesBefore + expectedSteps || instruction.Lines.Count != lineRows.Count
            || wholeShipmentCount > 0 && (instruction.Shares.Count != sharesBefore + wholeShipmentCount
                || instruction.Shares.Skip(sharesBefore).Any(share => share.Kind != LoadingShareKind.Shipped)
                || instruction.WeighingCorrections.Count != correctionsBefore.Length || weighingAdded || unloadAdded || dispatchStep)
            || (weighingBefore is not null && !ReferenceEquals(weighingBefore, instruction.Weighing))
            || (instruction.WeighingCorrections.Count != correctionsBefore.Length && !correctionAdded)
            || correctionsBefore.Where((correction, index) => !ReferenceEquals(correction, instruction.WeighingCorrections[index])).Any()
            || (correctionAdded && (commandName != LogisticsCommands.CorrectWeighingV1 || instruction.Shares.Count != sharesBefore
                || weighingAdded || unloadAdded || dispatchStep))
            || (weighingAdded && instruction.Shares.Count != sharesBefore)
            || (unloadBefore is not null && !ReferenceEquals(unloadBefore, instruction.UnloadWeighing))
            || (unloadAdded && (instruction.Shares.Count != sharesBefore || weighingAdded))
            || (instruction.DispatchNotes.Count != notesBefore.Length && !noteAdded)
            || (noteAdded && notesChanged.Length > 0) || notesChanged.Length > 1
            || instruction.DispatchSteps != stepsBefore + (dispatchStep ? 1 : 0)
            || (dispatchStep && (instruction.Shares.Count != sharesBefore || weighingAdded || unloadAdded)))
        {
            throw new InvalidOperationException(
                "Bir komut tam olarak bir sürüm ilerletir ve en fazla bir pay, bir kantar tartımı, bir indirme tartısı ya da bir irsaliye adımı (taslak, onay, iptal, e-İrsaliye no) ekler.");
        }

        if (noteAdded && await DispatchNoteIdTakenAsync(instruction.DispatchNotes[^1].DispatchNoteId, instruction.Id, cancellationToken))
        {
            // #518 P2: a note id is one note in the COMPANY. Reused on another instruction it is the same terminal refusal as on this
            // one (recorded under the key), never a unique-key race answered as concurrent_change.
            dbContext.ChangeTracker.Clear();
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateDispatchNoteId, "Bu irsaliye kimliği şirketin başka bir talimatında kullanılıyor.");
        }

        var appendedCorrectionId = correctionAdded ? instruction.WeighingCorrections[^1].CorrectionId : Guid.Empty;
        if (correctionAdded && await dbContext.WeighingCorrections.AsNoTracking()
            .AnyAsync(correction => correction.CorrectionId == appendedCorrectionId, cancellationToken))
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateWeighingCorrectionId, "Bu düzeltme kimliği şirketin başka bir tartımında kayıtlı.");

        if (shipmentRiskGate is not null)
        {
            // STK-S27: the gate was read for exactly this definite shipment; any other outcome is a programming error.
            if (instruction.Shares.Count != sharesBefore + 1 || instruction.Shares[^1] is not { Kind: LoadingShareKind.Shipped } gatedShare
                || gatedShare.ShareId != shipmentRiskGate.ShipmentId
                || instruction.Lines.Single(candidate => candidate.Id == gatedShare.LineId).Source.OrderId != shipmentRiskGate.SalesOrderId)
            {
                throw new InvalidOperationException("Risk kapısı olgusu yalnız okunduğu kesin sevkle birlikte kaydedilir.");
            }

            if (shipmentRiskGate.RiskExceptionNo is { } exceptionNo
                && await dbContext.ShipmentRiskExceptionUses.AsNoTracking().AnyAsync(use => use.SalesOrderId == shipmentRiskGate.SalesOrderId
                    && use.ExceptionNo == exceptionNo, cancellationToken))
            {
                // L-4 / SAT-D285 (1): single use. The same terminal refusal under the key, never a unique-key race answer.
                dbContext.ChangeTracker.Clear();
                throw new LogisticsRuleException(LogisticsShipmentRiskGateCodesV1.ExceptionUsed, LogisticsShipmentRiskGateTextsV1.ExceptionUsed);
            }
        }

        if (subcontractGates is not null)
        {
            var added = instruction.Shares.Skip(sharesBefore).ToArray();
            if (subcontractGates.Select(gate => gate.SalesOrderId).Distinct().Count() != subcontractGates.Count
                || instruction.Lines.Where(line => added.Any(share => share.LineId == line.Id)).Select(line => line.Source.OrderId).Distinct().Count() != subcontractGates.Count)
                throw new InvalidOperationException("Her fason siparişin tek gerçek risk kararı aynı sevke aittir.");
            foreach (var gate in subcontractGates)
            {
                if (gate.LoadingInstructionId != instruction.Id || !added.Any(share => share.ShareId == gate.ShipmentId
                    && instruction.Lines.Single(line => line.Id == share.LineId).Source.OrderId == gate.SalesOrderId))
                    throw new InvalidOperationException("Risk kapısı aynı fason siparişin gerçek sevkine aittir.");
                if (gate.RiskExceptionNo is { } number && await dbContext.ShipmentRiskExceptionUses.AsNoTracking()
                    .AnyAsync(use => use.SalesOrderId == gate.SalesOrderId && use.ExceptionNo == number, cancellationToken))
                    throw new LogisticsRuleException(LogisticsShipmentRiskGateCodesV1.ExceptionUsed, LogisticsShipmentRiskGateTextsV1.ExceptionUsed);
            }
        }

        DispatchNoteDraft? changedNote = notesChanged.Length == 1 ? instruction.DispatchNotes[notesChanged[0]] : null;
        if (changedNote is { EDispatchNumber: { } eDispatchNumber } && notesBefore[notesChanged[0]].EDispatchNumber is null
            && await dbContext.DispatchNotes.AsNoTracking().AnyAsync(note => note.EDispatchNumber == eDispatchNumber
                && note.DispatchNoteId != changedNote.DispatchNoteId, cancellationToken))
        {
            // Unique per company: another instruction's note carries it (this instruction's own were refused by the aggregate).
            dbContext.ChangeTracker.Clear();
            throw new LogisticsRuleException(LogisticsRuleCodes.EDispatchNumberInUse, "Bu e-İrsaliye numarası şirketin başka bir irsaliyesinde kayıtlı.");
        }

        if (changedNote is { Status: DispatchNoteStatus.Approved, Number: null })
        {
            // The system number, in this same save: the company series moves by one under its concurrency token.
            changedNote = instruction.AssignDispatchNoteNumber(changedNote.DispatchNoteId, await NextDispatchNoteNumberAsync(companyId, now, cancellationToken));
        }

        row.Status = (int)instruction.Status;
        row.Version = instruction.Version;
        row.UpdatedAtUtc = instruction.UpdatedAtUtc;
        row.CancelledBy = instruction.CancelledBy;
        row.CancelledAtUtc = instruction.CancelledAtUtc;
        row.CancelReason = instruction.CancelReason;
        row.ClosedBy = instruction.ClosedBy;
        row.ClosedAtUtc = instruction.ClosedAtUtc;
        row.CloseReason = instruction.CloseReason;
        foreach (var lineRow in lineRows)
        {
            var line = instruction.Lines.Single(candidate => candidate.Id == lineRow.LineId);
            lineRow.Loaded = line.LoadedQuantity.Value;
            lineRow.ToleratedWeighingExcess = line.ToleratedWeighingExcessQuantity.Value;
            lineRow.Shipped = line.ShippedQuantity.Value;
            lineRow.Delivered = line.DeliveredQuantity.Value;
            lineRow.IsBlocked = line.IsBlocked;
        }

        // AG-081: a cancelled shipment is the only change an existing share takes; its quantities are never rewritten.
        foreach (var share in instruction.Shares.Take(sharesBefore).Where(share => share.Kind == LoadingShareKind.ShipmentCancelled))
        {
            var stored = shareRows.Single(candidate => candidate.ShareId == share.ShareId);
            if (stored.Kind != (int)share.Kind)
            {
                dbContext.Shares.Attach(stored);
                stored.Kind = (int)share.Kind;
                stored.CancelledSharesBefore = share.CancelledSharesBefore;
            }
        }

        foreach (var share in instruction.Shares.Skip(sharesBefore))
        {
            dbContext.Shares.Add(new LoadingShareRow
            {
                CompanyId = companyId,
                InstructionId = instruction.Id,
                ShareNo = sharesBefore + 1 + instruction.Shares.Skip(sharesBefore).TakeWhile(candidate => candidate.ShareId != share.ShareId).Count(),
                ShareId = share.ShareId,
                LineId = share.LineId,
                Kind = (int)share.Kind,
                Quantity = RequireFits(share.Quantity.Value),
                QuantityKg = share.Kilograms is { } kilograms ? RequireFits(kilograms.Value) : null,
                PieceCount = share.PieceCount,
                Measurement = share.Measurement is { } measurement ? (int)measurement : null,
                SourceShipmentId = share.SourceShipmentId,
                RecordedAtUtc = share.RecordedAtUtc,
                RecordedBy = actorId,
            });
        }

        if (weighingAdded && instruction.Weighing is { } weighing)
        {
            // AT-053: appended once; the key (company, instruction) refuses a second record in SQL Server too.
            dbContext.Weighings.Add(new VehicleWeighingRow
            {
                CompanyId = companyId,
                InstructionId = instruction.Id,
                WeighingId = weighing.WeighingId,
                Direction = (int)weighing.Direction,
                FirstWeighingKg = RequireFits(weighing.FirstWeighing.Value),
                SecondWeighingKg = RequireFits(weighing.SecondWeighing.Value),
                NetKg = RequireFits(weighing.Net.Value),
                LoadedKgAtWeighing = RequireFits(weighing.LoadedAtWeighing.Value),
                DifferenceKg = weighing.DifferenceKg < 0m ? -RequireFits(-weighing.DifferenceKg) : RequireFits(weighing.DifferenceKg),
                SharesBefore = weighing.SharesBefore,
                // The operator is this write's actor (its column width is the envelope's, measured above).
                RecordedBy = string.Equals(weighing.RecordedBy, actorId, StringComparison.Ordinal)
                    ? actorId
                    : throw new InvalidOperationException("Kantar tartımını kaydeden, bu yazmanın aktörüdür."),
                RecordedAtUtc = weighing.RecordedAtUtc,
            });
        }

        if (unloadAdded && instruction.UnloadWeighing is { } unload)
        {
            // LOJ-D17: appended once; the key (company, instruction) refuses a second unload record in SQL Server too. No stock row.
            dbContext.UnloadWeighings.Add(new UnloadWeighingRow
            {
                CompanyId = companyId,
                InstructionId = instruction.Id,
                WeighingId = unload.WeighingId,
                Direction = (int)unload.Direction,
                FirstWeighingKg = RequireFits(unload.FirstWeighing.Value),
                SecondWeighingKg = RequireFits(unload.SecondWeighing.Value),
                NetKg = RequireFits(unload.Net.Value),
                LoadedKgAtCancel = RequireFits(unload.LoadedAtCancel.Value),
                DifferenceKg = unload.DifferenceKg < 0m ? -RequireFits(-unload.DifferenceKg) : RequireFits(unload.DifferenceKg),
                RecordedBy = string.Equals(unload.RecordedBy, actorId, StringComparison.Ordinal)
                    ? actorId
                    : throw new InvalidOperationException("İndirme tartısını kaydeden, bu yazmanın aktörüdür."),
                RecordedAtUtc = unload.RecordedAtUtc,
            });
        }

        if (correctionAdded)
            AppendWeighingCorrection(companyId, instruction, instruction.WeighingCorrections[^1], actorId);

        if (noteAdded)
        {
            AddDispatchNote(companyId, instruction, instruction.DispatchNotes[^1], notesBefore.Length + 1, actorId);
        }

        if (changedNote is not null)
        {
            WriteDispatchNoteStep(noteRows.Single(candidate => candidate.DispatchNoteId == changedNote.DispatchNoteId), changedNote, noteLineRows, actorId);
        }

        if (shipmentRiskGate is not null)
        {
            AddShipmentRiskGateRows(companyId, instruction.Id, shipmentRiskGate, envelope, actorId, now);
        }
        foreach (var gate in subcontractGates ?? []) AddShipmentRiskGateRows(companyId, instruction.Id, gate, envelope, actorId, now);

        var mutationAttempt = Attempt(companyId, commandName, keyHash, requestHash, actorId, envelope, instruction.Id, now);
        if (dispatchApprovalFence is not null)
        {
            if (commandName != LogisticsCommands.ApproveDispatchNoteV1 || changedNote is not { Status: DispatchNoteStatus.Approved }
                || changedNote.ApprovedBy != actorId || changedNote.ApprovedAtUtc is not { } approvedAt || instruction.Version != versionBefore + 1)
                throw new InvalidOperationException("Dispatch approval receipt must name the just-saved transition.");
            mutationAttempt.ResultJson = JsonSerializer.Serialize(new LogisticsDispatchNoteApprovalReceiptV1(companyId, commandName,
                instruction.Id, changedNote.DispatchNoteId, versionBefore, instruction.Version, actorId, approvedAt,
                envelope.CorrelationId.Trim(), requestHash), Json);
        }
        dbContext.Attempts.Add(mutationAttempt);
        // LOJ-D17 (2): an unload difference is a warning written to the audit record, never a refusal.
        var reason = unloadAdded && instruction.UnloadWeighing is { DifferenceWarning: true } && !string.IsNullOrWhiteSpace(audit.WarningReason)
            ? audit.WarningReason
            : audit.Reason;
        Audit(envelope, companyId, instruction.Id, audit.EventType, audit.Operation, versionBefore, instruction.Version, before,
            WithPlanExcessUses(WithSubcontractRiskGates(WithShipmentRiskGate(MutationSnapshot(instruction, aggregateLoadLimit), shipmentRiskGate), subcontractGates)), reason);
        await SaveAsync(cancellationToken);
        if (aggregateTransaction is not null)
        {
            await aggregateTransaction.CommitAsync(cancellationToken);
        }
        var shareActors = ShareActors(shareRows);
        foreach (var share in instruction.Shares.Skip(sharesBefore)) shareActors[share.ShareId] = actorId;

        return new LogisticsStoreResult(new StoredLoadingInstruction(instruction, row.EffectiveOn, shareActors), LogisticsWriteOutcome.Recorded,
            envelope.CorrelationId.Trim());
    }

    /// <summary>
    /// AT-055: appends the draft and its lines once. Each line copies its instruction line's Sales binding, product and unit (so
    /// the Sales order read needs no rebuild); the key (company, instruction, shipment) refuses a second link in SQL Server too.
    /// </summary>
    private void AddDispatchNote(Guid companyId, LoadingInstruction instruction, DispatchNoteDraft note, int noteNo, string actorId)
    {
        dbContext.DispatchNotes.Add(new DispatchNoteRow
        {
            CompanyId = companyId,
            InstructionId = instruction.Id,
            DispatchNoteId = note.DispatchNoteId,
            NoteNo = noteNo,
            Status = (int)note.Status,
            SharesBefore = note.SharesBefore,
            CreatedStep = note.CreatedStep,
            // The preparer is this write's actor (its column width is the envelope's, measured above).
            CreatedBy = string.Equals(note.CreatedBy, actorId, StringComparison.Ordinal)
                ? actorId
                : throw new InvalidOperationException("İrsaliye taslağını hazırlayan, bu yazmanın aktörüdür."),
            CreatedAtUtc = note.CreatedAtUtc,
        });
        foreach (var line in note.Lines)
        {
            var source = instruction.Lines.Single(candidate => candidate.Id == line.InstructionLineId);
            dbContext.DispatchNoteLines.Add(new DispatchNoteLineRow
            {
                CompanyId = companyId,
                InstructionId = instruction.Id,
                DispatchNoteId = note.DispatchNoteId,
                LineNo = line.LineNo,
                ShipmentId = line.ShipmentId,
                InstructionLineId = line.InstructionLineId,
                SourceOrderId = source.Source.OrderId,
                SourceOrderLineId = source.Source.LineId,
                ProductId = source.ProductId,
                UnitId = source.UnitId,
                Quantity = RequireFits(line.Quantity.Value),
                QuantityKg = line.Kilograms is { } kilograms ? RequireFits(kilograms.Value) : null,
                PieceCount = line.PieceCount,
            });
        }
    }

    /// <summary>
    /// AT-055 lifecycle: writes the one step the domain took on a stored note — its status and the group that step fills (approval
    /// with the system number, cancellation, or the e-İrsaliye number), each by this write's actor; a cancellation releases the
    /// note's lines so the filtered single-link key lets their shipments onto a new note. The write guard refuses anything else.
    /// </summary>
    private static void WriteDispatchNoteStep(DispatchNoteRow row, DispatchNoteDraft note, IReadOnlyList<DispatchNoteLineRow> lineRows, string actorId)
    {
        string Actor(string? value) => string.Equals(value, actorId, StringComparison.Ordinal)
            ? actorId
            : throw new InvalidOperationException("İrsaliye adımını yapan, bu yazmanın aktörüdür.");

        if (row.ApprovedStep is null && note.ApprovedStep is { } approvedStep)
        {
            row.ApprovedBy = Actor(note.ApprovedBy);
            row.ApprovedAtUtc = note.ApprovedAtUtc;
            row.ApprovedStep = approvedStep;
            row.SeriesCode = note.Number?.SeriesCode ?? throw new InvalidOperationException("Onaylanan irsaliyenin numarası yok.");
            row.SequenceNo = note.Number.SequenceNo;
        }

        if (row.CancelledStep is null && note.CancelledStep is { } cancelledStep)
        {
            row.CancelledBy = Actor(note.CancelledBy);
            row.CancelledAtUtc = note.CancelledAtUtc;
            row.CancelReason = note.CancelReason;
            row.CancelledStep = cancelledStep;
            foreach (var line in lineRows.Where(candidate => candidate.DispatchNoteId == note.DispatchNoteId))
            {
                line.Released = true;
            }
        }

        if (row.EDispatchNumberStep is null && note.EDispatchNumberStep is { } eDispatchStep)
        {
            row.EDispatchNumber = note.EDispatchNumber;
            row.EDispatchNumberSetBy = Actor(note.EDispatchNumberSetBy);
            row.EDispatchNumberSetAtUtc = note.EDispatchNumberSetAtUtc;
            row.EDispatchNumberStep = eDispatchStep;
        }

        row.Status = (int)note.Status;
    }

    /// <summary>
    /// The company's next system number (user decision 2026-09-30: company-based series, gap-free, concurrency-safe). The series row
    /// is read tracked and moved by one in the approval's own save; its last number is the concurrency token, so a concurrent
    /// approval that read the same number fails its UPDATE (or, for a company's first number, its INSERT on the key) and nothing
    /// of it is saved — the loser answers a retryable <c>concurrent_change</c>, never a gap or a duplicate. A stored note already
    /// at or above the next number means the series was tampered with: refused, not repaired.
    /// </summary>
    private async Task<DispatchNoteNumber> NextDispatchNoteNumberAsync(Guid companyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        const string seriesCode = DispatchNoteNumber.DefaultSeriesCode;
        var series = await dbContext.DispatchNoteSeries.SingleOrDefaultAsync(candidate => candidate.SeriesCode == seriesCode, cancellationToken);
        if (series is null)
        {
            series = new DispatchNoteSeriesRow { CompanyId = companyId, SeriesCode = seriesCode, LastSequenceNo = 1, CreatedAtUtc = now, UpdatedAtUtc = now };
            dbContext.DispatchNoteSeries.Add(series);
        }
        else
        {
            series.LastSequenceNo = checked(series.LastSequenceNo + 1);
            series.UpdatedAtUtc = now;
        }

        var next = series.LastSequenceNo;
        if (await dbContext.DispatchNotes.AsNoTracking().AnyAsync(note => note.SeriesCode == seriesCode && note.SequenceNo >= next, cancellationToken))
        {
            throw new InvalidOperationException("İrsaliye serisinin son numarası kayıtlı irsaliyelerin gerisinde; seri onarılmaz, reddedilir.");
        }

        return DispatchNoteNumber.Of(seriesCode, next);
    }

    private Task<bool> DispatchNoteIdTakenAsync(Guid dispatchNoteId, Guid instructionId, CancellationToken cancellationToken) =>
        dbContext.DispatchNotes.AsNoTracking().AnyAsync(note => note.DispatchNoteId == dispatchNoteId && note.InstructionId != instructionId,
            cancellationToken);

    private async Task RequireAggregateLoadLimitAsync(Guid companyId, DateOnly effectiveOn, LoadingInstruction instruction,
        LogisticsOrderLineAggregateLoadLimit limit, CancellationToken cancellationToken)
    {
        var line = instruction.Lines.SingleOrDefault(candidate => candidate.Id == limit.InstructionLineId);
        if (limit.CompanyId != companyId || limit.SalesOrderVersion < 1 || limit.MaximumAggregateQuantity <= 0m
            || limit.RequestedLoadQuantity <= 0m || limit.EffectiveOn != effectiveOn
            || string.IsNullOrWhiteSpace(limit.MaximumAggregateQuantityText) || string.IsNullOrWhiteSpace(limit.RequestedLoadQuantityText)
            || string.IsNullOrWhiteSpace(limit.SourceOwner) || string.IsNullOrWhiteSpace(limit.SourceId)
            || string.IsNullOrWhiteSpace(limit.SourceVersion) || line is null || line.Source.OrderId != limit.OrderId
            || line.Source.LineId != limit.OrderLineId || line.UnitId != limit.UnitId)
        {
            throw new ArgumentException("Aggregate load limit snapshot'ı talimat satırıyla uyuşmuyor.", nameof(limit));
        }

        // Serializable + IX_LoadingInstructionLines_SourceOrderLine holds the range through this load's save.
        // F-020: loads recorded on an instruction that was cancelled afterwards no longer count against the order line.
        var loaded = await ActiveLinesOf(limit.OrderId, limit.OrderLineId, limit.UnitId)
            .SumAsync(row => (decimal?)row.Loaded, cancellationToken) ?? 0m;
        // SAT-D332: a weighed load may take the order line's cumulative above its maximum below the block percent; from the
        // approval percent on, the Sales over-delivery gate asks for the approval before anything is shipped (SAT-D475).
        var over = loaded + limit.RequestedLoadQuantity - limit.MaximumAggregateQuantity;
        if (over > 0m && !(limit.WeighingBlockPercent is { } percent && over * 100m < percent * limit.MaximumAggregateQuantity))
        {
            throw Refused(LogisticsStoreCodes.AggregateLimitExceeded,
                "Sales satırının tüm yükleme talimatlarındaki yüklenen toplamı güncel owner-resolved maksimumu aşıyor.");
        }
    }

    /// <summary>The context company's lines for one Sales order line and unit that sit on a non-cancelled instruction (F-020).</summary>
    // SAT-D539: a closed remainder holds only what was shipped, both as instructed and as loaded.
    private IQueryable<OrderLineHold> ActiveLinesOf(Guid orderId, Guid orderLineId, Guid unitId) =>
        from row in dbContext.Lines.AsNoTracking()
        join owner in dbContext.Instructions.AsNoTracking()
            on new { row.CompanyId, row.InstructionId } equals new { owner.CompanyId, InstructionId = owner.Id }
        where row.SourceOrderId == orderId && row.SourceOrderLineId == orderLineId && row.UnitId == unitId
            && owner.Status != (int)LoadingInstructionStatus.Cancelled
        select new OrderLineHold
        {
            Instructed = owner.ClosedAtUtc == null ? row.Instructed : row.Shipped,
            Loaded = owner.ClosedAtUtc == null ? row.Loaded : row.Shipped,
        };

    private sealed class OrderLineHold
    {
        public decimal Instructed { get; init; }
        public decimal Loaded { get; init; }
    }

    /// <summary>
    /// STK-S27: the consumed exception's single-use row (when an exception carried a stop) and the definite-shipment outbox event,
    /// added to this write's save. The payload carries no amount (SAT-D162); the exception id is reserved and null.
    /// </summary>
    private void AddShipmentRiskGateRows(Guid companyId, Guid instructionId, LogisticsShipmentRiskGateFactsV1 gate,
        LogisticsWriteEnvelope envelope, string actorId, DateTimeOffset now)
    {
        if (gate.RiskExceptionNo is { } exceptionNo)
        {
            dbContext.ShipmentRiskExceptionUses.Add(new ShipmentRiskExceptionUseRow
            {
                CompanyId = companyId,
                SalesOrderId = gate.SalesOrderId,
                ExceptionNo = exceptionNo,
                ShipmentId = gate.ShipmentId,
                InstructionId = instructionId,
                RecordedBy = actorId,
                RecordedAtUtc = now,
            });
        }

        var payload = new LogisticsDefiniteShipmentEventV1(companyId, gate.ShipmentId, gate.SalesOrderId, instructionId, gate.RiskExceptionNo,
            null);
        dbContext.OutboxMessages.Add(new LogisticsOutboxMessageRow
        {
            EventId = Guid.NewGuid(),
            CompanyId = companyId,
            EventType = LogisticsDefiniteShipmentOutboxV1.RecordedEventType,
            SchemaVersion = LogisticsDefiniteShipmentOutboxV1.Version,
            SubjectId = gate.ShipmentId,
            PayloadJson = JsonSerializer.Serialize(payload, Json),
            OccurredAtUtc = now,
            CorrelationId = envelope.CorrelationId.Trim(),
            CausationId = string.IsNullOrWhiteSpace(envelope.CausationId) ? null : envelope.CausationId.Trim(),
        });
    }

    /// <summary>STK-S27: the after-snapshot also names what the risk gate let through (result, reason, exception; no amount).</summary>
    private static string WithShipmentRiskGate(string snapshot, LogisticsShipmentRiskGateFactsV1? gate)
    {
        if (gate is null)
        {
            return snapshot;
        }

        using var document = JsonDocument.Parse(snapshot);
        return JsonSerializer.Serialize(new
        {
            snapshot = document.RootElement.Clone(),
            shipmentRiskGate = new
            {
                gate.ShipmentId, gate.SalesOrderId, gate.LoadingInstructionId, gate.Result, gate.HoldReason, gate.ExceptionStatus,
                gate.RiskExceptionNo, gate.ContractVersion,
            },
        }, Json);
    }

    private static string WithSubcontractRiskGates(string snapshot, IReadOnlyList<LogisticsShipmentRiskGateFactsV1>? gates)
    {
        if (gates is null) return snapshot;
        using var document = JsonDocument.Parse(snapshot);
        return JsonSerializer.Serialize(new { snapshot = document.RootElement.Clone(), shipmentRiskGates = gates }, Json);
    }

    private string WithPlanExcessUses(string snapshot)
    {
        var uses = dbContext.ChangeTracker.Entries<LogisticsPlanExcessUsageRow>().Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity).ToArray();
        if (uses.Length == 0) return snapshot;
        using var document = JsonDocument.Parse(snapshot);
        return JsonSerializer.Serialize(new { snapshot = document.RootElement.Clone(), actualPlanExcessUses = uses }, Json);
    }

    private static string MutationSnapshot(LoadingInstruction instruction, LogisticsOrderLineAggregateLoadLimit? limit)
    {
        if (limit is null)
        {
            return Snapshot(instruction);
        }

        using var document = JsonDocument.Parse(Snapshot(instruction));
        return JsonSerializer.Serialize(new
        {
            instruction = document.RootElement.Clone(),
            aggregateLoadLimit = new
            {
                limit.CompanyId, limit.OrderId, limit.OrderLineId, limit.UnitId, limit.SalesOrderVersion,
                limit.MaximumAggregateQuantityText, limit.RequestedLoadQuantityText, limit.SourceOwner, limit.SourceId,
                limit.SourceVersion, limit.EffectiveOn,
            },
        }, Json);
    }

    public async Task<decimal> SumShippedForOrderLineAsync(Guid orderId, Guid orderLineId, Guid unitId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        return await dbContext.Lines.AsNoTracking()
            .Where(row => row.SourceOrderId == orderId && row.SourceOrderLineId == orderLineId && row.UnitId == unitId)
            .SumAsync(row => (decimal?)row.Shipped, cancellationToken) ?? 0m;
    }

    public async Task<StoredLoadingInstruction?> FindInstructionAsync(Guid instructionId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.Instructions.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == instructionId, cancellationToken);
        return row is null ? null : (await RestoreAsync([row], cancellationToken)).Single();
    }

    public async Task<IReadOnlyList<StoredDispatchNoteReference>> ListSalesOrderDispatchNotesAsync(Guid salesOrderId, int limit,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (limit is < 1 or > MaximumPageSize + 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        if (salesOrderId == Guid.Empty)
        {
            return [];
        }

        // Company-filtered and untracked: the drafts with a line on this order, oldest first, then only this order's lines.
        var noteIds = dbContext.DispatchNoteLines.AsNoTracking().Where(line => line.SourceOrderId == salesOrderId).Select(line => line.DispatchNoteId);
        var notes = await dbContext.DispatchNotes.AsNoTracking().Where(note => noteIds.Contains(note.DispatchNoteId))
            .OrderBy(note => note.CreatedAtUtc).ThenBy(note => note.DispatchNoteId).Take(limit).ToListAsync(cancellationToken);
        if (notes.Count == 0)
        {
            return [];
        }

        var ids = notes.Select(note => note.DispatchNoteId).ToArray();
        var lines = await dbContext.DispatchNoteLines.AsNoTracking()
            .Where(line => line.SourceOrderId == salesOrderId && ids.Contains(line.DispatchNoteId)).ToListAsync(cancellationToken);
        return [.. notes.Select(note => new StoredDispatchNoteReference(note.DispatchNoteId, note.InstructionId, (DispatchNoteStatus)note.Status,
            note.CreatedAtUtc,
            [.. lines.Where(line => line.DispatchNoteId == note.DispatchNoteId).OrderBy(line => line.LineNo)
                .Select(line => new StoredDispatchNoteOrderLine(line.LineNo, line.SourceOrderLineId, line.ShipmentId, line.UnitId, line.Quantity))],
            note.SeriesCode is { } series && note.SequenceNo is { } sequence ? DispatchNoteNumber.Of(series, sequence) : null,
            note.EDispatchNumber))];
    }

    public async Task<StoredApprovedDispatchInvoiceSource?> FindApprovedDispatchInvoiceSourceAsync(Guid dispatchNoteId,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (dispatchNoteId == Guid.Empty)
        {
            return null;
        }

        // One statement keeps the approved header, current aggregate version and every active line on the same read snapshot.
        // All three sets carry the Logistics company query filter, so a foreign-company id is indistinguishable from unknown.
        var rows = await (
            from note in dbContext.DispatchNotes.AsNoTracking()
            join instruction in dbContext.Instructions.AsNoTracking()
                on new { note.CompanyId, Id = note.InstructionId } equals new { instruction.CompanyId, Id = instruction.Id }
            join line in dbContext.DispatchNoteLines.AsNoTracking()
                on new { note.CompanyId, note.InstructionId, note.DispatchNoteId }
                equals new { line.CompanyId, line.InstructionId, line.DispatchNoteId }
            join sourceCandidate in dbContext.Lines.AsNoTracking()
                on new { note.CompanyId, note.InstructionId, LineId = line.InstructionLineId }
                equals new { sourceCandidate.CompanyId, sourceCandidate.InstructionId, sourceCandidate.LineId }
                into sourceCandidates
            from sourceLine in sourceCandidates.DefaultIfEmpty()
            where note.DispatchNoteId == dispatchNoteId
                && note.Status == (int)DispatchNoteStatus.Approved
                && !line.Released
            orderby line.LineNo
            select new
            {
                note.CompanyId,
                note.DispatchNoteId,
                note.InstructionId,
                InstructionVersion = instruction.Version,
                instruction.CustomerPartyId,
                instruction.CompanyAccountId,
                note.SeriesCode,
                note.SequenceNo,
                note.EDispatchNumber,
                note.ApprovedAtUtc,
                line.LineNo,
                line.SourceOrderId,
                SourceOrderRevision = sourceLine == null ? (int?)null : sourceLine.SourceOrderRevision,
                SourceOrderMatches = sourceLine != null && sourceLine.SourceOrderId == line.SourceOrderId
                    && sourceLine.SourceOrderLineId == line.SourceOrderLineId,
                line.SourceOrderLineId,
                line.ShipmentId,
                line.ProductId,
                line.UnitId,
                line.Quantity,
            }).ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return null;
        }

        if (rows.Any(line => line.SourceOrderRevision is null || !line.SourceOrderMatches))
        {
            throw new LogisticsStoreException(LogisticsStoreCodes.InvoiceSourceInvalid,
                "İrsaliye satırının değişmez yükleme kaynağı eksik veya uyuşmuyor.");
        }

        var header = rows[0];
        return new StoredApprovedDispatchInvoiceSource(
            header.CompanyId,
            header.DispatchNoteId,
            header.InstructionId,
            header.InstructionVersion,
            header.CustomerPartyId,
            header.CompanyAccountId,
            header.SeriesCode is { } series && header.SequenceNo is { } sequence
                ? DispatchNoteNumber.Of(series, sequence)
                : null,
            header.EDispatchNumber,
            header.ApprovedAtUtc,
            [.. rows.Select(line => new StoredApprovedDispatchInvoiceSourceLine(
                line.LineNo,
                line.SourceOrderId,
                line.SourceOrderRevision!.Value,
                line.SourceOrderLineId,
                line.ShipmentId,
                line.ProductId,
                line.UnitId,
                line.Quantity))]);
    }

    public async Task<LogisticsInstructionPage> ListInstructionsAsync(int pageSize, string? cursor, LoadingInstructionStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (pageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), $"Sayfa boyutu 1–{MaximumPageSize} olmalıdır.");
        }

        var query = dbContext.Instructions.AsNoTracking();
        if (status is { } wanted)
        {
            if (!Enum.IsDefined(wanted))
            {
                throw new ArgumentOutOfRangeException(nameof(status));
            }

            var value = (int)wanted;
            query = query.Where(row => row.Status == value);
        }

        if (cursor is not null)
        {
            var (createdAtUtc, id) = ListCursor.Decode(cursor, companyId);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc || (row.CreatedAtUtc == createdAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id).Take(pageSize + 1).ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        var last = page.LastOrDefault();
        return new LogisticsInstructionPage(await RestoreAsync(page, cancellationToken),
            hasMore && last is not null ? ListCursor.Encode(companyId, last.CreatedAtUtc, last.Id) : null);
    }

    // ---- restore --------------------------------------------------------------------------------

    private async Task<IReadOnlyList<StoredLoadingInstruction>> RestoreAsync(IReadOnlyList<LoadingInstructionRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(row => row.Id).ToArray();
        var lines = await dbContext.Lines.AsNoTracking().Where(line => ids.Contains(line.InstructionId)).ToListAsync(cancellationToken);
        var shares = await dbContext.Shares.AsNoTracking().Where(share => ids.Contains(share.InstructionId)).ToListAsync(cancellationToken);
        var weighings = await dbContext.Weighings.AsNoTracking().Where(weighing => ids.Contains(weighing.InstructionId)).ToListAsync(cancellationToken);
        var corrections = await dbContext.WeighingCorrections.AsNoTracking().Where(correction => ids.Contains(correction.InstructionId)).ToListAsync(cancellationToken);
        var unloads = await dbContext.UnloadWeighings.AsNoTracking().Where(unload => ids.Contains(unload.InstructionId)).ToListAsync(cancellationToken);
        var notes = await dbContext.DispatchNotes.AsNoTracking().Where(note => ids.Contains(note.InstructionId)).ToListAsync(cancellationToken);
        var noteLines = await dbContext.DispatchNoteLines.AsNoTracking().Where(line => ids.Contains(line.InstructionId)).ToListAsync(cancellationToken);
        await ValidatePlanExcessSnapshotAsync(lines, shares, cancellationToken);
        return [.. rows.Select(row => new StoredLoadingInstruction(
            Restore(row, [.. lines.Where(line => line.InstructionId == row.Id).OrderBy(line => line.LineNo)],
                [.. shares.Where(share => share.InstructionId == row.Id).OrderBy(share => share.ShareNo)],
                weighings.SingleOrDefault(weighing => weighing.InstructionId == row.Id),
                [.. notes.Where(note => note.InstructionId == row.Id).OrderBy(note => note.NoteNo)],
                [.. noteLines.Where(line => line.InstructionId == row.Id)],
                unloads.SingleOrDefault(unload => unload.InstructionId == row.Id),
                [.. corrections.Where(correction => correction.InstructionId == row.Id).OrderBy(correction => correction.Revision)]),
            row.EffectiveOn,
            ShareActors(shares.Where(share => share.InstructionId == row.Id))))];
    }

    /// <summary>
    /// F-020 ShippedBy column: the stored actor of each share by share id, read beside the domain record (the replay never needs
    /// it). A share stored before the actor was kept has no actor and is left out; it is never back-filled or guessed.
    /// </summary>
    private static Dictionary<Guid, string> ShareActors(IEnumerable<LoadingShareRow> shareRows) =>
        shareRows.Where(share => share.RecordedBy is not null).ToDictionary(share => share.ShareId, share => share.RecordedBy!);

    /// <summary>
    /// Rebuilds the instruction through the domain in recording order; the stored version and totals must be the ones the rebuild
    /// reaches. The weighbridge record (AT-053) is replayed after the shares it was recorded after, so the domain recalculates its
    /// net, loaded snapshot and difference; the stored ones must be the same. The dispatch-note drafts (AT-055) are replayed the
    /// same way, in their order, after the weighing of the same position; the domain rebuilds each line from its shipment, and the
    /// stored lines must be the ones it reaches. The unload weighing (LOJ-D17) is replayed last, after the cancel it follows, so the
    /// domain recalculates its net, loaded-at-cancel and difference; the stored ones must be the same.
    /// </summary>
    private static LoadingInstruction Restore(LoadingInstructionRow row, IReadOnlyList<LoadingInstructionLineRow> lines, IReadOnlyList<LoadingShareRow> shares,
        VehicleWeighingRow? weighing, IReadOnlyList<DispatchNoteRow> notes, IReadOnlyList<DispatchNoteLineRow> noteLines, UnloadWeighingRow? unload,
        IReadOnlyList<VehicleWeighingCorrectionRow> corrections)
    {
        var instruction = LoadingInstruction.Create(row.Id, row.CompanyId, row.CustomerPartyId, row.CompanyAccountId, row.CreatedAtUtc,
            (LoadingInstructionShipmentKind)row.ShipmentKind);
        foreach (var line in lines)
        {
            var unit = line.UnitIsKilogram ? QuantityUnit.Kilogram : QuantityUnit.Piece;
            instruction.AddLine(instruction.Version, line.LineId, new SourceOrderLineRef(line.SourceOrderId, line.SourceOrderLineId, line.SourceOrderRevision),
                line.ProductId, line.UnitId, line.AllocationId, Quantity.Of(line.Instructed, unit), row.CreatedAtUtc,
                LoadingRequestLink.Restore(line.SalesShipmentRequestId, line.IsIndependentShipment));
            instruction.Lines[^1].RestoreApprovedPlanExcessCapacity(Quantity.Of(line.ApprovedPlanExcess, unit));
            instruction.Lines[^1].RestoreToleratedWeighingExcess(Quantity.Of(line.ToleratedWeighingExcess, unit));
        }

        // F-020: a Cancelled row was Draft or Issued when it was cancelled. A Draft cancel took exactly one step after the lines and
        // the blocks (the cancel itself); anything more means the instruction had been issued, so the rebuild issues it first and
        // cancels it last, after every share, weighing and dispatch-note step.
        var blockedCount = lines.Count(line => line.IsBlocked);
        var cancelledFromDraft = row.Status == (int)LoadingInstructionStatus.Cancelled
            && shares.Count == 0 && weighing is null && notes.Count == 0 && unload is null
            && row.Version == instruction.Version + blockedCount + 1;
        if (row.Status == (int)LoadingInstructionStatus.Issued
            || (row.Status == (int)LoadingInstructionStatus.Cancelled && !cancelledFromDraft))
        {
            instruction.Issue(instruction.Version, row.UpdatedAtUtc);
        }

        if (weighing is not null && (weighing.SharesBefore < 0 || weighing.SharesBefore > shares.Count))
        {
            throw new InvalidOperationException("Kayıtlı kantar tartımının pay sırası paylarla uyuşmuyor.");
        }

        if (corrections.Count > 0 && (weighing is null || corrections.Where((correction, index) =>
                correction.Revision != index + 2 || correction.SharesBefore < weighing.SharesBefore || correction.SharesBefore > shares.Count
                || index > 0 && correction.SharesBefore < corrections[index - 1].SharesBefore).Any()))
            throw new InvalidOperationException("Kayıtlı tartı düzeltme sırası özgün tartı ve paylarla uyuşmuyor.");

        if (notes.Where((note, index) => note.NoteNo != index + 1 || note.SharesBefore < 1 || note.SharesBefore > shares.Count
                || (index > 0 && (note.SharesBefore < notes[index - 1].SharesBefore || note.CreatedStep <= notes[index - 1].CreatedStep))).Any()
            || noteLines.Any(line => !notes.Any(note => note.DispatchNoteId == line.DispatchNoteId)))
        {
            throw new InvalidOperationException("Kayıtlı irsaliye taslaklarının sırası paylarla uyuşmuyor.");
        }

        // AT-055 lifecycle: every dispatch-note step (create, approve, cancel, e-İrsaliye number) in the order it was taken — the
        // steps are exactly 1..n. A create waits for its share position; the other steps need no share, so each follows the step
        // before it.
        var steps = DispatchNoteSteps(notes);
        var nextStep = 0;

        for (var index = 0; index <= shares.Count; index++)
        {
            if (weighing is not null && weighing.SharesBefore == index)
            {
                RestoreWeighing(instruction, weighing);
            }

            foreach (var correction in corrections.Where(correction => correction.SharesBefore == index))
                RestoreWeighingCorrection(instruction, correction);

            while (nextStep < steps.Count && (steps[nextStep].Kind != DispatchStepKind.Create || steps[nextStep].Note.SharesBefore == index))
            {
                var (_, kind, note) = steps[nextStep++];
                RestoreDispatchStep(instruction, kind, note,
                    [.. noteLines.Where(line => line.DispatchNoteId == note.DispatchNoteId).OrderBy(line => line.LineNo)]);
            }

            foreach (var cancelled in shares.Where(share => share.CancelledSharesBefore == index))
            {
                instruction.CancelShipment(instruction.Version, cancelled.ShareId, row.UpdatedAtUtc);
            }

            if (index == shares.Count)
            {
                break;
            }

            var share = shares[index];
            var line = lines.Single(candidate => candidate.LineId == share.LineId);
            var quantity = Quantity.Of(share.Quantity, line.UnitIsKilogram ? QuantityUnit.Kilogram : QuantityUnit.Piece);
            Quantity? kilograms = share.QuantityKg is { } storedKg ? Quantity.Of(storedKg, QuantityUnit.Kilogram) : null;
            if (!line.UnitIsKilogram && kilograms is null
                && share.Kind is (int)LoadingShareKind.Loaded or (int)LoadingShareKind.Shipped or (int)LoadingShareKind.ShipmentCancelled)
            {
                // AK-4 (KLN-D119): a piece line's load / shipment is rebuilt only with its physical kg. Before AK-4 the unit
                // verifier refused a piece load before any share was written, so such a row is not a command's record; it is
                // never given a guessed kg and never surfaces as a command rule refusal: the store is inconsistent.
                throw new InvalidOperationException(
                    "Kayıtlı adetli satır payının fiziksel kg'si yok; talimat kg tahmin edilerek yeniden kurulmaz.");
            }

            switch ((LoadingShareKind)share.Kind)
            {
                case LoadingShareKind.Loaded:
                    instruction.RecordLoad(instruction.Version, share.ShareId, share.LineId, quantity, (MeasurementKind)(share.Measurement ?? 0), share.RecordedAtUtc, kilograms);
                    break;
                case LoadingShareKind.Shipped:
                case LoadingShareKind.ShipmentCancelled: // AG-081: shipped first; cancelled below at its recorded position.
                    instruction.MarkShipped(instruction.Version, share.ShareId, share.LineId, quantity, share.RecordedAtUtc, kilograms, share.PieceCount);
                    break;
                case LoadingShareKind.Delivered:
                    instruction.MarkDelivered(instruction.Version, share.ShareId, share.LineId, share.SourceShipmentId ?? Guid.Empty, quantity, share.RecordedAtUtc);
                    break;
                default:
                    throw new InvalidOperationException("Kayıtlı pay türü bilinmiyor.");
            }
        }

        if (nextStep != steps.Count
            || notes.Any(note => instruction.DispatchNotes.Single(candidate => candidate.DispatchNoteId == note.DispatchNoteId).Status != (DispatchNoteStatus)note.Status)
            || noteLines.Any(line => line.Released != (notes.Single(note => note.DispatchNoteId == line.DispatchNoteId).Status == (int)DispatchNoteStatus.Cancelled)))
        {
            throw new InvalidOperationException("Kayıtlı irsaliye adımları, durumları ya da satırların serbest bırakılışı yeniden kurulanla uyuşmuyor.");
        }

        foreach (var line in lines.Where(line => line.IsBlocked))
        {
            instruction.BlockLine(instruction.Version, line.LineId, row.UpdatedAtUtc);
        }

        if (row.Status == (int)LoadingInstructionStatus.Cancelled)
        {
            if (row.CancelledBy is null || row.CancelledAtUtc is null || row.CancelReason is null)
            {
                throw new InvalidOperationException("Kayıtlı iptal edilmiş talimatın iptal bilgileri eksik.");
            }

            instruction.CancelInstruction(instruction.Version, row.CancelledBy, row.CancelReason, row.CancelledAtUtc.Value);
        }

        if (row.ClosedAtUtc is { } closedAt)
        {
            if (row.ClosedBy is null || row.CloseReason is null)
            {
                throw new InvalidOperationException("Kayıtlı kalanı kapatılmış talimatın kapatma bilgileri eksik.");
            }

            instruction.RestoreRemainderClosed(row.ClosedBy, row.CloseReason, closedAt);
        }

        if (unload is not null)
        {
            // LOJ-D17: only a cancelled instruction takes one; the domain refuses it on any other row.
            RestoreUnloadWeighing(instruction, unload);
        }

        if (instruction.Version != row.Version || instruction.Status != (LoadingInstructionStatus)row.Status
            || instruction.CancelledBy != row.CancelledBy || instruction.CancelReason != row.CancelReason
            || instruction.CancelledAtUtc != row.CancelledAtUtc)
        {
            throw new InvalidOperationException("Kayıtlı talimatın sürümü paylarından yeniden kurulan sürümle uyuşmuyor.");
        }

        foreach (var line in lines)
        {
            var rebuilt = instruction.Lines.Single(candidate => candidate.Id == line.LineId);
            if (rebuilt.LoadedQuantity.Value != line.Loaded || rebuilt.ShippedQuantity.Value != line.Shipped || rebuilt.DeliveredQuantity.Value != line.Delivered)
            {
                throw new InvalidOperationException("Kayıtlı satır toplamları paylarından yeniden kurulan toplamlarla uyuşmuyor.");
            }
        }

        return instruction;
    }

    private enum DispatchStepKind
    {
        Create = 0,
        Approve = 1,
        Cancel = 2,
        EDispatchNumber = 3,
    }

    /// <summary>The stored notes' steps in their order; a gap, a repeat or an unknown status is a corrupt record, refused.</summary>
    private static List<(int Step, DispatchStepKind Kind, DispatchNoteRow Note)> DispatchNoteSteps(IReadOnlyList<DispatchNoteRow> notes)
    {
        var steps = new List<(int Step, DispatchStepKind Kind, DispatchNoteRow Note)>();
        foreach (var note in notes)
        {
            if (!Enum.IsDefined((DispatchNoteStatus)note.Status))
            {
                throw new InvalidOperationException("Kayıtlı irsaliye durumu bilinmiyor.");
            }

            steps.Add((note.CreatedStep, DispatchStepKind.Create, note));
            if (note.ApprovedStep is { } approved)
            {
                steps.Add((approved, DispatchStepKind.Approve, note));
            }

            if (note.CancelledStep is { } cancelled)
            {
                steps.Add((cancelled, DispatchStepKind.Cancel, note));
            }

            if (note.EDispatchNumberStep is { } eDispatch)
            {
                steps.Add((eDispatch, DispatchStepKind.EDispatchNumber, note));
            }
        }

        steps.Sort((left, right) => left.Step.CompareTo(right.Step));
        if (steps.Where((step, index) => step.Step != index + 1).Any())
        {
            throw new InvalidOperationException("Kayıtlı irsaliye adımları 1'den başlayan kesintisiz bir sıra değil.");
        }

        return steps;
    }

    private static void RestoreDispatchStep(LoadingInstruction instruction, DispatchStepKind kind, DispatchNoteRow row, IReadOnlyList<DispatchNoteLineRow> lines)
    {
        DispatchNoteDraft restored;
        switch (kind)
        {
            case DispatchStepKind.Create:
                RestoreDispatchNote(instruction, row, lines);
                return;
            case DispatchStepKind.Approve:
                instruction.RestoreDispatchNoteApproval(instruction.Version, row.DispatchNoteId, row.ApprovedBy!, row.ApprovedAtUtc!.Value);
                restored = instruction.AssignDispatchNoteNumber(row.DispatchNoteId, DispatchNoteNumber.Of(row.SeriesCode!, row.SequenceNo!.Value));
                if (restored.ApprovedStep != row.ApprovedStep)
                {
                    throw new InvalidOperationException("Kayıtlı irsaliye onayının adımı yeniden kurulanla uyuşmuyor.");
                }

                return;
            case DispatchStepKind.Cancel:
                restored = instruction.CancelDispatchNote(instruction.Version, row.DispatchNoteId, row.CancelledBy!, row.CancelReason!, row.CancelledAtUtc!.Value);
                if (restored.CancelledStep != row.CancelledStep || restored.CancelReason != row.CancelReason)
                {
                    throw new InvalidOperationException("Kayıtlı irsaliye iptalinin adımı ya da gerekçesi yeniden kurulanla uyuşmuyor.");
                }

                return;
            default:
                restored = instruction.SetEDispatchNumber(instruction.Version, row.DispatchNoteId, row.EDispatchNumber!, row.EDispatchNumberSetBy!,
                    row.EDispatchNumberSetAtUtc!.Value);
                if (restored.EDispatchNumberStep != row.EDispatchNumberStep)
                {
                    throw new InvalidOperationException("Kayıtlı e-İrsaliye numarasının adımı yeniden kurulanla uyuşmuyor.");
                }

                return;
        }
    }

    private static void RestoreDispatchNote(LoadingInstruction instruction, DispatchNoteRow row, IReadOnlyList<DispatchNoteLineRow> lines)
    {
        if (lines.Count == 0)
        {
            throw new InvalidOperationException("Kayıtlı irsaliye taslağının satırları okunamadı.");
        }

        var restored = instruction.CreateDispatchNoteDraft(instruction.Version, row.DispatchNoteId, [.. lines.Select(line => line.ShipmentId)],
            row.CreatedBy, row.CreatedAtUtc);
        if (restored.Lines.Count != lines.Count || restored.SharesBefore != row.SharesBefore || restored.CreatedStep != row.CreatedStep)
        {
            throw new InvalidOperationException("Kayıtlı irsaliye taslağı yeniden kurulan taslakla uyuşmuyor.");
        }

        foreach (var line in lines)
        {
            var rebuilt = restored.Lines.SingleOrDefault(candidate => candidate.LineNo == line.LineNo);
            var source = rebuilt is null ? null : instruction.Lines.Single(candidate => candidate.Id == rebuilt.InstructionLineId);
            if (rebuilt is null || source is null || rebuilt.ShipmentId != line.ShipmentId || rebuilt.InstructionLineId != line.InstructionLineId
                || rebuilt.Quantity.Value != line.Quantity || rebuilt.Kilograms?.Value != line.QuantityKg || rebuilt.PieceCount != line.PieceCount || source.Source.OrderId != line.SourceOrderId || source.Source.LineId != line.SourceOrderLineId
                || source.ProductId != line.ProductId || source.UnitId != line.UnitId)
            {
                throw new InvalidOperationException("Kayıtlı irsaliye taslağı satırı sevkinden yeniden kurulan satırla uyuşmuyor.");
            }
        }
    }

    private static void RestoreWeighing(LoadingInstruction instruction, VehicleWeighingRow row)
    {
        var restored = instruction.RecordWeighing(instruction.Version, row.WeighingId, (WeighingDirection)row.Direction,
            Quantity.Of(row.FirstWeighingKg, QuantityUnit.Kilogram), Quantity.Of(row.SecondWeighingKg, QuantityUnit.Kilogram), row.RecordedBy,
            row.RecordedAtUtc);
        if (restored.Net.Value != row.NetKg || restored.LoadedAtWeighing.Value != row.LoadedKgAtWeighing || restored.DifferenceKg != row.DifferenceKg)
        {
            throw new InvalidOperationException("Kayıtlı kantar tartımı yeniden hesaplanan net, yüklenen ve fark ile uyuşmuyor.");
        }
    }

    private static void RestoreUnloadWeighing(LoadingInstruction instruction, UnloadWeighingRow row)
    {
        var restored = instruction.RecordUnloadWeighing(instruction.Version, row.WeighingId, (WeighingDirection)row.Direction,
            Quantity.Of(row.FirstWeighingKg, QuantityUnit.Kilogram), Quantity.Of(row.SecondWeighingKg, QuantityUnit.Kilogram), row.RecordedBy,
            row.RecordedAtUtc);
        if (restored.Net.Value != row.NetKg || restored.LoadedAtCancel.Value != row.LoadedKgAtCancel || restored.DifferenceKg != row.DifferenceKg)
        {
            throw new InvalidOperationException("Kayıtlı indirme tartısı yeniden hesaplanan net, yüklenen ve fark ile uyuşmuyor.");
        }
    }

    // ---- helpers --------------------------------------------------------------------------------

    private Task<LoadingAttemptRow?> FindAttemptAsync(string commandName, string keyHash, CancellationToken cancellationToken) =>
        dbContext.Attempts.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);

    private static void RequireSameContent(LoadingAttemptRow attempt, string actorId, string requestHash)
    {
        // ADR-011 §3: another content or another actor under the same key is one 409 that discloses nothing.
        if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal) || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw Refused(LogisticsStoreCodes.SameKeyPayloadMismatch, "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        }
    }

    private static LoadingAttemptRow Attempt(Guid companyId, string commandName, string keyHash, string requestHash, string actorId,
        LogisticsWriteEnvelope envelope, Guid? instructionId, DateTimeOffset now) => new LoadingAttemptRow()
    {
        CompanyId = companyId,
        CommandName = commandName,
        IdempotencyKeyHash = keyHash,
        RequestHash = requestHash,
        ActorId = actorId,
        Outcome = AttemptOutcomeRecorded,
        InstructionId = instructionId,
        CorrelationId = envelope.CorrelationId.Trim(),
        RecordedAtUtc = now,
    };

    private void Audit(LogisticsWriteEnvelope envelope, Guid companyId, Guid instructionId, string eventType, string operation,
        long? versionBefore, long versionAfter, string before, string after, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(companyId, eventType, EntityType, instructionId.ToString("D"), operation, versionBefore, versionAfter,
            AuditActorTypes.User, envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes, before, after, reason, ApprovalContextJson: null,
            AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId,
            envelope.CausationId, envelope.IdempotencyKey));

    private static string Snapshot(LoadingInstruction instruction) =>
        JsonSerializer.Serialize(new
        {
            status = instruction.Status.ToString(),
            shipmentKind = instruction.ShipmentKind.ToString(),
            weighingCorrections = CorrectionSnapshot(instruction),
            version = instruction.Version,
            cancelledBy = instruction.CancelledBy, cancelReason = instruction.CancelReason,
            lines = instruction.Lines.Select(line => new
            {
                lineId = line.Id, instructed = line.InstructedQuantity.Value, approvedPlanExcess = line.ApprovedPlanExcessQuantity.Value, loaded = line.LoadedQuantity.Value,
                shipped = line.ShippedQuantity.Value, delivered = line.DeliveredQuantity.Value, blocked = line.IsBlocked,
            }),
            shares = instruction.Shares.Count,
            // AT-053: the weighbridge facts in the audit trail; no tolerance verdict exists to record (OPEN-004).
            weighing = instruction.Weighing is { } weighing
                ? new
                {
                    weighingId = weighing.WeighingId, direction = weighing.Direction.ToString(), first = weighing.FirstWeighing.Value,
                    second = weighing.SecondWeighing.Value, net = weighing.Net.Value, loaded = weighing.LoadedAtWeighing.Value,
                    difference = weighing.DifferenceKg, recordedBy = weighing.RecordedBy,
                }
                : null,
            // AT-055: immutable dispatch-note lifecycle facts remain in every audit snapshot.
            dispatchNotes = instruction.DispatchNotes.Select(note => new
            {
                dispatchNoteId = note.DispatchNoteId, status = note.Status.ToString(), createdBy = note.CreatedBy,
                number = note.Number?.Text, approvedBy = note.ApprovedBy, cancelledBy = note.CancelledBy,
                cancelReason = note.CancelReason, eDispatchNumber = note.EDispatchNumber,
                lines = note.Lines.Select(line => new
                {
                    line.LineNo, line.ShipmentId, line.InstructionLineId, quantity = line.Quantity.Value,
                }),
            }),
            // LOJ-D17: the "indirme kaydı yok" mark and the unload weighing facts, its difference warning included.
            unloadRecord = instruction.UnloadRecord.ToString(),
            unloadWeighing = UnloadSnapshot(instruction),
        }, Json);

    private static object? UnloadSnapshot(LoadingInstruction instruction) =>
        instruction.UnloadWeighing is { } unload
            ? new
            {
                weighingId = unload.WeighingId, direction = unload.Direction.ToString(), first = unload.FirstWeighing.Value,
                second = unload.SecondWeighing.Value, net = unload.Net.Value, loadedAtCancel = unload.LoadedAtCancel.Value,
                difference = unload.DifferenceKg, differenceWarning = unload.DifferenceWarning, recordedBy = unload.RecordedBy,
            }
            : null;

    private static string Snapshot(LoadingInstruction instruction, IReadOnlyList<LogisticsOrderLineAggregateLimit> aggregateLimits)
    {
        if (aggregateLimits.Count == 0)
        {
            return Snapshot(instruction);
        }

        return JsonSerializer.Serialize(new
        {
            status = instruction.Status.ToString(),
            shipmentKind = instruction.ShipmentKind.ToString(),
            weighingCorrections = CorrectionSnapshot(instruction),
            version = instruction.Version,
            cancelledBy = instruction.CancelledBy, cancelReason = instruction.CancelReason,
            lines = instruction.Lines.Select(line => new
            {
                lineId = line.Id, instructed = line.InstructedQuantity.Value, approvedPlanExcess = line.ApprovedPlanExcessQuantity.Value, loaded = line.LoadedQuantity.Value,
                shipped = line.ShippedQuantity.Value, delivered = line.DeliveredQuantity.Value, blocked = line.IsBlocked,
            }),
            shares = instruction.Shares.Count,
            aggregateLimits = aggregateLimits.Select(limit => new
            {
                instructionLineId = limit.InstructionLineId, companyId = limit.CompanyId, orderId = limit.OrderId,
                orderLineId = limit.OrderLineId, unitId = limit.UnitId, salesOrderVersion = limit.SalesOrderVersion,
                maximumAggregateQuantity = limit.MaximumAggregateQuantityText, sourceOwner = limit.SourceOwner,
                sourceId = limit.SourceId, sourceVersion = limit.SourceVersion, effectiveOn = limit.EffectiveOn,
            }),
            // AT-053: the weighbridge facts in the audit trail; no tolerance verdict exists to record (OPEN-004).
            weighing = instruction.Weighing is { } weighing
                ? new
                {
                    weighingId = weighing.WeighingId, direction = weighing.Direction.ToString(), first = weighing.FirstWeighing.Value,
                    second = weighing.SecondWeighing.Value, net = weighing.Net.Value, loaded = weighing.LoadedAtWeighing.Value,
                    difference = weighing.DifferenceKg, recordedBy = weighing.RecordedBy,
                }
                : null,
            dispatchNotes = instruction.DispatchNotes.Select(note => new
            {
                dispatchNoteId = note.DispatchNoteId, status = note.Status.ToString(), createdBy = note.CreatedBy,
                number = note.Number?.Text, approvedBy = note.ApprovedBy, cancelledBy = note.CancelledBy,
                cancelReason = note.CancelReason, eDispatchNumber = note.EDispatchNumber,
                lines = note.Lines.Select(line => new
                {
                    line.LineNo, line.ShipmentId, line.InstructionLineId, quantity = line.Quantity.Value,
                }),
            }),
            // LOJ-D17: the "indirme kaydı yok" mark and the unload weighing facts, its difference warning included.
            unloadRecord = instruction.UnloadRecord.ToString(),
            unloadWeighing = UnloadSnapshot(instruction),
        }, Json);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await FlushDispatchApprovalAuditAsync(cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await DispatchApprovalFenceAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Talimat başka bir yazmayla değişti; hiçbir şey kaydedilmedi.", exception);
        }
        catch (Exception exception) when (ContainsSqlException(exception, 1205))
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Aggregate yazma yarışı kaybedildi; hiçbir şey kaydedilmedi.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 } sql
            && sql.Message.Contains("'UX_LoadingShares_CompanyId_ShareId'", StringComparison.Ordinal))
        {
            // LOJ-D21: the losing transaction writes no share/attempt/audit/outbox. The existing service records
            // DuplicateShareId as its terminal refusal after this transaction has unwound.
            dbContext.ChangeTracker.Clear();
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateShareId, "Bu hareket payı kimliği aynı şirkette zaten kayıtlı.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Only unique-key violations are recognised here (the Idempotency / Inventory / Sales pattern): the attempt key,
            // the instruction id or a line / share id lost a race; the loser re-reads the winner's result afresh.
            dbContext.ChangeTracker.Clear();
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Kalıcı tekillik kuralı başka bir yazmanın lehine sonuçlandı; hiçbir şey kaydedilmedi.", exception);
        }
    }

    /// <summary>
    /// SQL 1205 raised by a read inside a Serializable aggregate section (SaveAsync maps its own 1205 and is left out);
    /// SQL Server has already rolled the victim's transaction back.
    /// </summary>
    private static bool IsDeadlockVictim(Exception exception) =>
        exception is not LogisticsStoreException && ContainsSqlException(exception, 1205);

    private LogisticsStoreException LostAggregateRead(Exception exception)
    {
        dbContext.ChangeTracker.Clear();
        return Refused(LogisticsStoreCodes.ConcurrentChange, "Aggregate okuma yarışı kaybedildi; hiçbir şey kaydedilmedi.", exception);
    }

    internal static bool ContainsSqlException(Exception exception, int number)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException && sqlException.Number == number)
            {
                return true;
            }
        }

        return false;
    }

    private Guid RequireResolvedCompany() =>
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
            ? companyContext.CompanyId
            : throw Refused(LogisticsStoreCodes.CompanyContextMismatch, "Aktif şirket bağlamı olmadan yükleme talimatı işlenmez.");

    private static void RequireEnvelope(LogisticsWriteEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(envelope.ActorId) || string.IsNullOrWhiteSpace(envelope.PermissionCode) || string.IsNullOrWhiteSpace(envelope.CorrelationId)
            || string.IsNullOrWhiteSpace(envelope.SourceChannel) || envelope.RoleCodes is null)
        {
            throw new ArgumentException("Talimat yazması aktör, izin, correlation, idempotency ve kanal bilgisi ister.", nameof(envelope));
        }

        if (string.IsNullOrWhiteSpace(envelope.IdempotencyKey) || !string.Equals(envelope.IdempotencyKey, envelope.IdempotencyKey.Trim(), StringComparison.Ordinal)
            || envelope.IdempotencyKey.Length > KeyMaximumLength)
        {
            throw new ArgumentException("Idempotency-Key kanonik ve en fazla 200 karakter olmalıdır.", nameof(envelope));
        }

        if (envelope.ActorId.Trim().Length > ActorMaximumLength || envelope.CorrelationId.Trim().Length > 128)
        {
            throw new LogisticsStoreException(LogisticsStoreCodes.ValueDoesNotFit, "Aktör veya correlation kimliği sütununa sığmıyor.");
        }
    }

    private static void RequireHash(string requestHash)
    {
        if (string.IsNullOrWhiteSpace(requestHash) || requestHash.Length != 64 || !requestHash.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("İstek özeti 64 onaltılık karakter olmalıdır.", nameof(requestHash));
        }
    }

    private static void RequireCommand(string commandName)
    {
        if (!LogisticsCommands.IsKnown(commandName))
        {
            throw new ArgumentException("Bilinmeyen komut adı.", nameof(commandName));
        }
    }

    /// <summary>ADR-011 §2: the attempt identity is the uppercase SHA-256 of the trimmed key; the raw key is never stored.</summary>
    public static string IdempotencyKeyHash(string idempotencyKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey.Trim())));

    private static LogisticsStoreException Refused(string code, string message, Exception? inner = null) => new LogisticsStoreException(code, message, inner);

    private static decimal RequireFits(decimal value) =>
        value < ColumnBound && Quantity.SignificantDecimals(value) <= Quantity.KilogramScale
            ? value
            : throw Refused(LogisticsStoreCodes.ValueDoesNotFit, "Miktar decimal(18,3) sütununa sığmıyor; hiçbir şey kaydedilmedi.");

    /// <summary>The opaque, company-bound list cursor (the Sales shape): base64url of company | createdAtUtc ticks | id.</summary>
    internal static class ListCursor
    {
        public static string Encode(Guid companyId, DateTimeOffset createdAtUtc, Guid id)
        {
            var bytes = new byte[16 + 8 + 16];
            companyId.TryWriteBytes(bytes.AsSpan(0, 16));
            BitConverter.TryWriteBytes(bytes.AsSpan(16, 8), createdAtUtc.UtcTicks);
            id.TryWriteBytes(bytes.AsSpan(24, 16));
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static (DateTimeOffset CreatedAtUtc, Guid Id) Decode(string cursor, Guid companyId)
        {
            byte[] bytes;
            try
            {
                var padded = cursor.Replace('-', '+').Replace('_', '/');
                bytes = Convert.FromBase64String(padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '='));
            }
            catch (FormatException exception)
            {
                throw Refused(LogisticsStoreCodes.InvalidCursor, "Liste imleci çözülemedi.", exception);
            }

            if (bytes.Length != 40 || new Guid(bytes.AsSpan(0, 16)) != companyId)
            {
                throw Refused(LogisticsStoreCodes.InvalidCursor, "Liste imleci bu şirketin değil ya da bozuk.");
            }

            return (new DateTimeOffset(BitConverter.ToInt64(bytes, 16), TimeSpan.Zero), new Guid(bytes.AsSpan(24, 16)));
        }
    }
}

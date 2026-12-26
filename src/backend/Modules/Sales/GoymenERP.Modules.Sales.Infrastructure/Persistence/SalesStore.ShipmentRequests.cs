using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// AG-109 (DEC-SAL-003, K-04): the shipment request half of the Sales store. One save writes the line ledger (requested total +
/// version), the appended revisions, the attempt and the audit event. The ledger <c>Version</c> is the optimistic token: two
/// concurrent requests of the same line both read version v, only one commits (a racing first request loses at the ledger's primary
/// key). Nothing of Inventory or Logistics is written: a request never moves stock. Also the Sales-owned read port planning consumes.
/// </summary>
public sealed partial class SalesStore : ISalesShipmentRequestStore, ISalesShipmentRequestReadPortV1
{
    private const string ShipmentRequestEntityType = "Sales.ShipmentRequestLedger";

    public async Task<SalesShipmentRequestReplay?> FindShipmentRequestReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireShipmentRequestCommand(commandName);
        RequireResolvedCompany();
        var attempt = await FindShipmentRequestAttemptAsync(commandName, IdempotencyKeyHash(envelope.IdempotencyKey), cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        RequireSameShipmentRequest(attempt, envelope.ActorId.Trim(), requestHash);
        return await ReadShipmentRequestReplayAsync(attempt, cancellationToken);
    }

    public async Task<SalesShipmentRequestStoreResult> ChangeShipmentRequestsAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid orderId, Guid orderLineId, Guid unitId, Action<SalesShipmentRequestLedger, DateTimeOffset> mutate,
        SalesDraftStateAudit audit, SalesOrderVersionFence orderFence, CancellationToken cancellationToken = default,
        SalesDeterminationFence? determinationFence = null, SalesShippedFence? shippedFence = null)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(orderFence);
        if (orderFence.OrderId != orderId)
        {
            throw new ArgumentException("Sipariş çiti talebin siparişini adlandırır.", nameof(orderFence));
        }

        RequireContractAudit(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireShipmentRequestCommand(commandName);
        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await FindShipmentRequestAttemptAsync(commandName, keyHash, cancellationToken);
        if (attempt is not null)
        {
            RequireSameShipmentRequest(attempt, actorId, requestHash);
            var replay = await ReadShipmentRequestReplayAsync(attempt, cancellationToken);
            return replay.Ledger is null
                ? throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.")
                : new SalesShipmentRequestStoreResult(replay.Ledger, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
        }

        if (determinationFence is not null && determinationFence.OrderLineId != orderLineId)
        {
            throw new ArgumentException("Belirleme çiti talebin satırını adlandırır.", nameof(determinationFence));
        }

        // S16: the line lock first, then every read the decision depends on, in this transaction.
        await using var lineLock = await BeginLineLockedAsync([orderLineId], cancellationToken);
        if (determinationFence is not null)
        {
            await RequireDeterminationAsync(determinationFence, cancellationToken);
        }

        if (shippedFence is not null && await shippedFence.ReadAgainAsync(cancellationToken) != shippedFence.Expected)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                "Satırın sevk toplamı talebin okunmasından sonra değişti; hiçbir şey kaydedilmedi.");
        }

        var now = timeProvider.GetUtcNow();
        var row = await dbContext.ShipmentRequestLedgers.SingleOrDefaultAsync(candidate => candidate.OrderLineId == orderLineId,
            cancellationToken);
        var ledger = row is null
            ? SalesShipmentRequestLedger.Empty(companyId, orderId, orderLineId, unitId, now)
            : await RestoreShipmentRequestsAsync(row, cancellationToken);
        if (ledger.OrderId != orderId)
        {
            throw Refused(SalesDraftStoreCodes.CompanyContextMismatch, "Satır başka bir siparişin defterine ait.");
        }

        var before = row is null ? "{}" : ShipmentRequestAuditState(ledger, []);
        var versionBefore = ledger.Version;
        var countBefore = ledger.Revisions.Count;
        mutate(ledger, now);
        var appended = ledger.PendingRevisions;
        if (appended.Count != 1 || ledger.Version != versionBefore + 1 || ledger.CompanyId != companyId
            || !string.Equals(appended[0].RecordedBy, actorId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Sevk talebi değişikliği tam olarak bir sürüm ekler ve bir sürüm ilerletir.");
        }

        // R11 (finding 2) / R12 (4): the order joins the save only AFTER the domain accepted the change — a refused command (409
        // version conflict, 422 above the line) leaves the order row untouched, so its terminal refusal record never writes it.
        await FenceOrderAsync(orderFence, cancellationToken);

        if (row is null)
        {
            dbContext.ShipmentRequestLedgers.Add(new ShipmentRequestLedgerRow
            {
                CompanyId = companyId,
                OrderLineId = orderLineId,
                OrderId = orderId,
                UnitId = unitId,
                RequestedQuantity = ledger.RequestedQuantity,
                CreatedAtUtc = ledger.CreatedAtUtc,
                Version = ledger.Version,
                UpdatedAtUtc = ledger.UpdatedAtUtc,
                CorrelationId = envelope.CorrelationId.Trim(),
            });
        }
        else
        {
            row.RequestedQuantity = ledger.RequestedQuantity;
            row.UpdatedAtUtc = ledger.UpdatedAtUtc;
            row.Version = ledger.Version;
        }

        var revision = appended[0];
        dbContext.ShipmentRequestRevisions.Add(new ShipmentRequestRevisionRow
        {
            CompanyId = companyId,
            RequestId = revision.RequestId,
            Revision = revision.Revision,
            Sequence = countBefore + 1,
            OrderId = orderId,
            OrderLineId = orderLineId,
            Quantity = revision.Quantity,
            Delta = revision.Delta,
            RequestedDate = revision.RequestedDate,
            DeliveryAddress = revision.DeliveryAddress,
            Change = (int)revision.Change,
            RecordedBy = revision.RecordedBy,
            RecordedAtUtc = revision.RecordedAtUtc,
            Reason = revision.Reason,
            CorrelationId = envelope.CorrelationId.Trim(),
            ShippedBefore = revision.ShippedBefore,
        });
        dbContext.ShipmentRequestAttempts.Add(NewShipmentRequestAttempt(companyId, commandName, keyHash, requestHash, actorId,
            AttemptOutcomeRecorded, orderLineId, null, envelope.CorrelationId, now));
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            ShipmentRequestEntityType,
            orderLineId.ToString("D"),
            audit.Operation,
            EntityVersionBefore: row is null ? null : versionBefore,
            EntityVersionAfter: ledger.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            ShipmentRequestAuditState(ledger, appended),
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
        if (lineLock is not null)
        {
            await lineLock.CommitAsync(cancellationToken);
        }

        return new SalesShipmentRequestStoreResult(ledger, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    public async Task RecordShipmentRequestRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid orderLineId, SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(refusal);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireShipmentRequestCommand(commandName);
        var companyId = RequireResolvedCompany();
        if (refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null || orderLineId == Guid.Empty)
        {
            throw new ArgumentException("Terminal ret bir durum, bir kod, alan hataları ve satır ister.", nameof(refusal));
        }

        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        if (await FindShipmentRequestAttemptAsync(commandName, keyHash, cancellationToken) is not null)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar zaten bir deneme taşıyor; tekrar onu alır.");
        }

        dbContext.ShipmentRequestAttempts.Add(NewShipmentRequestAttempt(companyId, commandName, keyHash, requestHash,
            envelope.ActorId.Trim(), AttemptOutcomeRefused, orderLineId, JsonSerializer.Serialize(refusal, Json), envelope.CorrelationId,
            timeProvider.GetUtcNow()));
        await SaveAsync(cancellationToken);
    }

    public async Task<SalesShipmentRequestLedger?> FindShipmentRequestsAsync(Guid orderLineId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.ShipmentRequestLedgers.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.OrderLineId == orderLineId, cancellationToken);
        return row is null ? null : await RestoreShipmentRequestsAsync(row, cancellationToken);
    }

    public async Task<IReadOnlyList<SalesShipmentRequestLedger>> ListOrderShipmentRequestsAsync(Guid orderId,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var rows = await dbContext.ShipmentRequestLedgers.AsNoTracking().Where(candidate => candidate.OrderId == orderId)
            .OrderBy(candidate => candidate.CreatedAtUtc).ThenBy(candidate => candidate.OrderLineId).ToListAsync(cancellationToken);
        var result = new List<SalesShipmentRequestLedger>(rows.Count);
        foreach (var row in rows)
        {
            result.Add(await RestoreShipmentRequestsAsync(row, cancellationToken));
        }

        return result;
    }

    /// <summary>AG-109 read port: the last revision of every request of the order with a positive quantity (no authority, creates nothing).</summary>
    public async Task<IReadOnlyList<SalesShipmentRequestPortItemV1>> ReadOrderShipmentRequestsAsync(Guid orderId,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        var items = new List<SalesShipmentRequestPortItemV1>();
        foreach (var ledger in await ListOrderShipmentRequestsAsync(orderId, cancellationToken))
        {
            foreach (var request in ledger.Requests.Where(item => item.Quantity > 0m))
            {
                var first = ledger.Revisions.First(item => item.RequestId == request.RequestId);
                items.Add(new SalesShipmentRequestPortItemV1(companyId, ledger.OrderId, ledger.OrderLineId, request.RequestId,
                    request.Revision, ledger.UnitId, request.Quantity, request.RequestedDate, request.DeliveryAddress,
                    first.RecordedAtUtc));
            }
        }

        return items;
    }

    private async Task<SalesShipmentRequestLedger> RestoreShipmentRequestsAsync(ShipmentRequestLedgerRow row,
        CancellationToken cancellationToken)
    {
        var revisions = await dbContext.ShipmentRequestRevisions.AsNoTracking()
            .Where(candidate => candidate.OrderLineId == row.OrderLineId)
            .OrderBy(candidate => candidate.Sequence)
            .ToListAsync(cancellationToken);
        if (revisions.Select((candidate, index) => candidate.Sequence == index + 1).Any(match => !match)
            || revisions.Any(candidate => candidate.OrderId != row.OrderId))
        {
            throw new InvalidOperationException("Kayıtlı sevk talebi sırası kesintili ya da başka siparişe ait.");
        }

        return SalesShipmentRequestLedger.Restore(row.CompanyId, row.OrderId, row.OrderLineId, row.UnitId, row.RequestedQuantity,
            row.CreatedAtUtc, row.Version, row.UpdatedAtUtc,
            [.. revisions.Select(candidate => new SalesShipmentRequestRevision(candidate.RequestId, candidate.Revision,
                candidate.Quantity, candidate.Delta, candidate.RequestedDate, candidate.DeliveryAddress,
                (SalesShipmentRequestChange)candidate.Change, candidate.RecordedBy, candidate.RecordedAtUtc, candidate.Reason,
                candidate.ShippedBefore))]);
    }

    private Task<ShipmentRequestAttemptRow?> FindShipmentRequestAttemptAsync(string commandName, string keyHash,
        CancellationToken cancellationToken) =>
        dbContext.ShipmentRequestAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);

    private static ShipmentRequestAttemptRow NewShipmentRequestAttempt(Guid companyId, string commandName, string keyHash,
        string requestHash, string actorId, int outcome, Guid orderLineId, string? refusalJson, string correlationId,
        DateTimeOffset now) => new()
    {
        CompanyId = companyId,
        CommandName = commandName,
        IdempotencyKeyHash = keyHash,
        RequestHash = requestHash,
        ActorId = actorId,
        Outcome = outcome,
        OrderLineId = orderLineId,
        RefusalJson = refusalJson,
        CorrelationId = correlationId.Trim(),
        RecordedAtUtc = now,
    };

    private static void RequireShipmentRequestCommand(string commandName)
    {
        if (!SalesShipmentRequestCommands.IsShipmentRequestCommand(commandName))
        {
            throw new ArgumentException("Yalnız sevk talebi komutları bu deneme kaydını taşır.", nameof(commandName));
        }
    }

    private static void RequireSameShipmentRequest(ShipmentRequestAttemptRow attempt, string actorId, string requestHash)
    {
        if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        }
    }

    private async Task<SalesShipmentRequestReplay> ReadShipmentRequestReplayAsync(ShipmentRequestAttemptRow attempt,
        CancellationToken cancellationToken)
    {
        if (attempt.Outcome == AttemptOutcomeRecorded && attempt.RefusalJson is null)
        {
            var ledger = await FindShipmentRequestsAsync(attempt.OrderLineId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının sevk talebi defteri bulunamadı.");
            return new SalesShipmentRequestReplay(ledger, null, attempt.CorrelationId);
        }

        var refusal = attempt.RefusalJson is null ? null : JsonSerializer.Deserialize<SalesDraftTerminalRefusal>(attempt.RefusalJson, Json);
        if (attempt.Outcome != AttemptOutcomeRefused || refusal is null || refusal.Errors is null)
        {
            throw new InvalidOperationException("Sevk talebi deneme kaydı okunamadı.");
        }

        return new SalesShipmentRequestReplay(null, refusal, attempt.CorrelationId);
    }

    private static string ShipmentRequestAuditState(SalesShipmentRequestLedger ledger,
        IReadOnlyList<SalesShipmentRequestRevision> appended) => JsonSerializer.Serialize(new
    {
        ledger.OrderId,
        ledger.OrderLineId,
        ledger.UnitId,
        requested = SalesContractCommitmentJson.Text(ledger.RequestedQuantity),
        version = ledger.Version,
        appended = appended.Select(revision => new
        {
            revision.RequestId,
            revision.Revision,
            quantity = SalesContractCommitmentJson.Text(revision.Quantity),
            delta = SalesContractCommitmentJson.Text(revision.Delta),
            revision.RequestedDate,
            revision.DeliveryAddress,
            change = revision.Change.ToString(),
            revision.Reason,
        }),
    }, Json);

    /// <summary>
    /// R11 (finding 2, no schema): the order row joins this save as a concurrency condition. A version moved since the hold was read
    /// refuses at once (409 concurrent change, nothing recorded: a retry re-reads the order and its hold). Otherwise the row's
    /// <c>UpdatedAtUtc</c> is marked modified WITHOUT a new value, so the UPDATE carries the existing <c>Version</c> and
    /// <c>RowVersion</c> tokens: an order written after this read fails the save. Called only after the domain accepted the change,
    /// right before the save (R12 (4)). No order value changes; the write guard allows the column; nothing of the order's history
    /// is appended.
    /// <para>R12 correction: this does NOT make an approval that read the order before the request fail. The approval re-reads the
    /// order row tracked inside its own store call (SalesStore.cs, UpdateDraftDecisionWithFenceAsync) and adopts the RowVersion this
    /// request left; its C5 re-check is not repeated inside that transaction. A changed line is protected by HoldOf plus the
    /// business Version (a revision opening moves it); closing the approval-side window is a separate K3 candidate.</para>
    /// </summary>
    private async Task FenceOrderAsync(SalesOrderVersionFence orderFence, CancellationToken cancellationToken)
    {
        var order = await dbContext.Drafts.SingleOrDefaultAsync(candidate => candidate.Id == orderFence.OrderId, cancellationToken);
        if (order is null || order.Version != orderFence.ExpectedVersion)
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                "Sipariş, talebin okunmasından sonra değişti (revizyon açıldı ya da onaylandı); hiçbir şey kaydedilmedi.");
        }

        dbContext.Entry(order).Property(candidate => candidate.UpdatedAtUtc).IsModified = true;
    }
}

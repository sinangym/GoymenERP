using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore : IPurchasingIncomingInvoiceStoreV1
{
    /// <summary>The audit reason column holds 1000 characters; the fixed prefix leaves this much for the note.</summary>
    internal const int IncomingInvoiceAuditNoteMaximumLength = 960;

    public async Task<PurchaseIncomingInvoiceSnapshot?> FindIncomingInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var company = RequireResolvedCompany();
        var row = await dbContext.IncomingInvoiceRevisions.AsNoTracking().Where(item => item.InvoiceId == invoiceId)
            .OrderByDescending(item => item.Version).FirstOrDefaultAsync(cancellationToken);
        if (row is null) return null;
        var snapshot = ReadInvoiceSnapshot(row.SnapshotJson);
        if (snapshot.CompanyId != company || snapshot.Id != invoiceId || snapshot.Version != row.Version || (int)snapshot.Status != row.Status)
            throw new InvalidOperationException("Fatura geçmişi şirket ve sürüm kaydıyla uyuşmuyor.");
        return snapshot;
    }

    /// <summary>
    /// AK-3b (SAT-D436 TK6): the receipt shares of the invoices bound to <paramref name="orderId"/> that count toward its realization.
    /// Each invoice is read at its latest revision and restored through its own history (an inconsistent one throws); which
    /// statuses count is <see cref="PurchaseInvoiceRealizationRule"/>'s. Untracked, company-filtered, nothing written.
    /// </summary>
    public async Task<IReadOnlyList<PurchaseOrderInvoiceShare>?> ReadOrderInvoiceSharesAsync(Guid orderId,
        CancellationToken cancellationToken = default)
    {
        var company = RequireResolvedCompany();
        if (orderId == Guid.Empty) return [];
        var invoiceIds = await dbContext.InvoiceReceiptBindings.AsNoTracking().Where(row => row.OrderId == orderId)
            .Select(row => row.InvoiceId).Distinct().ToListAsync(cancellationToken);
        if (invoiceIds.Count == 0) return [];
        var revisions = await dbContext.IncomingInvoiceRevisions.AsNoTracking()
            .Where(row => invoiceIds.Contains(row.InvoiceId)
                && row.Version == dbContext.IncomingInvoiceRevisions
                    .Where(item => item.CompanyId == row.CompanyId && item.InvoiceId == row.InvoiceId).Max(item => item.Version))
            .OrderBy(row => row.InvoiceId).ToListAsync(cancellationToken);
        var shares = new List<PurchaseOrderInvoiceShare>();
        foreach (var row in revisions)
        {
            var snapshot = ReadInvoiceSnapshot(row.SnapshotJson);
            if (row.CompanyId != company || snapshot.CompanyId != company || snapshot.Id != row.InvoiceId || snapshot.Version != row.Version
                || (int)snapshot.Status != row.Status)
                throw new InvalidOperationException("Fatura geçmişi şirket ve sürüm kaydıyla uyuşmuyor.");
            snapshot = await WithWeightsAsync(snapshot, cancellationToken); // ALS-D162: the real kg follow the weight decisions.
            shares.AddRange(PurchaseOrderRealizations.SharesOf(snapshot.Restore(), orderId));
        }

        return shares;
    }

    public async Task<PurchasingIncomingInvoiceWriteResult?> FindIncomingInvoiceAttemptAsync(string command,
        PurchasingWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken = default)
    {
        RequireInvoiceTransactionOwnership();
        RequireInvoiceCommand(command); RequireEnvelope(envelope); RequireHash(requestHash);
        var company = RequireResolvedCompany(); var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var row = await dbContext.IncomingInvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(item => item.CommandName == command && item.IdempotencyKeyHash == keyHash, cancellationToken);
        if (row is null) return null;
        if (row.CompanyId != company || row.ActorId != envelope.ActorId.Trim() || row.RequestHash != requestHash)
            throw Refused(PurchasingStoreCodes.SameKeyPayloadMismatch, "Aynı işlem anahtarı farklı içerik veya aktörle kullanılamaz.");
        var snapshot = row.SnapshotJson is null ? null : ReadInvoiceSnapshot(row.SnapshotJson);
        if (command == PurchaseIncomingInvoiceCommandsV1.ApproveVariance && snapshot is not null)
            await RequireInvoiceVarianceDeciderAsync(snapshot.Restore(), envelope.ActorId.Trim(), cancellationToken, replay: true);
        return new(snapshot,
            row.RefusalJson is null ? null : JsonSerializer.Deserialize<PurchasingTerminalRefusal>(row.RefusalJson, Json)
                ?? throw new InvalidOperationException("Fatura ret kaydı okunamadı."), true, row.CorrelationId);
    }

    public Task<PurchasingIncomingInvoiceWriteResult> RecordIncomingInvoiceAsync(PurchaseIncomingInvoice invoice,
        PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default) =>
        RecordIncomingInvoiceAsync(invoice, envelope, requestHash, requireStillAuthorized, null, cancellationToken);

    public async Task<PurchasingIncomingInvoiceWriteResult> RecordIncomingInvoiceAsync(PurchaseIncomingInvoice invoice,
        PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized, string? auditNote,
        CancellationToken cancellationToken = default)
    {
        if (auditNote is not null && (string.IsNullOrWhiteSpace(auditNote) || auditNote.Length > IncomingInvoiceAuditNoteMaximumLength))
            throw new ArgumentException("Denetim notu geçersiz.", nameof(auditNote));
        ArgumentNullException.ThrowIfNull(invoice); ArgumentNullException.ThrowIfNull(requireStillAuthorized);
        RequireInvoiceTransactionOwnership();
        try
        {
            await requireStillAuthorized(cancellationToken);
            var replay = await FindIncomingInvoiceAttemptAsync(PurchaseIncomingInvoiceCommandsV1.Record, envelope, requestHash, cancellationToken);
            if (replay is not null) { await requireStillAuthorized(cancellationToken); return replay; }
            var company = RequireResolvedCompany();
            if (invoice.CompanyId != company || invoice.Version != 1 || invoice.Status != PurchaseIncomingInvoiceStatus.Recorded
                || invoice.RecordedBy != envelope.ActorId.Trim()) throw new InvalidOperationException("Fatura kayıt kapsamı uyuşmuyor.");
            var now = timeProvider.GetUtcNow();
            var snapshot = PurchaseIncomingInvoiceSnapshot.Capture(invoice); var json = JsonSerializer.Serialize(snapshot, Json);
            await using var owned = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            await requireStillAuthorized(cancellationToken);
            dbContext.IncomingInvoices.Add(new()
            {
                CompanyId = company, InvoiceId = invoice.Id, SupplierPartyId = invoice.SupplierPartyId, Ettn = invoice.Source.Ettn,
                OfficialNumber = invoice.Source.OfficialNumber, DocumentId = invoice.Source.DocumentId, DocumentVersion = invoice.Source.DocumentVersion,
                DocumentSha256 = invoice.Source.Sha256, InvoiceDate = invoice.Source.InvoiceDate, CurrencyId = invoice.CurrencyId,
                PayableAmount = invoice.Amounts.Payable,
            });
            AddInvoiceRevision(snapshot, json, now);
            AddInvoiceAttempt(company, PurchaseIncomingInvoiceCommandsV1.Record, envelope, requestHash, json, null, now);
            Audit(envelope, company, "Purchasing.IncomingInvoice", invoice.Id, "purchasing.incoming-invoice.recorded.v1", "Record",
                null, invoice.Version, "{}", json,
                auditNote is null ? "Resmî alış faturası içe aktarıldı" : "Resmî alış faturası içe aktarıldı; " + auditNote);
            await SaveAsync(cancellationToken);
            await RequireIncomingInvoiceCommitAsync(requireStillAuthorized, cancellationToken);
            await owned.CommitAsync(cancellationToken);
            return new(snapshot, null, false, envelope.CorrelationId.Trim());
        }
        catch { dbContext.ChangeTracker.Clear(); throw; }
        finally { decisionAuditWriter?.DiscardPending(); }

    }

    public async Task<PurchasingIncomingInvoiceWriteResult?> MutateIncomingInvoiceAsync(Guid invoiceId, string command,
        PurchasingWriteEnvelope envelope, string requestHash, IReadOnlyList<Guid> orderIdsToLock,
        Func<PurchaseIncomingInvoice, CancellationToken, Task> mutate, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default)
    {
        RequireInvoiceCommand(command); ArgumentNullException.ThrowIfNull(orderIdsToLock);
        RequireInvoiceTransactionOwnership();
        try
        {
            ArgumentNullException.ThrowIfNull(mutate); ArgumentNullException.ThrowIfNull(requireStillAuthorized);
            if (command == PurchaseIncomingInvoiceCommandsV1.Record) throw new ArgumentException("Kayıt komutu ayrı uygulanır.", nameof(command));
            await requireStillAuthorized(cancellationToken);
            var replay = await FindIncomingInvoiceAttemptAsync(command, envelope, requestHash, cancellationToken);
            if (replay is not null) { await requireStillAuthorized(cancellationToken); return replay; }
            var company = RequireResolvedCompany();
            await using var owned = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var nativeMatchSave = false;
            try
            {
                var lockedOrders = orderIdsToLock.Distinct().OrderBy(value => value).ToArray();
                if (lockedOrders.Contains(Guid.Empty)) throw new ArgumentException("Sipariş kimliği boş olamaz.");
                var generalLineIds = await dbContext.OrderLines.AsNoTracking()
                    .Where(line => lockedOrders.Contains(line.OrderId) && line.Kind == (int)PurchaseOrderLineKind.General)
                    .Select(line => line.LineId).ToArrayAsync(cancellationToken);
                var serviceLineIds = await dbContext.ServiceAcceptances.AsNoTracking().Where(row => lockedOrders.Contains(row.OrderId))
                    .Select(row => row.LineId).Distinct().ToArrayAsync(cancellationToken);
                var expenseIds = await dbContext.AdditionalCosts.AsNoTracking().Where(row => lockedOrders.Contains(row.OrderId))
                    .Select(row => row.CostId).ToArrayAsync(cancellationToken);
                try
                {
                    await PurchaseLineSerializationLock.Bind(dbContext.Database.GetDbConnection(), owned.GetDbTransaction(), company)
                        .AcquireAllAsync(generalLineIds.Concat(serviceLineIds).Concat(expenseIds), cancellationToken);
                }
                catch (PurchaseLineBusyException exception)
                { throw Refused(PurchasingStoreCodes.LineBusy, "Sipariş satırı başka bir işlem tarafından kilitli; hiçbir şey kaydedilmedi.", exception); }
                var before = await FindIncomingInvoiceAsync(invoiceId, cancellationToken);
                if (before is null) return null;
                var invoice = before.Restore();
                // ApproveVariance's native callback is a pure domain transition. Preserve its version/state/reason
                // refusals before reading the approval history; the detached aggregate has not staged any rows.
                await requireStillAuthorized(cancellationToken); await mutate(invoice, cancellationToken);
                if (invoice.Version != before.Version + 1 || !ValidInvoiceTransition(command, before.Status, invoice.Status))
                    throw new InvalidOperationException("Fatura komutu tek bir geçerli sürüm adımı yazmalıdır.");
                if (command == PurchaseIncomingInvoiceCommandsV1.ApproveVariance)
                    await RequireInvoiceVarianceDeciderAsync(invoice, envelope.ActorId.Trim(), cancellationToken);
                Action? stageBindings = command == PurchaseIncomingInvoiceCommandsV1.Match
                    ? await PrepareIncomingInvoiceReceiptBindingsAsync(invoice, lockedOrders, cancellationToken) : null;
                var now = timeProvider.GetUtcNow(); var after = PurchaseIncomingInvoiceSnapshot.Capture(invoice);
                var json = JsonSerializer.Serialize(after, Json);
                await requireStillAuthorized(cancellationToken);
                stageBindings?.Invoke();
                if (command == PurchaseIncomingInvoiceCommandsV1.Finalize)
                {
                    if (invoice.UnorderedMatches.Any(x => x.AcceptedQuantity is not null)) await RequireRetainedUnorderedMaterialSharesAsync(invoice, cancellationToken);
                    else await RequireRetainedUnorderedBindingsAsync(invoice, cancellationToken);
                    await RequireRetainedUnorderedServiceBindingsAsync(invoice, cancellationToken);
                    var payload = PurchaseIncomingInvoiceFinalizationV1.Event(invoice);
                    dbContext.OutboxMessages.Add(new()
                    {
                        Id = Guid.NewGuid(), CompanyId = company, EventType = PurchaseInvoiceFinalizedEventV1.EventType,
                        SchemaVersion = PurchaseInvoiceFinalizedEventV1.SchemaVersion, SourceOperation = command,
                        AggregateType = "Purchasing.IncomingInvoice", AggregateId = invoice.Id, AggregateVersion = payload.Version, Sequence = 1,
                        PayloadJson = JsonSerializer.Serialize(payload, Json), OccurredAtUtc = invoice.FinalizedAtUtc!.Value,
                        CorrelationId = envelope.CorrelationId.Trim(), CausationId = envelope.CausationId, RecordedAtUtc = now,
                    });
                }
                AddInvoiceRevision(after, json, now); AddInvoiceAttempt(company, command, envelope, requestHash, json, null, now);
                Audit(envelope, company, "Purchasing.IncomingInvoice", invoice.Id, command.Replace(".v1", ".recorded.v1", StringComparison.Ordinal),
                    command, before.Version, after.Version, JsonSerializer.Serialize(before, Json), json, "Alış faturası işlem geçmişi");
                if (command == PurchaseIncomingInvoiceCommandsV1.Match && decisionAuditWriter is not null)
                {
                    // YOL-D48 (Sinan 2026-12-02): the native match flushes its audit through the command's transactional
                    // writer before the save, as the mixed approval boundary does. A failure in this save phase aborts the
                    // owned transaction (claims, attempt, revision and audit together) and answers 503 below.
                    nativeMatchSave = true;
                    await decisionAuditWriter.WritePendingAsync(owned.GetDbTransaction(), cancellationToken);
                    if (decisionAuditWriter.HasPendingDrafts) throw new InvalidOperationException("Fatura eşleştirme denetimi yazılmadı.");
                }
                await SaveAsync(cancellationToken);
                nativeMatchSave = false;
                if (command == PurchaseIncomingInvoiceCommandsV1.ApproveVariance)
                    await RequireInvoiceVarianceDeciderAsync(invoice, envelope.ActorId.Trim(), cancellationToken);
                await requireStillAuthorized(cancellationToken);
                await owned.CommitAsync(cancellationToken);
                return new(after, null, false, envelope.CorrelationId.Trim());
            }
            catch (Exception failure) when (MixedDeadlock(failure))
            {
                // SQL may already have rolled back its deadlock victim. Never mask that original failure
                // by asking an already-detached transaction to roll back again.
                try
                {
                    if (owned.GetDbTransaction() is not SqlTransaction { Connection: null })
                        await owned.RollbackAsync(CancellationToken.None);
                }
                catch (Exception rollback) { throw new AggregateException(failure, rollback); }
                throw;
            }
            catch (Exception failure) when (nativeMatchSave && failure is not (PurchasingStoreException or PurchasingServiceException
                or OperationCanceledException))
            {
                // The owned transaction is disposed without commit; nothing of this attempt (including its key) is kept,
                // so the same key may retry. The provider/writer failure itself is not disclosed on the wire.
                dbContext.ChangeTracker.Clear();
                throw new PurchasingServiceException(503, "service_unavailable");
            }
        }
        catch (Exception failure) when (MixedDeadlock(failure))
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(PurchasingStoreCodes.ConcurrentChange, "Fatura veya kabul payı başka bir işlemle yarıştı; aynı anahtarla yeniden deneyin.", failure);
        }
        catch { dbContext.ChangeTracker.Clear(); throw; }
        finally { decisionAuditWriter?.DiscardPending(); }

    }

    public async Task<PurchasingIncomingInvoiceWriteResult> RecordIncomingInvoiceRefusalAsync(string command,
        PurchasingWriteEnvelope envelope, string requestHash, PurchasingTerminalRefusal refusal,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refusal); ArgumentNullException.ThrowIfNull(requireStillAuthorized);
        RequireInvoiceTransactionOwnership();
        try
        {
            if (refusal.Status is not (409 or 422) || string.IsNullOrWhiteSpace(refusal.Code))
                throw new ArgumentException("Yalnız kalıcı iş kuralı retleri kaydedilir.", nameof(refusal));
            await requireStillAuthorized(cancellationToken);
            var replay = await FindIncomingInvoiceAttemptAsync(command, envelope, requestHash, cancellationToken);
            if (replay is not null) { await requireStillAuthorized(cancellationToken); return replay; }
            await using var owned = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            await requireStillAuthorized(cancellationToken);
            AddInvoiceAttempt(RequireResolvedCompany(), command, envelope, requestHash, null, JsonSerializer.Serialize(refusal, Json), timeProvider.GetUtcNow());
            await SaveAsync(cancellationToken);
            await RequireIncomingInvoiceCommitAsync(requireStillAuthorized, cancellationToken);
            await owned.CommitAsync(cancellationToken);
            return new(null, refusal, false, envelope.CorrelationId.Trim());
        }
        catch { dbContext.ChangeTracker.Clear(); throw; }
        finally { decisionAuditWriter?.DiscardPending(); }

    }

    // A permission revoked while SQL saved is still a refusal: the owned transaction
    // rolls back rows and audit together. Never keep its accepted tracker snapshot for reuse.
    private async Task RequireIncomingInvoiceCommitAsync(Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token)
    {
        try { await requireStillAuthorized(token); }
        catch { dbContext.ChangeTracker.Clear(); throw; }
    }

    private async Task<Action> PrepareIncomingInvoiceReceiptBindingsAsync(PurchaseIncomingInvoice invoice, Guid[] lockedOrders, CancellationToken token)
    {
        if (invoice.UnorderedServiceMatches.Count > 0 && invoice.UnorderedMatches.Count > 0)
        {
            var stageMaterials = await PrepareUnorderedMaterialShareBindingsAsync(invoice, token);
            var stageServices = await PrepareUnorderedServiceInvoiceBindingsAsync(invoice, token, mixed: true);
            return () => { stageMaterials(); stageServices(); };
        }
        if (invoice.UnorderedServiceMatches.Count > 0) return await PrepareUnorderedServiceInvoiceBindingsAsync(invoice, token);
        if (invoice.UnorderedMatches.Any(x => x.AcceptedQuantity is not null)) return await PrepareUnorderedMaterialShareBindingsAsync(invoice, token);
        if (invoice.UnorderedMatches.Count > 0) return await PrepareUnorderedInvoiceBindingsAsync(invoice, token);
        var receipts = new List<PurchaseInvoiceReceiptBindingRow>();
        var services = new List<PurchaseServiceInvoiceBindingRow>();
        var expenses = await PrepareAdditionalCostInvoiceBindingsAsync(invoice, lockedOrders, token);
        foreach (var match in invoice.Matches)
        {
            if (!lockedOrders.Contains(match.OrderId)) throw new InvalidOperationException("Fatura bağı sipariş kilidi gerektirir.");
            if (match.ServiceTypeId is not null)
            { services.Add(await PrepareServiceInvoiceBindingAsync(invoice, match, token)); continue; }
            var order = await dbContext.Orders.AsNoTracking().SingleOrDefaultAsync(row => row.Id == match.OrderId, token);
            var line = await dbContext.OrderLines.AsNoTracking().SingleOrDefaultAsync(row => row.OrderId == match.OrderId && row.LineId == match.OrderLineId, token);
            var receipt = await dbContext.Acceptances.AsNoTracking().SingleOrDefaultAsync(row => row.AcceptanceId == match.AcceptanceId, token);
            var invoiceLine = invoice.Lines.Single(item => item.Id == match.InvoiceLineId);
            if (order is null || line is null || receipt is null || order.Version != match.OrderVersion
                || order.SupplierPartyId != invoice.SupplierPartyId || order.CompanyAccountId != invoice.CompanyAccountId
                || order.CurrencyId != invoice.CurrencyId || line.UnitId != match.UnitId || line.ProductId != invoiceLine.ProductId
                || receipt.OrderId != order.Id || receipt.LineId != line.LineId)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.SourceMismatch, "Faturalanan kabul kaynağı değişti.");
            var undone = await dbContext.ReceiptAdjustments.AsNoTracking().Where(row => row.AcceptanceId == match.AcceptanceId)
                .SumAsync(row => (decimal?)row.UndoQuantity, token) ?? 0m;
            var billed = await dbContext.InvoiceReceiptBindings.AsNoTracking().Where(row => row.AcceptanceId == match.AcceptanceId)
                .SumAsync(row => (decimal?)row.Quantity, token) ?? 0m;
            // Returned goods an invoice had billed do not use up the invoice of the goods that stayed.
            var returned = await PurchaseReturnedGoodsSource.ReadAsync(dbContext, [match.AcceptanceId], token);
            var open = receipt.Quantity - undone - billed + returned.Sum(item => item.Invoiced ?? 0m);
            if (match.Quantity > open && match.Quantity <= open + returned.Sum(item => item.Uninvoiced is null ? item.Quantity : 0m))
                throw new PurchasingRuleException(PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown,
                    "Bu kabulden yapılan iadenin faturalı mı faturasız mı maldan olduğu kayıtta yok.");
            if (match.Quantity > open)
                throw new PurchasingRuleException(PurchaseIncomingInvoice.SourceMismatch, "Kabulün faturalanabilir payı aşıldı.");
            receipts.Add(new()
            {
                CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                AcceptanceId = match.AcceptanceId, OrderId = match.OrderId, OrderLineId = match.OrderLineId, Quantity = match.Quantity,
            });
        }
        var serviceLines = await PrepareServiceLineInvoiceBindingsAsync(invoice, lockedOrders, token);
        var orders = invoice.Matches.Where(item => item.ServiceTypeId is null)
            .Select(match => (match.InvoiceLineId, match.OrderId, match.OrderLineId, match.OrderVersion))
            .Concat(invoice.ServiceLineMatches.Select(match => (match.InvoiceLineId, match.OrderId, match.OrderLineId, match.OrderVersion)))
            .DistinctBy(item => (item.InvoiceLineId, item.OrderLineId)).Select(match => new PurchaseInvoiceOrderBindingRow
            {
                CompanyId = invoice.CompanyId, InvoiceId = invoice.Id, InvoiceLineId = match.InvoiceLineId,
                OrderId = match.OrderId, OrderLineId = match.OrderLineId, OrderVersion = match.OrderVersion,
                SupplierPartyId = invoice.SupplierPartyId, RecordedAtUtc = timeProvider.GetUtcNow(),
            }).ToArray();
        return () => { dbContext.InvoiceReceiptBindings.AddRange(receipts); dbContext.InvoiceOrderBindings.AddRange(orders);
            dbContext.ServiceInvoiceBindings.AddRange(services); dbContext.AdditionalCostInvoiceBindings.AddRange(expenses);
            dbContext.InvoiceServiceLineBindings.AddRange(serviceLines); };
    }

    private void AddInvoiceRevision(PurchaseIncomingInvoiceSnapshot snapshot, string json, DateTimeOffset now) => dbContext.IncomingInvoiceRevisions.Add(new()
    {
        CompanyId = snapshot.CompanyId, InvoiceId = snapshot.Id, Version = snapshot.Version, Status = (int)snapshot.Status,
        SnapshotJson = json, RecordedAtUtc = now,
    });
    private void AddInvoiceAttempt(Guid company, string command, PurchasingWriteEnvelope envelope, string requestHash,
        string? snapshotJson, string? refusalJson, DateTimeOffset now)
    {
        dbContext.IncomingInvoiceAttempts.Add(new()
        {
            CompanyId = company, CommandName = command, IdempotencyKeyHash = IdempotencyKeyHash(envelope.IdempotencyKey),
            RequestHash = requestHash, ActorId = envelope.ActorId.Trim(), CorrelationId = envelope.CorrelationId.Trim(),
            SnapshotJson = snapshotJson, RefusalJson = refusalJson, RecordedAtUtc = now,
        });
    }
    private static PurchaseIncomingInvoiceSnapshot ReadInvoiceSnapshot(string json)
    {
        var snapshot = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(json, Json)
            ?? throw new InvalidOperationException("Fatura geçmişi okunamadı.");
        _ = snapshot.Restore(); return snapshot;
    }
    private static void RequireInvoiceCommand(string command)
    {
        if (!PurchaseIncomingInvoiceCommandsV1.IsKnown(command)) throw new ArgumentException("Bilinmeyen fatura komutu.", nameof(command));
    }
    // ALS-D64: Purchasing commits its own pending invoice first; Finance is a separate idempotent owner call.
    // Refuse ambient/borrowed transactions rather than depending on SQL savepoints (which MARS may disable).
    // ROL-D10: reuse the domain's recorder/matcher/order-approver exclusion; no role names or new grant.
    private async Task RequireInvoiceVarianceDeciderAsync(PurchaseIncomingInvoice invoice, string actor, CancellationToken token, bool replay = false)
    {
        var company = RequireResolvedCompany();
        if (invoice.CompanyId != company) throw new PurchasingServiceException(503, "service_unavailable");
        var orders = await PurchaseInvoiceVarianceOrderProof.ReadAsync(dbContext, company, invoice, token);
        if (RequireResolvedCompany() != company || orders is null)
            throw new PurchasingServiceException(503, "service_unavailable");
        if (invoice.VarianceDeciderExclusions(orders.Values.SelectMany(x => x.Approvers)).Contains(actor, StringComparer.Ordinal))
        {
            if (replay) throw new PurchasingServiceException(403, "forbidden");
            throw new PurchasingRuleException(PurchaseIncomingInvoice.MakerChecker, "Siparişi veya faturayı hazırlayan farkı onaylayamaz.");
        }
    }

    private void RequireInvoiceTransactionOwnership()
    {
        if (!dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || dbContext.ChangeTracker.HasChanges()
            || decisionAuditWriter?.HasPendingDrafts == true)
            throw new InvalidOperationException("Alış faturası komutu kendi temiz işlemini gerektirir.");
    }
    private static bool ValidInvoiceTransition(string command, PurchaseIncomingInvoiceStatus before, PurchaseIncomingInvoiceStatus after) => command switch
    {
        PurchaseIncomingInvoiceCommandsV1.Match => before == PurchaseIncomingInvoiceStatus.Recorded && after == PurchaseIncomingInvoiceStatus.Matched,
        PurchaseIncomingInvoiceCommandsV1.ApproveVariance => before == PurchaseIncomingInvoiceStatus.Matched && after == before,
        PurchaseIncomingInvoiceCommandsV1.Finalize => before == PurchaseIncomingInvoiceStatus.Matched && after == PurchaseIncomingInvoiceStatus.FinancePending,
        PurchaseIncomingInvoiceCommandsV1.AcknowledgeFinance => before == PurchaseIncomingInvoiceStatus.FinancePending && after == PurchaseIncomingInvoiceStatus.FinanceAccepted,
        PurchaseIncomingInvoiceCommandsV1.Close => before == PurchaseIncomingInvoiceStatus.Recorded
            ? after is PurchaseIncomingInvoiceStatus.Closed or PurchaseIncomingInvoiceStatus.AwaitingCorrection
            : before == PurchaseIncomingInvoiceStatus.AwaitingCorrection && after == PurchaseIncomingInvoiceStatus.Closed,
        PurchaseIncomingInvoiceCommandsV1.LinkCorrection => before == PurchaseIncomingInvoiceStatus.AwaitingCorrection && after == before,
        PurchaseIncomingInvoiceCommandsV1.SettleCorrection => before == PurchaseIncomingInvoiceStatus.AwaitingCorrection && after == PurchaseIncomingInvoiceStatus.Closed,
        _ => false,
    };
}

/// <summary>ROL-D10 approval identities of exactly the order versions frozen by this invoice, without amounts.
/// Native decisions and purpose reads use the same owner history proof; missing or ambiguous approval is unavailable.</summary>
internal static class PurchaseInvoiceVarianceOrderProof
{
    internal sealed record Facts(string? DocumentNumber, IReadOnlyList<string> Approvers);

    internal static async Task<Dictionary<Guid, Facts>?> ReadAsync(PurchasingDbContext database, Guid company,
        PurchaseIncomingInvoice invoice, CancellationToken token)
    {
        var shares = invoice.Matches.Select(x => (Id: x.OrderId, Version: x.OrderVersion))
            .Concat(invoice.AdditionalCosts.Select(x => (Id: x.OrderId, Version: x.SourceOrderVersion)))
            .Concat(invoice.ServiceLineMatches.Select(x => (Id: x.OrderId, Version: x.OrderVersion))).Distinct().ToArray();
        var ids = shares.Select(x => x.Id).Distinct().ToArray();
        if (invoice.CompanyId != company || ids.Length == 0 || shares.Any(x => x.Id == Guid.Empty || x.Version < 1)) return null;
        var rows = await database.Orders.AsNoTracking().Where(x => x.CompanyId == company && ids.Contains(x.Id)).ToArrayAsync(token);
        if (rows.Length != ids.Length) return null;
        var result = new Dictionary<Guid, Facts>();
        try
        {
            foreach (var row in rows)
            {
                var history = PurchaseSupplierRevisionHistory.Read(row);
                _ = history?.ReplayActions(row);
                var actors = new HashSet<string>(StringComparer.Ordinal);
                foreach (var version in shares.Where(x => x.Id == row.Id).Select(x => x.Version))
                {
                    if (version > row.Version) return null;
                    var candidates = new List<PurchaseOrderApproval>();
                    if (history is null)
                    {
                        if (row.Status != (int)PurchaseOrderStatus.Approved && row.Status != (int)PurchaseOrderStatus.Cancelled
                            || row.ApprovedAtUtc is null || string.IsNullOrWhiteSpace(row.ApprovedBy)) return null;
                        candidates.Add(new(row.ApprovedBy, row.ApprovedAtUtc.Value));
                    }
                    else
                    {
                        candidates.AddRange(history.Revisions.Where(x => x.PreviousApprovalVersion <= version && version < x.OrderVersionAfter)
                            .Select(x => x.PreviousApproval));
                        candidates.AddRange((history.ServicePriceRevisions ?? [])
                            .Where(x => x.PreviousApprovalVersion <= version && version < x.OrderVersionAfter)
                            .Select(x => x.PreviousApproval));
                        if (history.CurrentApprovalVersion is { } current && current <= version && version <= row.Version)
                        {
                            if (row.ApprovedAtUtc is null || string.IsNullOrWhiteSpace(row.ApprovedBy)) return null;
                            candidates.Add(new(row.ApprovedBy, row.ApprovedAtUtc.Value));
                        }
                    }
                    if (candidates.Count != 1 || candidates[0] is not { } approval || string.IsNullOrWhiteSpace(approval.ApprovedBy)
                        || approval.ApprovedAtUtc == default) return null;
                    actors.Add(approval.ApprovedBy.Trim());
                }
                result.Add(row.Id, new(row.DocumentNumber, actors.ToArray()));
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or JsonException or NullReferenceException)
        { return null; }
        return result;
    }
}

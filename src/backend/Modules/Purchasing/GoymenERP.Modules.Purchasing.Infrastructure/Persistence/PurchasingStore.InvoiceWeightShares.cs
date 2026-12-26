using GoymenERP.BuildingBlocks.Security;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingStore : IPurchaseInvoiceWeightShareStoreV1
{
    public Task<PurchaseInvoicePendingWeightsV1> ReadPendingWeightsAsync(string reader, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default) =>
        PurchaseInvoiceWeightShareReader.PendingAsync(dbContext, RequireResolvedCompany(), reader, visibility, cancellationToken);

    public Task<PurchaseInvoiceWeightSharesFactsV1?> ReadWeightSharesAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        PurchaseInvoiceWeightShareReader.FactsAsync(dbContext, RequireResolvedCompany(), invoiceId, cancellationToken);

    public Task<PurchaseIncomingInvoiceSnapshot> WithWeightsAsync(PurchaseIncomingInvoiceSnapshot invoice, CancellationToken cancellationToken = default) =>
        PurchaseInvoiceWeightShareReader.WithResolvedAsync(dbContext, invoice, cancellationToken);

    /// <summary>A repeated key writes nothing and answers with the record as it stands now.</summary>
    public async Task<PurchaseInvoiceWeightShareWriteResultV1?> FindWeightAttemptAsync(Guid invoiceId, string command, PurchasingWriteEnvelope envelope,
        string requestHash, CancellationToken cancellationToken = default)
    {
        RequireInvoiceTransactionOwnership(); RequireEnvelope(envelope); RequireHash(requestHash);
        var company = RequireResolvedCompany(); var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var row = await dbContext.IncomingInvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(item => item.CommandName == command && item.IdempotencyKeyHash == keyHash, cancellationToken);
        if (row is null) return null;
        if (row.CompanyId != company || row.ActorId != envelope.ActorId.Trim() || row.RequestHash != requestHash)
            throw Refused(PurchasingStoreCodes.SameKeyPayloadMismatch, "Aynı işlem anahtarı farklı içerik veya aktörle kullanılamaz.");
        return row.RefusalJson is not null
            ? new(null, JsonSerializer.Deserialize<PurchasingTerminalRefusal>(row.RefusalJson, Json) ?? throw new InvalidOperationException("Ret kaydı okunamadı."),
                true, row.CorrelationId)
            : new(await ReadWeightSharesAsync(invoiceId, cancellationToken), null, true, row.CorrelationId);
    }

    public async Task<PurchaseInvoiceWeightShareWriteResultV1?> AppendWeightStepAsync(Guid invoiceId, PurchaseInvoiceWeightShareKeyV1 key, string command,
        PurchasingWriteEnvelope envelope, string requestHash,
        Func<PurchaseIncomingInvoiceSnapshot, PurchaseInvoiceWeightShareFactsV1, PurchaseInvoiceWeightLedger, PurchaseInvoiceWeightStep> step,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default)
    {
        RequireInvoiceTransactionOwnership(); RequireEnvelope(envelope); RequireHash(requestHash);
        var company = RequireResolvedCompany();
        try
        {
            await using var owned = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            // A receipt without an order has no order line: its own line is the lock two answers of the same receipt meet at.
            var locked = key.GoodsAcceptanceLineId ?? await dbContext.InvoiceReceiptBindings.AsNoTracking().Where(row => row.InvoiceId == invoiceId
                && row.InvoiceLineId == key.InvoiceLineId && row.AcceptanceId == key.GoodsAcceptanceId).Select(row => (Guid?)row.OrderLineId).SingleOrDefaultAsync(cancellationToken);
            if (locked is not { } line) return null;
            try
            {
                // Every invoice and return of the receipt takes the same line lock: the shares before this one cannot move meanwhile.
                await PurchaseLineSerializationLock.Bind(dbContext.Database.GetDbConnection(), owned.GetDbTransaction(), company)
                    .AcquireAllAsync([line], cancellationToken);
            }
            catch (PurchaseLineBusyException exception)
            { throw Refused(PurchasingStoreCodes.LineBusy, "Sipariş satırı başka bir işlem tarafından kilitli; hiçbir şey kaydedilmedi.", exception); }
            var facts = await PurchaseInvoiceWeightShareReader.FactsAsync(dbContext, company, invoiceId, cancellationToken);
            var share = facts?.Shares.SingleOrDefault(item => key.Names(item.Share));
            if (facts is null || share is null || key.Ledger(share) is not { } ledger) return null;
            // A return's weight is asked for whatever the invoice took: all that was left weighs nothing known without it.
            if (key.AdjustmentId is null && share.Resolved.Basis is PurchaseInvoiceWeightBasis.WholeReceipt or PurchaseInvoiceWeightBasis.RemainingWeight)
                throw new PurchasingRuleException(PurchaseInvoiceWeightLedger.NotAsked, "Fatura kabulden kalanın hepsini alıyor; kilo sorulmaz.");
            // The weight of returned goods belongs to the receipt, so it may move final invoices although this one is not final.
            var known = facts.Invoice.FinalizedAtUtc is null && key.AdjustmentId is null ? [] : await KnownSharesAsync(company,
                [.. share.SameReceipt.Where(item => item.FinalizedAtUtc is not null).Select(item => item.InvoiceId).Distinct()], cancellationToken);
            var before = ledger.Decision; var versionBefore = ledger.Version;
            var added = step(facts.Invoice, share, ledger);
            RequirePossibleWeight(share, key.AdjustmentId, ledger, before);
            await requireStillAuthorized(cancellationToken);
            var now = timeProvider.GetUtcNow();
            PurchaseInvoiceWeightStepRowBase row = key.AdjustmentId is { } adjustment ? new PurchaseReceiptAdjustmentWeightStepRow { AdjustmentId = adjustment }
                : key.GoodsAcceptanceLineId is { } receiptLine ? new PurchaseInvoiceUnorderedWeightStepRow { AcceptanceLineId = receiptLine } : new PurchaseInvoiceWeightStepRow();
            (row.CompanyId, row.InvoiceId, row.InvoiceLineId, row.AcceptanceId) = (company, invoiceId, key.InvoiceLineId, key.GoodsAcceptanceId);
            (row.StepNo, row.DecisionNo, row.Kind, row.Source) = (added.StepNo, added.DecisionNo, (int)added.Kind, (int?)added.Answer?.Source);
            (row.SameWeight, row.DocumentKg, row.ScaleKg, row.LabelKg) = (added.Answer?.SameWeight, added.Answer?.DocumentKg, added.Answer?.ScaleKg, added.Answer?.LabelKg);
            (row.NeedsApproval, row.HasDifference, row.Reason) = (added.NeedsApproval, added.HasDifference, added.Reason);
            (row.ActorId, row.CorrelationId, row.RecordedAtUtc) = (added.ActorId, envelope.CorrelationId.Trim(), added.RecordedAtUtc);
            dbContext.Add(row);
            AddInvoiceAttempt(company, command, envelope, requestHash,
                JsonSerializer.Serialize(new { share = key, stepNo = added.StepNo }, Json), null, now);
            Audit(envelope, company, "Purchasing.IncomingInvoiceWeight", invoiceId, command.Replace(".v1", ".recorded.v1", StringComparison.Ordinal), command,
                versionBefore, ledger.Version, JsonSerializer.Serialize(new { share = key, decision = Describe(before) }, Json),
                JsonSerializer.Serialize(new { share = key, step = added, decision = Describe(ledger.Decision) }, Json), key.AdjustmentId is null ? "Fatura kilo payı" : "İade edilen malın kilosu");
            await SaveAsync(cancellationToken);
            var after = await PurchaseInvoiceWeightShareReader.FactsAsync(dbContext, company, invoiceId, cancellationToken)
                ?? throw new InvalidOperationException("Fatura kilo payı okunamadı.");
            await StageMovedWeightsAsync(company, known, command, envelope, now, cancellationToken);

            await requireStillAuthorized(cancellationToken);
            await owned.CommitAsync(cancellationToken);
            return new(after, null, false, envelope.CorrelationId.Trim());
        }
        catch (Exception failure) when (MixedDeadlock(failure))
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(PurchasingStoreCodes.ConcurrentChange, "Kilo payı başka bir işlemle yarıştı; aynı anahtarla yeniden deneyin.", failure);
        }
        catch { dbContext.ChangeTracker.Clear(); throw; }
        finally { decisionAuditWriter?.DiscardPending(); }

        static object? Describe(PurchaseInvoiceWeightDecision? decision) => decision is null ? null
            : new { basis = decision.Basis.ToString(), decision.DocumentedKg, decision.DecisionNo };
    }

    /// <summary>
    /// The kilograms of a pending or decided answer must leave a weight for the pieces that are left, for this invoice and for every invoice after it.
    /// A decision in force that a return invoice already used is not changed.
    /// </summary>
    private static void RequirePossibleWeight(PurchaseInvoiceWeightShareFactsV1 share, Guid? adjustment, PurchaseInvoiceWeightLedger ledger,
        PurchaseInvoiceWeightDecision? before)
    {
        if (ledger.State is not (PurchaseInvoiceWeightState.ApprovalPending or PurchaseInvoiceWeightState.Decided)
            || ledger.Latest is not { Answer: not null } latest) return;
        if (ledger.State == PurchaseInvoiceWeightState.Decided && ledger.Decision == before) return; // A refusal changes nothing.
        // The correction itself is recorded and stays visible; only its approval waits for the return invoice.
        var blocked = adjustment is null ? share.BlockedCode : share.Returns!.Single(item => item.Adjustment.AdjustmentId == adjustment).BlockedCode;
        if (ledger.State == PurchaseInvoiceWeightState.Decided && blocked is not null)
            throw new PurchasingRuleException(blocked, "Bu kiloyla fiyatlanmış iade faturası var.");
        var tentative = PurchaseInvoiceWeightLedger.Effect(latest);
        var receipt = share.SameReceipt.Where(item => item.InvoiceId == share.Share.InvoiceId || item.FinalizedAtUtc is not null)
            .Select(item => adjustment is { } step ? item with { Adjustments = [.. item.Adjustments.Select(own => own.AdjustmentId == step
                    ? own with { ReturnedKg = tentative.DocumentedKg } : own)] }
                : (item.InvoiceId, item.InvoiceLineId) == (share.Share.InvoiceId, share.Share.InvoiceLineId) ? item with { Weight = tentative } : item).ToArray();
        if (receipt.Any(item => PurchaseInvoiceReceiptWeight.Resolve(item, receipt).Impossible))
            throw new PurchasingRuleException(PurchaseInvoiceWeightLedger.ExceedsReceipt, "Kilo, kabulde tartılan kilodan kalanı aşıyor.");
    }

    private async Task<PurchaseInvoiceWeightSharesFactsV1[]> KnownSharesAsync(Guid company, Guid[] invoices, CancellationToken token)
    {
        var known = new List<PurchaseInvoiceWeightSharesFactsV1>();
        foreach (var invoice in invoices.Order())
            known.Add(await PurchaseInvoiceWeightShareReader.FactsAsync(dbContext, company, invoice, token)
                ?? throw new InvalidOperationException("Fatura kilo payı okunamadı."));
        return [.. known];
    }

    /// <summary>One event for every final invoice whose shares moved, unless they were unknown before and still are.</summary>
    private async Task StageMovedWeightsAsync(Guid company, PurchaseInvoiceWeightSharesFactsV1[] before, string command, PurchasingWriteEnvelope envelope,
        DateTimeOffset now, CancellationToken token)
    {
        var moved = false;
        foreach (var (old, current) in before.Zip(await KnownSharesAsync(company, [.. before.Select(item => item.Invoice.Id)], token)))
        {
            var (from, to) = (PurchaseInvoiceWeightShareReader.Shares(old), PurchaseInvoiceWeightShareReader.Shares(current));
            if (from.SequenceEqual(to) || !Known(from) && !Known(to)) continue;
            await StageWeightDecidedAsync(company, current, command, envelope, now, token);
            moved = true;
        }

        if (moved) await SaveAsync(token);

        static bool Known(IReadOnlyList<PurchaseInvoiceWeightShareV1> shares) => shares.All(share => share.ShareKg is not null);
    }

    private async Task StageWeightDecidedAsync(Guid company, PurchaseInvoiceWeightSharesFactsV1 facts, string command, PurchasingWriteEnvelope envelope,
        DateTimeOffset now, CancellationToken token)
    {
        var invoice = facts.Invoice;
        var sequence = 1 + await dbContext.OutboxMessages.AsNoTracking().CountAsync(row => row.EventType == PurchaseInvoiceWeightShareDecidedEventV1.EventType
            && row.AggregateId == invoice.Id, token);
        dbContext.OutboxMessages.Add(new()
        {
            Id = Guid.NewGuid(), CompanyId = company, EventType = PurchaseInvoiceWeightShareDecidedEventV1.EventType,
            SchemaVersion = PurchaseInvoiceWeightShareDecidedEventV1.SchemaVersion, SourceOperation = command, AggregateType = "Purchasing.IncomingInvoiceWeight",
            AggregateId = invoice.Id, AggregateVersion = sequence, Sequence = sequence,
            PayloadJson = JsonSerializer.Serialize(new PurchaseInvoiceWeightShareDecidedPayloadV1(company, invoice.Id, invoice.Version, sequence, now,
                [.. PurchaseInvoiceWeightShareReader.Shares(facts).Select(share => new PurchaseInvoiceWeightShareDecidedShareV1(share.InvoiceLineId,
                    share.GoodsAcceptanceId, share.Basis.ToString(), share.QuantityKg, share.DecisionNo, share.GoodsAcceptanceLineId, share.ShareKg))]), Json),
            OccurredAtUtc = now, CorrelationId = envelope.CorrelationId.Trim(), CausationId = envelope.CausationId, RecordedAtUtc = now,
        });
    }
}

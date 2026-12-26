using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>SAT-D544: one kept record for each cancelled purchase invoice whose goods were sold. It posts nothing and sends nothing.</summary>
public sealed class AccountingPurchaseCostReversalStoreV1(AccountingDbContext db, ICompanyContext company, IAuditEventCollector audit, TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null) : IAccountingPurchaseCostReversalStoreV1
{
    internal const string SourceConflict = "purchase_cost_reversal_source_conflict";
    private const int PostedStatus = 3, OpenPeriod = 1;

    public async Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default)
    {
        if (db.ChangeTracker.HasChanges() || auditOwner is { HasPendingDrafts: true })
            throw new InvalidOperationException("İptal maliyeti kabulü başka bir bekleyen yazıyla birleştirilemez.");
        var item = AccountingPurchaseCostReversalRulesV1.Read(envelope, company);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(envelope.PayloadJson)));
        var known = await db.PurchaseCostReversals.AsNoTracking().Where(x => x.Id == item.EventId || x.InvoiceId == item.InvoiceId
            || x.CancellationId == item.CancellationId || item.ReversedCostDifferenceEventId != null && x.ReversedDifferenceEventId == item.ReversedCostDifferenceEventId)
            .ToArrayAsync(cancellationToken);
        Fence(item.CompanyId);
        if (known.Length > 0)
        {
            if (known.Length == 1 && known[0].Id == item.EventId && known[0].SourceHash == hash) return;
            throw new OutboxPermanentFailureException(SourceConflict, "Bu faturanın iptal maliyeti başka içerikle zaten kayıtlı.");
        }

        db.PurchaseCostReversals.Add(new AccountingPurchaseCostReversalRow
        {
            Id = item.EventId, CompanyId = item.CompanyId, InvoiceId = item.InvoiceId, CancellationId = item.CancellationId,
            ReversedDifferenceEventId = item.ReversedCostDifferenceEventId, SourceHash = hash, SourceJson = envelope.PayloadJson,
            SourceOccurredAtUtc = envelope.OccurredAtUtc, SourceCorrelationId = envelope.CorrelationId, ReceivedAtUtc = clock.GetUtcNow(),
        });
        const string actor = "inbox." + AccountingPurchaseCostReversalInboxV1.ConsumerName;
        audit.Enqueue(new AuditEventDraft(item.CompanyId, "accounting.purchase-cost-reversal.received.v1", "Accounting.PurchaseCostReversal", item.EventId.ToString("D"), "Receive",
            null, 1, AuditActorTypes.System, actor, actor, [], "{}", envelope.PayloadJson, "İptal edilen alış faturasının satılan maldaki maliyet etkisi alındı; bu kayıttan fiş oluşmaz.",
            "{}", AuditAiInvolvement.None, null, SourceChannels.System, null, null, envelope.CorrelationId, envelope.CausationId ?? envelope.EventId.ToString("D"), envelope.EventId.ToString("D")));
        try
        {
            Fence(item.CompanyId);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            db.ChangeTracker.Clear();
            auditOwner?.DiscardPending();
            throw;
        }
    }

    public async Task<AccountingPurchaseCostReversalListV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        Fence(companyId);
        var rows = await db.PurchaseCostReversals.AsNoTracking().OrderByDescending(x => x.ReceivedAtUtc).ThenBy(x => x.Id)
            .Take(AccountingPurchaseCostReversalRulesV1.MaxItems + 1).ToListAsync(cancellationToken);
        var originals = rows.Where(x => x.ReversedDifferenceEventId != null).Select(x => x.ReversedDifferenceEventId!.Value).ToArray();
        // A posted version is terminal, so its presence is enough.
        var posted = originals.Length == 0 ? [] : await db.InventoryCostProposals.AsNoTracking().Where(x => originals.Contains(x.EventId) && x.Status == PostedStatus)
            .Select(x => x.EventId).Distinct().ToListAsync(cancellationToken);
        var open = await db.Periods.AsNoTracking().Where(x => x.Status == OpenPeriod).Select(x => new { x.StartsOn, x.EndsOn }).ToListAsync(cancellationToken);
        Fence(companyId);
        return new AccountingPurchaseCostReversalListV1(companyId, [.. rows.Take(AccountingPurchaseCostReversalRulesV1.MaxItems).Select(x => AccountingPurchaseCostReversalRulesV1.View(x.SourceJson,
            x.ReversedDifferenceEventId is { } original ? posted.Contains(original) : null, day => open.Any(period => day >= period.StartsOn && day <= period.EndsOn)))],
            rows.Count > AccountingPurchaseCostReversalRulesV1.MaxItems);
    }

    private void Fence(Guid companyId)
    {
        if (!company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId)
            throw new InvalidOperationException("İptal maliyeti kaynağının şirket bağlamı değişti.");
    }
}

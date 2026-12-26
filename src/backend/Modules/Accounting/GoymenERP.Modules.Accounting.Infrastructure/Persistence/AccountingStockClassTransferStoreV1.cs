using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>FNS-D272/D273: one kept record for each change of a stock class. It posts nothing and sends nothing.</summary>
public sealed class AccountingStockClassTransferStoreV1(AccountingDbContext db, ICompanyContext company, IAuditEventCollector audit, TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null, IAccountingVoucherOwnerReadPortV1? voucherOwners = null) : IAccountingStockClassTransferStoreV1
{
    internal const string SourceConflict = "stock_class_transfer_source_conflict";
    private const int OpenPeriod = 1;

    public async Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default)
    {
        if (db.ChangeTracker.HasChanges() || auditOwner is { HasPendingDrafts: true })
            throw new InvalidOperationException("Stok sınıfı değişikliği başka bir bekleyen yazıyla birleştirilemez.");
        var item = AccountingStockClassTransferRulesV1.Read(envelope, company);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(envelope.PayloadJson)));
        var known = await db.StockClassTransfers.AsNoTracking().Where(x => x.Id == item.EventId || x.ChangeId == item.ChangeId).ToArrayAsync(cancellationToken);
        Fence(item.CompanyId);
        if (known.Length > 0)
        {
            if (known.Length == 1 && known[0].Id == item.EventId && known[0].SourceHash == hash) return;
            throw new OutboxPermanentFailureException(SourceConflict, "Bu stok sınıfı değişikliği başka içerikle zaten kayıtlı.");
        }

        db.StockClassTransfers.Add(new AccountingStockClassTransferRow
        {
            Id = item.EventId, CompanyId = item.CompanyId, ChangeId = item.ChangeId, SourceHash = hash, SourceJson = envelope.PayloadJson,
            SourceOccurredAtUtc = envelope.OccurredAtUtc, SourceCorrelationId = envelope.CorrelationId, ReceivedAtUtc = clock.GetUtcNow(),
        });
        const string actor = "inbox." + AccountingStockClassTransferInboxV1.ConsumerName;
        audit.Enqueue(new AuditEventDraft(item.CompanyId, "accounting.stock-class-transfer.received.v1", "Accounting.StockClassTransfer", item.EventId.ToString("D"), "Receive",
            null, 1, AuditActorTypes.System, actor, actor, [], "{}", envelope.PayloadJson, "Malın stok sınıfı değişti; miktar ve tutar kaydedildi, bu kayıttan fiş oluşmaz.",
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

    public async Task<AccountingStockClassTransferListV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        Fence(companyId);
        var rows = await db.StockClassTransfers.AsNoTracking().OrderByDescending(x => x.ReceivedAtUtc).ThenBy(x => x.Id)
            .Take(AccountingStockClassTransferRulesV1.MaxItems + 1).Select(x => x.SourceJson).ToListAsync(cancellationToken);
        var open = await db.Periods.AsNoTracking().Where(x => x.Status == OpenPeriod).Select(x => new { x.StartsOn, x.EndsOn }).ToListAsync(cancellationToken);
        var holds = new Dictionary<DateOnly, string?>();
        var items = new List<AccountingStockClassTransferViewV1>();
        foreach (var json in rows.Take(AccountingStockClassTransferRulesV1.MaxItems))
        {
            var day = AccountingStockClassTransferRulesV1.Parse(json)!.ChangedOn;
            if (!holds.TryGetValue(day, out var hold))
                holds[day] = hold = await AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, companyId, AccountingVoucherOwnerRulesV1.StockClassTransfer, day, cancellationToken);
            items.Add(AccountingStockClassTransferRulesV1.View(json, hold, sale => open.Any(period => sale >= period.StartsOn && sale <= period.EndsOn)));
        }

        Fence(companyId);
        return new AccountingStockClassTransferListV1(companyId, items, rows.Count > AccountingStockClassTransferRulesV1.MaxItems);
    }

    private void Fence(Guid companyId)
    {
        if (!company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId)
            throw new InvalidOperationException("Stok sınıfı değişikliğinin şirket bağlamı değişti.");
    }
}

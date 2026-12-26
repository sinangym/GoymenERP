using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410): the service (HZM) line invoicing reads and checks. The
/// company's invoice number counter (<see cref="InvoiceSeries"/>) is the serialisation point: every invoice create moves it, and an
/// order close or cancel of an order with service lines moves its version in the same save. Each of them reads the counter FIRST
/// and the service quantities AFTER it; a write that commits in between makes the later save's counter update a concurrency
/// conflict (nothing is saved), so the cap and the quantity a close or cancel keeps are never decided on a stale sum — no lock
/// hint and no raw SQL.
/// </summary>
public sealed partial class SalesStore
{
    public async Task<IReadOnlyDictionary<Guid, decimal>> FindActiveServiceInvoicedQuantitiesAsync(IReadOnlyCollection<Guid> salesOrderLineIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(salesOrderLineIds);
        RequireResolvedCompany();
        var ids = salesOrderLineIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var sums = await dbContext.InvoiceLines.AsNoTracking()
            .Where(line => line.ReleasedAtUtc == null && line.ShipmentId == null && ids.Contains(line.SalesOrderLineId))
            .GroupBy(line => line.SalesOrderLineId)
            .Select(group => new { LineId = group.Key, Quantity = group.Sum(line => line.Quantity) })
            .ToListAsync(cancellationToken);
        return sums.ToDictionary(item => item.LineId, item => item.Quantity);
    }

    public async Task<SalesServiceLineOrderPage> ListServiceLineOrdersAsync(Guid companyAccountId, int limit, string? cursor, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (companyAccountId == Guid.Empty || limit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Hizmet satırlı sipariş okuması müşteri hesabı ve pozitif sınır ister.");
        }

        var ordering = ServiceLineOrderOrdering(companyAccountId);
        const int approved = (int)InternalApprovalState.Approved;
        const int rejected = (int)InternalApprovalState.Rejected;
        // A cancelled or closed order takes nothing new (SINAN-CEVAP #1189 "Siparişin geri açılması gerekir").
        const int open = (int)SalesDraftState.Draft;
        var query = dbContext.Drafts.VisibleTo(visibility)
            .Where(draft => draft.CompanyAccountId == companyAccountId && !draft.IsSubcontractService && draft.State == open
                && (draft.ApprovalState == approved
                    || (draft.ApprovalState == rejected && dbContext.DraftRevisions.Any(revision => revision.DraftId == draft.Id)))
                && dbContext.DraftLines.Any(line => line.DraftId == draft.Id && line.StockUnitId == null && line.RemovedInRevision == null
                    && (dbContext.DraftRevisions.Any(revision => revision.DraftId == draft.Id)
                        || (dbContext.InvoiceLines
                            .Where(invoiced => invoiced.ReleasedAtUtc == null && invoiced.ShipmentId == null
                                && invoiced.SalesOrderLineId == line.LineId)
                            .Sum(invoiced => (decimal?)invoiced.Quantity) ?? 0m) < line.Quantity)));
        if (cursor is not null)
        {
            var (createdAtUtc, id) = ListCursor.Decode(cursor, companyId, ordering);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc || (row.CreatedAtUtc == createdAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query.OrderByDescending(draft => draft.CreatedAtUtc).ThenByDescending(draft => draft.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        var page = rows.Take(limit).ToList();
        var drafts = await RestoreAsync(page, cancellationToken);
        var next = rows.Count > limit ? ListCursor.Encode(companyId, page[^1].CreatedAtUtc, page[^1].Id, ordering) : null;
        return new SalesServiceLineOrderPage(drafts, next);
    }

    /// <summary>The service-line order page's cursor label: bound to the account, so a cursor never pages another list.</summary>
    private static string ServiceLineOrderOrdering(Guid companyAccountId) =>
        string.Create(CultureInfo.InvariantCulture, $"service-line-orders {companyAccountId:N}: createdAtUtc desc, id desc");

    /// <summary>
    /// The create's re-check after the counter read: the order versions and the active invoiced quantities are still those the
    /// service read (else a concurrent change), and every new quantity fits its cap (else the over-invoiced rule).
    /// </summary>
    private async Task RequireServiceLineGuardsAsync(IReadOnlyList<SalesServiceLineInvoiceGuardV1> guards,
        CancellationToken cancellationToken)
    {
        if (guards.Count == 0)
        {
            return;
        }

        foreach (var orderGuard in guards.GroupBy(guard => guard.SalesOrderId))
        {
            var orderId = orderGuard.Key;
            var versions = orderGuard.Select(guard => guard.OrderVersion).Distinct().ToArray();
            var stored = await dbContext.Drafts.AsNoTracking().Where(draft => draft.Id == orderId)
                .Select(draft => new { draft.Version, draft.State, draft.IsSubcontractService })
                .SingleOrDefaultAsync(cancellationToken);
            if (versions.Length != 1 || stored is null || stored.Version != versions[0])
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Sipariş, hizmet satırı okunduktan sonra değişti; hiçbir şey kaydedilmedi.");
            }

            // Issue #1189 ("Siparişin geri açılması gerekir"): a cancelled or closed order keeps what it invoiced and has no new
            // remainder — quantity a later rejection or cancellation released stays out of reach; a subcontract (fason) order is
            // never invoiced here. The store keeps this under the counter whatever cap the caller computed.
            if (stored.State != (int)SalesDraftState.Draft || stored.IsSubcontractService)
            {
                throw new SalesRuleException(SalesRuleCodes.InvoiceServiceLineOverInvoiced,
                    "Sipariş iptal edildi veya kapandı; hizmet satırının yeni faturalanabilir kalanı yok.");
            }
        }

        var held = await FindActiveServiceInvoicedQuantitiesAsync([.. guards.Select(guard => guard.SalesOrderLineId)], cancellationToken);
        foreach (var guard in guards)
        {
            var current = held.TryGetValue(guard.SalesOrderLineId, out var quantity) ? quantity : 0m;
            if (current != guard.PreviouslyInvoiced)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                    "Hizmet satırının faturalı miktarı okunduktan sonra değişti; hiçbir şey kaydedilmedi.");
            }

            if (guard.Quantity <= 0m || current + guard.Quantity > guard.Cap)
            {
                throw new SalesRuleException(SalesRuleCodes.InvoiceServiceLineOverInvoiced,
                    "Hizmet satırının faturalanmamış kalanı bu miktara yetmiyor.");
            }
        }
    }

    /// <summary>
    /// An order close or cancel of an order with service lines moves the invoice counter's version in its own save (the counter
    /// is created at 1 when the company has none yet, so a racing first invoice meets its key), then checks that what active
    /// invoices hold of each service line is still <paramref name="expected"/> (absent = zero).
    /// </summary>
    private async Task RequireServiceLinesStillInvoicedAsync(Guid companyId, SalesOrderDraft draft,
        IReadOnlyDictionary<Guid, decimal> expected, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var serviceLines = draft.ServiceLines;
        if (serviceLines.Count == 0)
        {
            return;
        }

        await MoveInvoiceCounterAsync(companyId, now, cancellationToken);
        var held = await FindActiveServiceInvoicedQuantitiesAsync([.. serviceLines.Select(line => line.Id)], cancellationToken);
        foreach (var line in serviceLines)
        {
            var current = held.TryGetValue(line.Id, out var quantity) ? quantity : 0m;
            var kept = expected.TryGetValue(line.Id, out var value) ? value : 0m;
            if (current != kept)
            {
                throw Refused(SalesDraftStoreCodes.ConcurrentChange,
                    "Hizmet satırının faturalı miktarı kapatma/iptal okunduktan sonra değişti; hiçbir şey kaydedilmedi.");
            }
        }
    }

    /// <summary>
    /// A quantity revision or a line revision that lowers or removes a service line (<paramref name="before"/>: each active service
    /// line's quantity as read) moves the invoice counter's version in its own save, then reads what active invoices hold of those
    /// lines: an active line below it, or a removed line that any invoice holds, is <c>sales_revision_below_invoiced</c> on that line
    /// (nothing is saved). A racing invoice create meets the counter (or the order's version), so the floor is never a stale sum.
    /// </summary>
    private async Task RequireServiceRevisionFloorAsync(Guid companyId, SalesOrderDraft draft, IReadOnlyDictionary<Guid, decimal> before,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var active = draft.Lines.ToDictionary(line => line.Id);
        var lowered = before.Where(item => !active.TryGetValue(item.Key, out var line) || line.Quantity.Value < item.Value)
            .Select(item => item.Key).ToArray();
        if (lowered.Length == 0)
        {
            return;
        }

        await MoveInvoiceCounterAsync(companyId, now, cancellationToken);
        var held = await FindActiveServiceInvoicedQuantitiesAsync(lowered, cancellationToken);
        foreach (var lineId in lowered.OrderBy(id => draft.AllLines.First(line => line.Id == id).LineNo))
        {
            var invoiced = held.TryGetValue(lineId, out var quantity) ? quantity : 0m;
            var remaining = active.TryGetValue(lineId, out var line) ? line.Quantity.Value : 0m;
            if (remaining < invoiced)
            {
                throw new SalesRuleException(SalesRuleCodes.RevisionBelowInvoiced,
                    "Hizmet satırı faturalanmış miktarının altına indirilemez ya da kaldırılamaz.", lineId);
            }
        }
    }

    /// <summary>Moves the company's invoice number counter version in this save (created at 1 when the company has none yet).</summary>
    private async Task MoveInvoiceCounterAsync(Guid companyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var counter = await dbContext.DocumentCounters.SingleOrDefaultAsync(row => row.Series == InvoiceSeries, cancellationToken);
        if (counter is null)
        {
            dbContext.DocumentCounters.Add(new DocumentCounterRow { CompanyId = companyId, Series = InvoiceSeries, Next = 1, Version = 1, UpdatedAtUtc = now });
        }
        else
        {
            counter.Version = checked(counter.Version + 1);
            counter.UpdatedAtUtc = now;
        }
    }

    private static string? InvoicedServiceLinesJson(CancellationFacts facts) => facts.InvoicedServiceLines is { Count: > 0 } items
        ? JsonSerializer.Serialize(items.Select(item => new StoredServiceLineQuantity(item.LineId,
            (item.Quantity / 1.000000000000000000000000000m).ToString(CultureInfo.InvariantCulture))), Json)
        : null;

    private static IReadOnlyList<ServiceLineInvoicedQuantity>? RestoreInvoicedServiceLines(string? json)
    {
        if (json is null)
        {
            return null;
        }

        var items = JsonSerializer.Deserialize<List<StoredServiceLineQuantity>>(json, Json)
            ?? throw new InvalidOperationException("Kayıtlı iptalin faturalı hizmet miktarları okunamadı.");
        return [.. items.Select(item => item is not null && item.LineId != Guid.Empty
                && decimal.TryParse(item.Quantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantity)
                && quantity > 0m
            ? new ServiceLineInvoicedQuantity(item.LineId, quantity)
            : throw new InvalidOperationException("Kayıtlı iptalin faturalı hizmet miktarı geçersiz."))];
    }

    private sealed record StoredServiceLineQuantity(Guid LineId, string Quantity);
}

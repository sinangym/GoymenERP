using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-043: answers <see cref="IPurchaseOrderAdvanceReadPortV1"/> over Purchasing's own company-filtered rows. Untracked, creates
/// nothing. A stored header without a document number or a currency (orders older than those facts) is Unavailable: Finance compares
/// the currency with the payment's, so it is never assumed to be the lira.
/// </summary>
internal sealed class PurchaseOrderAdvanceReadPort(PurchasingDbContext dbContext, ICompanyContext companyContext,
    ISettingsLineTaxResolverV1? lineTaxes = null)
    : IPurchaseOrderAdvanceReadPortV1
{
    public async Task<PurchaseOrderAdvanceAnswerV1> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireCompany(companyId);
        if (orderId == Guid.Empty)
        {
            return PurchaseOrderAdvanceAnswerV1.NotFound;
        }

        var order = await dbContext.Orders.AsNoTracking().Where(row => row.Id == orderId)
            .Select(row => new { row.CompanyId, row.Version, row.Status, row.DocumentNumber, row.SupplierPartyId, row.CompanyAccountId, row.CurrencyId, row.MoneyScale,
                row.EffectiveOn })
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null)
        {
            return await ReadServiceOrderAsync(companyId, orderId, cancellationToken);
        }

        PurchaseOrderAdvanceStateV1? state = (PurchaseOrderStatus)order.Status switch
        {
            PurchaseOrderStatus.Draft => PurchaseOrderAdvanceStateV1.NotApproved,
            PurchaseOrderStatus.Cancelled => PurchaseOrderAdvanceStateV1.Cancelled,
            PurchaseOrderStatus.Approved => PurchaseOrderAdvanceStateV1.Open,
            _ => null,
        };
        decimal? uninvoiced = null, held = null;
        IReadOnlyList<PurchaseOrderAdvanceHoldV1> holds = [];
        if (state is PurchaseOrderAdvanceStateV1.Open or PurchaseOrderAdvanceStateV1.Cancelled)
        {
            if (await ReadUninvoicedAsync(companyId, orderId, order.EffectiveOn, order.MoneyScale, cancellationToken) is not { } read)
            {
                return PurchaseOrderAdvanceAnswerV1.Unavailable;
            }

            // A cancellation ends only what was not accepted: goods received before it, and a bound service order, are still to be invoiced.
            if (state == PurchaseOrderAdvanceStateV1.Open || read.State == PurchaseOrderAdvanceStateV1.Open) (state, uninvoiced, holds, held) = read;
        }

        return Answer(companyId, orderId, order.CompanyId, order.Version, order.DocumentNumber, order.SupplierPartyId,
            order.CompanyAccountId, order.CurrencyId, state, uninvoiced, holds, held);
    }

    public async Task<IReadOnlyList<Guid>> WithParentOrdersAsync(Guid companyId, IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderIds);
        cancellationToken.ThrowIfCancellationRequested();
        RequireCompany(companyId);
        var given = orderIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (given.Length == 0)
        {
            return [];
        }

        var parents = await dbContext.OrderServiceMemberships.AsNoTracking()
            .Where(row => given.Contains(row.ServiceOrderId)).Select(row => row.OrderId).Distinct().ToListAsync(cancellationToken);
        return [.. given.Concat(parents).Distinct().Order()];
    }

    /// <summary>
    /// An approved or cancelled order's state and what is still to be invoiced (<see cref="PurchaseOrderUninvoiced"/>), over its own lines and the service
    /// orders bound to it. An order whose every line was closed, cancelled or returned with nothing accepted has nothing to invoice.
    /// Null: a bound service order cannot be read, so nothing is said about the order.
    /// </summary>
    private async Task<(PurchaseOrderAdvanceStateV1 State, decimal? Uninvoiced, IReadOnlyList<PurchaseOrderAdvanceHoldV1> Holds, decimal? Held)?> ReadUninvoicedAsync(Guid companyId, Guid orderId, DateOnly effectiveOn,
        int? moneyScale, CancellationToken cancellationToken)
    {
        var rows = await dbContext.OrderLines.AsNoTracking().Where(line => line.OrderId == orderId).ToListAsync(cancellationToken);
        var invoiced = await InvoicedAsync(
            dbContext.InvoiceReceiptBindings.Where(row => row.OrderId == orderId)
                .Select(row => new InvoicedShare { InvoiceId = row.InvoiceId, LineId = row.OrderLineId, Quantity = row.Quantity }),
            dbContext.InvoiceServiceLineBindings.Where(row => row.OrderId == orderId)
                .Select(row => new InvoicedShare { InvoiceId = row.InvoiceId, LineId = row.OrderLineId, Quantity = row.Quantity }), cancellationToken);
        var receipts = await dbContext.Acceptances.AsNoTracking().Where(row => row.OrderId == orderId).Select(row => row.AcceptanceId).ToArrayAsync(cancellationToken);
        var returns = await PurchaseReturnedGoodsSource.ReadAsync(dbContext, receipts, cancellationToken);
        var returnedUninvoiced = returns.Where(item => !item.ReplacementExpected).GroupBy(item => item.OrderLineId)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Uninvoiced ?? 0m));
        var lines = rows.Select(row => new PurchaseOrderUninvoicedLine(row.LineId, row.ParentLineId ?? row.LineId, row.IsService,
            row.Ordered + row.AcceptedExcess - row.Technical, row.Accepted, row.Cancelled, row.Closed, row.DefinitiveReturned,
            invoiced.GetValueOrDefault(row.LineId), row.UnitPrice is { } price
                ? new CommercialLinePriceInput(price, row.DiscountPercent, row.DiscountAmount, row.DeferralPercent, row.DeferralAmount) : null,
            returnedUninvoiced.GetValueOrDefault(row.LineId))).ToList();
        var members = await dbContext.OrderServiceMemberships.AsNoTracking().Where(row => row.OrderId == orderId)
            .Select(row => row.ServiceOrderId).Distinct().ToListAsync(cancellationToken);
        if (members.Count == 0 && !lines.Any(line => line.Accepted > 0m
            || line.Committed - line.Accepted - line.Cancelled - line.Closed - line.DefinitiveReturned > 0m))
        {
            return (PurchaseOrderAdvanceStateV1.NothingToInvoice, null, [], null);
        }

        var holds = await HoldsAsync(lines, receipts, returns, rows.ToDictionary(row => row.LineId, row => row.UnitId), cancellationToken);
        var remaining = PurchaseOrderUninvoiced.Remaining(lines).Select(item => item.GeneralLineId).ToHashSet();
        var taxes = await ProductTaxesAsync(companyId, rows.Where(row => remaining.Contains(row.LineId)).ToDictionary(row => row.LineId, row => row.ProductId),
            effectiveOn, cancellationToken);
        foreach (var member in members)
        {
            if (await ReadServiceStateAsync(companyId, member, cancellationToken) is not { Order: { } service })
            {
                return null;
            }

            lines.AddRange(await ServiceLinesAsync(service, cancellationToken));
            foreach (var line in service.Lines) taxes[line.LineId] = ServiceTax(line.Tax);
        }

        var (state, uninvoiced) = StateOf(lines, taxes, moneyScale);
        return (state, uninvoiced, holds, Held());

        // The amount that would not be missing if every return of unknown source had taken goods without an invoice.
        decimal? Held()
        {
            if (uninvoiced is not { } all || holds.Count == 0) return uninvoiced is null ? null : 0m;
            if (holds.Any(item => item.ReasonCode != PurchaseOrderAdvanceHoldReasonsV1.ReturnSourceUnknown)) return null;
            var named = holds.Select(item => item.SupplierReturnId).ToHashSet();
            var taken = returns.Where(item => named.Contains(item.ReturnId)).GroupBy(item => item.OrderLineId).ToDictionary(group => group.Key, group => group.Sum(item => item.Quantity));
            return all - PurchaseOrderUninvoiced.Payable([.. lines.Select(line => line with { ReturnedUninvoiced = line.ReturnedUninvoiced + taken.GetValueOrDefault(line.LineId) })],
                taxes, moneyScale!.Value);
        }
    }

    /// <summary>
    /// The Settings owner's rate of each line's product on the order's business date, as the order's totals use it (ALS-D74). A missing,
    /// refusing or failing owner leaves the rate unknown: the amount is then not known, and the order's state is answered all the same.
    /// </summary>
    private async Task<Dictionary<Guid, CommercialLineTaxInput>> ProductTaxesAsync(Guid companyId, IReadOnlyDictionary<Guid, Guid> productsByLine,
        DateOnly on, CancellationToken cancellationToken)
    {
        var byProduct = new Dictionary<Guid, CommercialLineTaxInput>();
        foreach (var productId in productsByLine.Values.Distinct())
        {
            var tax = CommercialLineTaxInput.VatNotComputable(PurchaseOrderTaxReasonsV1.TaxSourceUnavailable);
            try
            {
                if (lineTaxes is not null && await lineTaxes.ResolveAsync(productId, TaxBuyerSituationsV1.Normal, on, null, cancellationToken) is { } answer
                    && answer.CompanyId == companyId && (answer.ProductId is null || answer.ProductId == productId))
                    tax = PurchaseOrderLineTax.Of(answer);
            }
            catch (SettingsPrerequisiteException)
            {
                // Stays unknown.
            }

            byProduct[productId] = tax;
        }

        return productsByLine.ToDictionary(pair => pair.Key, pair => byProduct[pair.Value]);
    }

    /// <summary>The tax recorded on a service order's own line; a line without one has no known rate.</summary>
    private static CommercialLineTaxInput ServiceTax(PurchaseServiceTax? tax) => tax switch
    {
        null => CommercialLineTaxInput.VatNotComputable(PurchaseOrderTaxReasonsV1.TaxSourceUnavailable),
        { VatApplies: false } => CommercialLineTaxInput.Vat(0m, null),
        { VatPercent: { } vat, WithholdingApplies: false } => CommercialLineTaxInput.Vat(vat, null),
        { VatPercent: { } vat, WithholdingPercent: { } share } => CommercialLineTaxInput.Vat(vat, share / 100m),
        _ => CommercialLineTaxInput.VatNotComputable(PurchaseOrderTaxReasonsV1.TaxSourceInvalid),
    };

    private static (PurchaseOrderAdvanceStateV1, decimal?) StateOf(IReadOnlyCollection<PurchaseOrderUninvoicedLine> lines,
        IReadOnlyDictionary<Guid, CommercialLineTaxInput> taxes, int? moneyScale) =>
        PurchaseOrderUninvoiced.Complete(lines) ? (PurchaseOrderAdvanceStateV1.FullyInvoiced, null)
            : (PurchaseOrderAdvanceStateV1.Open, moneyScale is { } scale ? PurchaseOrderUninvoiced.Payable(lines, taxes, scale) : null);

    /// <summary>A service order's lines; a cancelled service order has nothing left to invoice.</summary>
    private async Task<IEnumerable<PurchaseOrderUninvoicedLine>> ServiceLinesAsync(PurchaseServiceOrderState service, CancellationToken cancellationToken)
    {
        if (service.Status == PurchaseServiceOrderStatus.Cancelled) return [];
        var invoiced = await InvoicedAsync(dbContext.ServiceInvoiceBindings.Where(row => row.OrderId == service.OrderId)
            .Select(row => new InvoicedShare { InvoiceId = row.InvoiceId, LineId = row.LineId, Quantity = row.Quantity }), null, cancellationToken);
        // A refused line is never bought, and a closed part (ALS-D167) is never delivered: neither waits for an invoice.
        return service.Lines.Where(line => !line.Rejected).Select(line => new PurchaseOrderUninvoicedLine(line.LineId, line.LineId, true, line.Quantity, 0m, 0m, line.ClosedQuantity, 0m,
            invoiced.GetValueOrDefault(line.LineId), line.UnitPrice is { } price ? new CommercialLinePriceInput(price) : null));
    }

    /// <summary>The quantity each line has on invoices whose newest revision counts (<see cref="PurchaseInvoiceRealizationRule"/>).</summary>
    private async Task<Dictionary<Guid, decimal>> InvoicedAsync(IQueryable<InvoicedShare> first, IQueryable<InvoicedShare>? second,
        CancellationToken cancellationToken)
    {
        var shares = await first.AsNoTracking().ToListAsync(cancellationToken);
        if (second is not null) shares.AddRange(await second.AsNoTracking().ToListAsync(cancellationToken));
        var invoices = shares.Select(share => share.InvoiceId).Distinct().ToArray();
        if (invoices.Length == 0) return [];
        var statuses = await dbContext.IncomingInvoiceRevisions.AsNoTracking().Where(row => invoices.Contains(row.InvoiceId))
            .Select(row => new { row.InvoiceId, row.Version, row.Status }).ToListAsync(cancellationToken);
        var final = statuses.GroupBy(row => row.InvoiceId)
            .Where(group => PurchaseInvoiceRealizationRule.CountsTowardRealization((PurchaseIncomingInvoiceStatus)group.MaxBy(row => row.Version)!.Status))
            .Select(group => group.Key).ToHashSet();
        return shares.Where(share => final.Contains(share.InvoiceId)).GroupBy(share => share.LineId)
            .ToDictionary(group => group.Key, group => group.Sum(share => share.Quantity));
    }

    /// <summary>
    /// The returns that hold the order open only because their record does not say enough: if this return had taken goods without an
    /// invoice, less would be missing one; or it was never deducted from the order although a received quantity still waits for an invoice.
    /// </summary>
    private async Task<IReadOnlyList<PurchaseOrderAdvanceHoldV1>> HoldsAsync(IReadOnlyList<PurchaseOrderUninvoicedLine> lines, Guid[] receipts,
        IReadOnlyList<PurchaseReturnedGoods> returns, IReadOnlyDictionary<Guid, Guid> units, CancellationToken cancellationToken)
    {
        var open = lines.Where(line => PurchaseOrderUninvoiced.Quantity(line) > 0m).ToDictionary(line => line.LineId);
        if (open.Count == 0 || receipts.Length == 0) return [];
        var unknown = returns.Where(item => item.Uninvoiced is null && !item.ReplacementExpected && open.TryGetValue(item.OrderLineId, out var line)
            && PurchaseOrderUninvoiced.Quantity(line with { ReturnedUninvoiced = line.ReturnedUninvoiced + item.Quantity }) < PurchaseOrderUninvoiced.Quantity(line))
            .Select(item => new PurchaseOrderAdvanceHoldV1(item.ReturnId, item.AcceptanceId, PurchaseOrderAdvanceHoldReasonsV1.ReturnSourceUnknown,
                item.Quantity, units.GetValueOrDefault(item.OrderLineId)));
        var adjusted = returns.Select(item => item.ReturnId).ToHashSet();
        var apart = (await PurchaseSupplierReturnPendingReadPort.ReadPortionsAsync(dbContext, receipts, cancellationToken))
            .Where(portion => !adjusted.Contains(portion.SupplierReturnId) && open.TryGetValue(portion.OrderLineId, out var line) && line.Accepted > 0m)
            .Select(portion => new PurchaseOrderAdvanceHoldV1(portion.SupplierReturnId, portion.GoodsAcceptanceId, PurchaseOrderAdvanceHoldReasonsV1.ReturnNotOnOrder,
                portion.Quantity, units.GetValueOrDefault(portion.OrderLineId)));
        return [.. unknown.Concat(apart).Distinct().OrderBy(item => item.SupplierReturnId)];
    }

    private sealed class InvoicedShare
    {
        public Guid InvoiceId { get; init; }
        public Guid LineId { get; init; }
        public decimal Quantity { get; init; }
    }

    private async Task<PurchaseOrderAdvanceAnswerV1> ReadServiceOrderAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken)
    {
        var (found, stored) = await ReadServiceStateAsync(companyId, orderId, cancellationToken);
        if (stored is not { } order)
        {
            return found ? PurchaseOrderAdvanceAnswerV1.Unavailable : PurchaseOrderAdvanceAnswerV1.NotFound;
        }

        PurchaseOrderAdvanceStateV1? state = order.Status switch
        {
            PurchaseServiceOrderStatus.Draft => PurchaseOrderAdvanceStateV1.NotApproved,
            PurchaseServiceOrderStatus.Cancelled => PurchaseOrderAdvanceStateV1.Cancelled,
            PurchaseServiceOrderStatus.Approved => PurchaseOrderAdvanceStateV1.Open,
            _ => null,
        };
        decimal? uninvoiced = null;
        if (state == PurchaseOrderAdvanceStateV1.Open)
        {
            (state, uninvoiced) = StateOf([.. await ServiceLinesAsync(order, cancellationToken)],
                order.Lines.ToDictionary(line => line.LineId, line => ServiceTax(line.Tax)), order.Money.Scale);
        }

        return Answer(companyId, orderId, order.CompanyId, order.Version, order.DocumentNumber, order.SupplierPartyId,
            order.CompanyAccountId, order.Money.CurrencyId, state, uninvoiced);
    }

    /// <summary>Found false: unknown, or another company's order hidden by the tenant filter. Found without an order: it cannot be read.</summary>
    private async Task<(bool Found, PurchaseServiceOrderState? Order)> ReadServiceStateAsync(Guid companyId, Guid orderId,
        CancellationToken cancellationToken)
    {
        var revision = await (from header in dbContext.ServiceOrders.AsNoTracking()
            join stored in dbContext.ServiceOrderRevisions.AsNoTracking() on new { header.CompanyId, header.OrderId, header.Version }
                equals new { stored.CompanyId, stored.OrderId, stored.Version } into revisions
            from current in revisions.DefaultIfEmpty()
            where header.OrderId == orderId
            select new { header.CompanyId, header.Version, SnapshotJson = (string?)current.SnapshotJson }).SingleOrDefaultAsync(cancellationToken);
        if (revision is null)
        {
            return (false, null);
        }

        PurchaseServiceOrderState order;
        try
        {
            order = PurchaseServiceOrderStoreV1.Restore(revision.SnapshotJson ?? "null");
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            return (true, null);
        }

        return (true, order.OrderId == orderId && order.CompanyId == companyId && revision.CompanyId == companyId
            && order.Version == revision.Version ? order : null);
    }

    private static PurchaseOrderAdvanceAnswerV1 Answer(Guid companyId, Guid orderId, Guid storedCompanyId, long version,
        string? documentNumber, Guid supplierPartyId, Guid companyAccountId, Guid? currencyId, PurchaseOrderAdvanceStateV1? state,
        decimal? uninvoiced, IReadOnlyList<PurchaseOrderAdvanceHoldV1>? holds = null, decimal? held = null) =>
        storedCompanyId != companyId || version < 1 || string.IsNullOrWhiteSpace(documentNumber) || supplierPartyId == Guid.Empty
            || companyAccountId == Guid.Empty || currencyId is not { } currency || currency == Guid.Empty || state is not { } known
            ? PurchaseOrderAdvanceAnswerV1.Unavailable
            : new(PurchaseOrderAdvanceOutcomeV1.Found, new(companyId, orderId, version, documentNumber, supplierPartyId, companyAccountId,
                currency, known, uninvoiced, known == PurchaseOrderAdvanceStateV1.Open && holds is { Count: > 0 } ? holds : null,
                known == PurchaseOrderAdvanceStateV1.Open ? held : null));

    private void RequireCompany(Guid companyId)
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyContext.CompanyId != companyId)
        {
            // Deny-first: without the caller's resolved company, or for another company, there is no tenant filter to read under.
            throw new InvalidOperationException("Avans siparişi yalnız çözümlenmiş şirket bağlamında okunur.");
        }
    }
}

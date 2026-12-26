using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>
/// AG-031 part 5 (ALS-D140, ALS-D141): the lines of the service orders bound to a mixed order are decided like its own service lines. The
/// order knows only which service orders are its members, so the caller gives their current states for one command; without them every
/// line decision of a mixed order is refused. A decision counts for the service order version its approver saw; an approval also while
/// nothing but the prices of that document's other lines changed since (ALS-D165).
/// <para>
/// A mixed order is not approved by its last line decision: the order's own approval command checks the service sources and writes all
/// documents in one save, once every line is decided (<see cref="AreLinesDecided"/>). ALS-D164: whoever may approve orders completes it,
/// except its preparer; somebody who approved one of its lines too. Completing gives no line an approval it lacks.
/// </para>
/// </summary>
public sealed partial class PurchaseOrder
{
    private IReadOnlyList<PurchaseServiceOrderState>? boundServiceOrders;
    private PurchaseServiceOrderState[] serviceOrderHistory = [];

    /// <summary>
    /// Gives the current states of exactly this order's member service orders and, with <paramref name="history"/>, their recorded earlier
    /// versions: who prepared one of them, or that one was approved, still counts. Never stored.
    /// </summary>
    public void BindServiceOrderLines(IReadOnlyList<PurchaseServiceOrderState> services, IReadOnlyList<PurchaseServiceOrderState>? history = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Count != serviceMemberships.Count || services.Any(item => item is null || item.CompanyId != CompanyId)
            || !services.Select(item => item.OrderId).ToHashSet().SetEquals(serviceMemberships.Select(item => item.ServiceOrderId)))
            throw new ArgumentException("Hizmet belgeleri siparişin üyelikleriyle uyuşmuyor.", nameof(services));
        foreach (var service in services) PurchaseServiceOrder.Validate(service);
        var ids = services.SelectMany(item => item.Lines).Select(line => line.LineId).Concat(lines.Select(line => line.Id)).ToArray();
        if (ids.Distinct().Count() != ids.Length) throw new ArgumentException("Satır kimliği siparişte tekrarlı.", nameof(services));
        boundServiceOrders = [.. services];
        serviceOrderHistory = [.. history ?? [], .. services];
    }

    /// <summary>Every line that needs a decision, the bound service orders' lines after the order's own.</summary>
    public IReadOnlyList<PurchaseOrderApprovalLine> ApprovalLines() =>
    [
        .. lines.Where(line => line.Kind == PurchaseOrderLineKind.General)
            .Select(line => new PurchaseOrderApprovalLine(line.Id, line.IsService, line.ApprovalKind, line.DepartmentId, line.IsDropped, null)),
        .. (boundServiceOrders ?? []).SelectMany(service => service.Lines.Select(line =>
        {
            var choice = lineClassifications.LastOrDefault(item => item.LineId == line.LineId && item.Service?.ServiceOrderId == service.OrderId);
            return new PurchaseOrderApprovalLine(line.LineId, true, choice?.Kind, choice?.DepartmentId,
                line.Rejected, new(service.OrderId, service.Version, PreparedBy: service.PreparedBy));
        })),
    ];

    public PurchaseOrderApprovalLine? FindApprovalLine(Guid lineId) => ApprovalLines().SingleOrDefault(item => item.Id == lineId);

    /// <summary>Every line is decided and at least one is approved.</summary>
    public bool AreLinesDecided(PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId)
    {
        RequireServiceOrdersBound();
        var all = ApprovalLines();
        return all.All(line => IsDecided(line, limits, functionalCurrencyId, null)) && all.Any(line => !line.IsDropped && !IsLineRejected(line));
    }

    /// <summary>The lines of one service order that the order's approval drops, the whole of a refused subcontract document included.</summary>
    public IReadOnlyList<Guid> RejectedServiceLineIds(PurchaseServiceOrderState service)
    {
        ArgumentNullException.ThrowIfNull(service);
        return [.. service.Lines.Where(line => !line.Rejected && IsLineRejected(new(line.LineId, true, null, null, false, new(service.OrderId, service.Version))))
            .Select(line => line.LineId)];
    }

    /// <summary>The decisions that count for <paramref name="line"/>: for a service line those on the version it has now, and the approvals
    /// of an earlier one that says the same about the line.</summary>
    public PurchaseOrderLineDecision[] DecisionsOn(PurchaseOrderApprovalLine line) => [.. lineDecisions.Where(item => item.LineId == line.Id
        && item.Service?.ServiceOrderId == line.Service?.ServiceOrderId && (item.Service?.ServiceOrderVersion == line.Service?.ServiceOrderVersion
            || (item.Approved && OnlyOtherPricesChanged(line, item.Service!.ServiceOrderVersion))))];

    /// <summary>
    /// ALS-D165: from the version the approver saw to the present one, every recorded version has this line at the same price and differs
    /// only in other lines' prices or in what was accepted. A version that is not known here is not taken as unchanged.
    /// </summary>
    private bool OnlyOtherPricesChanged(PurchaseOrderApprovalLine line, long seenVersion)
    {
        var own = line.Service!;
        var versions = serviceOrderHistory.Where(item => item.OrderId == own.ServiceOrderId && item.Version >= seenVersion && item.Version <= own.ServiceOrderVersion)
            .DistinctBy(item => item.Version).ToArray();
        if (seenVersion > own.ServiceOrderVersion || versions.Length != own.ServiceOrderVersion - seenVersion + 1) return false;
        var seen = versions.Single(item => item.Version == seenVersion);
        return versions.All(item => item.Kind == seen.Kind && item.SupplierPartyId == seen.SupplierPartyId && item.CompanyAccountId == seen.CompanyAccountId
            && item.BusinessDate == seen.BusinessDate && item.Money == seen.Money && item.Materials.SequenceEqual(seen.Materials)
            && item.ExpectedOutputs.SequenceEqual(seen.ExpectedOutputs) && item.Lines.Select(Seen).SequenceEqual(seen.Lines.Select(Seen)));

        // The price and the refusal are compared on the approved line alone.
        PurchaseServiceLine Seen(PurchaseServiceLine item) => item.LineId == line.Id
            ? item with { AcceptedQuantity = 0m, ClosedQuantity = 0m, PricedBy = null }
            : item with { AcceptedQuantity = 0m, ClosedQuantity = 0m, PricedBy = null, UnitPrice = null, Rejected = false };
    }

    /// <summary>The version the bound service order had at <paramref name="at"/>.</summary>
    public long? ServiceOrderVersionAt(Guid serviceOrderId, DateTimeOffset at) => serviceOrderHistory
        .Where(item => item.OrderId == serviceOrderId && item.UpdatedAtUtc <= at).Max(item => (long?)item.Version);

    /// <summary>Whether a refusal that counts now drops the line: its own, or the one that dropped its whole subcontract document.</summary>
    public bool IsRejected(PurchaseOrderApprovalLine line) => IsLineRejected(line);

    private bool IsLineRejected(PurchaseOrderApprovalLine line) => DecisionsOn(line).Any(item => !item.Approved)
        || (line.Service is { } own && lineDecisions.Any(item => !item.Approved && item.Service is { WholeDocument: true } refused
            && refused.ServiceOrderId == own.ServiceOrderId && refused.ServiceOrderVersion == own.ServiceOrderVersion));

    /// <summary>Whether the refusal of <paramref name="rejecting"/> also drops <paramref name="line"/>.</summary>
    private bool SharesFate(PurchaseOrderApprovalLine line, PurchaseOrderApprovalLine? rejecting) => rejecting is not null
        && (line.Id == rejecting.Id || (rejecting.Service is { } refused && line.Service?.ServiceOrderId == refused.ServiceOrderId
            && IsSubcontract(refused.ServiceOrderId)));

    public bool RefusalDropsWholeDocument(PurchaseOrderApprovalLine line) => line?.Service is { } service && IsSubcontract(service.ServiceOrderId);

    /// <summary>
    /// Everybody who prepared or revised what the approver of <paramref name="line"/> decides: the order, its earlier preparers and, for a
    /// service line, every recorded version of that service order. ALS-D165: also everybody who ever entered this line's price, a price
    /// somebody else changed again included. None of them decides the line (ALS-D155).
    /// </summary>
    public IReadOnlyList<string> AuthorsOf(PurchaseOrderApprovalLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        IEnumerable<string?> people = [PreparedBy, .. servicePriceRevisions.SelectMany(item => new[] { item.PreviousPreparer, item.PreparedBy }),
            .. SupplierRevisions.SelectMany(item => new[] { item.PreviousPreparer, item.PreparedBy })];
        if (line.Service is { } own)
            people = people.Concat(serviceOrderHistory.Where(item => item.OrderId == own.ServiceOrderId)
                .SelectMany(item => item.Lines.Select(entry => entry.Tax?.Change?.ChangedBy).Prepend(item.PreparedBy)
                    .Append(item.Lines.SingleOrDefault(entry => entry.LineId == line.Id)?.PricedBy)));
        else
            people = people.Concat(supplierRevisionPrices.Where(item => item.LineId == line.Id).Select(item => item.RecordedBy))
                .Concat(orderRevisions.Where(item => item.Plan.Prices.Any(price => price.LineId == line.Id)
                    || item.Plan.Certificates?.Any(certificate => certificate.LineId == line.Id) == true).Select(item => item.RequestedBy));
        return [.. people.OfType<string>().Distinct(StringComparer.Ordinal)];
    }

    /// <summary>ASSUMPTION-ALSD165-1: while the order has one approval, that approval is every line's approval, so nobody who prepared or priced
    /// any of its lines gives it. A mixed order needs its service orders and their history bound.</summary>
    public IReadOnlyList<string> Authors() => [.. ApprovalLines().Where(line => !line.IsDropped).SelectMany(AuthorsOf).Distinct(StringComparer.Ordinal)];

    /// <summary>Refuses a draft's one approval by one of its <see cref="Authors"/>; every other state is the approval's own refusal.</summary>
    public void RequireNotOneOfItsAuthors(string actor)
    {
        if (Status == PurchaseOrderStatus.Draft && Rejection is null && Authors().Contains(actor, StringComparer.Ordinal))
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderSameActor, "Siparişin bir satırını hazırlayan veya fiyatını değiştiren kişi siparişi onaylayamaz.");
    }

    private void RequireNotAuthor(PurchaseOrderApprovalLine line, string actor)
    {
        if (AuthorsOf(line).Any(author => PurchaseActor.Same(author, actor)))
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderSameActor,
                "Siparişi veya bağlı hizmet belgesini hazırlayan ya da revize eden kişi satırına karar veremez (görev ayrılığı).");
    }

    // ALS-D158: see PurchaseServiceOrder.ApproveWithRejectedLines.
    private bool IsSubcontract(Guid serviceOrderId) =>
        boundServiceOrders?.Single(item => item.OrderId == serviceOrderId).Kind == PurchaseServiceOrderKind.OwnMaterialSubcontract;

    /// <summary>ALS-D158: a service that was approved once (a revision reopened it) may have been sent out, and one with an acceptance was performed; neither is dropped here.</summary>
    private void RequireRejectable(PurchaseOrderApprovalLine line)
    {
        if (line.Service is not { } own) return;
        var service = boundServiceOrders!.Single(item => item.OrderId == own.ServiceOrderId);
        if (service.Acceptances.Count != 0 || service.PriceRevision > 0
            || serviceOrderHistory.Any(item => item.OrderId == own.ServiceOrderId && item.Status != PurchaseServiceOrderStatus.Draft))
            throw new PurchasingRuleException(PurchasingRuleCodes.LineServiceStarted, "Başlamış veya önceden onaylanmış hizmet satırı burada reddedilemez.");
    }

    private decimal? LineAmountOf(PurchaseOrderApprovalLine line)
    {
        if (Money is null) return null;
        if (line.Service is not { } own)
        {
            var goods = lines.Single(item => item.Id == line.Id);
            return goods.Price?.LineAmount(goods.Quantity.Value, Money);
        }

        var service = boundServiceOrders!.Single(item => item.OrderId == own.ServiceOrderId).Lines.Single(item => item.LineId == line.Id);
        return service.UnitPrice is { } price ? new PurchaseOrderLinePrice(price, service.UnitId).LineAmount(service.Quantity, Money) : null;
    }

    private void RequireServiceOrdersBound()
    {
        if (serviceMemberships.Count != 0 && boundServiceOrders is null)
            throw new PurchasingRuleException(ServiceMembershipUnavailable, "Karma siparişin hizmet belgeleri okunmadan satırına karar verilmez.");
    }
}

using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>One line of a joint closure as it stood: ordered, delivered and what the closure gives up. The goods line names no service order.</summary>
public sealed record PurchaseJointClosureLine(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ServiceOrderId, Guid LineId, Guid UnitId,
    decimal Ordered, decimal Accepted, decimal Closing);

/// <summary>What the person picked. <paramref name="NoLinkedLine"/> is their statement that nothing on the other side belongs to it.</summary>
public sealed record PurchaseJointClosureSelection(Guid? GoodsLineId, IReadOnlyCollection<Guid> ServiceLineIds, bool NoLinkedLine);

/// <param name="OrderRevisionNo">The revision of the order the person saw; an order revised since, also to another supplier, is another order to close.</param>
public sealed record PurchaseJointClosurePlan(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseJointClosureLine? Goods,
    IReadOnlyList<PurchaseJointClosureLine> Services, bool NoLinkedLine, int OrderRevisionNo)
{
    /// <summary>The same lines with the same balances; a delivery between the proposal and the approval makes it another closure.</summary>
    public bool SameAs(PurchaseJointClosurePlan other) => other is not null && Goods == other.Goods && NoLinkedLine == other.NoLinkedLine
        && Services.SequenceEqual(other.Services);

    public PurchaseJointClosureSelection Selection() => new(Goods?.LineId, [.. Services.Select(line => line.LineId)], NoLinkedLine);
}

/// <summary>
/// ALS-D167: goods and the service bought for them on one order (sac + dilme) give up what will not come together. Each side closes only
/// its own undelivered part: 10 t + 10 t with 6 t received and 4 t cut closes 4 t and 6 t, and the received, uncut 2 t stay where they are.
/// The order holds no link between a goods line and a service line, so the person names it and another person approves it; nothing is guessed.
/// </summary>
public static class PurchaseJointClosure
{
    /// <summary>The order carries bound service orders, so a goods line of it is closed only by this command.</summary>
    public const string Required = "purchasing_joint_closure_required";

    /// <summary>A joint closure is not taken back line by line: the service document it closed with would stay closed.</summary>
    public const string NotReopened = "purchasing_joint_closure_not_reopened";
    public const string NothingSelected = "purchasing_joint_closure_nothing_selected";
    public const string LineNotOpen = "purchasing_joint_closure_line_not_open";
    public const string OtherSideOpen = "purchasing_joint_closure_other_side_open";
    public const string AlreadyPending = "purchasing_joint_closure_pending";
    public const string NotPending = "purchasing_joint_closure_not_pending";
    public const string BalanceChanged = "purchasing_joint_closure_balance_changed";
    public const string SamePerson = "purchasing_joint_closure_same_person";
    public const string MaterialUnreturned = "purchasing_joint_closure_material_unreturned";
    public const string MaterialUnknown = "purchasing_joint_closure_material_unknown";
    public const int ReasonMaximumLength = 1000;

    /// <summary>The goods lines something is still expected on. A service line of the order itself has no goods to go with it.</summary>
    public static IReadOnlyList<PurchaseOrderLine> OpenGoods(PurchaseOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return [.. order.Lines.Where(line => line is { Kind: PurchaseOrderLineKind.General, IsService: false, IsClosed: false } && !line.RemainingQuantity.IsZero)];
    }

    public static IReadOnlyList<(PurchaseServiceOrderState Order, PurchaseServiceLine Line)> OpenServices(IEnumerable<PurchaseServiceOrderState> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return [.. services.Where(order => order.Status != PurchaseServiceOrderStatus.Cancelled)
            .SelectMany(order => order.Lines.Where(line => line.Remaining > 0m).Select(line => (order, line)))];
    }

    /// <summary>One open line on each side is offered as picked; with more on either side the person has to say which belong together.</summary>
    public static bool IsSuggested(PurchaseOrder order, IReadOnlyCollection<PurchaseServiceOrderState> services) =>
        OpenGoods(order).Count == 1 && OpenServices(services).Count == 1;

    public static PurchaseJointClosurePlan Plan(PurchaseOrder order, IReadOnlyCollection<PurchaseServiceOrderState> services,
        PurchaseJointClosureSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (order.Status != PurchaseOrderStatus.Approved)
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNotApproved, "Yalnız onaylı siparişin satırları kapatılır.");
        if (selection.GoodsLineId is null && selection.ServiceLineIds.Count == 0)
            throw new PurchasingRuleException(NothingSelected, "Kapatılacak satır seçilmedi.");
        var goods = OpenGoods(order); var work = OpenServices(services);
        var line = selection.GoodsLineId is { } goodsId ? goods.SingleOrDefault(item => item.Id == goodsId) ?? throw NotOpen() : null;
        var picked = work.Where(item => selection.ServiceLineIds.Contains(item.Line.LineId)).ToArray();
        // A document that waits for its own approval keeps its lines: only what was approved is given up.
        if (selection.ServiceLineIds.Distinct().Count() != selection.ServiceLineIds.Count || picked.Length != selection.ServiceLineIds.Count
            || picked.Any(item => item.Order.Status != PurchaseServiceOrderStatus.Approved)) throw NotOpen();
        var oneSided = line is null ? goods.Count > 0 : picked.Length == 0 && work.Count > 0;
        if (oneSided && !selection.NoLinkedLine)
            throw new PurchasingRuleException(OtherSideOpen, "Siparişte kalanı açık bağlı satır olabilir; onu da seçin ya da bağlı satır olmadığını belirtin.");
        return new(line is null ? null : new(null, line.Id, line.UnitId, line.Quantity.Value, line.AcceptedQuantity.Value, line.RemainingQuantity.Value),
            [.. picked.OrderBy(item => item.Order.OrderId).ThenBy(item => item.Line.LineId).Select(item => new PurchaseJointClosureLine(item.Order.OrderId,
                item.Line.LineId, item.Line.UnitId, item.Line.Quantity, item.Line.AcceptedQuantity, item.Line.Remaining))], oneSided, order.RevisionNo);

        static PurchasingRuleException NotOpen() => new(LineNotOpen, "Seçilen satırın kapatılacak kalanı yok.");
    }

    /// <summary>The proposal compared with the revision and the balances of the moment; any difference, even one that makes it impossible, is a change.</summary>
    public static bool StillHolds(PurchaseJointClosurePlan plan, PurchaseOrder order, IReadOnlyCollection<PurchaseServiceOrderState> services)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!order.IsStillRevision(plan.OrderRevisionNo)) return false;
        try { return Plan(order, services, plan.Selection()).SameAs(plan); }
        catch (PurchasingRuleException) { return false; }
    }

    public static string RequireReason(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= ReasonMaximumLength
        ? reason.Trim() : throw new ArgumentException("Gerekçe zorunludur.");
}

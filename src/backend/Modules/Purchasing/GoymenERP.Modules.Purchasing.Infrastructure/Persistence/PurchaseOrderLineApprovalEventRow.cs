using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-031 (ALS-D140, ALS-D141): one recorded line-approval step at the order version it produced — the preparer's choice of a line's kind
/// (<see cref="Decision"/> false) or one approver's decision. Replayed when the order is rebuilt. Append only: never updated, never deleted.
/// A line of the order and a line of a service order bound to it are stored in two tables; one order version is in one of them.
/// </summary>
internal abstract class PurchaseOrderLineApprovalStepRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }
    public long OrderVersionAfter { get; set; }
    public Guid LineId { get; set; }
    public bool Decision { get; set; }
    public int Kind { get; set; }
    public Guid? DepartmentId { get; set; }
    public int? Step { get; set; }
    public bool? Approved { get; set; }
    public int? Outcome { get; set; }
    public string? Reason { get; set; }

    /// <summary>The order's preparer when the step was recorded: a decision is never the preparer's, a choice always is.</summary>
    public string PreparedBy { get; set; } = "";
    public string RecordedBy { get; set; } = "";
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = "";

    internal static PurchaseOrderLineApprovalStepRow Of(PurchaseOrder order, string correlationId)
    {
        var decision = order.LineDecisionHistory.SingleOrDefault(item => item.OrderVersionAfter == order.Version);
        var choice = order.LineClassifications.SingleOrDefault(item => item.OrderVersionAfter == order.Version);
        if ((decision is null) == (choice is null)) throw new InvalidOperationException("Satır onayı komutu tam olarak bir adım kaydeder.");
        PurchaseOrderLineApprovalStepRow row = (decision is null ? choice!.Service : decision.Service) is { } service
            ? new PurchaseOrderServiceLineApprovalEventRow
            {
                ServiceOrderId = service.ServiceOrderId, ServiceOrderVersion = service.ServiceOrderVersion, WholeDocument = service.WholeDocument,
                ServicePreparedBy = service.PreparedBy,
            }
            : new PurchaseOrderLineApprovalEventRow();
        row.CompanyId = order.CompanyId;
        row.OrderId = order.Id;
        row.OrderVersionAfter = order.Version;
        row.LineId = decision?.LineId ?? choice!.LineId;
        row.Decision = decision is not null;
        row.Kind = (int)(decision?.Kind ?? choice!.Kind);
        row.DepartmentId = decision is null ? choice!.DepartmentId : decision.DepartmentId;
        row.Step = (int?)decision?.Step;
        row.Approved = decision?.Approved;
        row.Outcome = (int?)decision?.Outcome;
        row.Reason = decision?.Reason;
        row.PreparedBy = order.PreparedBy ?? throw new InvalidOperationException("Satır onayı hazırlayanı bilinmeyen siparişte kaydedilmez.");
        row.RecordedBy = decision?.DecidedBy ?? choice!.ClassifiedBy;
        row.RecordedAtUtc = decision?.DecidedAtUtc ?? choice!.ClassifiedAtUtc;
        row.CorrelationId = correlationId;
        return row;
    }

    /// <summary>Replays the step through the domain; anything the stored row says differently is a corrupt history.</summary>
    internal void Replay(PurchaseOrder order)
    {
        if (CompanyId != order.CompanyId || OrderId != order.Id || order.PreparedBy != PreparedBy)
            throw new InvalidOperationException("Kayıtlı satır onayı başka bir siparişe veya hazırlayana ait.");
        if (Decision)
        {
            if (Step is not { } step || Approved is not { } approved || Outcome is not { } outcome || order.Status != PurchaseOrderStatus.Draft
                || !MatchesLine(order))
                throw new InvalidOperationException("Kayıtlı satır kararı yeniden kurulan satırla uyuşmuyor.");
            order.RecordLineDecision(new(OrderVersionAfter, LineId, (PurchaseOrderLineApprovalKind)Kind, DepartmentId,
                (PurchaseOrderLineApprovalStep)step, approved, RecordedBy, RecordedAtUtc, Reason, (PurchaseOrderLineDecisionOutcome)outcome, ServiceLine));
        }
        else
        {
            ReplayChoice(order);
        }

        if (order.Version != OrderVersionAfter) throw new InvalidOperationException("Kayıtlı satır onayı sipariş sürümünde ardışık değil.");
    }

    protected abstract PurchaseOrderServiceLineRef? ServiceLine { get; }
    protected abstract bool MatchesLine(PurchaseOrder order);
    protected abstract void ReplayChoice(PurchaseOrder order);
}

/// <summary>A step on a line of the order itself.</summary>
internal sealed class PurchaseOrderLineApprovalEventRow : PurchaseOrderLineApprovalStepRow
{
    protected override PurchaseOrderServiceLineRef? ServiceLine => null;

    protected override bool MatchesLine(PurchaseOrder order) => order.Lines.SingleOrDefault(item => item.Id == LineId) is { } line
        && (line.IsService ? (int?)line.ApprovalKind : (int)PurchaseOrderLineApprovalKind.Stock) == Kind && line.DepartmentId == DepartmentId;

    protected override void ReplayChoice(PurchaseOrder order) =>
        order.ClassifyLine(order.Version, LineId, (PurchaseOrderLineApprovalKind)Kind, DepartmentId, RecordedBy, RecordedAtUtc);
}

/// <summary>
/// A step on a line of a service order bound to the order, with the version of that document its approver saw. The document itself is not
/// read when the order is rebuilt: the membership says which lines it has, and the order's approval receipt what was dropped.
/// </summary>
internal sealed class PurchaseOrderServiceLineApprovalEventRow : PurchaseOrderLineApprovalStepRow
{
    public Guid ServiceOrderId { get; set; }
    public long ServiceOrderVersion { get; set; }

    /// <summary>ALS-D158: this refusal dropped the whole own-material subcontract document.</summary>
    public bool WholeDocument { get; set; }

    /// <summary>Who prepared that version of the service order: never the person who decided its line.</summary>
    public string ServicePreparedBy { get; set; } = "";

    protected override PurchaseOrderServiceLineRef ServiceLine => new(ServiceOrderId, ServiceOrderVersion, WholeDocument, ServicePreparedBy);

    protected override bool MatchesLine(PurchaseOrder order) => IsMemberLine(order)
        && order.LineClassifications.LastOrDefault(item => item.LineId == LineId && item.Service?.ServiceOrderId == ServiceOrderId) is { } choice
        && (int)choice.Kind == Kind && choice.DepartmentId == DepartmentId;

    protected override void ReplayChoice(PurchaseOrder order)
    {
        if (order.Status != PurchaseOrderStatus.Draft || RecordedBy != PreparedBy || WholeDocument || !IsMemberLine(order))
            throw new InvalidOperationException("Kayıtlı hizmet satırı türü siparişle uyuşmuyor.");
        order.RecordClassification(new(OrderVersionAfter, LineId, (PurchaseOrderLineApprovalKind)Kind, DepartmentId, RecordedBy, RecordedAtUtc, ServiceLine));
    }

    private bool IsMemberLine(PurchaseOrder order) =>
        order.ServiceMemberships.SingleOrDefault(item => item.ServiceOrderId == ServiceOrderId)?.LineIds.Contains(LineId) == true;
}

using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>AG-031 (ALS-D140, ALS-D136): the approvers' names of an order's lines. Registered only; no grant, role or seed carries them.
/// A stock line keeps <see cref="PurchasingPermissionManifestV1.OrdersApprove"/>.</summary>
public static class PurchaseOrderLineApprovalPermissionNamesV1
{
    /// <summary>The responsible person of a department decides that department's lines; the person is the company's setting.</summary>
    public const string ApproveDepartment = "purchasing.orders.lines.approve-department";

    /// <summary>The general manager's step of every investment line and of a department line above the limit, and the second
    /// manager's step of an investment line above the upper limit (the second manager is the company's setting).</summary>
    public const string ApproveInvestment = "purchasing.orders.lines.approve-investment";
}

/// <summary>
/// One company's line approval setting. <see cref="Enabled"/> false (also when never published) keeps ALS-D129: the whole order has one
/// approval. Limits, departments and people are entered by the company; a missing one stops the line that needs it, it is never guessed.
/// <see cref="InvestmentApproverIds"/> are the people who may take the investment steps now and <see cref="GeneralManagerIds"/> the general
/// managers among them, from the identity owner and not the setting; null while the rule is off.
/// </summary>
public sealed record PurchaseOrderLineApprovalPolicyV1(Guid CompanyId, long Version, bool Enabled, PurchaseOrderLineApprovalLimits? Limits,
    string? SecondManagerId, IReadOnlyDictionary<Guid, string> DepartmentResponsibles, IReadOnlyDictionary<Guid, string>? DepartmentNames = null,
    IReadOnlyCollection<string>? GeneralManagerIds = null, IReadOnlyCollection<string>? InvestmentApproverIds = null)
{
    public static PurchaseOrderLineApprovalPolicyV1 Disabled(Guid companyId) => new(companyId, 0, false, null, null, new Dictionary<Guid, string>());
}

/// <summary>The host's read of the company's setting. A failed read is an exception and never reads as "disabled".</summary>
public interface IPurchaseOrderLineApprovalPolicyPortV1
{
    Task<PurchaseOrderLineApprovalPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>POST …/orders/{id}/lines/{lineId}/approval-kind — the preparer says what a service or expense line buys (ALS-D141).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ClassifyPurchaseOrderLineRequest(string ExpectedVersion, string Kind, Guid? DepartmentId);

/// <summary>
/// POST …/orders/{id}/lines/{lineId}/decision — one approval step of one line. Kind and step are what the approver saw; they choose the
/// permission, and a line that is of another kind or waits for another step refuses them. A rejection carries its reason.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecidePurchaseOrderLineRequest(string ExpectedVersion, string Kind, string Step, bool Approved, string? Reason);

public sealed record PurchaseOrderLineDecisionView(string OrderVersion, string Step, bool Approved, string DecidedBy, DateTimeOffset DecidedAtUtc,
    string? Reason, bool Current,
    // ALS-D158: this refusal dropped the whole own-material subcontract document, not only the line.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DroppedWholeDocument = false);

/// <summary><see cref="Status"/>: Waiting, Approved, Rejected, or Blocked with the refusal's code in <see cref="BlockedBy"/>. Waiting with
/// a code there (ALS-D160): nobody independent is left for the step; the line is not in error.</summary>
public sealed record PurchaseOrderLineApprovalView(Guid LineId, string? Kind, Guid? DepartmentId, string Status, string? NextStep,
    string? BlockedBy, IReadOnlyList<PurchaseOrderLineDecisionView> Decisions,
    // The bound service order the line belongs to; absent on the order's own lines.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ServiceOrderId = null);

/// <summary>GET …/orders/{id}/line-approvals. Not enabled: the order has one approval and <see cref="Lines"/> shows only recorded history.
/// <see cref="ReadyToComplete"/>: every line of an order with bound service orders is decided and someone other than its preparer has to
/// complete it with the order's approval. <see cref="Departments"/>: the names a department line can be given and is shown with, by name;
/// never who is responsible. Absent while not enabled.</summary>
public sealed record PurchaseOrderLineApprovalsView(Guid CompanyId, Guid OrderId, string OrderVersion, bool Enabled,
    IReadOnlyList<PurchaseOrderLineApprovalView> Lines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ReadyToComplete = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseApprovalDepartmentView>? Departments = null);

public sealed record PurchaseApprovalDepartmentView(Guid DepartmentId, string Name);

public static class PurchaseOrderLineApprovalJsonV1
{
    public static ClassifyPurchaseOrderLineRequest ReadClassify(string json)
    {
        var request = Read<ClassifyPurchaseOrderLineRequest>(json);
        PurchasingJson.RequireVersionShape(request.ExpectedVersion);
        _ = Parse<PurchaseOrderLineApprovalKind>(request.Kind);
        return request;
    }

    public static DecidePurchaseOrderLineRequest ReadDecide(string json)
    {
        var request = Read<DecidePurchaseOrderLineRequest>(json);
        PurchasingJson.RequireVersionShape(request.ExpectedVersion);
        _ = Parse<PurchaseOrderLineApprovalKind>(request.Kind);
        _ = Parse<PurchaseOrderLineApprovalStep>(request.Step);
        return request;
    }

    /// <summary>The exact member name; a number, another casing or an unknown name is a malformed request.</summary>
    internal static T Parse<T>(string? text) where T : struct, Enum =>
        Enum.GetNames<T>().Contains(text, StringComparer.Ordinal) ? Enum.Parse<T>(text!) : throw new JsonException("Invalid value.");

    private static T Read<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request body is required.");
}

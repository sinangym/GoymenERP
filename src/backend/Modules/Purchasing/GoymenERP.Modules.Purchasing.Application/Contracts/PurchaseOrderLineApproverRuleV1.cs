using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// ALS-D155, ALS-D160: the ONE place that says which person may take a step of a line, read by the decision and by the approvals inbox. The
/// step's permission, "never the preparer" and "never the same person twice" are checked besides it. A department line up to the limit has
/// one approval and above it two (the domain's rule); who gives them:
/// <list type="bullet">
/// <item>the first: the department's responsible person; a general manager when that person prepared or revised the document;</item>
/// <item>the second: a general manager; the second manager when a general manager gave the first (above, or the responsible person is one)
/// or prepared or revised the document.</item>
/// </list>
/// An investment line's first approval is a general manager's and the one above its upper limit the second manager's. A second manager who is
/// also a general manager never takes a first approval that leaves the second one to themselves: the line would wait for ever. Up to the
/// limit, the limit included, no second one is needed and they may take it.
/// Nobody else steps in: when each of them prepared the document or approved already, the line waits (<see cref="NobodyLeft"/>).
/// </summary>
public static class PurchaseOrderLineApproverRuleV1
{
    public static PurchaseOrderLineApproverAnswerV1 Of(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalStep step,
        PurchaseOrderLineApprovalPolicyV1 policy, string actor)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(policy);
        return (PurchaseOrderLineWorkStepV1.KindOf(line), step) switch
        {
            (PurchaseOrderLineApprovalKind.Department, PurchaseOrderLineApprovalStep.Owner) => IsAuthor(order, line, Responsible(line, policy))
                ? KeptForTheSecond(order, line, policy, actor) ? Refused : AnyManager(policy, actor)
                : Named(Responsible(line, policy), "departmentId", actor),
            (PurchaseOrderLineApprovalKind.Department, PurchaseOrderLineApprovalStep.GeneralManager) when ManagerTookPart(order, line, policy) =>
                Named(policy.SecondManagerId, "secondManager", actor),
            (_, PurchaseOrderLineApprovalStep.SecondManager) => Named(policy.SecondManagerId, "secondManager", actor),
            (PurchaseOrderLineApprovalKind.Investment, PurchaseOrderLineApprovalStep.GeneralManager) when KeptForTheSecond(order, line, policy, actor) => Refused,
            (_, PurchaseOrderLineApprovalStep.GeneralManager) => AnyManager(policy, actor),
            _ => Allowed,
        };
    }

    /// <summary>
    /// The step has its people, but each of them prepared the document or approved the line already. ALS-D160: that is not an error, the line
    /// waits and says why; no authority follows from it.
    /// Holders of the department and stock permissions are not known here; only a step whose people are known is answered.
    /// </summary>
    public static bool NobodyLeft(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalStep step,
        PurchaseOrderLineApprovalPolicyV1 policy)
    {
        var people = (PurchaseOrderLineWorkStepV1.KindOf(line), step) switch
        {
            (PurchaseOrderLineApprovalKind.Department, PurchaseOrderLineApprovalStep.Owner) => [.. policy.DepartmentResponsibles.Values, .. policy.GeneralManagerIds ?? []],
            (_, PurchaseOrderLineApprovalStep.SecondManager) => policy.SecondManagerId is { } second ? [second] : null,
            (_, PurchaseOrderLineApprovalStep.GeneralManager) => policy.InvestmentApproverIds,
            _ => null,
        };
        IReadOnlyList<string> spent = [.. order.AuthorsOf(line), .. order.DecisionsOn(line).Select(item => item.DecidedBy)];
        return people is { Count: > 0 } && Of(order, line, step, policy, string.Empty) is { UndefinedField: null }
            && !people.Any(person => Of(order, line, step, policy, person).MayDecide && !spent.Any(item => Same(item, person)));
    }

    /// <summary>The actor is the second manager and the line will need the second approval, which is then theirs alone.</summary>
    private static bool KeptForTheSecond(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy, string actor) =>
        Same(policy.SecondManagerId, actor)
            && order.NeedsSecondLineApproval(line.Id, policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira);

    /// <summary>A general manager gives the first approval or wrote the document, so the second approval is the second manager's.</summary>
    private static bool ManagerTookPart(PurchaseOrder order, PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy) =>
        Responsible(line, policy) is var person && (IsAuthor(order, line, person)
            || policy.GeneralManagerIds?.Any(item => Same(item, person) || IsAuthor(order, line, item)) == true);

    private static string? Responsible(PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalPolicyV1 policy) =>
        policy.DepartmentResponsibles.GetValueOrDefault(line.DepartmentId ?? Guid.Empty);

    private static bool IsAuthor(PurchaseOrder order, PurchaseOrderApprovalLine line, string? person) =>
        !string.IsNullOrWhiteSpace(person) && order.AuthorsOf(line).Any(author => Same(author, person));

    /// <summary>A general manager's step is a general manager's, not every holder's of the investment permission.</summary>
    private static PurchaseOrderLineApproverAnswerV1 AnyManager(PurchaseOrderLineApprovalPolicyV1 policy, string actor) =>
        policy.GeneralManagerIds is not { Count: > 0 } managers ? new(false, "generalManager") : managers.Any(item => Same(item, actor)) ? Allowed : Refused;

    private static PurchaseOrderLineApproverAnswerV1 Named(string? person, string field, string actor) =>
        string.IsNullOrWhiteSpace(person) ? new(false, field) : Same(person, actor) ? Allowed : Refused;

    private static bool Same(string? left, string? right) => PurchaseActor.Same(left, right);

    private static readonly PurchaseOrderLineApproverAnswerV1 Allowed = new(true);
    private static readonly PurchaseOrderLineApproverAnswerV1 Refused = new(false);
}

/// <summary><see cref="UndefinedField"/>: nobody is named for the step yet, whoever asks.</summary>
public sealed record PurchaseOrderLineApproverAnswerV1(bool MayDecide, string? UndefinedField = null);

using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>AG-031: one approval step of one purchase order line, decided by the Purchasing owner's own command. The item is the line;
/// the step comes from the inbox kind, the order and the line's kind from the owner's item.</summary>
public sealed partial class WorkDecisionHostV1
{
    // A property, not a field: the shared kind list is built in another part of this class, whose static fields may be set first.
    private static IEnumerable<string> PurchaseOrderLineKinds => PurchaseOrderLineWorkStepV1.All.Select(step => step.WorkKind);

    private async Task<WorkDecisionResultV1> DecidePurchaseOrderLineAsync(string kind, Guid id, WorkDecisionRequestV1 request, string key,
        WorkApprovalDecisionSnapshotV1 snapshot, CancellationToken token)
    {
        var step = PurchaseOrderLineWorkStepV1.All.Single(item => item.WorkKind == kind);
        if (purchasing is null || snapshot.Item.Rules is not [{ } rule, ..] || PurchaseOrderLineWorkStepV1.KindOfRule(rule.RuleCode) is not { } lineKind
            || snapshot.Item.References.SingleOrDefault(item => item.Role == PurchaseOrderLineWorkStepV1.OrderRole)?.RecordId is not { } orderId)
            throw new WorkDecisionException(503);
        try
        {
            var answer = await purchasing.DecideOrderLineAsync(orderId, id,
                new(request.ExpectedVersion, lineKind.ToString(), step.Step.ToString(), request.Approve, request.Approve ? null : request.Reason),
                new(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow), token);
            if (answer.Detail.Order.Id != orderId || answer.Detail.Order.CompanyId != snapshot.CompanyId) throw new WorkDecisionException(503);
            return new(snapshot.CompanyId, kind, id, answer.Detail.Order.Status, answer.IsReplay, answer.OriginalCorrelationId);
        }
        catch (PurchasingServiceException error)
        { throw new WorkDecisionException(error.Status, error.Code, error.IsReplay, error.OriginalCorrelationId); }
    }
}

using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// KLN-D130: the stored rejection/resubmission steps of one order (<see cref="PurchaseOrderRow.ApprovalReturnHistoryJson"/>). The
/// rebuild replays each step through the domain's own rules at the version it produced, so a rejection still needs a Draft, a reason
/// and a rejecter other than the preparer, and a resubmission still needs the mark and the preparer.
/// </summary>
internal static class PurchaseOrderApprovalReturnHistory
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static PurchaseOrderApprovalReturn[] Read(PurchaseOrderRow row)
    {
        var history = Parse(row.ApprovalReturnHistoryJson);
        if ((row.RejectedBy is not null && history.Length == 0)
            || history.Where((item, index) => index > 0 && item.OrderVersionAfter <= history[index - 1].OrderVersionAfter).Any()
            || history.Any(item => item.OrderVersionAfter > row.Version))
            throw new InvalidOperationException("Sipariş ret geçmişi siparişle uyuşmuyor.");
        return history;
    }

    internal static PurchaseOrderApprovalReturn[] Parse(string? json)
    {
        if (json is null) return [];
        PurchaseOrderApprovalReturn[] history;
        try
        {
            history = JsonSerializer.Deserialize<PurchaseOrderApprovalReturn[]>(json, Json)
                ?? throw new InvalidOperationException("Sipariş ret geçmişi boş.");
        }
        catch (JsonException exception) { throw new InvalidOperationException("Sipariş ret geçmişi bozuk.", exception); }

        if (history.Length == 0 || history.Any(item => item is null || item.OrderVersionAfter < 2 || string.IsNullOrWhiteSpace(item.RecordedBy)
                || item.RecordedAtUtc.Offset != TimeSpan.Zero
                || item.Kind switch
                {
                    PurchaseOrderApprovalReturnKind.Rejected => string.IsNullOrWhiteSpace(item.Reason),
                    PurchaseOrderApprovalReturnKind.Resubmitted => item.Reason is not null,
                    _ => true,
                }))
            throw new InvalidOperationException("Sipariş ret geçmişi geçersiz.");
        return history;
    }

    internal static string? Write(PurchaseOrder order) =>
        order.ApprovalReturns.Count == 0 ? null : JsonSerializer.Serialize(order.ApprovalReturns.ToArray(), Json);

    /// <summary>Replays one stored step at exactly the version it produced.</summary>
    internal static void Replay(PurchaseOrder order, PurchaseOrderApprovalReturn step)
    {
        if (step.OrderVersionAfter != checked(order.Version + 1))
            throw new InvalidOperationException("Sipariş ret geçmişi sürümde ardışık değil.");
        if (step.Kind == PurchaseOrderApprovalReturnKind.Rejected)
            order.Reject(order.Version, step.RecordedBy, step.Reason, step.RecordedAtUtc);
        else
            order.Resubmit(order.Version, step.RecordedBy, step.RecordedAtUtc);
        if (order.Version != step.OrderVersionAfter || order.ApprovalReturns[^1] != step)
            throw new InvalidOperationException("Sipariş ret geçmişi yeniden kurulan adımla uyuşmuyor.");
    }
}

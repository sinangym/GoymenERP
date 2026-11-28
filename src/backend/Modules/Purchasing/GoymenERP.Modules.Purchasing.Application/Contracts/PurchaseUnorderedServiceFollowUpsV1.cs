namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>Current company service acceptances awaiting the one independent native control.
/// Derived owner information only: no new approval kind, assigned task, SLA or invented department relationship.</summary>
public sealed record PurchaseUnorderedServiceFollowUpV1(Guid AcceptanceId, Guid AcceptanceLineId, string AcceptanceVersion,
    Guid ServiceTypeId, string ServiceTypeVersion, Guid UnitId, string Quantity, DateTimeOffset OccurredAtUtc);
public sealed record PurchaseUnorderedServiceFollowUpPageV1(Guid CompanyId, IReadOnlyList<PurchaseUnorderedServiceFollowUpV1> Items, string? NextCursor);
public interface IPurchaseUnorderedServiceFollowUpReadV1
{
    Task<PurchaseUnorderedServiceFollowUpPageV1> ListMineAsync(string? cursor, CancellationToken token = default);
}

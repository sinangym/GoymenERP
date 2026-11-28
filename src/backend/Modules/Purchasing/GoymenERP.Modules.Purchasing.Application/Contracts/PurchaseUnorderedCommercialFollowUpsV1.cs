namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>Derived owner work, not an approval kind, assigned task, notification receipt or SLA.
/// Only identities/versions of a genuine pending native commercial control leave the owner.</summary>
public sealed record PurchaseUnorderedCommercialFollowUpItemV1(Guid InvoiceId, Guid InvoiceLineId, string InvoiceVersion,
    int InvoiceLineNumber, string InvoiceNumber, Guid AcceptanceId, Guid AcceptanceLineId, string AcceptanceVersion,
    DateTimeOffset RecordedAtUtc);
public sealed record PurchaseUnorderedCommercialFollowUpPageV1(Guid CompanyId,
    IReadOnlyList<PurchaseUnorderedCommercialFollowUpItemV1> Items, string? NextCursor);
public interface IPurchaseUnorderedCommercialFollowUpReadV1
{
    Task<PurchaseUnorderedCommercialFollowUpPageV1> ListMineAsync(string? cursor, CancellationToken token = default);
}

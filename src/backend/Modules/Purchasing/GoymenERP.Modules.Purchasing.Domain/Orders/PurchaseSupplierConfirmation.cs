namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>ALS-D13: immutable human confirmation evidence, not an order approval or a stock/financial event.</summary>
public sealed record PurchaseSupplierConfirmation(Guid Id, Guid CompanyId, Guid OrderId, long OrderVersion,
    Guid SupplierPartyId, Guid DocumentId, int DocumentVersion, string DocumentSha256, Guid? DraftAnswerId,
    string? DraftAnswerSha256, string RecordedBy, DateTimeOffset RecordedAtUtc)
{
    public bool IsValid() => Id != Guid.Empty && CompanyId != Guid.Empty && OrderId != Guid.Empty && OrderVersion > 0
        && SupplierPartyId != Guid.Empty && DocumentId != Guid.Empty && DocumentVersion > 0 && Hash(DocumentSha256)
        && (DraftAnswerId is null && DraftAnswerSha256 is null || DraftAnswerId is { } answer && answer != Guid.Empty && Hash(DraftAnswerSha256))
        && RecordedBy is { Length: > 0 and <= 128 } && RecordedBy == RecordedBy.Trim() && !RecordedBy.Any(char.IsControl)
        && RecordedAtUtc != default && RecordedAtUtc.Offset == TimeSpan.Zero;
    private static bool Hash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

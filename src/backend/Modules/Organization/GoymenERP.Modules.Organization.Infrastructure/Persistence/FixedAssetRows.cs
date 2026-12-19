using GoymenERP.Modules.Organization.Domain.Common;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// One fixed asset card of a company (İP-15 / FNS-D146, FNS-D153; insert-only). The number and its sequence are given by the
/// system when the card is opened and never change; everything else lives in <see cref="FixedAssetVersionRow"/>.
/// </summary>
internal sealed class FixedAssetRow : ICompanyOwnedRecord
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public int Sequence { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>One immutable version of a card (insert-only). The latest version is the card in force.</summary>
internal sealed class FixedAssetVersionRow : ICompanyOwnedRecord
{
    public Guid CompanyId { get; set; }
    public Guid FixedAssetId { get; set; }
    public long Version { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public Guid? ClassId { get; set; }
    public string? Custodian { get; set; }
    public string? SerialNumber { get; set; }
    public string? MikroCode { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateOnly? AcquiredOn { get; set; }
    public string? AcquisitionAmountText { get; set; }
    public Guid? AcquisitionCurrencyId { get; set; }
    public string? AcquisitionCurrencyCode { get; set; }
    public Guid? MoneyProfileId { get; set; }
    public long? MoneyProfileVersion { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>A card with its latest version, as the reads return it.</summary>
internal sealed record FixedAssetSnapshot(FixedAssetRow Card, FixedAssetVersionRow? Latest);

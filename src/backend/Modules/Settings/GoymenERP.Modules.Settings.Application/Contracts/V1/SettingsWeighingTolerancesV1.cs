namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// The company's scale-weight percents of a sales shipment, one versioned value each. The three decided rates are in force as
/// version 0 until one is recorded; a band has no start value and stays empty until it is recorded. They are changed with <see cref="SettingsSalesPolicyPermissionManifestV1.DeliveryToleranceManage"/>
/// (ASSUMPTION: same subject and same holders as the sales delivery tolerance, SAT-D355; no new name is opened).
/// <list type="bullet">
/// <item><b>excess-approval</b> 0.5 (SAT-D344): kilograms above the system stock wait for approval at or above it.</item>
/// <item><b>shortfall-approval</b> 3 (SAT-D531): a shipment further below its reserved kilograms waits for a second person.</item>
/// <item><b>residue-approval</b> 0.5 (SAT-D532): kilograms a label kept without a piece, below this share of what its last shipment
/// booked out, are approved together; at or above it one by one.</item>
/// <item><b>band-warning / band-approval / band-block</b> (DEC-STK-009): theoretical against scale weight; recorded and reported only
/// (SAT-D324). Their values are still open (OPEN-004), so none is assumed here.</item>
/// </list>
/// </summary>
public static class SettingsWeighingToleranceLimitsV1
{
    public const string ExcessApproval = "excess-approval";
    public const string ShortfallApproval = "shortfall-approval";
    public const string ResidueApproval = "residue-approval";
    public const string BandWarning = "band-warning";
    public const string BandApproval = "band-approval";
    public const string BandBlock = "band-block";

    public static IReadOnlyList<(string Name, string Key, decimal? DecidedDefault)> Percents { get; } =
    [
        (ExcessApproval, CompanyPolicyKeysV1.WeighingExcessApproval, 0.5m),
        (ShortfallApproval, CompanyPolicyKeysV1.WeighingShortfallApproval, 3m),
        (ResidueApproval, CompanyPolicyKeysV1.WeighingResidueApproval, 0.5m),
        (BandWarning, CompanyPolicyKeysV1.WeighingBandWarning, null),
        (BandApproval, CompanyPolicyKeysV1.WeighingBandApproval, null),
        (BandBlock, CompanyPolicyKeysV1.WeighingBandBlock, null),
    ];

    /// <summary>The shortfall rate may be zero (every shortfall then waits) and so may the residue rate (each residue is then approved alone).
    /// Logistics reads any other zero as no value.</summary>
    public static bool MayBeZero(string name) => name is ShortfallApproval or ResidueApproval;

    /// <summary>The recorded bands rise: warning, approval, block.</summary>
    public static bool IsBand(string name) => name is BandWarning or BandApproval or BandBlock;
}

/// <summary>The percents in force; a band that was never recorded is null. Consumer reads require company access, not editor authority.</summary>
public sealed record SettingsWeighingTolerancesV1(Guid CompanyId, decimal ExcessApprovalPercent, decimal ShortfallApprovalPercent,
    decimal? BandWarningPercent, decimal? BandApprovalPercent, decimal? BandBlockPercent, decimal ResidueApprovalPercent = 0m);

public interface ISettingsWeighingToleranceProviderV1
{
    Task<SettingsWeighingTolerancesV1> GetWeighingTolerancesAsync(Guid companyId, CancellationToken cancellationToken = default);
}

public sealed record RecordWeighingToleranceRequestV1(string? ExpectedVersion, string? Percent, string? Reason);
public sealed record WeighingToleranceVersionViewV1(string Version, string Percent, string RecordedBy, DateTimeOffset RecordedAtUtc, string Reason);
public sealed record WeighingToleranceViewV1(string Name, string? Percent, string Version, IReadOnlyList<WeighingToleranceVersionViewV1> Versions);
public sealed record WeighingTolerancesViewV1(Guid CompanyId, IReadOnlyList<WeighingToleranceViewV1> Percents);

public interface ISettingsWeighingToleranceAdministrationV1
{
    Task<WeighingTolerancesViewV1> GetWeighingTolerancesAsync(CancellationToken cancellationToken = default);
    Task<CompanyPolicyCommandResultV1> RecordWeighingToleranceAsync(string name, RecordWeighingToleranceRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

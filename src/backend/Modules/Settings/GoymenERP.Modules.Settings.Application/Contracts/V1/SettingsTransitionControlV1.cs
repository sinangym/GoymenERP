namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// İP-08 / M3 (YOL-D58, YOL-D64, YOL-D87; P33-13, P33-15, D96-3; SINAN-CEVAP #1189 7871442056 and 7884088731): the
/// per company × reconciliation group "ERP'de yazma açık / durduruldu" switches and the separate automatic-stop setting,
/// kept as keys of the company policy registry (insert-only, versioned, audited). A stop is MANUAL and covers only the
/// group whose reconciliation differs (cari, banka, kasa, stok); every other group, the ledger and the commercial documents
/// stay open. The automatic stop exists as a setting that starts OFF. No record of a group's switch means that group's
/// writes stay open exactly as before this slice (backward compatible); no record of the automatic-stop setting means off.
/// </summary>
public static class SettingsTransitionPermissionsV1
{
    /// <summary>
    /// Reads the switches and their history, stops or restarts a group, and turns the automatic stop on or off. Registered
    /// only; granted to no role (NEEDS-SINAN #1189 7884088731: which role stops/starts). Company-wide only; not Critical.
    /// </summary>
    public const string StopManage = GoymenERP.BuildingBlocks.Security.ErpPermissions.SettingsTransitionStopManage;
}

/// <summary>
/// The reconciliation groups a stop covers. The values are the M1 sub-ledger kinds (<c>AccountingSubledgerKindsV1</c>:
/// Party, Bank, Cash, Stock); a test keeps the two lists equal.
/// </summary>
public static class TransitionGroupsV1
{
    public const string Party = "Party";
    public const string Bank = "Bank";
    public const string Cash = "Cash";
    public const string Stock = "Stock";

    public static IReadOnlyList<string> All { get; } = [Party, Bank, Cash, Stock];

    /// <summary>The policy key of a group's switch, or null for an unknown group (exact, case-sensitive).</summary>
    public static string? Key(string? group) => group switch
    {
        Party => CompanyPolicyKeysV1.TransitionGroupActiveParty,
        Bank => CompanyPolicyKeysV1.TransitionGroupActiveBank,
        Cash => CompanyPolicyKeysV1.TransitionGroupActiveCash,
        Stock => CompanyPolicyKeysV1.TransitionGroupActiveStock,
        _ => null,
    };
}

public static class TransitionProblemCodesV1
{
    /// <summary>
    /// 423: a write of a stopped reconciliation group is refused before it reaches its module (nothing is recorded, the
    /// Idempotency-Key is not consumed). The problem's <c>groups</c> extension names the stopped group(s). Reads stay open.
    /// </summary>
    public const string GroupStopped = "transition_group_stopped";
}

public enum TransitionGroupStateV1
{
    /// <summary>Nothing recorded: the group's writes are open as before this slice.</summary>
    NotRecorded = 0,
    Active = 1,
    Stopped = 2,
}

public sealed record RecordTransitionGroupRequestV1(string? ExpectedVersion, bool? Active, string? Reason);

public sealed record RecordTransitionAutoStopRequestV1(string? ExpectedVersion, bool? Enabled, string? Reason);

/// <summary>One recorded version; <see cref="RecordedBy"/> is the user id, or the automatic-stop actor for an automatic stop.</summary>
public sealed record TransitionSwitchVersionViewV1(
    string Version,
    bool Value,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string Reason);

/// <summary>One group: its state, whether its writes are open, its version and history newest first (who, when, why).</summary>
public sealed record TransitionGroupViewV1(
    string Group,
    TransitionGroupStateV1 State,
    bool Open,
    string Version,
    IReadOnlyList<TransitionSwitchVersionViewV1> Versions);

/// <summary>The read model: every group in <see cref="TransitionGroupsV1.All"/> order and the automatic-stop setting.</summary>
public sealed record TransitionControlViewV1(
    Guid CompanyId,
    IReadOnlyList<TransitionGroupViewV1> Groups,
    bool AutoStopEnabled,
    string AutoStopVersion,
    IReadOnlyList<TransitionSwitchVersionViewV1> AutoStopVersions);

/// <summary>The K3 administration: permission, expected version, Idempotency-Key, mandatory reason, one audit per change.</summary>
public interface ISettingsTransitionControlAdministrationV1
{
    Task<TransitionControlViewV1> GetTransitionControlAsync(CancellationToken cancellationToken = default);

    /// <summary>An unknown <paramref name="group"/> is <c>settings_company_policy_request_invalid</c> (nothing stored).</summary>
    Task<CompanyPolicyCommandResultV1> RecordTransitionGroupAsync(string group, RecordTransitionGroupRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);

    Task<CompanyPolicyCommandResultV1> RecordTransitionAutoStopAsync(RecordTransitionAutoStopRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

public sealed record SettingsTransitionGroupStateV1(string Group, TransitionGroupStateV1 State, long Version)
{
    public bool Stopped => State == TransitionGroupStateV1.Stopped;
}

/// <summary>The switches as the write guard reads them: one entry per group in <see cref="TransitionGroupsV1.All"/> order.</summary>
public sealed record SettingsTransitionGroupsV1(Guid CompanyId, IReadOnlyList<SettingsTransitionGroupStateV1> Groups)
{
    public IReadOnlyList<string> StoppedAmong(IEnumerable<string> groups) =>
        Groups.Where(state => state.Stopped && groups.Contains(state.Group, StringComparer.Ordinal))
            .Select(state => state.Group).ToArray();
}

/// <summary>
/// The write guard's read port: no authority of its own (it serves every caller of a guarded write in the server-resolved
/// company). Fails with <see cref="SettingsPrerequisiteException"/> (<c>settings_access_denied</c>,
/// <c>settings_provider_unavailable</c>, <c>settings_profile_invalid</c>).
/// </summary>
public interface ISettingsTransitionGroupProviderV1
{
    Task<SettingsTransitionGroupsV1> GetGroupsAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>The reconciliation difference the automatic stop acts on (owner evidence; nothing is recomputed here).</summary>
public sealed record TransitionReconciliationDifferenceV1(
    Guid CompanyId,
    DateOnly AsOf,
    IReadOnlyList<string> DifferentGroups,
    string EvidenceSourceId,
    string EvidenceSourceVersion);

/// <summary>
/// Called by the host when a reconciliation report shows a difference. With the setting off (the default), for a report not
/// dated the company's business day, or for a reader without <see cref="SettingsTransitionPermissionsV1.StopManage"/>
/// (company-wide), it records nothing and answers an empty list. Otherwise it records one "stopped" version as the system
/// (<see cref="AutomaticActorId"/>) for every DIFFERENT group not already stopped, with the evidence in the reason, and
/// answers those groups; the person who opened the report is the observer, not the actor.
/// </summary>
public interface ISettingsTransitionAutoStopV1
{
    public const string AutomaticActorId = "system:transition-auto-stop";

    Task<IReadOnlyList<string>> OnReconciliationDifferenceAsync(TransitionReconciliationDifferenceV1 difference,
        string correlationId, string? causationActorId, CancellationToken cancellationToken = default);
}

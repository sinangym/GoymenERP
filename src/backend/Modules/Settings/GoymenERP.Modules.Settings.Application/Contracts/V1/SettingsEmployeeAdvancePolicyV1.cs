namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// İP-15 3b-1: the employee advance policy — the
/// currency, the amount limit and the number of days an advance may stay open. Recorded in the company policy registry
/// (B-13) as insert-only versions under <see cref="CompanyPolicyKeysV1.FinanceEmployeeAdvancePolicy"/>. Nothing is seeded:
/// until a version is recorded the policy is missing, an advance can be saved as a draft but cannot be approved, and the
/// approval screen names the missing setting. Values are never fixed in code, seed or tests.
/// </summary>
public static class SettingsEmployeeAdvancePolicyPermissionsV1
{
    /// <summary>Records the advance policy. Registered only: company-wide, not Critical, granted to no role (human gate).</summary>
    public const string Manage = "settings.employee-advance-policy.manage";
}

public static class SettingsEmployeeAdvancePolicyLimitsV1
{
    /// <summary>Input range only (one day up to a year); the decided value lives in the recorded version.</summary>
    public const int MaximumOpenDays = 366;
    public const int AmountMaximumLength = 64;
}

/// <summary>What the policy owner answers: the recorded policy, its absence, or that it cannot answer (fail closed).</summary>
public enum SettingsEmployeeAdvancePolicyOutcomeV1
{
    Available = 1,
    Missing = 2,
    Unavailable = 3,
}

/// <summary>
/// The policy in force. <c>Limit</c> is a positive plain decimal text in the policy currency (no rounding);
/// <c>OpenDays</c> is whole days ≥ 1. All three are present when <c>Outcome</c> is Available, none otherwise.
/// </summary>
public sealed record SettingsEmployeeAdvancePolicyReadV1(
    SettingsEmployeeAdvancePolicyOutcomeV1 Outcome,
    Guid? CurrencyId,
    string? Limit,
    int? OpenDays,
    long Version);

/// <summary>The read port Finance asks before approving an advance and when listing overdue balances.</summary>
public interface ISettingsEmployeeAdvancePolicyProviderV1
{
    Task<SettingsEmployeeAdvancePolicyReadV1> GetEmployeeAdvancePolicyAsync(Guid companyId, CancellationToken cancellationToken = default);
}

public sealed record EmployeeAdvancePolicyVersionViewV1(string Version, Guid CurrencyId, string Limit, int OpenDays,
    string RecordedBy, DateTimeOffset RecordedAtUtc, string Reason);

/// <summary>
/// The Settings screen's view: the current version ("0" when none is recorded), the history, newest first, and the
/// currencies the policy may name (the Settings currency catalog; the screen never lists its own).
/// </summary>
public sealed record EmployeeAdvancePolicyViewV1(Guid CompanyId, Guid? CurrencyId, string? Limit, int? OpenDays, string Version,
    IReadOnlyList<EmployeeAdvancePolicyVersionViewV1> History, IReadOnlyList<MoneyCurrencyCandidateV1> Currencies);

public sealed record RecordEmployeeAdvancePolicyRequestV1(string ExpectedVersion, Guid? CurrencyId, string? Limit, int? OpenDays,
    string Reason);

public interface ISettingsEmployeeAdvancePolicyAdministrationV1
{
    Task<EmployeeAdvancePolicyViewV1> GetEmployeeAdvancePolicyAsync(CancellationToken cancellationToken = default);

    Task<CompanyPolicyCommandResultV1> RecordEmployeeAdvancePolicyAsync(RecordEmployeeAdvancePolicyRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default);
}

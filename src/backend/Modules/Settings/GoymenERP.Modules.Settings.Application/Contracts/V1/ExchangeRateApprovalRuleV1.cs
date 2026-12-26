using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>The duties that give the independent second approval of a manual rate. A duty is a published setting, not a role.</summary>
public static class ExchangeRateApprovalDutyNamesV1
{
    /// <summary>The finance manager duty: approves every manual rate this person did not enter or change.</summary>
    public const string Finance = "Finance";

    /// <summary>The general manager duty: approves a manual rate the finance duty's person entered or changed.</summary>
    public const string General = "General";
}

public static class ExchangeRateApprovalSituationsV1
{
    public const string AwaitingApproval = "AwaitingApproval";
    public const string NoIndependentApprover = "NoIndependentApprover";
    public const string DutiesNotDefined = "DutiesNotDefined";
}

/// <summary>Who must give the approval, or why nobody can.</summary>
public sealed record ExchangeRateApproverV1(string Situation, string? Duty, Guid? UserId);

/// <summary>
/// Who may publish the approval duties (KLN-D162): only the person who holds the general manager duty for good. The holder of a temporary
/// assignment may not, so nobody extends their own. Before the first record nobody may: the first setup is started by one person and
/// approved by another (<see cref="ExchangeRateDutiesSetupRuleV1"/>). The permission is still required; the code knows no role. Pure.
/// </summary>
public static class ExchangeRateApprovalDutyPublisherRuleV1
{
    /// <param name="permanentGeneral">The general duty's person of the last permanent version; null only while nothing was ever published.</param>
    public static bool MayPublish(string? actorId, Guid? permanentGeneral) =>
        permanentGeneral is { } holder && ExchangeRateApprovalRuleV1.IsPerson(actorId, holder);

    /// <summary>The publisher may not take the finance duty: that is a wider authority of their own. Keeping it is not taking it.</summary>
    public static bool TakesFinanceDuty(string? actorId, Guid? permanentFinance, Guid newFinance) =>
        ExchangeRateApprovalRuleV1.IsPerson(actorId, newFinance)
        && !(permanentFinance is { } holder && ExchangeRateApprovalRuleV1.IsPerson(actorId, holder));
}

/// <summary>
/// FNS-D298: the first setup of the approval duties and their recovery are started by one person and approved by another. The starter
/// names neither themselves as the finance nor as the general approver; the decider neither started it nor is named in it. A recovery
/// is open only while the permanent general duty's person has a closed account; for an absence the temporary assignment is the way. Pure.
/// </summary>
public static class ExchangeRateDutiesSetupRuleV1
{
    public static string? OpenKind(long latestVersion, bool permanentGeneralAccountClosed) =>
        latestVersion == 0 ? ExchangeRateDutiesSetupKindsV1.Initial
            : permanentGeneralAccountClosed ? ExchangeRateDutiesSetupKindsV1.Recovery : null;

    public static bool MayStart(string? actorId, Guid finance, Guid general) =>
        !string.IsNullOrWhiteSpace(actorId) && !ExchangeRateApprovalRuleV1.IsPerson(actorId, finance)
        && !ExchangeRateApprovalRuleV1.IsPerson(actorId, general);

    public static bool MayApprove(string? actorId, string startedBy, Guid finance, Guid general, Guid second) =>
        !string.IsNullOrWhiteSpace(actorId) && !IndependentPersonV1.IsSame(actorId, startedBy)
        && !new[] { finance, general, second }.Any(person => ExchangeRateApprovalRuleV1.IsPerson(actorId, person));
}

/// <summary>
/// Whose independent approval a manual rate needs (user decision of 23 December 2026). Pure. The finance duty's person approves; when
/// that person is among the changers, the general duty's person does; a person who entered or changed the rate never approves it. All
/// changers of the day's currency count, not only the last one; the caller adds the people who changed the duties while the rate waited. When nobody is left the rate stays unused.
/// </summary>
public static class ExchangeRateApprovalRuleV1
{
    public static ExchangeRateApproverV1 Approver(Guid? financeApprover, Guid? generalApprover, IEnumerable<string> changers)
    {
        ArgumentNullException.ThrowIfNull(changers);
        if (financeApprover is not { } finance || generalApprover is not { } general)
        {
            return new ExchangeRateApproverV1(ExchangeRateApprovalSituationsV1.DutiesNotDefined, null, null);
        }

        // By person, not by duty: one person holding both duties is passed over twice, and then nobody is left.
        return IndependentPersonV1.FirstIndependent([finance, general], changers) is not { } person
            ? new ExchangeRateApproverV1(ExchangeRateApprovalSituationsV1.NoIndependentApprover, null, null)
            : new ExchangeRateApproverV1(ExchangeRateApprovalSituationsV1.AwaitingApproval,
                person == finance ? ExchangeRateApprovalDutyNamesV1.Finance : ExchangeRateApprovalDutyNamesV1.General, person);
    }

    /// <summary>An actor id is stored as text; it names a person when both are the same identifier.</summary>
    public static bool IsPerson(string? actorId, Guid userId) =>
        IndependentPersonV1.IsSame(actorId, userId.ToString("D"));
}

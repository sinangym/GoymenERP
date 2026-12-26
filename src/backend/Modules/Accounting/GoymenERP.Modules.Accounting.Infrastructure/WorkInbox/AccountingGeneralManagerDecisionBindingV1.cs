using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

/// <summary>
/// WRK-03 slice 3: the public names and the proof binding of the two General Manager Onaylarım kinds. The decision source
/// certifies one General Manager cycle by <see cref="StepDigest"/> (the record, its version, its preparer or proposer and the
/// Accounting Manager's stored approval); the Work host recomputes it from the owner's General Manager list item before it
/// shows the amount, so the preview shows exactly the cycle the snapshot certified. Never published.
/// </summary>
public static class AccountingGeneralManagerDecisionBindingV1
{
    public const string ModuleName = "accounting";
    public const string JournalReversalKind = AccountingJournalReversalGeneralManagerWorkInboxSourceV1.KindName;
    public const string NormalJournalDraftKind = AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1.KindName;
    public const string JournalReversalRule = AccountingJournalReversalGeneralManagerWorkInboxSourceV1.GeneralManagerApprovalRequiredRule;
    public const string NormalJournalDraftRule = AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1.GeneralManagerApprovalRequiredRule;

    /// <summary>The row link of a reversal proposal: the General Manager reversal approvals screen (no id, no query).</summary>
    public static string JournalReversalLink(Guid proposalId) =>
        proposalId == Guid.Empty ? string.Empty : AccountingJournalReversalGeneralManagerWorkInboxSourceV1.ScreenPath;

    /// <summary>The row link of a normal journal draft: its detail route.</summary>
    public static string NormalJournalDraftLink(Guid draftId) =>
        AccountingWorkInboxFence.Link(AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1.ScreenPath, draftId);

    public static string StepDigest(Guid companyId, Guid recordId, long version, Guid preparedBy, Guid managerApprovedBy,
        DateTimeOffset managerApprovedAtUtc)
    {
        var text = string.Join('|', "accounting.general-manager-step.v1", companyId.ToString("D", CultureInfo.InvariantCulture),
            recordId.ToString("D", CultureInfo.InvariantCulture), version.ToString(CultureInfo.InvariantCulture),
            preparedBy.ToString("D", CultureInfo.InvariantCulture), managerApprovedBy.ToString("D", CultureInfo.InvariantCulture),
            managerApprovedAtUtc.UtcTicks.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

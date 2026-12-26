using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// Authorized human facts only. The native Int32 version remains numeric in its sixteen-field proposal. S9p lockout: the owner's
/// <c>CanDecide</c> with its fixed <c>CannotDecideReason</c> (<c>excluded_actor:&lt;qualifier&gt;</c>) and <c>LockoutReason</c>
/// (<c>no_eligible_approver</c>), passed through unchanged; never a name or another person's id.
/// </summary>
public sealed record WorkJournalReversalDecisionPreviewV1(AccountingJournalReversalProposalViewV1 Proposal,
    string SourceFactsDigest, string PreviewDigest, bool CanDecide, string? CannotDecideReason, string? LockoutReason);

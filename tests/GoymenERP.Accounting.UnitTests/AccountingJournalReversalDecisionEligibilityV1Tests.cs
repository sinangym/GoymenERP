using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingJournalReversalDecisionEligibilityV1Tests
{
    private static readonly Guid Proposer = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid FirstApprover = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Rejecter = Guid.Parse("10000000-0000-0000-0000-000000000003");
    private static readonly Guid Recorder = Guid.Parse("10000000-0000-0000-0000-000000000004");
    private static readonly Guid OriginalRecorder = Guid.Parse("10000000-0000-0000-0000-000000000005");
    private static readonly Guid OriginalPreparer = Guid.Parse("10000000-0000-0000-0000-000000000006");
    private static readonly Guid FinanceRecorder = Guid.Parse("10000000-0000-0000-0000-000000000007");
    private static readonly Guid FinancePreparer = Guid.Parse("10000000-0000-0000-0000-000000000008");
    private static readonly Guid ReversalPreparer = Guid.Parse("10000000-0000-0000-0000-000000000009");
    private static readonly Guid Other = Guid.Parse("10000000-0000-0000-0000-00000000000a");

    private static readonly AccountingJournalReversalDecidersV1 People = new(Proposer, FirstApprover, Rejecter, Recorder,
        OriginalRecorder, OriginalPreparer, FinanceRecorder, FinancePreparer, ReversalPreparer);

    [Fact]
    public void Every_excluded_person_reads_one_fixed_role_code_and_never_an_id()
    {
        var expected = new Dictionary<Guid, string>
        {
            [Proposer] = "excluded_actor:proposer", [FirstApprover] = "excluded_actor:first_approver",
            [Rejecter] = "excluded_actor:rejecter", [Recorder] = "excluded_actor:recorder",
            [OriginalRecorder] = "excluded_actor:original_recorder", [FinanceRecorder] = "excluded_actor:original_recorder",
            [OriginalPreparer] = "excluded_actor:original_preparer", [FinancePreparer] = "excluded_actor:original_preparer",
            [ReversalPreparer] = "excluded_actor:reversal_preparer",
        };
        foreach (var (actor, code) in expected)
        {
            Assert.Equal(code, AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actor, People));
            Assert.Contains(code, AccountingJournalReversalDecisionEligibilityV1.ExcludedActorCodes);
        }
        Assert.Null(AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(Other, People));
        Assert.Null(AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(Other, People with { FirstApprover = null }));
        // The rejecter is also the proposal's preparer (FNS-D237): named as the rejecter.
        Assert.Equal("excluded_actor:rejecter",
            AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(Rejecter, People with { ProposedBy = Rejecter }));
        Assert.Equal(7, AccountingJournalReversalDecisionEligibilityV1.ExcludedActorCodes.Count);
    }

    [Fact]
    public void No_eligible_approver_only_when_every_company_wide_holder_is_excluded_and_never_when_holders_are_unknown()
    {
        Assert.Equal("no_eligible_approver",
            AccountingJournalReversalDecisionEligibilityV1.Lockout([Rejecter, Recorder, FirstApprover], People));
        Assert.Equal("no_eligible_approver", AccountingJournalReversalDecisionEligibilityV1.Lockout([], People));
        Assert.Equal("no_eligible_approver", AccountingJournalReversalDecisionEligibilityV1.Lockout([Guid.Empty, Proposer], People));
        Assert.Null(AccountingJournalReversalDecisionEligibilityV1.Lockout([Rejecter, Other], People));
        Assert.Null(AccountingJournalReversalDecisionEligibilityV1.Lockout(null, People));
    }
}

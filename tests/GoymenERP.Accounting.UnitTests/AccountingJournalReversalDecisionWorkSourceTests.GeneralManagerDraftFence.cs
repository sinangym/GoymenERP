using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// WRK-03 slice 3: the General Manager normal draft list reads the permission and its company scope again between
/// its two reads, as the General Manager reversal list does; a change between the reads never releases a page. SYNTHETIC rows.
/// </summary>
public sealed partial class AccountingJournalReversalDecisionWorkSourceTests
{
    [Theory]
    [InlineData("granted")]
    [InlineData("permission")]
    [InlineData("unavailable")]
    [InlineData("company-scope")]
    public async Task General_manager_normal_drafts_check_the_permission_and_company_scope_again_between_the_reads(string change)
    {
        await using var kit = new Kit();
        var row = AwaitingDraft(Kit.Start);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.Add(row);
            db.NormalJournalDraftGeneralManagerSteps.Add(DraftGmStep(row.Id, Kit.Start.AddHours(1).ToUniversalTime()));
        });
        var authority = new ChangingAuthority();
        var fence = kit.Fence(authority: authority);
        // The first check (before any read) is granted; the change happens at the check right after the first read: the
        // permission is withdrawn, the authority cannot answer, or the grant no longer covers the whole company.
        authority.OnCall = call =>
        {
            if (call < 2 || change == "granted") return (true, true);
            if (change == "unavailable") throw new InvalidOperationException("SENTETIK authority unavailable");
            return change == "permission" ? (false, true) : (true, false);
        };
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);

        Assert.Equal(change switch
        {
            "granted" => NativeApprovalQueueOutcomeV1.Found,
            "unavailable" => NativeApprovalQueueOutcomeV1.Unavailable,
            _ => NativeApprovalQueueOutcomeV1.Denied,
        }, screen.Outcome);
        if (change == "granted")
        {
            Assert.Equal([row.Id], screen.Items!.Select(item => item.ItemId));
            // Before the reads, between them (after each of the two reads) and after them.
            Assert.Equal(4, authority.Calls);
        }
        else
        {
            Assert.Null(screen.Items);
            // The refusal comes from the check between the reads (the second) and its failed-read recheck; no third read.
            Assert.Equal(3, authority.Calls);
        }
    }

    private sealed class ChangingAuthority : IErpAuthorityRevalidationService
    {
        public int Calls { get; private set; }
        public Func<int, (bool Granted, bool CompanyWide)> OnCall { get; set; } = _ => (true, true);

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var (granted, companyWide) = OnCall(Calls);
            return Task.FromResult(new PermissionScope(granted, companyWide, new HashSet<string>(StringComparer.Ordinal),
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}

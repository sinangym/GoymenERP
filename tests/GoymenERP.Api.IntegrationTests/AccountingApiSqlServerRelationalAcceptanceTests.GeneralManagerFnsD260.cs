using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// FNS-D260 (a) and (b) on a normal draft: a total debit exactly at the limit posts with the manager step alone (no General
    /// Manager step); one kuruş above it waits for the General Manager. When a General Manager gave the manager step as the backup
    /// approver, the General Manager step is refused to them and comes from another authorized person, who posts one journal.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D260_exactly_at_the_limit_needs_no_GM_step_one_kurus_above_does_and_a_backup_GM_cannot_give_both_steps()
    {
        var limit = new S26cSwitchableLimit(100m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "fns-d260");
        // The General Manager also holds the manager approval (backup approver).
        await run.GrantAsync(GeneralManagerUser, CompanyA, [.. ApproverGrants, NormalJournalPermissionNamesV1.DraftApprove]);
        var otherGeneralManager = await run.GrantAsync(TestUsers.NoAssignment, CompanyA,
            AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using var backupClient = run.Client(GeneralManagerUser, CompanyA);
        using var otherClient = run.Client(TestUsers.NoAssignment, CompanyA);

        var atLimit = await S26cCreateDraftAsync(run, preparer, 100.00m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var posted = await backupClient.SendAsync(S26cDraftApproval(atLimit, periodId, "SENTETIK-d260-at-limit")))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            Assert.Equal("Approved", (await Json(posted)).GetProperty("status").GetString());
        }
        Assert.Equal((1, 0), (await S26cJournalCountAsync(run, atLimit), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d", ("@d", atLimit))));

        var above = await S26cCreateDraftAsync(run, preparer, 100.01m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var waiting = await backupClient.SendAsync(S26cDraftApproval(above, periodId, "SENTETIK-d260-above")))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND Status = 1 AND ManagerApprovedBy = @m "
            + "AND LimitTl = 100 AND TotalDebit = 100.01", ("@d", above), ("@m", generalManager)));

        using (var refused = await backupClient.SendAsync(S26cDraftDecision(above, true, 2, "SENTETIK-d260-backup-gm")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal((NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, "excluded_actor:first_approver"),
                (Code(problem), problem.GetProperty("field").GetString()));
        }
        Assert.Equal(0, await S26cJournalCountAsync(run, above));

        using (var approved = await otherClient.SendAsync(S26cDraftDecision(above, true, 2, "SENTETIK-d260-other-gm")))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            var draft = (await Json(approved)).GetProperty("draft");
            Assert.Equal(("Approved", otherGeneralManager), (draft.GetProperty("status").GetString(), draft.GetProperty("approvedByUserId").GetGuid()));
        }
        Assert.Equal(1, await S26cJournalCountAsync(run, above));
    }
}

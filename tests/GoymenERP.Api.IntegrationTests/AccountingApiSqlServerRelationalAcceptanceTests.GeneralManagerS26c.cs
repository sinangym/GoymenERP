using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S26c / FNS-D136 over the real host and SQL: the Accounting Manager's approval of a manual normal journal draft (public
/// route, no Finance source purpose), of the virman journal or of a general (not Finance-linked) reversal asks the shared
/// General Manager rule; every other normal draft (Finance source drafts among them) posts with the manager alone. At the limit the
/// manager alone posts; above it nothing posts and the item waits (status 4, one step row) until the General Manager
/// approves (one journal, same delivery key) or rejects (no journal, reason kept). The company limit is a test-scoped
/// switchable Settings port, the sources of public-route drafts a test-scoped source port; the actors are synthetic
/// development users.
/// </summary>
public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    private const string AwaitingGeneralManagerPath = ReversalProposalsPath + "/awaiting-general-manager";
    private const string GeneralManagerUser = TestUsers.GroupAdmin;
    private const string S26cPreviousMigration = "20261222205656_AddFinancePartyReversals";
    private const string S26cManualPurpose = "SENTETIK-s26c-manual";

    private static readonly NormalJournalSupportingDocumentV1 S26cSyntheticSupport =
        new("SENTETIK fatura", "SENTETIK-S26C-1", new DateOnly(2026, 9, 20), null);

    [SqlServerFact]
    public async Task S26c_normal_draft_at_the_limit_posts_with_the_manager_alone_and_above_it_waits_for_one_general_manager_journal()
    {
        var limit = new S26cSwitchableLimit(100m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, manager, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "normal");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);
        using var preparerClient = run.Client(Preparer, CompanyA);

        // S26.2: total debit equal to the limit, the manager alone posts.
        var atLimit = await S26cCreateDraftAsync(run, preparer, 100m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var posted = await managerClient.SendAsync(S26cDraftApproval(atLimit, periodId, "SENTETIK-s26c-at-limit")))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            Assert.Equal("Approved", (await Json(posted)).GetProperty("status").GetString());
        }
        Assert.Equal(1, await S26cJournalCountAsync(run, atLimit));

        // Strictly greater: nothing posts; the virman draft waits with one step row.
        limit.Value = 99.99m;
        var above = await S26cCreateDraftAsync(run, preparer, 100m, "finance.cash-transfer");
        // A virman draft needs its received Finance source (FNS-D248 recorder); without it the decision fails closed.
        await FnsD248SeedSourceAsync(run, above, Guid.NewGuid());
        var managerCorrelation = Guid.NewGuid().ToString("N");
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(above, periodId, "SENTETIK-s26c-above", managerCorrelation)))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            var body = await Json(waiting);
            Assert.Equal(("AwaitingGeneralManager", 2L), (body.GetProperty("status").GetString(), body.GetProperty("version").GetInt64()));
        }
        using (var replay = await managerClient.SendAsync(S26cDraftApproval(above, periodId, "SENTETIK-s26c-above")))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            AssertReplayOf(replay, managerCorrelation);
        }
        Assert.Equal(0, await S26cJournalCountAsync(run, above));
        Assert.Equal((4, 1), (await S26cDraftStatusAsync(run, above), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND Status = 1 AND ManagerApprovedBy = @m AND LimitTl = 99.99 AND JournalIsTurkishLira = 1 AND TotalDebit = 100",
            ("@d", above), ("@m", manager))));

        // The General Manager's list names the virman journal; the excluded people read fixed codes and are refused.
        using (var list = await generalManagerClient.GetAsync(AwaitingGeneralManagerPath))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var item = Assert.Single((await Json(list)).GetProperty("items").EnumerateArray(),
                x => x.GetProperty("proposalId").GetGuid() == above);
            Assert.Equal((AccountingJournalReversalAwaitingGeneralManagerKindsV1.CashTransferJournal, true, "100"),
                (item.GetProperty("kind").GetString(), item.GetProperty("canDecide").GetBoolean(), item.GetProperty("totalDebit").GetString()));
        }
        // Even holding this test's gm-approve grant, the preparer and the first approver are refused with the coded 422.
        await run.GrantAsync(Preparer, CompanyA, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        foreach (var (client, code) in new[] { (preparerClient, "excluded_actor:proposer"), (managerClient, "excluded_actor:first_approver") })
        {
            using var refused = await client.SendAsync(S26cDraftDecision(above, true, 2, $"SENTETIK-s26c-excluded-{code}"));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal((NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, code),
                (Code(problem), problem.GetProperty("field").GetString()));
        }
        Assert.Equal(0, await S26cJournalCountAsync(run, above));

        var gmCorrelation = Guid.NewGuid().ToString("N");
        using (var approved = await generalManagerClient.SendAsync(S26cDraftDecision(above, true, 2, "SENTETIK-s26c-gm", correlation: gmCorrelation)))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            var draft = (await Json(approved)).GetProperty("draft");
            Assert.Equal(("Approved", above, generalManager), (draft.GetProperty("status").GetString(),
                draft.GetProperty("postedJournalId").GetGuid(), draft.GetProperty("approvedByUserId").GetGuid()));
        }
        using (var replay = await generalManagerClient.SendAsync(S26cDraftDecision(above, true, 2, "SENTETIK-s26c-gm")))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            AssertReplayOf(replay, gmCorrelation);
        }
        Assert.Equal(1, await S26cJournalCountAsync(run, above));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Deliveries AS d JOIN accounting.NormalJournalDrafts AS n ON n.Consumer = d.Consumer AND n.MessageId = d.MessageId WHERE n.Id = @d",
            ("@d", above)));
        Assert.Equal((2, 1), (await S26cDraftStatusAsync(run, above), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND Status = 2 AND DecidedBy = @g",
            ("@d", above), ("@g", generalManager))));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Id = @a AND Status <> 2", ("@a", atLimit)));
    }

    [SqlServerFact]
    public async Task S26c_onaylarim_general_manager_posts_a_manual_draft_above_the_limit_once_and_refuses_a_bare_rejection_and_the_first_approver()
    {
        var limit = new S26cSwitchableLimit(99.99m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, manager, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "onaylarim");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        // A manual draft above the limit: the Accounting Manager's approval leaves it at the General Manager step.
        var draftId = await S26cCreateDraftAsync(run, preparer, 100m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-s26c-onaylarim-manager")))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        }
        Assert.Equal((4, 0), (await S26cDraftStatusAsync(run, draftId), await S26cJournalCountAsync(run, draftId)));

        // The Onaylarim preview shows the owner's General Manager item of this cycle.
        using (var preview = await generalManagerClient.GetAsync(S26cOnaylarimPath(draftId)))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            var body = await Json(preview);
            Assert.Equal(("2", true), (body.GetProperty("sourceVersion").GetString(), body.GetProperty("pending").GetBoolean()));
            var human = body.GetProperty("generalManagerJournal");
            Assert.Equal(("NormalJournalDraft", draftId, preparer, manager, true, "100"), (human.GetProperty("recordKind").GetString(),
                human.GetProperty("recordId").GetGuid(), human.GetProperty("proposedBy").GetGuid(), human.GetProperty("firstApprovedBy").GetGuid(),
                human.GetProperty("canDecide").GetBoolean(), human.GetProperty("totalDebit").GetString()));
        }

        // A rejection without a reason never reaches the owner.
        using (var bare = await generalManagerClient.SendAsync(S26cOnaylarimDecision(draftId, "SENTETIK-s26c-onaylarim-bare", false, null)))
            Assert.Equal(HttpStatusCode.BadRequest, bare.StatusCode);

        // The first approver, even holding gm-approve, reads CanDecide false with the code and gets the owner's coded 422.
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using (var own = await managerClient.GetAsync(S26cOnaylarimPath(draftId)))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
            var human = (await Json(own)).GetProperty("generalManagerJournal");
            Assert.Equal((false, "excluded_actor:first_approver"),
                (human.GetProperty("canDecide").GetBoolean(), human.GetProperty("cannotDecideReason").GetString()));
        }
        using (var refused = await managerClient.SendAsync(S26cOnaylarimDecision(draftId, "SENTETIK-s26c-onaylarim-own", true, null)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal(("work_decision_rejected", NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker),
                (Code(problem), problem.GetProperty("ownerCode").GetString()));
        }
        Assert.Equal((4, 0), (await S26cDraftStatusAsync(run, draftId), await S26cJournalCountAsync(run, draftId)));

        // The General Manager approves from Onaylarim: one journal; the same key replays it and posts nothing more.
        const string key = "SENTETIK-s26c-onaylarim-gm";
        string? original;
        using (var approved = await generalManagerClient.SendAsync(S26cOnaylarimDecision(draftId, key, true, null)))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            var body = await Json(approved);
            Assert.Equal(("Approved", false), (body.GetProperty("state").GetString(), body.GetProperty("replayed").GetBoolean()));
            original = body.GetProperty("originalCorrelationId").GetString();
        }
        using (var replay = await generalManagerClient.SendAsync(S26cOnaylarimDecision(draftId, key, true, null)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            var body = await Json(replay);
            Assert.Equal(("Approved", true, original), (body.GetProperty("state").GetString(), body.GetProperty("replayed").GetBoolean(),
                body.GetProperty("originalCorrelationId").GetString()));
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }
        Assert.Equal(1, await S26cJournalCountAsync(run, draftId));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals AS j JOIN accounting.NormalJournalDrafts AS n ON n.PostedJournalId = j.Id WHERE n.Id = @d",
            ("@d", draftId)));
        Assert.Equal((2, 1), (await S26cDraftStatusAsync(run, draftId), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND Status = 2 AND DecidedBy = @g AND ManagerApprovedBy = @m",
            ("@d", draftId), ("@g", generalManager), ("@m", manager))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Id = @d AND ApprovedByUserId = @g AND PostedJournalId = @d AND Version = 3",
            ("@d", draftId), ("@g", generalManager)));
    }

    [SqlServerFact]
    public async Task S26c_normal_draft_without_a_limit_waits_and_a_general_manager_rejection_keeps_the_reason_and_writes_no_journal()
    {
        var limit = new S26cSwitchableLimit(null);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "reject");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        var draftId = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-s26c-no-limit")))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND LimitTl IS NULL AND LimitVersion = 0",
            ("@d", draftId)));

        var correlation = Guid.NewGuid().ToString("N");
        using (var rejected = await generalManagerClient.SendAsync(
                   S26cDraftDecision(draftId, false, 2, "SENTETIK-s26c-reject", "  SENTETIK limit yok  ", correlation)))
        {
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var body = await Json(rejected);
            Assert.Equal(("Rejected", "Rejected", "SENTETIK limit yok"), (body.GetProperty("draft").GetProperty("status").GetString(),
                body.GetProperty("generalManagerStep").GetProperty("status").GetString(),
                body.GetProperty("generalManagerStep").GetProperty("decisionReason").GetString()));
        }
        using (var replay = await generalManagerClient.SendAsync(
                   S26cDraftDecision(draftId, false, 2, "SENTETIK-s26c-reject", "  SENTETIK limit yok  ")))
            AssertReplayOf(replay, correlation);
        using (var late = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, true, 3, "SENTETIK-s26c-reject-late")))
        {
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
            Assert.Equal(NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager, Code(await Json(late)));
        }

        Assert.Equal(0, await S26cJournalCountAsync(run, draftId));
        Assert.Equal((3, 1), (await S26cDraftStatusAsync(run, draftId), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND Status = 3 AND DecidedBy = @g AND DecisionReason = N'SENTETIK limit yok'",
            ("@d", draftId), ("@g", generalManager))));
    }

    [SqlServerFact]
    public async Task S26c_finance_source_draft_above_the_limit_posts_with_the_manager_alone_and_never_waits_for_the_general_manager()
    {
        var limit = new S26cSwitchableLimit(99.99m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, manager, _, periodId) = await S26cActorsAndPeriodAsync(run, "finance-source");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        // Finance source drafts prepared through the public route: above the limit, without a limit, Settings unreadable.
        var cases = new (string Purpose, decimal? Limit, bool Refuse)[]
        {
            ("finance.expense-payment", 99.99m, false), ("finance.bank-receipt", null, false), ("finance.credit.drawdown", null, true),
        };
        var drafts = new List<Guid>();
        foreach (var (index, (purpose, limitValue, refuse)) in cases.Index())
        {
            (limit.Value, limit.Refuse) = (limitValue, refuse);
            var draftId = await S26cCreateDraftAsync(run, preparer, 100m, purpose, NormalJournalDraftPublicServiceV1.Consumer);
            drafts.Add(draftId);
            using (var posted = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, $"SENTETIK-s26c-finance-{index}")))
            {
                Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
                var body = await Json(posted);
                Assert.Equal(("Approved", 2L, draftId, manager), (body.GetProperty("status").GetString(), body.GetProperty("version").GetInt64(),
                    body.GetProperty("postedJournalId").GetGuid(), body.GetProperty("approvedByUserId").GetGuid()));
            }
            Assert.Equal((1, 2), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d", ("@d", draftId)));
            // Never status 4: the General Manager routes answer not awaiting and change nothing.
            foreach (var approve in new[] { true, false })
            {
                using var refused = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, approve, 2,
                    $"SENTETIK-s26c-finance-gm-{approve}-{index}", approve ? null : "SENTETIK"));
                Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
                Assert.Equal(NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager, Code(await Json(refused)));
            }
            Assert.Equal((1, 2), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
        }

        // The Settings rule was never asked; nothing waits on the General Manager's list.
        Assert.Equal(0, limit.Reads);
        limit.Refuse = false;
        using (var list = await generalManagerClient.GetAsync(AwaitingGeneralManagerPath))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.DoesNotContain((await Json(list)).GetProperty("items").EnumerateArray(),
                item => drafts.Contains(item.GetProperty("proposalId").GetGuid()));
        }
    }

    [SqlServerFact]
    public async Task S26c_general_reversal_above_the_limit_waits_and_the_general_manager_posts_exactly_one_reversal()
    {
        var limit = new S26cSwitchableLimit(99.99m);
        await using var run = await Run.StartAsync(limit.Register);
        var (_, _, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "reversal");
        await run.GrantAsync(Preparer, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose);
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
        using var maker = run.Client(Preparer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        Journal source;
        await using (var store = run.Store(CompanyA))
            source = (await store.Postings.ReceiveAsync(Request(Guid.NewGuid(), "SENTETIK-s26c-reversal-source",
                new AccountRef(CompanyA, Guid.NewGuid()), new AccountRef(CompanyA, Guid.NewGuid()), 100m), periodId, run.Metadata())).Journal!;
        var proposalId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await maker.SendAsync(Post(ReversalProposalsPath, "SENTETIK-s26c-reversal-propose",
            Guid.NewGuid().ToString("N"), new ProposeAccountingJournalReversalRequestV1(proposalId, source.Id, periodId, "2026-09-23",
                "2026-09-24", null, "SENTETIK genel ters kayıt")))).StatusCode);

        using (var waiting = await checker.SendAsync(ReversalApproval(proposalId, "SENTETIK-s26c-reversal-manager", 1)))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        }
        const string reversals = "SELECT COUNT(*) FROM accounting.Journals WHERE LinkedJournalId = @s";
        Assert.Equal(0, await run.ScalarAsync<int>(reversals, ("@s", source.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE ProposalId = @p", ("@p", proposalId)));

        using (var list = await generalManagerClient.GetAsync(AwaitingGeneralManagerPath))
        {
            var item = Assert.Single((await Json(list)).GetProperty("items").EnumerateArray(),
                x => x.GetProperty("proposalId").GetGuid() == proposalId);
            Assert.Equal(AccountingJournalReversalAwaitingGeneralManagerKindsV1.GeneralReversal, item.GetProperty("kind").GetString());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, item.GetProperty("financeRejectionEventId").ValueKind);
        }
        // The proposer and the first approver, even holding this test's gm-approve grant, read the fixed codes and are refused.
        await run.GrantAsync(Preparer, CompanyA, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        foreach (var (client, code) in new[] { (maker, "excluded_actor:proposer"), (checker, "excluded_actor:first_approver") })
        {
            using var refused = await client.SendAsync(Post($"{ReversalProposalsPath}/{proposalId:D}/general-manager-approval",
                $"SENTETIK-s26c-reversal-excluded-{code}", Guid.NewGuid().ToString("N"), new ApproveAccountingJournalReversalRequestV1(2)));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal((AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, code), (Code(problem), problem.GetProperty("field").GetString()));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(reversals, ("@s", source.Id)));

        var correlation = Guid.NewGuid().ToString("N");
        using (var approved = await generalManagerClient.SendAsync(Post($"{ReversalProposalsPath}/{proposalId:D}/general-manager-approval",
                   "SENTETIK-s26c-reversal-gm", correlation, new ApproveAccountingJournalReversalRequestV1(2))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            var body = await Json(approved);
            Assert.Equal(("Approved", generalManager), (body.GetProperty("status").GetString(), body.GetProperty("decidedBy").GetGuid()));
        }
        using (var replay = await generalManagerClient.SendAsync(Post($"{ReversalProposalsPath}/{proposalId:D}/general-manager-approval",
                   "SENTETIK-s26c-reversal-gm", Guid.NewGuid().ToString("N"), new ApproveAccountingJournalReversalRequestV1(2))))
            AssertReplayOf(replay, correlation);
        Assert.Equal(1, await run.ScalarAsync<int>(reversals, ("@s", source.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE ProposalId = @p AND Status = 2 AND DecidedBy = @g",
            ("@p", proposalId), ("@g", generalManager)));
    }

    [SqlServerFact]
    public async Task S26c_normal_draft_general_manager_step_migration_refuses_rollback_with_a_step_and_rolls_back_an_empty_store()
    {
        var limit = new S26cSwitchableLimit(1m);
        await using var run = await Run.StartAsync(limit.Register);
        const string table = "SELECT COUNT(*) FROM sys.tables WHERE [name] = N'NormalJournalDraftGeneralManagerSteps' AND [schema_id] = SCHEMA_ID(N'accounting')";

        // Empty store: the forward-fix Down rolls back and Up applies again.
        await using (var context = run.Context(CompanyA))
        {
            await context.GetService<IMigrator>().MigrateAsync(S26cPreviousMigration);
            Assert.Equal(0, await run.ScalarAsync<int>(table));
            await context.Database.MigrateAsync();
            Assert.Equal(1, await run.ScalarAsync<int>(table));
        }

        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "down");
        using var managerClient = run.Client(Approver, CompanyA);
        // FNS-D264: without a supporting document. FNS-D264 C: a draft that waits for the GM carries a reason, so the later
        // AddNormalJournalDraftSupportingDocument Down refuses first (52708) and keeps it.
        var draftId = await S26cCreateDraftAsync(run, preparer, 10m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer,
            withSupport: false);
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-s26c-down")))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());

        await using (var context = run.Context(CompanyA))
        {
            var newer = await Assert.ThrowsAsync<SqlException>(() => context.GetService<IMigrator>().MigrateAsync(S26cPreviousMigration));
            Assert.Equal(52708, newer.Number);
        }

        // Test-only: drop the reason (as a store before FNS-D264 C) so the step guard itself is reached.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE accounting.NormalJournalDrafts SET Reason = NULL WHERE Id = @d; SELECT @@ROWCOUNT;", ("@d", draftId)));
        await using (var context = run.Context(CompanyA))
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => context.GetService<IMigrator>().MigrateAsync(S26cPreviousMigration));
            Assert.Equal(52630, error.Number);
            Assert.EndsWith("_AddNormalJournalDraftGeneralManagerStep",
                (await context.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d", ("@d", draftId)));
        Assert.Equal(4, await S26cDraftStatusAsync(run, draftId));
    }

    // WRK-03 (YOL-D17, YOL-D28, YOL-D33, D10): the follow-up source over real SQL lists the same drafts as the screen list
    // (same maker, no other excluded person) and reads the manager's decision at the time the owner stored.
    [SqlServerFact]
    public async Task S26c_normal_draft_follow_up_lists_the_screen_items_and_reads_the_managers_stored_decision_time()
    {
        var limit = new S26cSwitchableLimit(100m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, manager, _, periodId) = await S26cActorsAndPeriodAsync(run, "follow-up");
        using var managerClient = run.Client(Approver, CompanyA);
        var within = await S26cCreateDraftAsync(run, preparer, 100m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        var above = await S26cCreateDraftAsync(run, preparer, 100m, "finance.cash-transfer");
        await FnsD248SeedSourceAsync(run, above, Guid.NewGuid());

        using (var scope = run.Factory.Services.CreateScope())
        {
            var (followUp, screen) = S26cFollowUpSources(scope, manager);
            var listed = await followUp.ListPendingForFollowUpAsync(CompanyA, 10, default);
            var shown = await screen.ListPendingAsync(new(CompanyA, manager.ToString("D"), "SENTETIK-s26c-follow-up", null), 10, default);
            Assert.Equal(NativeApprovalQueueOutcomeV1.Found, listed.Outcome);
            Assert.Equal(NativeApprovalQueueOutcomeV1.Found, shown.Outcome);
            Assert.Equal(shown.Items!.Select(x => (x.ItemId, x.PreparedBy, x.WaitingSinceUtc, x.Link)),
                listed.Items!.Select(x => (x.ItemId, x.PreparedBy, x.WaitingSinceUtc, x.Link)));
            Assert.Equal(shown.Items!.Select(x => string.Join(",", x.ExcludedDeciders ?? [])),
                listed.Items!.Select(x => string.Join(",", x.ExcludedDeciders ?? [])));
            Assert.Contains(listed.Items!, x => x.ItemId == within && x.PreparedBy == preparer.ToString("D"));
            Assert.Contains(listed.Items!, x => x.ItemId == above);
            Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await followUp.ReadDecisionAsync(CompanyA, within,
                listed.Items!.Single(x => x.ItemId == within).WaitingSinceUtc, default));
            Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await followUp.ListPendingForFollowUpAsync(CompanyB, 10, default)).Outcome);
        }

        var since = await run.ScalarAsync<DateTimeOffset>("SELECT PreparedAtUtc FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", within));
        var aboveSince = await run.ScalarAsync<DateTimeOffset>("SELECT PreparedAtUtc FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", above));
        using (var posted = await managerClient.SendAsync(S26cDraftApproval(within, periodId, "SENTETIK-s26c-follow-up-within")))
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        limit.Value = 99.99m;
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(above, periodId, "SENTETIK-s26c-follow-up-above")))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        var approvedAt = await run.ScalarAsync<DateTimeOffset>("SELECT ApprovedAtUtc FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", within));
        var managerAt = await run.ScalarAsync<DateTimeOffset>(
            "SELECT ManagerApprovedAtUtc FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d", ("@d", above));

        using (var scope = run.Factory.Services.CreateScope())
        {
            var (followUp, _) = S26cFollowUpSources(scope, manager);
            Assert.DoesNotContain((await followUp.ListPendingForFollowUpAsync(CompanyA, 10, default)).Items!, x => x.ItemId == within || x.ItemId == above);
            // Within the limit: the manager approved and posted at the stored approval time.
            Assert.Equal(WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
                await followUp.ReadDecisionAsync(CompanyA, within, since.ToUniversalTime(), default));
            // Above the limit: the manager's approval moved the draft to the General Manager; the manager's cycle ended
            // approved at the step's stored ManagerApprovedAtUtc.
            Assert.Equal(WorkInboxDecisionAnswerV1.Decided(managerAt, WorkInboxDecisionsV1.Approved),
                await followUp.ReadDecisionAsync(CompanyA, above, aboveSince.ToUniversalTime(), default));
            Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await followUp.ReadDecisionAsync(CompanyB, within, since.ToUniversalTime(), default));
        }

        Assert.Equal(4, await S26cDraftStatusAsync(run, above));
    }

    // WRK-03 (KLN-D124, KLN-D129, D10): a general reversal waiting at the General Manager step for more than two business days
    // is one Onaylarim item and one follow-up item, waiting since the stored manager approval and excluding the proposer and
    // the first approver; the General Manager's approval ends the cycle at the step's stored decision time.
    [SqlServerFact]
    public async Task S26c_general_manager_reversal_waiting_two_business_days_is_followed_up_and_ends_at_the_stored_gm_time()
    {
        var limit = new S26cSwitchableLimit(99.99m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, manager, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "gm-follow-up");
        await run.GrantAsync(Preparer, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose);
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
        using var maker = run.Client(Preparer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);
        Journal source;
        await using (var store = run.Store(CompanyA))
            source = (await store.Postings.ReceiveAsync(Request(Guid.NewGuid(), "SENTETIK-s26c-gm-follow-up-source",
                new AccountRef(CompanyA, Guid.NewGuid()), new AccountRef(CompanyA, Guid.NewGuid()), 100m), periodId, run.Metadata())).Journal!;
        var proposalId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await maker.SendAsync(Post(ReversalProposalsPath, "SENTETIK-s26c-gm-follow-up-propose",
            Guid.NewGuid().ToString("N"), new ProposeAccountingJournalReversalRequestV1(proposalId, source.Id, periodId, "2026-09-23",
                "2026-09-24", null, "SENTETIK genel ters kayit")))).StatusCode);
        using (var waiting = await checker.SendAsync(ReversalApproval(proposalId, "SENTETIK-s26c-gm-follow-up-manager", 1)))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        // Synthetic ageing: the proposal and the manager's approval moved six calendar days back (four business days).
        Assert.Equal(2, await run.ScalarAsync<int>("""
            UPDATE accounting.JournalReversalProposals SET ProposedAtUtc = DATEADD(day, -7, ProposedAtUtc) WHERE Id = @p;
            UPDATE accounting.JournalReversalGeneralManagerSteps SET ManagerApprovedAtUtc = DATEADD(day, -6, ManagerApprovedAtUtc) WHERE ProposalId = @p;
            SELECT 2;
            """, ("@p", proposalId)));
        var managerAt = (await run.ScalarAsync<DateTimeOffset>(
            "SELECT ManagerApprovedAtUtc FROM accounting.JournalReversalGeneralManagerSteps WHERE ProposalId = @p", ("@p", proposalId))).ToUniversalTime();
        Assert.True(DateTimeOffset.UtcNow - managerAt > TimeSpan.FromDays(5));

        using (var scope = run.Factory.Services.CreateScope())
        {
            var (followUp, screen) = S26cGeneralManagerSources(scope, generalManager);
            var listed = Assert.Single((await followUp.ListPendingForFollowUpAsync(CompanyA, 10, default)).Items!, x => x.ItemId == proposalId);
            var shown = Assert.Single((await screen.ListPendingAsync(new(CompanyA, generalManager.ToString("D"), "SENTETIK-s26c-gm", null), 10,
                default)).Items!, x => x.ItemId == proposalId);
            Assert.Equal((shown.ItemId, shown.PreparedBy, shown.WaitingSinceUtc, shown.Link, string.Join(",", shown.ExcludedDeciders ?? [])),
                (listed.ItemId, listed.PreparedBy, listed.WaitingSinceUtc, listed.Link, string.Join(",", listed.ExcludedDeciders ?? [])));
            Assert.Equal((managerAt, preparer.ToString("D")), (listed.WaitingSinceUtc, listed.PreparedBy));
            Assert.Equal([manager.ToString("D")], listed.ExcludedDeciders);
            Assert.True(listed.Excludes(preparer.ToString("D")) && listed.Excludes(manager.ToString("D")) && !listed.Excludes(generalManager.ToString("D")));
            Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await followUp.ReadDecisionAsync(CompanyA, proposalId, managerAt, default));
            Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await followUp.ListPendingForFollowUpAsync(CompanyB, 10, default)).Outcome);
        }

        using (var approved = await generalManagerClient.SendAsync(Post($"{ReversalProposalsPath}/{proposalId:D}/general-manager-approval",
                   "SENTETIK-s26c-gm-follow-up-gm", Guid.NewGuid().ToString("N"), new ApproveAccountingJournalReversalRequestV1(2))))
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var decidedAt = await run.ScalarAsync<DateTimeOffset>(
            "SELECT DecidedAtUtc FROM accounting.JournalReversalGeneralManagerSteps WHERE ProposalId = @p AND Status = 2", ("@p", proposalId));

        using (var scope = run.Factory.Services.CreateScope())
        {
            var (followUp, _) = S26cGeneralManagerSources(scope, generalManager);
            Assert.DoesNotContain((await followUp.ListPendingForFollowUpAsync(CompanyA, 10, default)).Items!, x => x.ItemId == proposalId);
            Assert.Equal(WorkInboxDecisionAnswerV1.Decided(decidedAt.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
                await followUp.ReadDecisionAsync(CompanyA, proposalId, managerAt, default));
            Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await followUp.ReadDecisionAsync(CompanyB, proposalId, managerAt, default));
        }
    }

    /// <summary>The registered General Manager reversal follow-up source and a screen source for <paramref name="generalManager"/>.</summary>
    private static (IWorkInboxFollowUpSourceV1 FollowUp, IWorkInboxSourceV1 Screen) S26cGeneralManagerSources(IServiceScope scope,
        Guid generalManager)
    {
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var followUp = Assert.IsAssignableFrom<IWorkInboxFollowUpSourceV1>(Assert.Single(scope.ServiceProvider.GetServices<IWorkInboxSourceV1>(),
            x => x.Kind == AccountingJournalReversalGeneralManagerWorkInboxSourceV1.KindName));
        var screen = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(scope.ServiceProvider.GetRequiredService<AccountingDbContext>(),
            new AccountingWorkInboxFence(company, new S26cFollowUpUser(generalManager), new S26cFollowUpAuthority()));
        return (followUp, screen);
    }

    /// <summary>The registered follow-up source (server-resolved company, no user) and a screen source for <paramref name="approver"/>.</summary>
    private static (IWorkInboxFollowUpSourceV1 FollowUp, IWorkInboxSourceV1 Screen) S26cFollowUpSources(IServiceScope scope, Guid approver)
    {
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var followUp = Assert.IsAssignableFrom<IWorkInboxFollowUpSourceV1>(Assert.Single(
            scope.ServiceProvider.GetServices<IWorkInboxSourceV1>(), x => x.Kind == AccountingNormalJournalDraftWorkInboxSourceV1.KindName));
        var screen = new AccountingNormalJournalDraftWorkInboxSourceV1(scope.ServiceProvider.GetRequiredService<AccountingDbContext>(),
            new AccountingWorkInboxFence(company, new S26cFollowUpUser(approver), new S26cFollowUpAuthority()));
        return (followUp, screen);
    }

    private sealed class S26cFollowUpUser(Guid actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
    }

    private sealed class S26cFollowUpAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(companyId == CompanyA, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }

    /// <summary>The preparer, the Accounting Manager, the General Manager (gm-approve granted to this test user only) and an approved September period.</summary>
    private static async Task<(Guid Preparer, Guid Manager, Guid GeneralManager, Guid PeriodId)> S26cActorsAndPeriodAsync(Run run, string name)
    {
        var preparer = await run.GrantAsync(Preparer, CompanyA, [.. PreparerGrants, NormalJournalPermissionNamesV1.DraftCreate]);
        var manager = await run.GrantAsync(Approver, CompanyA, [.. ApproverGrants, NormalJournalPermissionNamesV1.DraftApprove]);
        var generalManager = await run.GrantAsync(GeneralManagerUser, CompanyA, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using var maker = run.Client(Preparer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var periodId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await maker.SendAsync(Post(PeriodsPath, $"SENTETIK-s26c-{name}-period",
            Guid.NewGuid().ToString("N"), new ProposePeriodRequestV1(periodId, September1, September30)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await checker.SendAsync(Approval(periodId, $"SENTETIK-s26c-{name}-period-approval", 1))).StatusCode);
        return (preparer, manager, generalManager, periodId);
    }

    /// <summary>
    /// A synthetic normal draft. By default it carries a synthetic supporting document (FNS-D264 A4), so a manual draft keeps
    /// the amount rule; <paramref name="withSupport"/> false makes a manual draft that always waits for the General Manager.
    /// </summary>
    /// <summary>FNS-D264 C: the default synthetic preparer's reason of an S26c draft (null: a draft without one).</summary>
    private const string S26cSyntheticReason = "SENTETIK gerekce";

    private static async Task<Guid> S26cCreateDraftAsync(Run run, Guid preparer, decimal amount, string purpose,
        string consumer = "SENTETIK-s26c-consumer", Guid? currency = null, bool withSupport = true, string? reason = S26cSyntheticReason)
    {
        var currencyId = currency ?? Lira;
        var debit = new AccountRef(CompanyA, Guid.NewGuid());
        var credit = new AccountRef(CompanyA, Guid.NewGuid());
        var now = DateTimeOffset.UtcNow;
        var mirror = new AccountPlanMirrorV1(CompanyA, "SENTETIK-s26c-plan", new string('c', 64), preparer, now,
        [
            new AccountPlanMirrorRowV1(debit, "SENTETIK-100", "SENTETIK borç"),
            new AccountPlanMirrorRowV1(credit, "SENTETIK-200", "SENTETIK alacak"),
        ]);
        var rule = new NormalJournalPostingRuleV1(mirror, purpose, "SENTETIK-s26c-rule", preparer, now,
        [
            new NormalJournalMappingV1("debit", PostingSide.Debit, debit),
            new NormalJournalMappingV1("credit", PostingSide.Credit, credit),
        ]);
        var request = new PostingRequest(consumer, $"SENTETIK-s26c-{Guid.NewGuid():N}", Guid.NewGuid(),
            new SourceReference(CompanyA, Guid.NewGuid(), purpose), "SENTETIK-s26c-rule", currencyId, InProfileWindow,
            [
                new ProposedLine("debit", debit, PostingSide.Debit, amount),
                new ProposedLine("credit", credit, PostingSide.Credit, amount),
            ]);
        var draft = Assert.IsType<NormalJournalDraftV1>(NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, preparer, mirror, rule).Draft)
            .WithSupportingDocument(withSupport ? S26cSyntheticSupport : null).WithReason(reason);
        // A public-route draft's source is read again at each approval (AG-078): the test port answers it (no exact amount).
        S26cDraftSources.Add(request.Source.SourceId, CompanyA);
        await using var store = run.Store(CompanyA);
        await store.Drafts.CreateNormalDraftAsync(draft, static _ => Task.CompletedTask,
            run.Metadata() with { ActorId = preparer.ToString("D") });
        return draft.Id;
    }

    private static HttpRequestMessage S26cDraftApproval(Guid draftId, Guid periodId, string key, string? correlation = null) =>
        Post($"{NormalDraftsPath}/{draftId:D}/approval", key, correlation ?? Guid.NewGuid().ToString("N"),
            new ApproveNormalJournalDraftRequestV1(1, periodId));

    private static HttpRequestMessage S26cDraftDecision(Guid draftId, bool approve, long expectedVersion, string key, string? reason = null,
        string? correlation = null) => approve
        ? Post($"{NormalDraftsPath}/{draftId:D}/general-manager-approval", key, correlation ?? Guid.NewGuid().ToString("N"),
            new ApproveNormalJournalDraftAsGeneralManagerRequestV1(expectedVersion))
        : Post($"{NormalDraftsPath}/{draftId:D}/general-manager-rejection", key, correlation ?? Guid.NewGuid().ToString("N"),
            new RejectNormalJournalDraftAsGeneralManagerRequestV1(expectedVersion, reason));

    private static string S26cOnaylarimPath(Guid draftId) =>
        $"/api/v1/work/decisions/{AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1.KindName}/{draftId:D}";

    private static HttpRequestMessage S26cOnaylarimDecision(Guid draftId, string key, bool approve, string? reason) =>
        Post(S26cOnaylarimPath(draftId), key, Guid.NewGuid().ToString("N"), new { expectedVersion = "2", approve, reason });

    private static Task<int> S26cJournalCountAsync(Run run, Guid draftId) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Id = @d", ("@d", draftId));

    private static Task<int> S26cDraftStatusAsync(Run run, Guid draftId) =>
        run.ScalarAsync<int>("SELECT Status FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", draftId));

    /// <summary>
    /// The company's FNS-D136 journal limit for one fact (null: none recorded; <c>Refuse</c>: Settings unreadable), registered
    /// after the default fixture together with <see cref="S26cDraftSources"/>. <c>Reads</c> counts the store's questions.
    /// </summary>
    private sealed class S26cSwitchableLimit(decimal? value) : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        private int reads;

        public decimal? Value { get; set; } = value;

        public bool Refuse { get; set; }

        public int Reads => Volatile.Read(ref reads);

        public void Register(IServiceCollection services)
        {
            services.AddScoped<ISettingsAccountingJournalGmApprovalLimitProviderV1>(_ => this);
            services.AddScoped<INormalJournalDraftSourceHoldPortV1>(_ => S26cDraftSources.Port);
        }

        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref reads);
            return Refuse
                ? throw new SettingsPrerequisiteException("settings_provider_unavailable")
                : Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, Value, Value is null ? 0 : 7));
        }
    }

    /// <summary>
    /// The sources of this file's public-route drafts, checked again at each approval. A source this file did not create is unavailable.
    /// Source ids are fresh per draft, so facts never share one.
    /// </summary>
    private static class S26cDraftSources
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid> Known = new();

        public static void Add(Guid sourceId, Guid company) => Known[sourceId] = company;

        public static SyntheticDraftSourceHoldPort Port { get; } = new(draft =>
            Known.TryGetValue(draft.Request.Source.SourceId, out var company) && company == draft.CompanyId
                ? NormalJournalDraftSourceStateV1.Stands : NormalJournalDraftSourceStateV1.Unavailable);
    }
}

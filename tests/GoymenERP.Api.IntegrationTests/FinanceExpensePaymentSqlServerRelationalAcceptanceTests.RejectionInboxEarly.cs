using System.Net;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D236 end to end on real SQL Server and the real host: Finance's real virman rejection arrives through the dispatcher
/// while the virman's Accounting normal draft is prepared but not yet approved. The rejection waits as <c>WaitingOriginal</c>
/// (visible in GET /api/v1/accounting/finance-rejections), the draft is neither cancelled nor changed, and nothing is
/// proposed. The production path that re-evaluates a waiting rejection is the normal draft approval itself
/// (<c>AccountingStore.ApproveAndPostNormalDraftAsync</c> → <c>AdvanceWaitingFinanceRejectionsAsync</c>, same transaction):
/// once another person approves and posts the draft, exactly one reversal proposal exists and no reversal journal. The
/// draft, its mirror and rule are synthetic (the store's own create path); the approval and the inbox are the real code.
/// SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Virman_rejection_delivered_before_its_original_is_posted_waits_visibly_and_the_draft_approval_proposes_once_without_a_journal()
    {
        await using var run = await Run.StartAsync();
        var (period, day) = await InboxOpenBusinessMonthAsync(run);
        await run.InboxGrantAsync(TestUsers.CompanyAViewer, ErpPermissions.AccountingJournalsRead);
        var virman = await InboxRecordedVirmanAsync(run, "early-virman");
        var draft = await InboxPrepareDraftAsync(run, virman.Id, day);
        await InboxRejectTransferAsync(run, virman, "early-virman-reject");
        var counter = await InboxCounterEventAsync(run, virman.Id, FinanceFinancialMovementEventsV1.CashTransferRejectionReversed);
        var reversalOn = await InboxReversalDayAsync(run, virman.Id);

        await InboxDispatcher(run).RunOnceAsync(default);
        await AssertWaiting();
        await InboxRedeliverAsync(run, counter);
        await AssertWaiting();

        // Another person approves the draft: the journal is posted and the waiting rejection becomes its one proposal.
        await using (var scope = OpenCarry(run, CarryChecker))
        {
            var approved = await scope.Store.ApproveAndPostNormalDraftAsync(draft, 1, period, CarryChecker, _ => Task.CompletedTask,
                CarryMetadata(CarryChecker, NormalJournalPermissionNamesV1.DraftApprove));
            Assert.Equal((NormalJournalDraftStatusV1.Approved, draft), (approved.Status, approved.PostedJournalId));
        }
        await AssertProposed();
        await InboxRedeliverAsync(run, counter);
        await InboxDispatcher(run).RunOnceAsync(default);
        await AssertProposed();

        async Task AssertWaiting()
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'cash-transfer' " +
                "AND SourceId=@s AND Status=@w AND ProposalId IS NULL", ("@c", CompanyA), ("@e", counter), ("@s", virman.Id),
                ("@w", (int)AccountingFinanceRejectionReversalStatusV1.WaitingOriginal)));
            // FNS-D236: the draft is never cancelled because of the rejection.
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId=@c AND Id=@d AND SourceId=@s AND Status=1 AND Version=1 " +
                "AND PostedJournalId IS NULL", ("@c", CompanyA), ("@d", draft), ("@s", virman.Id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
            Assert.Equal("WaitingOriginal", await ListedStatusAsync());
        }

        async Task AssertProposed()
        {
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals f JOIN accounting.JournalReversalProposals p " +
                "ON p.CompanyId=f.CompanyId AND p.Id=f.ProposalId WHERE f.CompanyId=@c AND f.EventId=@e AND f.Status=@p " +
                "AND p.SourceJournalId=@d AND p.Status=1 AND p.ProposedByUserId=@x AND p.PeriodId=@period AND p.AccountingDate=@on",
                ("@c", CompanyA), ("@e", counter), ("@p", (int)AccountingFinanceRejectionReversalStatusV1.Proposed), ("@d", draft),
                ("@x", InboxRejecter), ("@period", period), ("@on", reversalOn.ToDateTime(TimeOnly.MinValue))));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalReversalProposals"));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Id=@d AND Kind=1", ("@c", CompanyA), ("@d", draft)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE Kind=2"));
            Assert.Equal("Proposed", await ListedStatusAsync());
        }

        async Task<string?> ListedStatusAsync()
        {
            using var client = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA);
            using var response = await client.GetAsync("/api/v1/accounting/finance-rejections");
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
            var item = Assert.Single(JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal((counter, "cash-transfer", virman.Id), (item.GetProperty("eventId").GetGuid(),
                item.GetProperty("sourceKind").GetString(), item.GetProperty("sourceId").GetGuid()));
            return item.GetProperty("status").GetString();
        }
    }

    /// <summary>
    /// A prepared (unposted) normal draft of the transfer through the store's own create path: a synthetic approved mirror and
    /// rule, one debit/credit pair on the business day, prepared by <see cref="CarryMaker"/>. Its id is the journal it posts.
    /// </summary>
    private static async Task<Guid> InboxPrepareDraftAsync(Run run, Guid sourceId, DateOnly day)
    {
        const string purpose = "SENTETIK-transfer";
        var (debit, credit) = (new AccountRef(CompanyA, Guid.NewGuid()), new AccountRef(CompanyA, Guid.NewGuid()));
        var approvedAt = new DateTimeOffset(2026, 1, 2, 9, 0, 0, TimeSpan.Zero);
        var mirror = new AccountPlanMirrorV1(CompanyA, "SENTETIK-plan-v1", new string('a', 64), CarryChecker, approvedAt,
            [new AccountPlanMirrorRowV1(debit, "100", "SENTETIK borc"), new AccountPlanMirrorRowV1(credit, "102", "SENTETIK alacak")]);
        var rule = new NormalJournalPostingRuleV1(mirror, purpose, "SENTETIK-rule-1", CarryChecker, approvedAt,
            [new NormalJournalMappingV1("SENTETIK-debit", PostingSide.Debit, debit), new NormalJournalMappingV1("SENTETIK-credit", PostingSide.Credit, credit)]);
        var id = Guid.NewGuid();
        var request = new PostingRequest("SENTETIK-inbox-draft", "SENTETIK-draft-" + sourceId.ToString("N"), id,
            new SourceReference(CompanyA, sourceId, purpose), "SENTETIK-rule-1", Currency,
            new PostingDates(day, day, null, new DateTimeOffset(day.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero)),
            [
                new ProposedLine("SENTETIK-debit", debit, PostingSide.Debit, 100m),
                new ProposedLine("SENTETIK-credit", credit, PostingSide.Credit, 100m),
            ]);
        var draft = NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, CarryMaker, mirror, rule).Draft!;
        await using var scope = OpenCarry(run, CarryMaker);
        await scope.Store.CreateNormalDraftAsync(draft, _ => Task.CompletedTask,
            CarryMetadata(CarryMaker, NormalJournalPermissionNamesV1.DraftCreate));
        // kural: a draft that is not in TL is posted only with the rate of every line. The lines' TL amount is 100 (2,5 at 40).
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE accounting.NormalJournalDraftLines SET ForeignCurrencyId = @u, ForeignAmount = 2.5, ExchangeRate = 40, RateDate = @d, " +
            "RateType = N'SENTETIK', RateSource = N'settings-rate' WHERE DraftId = @i; SELECT IIF(@@ROWCOUNT = 2, 1, 0)",
            ("@u", Currency), ("@d", day.ToDateTime(TimeOnly.MinValue)), ("@i", id)));
        return id;
    }

    private sealed partial class Run
    {
        /// <summary>A SENTETIK role with the given permissions for the development user in company A (no production grant).</summary>
        public async Task<Guid> InboxGrantAsync(string developmentUser, params string[] permissions)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var link = await db.ExternalIdentities.SingleOrDefaultAsync(
                identity => identity.Issuer == BootstrapIdentityOptions.Issuer && identity.Subject == developmentUser);
            var actor = link?.UserId ?? Guid.NewGuid();
            if (link is null)
            {
                db.Users.Add(new UserAccount(actor, "SENTETIK Finance rejection reader", null));
                db.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, developmentUser));
            }

            var roleId = Guid.NewGuid();
            var role = new RoleDefinition(roleId, $"FIN-INBOX-{roleId:N}", "SENTETIK Finance rejection inbox test role", true);
            foreach (var permission in permissions.Distinct(StringComparer.Ordinal))
                role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, CompanyA, DateTimeOffset.UtcNow.AddMinutes(-1), null,
                approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, CompanyA);
            db.Roles.Add(role);
            db.RoleAssignments.Add(assignment);
            await db.SaveChangesAsync();
            return actor;
        }
    }
}

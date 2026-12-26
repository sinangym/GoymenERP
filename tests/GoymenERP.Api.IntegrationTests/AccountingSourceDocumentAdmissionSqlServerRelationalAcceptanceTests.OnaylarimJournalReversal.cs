using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// proje item G over the real host and real SQL Server: Onaylarım
/// (GET/POST /api/v1/work/decisions/accounting.journal-reversal.v1/{id}). The manager's approval has two saved outcomes:
/// <c>Approved</c> (one reversal journal) or <c>AwaitingGeneralManager</c> (one General Manager step, no journal); the first
/// approver's rejection goes through the owner's rejection command. The company limit is recorded through the real Settings
/// command; only the money currency candidates are synthetic (the voucher currency is not a Settings catalog currency).
/// Every amount, grant and proposal is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OnaylarimKind = "accounting.journal-reversal.v1";
    private const string JournalGmLimitVersions =
        SettingsCompanyPolicyEndpoints.CompanyPolicyPath + "/accounting-journal-gm-approval-limit/versions";

    [SqlServerFact]
    public async Task Onaylarim_manager_approval_waits_for_the_general_manager_without_a_limit_and_above_it_and_approves_at_the_limit()
    {
        await using var run = await Run.StartAsync(true, JournalCurrency("TRY")); await OpenVoucherPeriod(run);
        var manager = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve);
        await run.GrantAsync(TestUsers.CompanyA, SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage);
        using var client = run.Client(TestUsers.CompanyAViewer);
        using var editor = run.Client(TestUsers.CompanyA);

        // No limit recorded (version 0): the manager's approval is saved and the General Manager decides next.
        var (journal1, first) = await LinkedProposalOnSql(run, 1);
        var preview = await OnaylarimPreviewAsync(client, first);
        Assert.Equal(("1", true, true, false), (preview.GetProperty("sourceVersion").GetString(), preview.GetProperty("pending").GetBoolean(),
            preview.GetProperty("rejectionSupported").GetBoolean(), preview.GetProperty("approvalReasonRequired").GetBoolean()));
        var key = Key("onaylarim-no-limit");
        var saved = await OnaylarimDecideAsync(client, first, key, true, null);
        Assert.Equal(("AwaitingGeneralManager", false), (saved.GetProperty("state").GetString(), saved.GetProperty("replayed").GetBoolean()));
        // A second click with the same key: the same saved outcome as a replay, never 503.
        var again = await OnaylarimDecideAsync(client, first, key, true, null);
        Assert.Equal(("AwaitingGeneralManager", true, saved.GetProperty("originalCorrelationId").GetString()),
            (again.GetProperty("state").GetString(), again.GetProperty("replayed").GetBoolean(), again.GetProperty("originalCorrelationId").GetString()));
        await AssertWaitingOnSql(run, first, journal1, manager, null, 0, true);
        var total = await run.ScalarAsync<decimal>(
            "SELECT TotalDebit FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", first));
        var preview2 = await OnaylarimPreviewAsync(client, first);
        Assert.Equal((false, false), (preview2.GetProperty("pending").GetBoolean(), preview2.GetProperty("rejectionSupported").GetBoolean()));

        // A recorded limit one kuruş below the journal: above the limit, the General Manager decides next.
        await RecordJournalGmLimitAsync(editor, "0", total - 0.01m);
        var (journal2, second) = await LinkedProposalOnSql(run, 2);
        var above = await OnaylarimDecideAsync(client, second, Key("onaylarim-above"), true, null);
        Assert.Equal(("AwaitingGeneralManager", false), (above.GetProperty("state").GetString(), above.GetProperty("replayed").GetBoolean()));
        await AssertWaitingOnSql(run, second, journal2, manager, total - 0.01m, 1, true);

        // A limit equal to the journal: no General Manager; the manager's approval posts one reversal journal.
        await RecordJournalGmLimitAsync(editor, "1", total);
        var (journal3, third) = await LinkedProposalOnSql(run, 3);
        var approveKey = Key("onaylarim-at-limit");
        var approved = await OnaylarimDecideAsync(client, third, approveKey, true, null);
        Assert.Equal(("Approved", false), (approved.GetProperty("state").GetString(), approved.GetProperty("replayed").GetBoolean()));
        var approvedAgain = await OnaylarimDecideAsync(client, third, approveKey, true, null);
        Assert.Equal(("Approved", true), (approvedAgain.GetProperty("state").GetString(), approvedAgain.GetProperty("replayed").GetBoolean()));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=2 AND Version=2 " +
            "AND DecidedByUserId=@m AND ReversalJournalId IS NOT NULL", ("@c", CompanyA), ("@p", third), ("@m", manager)));
        Assert.Equal(1, await ReversalJournalCountOnSql(run, journal3));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p", ("@c", CompanyA), ("@p", third)));
    }

    [SqlServerFact]
    public async Task Onaylarim_rejects_once_refuses_the_proposer_and_a_non_TRY_journal_waits_for_the_general_manager()
    {
        await using var run = await Run.StartAsync(true, JournalCurrency("EUR")); await OpenVoucherPeriod(run);
        var manager = await run.GrantAsync(TestUsers.CompanyAViewer, AccountingJournalReversalPermissionNamesV1.Approve,
            ErpPermissions.AccountingJournalsRead);
        var proposer = await run.GrantAsync(TestUsers.CompanyA, AccountingJournalReversalPermissionNamesV1.Approve,
            SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage);
        using var client = run.Client(TestUsers.CompanyAViewer);
        using var own = run.Client(TestUsers.CompanyA);

        // (ii) The proposer may neither see nor reject their own proposal through Onaylarım; nothing changes.
        var (general, period, day) = await PostedSourceOnSql(run, 1);
        var mine = Guid.NewGuid();
        await ProposeGeneralReversalByOnSql(run, mine, general, period, day, proposer);
        using (var response = await own.GetAsync(OnaylarimPath(mine))) Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using (var response = await own.SendAsync(OnaylarimCommand(mine, Key("onaylarim-own"), false, "SENTETIK kendi reddi")))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=1 AND Version=1 AND DecidedByUserId IS NULL",
            ("@c", CompanyA), ("@p", mine)));
        // A reject without a reason is invalid.
        using (var response = await client.SendAsync(OnaylarimCommand(mine, Key("onaylarim-no-reason"), false, null)))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // (i) The manager rejects a Finance-linked proposal through Onaylarım: one rejection, the Finance rejection waits again.
        var (journal, linked) = await LinkedProposalOnSql(run, 2);
        var eventId = await run.ScalarAsync<Guid>("SELECT EventId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND ProposalId=@p",
            ("@c", CompanyA), ("@p", linked));
        var key = Key("onaylarim-reject");
        const string reason = "SENTETIK onaylarim muhasebe muduru reddi";
        var rejected = await OnaylarimDecideAsync(client, linked, key, false, reason);
        Assert.Equal(("Rejected", false), (rejected.GetProperty("state").GetString(), rejected.GetProperty("replayed").GetBoolean()));
        var replayed = await OnaylarimDecideAsync(client, linked, key, false, reason);
        Assert.Equal(("Rejected", true), (replayed.GetProperty("state").GetString(), replayed.GetProperty("replayed").GetBoolean()));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=3 AND Version=2 " +
            "AND DecidedByUserId=@m AND DecisionReason=@r AND ReversalJournalId IS NULL",
            ("@c", CompanyA), ("@p", linked), ("@m", manager), ("@r", reason)));
        Assert.Equal(5, await run.ScalarAsync<int>("SELECT Status FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e",
            ("@c", CompanyA), ("@e", eventId)));
        Assert.Equal(0, await ReversalJournalCountOnSql(run, journal));
        using (var list = await client.GetAsync("/api/v1/accounting/finance-rejections"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var item = JsonDocument.Parse(await list.Content.ReadAsStringAsync()).RootElement.GetProperty("items").EnumerateArray()
                .Single(x => x.GetProperty("eventId").GetGuid() == eventId);
            Assert.Equal("manager", item.GetProperty("rejectedByStep").GetString());
        }
        using (var inbox = await client.GetAsync(WorkInboxEndpoints.Path))
        {
            Assert.Equal(HttpStatusCode.OK, inbox.StatusCode);
            Assert.DoesNotContain(linked.ToString("D"), await inbox.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }

        // S9a-2: a new proposal for the same Finance rejection; a non-TRY journal always waits for the General Manager,
        // even with a recorded limit far above the journal.
        await RecordJournalGmLimitAsync(own, "0", 9_999_999.99m);
        var next = Guid.NewGuid();
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            var view = await ReversalPosting(scope.ServiceProvider).ProposeFinanceRejectionReversalAsync(eventId,
                new(next, period, day, day, null, "SENTETIK onaylarim yeniden"), VoucherChecker, _ => Task.CompletedTask,
                VoucherMetadata(VoucherChecker) with { PermissionCode = AccountingJournalReversalPermissionNamesV1.Propose });
            Assert.Equal(("Proposed", next), (view.Status, view.ProposalId!.Value));
        }
        var waiting = await OnaylarimDecideAsync(client, next, Key("onaylarim-eur"), true, null);
        Assert.Equal(("AwaitingGeneralManager", false), (waiting.GetProperty("state").GetString(), waiting.GetProperty("replayed").GetBoolean()));
        await AssertWaitingOnSql(run, next, journal, manager, 9_999_999.99m, 1, false);
    }

    private static Action<IServiceCollection> JournalCurrency(string code) =>
        services => services.AddScoped<ISettingsMoneyCandidateReader>(_ => new JournalCurrencyCandidates(code));

    /// <summary>
    /// The voucher's currency under the given ISO code; the rest of Settings (the limit) is the real host's. A non-TRY voucher
    /// currency comes with the company's one TRY candidate under another id, as the rule needs exactly one TRY (fail-closed).
    /// </summary>
    private sealed class JournalCurrencyCandidates(string code) : ISettingsMoneyCandidateReader
    {
        private static readonly Guid OtherTurkishLira = Guid.Parse("00000000-0000-4000-8000-0000000007e1");

        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>(code == AccountingGeneralManagerApprovalPolicyV1.TurkishLiraCode
                ? [new(Request(CompanyA).CurrencyId, code, "SENTETIK " + code)]
                : [new(OtherTurkishLira, AccountingGeneralManagerApprovalPolicyV1.TurkishLiraCode, "SENTETIK TL"),
                    new(Request(CompanyA).CurrencyId, code, "SENTETIK " + code)]);
    }

    /// <summary>A posted voucher journal, its Finance draft and the Finance rejection that proposed its reversal.</summary>
    private static async Task<(Guid Journal, Guid Proposal)> LinkedProposalOnSql(Run run, int n)
    {
        var (journal, period, day) = await PostedSourceOnSql(run, n);
        var payment = Guid.NewGuid();
        await SeedPostedNormalDraft(run, payment, journal, period);
        var rejection = FinanceRejection(payment, day);
        Assert.Equal(AccountingFinanceRejectionReversalStatusV1.Proposed, await AcceptFinanceRejection(run, rejection));
        return (journal, await run.ScalarAsync<Guid>("SELECT ProposalId FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e",
            ("@c", CompanyA), ("@e", rejection.EventId)));
    }

    private static async Task AssertWaitingOnSql(Run run, Guid proposal, Guid journal, Guid manager, decimal? limit, long limitVersion, bool turkishLira)
    {
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId=@c AND Id=@p AND Status=4 AND Version=2 " +
            "AND DecidedByUserId IS NULL AND ReversalJournalId IS NULL", ("@c", CompanyA), ("@p", proposal)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalGeneralManagerSteps WHERE CompanyId=@c AND ProposalId=@p AND Status=1 " +
            "AND ManagerApprovedBy=@m AND LimitVersion=@v AND JournalIsTurkishLira=@t " +
            "AND ((@l IS NULL AND LimitTl IS NULL) OR LimitTl=@l)",
            ("@c", CompanyA), ("@p", proposal), ("@m", manager), ("@v", limitVersion), ("@t", turkishLira), ("@l", (object?)limit ?? DBNull.Value)));
        Assert.Equal(0, await ReversalJournalCountOnSql(run, journal));
    }

    private static Task<int> ReversalJournalCountOnSql(Run run, Guid journal) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId=@c AND Kind=2 AND LinkedJournalId=@j", ("@c", CompanyA), ("@j", journal));

    private static async Task RecordJournalGmLimitAsync(HttpClient editor, string expectedVersion, decimal limit)
    {
        var request = Command(HttpMethod.Post, JournalGmLimitVersions, Key("gm-limit-" + expectedVersion));
        request.Content = JsonContent.Create(new RecordAccountingJournalGmApprovalLimitRequestV1(expectedVersion,
            limit.ToString("0.00", CultureInfo.InvariantCulture), "SENTETIK onaylarim limiti"));
        using var response = await editor.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static string OnaylarimPath(Guid proposal) => $"/api/v1/work/decisions/{OnaylarimKind}/{proposal:D}";

    private static async Task<JsonElement> OnaylarimPreviewAsync(HttpClient client, Guid proposal)
    {
        using var response = await client.GetAsync(OnaylarimPath(proposal));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<JsonElement> OnaylarimDecideAsync(HttpClient client, Guid proposal, string key, bool approve, string? reason)
    {
        using var response = await client.SendAsync(OnaylarimCommand(proposal, key, approve, reason));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static HttpRequestMessage OnaylarimCommand(Guid proposal, string key, bool approve, string? reason)
    {
        var request = Command(HttpMethod.Post, OnaylarimPath(proposal), key);
        request.Content = JsonContent.Create(new { expectedVersion = "1", approve, reason });
        return request;
    }
}

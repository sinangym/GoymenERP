using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D248 over the real host and SQL: the person
/// who recorded the cash transfer in Finance (the received Finance source's <c>RecordedBy</c>) holds the approve grant but is
/// refused at the Accounting Manager step of its virman journal with the coded 422 (<c>excluded_actor:recorder</c>); nothing
/// is posted; another manager posts exactly one journal. Synthetic actors and amounts.
/// </summary>
public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D248_virman_recorder_is_refused_at_the_manager_step_with_the_code_and_another_manager_posts_once()
    {
        var limit = new S26cSwitchableLimit(1000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, recorder, _, periodId) = await S26cActorsAndPeriodAsync(run, "fns-d248");
        var otherManager = await run.GrantAsync(GeneralManagerUser, CompanyA, [.. ApproverGrants, NormalJournalPermissionNamesV1.DraftApprove]);
        using var recorderClient = run.Client(Approver, CompanyA);
        using var otherClient = run.Client(GeneralManagerUser, CompanyA);

        var draftId = await S26cCreateDraftAsync(run, preparer, 100m, "finance.cash-transfer");
        await FnsD248SeedSourceAsync(run, draftId, recorder);

        using (var refused = await recorderClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-fns-d248-recorder")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal((NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, "excluded_actor:recorder"),
                (Code(problem), problem.GetProperty("field").GetString()));
        }
        Assert.Equal((0, 1), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));

        using (var posted = await otherClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-fns-d248-other")))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            var body = await Json(posted);
            Assert.Equal(("Approved", otherManager), (body.GetProperty("status").GetString(), body.GetProperty("approvedByUserId").GetGuid()));
        }
        Assert.Equal((1, 2), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
        Assert.NotEqual(preparer, recorder);
    }

    /// <summary>
    /// proje kuralı (S26c): a virman draft whose received Finance source is missing never passes silently. The manager approve
    /// fails closed with 503 and nothing is posted; a source gone after the manager's approval makes the General Manager's
    /// approval and rejection 503 as well, and the draft keeps waiting without a journal.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D248_virman_draft_without_a_received_source_is_refused_503_at_both_steps_and_no_journal_is_written()
    {
        var limit = new S26cSwitchableLimit(1000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "fns-d248-no-source");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        var draftId = await S26cCreateDraftAsync(run, preparer, 100m, "finance.cash-transfer");
        using (var refused = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-fns-d248-no-source")))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal((0, 1), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));

        limit.Value = 99.99m;
        await FnsD248SeedSourceAsync(run, draftId, Guid.NewGuid());
        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-fns-d248-no-source-manager")))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        Assert.Equal(1, await run.ScalarAsync<int>("DELETE FROM accounting.FinanceJournalSources WHERE CompanyId = @c "
            + "AND SourceId = (SELECT SourceId FROM accounting.NormalJournalDrafts WHERE Id = @d); SELECT @@ROWCOUNT;",
            ("@c", CompanyA), ("@d", draftId)));
        using (var approve = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-fns-d248-no-source-gm")))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, approve.StatusCode);
        using (var reject = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, false, 2, "SENTETIK-fns-d248-no-source-gm-r", "SENTETIK")))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, reject.StatusCode);
        Assert.Equal((0, 4), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>
    /// inceleme / P3-1: a virman draft prepared without any received Finance source (an approved package resolves the
    /// transfer through Finance's authorized read) takes its recorder from that same Finance read. At the General Manager step
    /// the recorder reads CanDecide false with <c>excluded_actor:recorder</c> and is refused with the coded 422; another General
    /// Manager posts exactly one journal and a replay writes no second one. Finance's read is the synthetic owner here.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D248_virman_without_a_received_source_takes_the_Finance_read_recorder_who_is_refused_at_the_general_manager_step()
    {
        var limit = new S26cSwitchableLimit(1000m);
        var transfers = new FnsD248FinanceTransfers();
        await using var run = await Run.StartAsync(services =>
        {
            limit.Register(services);
            services.AddScoped<IFinanceJournalSourceHoldPortV1>(_ => transfers);
        });
        var (preparer, manager, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "fns-d248-finance-read");
        var otherGeneralManager = await run.GrantAsync(TestUsers.NoAssignment, CompanyA,
            AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using var managerClient = run.Client(Approver, CompanyA);
        using var recorderClient = run.Client(GeneralManagerUser, CompanyA);
        using var otherClient = run.Client(TestUsers.NoAssignment, CompanyA);

        limit.Value = 99.99m;
        var draftId = await S26cCreateDraftAsync(run, preparer, 100m, "finance.cash-transfer");
        transfers.Seed(await run.ScalarAsync<Guid>("SELECT SourceId FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", draftId)),
            generalManager);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceJournalSources WHERE CompanyId = @c",
            ("@c", CompanyA)));

        using (var waiting = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-p2-1-manager")))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());

        using (var list = await recorderClient.GetAsync(ReversalProposalsPath + "/awaiting-general-manager"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var item = Assert.Single((await Json(list)).GetProperty("items").EnumerateArray(), x => x.GetProperty("proposalId").GetGuid() == draftId);
            Assert.Equal((false, "excluded_actor:recorder"),
                (item.GetProperty("canDecide").GetBoolean(), item.GetProperty("cannotDecideReason").GetString()));
        }
        using (var refused = await recorderClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-p2-1-gm-recorder")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal((NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, "excluded_actor:recorder"),
                (Code(problem), problem.GetProperty("field").GetString()));
        }
        Assert.Equal((0, 4), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));

        using (var approved = await otherClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-p2-1-gm-other")))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            var draft = (await Json(approved)).GetProperty("draft");
            Assert.Equal(("Approved", otherGeneralManager), (draft.GetProperty("status").GetString(), draft.GetProperty("approvedByUserId").GetGuid()));
        }
        using (var replay = await otherClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-p2-1-gm-other")))
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal((1, 2), (await S26cJournalCountAsync(run, draftId), await S26cDraftStatusAsync(run, draftId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.True(transfers.Reads > 0);
        Assert.NotEqual(manager, generalManager);
    }

    /// <summary>
    /// FNS-D259: a USD → USD cash-transfer draft seeded past the resolver's TL brake (a synthetic source, as an existing or
    /// otherwise prepared draft would be) needs the General Manager (S26.3, not TRY; JournalIsTurkishLira = 0). Their approval is
    /// refused because its lines state no rate: the coded 422 that says what to do, before the missing USD money profile (503) is
    /// even asked, again on retry, and no journal is written.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D259_a_USD_virman_draft_seeded_past_the_TL_brake_is_refused_at_the_general_manager_with_422_and_writes_no_journal()
    {
        var usd = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;
        var limit = new S26cSwitchableLimit(1000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "usd-virman");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        var draftId = await S26cCreateDraftAsync(run, preparer, 100m, "finance.cash-transfer", currency: usd);
        await FnsD248SeedSourceAsync(run, draftId, Guid.NewGuid());
        using (var manager = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-usd-virman-manager")))
            Assert.Equal("AwaitingGeneralManager", (await Json(manager)).GetProperty("status").GetString());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps "
            + "WHERE DraftId = @d AND JournalIsTurkishLira = 0 AND TotalDebit = 100", ("@d", draftId)));
        // kural: no rate on the lines, so the posting is refused with its own code; the General Manager completes nothing.
        using (var decided = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-usd-virman-gm")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, decided.StatusCode);
            Assert.Equal(AccountingStoreCodes.TlEquivalentMissing, Code(await Json(decided)));
        }
        using (var again = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-usd-virman-gm")))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Id = @d AND PostedJournalId IS NULL",
            ("@d", draftId)));
    }

    /// <summary>Stores the received Finance virman source of <paramref name="draftId"/>'s transfer naming <paramref name="recorder"/>.</summary>
    private static async Task FnsD248SeedSourceAsync(Run run, Guid draftId, Guid recorder)
    {
        var transferId = await run.ScalarAsync<Guid>("SELECT SourceId FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", draftId));
        await using var context = run.Context(CompanyA);
        context.FinanceJournalSources.Add(FnsD248RecordedTransfer(transferId, recorder));
        await context.SaveChangesAsync();
    }

    /// <summary>The received Finance virman source (FinanceJournalSources) naming <paramref name="recorder"/>; SYNTHETIC.</summary>
    private static FinanceJournalSourceRow FnsD248RecordedTransfer(Guid transferId, Guid recorder)
    {
        var at = DateTimeOffset.UtcNow;
        var view = new CashTransferView(transferId, CompanyA,
            new CashTransferPreparation(CashTransferKind.SameCurrency, CashTransferAccountKind.Bank, Guid.NewGuid(),
                new MoneyText("100.00", Lira), new ProfileReference("SENTETIK-fns-d248", "1"), CashTransferAccountKind.Cash,
                Guid.NewGuid(), new MoneyText("100.00", Lira), new ProfileReference("SENTETIK-fns-d248", "1"), null,
                September1, null, null, null),
            recorder.ToString("D"), at, true, "1");
        var eventId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new FinanceCashTransferRecordedV1(eventId, view), FinanceJson.CreateOptions());
        return new FinanceJournalSourceRow
        {
            Id = eventId, CompanyId = CompanyA, SourceId = transferId, SourceKind = NormalJournalSourceKindsV1.RecordedCashTransfer,
            SourceVersion = "1", CurrencyId = Lira, AmountText = "100.00", OwnerProfileId = "SENTETIK-fns-d248",
            OwnerProfileVersion = "1", OccurredOn = September1, RecordedAtUtc = at, ReceivedAtUtc = at,
            SourceHash = AccountingInventoryCostSourceValidationV1.Sha256(json), SourceJson = json,
        };
    }

    /// <summary>Finance's authorized cash-transfer detail of one confirmed synthetic transfer.</summary>
    private sealed class FnsD248FinanceTransfers : IFinanceJournalSourceHoldPortV1
    {
        private Guid transferId;
        private Guid recorder;
        private int reads;

        public int Reads => Volatile.Read(ref reads);

        public void Seed(Guid transfer, Guid recordedBy) => (transferId, recorder) = (transfer, recordedBy);

        public Task<Guid?> CashTransferRecorderAsync(Guid companyId, Guid id, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult<Guid?>(id == transferId && companyId == CompanyA ? recorder : null);
        }

        public Task<IFinanceJournalSourceHoldV1> HoldAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

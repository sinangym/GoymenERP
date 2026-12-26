using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural (FNS-D251/D264, K-114) against a REAL SQL Server and the real host: the opening journal goes to the General Manager at
/// ANY amount (here 1000, with no Settings limit involved). The Accounting Manager's approval answers 200 with
/// <c>AwaitingGeneralManager</c> ("Genel Müdür onayı bekliyor") and writes no journal; only an authorised General Manager who
/// neither prepared nor first approved the draft posts it, exactly once. Every account, amount, user and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OpeningJournalCountSql =
        "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c AND PostingPurpose = N'accounting.opening-balance'";

    [SqlServerFact]
    public async Task K114_an_opening_journal_without_general_manager_authority_waits_and_posts_nothing()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "k114-sql-no-gm");
        await AwaitOpeningGeneralManagerAsync(run, draft.DraftId, "k114-sql-no-gm-manager");

        // A third SENTETIK person (neither preparer nor first approver) holds every read of the gate and the draft approval,
        // but not the General Manager's name.
        await GrantOpeningApproverAsync(run, TestUsers.NoAssignment);
        using (var denied = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key("k114-sql-no-gm-decide"),
                   TestUsers.NoAssignment))
        {
            Assert.True(denied.StatusCode == HttpStatusCode.Forbidden, await denied.Content.ReadAsStringAsync());
        }

        await AssertOpeningStillWaitsAsync(run, draft.DraftId);
    }

    [SqlServerFact]
    public async Task K114_an_authorised_general_manager_who_did_not_prepare_it_posts_the_opening_journal_exactly_once()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "k114-sql-gm");
        await AwaitOpeningGeneralManagerAsync(run, draft.DraftId, "k114-sql-gm-manager");
        Assert.Equal(0, await run.ScalarAsync<int>(OpeningJournalCountSql, ("@c", CompanyA)));

        var key = Key("k114-sql-gm-decide");
        using (var approved = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, key))
        {
            var body = await approved.Content.ReadAsStringAsync();
            Assert.True(approved.StatusCode == HttpStatusCode.OK, body);
            var view = JsonDocument.Parse(body).RootElement.GetProperty("draft");
            Assert.Equal((nameof(NormalJournalDraftStatusV1.Approved), draft.DraftId),
                (view.GetProperty("status").GetString(), view.GetProperty("postedJournalId").GetGuid()));
        }

        // A lost answer: the same key again is a replay; nothing more is posted.
        using (var replay = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, key))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }

        Assert.Equal(1, await run.ScalarAsync<int>(OpeningJournalCountSql, ("@c", CompanyA)));
        Assert.Equal(1000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a",
            ("@c", CompanyA), ("@a", Bank102)));
        Assert.Equal((int)NormalJournalDraftStatusV1.Approved, await run.ScalarAsync<int>(
            "SELECT Status FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", draft.DraftId)));
    }

    [SqlServerFact]
    public async Task K114_the_preparer_who_is_also_general_manager_cannot_approve_their_own_opening_journal()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "k114-sql-own");
        await AwaitOpeningGeneralManagerAsync(run, draft.DraftId, "k114-sql-own-manager");

        // The preparer holds the General Manager's name and every read of the gate: still refused (maker != checker).
        await GrantOpeningApproverAsync(run, Preparer);
        await run.GrantAsync(Preparer, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using (var own = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key("k114-sql-own-decide"), Preparer))
        {
            var body = await own.Content.ReadAsStringAsync();
            Assert.True(own.StatusCode == HttpStatusCode.UnprocessableEntity, body);
            Assert.Equal(NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker,
                JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        await AssertOpeningStillWaitsAsync(run, draft.DraftId);
    }

    /// <summary>The Accounting Manager's approval: 200, <c>AwaitingGeneralManager</c>, no journal id.</summary>
    private static async Task AwaitOpeningGeneralManagerAsync(Run run, Guid draftId, string key)
    {
        using var manager = await ApproveOpeningAsManagerAsync(run, Checker, draftId, Key(key));
        var body = await manager.Content.ReadAsStringAsync();
        Assert.True(manager.StatusCode == HttpStatusCode.OK, body);
        var view = JsonSerializer.Deserialize<NormalJournalDraftViewV1>(body, ReconciliationJson)!;
        Assert.Equal((nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager), (Guid?)null), (view.Status, view.PostedJournalId));
    }

    private static async Task AssertOpeningStillWaitsAsync(Run run, Guid draftId)
    {
        Assert.Equal(0, await run.ScalarAsync<int>(OpeningJournalCountSql, ("@c", CompanyA)));
        Assert.Equal((int)NormalJournalDraftStatusV1.AwaitingGeneralManager, await run.ScalarAsync<int>(
            "SELECT Status FROM accounting.NormalJournalDrafts WHERE Id = @d AND PostedJournalId IS NULL", ("@d", draftId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = @n",
            ("@c", CompanyA), ("@n", NormalJournalCommandNamesV1.GeneralManagerApproveDraft)));
    }
}

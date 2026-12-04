using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KIM-D80 (Sinan 2026-12-04) against real SQL Server through the real API: a stored foreign tax identity is changed or
/// removed only by a request with a reason that a DIFFERENT person with the approve permission (KIM-D76) decides; the
/// party does not move until then; the requester cannot decide it; an approval of a request whose identity moved is
/// stale; the audit keeps only masked numbers; the database holds the maker-checker and one-pending rules; the migration's
/// Down refuses (52544) while a request exists.
/// </summary>
public sealed partial class CounterpartyTaxIdentitySqlServerRelationalAcceptanceTests
{
    private const string ForeignChangeRequestedEvent = "counterparty.party.foreign-tax-identity.change-requested.v1";
    private const string ForeignChangeApprovedEvent = "counterparty.party.foreign-tax-identity.change-approved.v1";
    private const string ForeignRemovalApprovedEvent = "counterparty.party.foreign-tax-identity.removal-approved.v1";
    private const string ForeignChangeRejectedEvent = "counterparty.party.foreign-tax-identity.change-rejected.v1";

    [SqlServerFact]
    public async Task A_foreign_identity_change_or_removal_stays_pending_until_a_different_person_approves_it()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        using var checker = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyA);
        var party = await CreateAsync(maker, "Yurt Disi Degisim");
        await EnterForeignAsync(maker, party, "1", "DE", "DE123456789");

        // Nothing to change: a party without a foreign identity (its first entry is direct) or with a VKN (KIM-D79). KIM-D84:
        // the number of a stored lone country is its direct first entry too (KIM-D78), never a request.
        var bare = await CreateAsync(maker, "Yurt Disi Kimliksiz");
        var domestic = await CreateAsync(maker, "Yurt Ici Kimlikli");
        await EnterAsync(maker, domestic, Vkn);
        var lone = await CreateAsync(maker, "Yurt Disi Yalniz Ulke");
        await EnterForeignAsync(maker, lone, "1", "DE", null);
        foreach (var (target, version, code) in new[]
                 {
                     (bare, "1", "tax_identity_not_set"),
                     (domestic, "2", "tax_identity_kind_conflict"),
                     (party, "2", "tax_identity_unchanged"),
                     (lone, "2", "foreign_tax_number_entry_is_direct"),
                 })
        {
            NewKey(maker);
            using var refused = await PutAsync(maker, ForeignChangePathFor(target),
                ChangeBody(version, "change", " de ", " DE123456789 ", "Aynı veya olmayan kimlik"));
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(code, (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        // Malformed requests are 400 and write nothing: an unknown operation, values with a removal, a change without a
        // country, a placeholder number, a missing reason.
        foreach (var invalid in new[]
                 {
                     ChangeBody("2", "rename", "FR", null, "Gerekçe"),
                     ChangeBody("2", "remove", "FR", null, "Gerekçe"),
                     ChangeBody("2", "remove", null, "DE123456789", "Gerekçe"),
                     ChangeBody("2", "change", "  ", null, "Gerekçe"),
                     ChangeBody("2", "change", "FR", "1111111111", "Gerekçe"),
                     ChangeBody("2", "change", "FR", null, "   "),
                 })
        {
            NewKey(maker);
            using var refused = await PutAsync(maker, ForeignChangePathFor(party), invalid);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal(0, await CountForeignRequestsAsync(test, party));
        Assert.Equal(0, await CountForeignRequestsAsync(test, lone));
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND [ForeignTaxCountryCode]=N'DE' AND [ForeignTaxNumber] IS NULL AND [Version]=2;",
            lone));

        // The request is stored pending with its reason; the party does not move. The same key replays.
        NewKey(maker);
        var change = ChangeBody("2", "change", " fr ", " FR12345678901 ", "Ülke yanlış girilmiş");
        using (var requested = await PutAsync(maker, ForeignChangePathFor(party), change))
        {
            Assert.Equal(HttpStatusCode.NoContent, requested.StatusCode);
        }

        using (var replay = await PutAsync(maker, ForeignChangePathFor(party), change))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        // The same key with another payload is a conflict and stores nothing new.
        using (var reused = await PutAsync(maker, ForeignChangePathFor(party),
                   ChangeBody("2", "change", "FR", null, "Ülke yanlış girilmiş")))
        {
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
            Assert.Equal("idempotency_conflict", (await JsonAsync(reused)).GetProperty("code").GetString());
        }

        var pendingView = await ReadAsync(maker, PathFor(party));
        Assert.Equal("DE", pendingView.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal("DE123456789", pendingView.GetProperty("foreignTaxNumber").GetString());
        Assert.Equal("2", pendingView.GetProperty("version").GetString());
        var pending = pendingView.GetProperty("pendingForeignChange");
        Assert.Equal("pending", pending.GetProperty("status").GetString());
        Assert.Equal("change", pending.GetProperty("operation").GetString());
        Assert.Equal("DE", pending.GetProperty("currentCountryCode").GetString());
        Assert.Equal("DE123456789", pending.GetProperty("currentTaxNumber").GetString());
        Assert.Equal("FR", pending.GetProperty("proposedCountryCode").GetString());
        Assert.Equal("FR12345678901", pending.GetProperty("proposedTaxNumber").GetString());
        Assert.Equal("Ülke yanlış girilmiş", pending.GetProperty("reason").GetString());
        Assert.Empty(pending.GetProperty("proposedDuplicates").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, pendingView.GetProperty("lastDecidedForeignChange").ValueKind);
        Assert.Equal(JsonValueKind.Null, pendingView.GetProperty("pendingChange").ValueKind);
        Assert.True(pendingView.GetProperty("viewer").GetProperty("isRequesterOfPendingForeignChange").GetBoolean());
        Assert.False(pendingView.GetProperty("viewer").GetProperty("isRequesterOfPending").GetBoolean());
        var requestId = pending.GetProperty("id").GetGuid();
        var checkerView = await ReadAsync(checker, PathFor(party));
        Assert.False(checkerView.GetProperty("viewer").GetProperty("isRequesterOfPendingForeignChange").GetBoolean());
        Assert.True(checkerView.GetProperty("viewer").GetProperty("canApprove").GetBoolean());
        Assert.Equal(1, await CountForeignRequestsAsync(test, party));
        // The request's audit keeps the numbers masked.
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType]=@Event AND [EntityType]=N'Counterparty.PartyForeignTaxIdentityChangeRequest' AND [Reason]=N'Ülke yanlış girilmiş' AND [AfterJson] LIKE N'%*********8901%' AND [AfterJson] NOT LIKE N'%FR12345678901%' AND [AfterJson] NOT LIKE N'%DE123456789%';",
            party, ForeignChangeRequestedEvent));

        // One pending request per party.
        NewKey(maker);
        using (var second = await PutAsync(maker, ForeignChangePathFor(party),
                   ChangeBody("2", "remove", null, null, "İkinci talep")))
        {
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal("tax_identity_change_pending", (await JsonAsync(second)).GetProperty("code").GetString());
        }

        // The maker holds approve too, and is still refused: the rule, not the grant.
        foreach (var decision in new[] { "approve", "reject" })
        {
            NewKey(maker);
            using var self = await PutAsync(maker, ForeignDecisionPathFor(party), DecisionBody("2", requestId, decision));
            Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
            Assert.Equal("tax_identity_self_decision", (await JsonAsync(self)).GetProperty("code").GetString());
        }

        // A reader without the approve grant cannot decide; a stale version is a conflict.
        using var viewer = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyAViewer);
        NewKey(viewer);
        using (var denied = await PutAsync(viewer, ForeignDecisionPathFor(party), DecisionBody("2", requestId, "approve")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        NewKey(checker);
        using (var stale = await PutAsync(checker, ForeignDecisionPathFor(party), DecisionBody("1", requestId, "approve")))
        {
            Assert.Equal("version_conflict", (await JsonAsync(stale)).GetProperty("code").GetString());
        }

        Assert.Equal("DE", (await ReadAsync(maker, PathFor(party))).GetProperty("foreignTaxCountryCode").GetString());

        // Another person approves: the proposal is written, one new version, one audit event with masked numbers.
        NewKey(checker);
        var approve = DecisionBody("2", requestId, "approve", "Ticaret sicili görüldü");
        using (var approved = await PutAsync(checker, ForeignDecisionPathFor(party), approve))
        {
            Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        }

        using (var replay = await PutAsync(checker, ForeignDecisionPathFor(party), approve))
        {
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        }

        using (var reused = await PutAsync(checker, ForeignDecisionPathFor(party),
                   DecisionBody("2", requestId, "reject", "Ticaret sicili görüldü")))
        {
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
            Assert.Equal("idempotency_conflict", (await JsonAsync(reused)).GetProperty("code").GetString());
        }

        var afterApproval = await ReadAsync(maker, PathFor(party));
        Assert.Equal("FR", afterApproval.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal("FR12345678901", afterApproval.GetProperty("foreignTaxNumber").GetString());
        Assert.Equal("3", afterApproval.GetProperty("version").GetString());
        Assert.Equal(JsonValueKind.Null, afterApproval.GetProperty("pendingForeignChange").ValueKind);
        var decided = afterApproval.GetProperty("lastDecidedForeignChange");
        Assert.Equal("approved", decided.GetProperty("status").GetString());
        Assert.Equal("Ticaret sicili görüldü", decided.GetProperty("decisionNote").GetString());
        Assert.NotEqual(decided.GetProperty("requestedBy").GetString(), decided.GetProperty("decidedBy").GetString());
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [BeforeJson] LIKE N'%*******6789%' AND [AfterJson] LIKE N'%*********8901%' AND [AfterJson] NOT LIKE N'%FR12345678901%' AND [ApprovalContextJson] IS NOT NULL;",
            party, ForeignChangeApprovedEvent));

        // A decided request is not decided again.
        NewKey(checker);
        using (var again = await PutAsync(checker, ForeignDecisionPathFor(party), DecisionBody("3", requestId, "reject")))
        {
            Assert.Equal("tax_identity_change_not_pending", (await JsonAsync(again)).GetProperty("code").GetString());
        }

        // KIM-D80 removal: a rejection leaves the identity; an approval leaves the party with none.
        var removalId = await RequestForeignChangeAsync(maker, party, "3", "remove", null, null, "Kayıtlı kimlik geçersiz");
        NewKey(checker);
        using (var rejected = await PutAsync(checker, ForeignDecisionPathFor(party),
                   DecisionBody("3", removalId, "reject", "Belge yok")))
        {
            Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);
        }

        var afterRejection = await ReadAsync(maker, PathFor(party));
        Assert.Equal("FR", afterRejection.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal("3", afterRejection.GetProperty("version").GetString());
        Assert.Equal("rejected", afterRejection.GetProperty("lastDecidedForeignChange").GetProperty("status").GetString());
        Assert.Equal("remove", afterRejection.GetProperty("lastDecidedForeignChange").GetProperty("operation").GetString());
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
            removalId, ForeignChangeRejectedEvent));

        var secondRemovalId = await RequestForeignChangeAsync(maker, party, "3", "remove", null, null, "Kayıtlı kimlik geçersiz");
        NewKey(checker);
        using (var removed = await PutAsync(checker, ForeignDecisionPathFor(party), DecisionBody("3", secondRemovalId, "approve")))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        var afterRemoval = await ReadAsync(maker, PathFor(party));
        Assert.Equal(JsonValueKind.Null, afterRemoval.GetProperty("foreignTaxCountryCode").ValueKind);
        Assert.Equal(JsonValueKind.Null, afterRemoval.GetProperty("foreignTaxNumber").ValueKind);
        Assert.Equal("4", afterRemoval.GetProperty("version").GetString());
        Assert.Equal(1, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event AND [AfterJson] LIKE N'%\"ForeignTaxCountryCode\":null%';",
            party, ForeignRemovalApprovedEvent));
        Assert.Equal(3, await CountForeignRequestsAsync(test, party));
    }

    [SqlServerFact]
    public async Task An_approval_is_stale_once_the_foreign_identity_moved_and_another_company_never_sees_the_requests()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        using var checker = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyA);
        var party = await CreateAsync(maker, "Yurt Disi Bayat");
        var neighbour = await CreateAsync(maker, "Yurt Disi Komsu");
        await EnterForeignAsync(maker, party, "1", "DE", null);
        await EnterForeignAsync(maker, neighbour, "1", "FR", "FR12345678901");

        // A change of the lone country: the pending proposal carries the duplicate warning for its pair (KIM-D77).
        var requestId = await RequestForeignChangeAsync(maker, party, "2", "change", "FR", "FR12345678901", "Ülke yanlış");
        var warned = Assert.Single((await ReadAsync(checker, PathFor(party)))
            .GetProperty("pendingForeignChange").GetProperty("proposedDuplicates").EnumerateArray());
        Assert.Equal(neighbour, warned.GetProperty("partyId").GetGuid());

        // KIM-D78: the number added to the stored lone country is a direct first entry; the request is now stale.
        await EnterForeignAsync(maker, party, "2", "DE", "DE123456789");
        NewKey(checker);
        using (var stale = await PutAsync(checker, ForeignDecisionPathFor(party), DecisionBody("3", requestId, "approve")))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("tax_identity_change_stale", (await JsonAsync(stale)).GetProperty("code").GetString());
        }

        Assert.Equal("DE123456789", await test.ScalarAsync<string>(
            "SELECT [ForeignTaxNumber] FROM [counterparty].[Parties] WHERE [Id]=@Party;", party));
        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId]=CONVERT(nvarchar(36), @Party) AND [EventType]=@Event;",
            party, ForeignChangeApprovedEvent));
        // A stale request can still be rejected, which frees the pending slot.
        NewKey(checker);
        using (var rejected = await PutAsync(checker, ForeignDecisionPathFor(party), DecisionBody("3", requestId, "reject")))
        {
            Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);
        }

        // Company fence: company B links the card and sees neither A's requests nor a decision path for them.
        using var companyB = test.Client(TestCompanyIds.CompanyB);
        using (var link = await companyB.PostAsJsonAsync($"/api/v1/counterparties/{party}/company-account", new { roles = 0 }))
        {
            Assert.Equal(HttpStatusCode.Created, link.StatusCode);
        }

        var companyBView = await ReadAsync(companyB, PathFor(party));
        Assert.Equal(JsonValueKind.Null, companyBView.GetProperty("pendingForeignChange").ValueKind);
        Assert.Equal(JsonValueKind.Null, companyBView.GetProperty("lastDecidedForeignChange").ValueKind);
        NewKey(companyB);
        using (var foreignDecision = await PutAsync(companyB, ForeignDecisionPathFor(party),
                   DecisionBody("3", requestId, "approve")))
        {
            Assert.Equal(HttpStatusCode.NotFound, foreignDecision.StatusCode);
        }
    }

    [SqlServerFact]
    public async Task Concurrent_foreign_change_requests_store_one_pending_request_and_one_pending_refusal()
    {
        await using var test = new TaxTest();
        using var first = test.Client();
        using var second = test.Client();
        var party = await CreateAsync(first, "Yurt Disi Yaris");
        await EnterForeignAsync(first, party, "1", "DE", "DE123456789");
        NewKey(first);
        NewKey(second);

        var responses = await Task.WhenAll(
            PutAsync(first, ForeignChangePathFor(party), ChangeBody("2", "change", "FR", null, "Birinci")),
            PutAsync(second, ForeignChangePathFor(party), ChangeBody("2", "remove", null, null, "İkinci")));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
            var refused = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("tax_identity_change_pending", (await JsonAsync(refused)).GetProperty("code").GetString());
            Assert.Equal(1, await CountForeignRequestsAsync(test, party));
            Assert.Equal(2, await test.ScalarAsync<int>(
                "SELECT COUNT(*) FROM [idempotency].[CommandExecutions] WHERE [CompanyId]=@Company AND [CommandName]=@Command;",
                party, commandName: "counterparty.party.foreign-tax-identity.change-request.v1"));
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [SqlServerFact]
    public async Task A_placeholder_number_stored_before_KIM_D77_leaves_the_card_only_by_an_approved_change()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        using var checker = test.Client(TestCompanyIds.CompanyA, TestUsers.CompanyA);
        var party = await CreateAsync(maker, "Yurt Disi Eski Yer Tutucu");
        await EnterForeignAsync(maker, party, "1", "DE", "DE123456789");
        // A card saved before KIM-D77 could hold a placeholder as its foreign number; the database check allows it.
        await test.ExecuteAsync(
            "UPDATE [counterparty].[Parties] SET [ForeignTaxNumber]=N'1111111111' WHERE [Id]=@Party;", party);

        // The direct entry does not replace it, and a proposal never carries a placeholder.
        NewKey(maker);
        using (var direct = await PutAsync(maker, ForeignPathFor(party),
                   Body(new { expectedVersion = "2", countryCode = "DE", taxNumber = (string?)null })))
        {
            Assert.Equal(HttpStatusCode.Conflict, direct.StatusCode);
        }

        NewKey(maker);
        using (var placeholder = await PutAsync(maker, ForeignChangePathFor(party),
                   ChangeBody("2", "change", "DE", "2222222222", "Yer tutucu")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, placeholder.StatusCode);
        }

        // The request records the stored placeholder as its current identity; the approval empties the number.
        var requestId = await RequestForeignChangeAsync(maker, party, "2", "change", "DE", null, "Numara bilinmiyor");
        var pending = (await ReadAsync(checker, PathFor(party))).GetProperty("pendingForeignChange");
        Assert.Equal("1111111111", pending.GetProperty("currentTaxNumber").GetString());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("proposedTaxNumber").ValueKind);
        NewKey(checker);
        using (var approved = await PutAsync(checker, ForeignDecisionPathFor(party), DecisionBody("2", requestId, "approve")))
        {
            Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        }

        var after = await ReadAsync(maker, PathFor(party));
        Assert.Equal("DE", after.GetProperty("foreignTaxCountryCode").GetString());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("foreignTaxNumber").ValueKind);
        Assert.Equal("3", after.GetProperty("version").GetString());

        // The same holds for a removal of a placeholder identity.
        var other = await CreateAsync(maker, "Yurt Disi Eski Yer Tutucu Kaldirma");
        await EnterForeignAsync(maker, other, "1", "FR", "FR12345678901");
        await test.ExecuteAsync(
            "UPDATE [counterparty].[Parties] SET [ForeignTaxNumber]=N'11111111111' WHERE [Id]=@Party;", other);
        var removalId = await RequestForeignChangeAsync(maker, other, "2", "remove", null, null, "Kimlik bilinmiyor");
        NewKey(checker);
        using (var removed = await PutAsync(checker, ForeignDecisionPathFor(other), DecisionBody("2", removalId, "approve")))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        Assert.Equal(0, await test.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [counterparty].[Parties] WHERE [Id]=@Party AND ([ForeignTaxCountryCode] IS NOT NULL OR [ForeignTaxNumber] IS NOT NULL);",
            other));
    }

    [SqlServerFact]
    public async Task The_foreign_change_migrations_Down_passes_with_no_request_and_refuses_with_52544_while_one_exists()
    {
        await using var test = new TaxTest();
        using var maker = test.Client();
        var party = await CreateAsync(maker, "Yurt Disi Geri Alma");
        await EnterForeignAsync(maker, party, "1", "DE", "DE123456789");
        var guard = Assert.IsType<SqlOperation>(new AddForeignTaxIdentityChangeRequests().DownOperations[0]).Sql;
        // No request yet: the forward-fix guard lets the rollback through.
        await test.ExecuteAsync(guard, party);

        // The database holds the rules a direct write would break: the requester never decides, a proposal never
        // repeats the stored identity (with or without a number), no number comes without a country, and one request per
        // party is pending.
        const string insert = """
            INSERT INTO [counterparty].[PartyForeignTaxIdentityChangeRequests]
                ([Id],[CompanyId],[PartyId],[CurrentCountryCode],[CurrentTaxNumber],[ProposedCountryCode],[ProposedTaxNumber],
                 [PartyVersionAtRequest],[Reason],[Status],[RequestedBy],[RequestedAtUtc],[DecidedBy],[DecidedAtUtc],
                 [DecisionNote],[Version])
            VALUES (NEWID(),@Company,@Party,'DE',{5},{0},{1},2,
                 N'r',N'{2}',N'maker',SYSDATETIMEOFFSET(),{3},{4},NULL,1);
            """;
        string Row(string proposedCountry, string proposedNumber, string status, string decidedBy, string decidedAt,
            string currentNumber = "N'DE123456789'") =>
            string.Format(CultureInfo.InvariantCulture, insert, proposedCountry, proposedNumber, status, decidedBy, decidedAt,
                currentNumber);
        foreach (var (sql, constraint) in new[]
                 {
                     (Row("'FR'", "NULL", "Approved", "N'maker'", "SYSDATETIMEOFFSET()"), "CK_PartyForeignTaxIdentityChangeRequests_Decision"),
                     (Row("'DE'", "N'DE123456789'", "Pending", "NULL", "NULL"), "CK_PartyForeignTaxIdentityChangeRequests_Differs"),
                     // A lone country (KIM-D77) proposed again with no number: no NULL comparison lets it through.
                     (Row("'DE'", "NULL", "Pending", "NULL", "NULL", currentNumber: "NULL"), "CK_PartyForeignTaxIdentityChangeRequests_Differs"),
                     (Row("NULL", "N'FR123'", "Pending", "NULL", "NULL"), "CK_PartyForeignTaxIdentityChangeRequests_Proposed"),
                     (Row("'TR'", "NULL", "Pending", "NULL", "NULL"), "CK_PartyForeignTaxIdentityChangeRequests_Proposed"),
                 })
        {
            var check = await Assert.ThrowsAsync<SqlException>(() => test.ExecuteAsync(sql, party));
            Assert.Equal(547, check.Number);
            Assert.Contains(constraint, check.Message, StringComparison.Ordinal);
        }

        await test.ExecuteAsync(Row("NULL", "NULL", "Pending", "NULL", "NULL"), party);
        var secondPending = await Assert.ThrowsAsync<SqlException>(() =>
            test.ExecuteAsync(Row("'FR'", "NULL", "Pending", "NULL", "NULL"), party));
        Assert.Equal(2601, secondPending.Number);
        // A decided request does not occupy the pending slot.
        await test.ExecuteAsync(Row("'FR'", "NULL", "Rejected", "N'checker'", "SYSDATETIMEOFFSET()"), party);

        // With requests stored, Down refuses and keeps them.
        var refused = await Assert.ThrowsAsync<SqlException>(() => test.ExecuteAsync(guard, party));
        Assert.Equal(52544, refused.Number);
        Assert.Equal(2, await CountForeignRequestsAsync(test, party));
    }

    private static string ForeignChangePathFor(Guid party) =>
        $"/api/v1/counterparties/{party}/foreign-tax-identity/change-request";

    private static string ForeignDecisionPathFor(Guid party) =>
        $"/api/v1/counterparties/{party}/foreign-tax-identity/change-request/decision";

    private static string ChangeBody(string version, string operation, string? countryCode, string? taxNumber, string reason) =>
        Body(new { expectedVersion = version, operation, countryCode, taxNumber, reason });

    private static string DecisionBody(string version, Guid requestId, string decision, string? note = null) =>
        Body(new { expectedVersion = version, changeRequestId = requestId, decision, note });

    private static async Task EnterForeignAsync(
        HttpClient client, Guid party, string version, string countryCode, string? taxNumber)
    {
        NewKey(client);
        using var response = await PutAsync(client, ForeignPathFor(party),
            Body(new { expectedVersion = version, countryCode, taxNumber }));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<Guid> RequestForeignChangeAsync(
        HttpClient client, Guid party, string version, string operation, string? countryCode, string? taxNumber,
        string reason)
    {
        NewKey(client);
        using (var response = await PutAsync(client, ForeignChangePathFor(party),
                   ChangeBody(version, operation, countryCode, taxNumber, reason)))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        return (await ReadAsync(client, PathFor(party))).GetProperty("pendingForeignChange").GetProperty("id").GetGuid();
    }

    private static Task<int> CountForeignRequestsAsync(TaxTest test, Guid party) => test.ScalarAsync<int>(
        "SELECT COUNT(*) FROM [counterparty].[PartyForeignTaxIdentityChangeRequests] WHERE [PartyId]=@Party;", party);
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Answer = GoymenERP.Modules.Accounting.Application.AccountingProductAccountAnswerV1;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingProductAccountCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KIM-D152/D153: a product's stock account. Every account, product and number is SENTETIK.</summary>
public sealed partial class AccountingPostingAccountMappingSqlServerRelationalAcceptanceTests
{
    private const string RulesPath = "/api/v1/accounting/product-accounts", MarksPath = "/api/v1/accounting/account-posting-marks";
    private static readonly Guid Parent150 = Guid.Parse("a7410000-0000-4000-8000-000000000150"), Raw1 = Guid.Parse("a7410000-0000-4000-8000-000000000151"),
        Raw2 = Guid.Parse("a7410000-0000-4000-8000-000000000152"), Finished = Guid.Parse("a7410000-0000-4000-8000-000000000153"),
        Trade = Guid.Parse("a7410000-0000-4000-8000-000000000154"), Pipe = Guid.Parse("a7410000-0000-4000-8000-0000000000a1"),
        Sheet = Guid.Parse("a7410000-0000-4000-8000-0000000000a2"), Family = Guid.Parse("a7410000-0000-4000-8000-0000000000f1"),
        Warehouse = Guid.Parse("a7410000-0000-4000-8000-0000000000b1");
    private static readonly DateOnly March = new(2027, 3, 1);
    private static readonly string StockPlan = $"{Parent150:D},150,SENTETIK hammadde\n{Raw1:D},150.01,SENTETIK hammadde bir\n"
        + $"{Raw2:D},150.02,SENTETIK hammadde iki\n{Finished:D},152.01,SENTETIK mamul\n{Trade:D},153.01,SENTETIK ticari mal\n";

    /// <summary>
    /// KIM-D152: the card's "Hesaplar" tab end to end over HTTP: the same address (the card's family, no day), the same proposal
    /// body, and the exact keys its strict decoder accepts for a group template and for a role that is not applicable.
    /// </summary>
    [SqlServerFact]
    public async Task The_card_reads_a_group_template_and_a_not_applicable_role_with_the_keys_its_decoder_accepts()
    {
        await using var run = await Run.StartAsync(StockPlan);
        foreach (var user in new[] { Preparer, Checker })
            await run.GrantAsync(user, AccountingPostingAccountMappingPermissionNamesV1.Read, AccountingPostingAccountMappingPermissionNamesV1.Prepare,
                AccountingPostingAccountMappingPermissionNamesV1.Activate);
        using var maker = run.Client(Preparer);
        using var checker = run.Client(Checker);
        using (var prepared = await PrepareRowsAsync(maker, 0,
            new { purpose = "product-stock", mappingKey = "150", accountId = Raw1, productFamilyId = Family }))
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        using (var active = await ActivateAsync(checker, 1, 1, 0, Key("card-activate"))) Assert.Equal(HttpStatusCode.OK, active.StatusCode);

        var template = await CardAsync();
        Assert.Equal(["150", "151", "152", "153"], template.GetProperty("roles").EnumerateArray().Select(row => row.GetProperty("role").GetString()));
        Assert.Empty(template.GetProperty("rules").EnumerateArray());
        var raw = template.GetProperty("roles")[0];
        Assert.Equal((Raw1, "150.01", "group-template", JsonValueKind.Null, 1L, false, JsonValueKind.Null),
            (raw.GetProperty("accountId").GetGuid(), raw.GetProperty("accountCode").GetString(), raw.GetProperty("basis").GetString(),
                raw.GetProperty("ruleId").ValueKind, raw.GetProperty("ruleVersion").GetInt64(), raw.GetProperty("accountVerified").GetBoolean(),
                raw.GetProperty("waitingReason").ValueKind));

        var firstDay = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var proposed = await SendAsync(maker, RulesPath, new
        {
            reason = "SENTETIK kart onerisi",
            lines = new object[] { new { productId = Pipe, role = "152", effect = "NotApplicable", validFrom = firstDay } },
        });
        Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);
        var rule = Assert.Single((await Json(proposed)).GetProperty("rules").EnumerateArray());
        AssertRuleKeys(rule);
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (rule.GetProperty("decidedByUserId").ValueKind, rule.GetProperty("decidedAtUtc").ValueKind));
        using (var decided = await SendAsync(checker, RulesPath + "/decision", new
        {
            note = "SENTETIK karar",
            lines = new object[] { new { id = rule.GetProperty("id").GetGuid(), expectedVersion = 1, approve = true } },
        }))
            Assert.Equal(HttpStatusCode.OK, decided.StatusCode);

        var card = await CardAsync();
        var notApplicable = card.GetProperty("roles")[2];
        Assert.Equal((JsonValueKind.Null, "product-rule", Codes.RoleNotApplicable, rule.GetProperty("id").GetGuid()),
            (notApplicable.GetProperty("accountId").ValueKind, notApplicable.GetProperty("basis").GetString(),
                notApplicable.GetProperty("waitingReason").GetString(), notApplicable.GetProperty("ruleId").GetGuid()));
        Assert.Equal("150.01", card.GetProperty("roles")[0].GetProperty("accountCode").GetString());
        var shown = Assert.Single(card.GetProperty("rules").EnumerateArray());
        AssertRuleKeys(shown);
        Assert.Equal(("NotApplicable", "Approved", JsonValueKind.Null, JsonValueKind.Null),
            (shown.GetProperty("effect").GetString(), shown.GetProperty("status").GetString(), shown.GetProperty("accountId").ValueKind,
                shown.GetProperty("accountVerified").ValueKind));

        async Task<JsonElement> CardAsync()
        {
            using var response = await checker.GetAsync($"{RulesPath}/{Pipe:D}?familyId={Family:D}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await Json(response);
            AssertKeys(body, "productId", "day", "roles", "rules", "unverifiedAccountCount");
            foreach (var role in body.GetProperty("roles").EnumerateArray())
                AssertKeys(role, "role", "accountId", "accountCode", "basis", "ruleId", "ruleVersion", "accountVerified", "waitingReason");
            return body;
        }

        static void AssertRuleKeys(JsonElement row) => AssertKeys(row, "id", "productId", "role", "locationId", "branchId", "effect", "accountId",
            "accountCode", "validFrom", "reason", "status", "version", "proposedByUserId", "proposedAtUtc", "decidedByUserId", "decidedAtUtc",
            "decisionNote", "accountVerified");

        static void AssertKeys(JsonElement value, params string[] keys) =>
            Assert.Equal(keys.Order(StringComparer.Ordinal), value.EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal));

        static Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object body)
        {
            var request = Command(HttpMethod.Post, path, Key("card-account"));
            request.Content = JsonContent.Create(body);
            return client.SendAsync(request);
        }
    }

    [SqlServerFact]
    public async Task A_product_rule_comes_before_its_group_and_only_two_people_put_it_in_force()
    {
        await using var run = await Run.StartAsync(StockPlan);
        var guard = Assert.IsType<SqlOperation>(new AddProductAccounts().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        // Both hold both permissions: only the two-person rule keeps them apart.
        foreach (var user in new[] { Preparer, Checker })
            await run.GrantAsync(user, AccountingPostingAccountMappingPermissionNamesV1.Read, AccountingPostingAccountMappingPermissionNamesV1.Prepare,
                AccountingPostingAccountMappingPermissionNamesV1.Activate);
        using var maker = run.Client(Preparer);
        using var checker = run.Client(Checker);

        // Nothing is approved: only the operation waits, with its reason.
        Assert.Equal(Codes.MappingUnavailable, (await Ask(new(Pipe, "150", March))).WaitingReason);

        foreach (var (account, code) in new[] { (Parent150, Codes.HasSubAccounts), (Finished, Codes.WrongClass) })
            using (var refused = await PrepareRowsAsync(maker, 0, new { purpose = "product-stock", mappingKey = "150", accountId = account }))
                Assert.Equal((HttpStatusCode.Conflict, code), (refused.StatusCode, (await Json(refused)).GetProperty("code").GetString()));
        using (var prepared = await PrepareRowsAsync(maker, 0,
            new { purpose = "product-stock", mappingKey = "150", accountId = Raw1 },
            new { purpose = "product-stock", mappingKey = "152", accountId = Finished, productFamilyId = Family }))
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        Assert.Equal(Codes.MappingUnavailable, (await Ask(new(Pipe, "150", March))).WaitingReason);
        using (var active = await ActivateAsync(checker, 1, 1, 0, Key("stock-activate"))) Assert.Equal(HttpStatusCode.OK, active.StatusCode);

        var template = await Ask(new(Pipe, "150", March));
        Assert.Equal((Raw1, "150.01", Answer.GroupTemplate, 1L, false, null),
            (template.AccountId, template.AccountCode, template.Basis, template.RuleVersion, template.AccountVerified, template.WaitingReason));
        Assert.Equal(Codes.GroupUnknown, (await Ask(new(Pipe, "152", March))).WaitingReason);
        Assert.Equal(Finished, (await Ask(new(Pipe, "152", March, Family))).AccountId);
        Assert.Equal(Codes.RuleMissing, (await Ask(new(Pipe, "152", March, Warehouse))).WaitingReason);
        Assert.Equal(Codes.RuleMissing, (await Ask(new(Pipe, "153", March, Family))).WaitingReason);

        // A group proposal of three lines; two are approved, one keeps waiting.
        using var proposed = await Send(maker, RulesPath, new
        {
            reason = "SENTETIK grup onerisi",
            lines = new object[]
            {
                new { productId = Pipe, role = "150", effect = "Account", validFrom = "2027-02-01", accountId = Raw2 },
                new { productId = Pipe, role = "152", effect = "NotApplicable", validFrom = "2027-02-01" },
                new { productId = Sheet, role = "153", effect = "Account", validFrom = "2027-02-01", accountId = Trade },
            },
        });
        Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);
        var rows = (await Json(proposed)).GetProperty("rules").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(Raw1, (await Ask(new(Pipe, "150", March))).AccountId);
        using (var own = await Decide(maker, RulesPath, (rows[0], 1, true)))
            Assert.Equal((HttpStatusCode.Forbidden, 1), (own.StatusCode, await Scalar("SELECT Status FROM accounting.ProductAccountRules WHERE Id = @c", rows[0])));
        using (var two = await Decide(checker, RulesPath, (rows[0], 1, true), (rows[1], 1, true))) Assert.Equal(HttpStatusCode.OK, two.StatusCode);
        using (var pending = await checker.GetAsync(RulesPath + "/pending"))
            Assert.Equal(rows[2], Assert.Single((await Json(pending)).GetProperty("rules").EnumerateArray()).GetProperty("id").GetGuid());

        var exception = await Ask(new(Pipe, "150", March));
        Assert.Equal((Raw2, "150.02", Answer.ProductRule, rows[0], 2L), (exception.AccountId, exception.AccountCode, exception.Basis, exception.RuleId, exception.RuleVersion));
        Assert.Equal(Raw1, (await Ask(new(Pipe, "150", new(2027, 1, 31)))).AccountId);
        // Not applicable waits; it never moves to another role or falls to the group's account.
        Assert.Equal((Codes.RoleNotApplicable, null), ((await Ask(new(Pipe, "152", March, Family))).WaitingReason, (await Ask(new(Pipe, "152", March, Family))).AccountId));

        // The same first day again replaces the row and keeps it as history; the warehouse's own rule comes first.
        using var second = await Send(maker, RulesPath, new
        {
            reason = "SENTETIK duzeltme",
            lines = new object[]
            {
                new { productId = Pipe, role = "150", effect = "Ended", validFrom = "2027-02-01" },
                new { productId = Pipe, role = "150", effect = "Account", validFrom = "2027-02-01", accountId = Raw2, locationId = Warehouse },
            },
        });
        var next = (await Json(second)).GetProperty("rules").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ToArray();
        using (var ok = await Decide(checker, RulesPath, (next[0], 1, true), (next[1], 1, true))) Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal((Raw1, Answer.GroupTemplate), ((await Ask(new(Pipe, "150", March))).AccountId, (await Ask(new(Pipe, "150", March))).Basis));
        Assert.Equal(Raw2, (await Ask(new(Pipe, "150", March, LocationId: Warehouse))).AccountId);
        Assert.Equal((4, 1), (await Scalar("SELECT Status FROM accounting.ProductAccountRules WHERE Id = @c", rows[0]),
            await Scalar("SELECT COUNT(*) FROM accounting.ProductAccountRules WHERE Status = 4 AND CompanyId = @c", CompanyA)));

        // The database itself refuses a second rule in force for the same subject and day, and a decision by the proposer.
        const string copy = "INSERT accounting.ProductAccountRules (Id, CompanyId, ProductId, Role, LocationId, BranchId, Effect, AccountId, AccountCode, ValidFrom, "
            + "Reason, Status, Version, ProposedByUserId, ProposedAtUtc, DecidedByUserId, DecidedAtUtc) SELECT NEWID(), CompanyId, ProductId, Role, LocationId, BranchId, "
            + "Effect, AccountId, AccountCode, ValidFrom, Reason, 2, 1, ProposedByUserId, ProposedAtUtc, DecidedByUserId, DecidedAtUtc FROM accounting.ProductAccountRules WHERE Id = '{0}'";
        Assert.Equal(2601, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, copy, next[0])))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE accounting.ProductAccountRules SET DecidedByUserId = ProposedByUserId WHERE Status = 2"))).Number);

        // A closed account answers nothing and is refused where it would be chosen; an unmarked one only shows as unverified.
        using (var view = await checker.GetAsync($"{RulesPath}/{Pipe:D}?day=2027-03-01"))
            Assert.Equal((4, 4), ((await Json(view)).GetProperty("roles").GetArrayLength(), (await Json(view)).GetProperty("rules").GetArrayLength()));
        using var mark = await Send(maker, MarksPath, new { reason = "SENTETIK kapanis", lines = new object[] { new { accountId = Raw2, isClosed = true }, new { accountId = Raw1, isClosed = false } } });
        Assert.Equal(HttpStatusCode.Created, mark.StatusCode);
        var marks = (await Json(mark)).GetProperty("marks").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ToArray();
        Assert.Null((await Ask(new(Pipe, "150", March, LocationId: Warehouse))).WaitingReason);
        using (var closed = await Decide(checker, MarksPath, (marks[0], 1, true), (marks[1], 1, true))) Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal(Codes.AccountClosed, (await Ask(new(Pipe, "150", March, LocationId: Warehouse))).WaitingReason);
        Assert.True((await Ask(new(Pipe, "150", March))).AccountVerified);
        using (var refused = await Send(maker, RulesPath, new { reason = "SENTETIK", lines = new object[] { new { productId = Sheet, role = "150", effect = "Account", validFrom = "2027-02-01", accountId = Raw2 } } }))
            Assert.Equal((HttpStatusCode.UnprocessableEntity, Codes.AccountClosed), (refused.StatusCode, (await Json(refused)).GetProperty("code").GetString()));

        // Another company's question gets nothing of it.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyB);
            var reader = scope.ServiceProvider.GetRequiredService<IAccountingProductAccountReaderV1>();
            Assert.Equal(Codes.MappingUnavailable, Assert.Single(await reader.ReadAsync(CompanyB, [new(Pipe, "150", March, LocationId: Warehouse)])).WaitingReason);
            Assert.Equal(Codes.QuestionInvalid, Assert.Single(await reader.ReadAsync(CompanyA, [new(Pipe, "150", March)])).WaitingReason);
        }

        Assert.Equal(52741, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(5, await Scalar("SELECT COUNT(*) FROM accounting.ProductAccountRules WHERE CompanyId = @c", CompanyA));

        async Task<Answer> Ask(AccountingProductAccountQuestionV1 question)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            return Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountingProductAccountReaderV1>().ReadAsync(CompanyA, [question]));
        }

        Task<int> Scalar(string sql, Guid id) => run.ScalarAsync<int>(sql, ("@c", id));

        static Task<HttpResponseMessage> Send(HttpClient client, string path, object body)
        {
            var request = Command(HttpMethod.Post, path, Key("product-account"));
            request.Content = JsonContent.Create(body);
            return client.SendAsync(request);
        }

        static Task<HttpResponseMessage> Decide(HttpClient client, string path, params (Guid Id, long Version, bool Approve)[] lines) =>
            Send(client, path + "/decision", new { note = "SENTETIK karar", lines = lines.Select(line => new { id = line.Id, expectedVersion = line.Version, approve = line.Approve }) });
    }
}

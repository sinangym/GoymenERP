using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manual_bank_payment_list_pages_101_rows_once_and_lets_the_preparer_find_a_returned_draft_without_its_id()
    {
        // SINAN-CEVAP R21 (AG-058-54): A prepares and sends X; B prepares 50 newer drafts and edits X (back to draft). A finds X
        // through "mine + Draft" without its id, sends it again, and an independent C approves it once. Then 101 rows page
        // completely, once each; another company sees none of them; an unknown status is a 400. SENTETIK data only.
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
        });
        const string Editor = TestUsers.NoAssignment;
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Editor, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        await run.GrantAsync(TestUsers.CompanyB, CompanyB, FinancePermissionNames.ManualBankPaymentDraftRead);
        using var a = run.Client(Proposer, CompanyA);
        using var b = run.Client(Editor, CompanyA);
        using var c = run.Client(Approver, CompanyA);
        using var foreign = run.Client(TestUsers.CompanyB, CompanyB);

        var x = await SaveAsync(a, "x");
        await SendAsync(a, x, "1", HttpStatusCode.OK);
        for (var index = 0; index < 50; index++) await SaveAsync(b, "b-" + index);
        using (var edit = await b.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-r21-edit-x",
                   Guid.NewGuid().ToString("N"), PaymentSave(bank, null) with { PaymentId = x, ExpectedVersion = "2" })))
        {
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            Assert.Equal(("Draft", "3"), Shape((await Json(edit)).GetProperty("resource")));
        }

        // The plain first page holds B's 50 newer drafts only; X is on the next page.
        var plain = await ListAsync(a, "");
        Assert.Equal(50, plain.Items.Count);
        Assert.DoesNotContain(x, plain.Items);
        Assert.NotNull(plain.Next);
        // "Mine + Draft" finds X alone, without its id.
        var mine = await ListAsync(a, "?mine=true&status=Draft");
        Assert.Equal([x], mine.Items);
        Assert.Null(mine.Next);
        // B cannot send X (decision 13); A sends it again at its current version, and C approves it once.
        await SendAsync(b, x, "3", (HttpStatusCode)422);
        await SendAsync(a, x, "3", HttpStatusCode.OK);
        var original = Guid.NewGuid().ToString("N");
        using (var approved = await c.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{x:D}/approval",
                   "SENTETIK-r21-approve", original, new ApproveManualBankPaymentRequest(x, "4"))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Assert.Equal(("Approved", "5"), Shape((await Json(approved)).GetProperty("resource")));
        }
        using (var stale = await c.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{x:D}/approval",
                   "SENTETIK-r21-approve-stale", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(x, "3"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Commands WHERE ManualBankPaymentId=@id AND CommandName=N'finance.manual-bank-payment.approve' "
            + "AND ResultJson LIKE N'%Succeeded%'", ("@id", x)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id", ("@id", x)));

        // 101 rows page completely and once each, newest first with a stable tie order.
        for (var index = 50; index < 100; index++) await SaveAsync(b, "b-" + index);
        var all = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await ListAsync(a, cursor is null ? "" : "?cursor=" + Uri.EscapeDataString(cursor));
            all.AddRange(page.Items);
            cursor = page.Next;
            pages++;
        }
        while (cursor is not null);
        Assert.Equal((3, 101, 101), (pages, all.Count, all.Distinct().Count()));
        Assert.Contains(x, all);
        Assert.Equal(x, Assert.Single((await ListAsync(a, "?mine=true")).Items));

        // Another company sees none of company A's payments, with or without the narrowing.
        Assert.Empty((await ListAsync(foreign, "")).Items);
        Assert.Empty((await ListAsync(foreign, "?mine=true&status=Approved")).Items);
        using (var invalid = await a.GetAsync(FinanceEndpoints.ManualBankPaymentsPath + "?status=draft"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        async Task<Guid> SaveAsync(HttpClient client, string key)
        {
            using var saved = await client.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-r21-save-" + key,
                Guid.NewGuid().ToString("N"), PaymentSave(bank, null)));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }

        static async Task SendAsync(HttpClient client, Guid id, string version, HttpStatusCode expected)
        {
            using var sent = await client.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/submission",
                "SENTETIK-r21-submit-" + Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"),
                new SubmitManualBankPaymentRequest(id, version)));
            Assert.Equal(expected, sent.StatusCode);
        }

        static async Task<(List<Guid> Items, string? Next)> ListAsync(HttpClient client, string query)
        {
            using var listed = await client.GetAsync(FinanceEndpoints.ManualBankPaymentsPath + query);
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            var body = await Json(listed);
            var next = body.GetProperty("nextCursor");
            return (body.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToList(),
                next.ValueKind == JsonValueKind.Null ? null : next.GetString());
        }

        static (string?, string?) Shape(JsonElement resource) =>
            (resource.GetProperty("status").GetString(), resource.GetProperty("version").GetString());
    }
}

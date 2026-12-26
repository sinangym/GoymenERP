using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>YOL-D258: the monthly comparison on real tables. The sale of 100.01 TL is dated 17 November 2026. SENTETIK.</summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly November = new(2026, 11, 1), October = new(2026, 10, 1);

    [SqlServerFact]
    public async Task A_month_is_compared_by_two_people_on_the_figures_they_saw_and_its_records_stay()
    {
        await using var run = await Run.Start(); await using var scope = run.Open();
        var guard = Assert.IsType<SqlOperation>(new AddCostComparisonRecords().DownOperations[0]).Sql;
        await run.Execute(guard);
        var cards = new ComparisonCards(); var store = Comparison(scope, cards); var reader = new CostReader(run.Source.Facts);
        Assert.All((await store.ReadAsync(November, November)).Rows, row => Assert.Equal((null, AccountingCostComparisonStatesV1.SourceMissing), (row.Erp, row.State)));

        await Costs(scope, reader).AcceptAsync(reader.Envelope);
        // No card class yet: the cost is told beside both accounts and is in neither.
        var before = await store.ReadAsync(November, November); var waiting = before.Rows;
        Assert.All(waiting.Skip(4), row => Assert.Contains(new AccountingCostComparisonNoteV1(AccountingCostComparisonNotesV1.ClassWaiting, 1, "100.01"), row.Notes));
        Assert.Equal(("0.00", "0.00"), (waiting[4].Erp, waiting[5].Erp));
        cards.Class = InvoiceLineCogsClassificationV1.TradeGoods;
        var seen = await store.ReadAsync(November, November);
        Assert.Equal(("0.00", "100.01"), (seen.Rows[4].Erp, seen.Rows[5].Erp));
        // By invoice date: not in October, once in a range that covers it.
        Assert.Equal(("0.00", "100.01"), ((await store.ReadAsync(October, October)).Rows[5].Erp, (await store.ReadAsync(October, November)).Rows[5].Erp));

        var entered = await store.EnterAsync(Figures(0, "100.01"), Maker, At, Fence, Recorded(Maker));
        Assert.Equal((1L, AccountingCostComparisonStatesV1.AwaitingControl, AccountingCostComparisonStatesV1.NotEntered), (entered.Sequence, entered.Rows[5].State, entered.Rows[4].State));
        await Assert.ThrowsAsync<AccountingVersionConflictException>(() => store.EnterAsync(Figures(0, "5"), Maker, At, Fence, Recorded(Maker)));
        Assert.Equal(AccountingCostComparisonCodesV1.SelfControl, await Refusal(ControlOf(1, entered.ErpFingerprint), Maker));
        Assert.Equal(AccountingCostComparisonCodesV1.FiguresChanged, await Refusal(ControlOf(1, before.ErpFingerprint), Checker));
        Assert.Equal(1, await run.Count("accounting.CostComparisonRecords"));

        var controlled = await store.ControlAsync(ControlOf(1, entered.ErpFingerprint), Checker, At, Fence, Recorded(Checker));
        Assert.Equal((2L, AccountingCostComparisonStatesV1.Matched, Maker, Checker),
            (controlled.Sequence, controlled.Rows[5].State, controlled.Entered!.ActorUserId, controlled.Controlled!.ActorUserId));
        Assert.Equal(AccountingCostComparisonCodesV1.NothingToControl, await Refusal(ControlOf(2, entered.ErpFingerprint), Checker));
        // A changed ERP figure takes the match away by itself; a new entry needs its own control.
        cards.Class = InvoiceLineCogsClassificationV1.Manufactured;
        Assert.Equal(AccountingCostComparisonStatesV1.Difference, (await store.ReadAsync(November, November)).Rows[5].State);
        var corrected = await store.EnterAsync(Figures(2, "0"), Checker, At, Fence, Recorded(Checker));
        Assert.Equal((3L, null, AccountingCostComparisonStatesV1.AwaitingControl), (corrected.Sequence, corrected.Controlled, corrected.Rows[5].State));

        Assert.Equal((3, 0), (await run.Count("accounting.CostComparisonRecords"), await run.Count("accounting.Journals")));
        await using (var other = run.Open(TestCompanyIds.CompanyB))
        {
            var view = await Comparison(other, cards).ReadAsync(November, November);
            Assert.Equal((0L, null, null), (view.Sequence, view.Entered, view.Rows[5].Erp));
        }

        // The table itself refuses one person in both roles, and the migration does not roll back over the records.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.Execute("UPDATE accounting.CostComparisonRecords SET EntryActorUserId = ActorUserId WHERE Kind = 2"))).Number);
        Assert.Equal(52757, (await Assert.ThrowsAsync<SqlException>(() => run.Execute(guard))).Number);
        Assert.Equal(3, await run.Count("accounting.CostComparisonRecords"));

        async Task<string> Refusal(ControlAccountingCostComparisonRequestV1 request, Guid actor) =>
            (await Assert.ThrowsAsync<AccountingPostingAccountMappingRefusalException>(() => store.ControlAsync(request, actor, At, Fence, Recorded(actor)))).Code;
    }

    [SqlServerFact]
    public async Task Two_entries_racing_for_one_month_leave_one_and_a_cancelled_sale_counts_nowhere()
    {
        await using var run = await Run.Start(); await using var scope = run.Open(); var reader = new CostReader(run.Source.Facts);
        var cards = new ComparisonCards { Class = InvoiceLineCogsClassificationV1.TradeGoods };
        await Costs(scope, reader).AcceptAsync(reader.Envelope);
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(index => Record.ExceptionAsync(() => Task.Run(async () =>
        {
            await using var own = run.Open();
            await Comparison(own, cards).EnterAsync(Figures(0, $"{index}"), Maker, At, Fence, Recorded(Maker));
        }))));
        Assert.Single(answers, answer => answer is null);
        Assert.All(answers.Where(answer => answer is not null), answer => Assert.True(answer is AccountingVersionConflictException or AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange }));
        Assert.Equal((1, 1), (await run.Count("accounting.CostComparisonRecords"), await run.Scalar("SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = N'SENTETIK-comparison'")));

        var facts = run.Source.Facts;
        await run.Execute($"""
            INSERT accounting.SourceInvoiceCancellations (CompanyId, CancellationId, DocumentKind, SourceDocumentId, InvoiceId, FinalizedVersion, CancelledBy, CancelledAtUtc, Reason, RequestHash, CorrelationId, RecordedAtUtc)
            VALUES ('{Company}', NEWID(), N'sales-invoice', '{facts.FinalizationAdmissionId}', '{facts.InvoiceId}', {facts.FinalizedVersion}, '{Maker}', '2026-11-18T09:00:00Z', N'SENTETIK', '{new string('A', 64)}', N'SENTETIK', '2026-11-18T09:00:00Z')
            """);
        Assert.Equal("0.00", (await Comparison(scope, cards).ReadAsync(November, November)).Rows[5].Erp);
    }

    [SqlServerFact]
    public async Task The_comparison_over_HTTP_uses_the_existing_voucher_permissions_and_replays()
    {
        await using var run = await Run.Start();
        await run.Grant(TestUsers.CompanyA, AccountingCostComparisonServiceV1.Read); await run.Grant(TestUsers.CompanyA, AccountingCostComparisonServiceV1.Enter);
        await run.Grant(TestUsers.CompanyAViewer, AccountingCostComparisonServiceV1.Control);
        using var maker = run.Factory.CreateClientFor(TestUsers.CompanyA, Company); using var checker = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, Company);
        const string path = "/api/v1/accounting/cost-comparison"; const string month = "?fromMonth=2026-10-01&toMonth=2026-10-01";
        var figures = Figures(0, "1") with { FromMonth = October, ToMonth = October };
        using (var read = await maker.GetAsync(path + month)) Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using (var half = await maker.GetAsync(path + "?fromMonth=2026-10-02&toMonth=2026-10-01")) Assert.Equal(HttpStatusCode.BadRequest, half.StatusCode);
        using (var denied = await checker.SendAsync(Post("/entry", figures, "compare-0"))) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var first = await maker.SendAsync(Post("/entry", figures, "compare-1")); Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var view = (await first.Content.ReadFromJsonAsync<AccountingCostComparisonViewV1>(Json))!;
        using (var again = await maker.SendAsync(Post("/entry", figures, "compare-1"))) Assert.True(again.Headers.Contains("Idempotency-Replayed"));
        using (var other = await maker.SendAsync(Post("/entry", figures with { Note = "SENTETIK" }, "compare-1"))) Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        using (var stale = await maker.SendAsync(Post("/entry", figures, "compare-2"))) Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var control = ControlOf(1, view.ErpFingerprint) with { FromMonth = October, ToMonth = October };
        using (var done = await checker.SendAsync(Post("/control", control, "compare-3"))) Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(2, await run.Count("accounting.CostComparisonRecords"));

        HttpRequestMessage Post(string suffix, object body, string key)
        { var request = new HttpRequestMessage(HttpMethod.Post, path + suffix) { Content = JsonContent.Create(body) }; request.Headers.Add("Idempotency-Key", key); return request; }
    }

    private static AccountingCommandMetadata Recorded(Guid actor) => Metadata(actor) with { Completion = _ => new("SENTETIK-comparison",
        AccountingInventoryCostSourceValidationV1.Sha256(Guid.NewGuid().ToString("D")), actor.ToString("D"), new string('A', 64), "{}", "SENTETIK-comparison") };
    private static AccountingCostComparisonStoreV1 Comparison(Scope scope, ComparisonCards cards) => new(scope.Db, cards, scope.CompanyContext, scope.Audit, TimeProvider.System);
    private static EnterAccountingCostComparisonRequestV1 Figures(long sequence, string traded) => new(November, November, sequence,
        [.. AccountingCostComparisonRolesV1.All.Select(role => new AccountingCostComparisonMikroLineV1(role, role == "621" ? traded : null, []))], null);
    private static ControlAccountingCostComparisonRequestV1 ControlOf(long sequence, string fingerprint) => new(November, November, sequence, fingerprint, null);

    private sealed class ComparisonCards : IAccountingInvoiceLineProductReferenceV1
    {
        public InvoiceLineCogsClassificationV1? Class { get; set; }
        public Task<InvoiceLineCogsProductReferenceV1> GetAsync(Guid companyId, Guid productId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InvoiceLineCogsProductReferenceV1(companyId, productId, Class is null ? "NotSet" : "Available", Class, "SENTETIK-1", "SENTETIK-1"));
    }
}

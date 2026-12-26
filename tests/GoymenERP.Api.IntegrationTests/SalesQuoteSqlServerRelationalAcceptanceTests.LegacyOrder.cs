using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 (A8) on a REAL SQL Server through the REAL Sales store: an order carried over from the old system claims each old order
/// line once. A second open order naming an old line already claimed is 409 and writes nothing; two orders racing for the same old
/// line under different keys — exactly one wins; the claims are append-only (52731) except the release; the order's cancellation
/// releases its claims in the same save, and the old line can then be claimed again; the old numbers load back from SQL.
/// </summary>
public sealed partial class SalesQuoteSqlServerRelationalAcceptanceTests
{
    private static CreateSalesOrderDraftRequest Carried(Guid party, Guid account, string orderNo, params string[] lineNos) =>
        new("Order", party, account, Day, Currency,
            [.. lineNos.Select(lineNo => new SalesOrderDraftLineRequest(Guid.NewGuid(), Product, "7", KgUnit, "1.25", LegacyLineNo: lineNo))],
            DueTerms: TestDueTerms.PointDue30Wire, LegacyOrderNo: orderNo);

    [SqlServerFact]
    public async Task YOL_D259_an_old_order_line_is_on_one_open_order_at_a_time_and_a_cancellation_frees_it_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        Guid first;
        await using (var scope = run.Store(CompanyA))
        {
            first = (await run.Service(scope, run.Actor).CreateDraftAsync(Carried(party, account, "ESKI-1042", "1", "2"), run.Metadata("y-first")))
                .Detail.Draft.Id;
        }

        Assert.Equal((2, "ESKI-1042"), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftLegacyLineClaims WHERE DraftId = @d AND IsActive = 1", ("@d", first)),
            await run.ScalarAsync<string>("SELECT LegacyOrderNo FROM sales.Drafts WHERE Id = @d", ("@d", first))));

        // The same old line on a second open order: 409, nothing written; another old line of the same old order is free.
        var drafts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Drafts");
        await using (var scope = run.Store(CompanyA))
        {
            var taken = await Assert.ThrowsAsync<SalesDraftServiceException>(() => run.Service(scope, run.Actor)
                .CreateDraftAsync(Carried(party, account, "ESKI-1042", "2"), run.Metadata("y-second")));
            Assert.Equal((409, SalesDraftStoreCodes.LegacyOrderLineTaken), (taken.Status, taken.Code));
        }

        Assert.Equal(drafts, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Drafts"));
        await using (var scope = run.Store(CompanyA))
        {
            await run.Service(scope, run.Actor).CreateDraftAsync(Carried(party, account, "ESKI-1042", "3"), run.Metadata("y-third"));
        }

        // Two creates racing for one old line under different keys: exactly one is stored.
        async Task<bool> RaceAsync(string key)
        {
            // A loser may first meet the document number counter (concurrent_change, retryable): it retries the SAME key, as a
            // client does; what it can never get is the old line the winner claimed.
            var request = Carried(party, account, "ESKI-2000", "1");
            for (var attempt = 0; ; attempt++)
            {
                await using var scope = run.Store(CompanyA);
                try
                {
                    await run.Service(scope, run.Actor).CreateDraftAsync(request, run.Metadata(key));
                    return true;
                }
                catch (SalesDraftServiceException exception) when (exception.Code == SalesDraftStoreCodes.LegacyOrderLineTaken)
                {
                    return false;
                }
                catch (SalesDraftServiceException exception) when (exception.Code == "concurrent_change" && attempt < 5)
                {
                }
            }
        }

        var raced = await Task.WhenAll(RaceAsync("y-race-a"), RaceAsync("y-race-b"));
        Assert.Equal(1, raced.Count(won => won));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.DraftLegacyLineClaims WHERE LegacyOrderNo = N'ESKI-2000' AND LegacyLineNo = N'1' AND IsActive = 1"));

        // Append-only: no delete, no other change (52731).
        foreach (var sql in new[]
                 {
                     "DELETE FROM sales.DraftLegacyLineClaims WHERE DraftId = @d; SELECT 1",
                     "UPDATE sales.DraftLegacyLineClaims SET LegacyLineNo = LegacyLineNo + N'x' WHERE DraftId = @d; SELECT 1",
                 })
        {
            Assert.Equal(52731, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(sql, ("@d", first)))).Number);
        }

        // The first order approved and then cancelled: its claims are released in the cancellation's save; the old line 2 is free.
        await using (var scope = run.Store(CompanyA))
        {
            var detail = await run.Service(scope, run.Actor).GetDraftDetailAsync(first);
            Assert.Equal(("ESKI-1042", "1"), (detail.Draft.LegacyOrderNo, detail.Lines[0].LegacyLineNo));
            var submitted = await run.Service(scope, run.Actor).SubmitDraftAsync(first,
                new SalesDraftStateCommandRequest(detail.Draft.Version), run.Metadata("y-submit"));
            var approved = await run.Service(scope, Approver).ApproveDraftAsync(first,
                new SalesDraftStateCommandRequest(submitted.Detail.Draft.Version), run.Metadata("y-approve"));
            var service = run.Service(scope, run.Actor);
            var impact = await service.GetCancellationImpactAsync(first);
            await service.CancelDraftAsync(first, new SalesDraftCancelRequest(approved.Detail.Draft.Version, "SENTETIK yanlış devir", impact.ImpactToken),
                run.Metadata("y-cancel"));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftLegacyLineClaims WHERE DraftId = @d AND IsActive = 1", ("@d", first)));
        await using (var scope = run.Store(CompanyA))
        {
            var again = await run.Service(scope, run.Actor).CreateDraftAsync(Carried(party, account, "ESKI-1042", "2"), run.Metadata("y-again"));
            Assert.Equal("2", Assert.Single(again.Detail.Lines).LegacyLineNo);
            // The cancelled order still shows the old numbers it carried.
            Assert.Equal("ESKI-1042", (await run.Service(scope, run.Actor).GetDraftDetailAsync(first)).Draft.LegacyOrderNo);
        }
    }

    [SqlServerFact]
    public async Task YOL_D259_review_A_a_withdrawn_draft_frees_its_old_order_lines_on_real_sql()
    {
        // inceleme: a not yet approved Rev.0 draft is withdrawn (Withdraw is terminal); the same old line is then claimed again.
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        Guid first;
        string version;
        await using (var scope = run.Store(CompanyA))
        {
            var created = (await run.Service(scope, run.Actor).CreateDraftAsync(Carried(party, account, "ESKI-9", "1"), run.Metadata("yw-first"))).Detail;
            (first, version) = (created.Draft.Id, created.Draft.Version);
        }

        await using (var scope = run.Store(CompanyA))
        {
            var withdrawn = await run.Service(scope, run.Actor).WithdrawDraftAsync(first, new SalesDraftStateCommandRequest(version, "SENTETIK yanlış devir"),
                run.Metadata("yw-withdraw"));
            Assert.Equal("Withdrawn", withdrawn.Detail.Draft.ApprovalState);
        }

        Assert.Equal((0, 1), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftLegacyLineClaims WHERE DraftId = @d AND IsActive = 1", ("@d", first)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftLegacyLineClaims WHERE DraftId = @d AND IsActive = 0", ("@d", first))));
        await using (var scope = run.Store(CompanyA))
        {
            var again = await run.Service(scope, run.Actor).CreateDraftAsync(Carried(party, account, "ESKI-9", "1"), run.Metadata("yw-again"));
            Assert.Equal("ESKI-9", again.Detail.Draft.LegacyOrderNo);
            // The withdrawn draft still shows the old number it carried (history kept, the claim released).
            Assert.Equal("ESKI-9", (await run.Service(scope, run.Actor).GetDraftDetailAsync(first)).Draft.LegacyOrderNo);
        }
    }

    [SqlServerFact]
    public async Task YOL_D259_review_A_the_down_guard_refuses_with_52731_while_an_old_number_exists_and_an_empty_number_is_refused_on_real_sql()
    {
        // inceleme / P3-1 on real SQL: Down passes with no old number stored and refuses (52731) once one is, leaving it in place;
        // an empty old order number is refused by CK_Drafts_LegacyOrderNo (547).
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations.AddDraftLegacyOrderClaims().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1;"));

        Guid draft;
        await using (var scope = run.Store(CompanyA))
        {
            draft = (await run.Service(scope, run.Actor).CreateDraftAsync(Carried(Guid.NewGuid(), Guid.NewGuid(), "ESKI-77", "1"), run.Metadata("yd-create")))
                .Detail.Draft.Id;
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1;"));
        Assert.Equal(52731, refused.Number);
        Assert.Equal("ESKI-77", await run.ScalarAsync<string>("SELECT LegacyOrderNo FROM sales.Drafts WHERE Id = @d", ("@d", draft)));
        var empty = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE sales.Drafts SET LegacyOrderNo = N'' WHERE Id = @d; SELECT @@ROWCOUNT;", ("@d", draft)));
        Assert.Equal(547, empty.Number);
    }
}

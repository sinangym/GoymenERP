using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D541 inceleme on a REAL SQL Server: a quote line and an order line stored BEFORE the price-unit guard (priced in
/// another of the product's units than the order unit — made here by raw SQL, as the old code stored it) still LOAD through the
/// real store: the quote detail reads, the order detail, totals and list read, the line's amount is "PriceUnitNotOrderUnit".
/// Only a command refuses it, naming the line: the quote's conversion and the order's submission (lines[0].priceUnitId), and
/// neither is recorded.
/// </summary>
public sealed partial class SalesQuoteSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D541_review_A_a_stored_line_priced_in_another_unit_loads_and_only_its_conversion_and_submission_refuse_it_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var otherUnit = Guid.NewGuid();
        const string Mixed = "UPDATE {0} SET [SalesUnitId] = @u, [PriceUnitId] = @u WHERE [{1}] = @id";

        // The quote: stored as the old code did (the product sold in another unit, the price in that unit).
        var forQuote = await run.RequestAsync(party, account);
        await run.ApproveRequestAsync(forQuote, "pu-q-approve");
        Guid quoteId;
        await using (var scope = run.Store(CompanyA))
        {
            quoteId = (await run.Service(scope, run.Actor).CreateQuoteAsync(CreateQuote(party, account, [forQuote], "12.50"),
                run.Metadata("pu-q-create"))).Detail.Quote.Id;
        }

        await run.ScalarAsync<int>(string.Format(Mixed, "[sales].[QuoteLines]", "QuoteId") + "; SELECT @@ROWCOUNT", ("@u", otherUnit), ("@id", quoteId));
        await using (var scope = run.Store(CompanyA))
        {
            // The product owner still sells it in that other unit (so the price unit is one of its bindings, as when it was stored).
            var service = run.Service(scope, run.Actor, salesUnit: otherUnit);
            var detail = await service.GetQuoteDetailAsync(quoteId);
            Assert.Equal(otherUnit, Assert.Single(detail.Lines).PriceUnitId);
            var attempts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftAttempts]");
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
                service.ConvertQuoteAsync(quoteId, new SalesQuoteConversionRequest(detail.Quote.Version, Day), run.Metadata("pu-q-convert")));
            Assert.Equal((422, "lines[0].priceUnitId", SalesRuleCodes.PriceUnitNotOrderUnit),
                (refused.Status, Assert.Single(refused.Errors).Field, refused.Errors[0].Code));
            Assert.Equal((attempts, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftAttempts]"),
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[Drafts] WHERE [SourceQuoteId] = @q", ("@q", quoteId))));
        }

        // The order: converted from a clean quote, then its line made as the old code stored it.
        var forOrder = await run.RequestAsync(party, account);
        await run.ApproveRequestAsync(forOrder, "pu-o-approve");
        Guid orderId;
        await using (var scope = run.Store(CompanyA))
        {
            var service = run.Service(scope, run.Actor);
            var quote = await service.CreateQuoteAsync(CreateQuote(party, account, [forOrder], "12.50"), run.Metadata("pu-o-quote"));
            orderId = (await service.ConvertQuoteAsync(quote.Detail.Quote.Id, new SalesQuoteConversionRequest("1", Day), run.Metadata("pu-o-convert")))
                .Detail.Draft.Id;
        }

        string withTerms;
        await using (var scope = run.Store(CompanyA))
        {
            withTerms = await run.EnterDueTermsAsync(scope, orderId, "pu-o");
        }

        await run.ScalarAsync<int>(string.Format(Mixed, "[sales].[DraftLines]", "DraftId") + "; SELECT @@ROWCOUNT", ("@u", otherUnit), ("@id", orderId));
        await using (var scope = run.Store(CompanyA))
        {
            var service = run.Service(scope, run.Actor);
            var detail = await service.GetDraftDetailAsync(orderId);
            Assert.Equal(otherUnit, Assert.Single(detail.Lines).PriceUnitId);
            var totals = await service.GetDraftTotalsAsync(orderId);
            Assert.Equal(SalesDraftTotalsStatesV1.PriceUnitNotOrderUnit, Assert.Single(totals.Lines).State);
            Assert.Contains(orderId, (await service.GetDraftListAsync(new SalesOrderDraftListQuery(50))).Items.Select(item => item.Id));

            var attempts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftAttempts]");
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => service.SubmitDraftAsync(orderId,
                new SalesDraftStateCommandRequest(withTerms), run.Metadata("pu-o-submit")));
            Assert.Equal((422, "lines[0].priceUnitId", SalesRuleCodes.PriceUnitNotOrderUnit),
                (refused.Status, Assert.Single(refused.Errors).Field, refused.Errors[0].Code));
            Assert.Equal((attempts, "Preparing"), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftAttempts]"),
                (await service.GetDraftDetailAsync(orderId)).Draft.ApprovalState));
        }
    }
}

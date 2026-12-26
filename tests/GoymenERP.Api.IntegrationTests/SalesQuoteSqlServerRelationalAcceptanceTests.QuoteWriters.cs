using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D553 / ASSUMPTION-SATD553-1 on a REAL SQL Server: an order converted from a quote counts the quote's author and revisers
/// as writers of its prices. X writes the quote, Y revises it, the seller converts it: X, Y and the converter are refused the
/// discount approval of the order (read from the quote in the approval command), another person approves.
/// </summary>
public sealed partial class SalesQuoteSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D553_the_quotes_author_and_revisers_never_approve_the_converted_orders_discount_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        const string quoteWriter = "SENTETIK-quote-writer-x";
        const string quoteReviser = "SENTETIK-quote-reviser-y";
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var request = await run.RequestAsync(party, account);
        Guid quoteId;
        await using (var scope = run.Store(CompanyA))
        {
            quoteId = (await run.Service(scope, quoteWriter).CreateQuoteAsync(CreateQuote(party, account, [request], "12.50"),
                run.Metadata("w-create"))).Detail.Quote.Id;
        }

        await using (var scope = run.Store(CompanyA))
        {
            await run.Service(scope, quoteReviser).ReviseQuoteAsync(quoteId,
                new SalesQuoteRevisionRequest("1", [Line("12.40")], Day.AddDays(15)), run.Metadata("w-revise"));
        }

        await run.ApproveRequestAsync(request, "w-approve-request");
        SalesOrderDraftResponse converted;
        await using (var scope = run.Store(CompanyA))
        {
            converted = await run.Service(scope, run.Actor).ConvertQuoteAsync(quoteId, new SalesQuoteConversionRequest("2", Day), run.Metadata("w-convert"));
        }

        var order = converted.Detail;
        var approval = new SalesDraftDiscountExceptionApprovalRequest(order.Draft.Version,
            [.. order.Lines.Select(line => new SalesDraftDiscountExceptionApprovalLineV1(line.LineId, "SENTETIK teklif fiyatı"))]);
        foreach (var person in new[] { quoteWriter, quoteReviser, run.Actor })
        {
            await using var scope = run.Store(CompanyA);
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => run.Service(scope, person).ApproveDiscountExceptionsAsync(
                order.Draft.Id, approval, run.Metadata($"w-refused-{Guid.NewGuid():N}")));
            Assert.Equal((422, SalesRuleCodes.DiscountExceptionSameActor), (refused.Status, refused.Errors[0].Code));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftAttempts WHERE DraftId = @d AND CommandName = @c",
            ("@d", order.Draft.Id), ("@c", SalesDraftCommands.ApproveDiscountExceptionsV1)));
        await using (var scope = run.Store(CompanyA))
        {
            var approved = await run.Service(scope, "SENTETIK-independent-z").ApproveDiscountExceptionsAsync(order.Draft.Id, approval,
                run.Metadata("w-approved"));
            Assert.False(approved.IsReplay);
        }
    }
}

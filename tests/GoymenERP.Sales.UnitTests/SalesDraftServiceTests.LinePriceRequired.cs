using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// Soru 11 (SAT-D43): with the production rule on, a line without a unit price is never sent for approval — the refusal names the
/// line by its position and nothing moves; once every line is priced (here from the list, so no discount exception is needed) the
/// same order is sent. A rejected order sent again and a revised approved order go through the same command.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task Soru11_a_priceless_line_is_never_sent_for_approval_and_the_refusal_names_the_line_until_every_line_is_priced()
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m }, PriceRequiredOnSubmission = true }
            .AllowDiscountsUpTo(10m);
        Assert.True(world.Service().RequiresLinePricesOnSubmission);
        var created = (await world.Service().CreateDraftAsync(Request(lines: 2), Metadata("soru11-create"))).Detail;

        var first = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().SubmitDraftAsync(created.Draft.Id, Command(created.Draft.Version), Metadata("soru11-submit-1")));
        Assert.Equal((422, "validation_failed", "lines[0].unitPrice", SalesRuleCodes.LinePriceRequired),
            (first.Status, first.Code, first.Errors[0].Field, first.Errors[0].Code));
        Assert.Equal("Preparing", (await world.Service().GetDraftDetailAsync(created.Draft.Id)).Draft.ApprovalState);

        // A commercial revision names every line: the first priced from the list, the second still without a price.
        var oneLine = (await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            FromList(created.Lines[0].LineId, "12.50"), new SalesDraftLineCommercialV1(created.Lines[1].LineId)),
            Metadata("soru11-price-1"))).Detail;
        var second = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().SubmitDraftAsync(created.Draft.Id, Command(oneLine.Draft.Version), Metadata("soru11-submit-2")));
        Assert.Equal("lines[1].unitPrice", second.Errors[0].Field);

        var priced = (await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(oneLine.Draft.Version,
            FromList(created.Lines[0].LineId, "12.50"), FromList(created.Lines[1].LineId, "12.50")), Metadata("soru11-price-2"))).Detail;
        var sent = await world.Service().SubmitDraftAsync(created.Draft.Id, Command(priced.Draft.Version), Metadata("soru11-submit-3"));
        Assert.Equal("PendingApproval", sent.Detail.Draft.ApprovalState);
    }

    [Fact]
    public void Soru11_the_fixture_exception_is_the_test_worlds_only_and_every_production_instance_requires_prices()
    {
        // The default World is the documented fixture exception; the production rule is on unless the internal switch is called.
        Assert.False(new World().Service().RequiresLinePricesOnSubmission);
        Assert.True(new World { PriceRequiredOnSubmission = true }.Service().RequiresLinePricesOnSubmission);
        var method = typeof(SalesDraftService).GetMethod("WithPricelessSubmissionForSyntheticTestFixtures",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        Assert.NotNull(method);
        Assert.True(method!.IsAssembly, "The fixture switch must stay internal: production assemblies cannot call it.");
    }
}

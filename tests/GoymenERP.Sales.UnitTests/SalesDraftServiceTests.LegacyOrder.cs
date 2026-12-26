using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// YOL-D259 (A8): an order carried over from the old system binds its old order number and every line's old line number at
/// create; they are shown on the order and on each line, never on a normal order; a blank, too long or repeated number is a 422 on
/// its own field; a number given on only one side is refused; the old numbers are never changed afterwards.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static CreateSalesOrderDraftRequest LegacyRequest(string? orderNo, params string?[] lineNos)
    {
        var request = Request(lineNos.Length);
        return request with
        {
            LegacyOrderNo = orderNo,
            Lines = [.. request.Lines.Select((line, index) => line with { LegacyLineNo = lineNos[index] })],
        };
    }

    [Fact]
    public async Task YOL_D259_a_carried_over_order_shows_its_old_order_and_line_numbers_and_a_normal_order_none()
    {
        var world = new World { Deliveries = new FakeDeliveries(order => new(Company, order, [])) };
        var created = await world.Service().CreateDraftAsync(LegacyRequest(" ESKI-SIP-1042 ", "1", "2"), Metadata("legacy-create"));

        Assert.Equal("ESKI-SIP-1042", created.Detail.Draft.LegacyOrderNo);
        Assert.Equal(["1", "2"], created.Detail.Lines.Select(line => line.LegacyLineNo));
        var read = await world.Service().GetDraftDetailAsync(created.Detail.Draft.Id);
        Assert.Equal(("ESKI-SIP-1042", "2"), (read.Draft.LegacyOrderNo, read.Lines[1].LegacyLineNo));

        var normal = await world.Service().CreateDraftAsync(Request(), Metadata("normal-create"));
        Assert.Null(normal.Detail.Draft.LegacyOrderNo);
        Assert.Null(Assert.Single(normal.Detail.Lines).LegacyLineNo);
    }

    [Fact]
    public async Task YOL_D259_a_missing_blank_long_or_repeated_old_number_is_refused_on_its_own_field()
    {
        var world = new World { Deliveries = new FakeDeliveries(order => new(Company, order, [])) };
        foreach (var (request, field, code) in new (CreateSalesOrderDraftRequest, string, string)[]
                 {
                     (LegacyRequest(null, "1"), "legacyOrderNo", SalesRuleCodes.LegacyOrderNoInvalid),
                     (LegacyRequest("  ", "1"), "legacyOrderNo", SalesRuleCodes.LegacyOrderNoInvalid),
                     (LegacyRequest(new string('X', SalesOrderDraftLimits.LegacyOrderNo + 1), "1"), "legacyOrderNo", SalesRuleCodes.LegacyOrderNoInvalid),
                     (LegacyRequest("ESKI-1", "1", null), "lines[1].legacyLineNo", SalesRuleCodes.LegacyLineNoInvalid),
                     (LegacyRequest("ESKI-1", "1", " 1 "), "lines[1].legacyLineNo", SalesRuleCodes.LegacyLineNoInvalid),
                     (LegacyRequest("ESKI-1", new string('9', 33)), "lines[0].legacyLineNo", SalesRuleCodes.LegacyLineNoInvalid),
                 })
        {
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().CreateDraftAsync(request,
                Metadata("legacy-bad-" + Guid.NewGuid().ToString("N"))));
            Assert.Equal((422, field, code), (refused.Status, Assert.Single(refused.Errors!).Field, refused.Errors![0].Code));
        }

        Assert.Empty(world.Store.Drafts);
    }

    [Fact]
    public async Task YOL_D259_an_old_line_taken_by_the_same_keys_winner_answers_the_winners_order_and_by_another_order_is_a_409()
    {
        // inceleme A6: the claim index refused this create. When the same key's winner holds it the answer is the winner's
        // recorded order (a replay); otherwise another open order holds the old line — 409, nothing recorded.
        var world = new World { Store = { Race = "legacy-taken-won" } };
        var replay = await world.Service().CreateDraftAsync(LegacyRequest("ESKI-SIP-7", "1"), Metadata("legacy-race"));
        Assert.True(replay.IsReplay);
        Assert.Equal(world.Store.Winner!.Id, replay.Detail.Draft.Id);

        world.Store.Race = "legacy-taken";
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().CreateDraftAsync(LegacyRequest("ESKI-SIP-8", "1"),
            Metadata("legacy-lost")));
        Assert.Equal((409, SalesDraftStoreCodes.LegacyOrderLineTaken), (refused.Status, refused.Code));
        Assert.Single(world.Store.Drafts);
    }
}

/// <summary>The bounds the YOL-D259 tests name (the domain's constants).</summary>
internal static class SalesOrderDraftLimits
{
    public const int LegacyOrderNo = GoymenERP.Modules.Sales.Domain.Drafts.SalesOrderDraft.MaximumLegacyOrderNoLength;
}

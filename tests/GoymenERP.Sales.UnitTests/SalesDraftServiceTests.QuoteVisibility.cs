using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AG-006 / ROL-D60 on the sales quote: a representative sees and changes only the quotes they prepared, an actor holding the
/// "all sales records" name sees every one, and a hidden quote is answered exactly like a missing one. The name is not
/// catalogued yet, so these tests bind it to a catalogued one. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private const string AllRecords = ErpPermissions.OrganizationSitesRead;
    private const string FirstRep = "SENTETIK-rep-1";
    private const string SecondRep = "SENTETIK-rep-2";
    private const string Manager = "SENTETIK-manager";

    private static World VisibilityWorld() => new() { Clock = QuoteClock(), Bindings = new SalesDraftServiceBindings(CreatePermission,
        ReadPermission, ApprovePermission, PricePermission, PriceReadPermission, RecordsAllReadPermission: AllRecords) };

    private static World As(World world, string actor)
    {
        world.User.Id = actor;
        if (actor == Manager) world.Authority.Denied.Remove(AllRecords); else world.Authority.Denied.Add(AllRecords);
        return world;
    }

    private static async Task<(int, string, bool)> RefusalAsync(Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(act);
        return (refused.Status, refused.Code, refused.Errors.Count > 0);
    }

    [Fact]
    public async Task Quote_visibility_a_representative_lists_and_opens_only_their_own_quotes_and_the_all_name_opens_every_quote()
    {
        var world = VisibilityWorld();
        var first = (await As(world, FirstRep).Service().CreateQuoteAsync(QuoteOf(), Metadata("v-1"))).Detail.Quote.Id;
        var second = (await As(world, SecondRep).Service().CreateQuoteAsync(QuoteOf(), Metadata("v-2"))).Detail.Quote.Id;

        Assert.Equal(first, Assert.Single((await As(world, FirstRep).Service().GetQuoteListAsync(new SalesQuoteListQuery())).Items).Id);
        Assert.Equal(second, Assert.Single((await As(world, SecondRep).Service().GetQuoteListAsync(new SalesQuoteListQuery())).Items).Id);
        Assert.Equal(2, (await As(world, Manager).Service().GetQuoteListAsync(new SalesQuoteListQuery())).Items.Count);
        Assert.Equal(first, (await As(world, FirstRep).Service().GetQuoteDetailAsync(first)).Quote.Id);
        Assert.Equal(first, (await As(world, Manager).Service().GetQuoteDetailAsync(first)).Quote.Id);

        var hidden = await RefusalAsync(() => As(world, SecondRep).Service().GetQuoteDetailAsync(first));
        var missing = await RefusalAsync(() => world.Service().GetQuoteDetailAsync(Guid.NewGuid()));
        Assert.Equal((404, "not_found", false), hidden);
        Assert.Equal(missing, hidden);
    }

    [Fact]
    public async Task Quote_visibility_every_command_by_id_answers_a_hidden_quote_like_a_missing_one_and_changes_nothing()
    {
        var world = VisibilityWorld();
        world.QuotePolicies = new FakeQuotePolicies { List = LossList() };
        var id = (await As(world, FirstRep).Service().CreateQuoteAsync(QuoteOf(), Metadata("v-1"))).Detail.Quote.Id;
        As(world, SecondRep);

        // The stale version ("9") would answer 409 on a visible quote: the hidden one must not answer its version either.
        var commands = new (string Name, Func<Guid, Task> Act)[]
        {
            ("revise", target => world.Service().ReviseQuoteAsync(target, RevisionOf("9"), Metadata("v-revise-" + target))),
            ("lose", target => world.Service().RecordQuoteLossV2Async(target, new SalesQuoteLossRequestV2("9", PriceReason), Metadata("v-lose-" + target))),
            ("convert", target => world.Service().ConvertQuoteAsync(target, new SalesQuoteConversionRequest("9", Day), Metadata("v-convert-" + target))),
            ("approve", target => world.Service().ApproveExpiredQuoteConversionAsync(target, new SalesQuoteExpiryApprovalRequest("9"), Metadata("v-approve-" + target))),
        };
        foreach (var (name, act) in commands)
        {
            var hidden = await RefusalAsync(() => act(id));
            Assert.Equal((name, (404, "not_found", false)), (name, hidden));
            Assert.Equal((name, await RefusalAsync(() => act(Guid.NewGuid()))), (name, hidden));
        }

        var kept = await As(world, FirstRep).Service().GetQuoteDetailAsync(id);
        Assert.Equal(("Open", "1"), (kept.Quote.State, kept.Quote.Version));
        Assert.Single(world.Quotes!.Envelopes);
        Assert.Equal("2", (await As(world, Manager).Service().ReviseQuoteAsync(id, RevisionOf("1"), Metadata("v-manager"))).Detail.Quote.Version);
    }

    [Fact]
    public async Task Quote_visibility_a_replayed_key_does_not_reopen_a_quote_the_actor_no_longer_sees()
    {
        var world = VisibilityWorld();
        var id = (await As(world, FirstRep).Service().CreateQuoteAsync(QuoteOf(), Metadata("v-1"))).Detail.Quote.Id;
        await As(world, Manager).Service().ReviseQuoteAsync(id, RevisionOf("1"), Metadata("v-revise"));
        world.Authority.Denied.Add(AllRecords);

        Assert.Equal((404, "not_found", false), await RefusalAsync(() => world.Service().ReviseQuoteAsync(id, RevisionOf("1"), Metadata("v-revise"))));
    }

    [Fact]
    public async Task Quote_visibility_a_list_read_under_a_scope_lost_meanwhile_is_not_released()
    {
        var world = VisibilityWorld();
        await As(world, FirstRep).Service().CreateQuoteAsync(QuoteOf(), Metadata("v-1"));
        As(world, Manager);
        var measured = 0;
        world.Authority.OnRead = (permission, _) =>
        {
            if (permission == AllRecords && ++measured == 1) world.Authority.Denied.Add(AllRecords);
        };

        Assert.Equal((403, "forbidden", false), await RefusalAsync(() => world.Service().GetQuoteListAsync(new SalesQuoteListQuery())));
        Assert.Equal(2, measured);
    }

    [Fact]
    public async Task Quote_visibility_is_not_in_force_while_its_name_is_not_catalogued()
    {
        var world = VisibilityWorld();
        world.Bindings = world.Bindings with { RecordsAllReadPermission = "sentetik.records.all.read" };
        var id = (await As(world, FirstRep).Service().CreateQuoteAsync(QuoteOf(), Metadata("v-1"))).Detail.Quote.Id;

        Assert.Single((await As(world, SecondRep).Service().GetQuoteListAsync(new SalesQuoteListQuery())).Items);
        Assert.Equal(id, (await world.Service().GetQuoteDetailAsync(id)).Quote.Id);
        Assert.DoesNotContain(AllRecords, world.Authority.Measured);
    }
}

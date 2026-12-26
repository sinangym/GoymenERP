using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// D list finding over a SYNTHETIC Cari owner: a list page carries its customers' names beside it in batches of at most 100; an
/// owner that fails or denies, or answers a party it was not asked, a repeat or a blank name, gives no names (null) and the page
/// itself is unchanged; a party the owner does not present (inactive or missing) loses only its own name.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task The_request_list_carries_its_customers_names_in_one_batch_and_any_owner_fault_only_drops_the_names()
    {
        var world = new World();
        await world.Service().CreateRequestAsync(RequestOf(), Metadata("names-1"));
        await world.Service().CreateRequestAsync(RequestOf(), Metadata("names-2"));

        var listed = await world.Service().GetRequestListAsync(new SalesRequestListQuery());
        Assert.Equal(2, listed.Items.Count);
        var party = Assert.Single(listed.Parties!);
        Assert.Equal((Party, $"CAR-{Party:N}", $"Legal {Party:N}"), (party.PartyId, party.Code, party.LegalName));
        Assert.Equal([Party], world.PartyDisplays.Asked);
        Assert.Equal((Company, Actor), (world.PartyDisplays.CompanyId, world.PartyDisplays.ActorId));

        foreach (var fault in new[] { "throw", "null", "denied", "unavailable", "malformed", "duplicate", "mismatch" })
        {
            world.PartyDisplays.Fault = fault;
            var page = await world.Service().GetRequestListAsync(new SalesRequestListQuery());
            Assert.Null(page.Parties);
            Assert.Equal(listed.Items.Select(item => item.Id), page.Items.Select(item => item.Id));
        }
    }

    [Fact]
    public async Task The_list_name_reader_asks_nothing_without_an_owner_or_parties_and_reads_in_batches_of_one_hundred()
    {
        Assert.Null(await SalesListPartyDisplays.ReadAsync(null, Company, Actor, [Party], CancellationToken.None));
        var owner = new FakePartyDisplays();
        Assert.Null(await SalesListPartyDisplays.ReadAsync(owner, Company, Actor, [], CancellationToken.None));
        Assert.Equal(0, owner.Calls);
        var many = Enumerable.Range(0, SalesListPartyDisplays.MaximumBatchSize).Select(_ => Guid.NewGuid()).ToArray();
        owner.Reverse = true;
        var names = await SalesListPartyDisplays.ReadAsync(owner, Company, Actor, [.. many, .. many], CancellationToken.None);
        Assert.Equal(many.Order(), names!.Select(item => item.PartyId));
        Assert.Equal(1, owner.Calls);

        // P3-B: 201 distinct parties are three batches (100, 100, 1); every name comes back, none asked twice.
        var counted = new FakePartyDisplays();
        var wide = Enumerable.Range(0, 2 * SalesListPartyDisplays.MaximumBatchSize + 1).Select(_ => Guid.NewGuid()).ToArray();
        var wideNames = await SalesListPartyDisplays.ReadAsync(counted, Company, Actor, wide, CancellationToken.None);
        Assert.Equal(wide.Order(), wideNames!.Select(item => item.PartyId));
        Assert.Equal([100, 100, 1], counted.BatchSizes);
    }

    [Fact]
    public async Task An_inactive_or_missing_party_loses_only_its_own_name_and_a_failed_batch_only_its_own_names()
    {
        // P3-A: the owner leaves out the party it does not present; the others keep their names.
        var owner = new FakePartyDisplays { Fault = "missing" };
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var names = await SalesListPartyDisplays.ReadAsync(owner, Company, Actor, [first, second], CancellationToken.None);
        var kept = Assert.Single(names!);
        Assert.Contains(kept.PartyId, new[] { first, second });

        // A failing batch loses only its names; a denial anywhere gives none.
        var wide = Enumerable.Range(0, SalesListPartyDisplays.MaximumBatchSize + 1).Select(_ => Guid.NewGuid()).ToArray();
        var flaky = new FakePartyDisplays { FailBatch = 2 };
        var partial = await SalesListPartyDisplays.ReadAsync(flaky, Company, Actor, wide, CancellationToken.None);
        Assert.Equal(SalesListPartyDisplays.MaximumBatchSize, partial!.Count);
        var denying = new FakePartyDisplays { DenyBatch = 2 };
        Assert.Null(await SalesListPartyDisplays.ReadAsync(denying, Company, Actor, wide, CancellationToken.None));

        // The list itself: its only customer not presented gives no names, and the page stands.
        var world = new World();
        await world.Service().CreateRequestAsync(RequestOf(), Metadata("names-missing"));
        world.PartyDisplays.Fault = "missing";
        var page = await world.Service().GetRequestListAsync(new SalesRequestListQuery());
        Assert.Null(page.Parties);
        Assert.Single(page.Items);
    }
}

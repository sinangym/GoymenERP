using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceWorkflowTests
{
    /// <summary>ALS-D157: closing reads the returns under their orders' locks, never reaches Finance and replays its first answer.</summary>
    [Fact]
    public async Task Closing_an_invoice_of_returned_goods_locks_the_orders_and_never_reaches_Finance()
    {
        var world = new World(recorded: true); var source = new MatchSource(world.Store); world.Matching = source;
        var (order, receipt, item) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var request = new PurchaseIncomingInvoiceCloseRequestV1("1", "SENTETIK mal geri gitti", [new(order, receipt, item)]);
        var result = await world.Service().CloseAsync(world.Id, request, Metadata("close"));
        Assert.Equal(PurchaseIncomingInvoiceStatus.Closed, result.Invoice.Status);
        Assert.Equal((PurchaseInvoiceClosureKind.GoodsReturned, "SENTETIK-actor"), (result.Invoice.Closure!.Kind, result.Invoice.Closure.ClosedBy));
        Assert.Equal([order], world.Store.LastOrdersToLock);
        Assert.Equal(item, Assert.Single(source.LastReturns).SupplierReturnId);
        Assert.True((await world.Service().CloseAsync(world.Id, request, Metadata("close"))).IsReplay);
        Assert.Equal([PurchaseIncomingInvoiceCommandsV1.Close], world.Store.Committed);
        Assert.Empty(world.Finance.Offers);
    }

    /// <summary>ROL-D60: the person's own invoice, but one of the named returns belongs to somebody else's order: missing, before the version.</summary>
    [Fact]
    public async Task Closing_names_only_orders_the_person_sees()
    {
        var world = new World(recorded: true); world.Matching = new MatchSource(world.Store);
        var (own, hidden) = (Guid.NewGuid(), Guid.NewGuid()); world.Records = new OrdersSeen(own);
        PurchaseIncomingInvoiceCloseRequestV1 Request(string version, params Guid[] orders) =>
            new(version, "SENTETIK mal geri gitti", [.. orders.Select(order => new PurchaseInvoiceReturnSelectionV1(order, Guid.NewGuid(), Guid.NewGuid()))]);
        foreach (var version in new[] { "1", "9" })
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CloseAsync(world.Id, Request(version, own, hidden), Metadata("hidden-" + version)));
            Assert.Equal((404, "not_found"), (refused.Status, refused.Code));
        }

        Assert.Empty(world.Store.Committed);
        Assert.Equal(PurchaseIncomingInvoiceStatus.Closed, (await world.Service().CloseAsync(world.Id, Request("1", own), Metadata("own"))).Invoice.Status);
    }

    private sealed class OrdersSeen(params Guid[] visible) : IPurchasingRecordGateV1
    {
        public Task<RecordVisibilityV1> MeasureAsync(Guid companyId, string actorId, CancellationToken cancellationToken = default) => Task.FromResult(RecordVisibilityV1.Own(actorId));

        public Task<IReadOnlySet<Guid>> VisibleAsync(RecordVisibilityV1 visibility, PurchasingRecordKindV1 kind, Guid companyId, IReadOnlyCollection<Guid> recordIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(kind == PurchasingRecordKindV1.AnyOrder ? recordIds.Intersect(visible).ToHashSet() : recordIds.ToHashSet());
    }

    /// <summary>ALS-D168: a part stayed, so the invoice waits; the link and the check lock the same orders and Finance is never asked.</summary>
    [Fact]
    public async Task A_partly_returned_invoice_waits_and_is_settled_against_the_document_linked_by_another_person()
    {
        var world = new World(recorded: true); var source = new MatchSource(world.Store) { ReturnedShare = 0.2m }; world.Matching = source;
        var order = Guid.NewGuid();
        var waiting = (await world.Service().CloseAsync(world.Id, new("1", "SENTETIK 2 iade", [new(order, Guid.NewGuid(), Guid.NewGuid())]), Metadata("wait"))).Invoice;
        Assert.Equal((PurchaseIncomingInvoiceStatus.AwaitingCorrection, PurchaseInvoiceClosureKind.CorrectedInvoiceExpected), (waiting.Status, waiting.Closure!.Kind));
        var receipt = waiting.Closure.Returns[0].AcceptanceId; var corrected = CorrectedOf(waiting.Restore(), receipt);

        // An unreadable source is unavailable, on the page and in the command, and leaves the invoice as it was.
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ReadCorrectionAsync(world.Id))).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().LinkCorrectionAsync(world.Id, new("2", corrected.Id), Metadata("unread")))).Status);
        source.Correction = new([new(order, "SENTETIK-PO", 1, receipt, Now, waiting.Lines[0].ProductId, waiting.Lines[0].UnitId, 10m, 2m, 8m, 8m, 80m)], [corrected], new HashSet<Guid>());
        Assert.Equal(("80.00", null), ((await world.Service().ReadCorrectionAsync(world.Id)).ExpectedNet, (await world.Service().ReadCorrectionAsync(world.Id)).ConfirmedPayable));

        Assert.Equal(PurchaseIncomingInvoice.CorrectionMismatch, await CodeAsync(() => world.Service().LinkCorrectionAsync(world.Id, new("2", Guid.NewGuid()), Metadata("unknown"))));
        source.Correction = source.Correction with { UsedElsewhere = new HashSet<Guid> { corrected.Id } };
        Assert.Equal(PurchaseIncomingInvoice.CorrectionAlreadyUsed, await CodeAsync(() => world.Service().LinkCorrectionAsync(world.Id, new("2", corrected.Id), Metadata("used"))));
        source.Correction = source.Correction with { UsedElsewhere = new HashSet<Guid>() };
        world.Authority.Denied = PurchaseIncomingInvoicePermissionNamesV1.Match;
        Assert.Equal("forbidden", await CodeAsync(() => world.Service().LinkCorrectionAsync(world.Id, new("2", corrected.Id), Metadata("denied"))));
        world.Authority.Denied = null; world.User.Actor = "SENTETIK-linker";
        Assert.Equal(PurchaseIncomingInvoiceStatus.AwaitingCorrection, (await world.Service().LinkCorrectionAsync(world.Id, new("2", corrected.Id), Metadata("link"))).Invoice.Status);
        Assert.Equal([order], world.Store.LastOrdersToLock);

        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, await CodeAsync(() => world.Service().SettleCorrectionAsync(world.Id, new("3", corrected.Id, "SENTETIK"), Metadata("self"))));
        world.User.Actor = "SENTETIK-actor"; world.Authority.Denied = PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance;
        Assert.Equal("forbidden", await CodeAsync(() => world.Service().SettleCorrectionAsync(world.Id, new("3", corrected.Id, "SENTETIK"), Metadata("no-right"))));
        world.Authority.Denied = null;
        Assert.Equal("validation_failed", await CodeAsync(() => world.Service().SettleCorrectionAsync(world.Id, new("3", corrected.Id, " "), Metadata("no-reason"))));
        // A link that appeared elsewhere meanwhile is seen again by the check.
        source.Correction = source.Correction with { UsedElsewhere = new HashSet<Guid> { corrected.Id } };
        Assert.Equal(PurchaseIncomingInvoice.CorrectionAlreadyUsed, await CodeAsync(() => world.Service().SettleCorrectionAsync(world.Id, new("3", corrected.Id, "SENTETIK"), Metadata("used-later"))));
        source.Correction = source.Correction with { UsedElsewhere = new HashSet<Guid>() };
        var settled = await world.Service().SettleCorrectionAsync(world.Id, new("3", corrected.Id, "SENTETIK kontrol"), Metadata("settle"));
        Assert.Equal((PurchaseIncomingInvoiceStatus.Closed, false), (settled.Invoice.Status, settled.IsReplay));
        Assert.True((await world.Service().SettleCorrectionAsync(world.Id, new("3", corrected.Id, "SENTETIK kontrol"), Metadata("settle"))).IsReplay);
        Assert.Equal([PurchaseIncomingInvoiceCommandsV1.Close, PurchaseIncomingInvoiceCommandsV1.LinkCorrection, PurchaseIncomingInvoiceCommandsV1.SettleCorrection], world.Store.Committed);
        Assert.Empty(world.Finance.Offers);

        static async Task<string> CodeAsync(Func<Task> action) => (await Assert.ThrowsAsync<PurchasingServiceException>(action)).Code;
    }

    private static PurchaseIncomingInvoice CorrectedOf(PurchaseIncomingInvoice old, Guid receipt)
    {
        var line = old.Lines[0]; var id = Guid.NewGuid(); var amounts = new PurchaseInvoiceAmounts(80m, 16m, 0m);
        var corrected = PurchaseIncomingInvoice.Record(Guid.NewGuid(), old.CompanyId, old.SupplierPartyId, old.CompanyAccountId, old.CurrencyId, old.CurrencyId, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('b', 64), "SENTETIK-corrected", Guid.NewGuid(), new(2026, 11, 18)), amounts, null,
            [new(id, 1, line.ProductId, line.UnitId, 8m, "material", "resale", 20m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 18), 96m, null)], "SENTETIK-preparer", Now);
        corrected.Match(1, [new(old.CompanyId, id, receipt, Guid.NewGuid(), Guid.NewGuid(), 1, old.SupplierPartyId, old.CompanyAccountId, old.CurrencyId, line.UnitId,
            8m, 80m, null, new(2026, 11, 16))], new(Guid.NewGuid(), 1, 0m, 0m), "SENTETIK-matcher");
        corrected.Finalize(2, Guid.NewGuid(), "SENTETIK-finalizer", Now);
        return corrected;
    }

    [Fact]
    public async Task Closing_is_refused_for_the_recorder_without_the_permission_or_a_return_and_after_matching()
    {
        var world = new World(recorded: true); world.Matching = new MatchSource(world.Store);
        var request = new PurchaseIncomingInvoiceCloseRequestV1("1", "SENTETIK", [new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())]);
        world.User.Actor = "SENTETIK-preparer";
        Assert.Equal((409, PurchaseIncomingInvoice.MakerChecker), await RefusedAsync(world, request, "maker"));
        world.User.Actor = "SENTETIK-actor";
        Assert.Equal(400, (await RefusedAsync(world, request with { Returns = [] }, "none")).Status);
        Assert.Equal(400, (await RefusedAsync(world, request with { Returns = [request.Returns[0], request.Returns[0]] }, "twice")).Status);
        Assert.Equal(400, (await RefusedAsync(world, request with { Returns = [request.Returns[0] with { GoodsAcceptanceId = Guid.Empty }] }, "receipt")).Status);
        Assert.Equal((409, PurchasingProblemCodesV1.VersionConflict), await RefusedAsync(world, request with { ExpectedVersion = "2" }, "stale"));
        world.Authority.Denied = PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance;
        Assert.Equal(403, (await RefusedAsync(world, request, "denied")).Status);
        Assert.Equal((1L, PurchaseIncomingInvoiceStatus.Recorded), (world.Store.Current.Version, world.Store.Current.Status));

        var matched = new World(); matched.Matching = new MatchSource(matched.Store);
        Assert.Equal((409, PurchaseIncomingInvoice.StateConflict), await RefusedAsync(matched, request with { ExpectedVersion = "2" }, "matched"));

        static async Task<(int Status, string Code)> RefusedAsync(World world, PurchaseIncomingInvoiceCloseRequestV1 request, string key)
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CloseAsync(world.Id, request, Metadata(key)));
            return (refused.Status, refused.Code);
        }
    }
}

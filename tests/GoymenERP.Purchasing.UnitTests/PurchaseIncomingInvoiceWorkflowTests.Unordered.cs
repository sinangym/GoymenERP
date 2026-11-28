using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceWorkflowTests
{
    [Fact]
    public async Task Unordered_matching_uses_native_command_replay_before_rereading_sources_and_no_order_locks()
    {
        var world = new World(recorded: true); var owner = new UnorderedMatchSource(world.Store);
        var service = UnorderedService(world, owner); var request = new PurchaseIncomingInvoiceUnorderedMatchRequestV1("1", [Guid.NewGuid()]);
        var matched = await service.MatchUnorderedAsync(world.Id, request, Metadata("unordered-match"));
        Assert.Equal(PurchaseIncomingInvoiceStatus.Matched, matched.Invoice.Status);
        Assert.Empty(world.Store.LastOrdersToLock); Assert.Empty(matched.Invoice.Matches); Assert.Null(matched.Invoice.Policy);
        Assert.True((await service.MatchUnorderedAsync(world.Id, request, Metadata("unordered-match"))).IsReplay);
        Assert.Equal(1, owner.Calls); Assert.Single(world.Store.Committed); Assert.Empty(world.Finance.Offers);
        var finalized = await service.FinalizeAsync(world.Id, new("2"), Metadata("unordered-finalize"));
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinanceAccepted, finalized.Invoice.Status);
        var payload = PurchaseIncomingInvoiceFinalizationV1.Event(finalized.Invoice.Restore());
        Assert.Null(Assert.Single(payload.Lines).GoodsCostSource);
        Assert.NotNull(Assert.Single(payload.Lines).UnorderedGoodsCostSource);
        Assert.Single(world.Finance.Offers);
    }

    [Fact]
    public async Task Unordered_matching_requires_real_owner_and_late_match_authority_without_stock_or_debt_effects()
    {
        var unavailable = new World(recorded: true);
        var request = new PurchaseIncomingInvoiceUnorderedMatchRequestV1("1", [Guid.NewGuid()]);
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            UnorderedService(unavailable, null).MatchUnorderedAsync(unavailable.Id, request, Metadata("missing-unordered")))).Status);
        Assert.Empty(unavailable.Store.Committed); Assert.Equal(1, unavailable.Store.Current.Version);
        var revoked = new World(recorded: true);
        var owner = new UnorderedMatchSource(revoked.Store) { AfterRead = () => revoked.Authority.Denied = PurchaseIncomingInvoicePermissionNamesV1.Match };
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            UnorderedService(revoked, owner).MatchUnorderedAsync(revoked.Id, request, Metadata("revoked-unordered")))).Status);
        Assert.Equal(1, revoked.Store.Current.Version); Assert.Empty(revoked.Store.Committed); Assert.Empty(revoked.Finance.Offers);
    }

    private static PurchaseIncomingInvoiceWorkflow UnorderedService(World world, IPurchaseUnorderedInvoiceMatchSourceV1? owner) =>
        new(world.Company, world.User, world.Authority, new Correlation(), world.Store, new Clock(), world.Finance, world.Diagnostics,
            unorderedMatching: owner);
    private sealed class UnorderedMatchSource(Store store) : IPurchaseUnorderedInvoiceMatchSourceV1
    {
        public int Calls { get; private set; }
        public Action? AfterRead { get; init; }
        public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice,
            IReadOnlyList<Guid> reviews, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            Assert.True(store.InMutation); Calls++; await fence(token);
            var line = Assert.Single(invoice.Lines);
            PurchaseInvoiceAcceptedUnorderedReceiptMatch source = new(invoice.CompanyId, invoice.Id, invoice.Version,
                line.Id, Assert.Single(reviews), new string('c', 64), "SENTETIK-reviewer", Guid.NewGuid(), Guid.NewGuid(), 1,
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "1", line.ProductId, "1", line.UnitId, Guid.NewGuid(), 1, 3,
                line.Quantity, invoice.CurrencyId, invoice.FunctionalCurrencyId, line.Amounts, line.FunctionalAmounts,
                invoice.Source.DocumentId, invoice.Source.DocumentVersion, invoice.Source.Sha256, invoice.Source.Ettn);
            AfterRead?.Invoke(); await fence(token); return [source];
        }
    }
}

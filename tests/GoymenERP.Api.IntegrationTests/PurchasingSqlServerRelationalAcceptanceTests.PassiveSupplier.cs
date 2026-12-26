using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D99 (3) on real SQL Server: which stored documents let a passive supplier's invoice file be recorded, and the recording
/// itself over the actual file reader and store. SENTETIK owners; the supplier's passive state comes from a synthetic Cari port.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Passive_supplier_earlier_document_is_an_approved_order_or_a_recorded_acceptance_of_the_same_account_and_company()
    {
        await using var run = await Run.StartAsync();
        Assert.False(await HasEarlierDocumentAsync(run, CompanyA, AcceptanceSupplier, AcceptanceAccount));
        var (orderId, lineId) = await AdvanceOrderAsync(run, "SENTETIK-passive");
        // A draft was never placed with the supplier: it closes nothing.
        Assert.False(await HasEarlierDocumentAsync(run, CompanyA, AcceptanceSupplier, AcceptanceAccount));
        await MutateAdvanceOrderAsync(run, orderId, PurchasingCommands.OrderApproveV1, OrderApprover,
            (order, now) => order.Approve(order.Version, OrderApprover, now), Approved);
        Assert.True(await HasEarlierDocumentAsync(run, CompanyA, AcceptanceSupplier, AcceptanceAccount));
        Assert.False(await HasEarlierDocumentAsync(run, CompanyA, AcceptanceSupplier, Guid.NewGuid()));
        Assert.False(await HasEarlierDocumentAsync(run, CompanyA, Guid.NewGuid(), AcceptanceAccount));
        Assert.False(await HasEarlierDocumentAsync(run, CompanyB, AcceptanceSupplier, AcceptanceAccount));
        await MutateAdvanceOrderAsync(run, orderId, PurchasingCommands.OrderLineCloseV1, run.Actor,
            (order, now) => order.CloseLine(order.Version, lineId, run.Actor, "SENTETIK kalan gelmeyecek", now), LineClosed);
        Assert.False(await HasEarlierDocumentAsync(run, CompanyA, AcceptanceSupplier, AcceptanceAccount));

        foreach (var service in new[] { false, true })
        {
            var request = UnorderedSqlRequest(service);
            Assert.False(await HasEarlierDocumentAsync(run, CompanyA, request.SupplierPartyId, request.CompanyAccountId));
            await using (var scope = UnorderedSqlScope(run, CompanyA))
                await RecordUnordered(scope, request, UnorderedEnvelope(run, "SENTETIK-passive-unordered-" + service));
            Assert.True(await HasEarlierDocumentAsync(run, CompanyA, request.SupplierPartyId, request.CompanyAccountId));
            Assert.False(await HasEarlierDocumentAsync(run, CompanyA, Guid.NewGuid(), request.CompanyAccountId));
            Assert.False(await HasEarlierDocumentAsync(run, CompanyB, request.SupplierPartyId, request.CompanyAccountId));
        }
    }

    [SqlServerFact]
    public async Task Passive_supplier_invoice_file_is_refused_without_an_earlier_document_and_recorded_once_with_one()
    {
        await using var run = await Run.StartAsync();
        var (orderId, _) = await AdvanceOrderAsync(run, "SENTETIK-passive-import");
        var inputs = new SyntheticImportAdmissionInputs(run.Actor, CompanyA) { Passive = true, Supplier = (AcceptanceSupplier, AcceptanceAccount) };
        var metadata = new PurchasingCommandMetadata("SENTETIK-passive-record", run.Correlation, null, DateTimeOffset.UtcNow);
        await using var scope = run.Store(CompanyA);
        await using var context = AdvanceContext(run, CompanyA, out var company);
        var imports = inputs.Imports(scope.Store);
        var id = (await imports.ReserveAsync(metadata with { IdempotencyKey = "SENTETIK-passive-reserve" })).Reservation.Id;
        var admission = inputs.Admission(imports, scope.Store, new PurchaseEarlierDocumentReadPort(context, company));
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => admission.RecordAsync(id, inputs.Request(), metadata));
        Assert.Equal((400, "passive_company_account"), (refused.Status, Assert.Single(refused.Errors!).Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoices WHERE InvoiceId=@id", ("@id", id)));

        await MutateAdvanceOrderAsync(run, orderId, PurchasingCommands.OrderApproveV1, OrderApprover,
            (order, now) => order.Approve(order.Version, OrderApprover, now), Approved);
        Assert.False((await admission.RecordAsync(id, inputs.Request(), metadata)).IsReplay);
        Assert.True((await admission.RecordAsync(id, inputs.Request(), metadata)).IsReplay);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoices WHERE InvoiceId=@id", ("@id", id)));
    }

    private static async Task<bool> HasEarlierDocumentAsync(Run run, Guid companyId, Guid party, Guid account)
    {
        await using var context = AdvanceContext(run, companyId, out var company);
        return await new PurchaseEarlierDocumentReadPort(context, company).ExistsAsync(companyId, party, account);
    }
}

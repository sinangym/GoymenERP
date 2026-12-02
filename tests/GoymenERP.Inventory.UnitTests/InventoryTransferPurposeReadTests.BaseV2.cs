using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Inventory.UnitTests;

public sealed partial class InventoryTransferPurposeReadTests
{
    [Fact]
    public async Task Base_plan_discovery_reuses_frozen_physical_projection_without_KG_or_cost_and_preserves_window()
    {
        var company = new CompanyContext(); company.Set(Company);
        var reader = new BaseCandidateSource(); var authority = new Authority(InventoryPermissionManifestV1.StockTransferWrite);
        var owner = new InventoryTransferPlanCandidates(company, new User(), authority, null, reader);
        var page = await owner.SearchBaseAsync("SENTETIK", 1);
        var candidate = Assert.Single(page.Items);
        Assert.True(page.SearchWindowFull); Assert.Equal("SENTETIK", page.Query); Assert.Equal(1, page.Limit);
        Assert.Equal("10.25", candidate.Physical.PhysicalQuantity); Assert.Null(candidate.Physical.QuantityKg);
        Assert.Equal(reader.Record.Label.BaseUnitBinding!.ProfileId, candidate.Physical.UnitProfileId);
        Assert.Equal(3L, candidate.Physical.UnitProfileVersion); Assert.Equal("7", candidate.Physical.LabelVersion);
        Assert.True(candidate.HasActiveAllocation); Assert.Equal("NotProjected", candidate.Physical.CostStatus);
        Assert.Null(candidate.Physical.BaseUnitCosts); Assert.Null(candidate.Physical.BaseUnitInvoiceShares);
        Assert.All(authority.Seen, permission => Assert.Equal(InventoryPermissionManifestV1.StockTransferWrite, permission));
    }
    [Fact]
    public async Task Base_candidate_source_is_never_read_without_consumer_authority_and_is_rechecked_after_await()
    {
        var company = new CompanyContext(); company.Set(Company);
        var reader = new BaseCandidateSource(); var authority = new Authority(InventoryPermissionManifestV1.StockTransferWrite) { Deny = true };
        var owner = new InventoryTransferPlanCandidates(company, new User(), authority, null, reader);
        Assert.Equal(403, (await Assert.ThrowsAsync<InventoryTransferException>(() => owner.SearchBaseAsync(null))).Status);
        Assert.Equal(0, reader.Calls);
        authority.Deny = false; reader.After = () => authority.Deny = true;
        Assert.Equal(403, (await Assert.ThrowsAsync<InventoryTransferException>(() => owner.SearchBaseAsync(null))).Status);
        Assert.Equal(1, reader.Calls);
    }
    [Theory]
    [InlineData("foreign", 503)]
    [InlineData("version", 409)]
    [InlineData("missing", 503)]
    public async Task Foreign_missing_and_stale_typed_snapshot_never_becomes_a_successful_empty_window(string fault, int expected)
    {
        var company = new CompanyContext(); company.Set(Company);
        var reader = new BaseCandidateSource();
        if (fault == "foreign") reader.Record = CandidateRecord(Guid.NewGuid());
        if (fault == "version") reader.Failure = new InventoryLabelDetailException(409, InventoryLabelDetailCodesV1.ReadConflict);
        var owner = new InventoryTransferPlanCandidates(company, new User(), new Authority(InventoryPermissionManifestV1.StockTransferWrite),
            null, fault == "missing" ? null : reader);
        Assert.Equal(expected, (await Assert.ThrowsAsync<InventoryTransferException>(() => owner.SearchBaseAsync(null))).Status);
    }
    private static InventoryLabelPhysicalRecordV2 CandidateRecord(Guid? actualCompany = null)
    {
        var company = actualCompany ?? Company;
        var binding = new StockBaseUnitBindingV1(company, Guid.NewGuid(), Guid.NewGuid(), 3, 2);
        var label = MaterialLabel.InBaseUnit(Guid.NewGuid(), company, "SENTETIK-BASE", Guid.NewGuid(), Guid.NewGuid(), "SENTETIK-product-version", binding);
        var position = new StockPosition(company, new(StockPartyKind.Company, company), new(StockPartyKind.Company, company),
            Guid.NewGuid(), label, BlockState.Free);
        return new(7, label, [StockBalance.InBaseUnit(position, binding, 10.25m)]);
    }
    private sealed class BaseCandidateSource : IInventoryTransferPlanCandidateReaderV2
    {
        internal InventoryLabelPhysicalRecordV2 Record = CandidateRecord();
        internal int Calls; internal Action? After; internal Exception? Failure;
        public Task<InventoryTransferPlanCandidateWindowV2> SearchBaseAsync(Guid companyId, string? query, int limit, CancellationToken token)
        {
            Calls++; After?.Invoke();
            return Failure is null ? Task.FromResult(new InventoryTransferPlanCandidateWindowV2([new(Record, true)], true))
                : Task.FromException<InventoryTransferPlanCandidateWindowV2>(Failure);
        }
    }
}

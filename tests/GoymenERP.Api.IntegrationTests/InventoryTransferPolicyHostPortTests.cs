using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class InventoryTransferPolicyHostPortTests
{
    private static readonly Guid Company = Guid.Parse("dd946c8f-f49c-4127-9bc2-e9173051f0f1");
    private static readonly Guid Transfer = Guid.Parse("d384b48c-c438-4f26-bc61-8023901f1a22");
    private static readonly Guid Location = Guid.Parse("a73880de-a9c7-43df-9d10-49a2b65c5cf2");
    private static readonly DateTimeOffset At = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Kilograms")]
    [InlineData("BaseUnit")]
    public async Task Physical_reference_reuses_the_native_ordered_identity_without_any_KG_read_or_error_fallback(string kind)
    {
        var company = new PhysicalCompany(); var legacy = new LegacyReader();
        var native = new PhysicalReader(kind);
        var owner = new InventoryLogisticsTransferReferenceSource(legacy, company, new PhysicalUser(), native);
        var result = await owner.ReadAsync(Company, Transfer);
        Assert.NotNull(result);
        Assert.Equal(Transfer, result.TransferId); Assert.Equal(Company, result.CompanyId);
        Assert.Equal(native.Value.OrderedLineIds, result.OrderedLineIds);
        Assert.Equal(9007199254740993L, result.Version);
        Assert.Equal(0, legacy.Calls);
    }

    [Fact]
    public async Task Foreign_or_late_company_physical_proof_never_falls_back_to_legacy_quantity_read()
    {
        var company = new PhysicalCompany(); var legacy = new LegacyReader(); var native = new PhysicalReader("BaseUnit");
        var owner = new InventoryLogisticsTransferReferenceSource(legacy, company, new PhysicalUser(), native);
        native.Value = native.Value with { CompanyId = Guid.NewGuid() };
        await Assert.ThrowsAsync<LogisticsTransferDepartureException>(() => owner.ReadAsync(Company, Transfer));
        native.Value = native.Value with { CompanyId = Company };
        native.After = () => company.CompanyId = Guid.NewGuid();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => owner.ReadAsync(Company, Transfer));
        Assert.Equal(0, legacy.Calls);
    }

    private sealed class LegacyReader : IInventoryTransferReaderV1
    {
        public int Calls { get; private set; }
        public Task<InventoryTransferViewV1?> ReadAsync(Guid id, CancellationToken token = default)
        { Calls++; throw new InvalidOperationException("The configured physical owner must not read KG or mask failure with fallback."); }
    }
    private sealed class PhysicalReader(string kind) : IInventoryTransferPhysicalReferenceReaderV2
    {
        public InventoryTransferPhysicalReferenceV2 Value { get; set; } = new(Company, Transfer, kind, "9007199254740993",
            "Dispatched", Location, "Company", Company, Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), "Company", Company,
            At, At.AddMinutes(1), [Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001")]);
        public Action? After { get; set; }
        public Task<InventoryTransferPhysicalReferenceV2?> ReadPhysicalReferenceAsync(Guid id, CancellationToken token = default)
        { After?.Invoke(); return Task.FromResult<InventoryTransferPhysicalReferenceV2?>(Value); }
    }
    private sealed class PhysicalCompany : ICompanyContext
    { public bool IsResolved => true; public Guid CompanyId { get; set; } = Company; public void Set(Guid companyId) => CompanyId = companyId; }
    private sealed class PhysicalUser : ICurrentUser
    {
        public bool IsAuthenticated => true; public string UserId => "synthetic-physical-user";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    [Theory]
    [InlineData(LogisticsTransferEDispatchAssociationV1.Unknown)]
    [InlineData(LogisticsTransferEDispatchAssociationV1.Linked)]
    public void Missing_or_legacy_official_evidence_never_becomes_no_link_or_not_sent(LogisticsTransferEDispatchAssociationV1 association)
    {
        var actual = LogisticsInventoryTransferCancelGate.Map(new(Company, Transfer, Location, At),
            new(Company, Transfer, Location, association, 1, null, null, false, null,
                LogisticsTransferDepartureV1.SourceVersion + "/1"));
        Assert.Equal(InventoryTransferEDispatchLinkV1.Unreadable, actual.EDispatchLink);
        Assert.Equal(InventoryTransferDepartureFactStatusV1.Unreadable, actual.EDispatchSentToGib.Status);
    }

    [Fact]
    public void Explicit_owner_no_link_fact_maps_only_the_recorded_physical_exit_without_a_GIB_success_claim()
    {
        var actual = LogisticsInventoryTransferCancelGate.Map(new(Company, Transfer, Location, At),
            new(Company, Transfer, Location, LogisticsTransferEDispatchAssociationV1.NotLinked, 2, null, At.AddMinutes(1), false, null,
                LogisticsTransferDepartureV1.SourceVersion + "/2"));
        Assert.Equal(InventoryTransferEDispatchLinkV1.NotLinked, actual.EDispatchLink);
        Assert.Equal(InventoryTransferDepartureFactStatusV1.NotOccurred, actual.EDispatchSentToGib.Status);
        Assert.Null(actual.EDispatchSentToGib.OccurredAtUtc);
        Assert.Equal(At.AddMinutes(1), actual.VehicleExit.OccurredAtUtc);
    }

    [Fact]
    public void A_foreign_or_undated_official_send_is_unreadable_even_if_the_owner_boolean_says_sent()
    {
        foreach (var proof in new[]
        {
            new LogisticsTransferEDispatchEvidenceV1(Guid.NewGuid(), Transfer, Guid.NewGuid(), 1, true, At, true, At.AddMinutes(1), null),
            new LogisticsTransferEDispatchEvidenceV1(Company, Transfer, Guid.NewGuid(), 1, true, At, true, null, null),
            new LogisticsTransferEDispatchEvidenceV1(Company, Transfer, Guid.NewGuid(), 1, true, At, false, At.AddMinutes(1), null),
        })
        {
            var actual = LogisticsInventoryTransferCancelGate.Map(new(Company, Transfer, Location, At),
                new(Company, Transfer, Location, LogisticsTransferEDispatchAssociationV1.Linked, 1, null, null, false, proof,
                    LogisticsTransferDepartureV1.SourceVersion + "/1"));
            Assert.Equal(InventoryTransferEDispatchLinkV1.Unreadable, actual.EDispatchLink);
        }
    }
}

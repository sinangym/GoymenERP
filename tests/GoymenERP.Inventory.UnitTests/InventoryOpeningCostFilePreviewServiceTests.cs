using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;

namespace GoymenERP.Inventory.UnitTests;

public sealed class InventoryOpeningCostFilePreviewServiceTests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly byte[] File = Encoding.UTF8.GetBytes(
        "mikroStockCode,stockClass,locationCode,quantityKg,unitCostPerKg,basis\r\nMK-1,,DEPO-1,10,5,SENTETIK\r\n");

    [Fact]
    public async Task A_preview_needs_the_opening_cost_submit_permission_before_and_after_the_read()
    {
        var granted = new Authority(InventoryPermissionManifestV1.OpeningCostSubmit);
        var preview = await Service(granted).PreviewAsync("acilis.csv", File);
        Assert.True(preview.Acceptable);
        Assert.Equal(new[] { InventoryPermissionManifestV1.OpeningCostSubmit, InventoryPermissionManifestV1.OpeningCostSubmit }, granted.Measured);

        var denied = await Assert.ThrowsAsync<InventoryOpeningCostFileAccessException>(() =>
            Service(new Authority(InventoryPermissionManifestV1.OpeningCostApprove)).PreviewAsync("acilis.csv", File));
        Assert.Equal(403, denied.StatusCode);
        var revoked = await Assert.ThrowsAsync<InventoryOpeningCostFileAccessException>(() =>
            Service(new Authority(InventoryPermissionManifestV1.OpeningCostSubmit) { RevokeAfterCalls = 1 }).PreviewAsync("acilis.csv", File));
        Assert.Equal(403, revoked.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\u0001.csv")]
    public async Task A_file_without_a_usable_name_is_refused(string name)
    {
        var refused = await Assert.ThrowsAsync<InventoryOpeningCostFileException>(() =>
            Service(new Authority(InventoryPermissionManifestV1.OpeningCostSubmit)).PreviewAsync(name, File));
        Assert.Equal(InventoryOpeningCostFileCodesV1.FileInvalid, refused.Code);
    }

    private static InventoryOpeningCostFilePreviewService Service(Authority authority)
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(company, new User(), authority);
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class Authority(params string[] granted) : IErpAuthorityRevalidationService
    {
        public List<string> Measured { get; } = [];
        public int? RevokeAfterCalls { get; init; }

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Measured.Add(permission);
            if (companyId != Company || !granted.Contains(permission, StringComparer.Ordinal) || RevokeAfterCalls is { } limit && Measured.Count > limit)
                return Task.FromResult(PermissionScope.Denied);
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal), new HashSet<Guid>(),
                new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}

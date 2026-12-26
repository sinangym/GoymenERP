using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Product.UnitTests;

public sealed class ProductInitialCodeGroupTests
{
    [Fact]
    public void Approved_source_defines_the_exact_Sac_group()
    {
        var group = ProductInitialCodeGroupV1.Sac();

        Assert.Equal("issue66-5979389135", ProductInitialCodeGroupV1.SourceRef);
        Assert.Equal(Guid.Parse("4a97dc56-91c7-57f3-bf78-0652ab82b266"), ProductInitialCodeGroupV1.NamespaceId);
        Assert.Equal(Guid.Parse("829e576d-c635-502a-97b8-9d5074c9d6a0"), group.Id);
        Assert.Equal("Sac", group.Name);
        Assert.Equal("SAC", group.Prefix);
    }

    [Fact]
    public void Data_only_release_migration_is_discoverable_without_model_drift()
    {
        using var context = new ProductDbContext(new DbContextOptionsBuilder<ProductDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;",
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "product"))
            .Options);

        Assert.Contains(ReleaseInitialProductCodeGroup.MigrationId, context.Database.GetMigrations());
    }

    [Theory]
    [InlineData("BRP", "Boru ve profil", "7cc2cccb-1ae9-50da-bd96-9a36e630a785")]
    [InlineData("INS", "İnşaat demiri ve çelik hasır", "7ced2162-4fec-51f4-ad79-1b86b0591adb")]
    [InlineData("HAD", "Hadde profili", "c24b6c61-c6e6-55b6-a9e9-fe856080916f")]
    [InlineData("HRD", "Hurda", "f8d0e107-caca-552b-ac23-8117f4d80f4a")]
    [InlineData("HZM", "Hizmet", "06c8b876-2a0c-5abd-a210-bcb78c66c1fa")]
    public void Approved_decisions_define_the_exact_opening_groups_with_the_Sac_UUIDv5_scheme(
        string prefix, string name, string id)
    {
        var group = Assert.Single(ProductInitialCodeGroupV1.OpeningGroups(), candidate => candidate.Prefix == prefix);

        Assert.Equal("KIM-D106+KIM-D108", ProductInitialCodeGroupV1.OpeningGroupsSourceRef);
        Assert.Equal(Guid.Parse(id), group.Id);
        Assert.Equal(UuidV5(ProductInitialCodeGroupV1.NamespaceId, prefix.ToLowerInvariant()), group.Id);
        Assert.Equal(name, group.Name);
        Assert.Equal(prefix, group.Prefix);
    }

    [Fact]
    public void Released_groups_are_Sac_then_the_five_opening_groups_and_Sac_keeps_its_UUIDv5_id()
    {
        Assert.Equal(UuidV5(Guid.Parse("6ba7b811-9dad-11d1-80b4-00c04fd430c8"),
                "https://github.com/sinangym/GoymenERP/product/code-groups"),
            ProductInitialCodeGroupV1.NamespaceId);
        Assert.Equal(UuidV5(ProductInitialCodeGroupV1.NamespaceId, "sac"), ProductInitialCodeGroupV1.SacGroupId);
        Assert.Equal(["SAC", "BRP", "INS", "HAD", "HRD", "HZM"],
            ProductInitialCodeGroupV1.Released().Select(group => group.Prefix));
        Assert.Equal(6, ProductInitialCodeGroupV1.Released().Select(group => group.Id).Distinct().Count());
    }

    [Fact]
    public void Only_the_four_stockable_groups_require_a_family_before_activation()
    {
        var stockable = ProductInitialCodeGroupV1.Released()
            .Where(group => ProductInitialCodeGroupV1.FamilyRequiredForActivationGroupIds.Contains(group.Id))
            .Select(group => group.Prefix);

        Assert.Equal(["SAC", "BRP", "INS", "HAD"], stockable);
        Assert.Equal(4, ProductInitialCodeGroupV1.FamilyRequiredForActivationGroupIds.Count);
    }

    [Fact]
    public void The_opening_groups_migration_precedes_the_long_product_release_keeps_the_snapshot_and_its_Down_refuses_first_with_52550()
    {
        using var context = new ProductDbContext(new DbContextOptionsBuilder<ProductDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;",
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "product"))
            .Options);
        // AG-020 (52629) and Z-01 (52749) come after the opening groups release.
        Assert.Equal(["AddProductCogsClassifications", "ReleaseOpeningProductCodeGroups", "ReleaseLongAndColdFlatProductDefinitions",
                "AddProductPurposeProfiles"],
            context.Database.GetMigrations().TakeLast(4).Select(name => name.Split('_', 2)[1]));
        Assert.Equal(ReleaseOpeningProductCodeGroups.MigrationId, context.Database.GetMigrations().SkipLast(2).Last());
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new ReleaseOpeningProductCodeGroups();
        var up = Assert.IsType<SqlOperation>(Assert.Single(migration.UpOperations)).Sql;
        Assert.Contains("THROW 52550", up, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO [product].[CodeGroups] ([Id], [Name], [Prefix])", up, StringComparison.Ordinal);
        foreach (var group in ProductInitialCodeGroupV1.OpeningGroups())
            Assert.Contains($"('{group.Id:D}', N'{group.Name}', '{group.Prefix}')", up, StringComparison.Ordinal);
        Assert.DoesNotContain(ProductInitialCodeGroupV1.SacGroupId.ToString("D"), up, StringComparison.Ordinal);

        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Single(migration.DownOperations);
        Assert.StartsWith("IF (SELECT COUNT(*) FROM [product].[CodeGroups]", down.TrimStart(), StringComparison.Ordinal);
        Assert.Equal(3, down.Split("THROW 52550", StringSplitOptions.None).Length - 1);
        Assert.Contains("[product].[Products]", down, StringComparison.Ordinal);
        Assert.Contains("[idempotency].[GroupSharedCommandTerminals]", down, StringComparison.Ordinal);
        Assert.True(down.IndexOf("THROW 52550", StringComparison.Ordinal)
            < down.IndexOf("DELETE FROM [product].[CodeGroups]", StringComparison.Ordinal));
        Assert.DoesNotContain(ProductInitialCodeGroupV1.SacGroupId.ToString("D"), down, StringComparison.Ordinal);
    }

    private static Guid UuidV5(Guid namespaceId, string name)
    {
        var namespaceBytes = namespaceId.ToByteArray(bigEndian: true);
        var hash = SHA1.HashData([.. namespaceBytes, .. Encoding.UTF8.GetBytes(name)]);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}

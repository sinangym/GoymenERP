using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The opening Product code groups BRP, INS, HAD (KIM-D106) and HRD, HZM (KIM-D108) against real SQL Server:
/// the data-only release is readable through the group list and the import catalogue, refuses collisions
/// and its forward-fix Down (THROW 52548) refuses while a card or replay history references a new group.
/// </summary>
public sealed partial class ProductInitialCodeGroupSqlServerRelationalAcceptanceTests
{
    private const string BeforeOpeningGroupsMigration = "20261117082903_AddProductCogsClassifications";
    private const int OpeningGroupsThrow = 52548;
    private static readonly Guid OpeningProductId = Guid.Parse("7cc2cccb-1ae9-50da-bd96-9a36e630a786");

    [SqlServerFact]
    public async Task Opening_groups_release_is_readable_through_the_group_list_and_the_import_catalogue()
    {
        await using var run = await Run.StartAsync();

        await AssertOpeningExactAsync(run.Factory.DatabaseConnectionString);
        await MigrateAsync(run.Factory); // Exact migration history replay: no second effect.
        await AssertOpeningExactAsync(run.Factory.DatabaseConnectionString);

        await using var scope = run.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
        var listed = await new ProductReadStore(context).ReadCodeGroupsAsync(
            GroupSharedMasterReadContext.FromServerDecision(new(true, GroupSharedMasterKind.Product,
                GroupSharedMasterOperation.Read, Guid.Parse("20000000-0000-0000-0000-000000000003"),
                Guid.Parse("10000000-0000-0000-0000-000000000001"), "rev-opening-groups")),
            default);
        Assert.Equal(ProductInitialCodeGroupV1.Released().Select(group => group.ToContract()).OrderBy(group => group.Id),
            listed.OrderBy(group => group.Id));

        var catalogue = await new ProductImportCatalogReader(context).ReadAsync(
            GroupSharedMasterCommandContext.FromServerDecision(new(true, GroupSharedMasterKind.Product,
                    GroupSharedMasterOperation.DraftCreate, Guid.Parse("20000000-0000-0000-0000-000000000003"),
                    Guid.Parse("10000000-0000-0000-0000-000000000001"), "rev-opening-groups"),
                GroupSharedMasterOperation.DraftCreate),
            default);
        // The import catalogue carries each group's prefix so a group cell may name the code (e.g. BRP) or the id.
        Assert.Equal(ProductInitialCodeGroupV1.Released().Select(group => (group.Id, group.Prefix)).OrderBy(group => group.Id),
            catalogue.CodeGroups.Select(group => (group.Key, group.Value)).OrderBy(group => group.Key));
    }

    [SqlServerFact]
    public async Task Opening_groups_release_refuses_an_existing_identity_name_or_prefix_without_adopting_it()
    {
        await using var run = await Run.StartAsync();
        await MigrateAsync(run.Factory, BeforeOpeningGroupsMigration);
        Assert.Equal(0, await CountOpeningAsync(run.Factory.DatabaseConnectionString));
        var conflictId = Guid.Parse("f8d0e107-caca-552b-ac23-8117f4d80f4b");
        await ExecuteAsync(run.Factory.DatabaseConnectionString, $"""
            INSERT INTO [product].[CodeGroups] ([Id], [Name], [Prefix])
            VALUES ('{conflictId:D}', N'Unverified scrap group', 'HRD');
            """);

        var refusal = await Assert.ThrowsAsync<SqlException>(() =>
            MigrateAsync(run.Factory, ReleaseOpeningProductCodeGroups.MigrationId));

        Assert.Equal(OpeningGroupsThrow, refusal.Number);
        Assert.Contains("conflicts with an existing group", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(("Unverified scrap group", "HRD"), await ReadGroupAsync(run.Factory.DatabaseConnectionString, conflictId));
        Assert.Equal(0, await CountOpeningAsync(run.Factory.DatabaseConnectionString));
    }

    [SqlServerFact]
    public async Task The_opening_groups_migrations_Down_passes_with_no_product_on_the_new_groups_and_refuses_while_a_product_references_one()
    {
        await using var run = await Run.StartAsync();
        var connection = run.Factory.DatabaseConnectionString;

        await ExecuteAsync(connection, $"UPDATE [product].[CodeGroups] SET [Name] = N'Hurda ' WHERE [Id] = '{ProductInitialCodeGroupV1.HrdGroupId:D}'");
        var changed = await Assert.ThrowsAsync<SqlException>(() => MigrateAsync(run.Factory, BeforeOpeningGroupsMigration));
        Assert.Equal(OpeningGroupsThrow, changed.Number);
        Assert.Contains("missing or changed", changed.Message, StringComparison.Ordinal);
        await ExecuteAsync(connection, $"UPDATE [product].[CodeGroups] SET [Name] = N'Hurda' WHERE [Id] = '{ProductInitialCodeGroupV1.HrdGroupId:D}'");

        await InsertOpeningProductAsync(connection, ProductInitialCodeGroupV1.BrpGroupId, "BRP-1");
        var referenced = await Assert.ThrowsAsync<SqlException>(() => MigrateAsync(run.Factory, BeforeOpeningGroupsMigration));
        Assert.Equal(OpeningGroupsThrow, referenced.Number);
        Assert.Contains("Product cards or code history reference", referenced.Message, StringComparison.Ordinal);
        Assert.Equal(5, await CountOpeningAsync(connection));
        Assert.Equal(1, await CountAsync(connection,
            $"SELECT COUNT(*) FROM [product].[Products] WHERE [Id] = '{OpeningProductId:D}'"));
        await ExecuteAsync(connection, $"DELETE FROM [product].[Products] WHERE [Id] = '{OpeningProductId:D}'");

        await ExecuteAsync(connection, $$"""
            INSERT INTO [idempotency].[GroupSharedCommandTerminals]
                ([Subject], [CommandName], [IdempotencyKeyHash], [LocalActorId], [OriginCompanyId], [RequestHash],
                 [StatusCode], [ResponseJson], [OriginalCorrelationId], [SchemaVersion], [CompletedAtUtc])
            VALUES ('Product', 'product.draft.create.v1', REPLICATE('A', 64),
                '20000000-0000-0000-0000-000000000003', '10000000-0000-0000-0000-000000000001', REPLICATE('B', 64),
                201, N'{"card":{"product":{"groupId":"{{ProductInitialCodeGroupV1.HzmGroupId:D}}"} } }',
                'product-hzm-rollback-history', 1, '2026-12-07T00:00:00+00:00');
            """);
        var historical = await Assert.ThrowsAsync<SqlException>(() => MigrateAsync(run.Factory, BeforeOpeningGroupsMigration));
        Assert.Equal(OpeningGroupsThrow, historical.Number);
        Assert.Contains("replay history references", historical.Message, StringComparison.Ordinal);
        Assert.Equal(5, await CountOpeningAsync(connection));
        await ExecuteAsync(connection, """
            DELETE FROM [idempotency].[GroupSharedCommandTerminals]
            WHERE [Subject] = 'Product' AND [IdempotencyKeyHash] = REPLICATE('A', 64);
            """);

        // A card on SAC is not protected by this migration: Down passes and removes exactly the five rows.
        await InsertOpeningProductAsync(connection, ProductInitialCodeGroupV1.SacGroupId, "SAC-1");
        await MigrateAsync(run.Factory, BeforeOpeningGroupsMigration);
        Assert.Equal(0, await CountOpeningAsync(connection));
        await AssertExactAsync(connection);
        Assert.Equal(1, await CountAsync(connection,
            $"SELECT COUNT(*) FROM [product].[Products] WHERE [Id] = '{OpeningProductId:D}'"));

        await MigrateAsync(run.Factory);
        await AssertOpeningExactAsync(connection);
    }

    private static async Task InsertOpeningProductAsync(string connectionString, Guid groupId, string code) =>
        await ExecuteAsync(connectionString, $$"""
            INSERT INTO [product].[Products]
                ([Id], [Code], [Name], [GroupId], [ClassId], [FamilyId],
                 [PurchasableValue], [PurchasableProvenance], [SellableValue], [SellableProvenance],
                 [ProductionInputValue], [ProductionInputProvenance], [ProductionOutputValue], [ProductionOutputProvenance],
                 [Lifecycle], [Version], [CreatedAtUtc], [UpdatedAtUtc], [ReferencesJson])
            VALUES
                ('{{OpeningProductId:D}}', '{{code}}', N'Opening group rollback reference', '{{groupId:D}}', NULL, NULL,
                 NULL, 0, NULL, 0, NULL, 0, NULL, 0, 0, 1,
                 '2026-12-07T00:00:00+00:00', '2026-12-07T00:00:00+00:00', N'{}');
            """);

    private static async Task<int> CountOpeningAsync(string connectionString)
    {
        var ids = string.Join(", ", ProductInitialCodeGroupV1.OpeningGroups().Select(group => $"'{group.Id:D}'"));
        return await CountAsync(connectionString, $"SELECT COUNT(*) FROM [product].[CodeGroups] WHERE [Id] IN ({ids})");
    }

    private static async Task AssertOpeningExactAsync(string connectionString)
    {
        await AssertExactAsync(connectionString);
        foreach (var group in ProductInitialCodeGroupV1.OpeningGroups())
        {
            Assert.Equal((group.Name, group.Prefix), await ReadGroupAsync(connectionString, group.Id));
            Assert.Equal(1, await CountAsync(connectionString,
                $"SELECT COUNT(*) FROM [product].[CodeGroups] WHERE [Prefix] = '{group.Prefix}'"));
        }

        Assert.Equal(ProductInitialCodeGroupV1.Released().Count,
            await CountAsync(connectionString, "SELECT COUNT(*) FROM [product].[CodeGroups]"));
    }
}

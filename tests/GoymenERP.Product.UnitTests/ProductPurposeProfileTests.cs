using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Domain.Products;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Product.UnitTests;

public sealed class ProductPurposeProfileTests
{
    private static readonly Guid Company = Guid.Parse("8a6f1d2e-0000-4000-8000-000000000001");
    private static readonly Guid Center = Guid.Parse("8a6f1d2e-0000-4000-8000-000000000002");

    private static ProductPurposeRolesV1 R(bool purchasable = false, bool sellable = false, bool input = false, bool output = false) =>
        new(purchasable, sellable, input, output);

    [Fact]
    public void The_same_sheet_may_be_a_production_input_and_bought_for_resale_at_once()
    {
        var roles = R(purchasable: true, sellable: true, input: true);
        Assert.Null(ProductPurposeProfileRulesV1.Validate(Profile(roles, ProductDefaultPurchasePurposeV1.DecideOnOrder) with { BoughtForResale = true }));
        Assert.Equal(new[] { ProductPurchaseClassV1.Production, ProductPurchaseClassV1.Trade }, ProductPurchaseClassesV1.Allowed(roles, true));
    }

    [Theory]
    [InlineData(true, true, false, false, new ProductPurchaseClassV1[0])]
    [InlineData(true, true, false, true, new[] { ProductPurchaseClassV1.Trade })]
    [InlineData(true, false, false, true, new ProductPurchaseClassV1[0])]
    [InlineData(false, false, true, false, new[] { ProductPurchaseClassV1.Production })]
    public void Trade_needs_the_resale_flag_and_production_needs_production_input(bool purchasable, bool sellable, bool input, bool resale,
        ProductPurchaseClassV1[] expected)
    {
        Assert.Equal(expected, ProductPurchaseClassesV1.Allowed(R(purchasable, sellable, input), resale));
    }

    [Fact]
    public void An_input_bought_and_an_own_product_sold_is_not_trade_goods_without_the_resale_flag()
    {
        // Correction 26 Dec: input + output + purchasable + sellable, resale flag off → a Trade default is refused.
        var roles = R(purchasable: true, sellable: true, input: true, output: true);
        Assert.Equal(new ProductPurposeRefusalV1(422, ProductPurposeProfileCodesV1.PurchasePurposeMismatch),
            ProductPurposeProfileRulesV1.Validate(Profile(roles, ProductDefaultPurchasePurposeV1.Trade)));
        Assert.Equal(new ProductPurposeRefusalV1(422, ProductPurposeProfileCodesV1.ResaleRequiresPurchasableAndSellable),
            ProductPurposeProfileRulesV1.Validate(Profile(R(purchasable: true), ProductDefaultPurchasePurposeV1.DecideOnOrder) with { BoughtForResale = true }));
    }

    [Fact]
    public void Not_evaluated_roles_allow_no_class_and_a_proposal_must_name_every_role()
    {
        var unknown = new ProductPurposeRolesV1(null, null, null, null);
        Assert.Empty(ProductPurchaseClassesV1.Allowed(unknown, true));
        Assert.Equal(new ProductPurposeRefusalV1(400, ProductPurposeProfileCodesV1.InvalidRequest),
            ProductPurposeProfileRulesV1.Validate(Profile(unknown, ProductDefaultPurchasePurposeV1.DecideOnOrder)));
    }

    [Fact]
    public void A_profile_without_any_role_or_customer_goods_is_refused_with_422()
    {
        Assert.Equal(new ProductPurposeRefusalV1(422, ProductPurposeProfileCodesV1.AttributeRequired),
            ProductPurposeProfileRulesV1.Validate(Profile(R(), ProductDefaultPurchasePurposeV1.DecideOnOrder)));
        Assert.Null(ProductPurposeProfileRulesV1.Validate(new ProductPurposeProfileV1(R(), false, true, ProductDefaultPurchasePurposeV1.DecideOnOrder, [])));
    }

    [Theory]
    [InlineData(true, true, false, ProductDefaultPurchasePurposeV1.Trade)]
    [InlineData(true, true, false, ProductDefaultPurchasePurposeV1.Production)]
    public void A_default_purpose_outside_the_allowed_classes_is_422(bool purchasable, bool sellable, bool input,
        ProductDefaultPurchasePurposeV1 purpose)
    {
        Assert.Equal(new ProductPurposeRefusalV1(422, ProductPurposeProfileCodesV1.PurchasePurposeMismatch),
            ProductPurposeProfileRulesV1.Validate(Profile(R(purchasable, sellable, input), purpose)));
    }

    [Fact]
    public void Work_centers_need_in_house_production_or_customer_goods()
    {
        var center = new ProductPurposeWorkCenterV1(Company, Center);
        Assert.Equal(new ProductPurposeRefusalV1(422, ProductPurposeProfileCodesV1.WorkCenterRequiresManufacturing),
            ProductPurposeProfileRulesV1.Validate(Profile(R(purchasable: true, sellable: true), ProductDefaultPurchasePurposeV1.DecideOnOrder, center)));
        Assert.Null(ProductPurposeProfileRulesV1.Validate(Profile(R(output: true), ProductDefaultPurchasePurposeV1.DecideOnOrder, center)));
    }

    [Fact]
    public void Approved_roles_are_written_manual_with_one_version_and_a_derived_role_is_never_changed_by_hand()
    {
        var row = ProductRow.FromRecord(new ProductStoredRecord(Guid.NewGuid(), "SENTETIK-1", "SENTETIK", Guid.NewGuid(), null, null,
            new(true, (int)ProductRoleProvenance.Derived), new(null, (int)ProductRoleProvenance.NotEvaluated),
            new(null, (int)ProductRoleProvenance.NotEvaluated), new(null, (int)ProductRoleProvenance.NotEvaluated),
            (int)ProductLifecycle.Active, 4, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "{}"));
        Assert.True(row.ApplyPurposeRoles(true, true, false, false, DateTimeOffset.UnixEpoch.AddDays(1)));
        Assert.Equal((5L, true, (int)ProductRoleProvenance.Manual), (row.Version, row.SellableValue == true, row.SellableProvenance));
        Assert.Equal((int)ProductRoleProvenance.Derived, row.PurchasableProvenance);
        Assert.False(row.ApplyPurposeRoles(true, true, false, false, DateTimeOffset.UnixEpoch.AddDays(2)));
        Assert.Equal(5L, row.Version);
        Assert.Throws<InvalidOperationException>(() => row.ApplyPurposeRoles(false, true, false, false, DateTimeOffset.UnixEpoch.AddDays(3)));
    }

    [Fact]
    public void The_global_append_only_model_keeps_history_rows_and_database_checks()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(ProductPurposeProfileRow))!;
        Assert.Equal(("product", "PurposeProfiles"), (row.GetSchema(), row.GetTableName()));
        Assert.Equal(new[] { "ProductId", "Version" }, row.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Empty(row.GetDeclaredQueryFilters());
        Assert.DoesNotContain(row.GetProperties(), x => x.Name is "Purchasable" or "Sellable" or "ProductionInput" or "ProductionOutput");
        Assert.Contains(row.GetCheckConstraints(), x => x.Name == "CK_PurposeProfiles_PurchasePurpose");
        var center = model.FindEntityType(typeof(ProductPurposeWorkCenterRow))!;
        Assert.Equal(new[] { "ProductId", "Version", "CompanyId", "WorkCenterId" },
            center.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Equal(DeleteBehavior.Restrict, Assert.Single(center.GetForeignKeys()).DeleteBehavior);
    }

    [Fact]
    public void A_proposal_is_decided_by_another_person_and_only_one_waits_per_card()
    {
        using var db = Context();
        var proposal = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProductPurposeProposalRow))!;
        var decision = Assert.Single(proposal.GetCheckConstraints(), x => x.Name == "CK_PurposeProposals_Decision").Sql!;
        Assert.Contains("[DecidedBy] <> [ProposedBy]", decision, StringComparison.Ordinal);
        var pending = Assert.Single(proposal.GetIndexes(), x => x.GetDatabaseName() == "UX_PurposeProposals_OnePending");
        Assert.True(pending.IsUnique);
        Assert.Equal("[Status] = 1", pending.GetFilter());
        var profile = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ProductPurposeProfileRow))!;
        Assert.True(Assert.Single(profile.GetIndexes(), x => x.Properties.Single().Name == "ProposalId").IsUnique);
    }

    [Theory]
    [InlineData(EntityState.Added)] [InlineData(EntityState.Modified)] [InlineData(EntityState.Deleted)]
    public void Public_Product_writes_cannot_insert_or_mutate_purpose_history(EntityState state)
    {
        using var db = Context();
        var row = new ProductPurposeProfileRow { ProductId = Guid.NewGuid(), Version = 1, RecordedProductVersion = 1,
            ProposalId = Guid.NewGuid(), CustomerGoodsProcessing = true, DefaultPurchasePurpose = 3, OriginCompanyId = Company, ActorId = Guid.NewGuid(),
            AuthorityRevision = "r", Reason = "neden", CorrelationId = "c", RecordedAtUtc = DateTimeOffset.UnixEpoch };
        db.Attach(row); db.Entry(row).State = state;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void The_migration_only_adds_two_tables_and_refuses_a_lossy_Down_first()
    {
        using var db = Context();
        Assert.False(db.Database.HasPendingModelChanges());
        var migration = new AddProductPurposeProfiles();
        Assert.Equal(new[] { "PurposeProposals", "PurposeProposalWorkCenters", "PurposeProfiles", "PurposeWorkCenters" },
            migration.UpOperations.OfType<CreateTableOperation>().Select(x => x.Name));
        Assert.DoesNotContain(migration.UpOperations, x => x is AlterColumnOperation or AddColumnOperation or SqlOperation);
        Assert.Contains("THROW 52749", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
    }

    private static ProductPurposeProfileV1 Profile(ProductPurposeRolesV1 roles,
        ProductDefaultPurchasePurposeV1 purpose, params ProductPurposeWorkCenterV1[] centers) => new(roles, false, false, purpose, centers);

    private static ProductDbContext Context() => new(new DbContextOptionsBuilder<ProductDbContext>()
        .UseSqlServer("Server=localhost;Database=GoymenERP_ModelOnly;Integrated Security=true;TrustServerCertificate=true").Options);

    [Fact]
    public void The_line_class_comes_from_the_card_and_waits_when_the_card_cannot_decide()
    {
        ProductPurchaseClassV1[] both = [ProductPurchaseClassV1.Production, ProductPurchaseClassV1.Trade];
        Assert.Equal(ProductPurchaseClassV1.Production, ProductPurchaseClassesV1.Default([ProductPurchaseClassV1.Production], null));
        Assert.Equal(ProductPurchaseClassV1.Trade, ProductPurchaseClassesV1.Default([ProductPurchaseClassV1.Trade], ProductDefaultPurchasePurposeV1.DecideOnOrder));
        Assert.Equal(ProductPurchaseClassV1.Trade, ProductPurchaseClassesV1.Default(both, ProductDefaultPurchasePurposeV1.Trade));
        Assert.Equal(ProductPurchaseClassV1.Production, ProductPurchaseClassesV1.Default(both, ProductDefaultPurchasePurposeV1.Production));
        Assert.Null(ProductPurchaseClassesV1.Default(both, ProductDefaultPurchasePurposeV1.DecideOnOrder));
        Assert.Null(ProductPurchaseClassesV1.Default(both, null));
        Assert.Null(ProductPurchaseClassesV1.Default([], ProductDefaultPurchasePurposeV1.Trade));
    }
}

using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Product.UnitTests;

public sealed class ProductPurposeMappingRulesTests
{
    [Fact]
    public void A_card_without_a_default_purpose_or_work_centers_lists_both_gaps_in_a_stable_order()
    {
        Assert.Equal(new[] { "defaultPurchasePurpose", "workCenters" }, ProductPurposeMappingRulesV1.Missing(null, 0));
        Assert.Equal(new[] { "workCenters" }, ProductPurposeMappingRulesV1.Missing(ProductDefaultPurchasePurposeV1.DecideOnOrder, 0));
        Assert.Equal(new[] { "defaultPurchasePurpose" }, ProductPurposeMappingRulesV1.Missing(null, 2));
        Assert.Empty(ProductPurposeMappingRulesV1.Missing(ProductDefaultPurchasePurposeV1.Production, 1));
    }

    [Fact]
    public void A_negative_work_center_count_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProductPurposeMappingRulesV1.Missing(null, -1));
    }
}

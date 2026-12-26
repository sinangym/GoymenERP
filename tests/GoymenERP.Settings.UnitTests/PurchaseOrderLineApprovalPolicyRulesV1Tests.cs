using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Settings.UnitTests;

/// <summary>AG-031: what a line approval policy may contain. Every amount, name and person is SENTETIK.</summary>
public sealed class PurchaseOrderLineApprovalPolicyRulesV1Tests
{
    private static readonly Guid Second = Guid.NewGuid();
    private static SettingsPurchaseApprovalDepartmentV1 Department(string name, bool responsible = true, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, responsible ? Guid.NewGuid() : null);

    [Theory]
    [InlineData(null, null)]
    [InlineData("0", "0")]
    [InlineData("1000.50", "1000.5")]
    [InlineData("9999999999999999.99", "9999999999999999.99")]
    public void A_limit_keeps_its_exact_value_and_a_missing_one_stays_missing(string? text, string? canonical)
    {
        Assert.True(PurchaseOrderLineApprovalPolicyRulesV1.TryLimit(text, out var limit));
        Assert.Equal(canonical, PurchaseOrderLineApprovalPolicyRulesV1.Text(limit));
    }

    [Theory]
    [InlineData("")] [InlineData("-1")] [InlineData("1,5")] [InlineData("1.001")] [InlineData("10000000000000000")] [InlineData("sınırsız")]
    public void An_unusable_limit_is_refused(string text) => Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.TryLimit(text, out _));

    [Fact]
    public void The_rule_is_complete_only_when_nobody_would_have_to_guess()
    {
        SettingsPurchaseApprovalDepartmentV1[] departments = [Department("Üretim"), Department("Depo")];
        Assert.True(PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(0m, 10m, Second, departments));

        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(null, 10m, Second, departments));
        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(0m, null, Second, departments));
        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(0m, 10m, null, departments));
        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(0m, 10m, Second, []));
        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.IsComplete(0m, 10m, Second, [.. departments, Department("Bakım", responsible: false)]));
    }

    [Fact]
    public void Each_department_has_its_own_identity_and_name()
    {
        var id = Guid.NewGuid();
        Assert.True(PurchaseOrderLineApprovalPolicyRulesV1.AreDepartments([Department("Üretim"), Department("Bakım", responsible: false)]));

        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.AreDepartments([Department("Üretim", id: id), Department("Depo", id: id)]));
        Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.AreDepartments([Department("İdari"), Department("idari")]));
        foreach (var department in new[] { Department(" "), Department(" Depo"), Department(new string('a', 101)), Department("Depo", id: Guid.Empty),
                     Department("Depo") with { ResponsibleUserId = Guid.Empty } })
            Assert.False(PurchaseOrderLineApprovalPolicyRulesV1.AreDepartments([department]));
    }
}

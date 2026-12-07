using GoymenERP.Modules.Counterparty.Domain.Accounts;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>
/// KIM-D103/KIM-D104 (Sinan, 2026-12-04): Tolling needs Customer and/or Supplier beside it; no role at all stays valid.
/// KIM-D114 (Sinan, 2026-12-05): the Service role is gone; Tolling is the only trade-kind role.
/// </summary>
public sealed class PartyRoleRulesTests
{
    [Fact]
    public void Only_tolling_without_customer_or_supplier_lacks_a_direction()
    {
        var lacking = Enumerable.Range(0, 8)
            .Where(value => PartyRoleRules.LacksDirection((PartyRole)value))
            .ToArray();

        Assert.Equal([4], lacking);
        Assert.Equal(PartyRole.Tolling, PartyRoleRules.TradeKindRoles);
        Assert.Equal(PartyRole.Customer | PartyRole.Supplier, PartyRoleRules.DirectionRoles);
    }

    [Fact]
    public void An_edited_role_set_needs_a_direction_role_and_an_account_stored_before_the_rule_keeps_its_roles()
    {
        // An account stored before KIM-D104 may carry Tolling alone; it is not changed on its own.
        var legacy = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), PartyRole.Tolling);
        Assert.Equal(PartyRole.Tolling, legacy.Roles);
        Assert.False(legacy.AddRoles(PartyRole.Tolling));
        Assert.Equal(1L, legacy.Version);

        // Editing it applies the rule: the former Service flag is refused as unknown, a direction role is accepted.
        Assert.Throws<ArgumentOutOfRangeException>(() => legacy.AddRoles((PartyRole)8));
        Assert.Equal(PartyRole.Tolling, legacy.Roles);
        Assert.Equal(1L, legacy.Version);
        Assert.True(legacy.AddRoles(PartyRole.Supplier));
        Assert.Equal(PartyRole.Tolling | PartyRole.Supplier, legacy.Roles);
        Assert.Equal(2L, legacy.Version);

        var account = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), PartyRole.Customer);
        Assert.Throws<ArgumentException>(() => account.SetRoles(PartyRole.Tolling));
        Assert.Equal(PartyRole.Customer, account.Roles);
        Assert.Equal(1L, account.Version);

        account.SetRoles(PartyRole.Customer | PartyRole.Tolling);
        Assert.Equal(PartyRole.Customer | PartyRole.Tolling, account.Roles);
        account.SetRoles(PartyRole.None);
        Assert.Equal(PartyRole.None, account.Roles);
    }
}

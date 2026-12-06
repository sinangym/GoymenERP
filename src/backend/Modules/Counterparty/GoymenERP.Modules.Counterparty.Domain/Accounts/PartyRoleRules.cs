namespace GoymenERP.Modules.Counterparty.Domain.Accounts;

/// <summary>
/// KIM-D103/KIM-D104 (Sinan, 2026-12-04): Tolling says what the trade is, not who invoices whom. The invoice direction
/// (Mikro 120 sales code or 320 purchase code) comes from Customer and Supplier, so a role set that carries Tolling also
/// carries Customer and/or Supplier. No role at all stays valid (10 September decision). KIM-D114 (Sinan, 2026-12-05)
/// removed the Service role: a service bought makes the party a Supplier, a service sold makes it a Customer.
/// </summary>
public static class PartyRoleRules
{
    /// <summary>The roles that give the invoice direction.</summary>
    public const PartyRole DirectionRoles = PartyRole.Customer | PartyRole.Supplier;

    /// <summary>The roles that name the kind of trade and need a direction role beside them.</summary>
    public const PartyRole TradeKindRoles = PartyRole.Tolling;

    /// <summary>True when the set carries Tolling but neither Customer nor Supplier.</summary>
    public static bool LacksDirection(PartyRole roles) =>
        (roles & TradeKindRoles) != PartyRole.None && (roles & DirectionRoles) == PartyRole.None;
}

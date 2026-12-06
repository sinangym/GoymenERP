namespace GoymenERP.Modules.Counterparty.Domain.Accounts;

/// <summary>
/// KIM-D103/KIM-D104 (Sinan, 2026-12-04): Tolling and Service say what the trade is, not who invoices whom. The invoice
/// direction (Mikro 120 sales code or 320 purchase code) comes from Customer and Supplier, so a role set that carries
/// Tolling or Service also carries Customer and/or Supplier. No role at all stays valid (10 September decision).
/// </summary>
public static class PartyRoleRules
{
    /// <summary>The roles that give the invoice direction.</summary>
    public const PartyRole DirectionRoles = PartyRole.Customer | PartyRole.Supplier;

    /// <summary>The roles that name the kind of trade and need a direction role beside them.</summary>
    public const PartyRole TradeKindRoles = PartyRole.Tolling | PartyRole.Service;

    /// <summary>True when the set carries Tolling or Service but neither Customer nor Supplier.</summary>
    public static bool LacksDirection(PartyRole roles) =>
        (roles & TradeKindRoles) != PartyRole.None && (roles & DirectionRoles) == PartyRole.None;
}

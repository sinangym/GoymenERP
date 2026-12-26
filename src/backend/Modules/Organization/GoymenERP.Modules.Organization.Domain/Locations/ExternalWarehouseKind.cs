namespace GoymenERP.Modules.Organization.Domain.Locations;

/// <summary>What an external warehouse is for. A card without a kind is undecided; it is never read as <see cref="Storage"/>.</summary>
public enum ExternalWarehouseKind
{
    /// <summary>A subcontractor works on the goods there: they leave only on its approved and open subcontract order.</summary>
    Subcontractor = 1,

    /// <summary>Our own goods are only stored there; an ordinary transfer.</summary>
    Storage = 2,
}

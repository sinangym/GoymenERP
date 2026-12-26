using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// URT-D128: goods of one card at one location are averaged per accounting class. A label carries its class; goods whose class nobody chose
/// are averaged among themselves and stop nothing.
/// </summary>
internal static class InventoryCostClasses
{
    internal const int NotChosen = 0;
    internal const int Trade = 1;
    internal const int Production = 2;
    internal const int SemiFinished = 3;
    internal const int FinishedProduced = 4;
    internal const string Check = "[CostClass] BETWEEN 0 AND 4";

    /// <summary>The main account as people write it in the opening file.</summary>
    internal static int OfMainAccount(string account) => account switch
    {
        "150" => Production,
        "151" => SemiFinished,
        "152" => FinishedProduced,
        "153" => Trade,
        _ => NotChosen,
    };

    internal static int Of(string? accountClass) => accountClass switch
    {
        null or InventoryAccountClassV1.Unknown => NotChosen,
        InventoryAccountClassV1.Trade or InventoryAccountClassV1.FinishedPurchased => Trade,
        InventoryAccountClassV1.Production => Production,
        InventoryAccountClassV1.SemiFinished => SemiFinished,
        InventoryAccountClassV1.FinishedProduced => FinishedProduced,
        _ => throw new InvalidOperationException("inventory_cost_class_unknown"),
    };

    /// <summary>Null when nobody chose it.</summary>
    internal static string? NameOf(int costClass) => costClass switch
    {
        NotChosen => null,
        Trade => InventoryAccountClassV1.Trade,
        Production => InventoryAccountClassV1.Production,
        SemiFinished => InventoryAccountClassV1.SemiFinished,
        FinishedProduced => InventoryAccountClassV1.FinishedProduced,
        _ => throw new InvalidOperationException("inventory_cost_class_unknown"),
    };

    /// <summary>The classes of these labels; a label of this unit of work counts as it stands there.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, int>> ReadAsync(InventoryDbContext context, Guid companyId, IEnumerable<Guid> labelIds,
        CancellationToken token)
    {
        var wanted = labelIds.Distinct().ToArray();
        var classes = new Dictionary<Guid, int>();
        foreach (var batch in wanted.Chunk(1000))
            foreach (var row in await context.Labels.AsNoTracking().Where(row => batch.Contains(row.Id)).Select(row => new { row.Id, row.CostClass })
                         .ToListAsync(token))
                classes[row.Id] = row.CostClass;
        foreach (var row in context.Labels.Local.Where(row => row.CompanyId == companyId && wanted.Contains(row.Id))) classes[row.Id] = row.CostClass;
        return classes;
    }
}

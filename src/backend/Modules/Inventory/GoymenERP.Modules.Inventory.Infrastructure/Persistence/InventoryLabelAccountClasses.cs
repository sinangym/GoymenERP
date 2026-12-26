using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Reads a label's accounting class: from the final purchase invoices of bought goods, or as it was given to an output of ours.</summary>
internal static class InventoryLabelAccountClasses
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<string> OfAsync(InventoryDbContext context, Guid labelId, CancellationToken token)
    {
        // A class the goods are averaged in was chosen for them; it wins over what their invoice says (URT-D128).
        if (InventoryCostClasses.NameOf(await context.Labels.AsNoTracking().Where(row => row.Id == labelId).Select(row => row.CostClass)
                .SingleOrDefaultAsync(token)) is { } chosen) return chosen;
        return await OfOriginAsync(context, labelId, token);
    }

    /// <summary>The class of goods that left: what they were then. A purpose that was changed later is not theirs, a corrected class is.</summary>
    internal static async Task<string> OfExitAsync(InventoryDbContext context, Guid labelId, int recordedClass, DateTimeOffset recordedAtUtc, CancellationToken token) =>
        InventoryCostClasses.NameOf(await ExitCostClassAsync(context, labelId, recordedClass, recordedAtUtc, token)) ?? await OfOriginAsync(context, labelId, token);

    /// <summary>The class these goods are averaged in for good: the recorded one, or what a correction since made of it.</summary>
    internal static async Task<int> ExitCostClassAsync(InventoryDbContext context, Guid labelId, int recordedClass, DateTimeOffset recordedAtUtc, CancellationToken token)
        => (await ExitChangesAsync(context, labelId, recordedClass, recordedAtUtc, token)) is [.., { } last] ? last.ToClass : recordedClass;

    /// <summary>The last change that also holds for goods that had left; null when there is none.</summary>
    internal static async Task<InventoryAccountClassCorrectionV1?> ExitCorrectionAsync(InventoryDbContext context, Guid labelId, int recordedClass,
        DateTimeOffset recordedAtUtc, CancellationToken token) =>
        (await ExitChangesAsync(context, labelId, recordedClass, recordedAtUtc, token)) is [.., { } last]
            ? new(InventoryCostClasses.NameOf(last.FromClass) ?? InventoryAccountClassV1.Unknown, InventoryCostClasses.NameOf(last.ToClass)!, last.Id,
                last.RecordedAtUtc, last.RecordedBy, last.Reason, last.FromClass == InventoryCostClasses.NotChosen) : null;

    private static async Task<IReadOnlyList<StockCostClassChangeRow>> ExitChangesAsync(InventoryDbContext context, Guid labelId, int recordedClass,
        DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        var known = recordedClass;
        var changes = new List<StockCostClassChangeRow>();
        foreach (var change in await (from label in context.StockCostClassChangeLabels.AsNoTracking()
            join change in context.StockCostClassChanges.AsNoTracking() on label.ChangeId equals change.Id
            where label.LabelId == labelId && change.Kind != (int)StockCostClassChangeKind.PurposeChange && change.RecordedAtUtc >= recordedAtUtc
            orderby change.RecordedAtUtc
            select change).ToListAsync(token))
        {
            if (change.FromClass != known) continue;
            known = change.ToClass;
            changes.Add(change);
        }

        return changes;
    }

    /// <summary>What the invoice or the recorded output says, whatever average the goods are in.</summary>
    internal static async Task<string> OfOriginAsync(InventoryDbContext context, Guid labelId, CancellationToken token)
    {
        if (await RootsAsync(context, labelId, token) is not { } roots) return InventoryAccountClassV1.Unknown;
        // The filter of the effects leaves out cancelled invoices.
        var shares = await (from effect in context.PurchaseInvoiceReceiptCostEffects.AsNoTracking()
                            join line in context.MovementLines.AsNoTracking() on new { effect.MovementId, Line = effect.MovementLineNumber }
                                equals new { line.MovementId, Line = line.LineNumber }
                            where roots.Contains(line.LabelId)
                            select new { line.LabelId, effect.SourceEventId, effect.InvoiceLineId }).ToListAsync(token);
        var events = shares.Select(share => share.SourceEventId).Distinct().ToArray();
        var purposes = (await context.PurchaseInvoiceCostApplications.AsNoTracking().Where(row => events.Contains(row.SourceEventId))
                .Select(row => new { row.SourceEventId, row.SourceJson }).ToListAsync(token))
            .SelectMany(row => (JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostSourceV1>(row.SourceJson, Json)?.Lines ?? [])
                .Select(line => (Key: (row.SourceEventId, line.LineId), line.LinePurpose)))
            .ToDictionary(line => line.Key, line => line.LinePurpose);
        var given = await context.OutputAccountClasses.AsNoTracking().Where(row => roots.Contains(row.LabelId))
            .ToDictionaryAsync(row => row.LabelId, row => row.AccountClass, token);
        return InventoryAccountClassV1.Common(roots.Select(root => given.TryGetValue(root, out var output) ? output : InventoryAccountClassV1.Common(shares.Where(share => share.LabelId == root)
            .Select(share => InventoryAccountClassV1.OfPurpose(purposes.GetValueOrDefault((share.SourceEventId, share.InvoiceLineId)))))));
    }

    /// <summary>
    /// Follows splits and merges back to the labels the goods came in on; a production output is where new goods start, unless the caller
    /// asks for what they were made from. Null when the
    /// family is too large to follow.
    /// </summary>
    internal static async Task<IReadOnlyCollection<Guid>?> RootsAsync(InventoryDbContext context, Guid labelId, CancellationToken token,
        bool throughProduction = false)
    {
        var seen = new HashSet<Guid>();
        var roots = new HashSet<Guid>();
        var next = new HashSet<Guid> { labelId };
        while (next.Count > 0)
        {
            seen.UnionWith(next);
            if (seen.Count > InventoryCostLineageShares.MaximumTransformations) return null;
            var current = next.ToArray();
            var parents = await (from output in context.LabelTransformationOutputs.AsNoTracking()
                                 where current.Contains(output.LabelId)
                                 join transformation in context.LabelTransformations.AsNoTracking() on output.TransformationId equals transformation.Id
                                 where throughProduction || transformation.Kind != (int)InventoryLabelTransformationKind.Manufacturing
                                 join input in context.LabelTransformationInputs.AsNoTracking() on output.TransformationId equals input.TransformationId
                                 select new { Child = output.LabelId, Parent = input.LabelId }).ToListAsync(token);
            roots.UnionWith(current.Except(parents.Select(edge => edge.Child)));
            next = [.. parents.Select(edge => edge.Parent).Where(parent => !seen.Contains(parent))];
        }

        return roots;
    }

    /// <summary>The labels that were split or merged out of these, themselves included. Null when there are too many to follow.</summary>
    internal static async Task<IReadOnlyCollection<Guid>?> DescendantsAsync(InventoryDbContext context, IEnumerable<Guid> labelIds,
        CancellationToken token)
    {
        var seen = new HashSet<Guid>();
        var next = labelIds.ToHashSet();
        while (next.Count > 0)
        {
            seen.UnionWith(next);
            if (seen.Count > InventoryCostLineageShares.MaximumTransformations) return null;
            var current = next.ToArray();
            next = [.. (await (from input in context.LabelTransformationInputs.AsNoTracking()
                               where current.Contains(input.LabelId)
                               join transformation in context.LabelTransformations.AsNoTracking() on input.TransformationId equals transformation.Id
                               where transformation.Kind != (int)InventoryLabelTransformationKind.Manufacturing
                               join output in context.LabelTransformationOutputs.AsNoTracking() on input.TransformationId equals output.TransformationId
                               select output.LabelId).ToListAsync(token)).Where(child => !seen.Contains(child))];
        }

        return seen;
    }
}

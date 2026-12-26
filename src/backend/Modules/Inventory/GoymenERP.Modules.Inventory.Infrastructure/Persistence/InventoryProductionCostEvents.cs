using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Adds Accounting's 152 events to the owner's open save. They only repeat what the stock wrote; nothing is valued here.</summary>
internal static class InventoryProductionCostEvents
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>One production input or its return, with the cost its own movement got.</summary>
    internal static async Task AddMaterialAsync(InventoryDbContext context, StockMovement movement, InventoryCommandMetadata metadata,
        DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        var line = movement.Lines[0];
        var position = line.Position;
        var row = await context.MovementCostStamps.AsNoTracking().SingleOrDefaultAsync(stamp => stamp.MovementId == movement.Id
            && stamp.LineNumber == 1 && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira, token);
        var ours = position.Owner.Kind == StockPartyKind.Company && position.Owner.Id == movement.CompanyId;
        var stamp = InventoryMovementCostStampProjection.Read(row, line.Quantity.Value, SettingsCurrencyIdentitiesV1.TurkishLira);
        var amount = ours && stamp.Status == InventoryMovementCostStampStatusV1.Known
            ? InventoryExactCostRatioV1.Resolve(stamp.UnitCostPerKg, stamp.UnitCostRatio).Multiply(line.Quantity.Value) : null;
        var issue = movement.Kind == StockMovementKind.Issue;
        AddMaterial(context, new(movement.CompanyId, movement.Source.Id, movement.Id, 1,
            issue ? ProductionMaterialDirectionV1.Issue : ProductionMaterialDirectionV1.Return, issue ? null : row?.SourceIssueMovementId,
            position.LabelId, position.ProductId, position.LocationId, position.Owner.Kind.ToString(), position.Owner.Id, line.Quantity.ToString(),
            !ours ? ProductionMaterialTlStatusV1.NotOurs : amount is null ? ProductionMaterialTlStatusV1.Waiting : ProductionMaterialTlStatusV1.Known,
            amount is null ? null : InventoryExactCostRatioV1.From(amount), amount is null ? null : InventoryProductionCostTextV1.Rounded(amount),
            await InventoryLabelAccountClasses.OfAsync(context, position.LabelId, token), await OriginAsync(context, position.LabelId, token),
            movement.OccurredAtUtc, metadata.CorrelationId, metadata.ActorId), metadata, recordedAtUtc);
    }

    private static void AddMaterial(InventoryDbContext context, InventoryProductionMaterialRecordedV1 payload,
        InventoryCommandMetadata metadata, DateTimeOffset recordedAtUtc) =>
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = Guid.NewGuid(),
            CompanyId = payload.CompanyId,
            EventType = InventoryProductionCostOutboxV1.MaterialRecordedEventType,
            SchemaVersion = InventoryProductionCostOutboxV1.SchemaVersion,
            SourceOperation = InventoryProductionCostOutboxV1.MaterialSourceOperation,
            AggregateType = InventoryProductionCostOutboxV1.MaterialAggregateType,
            AggregateId = payload.MovementId,
            AggregateVersion = payload.Revision,
            Sequence = payload.Revision,
            PayloadJson = JsonSerializer.Serialize(payload, Json),
            OccurredAtUtc = payload.OccurredAtUtc,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = recordedAtUtc,
        });

    /// <summary>
    /// The goods got their class after some of them had gone into production: their events go out again, now with the class. Nothing else in
    /// them changes, and a class that was already sent is never replaced.
    /// </summary>
    internal static async Task ReviseMaterialClassAsync(InventoryDbContext context, IEnumerable<Guid> labelIds,
        InventoryCommandMetadata metadata, DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        var labels = await InventoryLabelAccountClasses.DescendantsAsync(context, labelIds, token)
            ?? throw new InvalidOperationException("inventory_label_account_class_unavailable");
        var movements = await context.MovementLines.AsNoTracking().Where(line => labels.Contains(line.LabelId)).Select(line => line.MovementId)
            .Distinct().ToListAsync(token);
        var classes = new Dictionary<Guid, string>();
        foreach (var payload in await LastMaterialAsync(context, movements, token))
        {
            if (payload.AccountClass != InventoryAccountClassV1.Unknown) continue;
            if (!classes.TryGetValue(payload.LabelId, out var known))
                classes[payload.LabelId] = known = await InventoryLabelAccountClasses.OfAsync(context, payload.LabelId, token);
            if (known == InventoryAccountClassV1.Unknown) continue;
            AddMaterial(context, payload with { Revision = payload.Revision + 1, AccountClass = known }, metadata, recordedAtUtc);
        }
    }

    /// <summary>The issue waited for the cost of its goods and has it now: it goes out again with it, and so does everything that came back of it.</summary>
    internal static async Task ReviseMaterialCostAsync(InventoryDbContext context, Guid issueMovementId, ExactCostRatio unit,
        InventoryCommandMetadata metadata, DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        var movements = await context.MovementCostStamps.AsNoTracking().Where(stamp => stamp.SourceIssueMovementId == issueMovementId
            && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).Select(stamp => stamp.MovementId).ToListAsync(token);
        foreach (var payload in await LastMaterialAsync(context, [issueMovementId, .. movements], token))
        {
            if (payload.TlStatus != ProductionMaterialTlStatusV1.Waiting) continue;
            var amount = unit.Multiply(decimal.Parse(payload.QuantityKg, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture));
            AddMaterial(context, payload with
            {
                Revision = payload.Revision + 1, TlStatus = ProductionMaterialTlStatusV1.Known, TlAmount = InventoryExactCostRatioV1.From(amount),
                TlAmountRounded = InventoryProductionCostTextV1.Rounded(amount),
            }, metadata, recordedAtUtc);
        }
    }

    /// <summary>The last event of each movement, this save's own included, so two changes in one save get two numbers.</summary>
    private static async Task<IReadOnlyList<InventoryProductionMaterialRecordedV1>> LastMaterialAsync(InventoryDbContext context,
        IReadOnlyCollection<Guid> movementIds, CancellationToken token)
    {
        const string material = InventoryProductionCostOutboxV1.MaterialRecordedEventType;
        var messages = await context.OutboxMessages.AsNoTracking().Where(message => message.EventType == material
            && movementIds.Contains(message.AggregateId)).ToListAsync(token);
        messages.AddRange(context.OutboxMessages.Local.Where(message => message.EventType == material && movementIds.Contains(message.AggregateId)
            && context.Entry(message).State == EntityState.Added));
        return [.. messages.GroupBy(message => message.AggregateId).OrderBy(group => group.Key).Select(group =>
            JsonSerializer.Deserialize<InventoryProductionMaterialRecordedV1>(group.MaxBy(message => message.AggregateVersion)!.PayloadJson, Json)
                ?? throw new InvalidOperationException("inventory_production_material_event_unreadable"))];
    }

    /// <summary>The closing got its cost: what went in, what came out of it and what the scrap took.</summary>
    internal static async Task AddOutputCostAsync(InventoryDbContext context, ICompanyContext company, InventoryManufacturingCostGenerationResultV1 result,
        long revision, InventoryManufacturingCostTotalsV1 totals, InventoryCommandMetadata metadata, DateTimeOffset occurredAtUtc,
        DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        var read = await new InventoryManufacturingCostReadPort(context, company).GetAsync(result.CompanyId, result.ManufacturingOrderId, token);
        if (read.Outcome != InventoryManufacturingCostReadOutcomeV1.Available)
            throw new InventoryManufacturingCostGenerationException(503, "inventory_manufacturing_cost_physical_source_unreadable");
        var labels = result.Outputs.Select(output => output.LabelId).ToArray();
        var products = await context.Labels.AsNoTracking().Where(label => labels.Contains(label.Id))
            .ToDictionaryAsync(label => label.Id, label => label.ProductId, token);
        var classes = await OutputClassesAsync(context, [.. result.Outputs.Select(output => output.OutputId)], token);
        var expenses = totals.SeparateScrapExpenses.ToDictionary(expense => expense.LabelId, expense => expense.TlAmount);
        var outputs = new List<InventoryProductionCostOutputV1>();
        var scrap = new List<InventoryProductionCostScrapV1>();
        foreach (var output in result.Outputs.Where(output => output.NetQuantityKg > 0m).OrderBy(output => output.OutputId))
        {
            var kilograms = Kilograms.Of(output.NetQuantityKg).ToString();
            if (classes.GetValueOrDefault(output.OutputId) == InventoryManufacturingOutputClassificationV2.Scrap)
                scrap.Add(new(output.OriginalTlAmount is null ? ProductionScrapCostKindV1.SeparateExpense : ProductionScrapCostKindV1.Stock,
                    output.ReceiptMovementId, output.LabelId, products[output.LabelId], kilograms,
                    InventoryProductionCostTextV1.Tl(output.OriginalTlAmount ?? expenses.GetValueOrDefault(output.LabelId))));
            else
                outputs.Add(new(output.OutputId, output.ReceiptMovementId, output.LabelId, products[output.LabelId], kilograms,
                    InventoryProductionCostTextV1.Tl(output.OriginalTlAmount ?? 0m), await InventoryLabelAccountClasses.OfAsync(context, output.LabelId, token)));
        }

        if (totals.ProcessLossKg > 0m)
            scrap.Add(new(ProductionScrapCostKindV1.LossOnly, null, null, null, Kilograms.Of(totals.ProcessLossKg).ToString(), null));
        var inputs = read.Issues.Select(issue => new InventoryProductionCostInputV1(issue.MovementId, ProductionMaterialDirectionV1.Issue, null,
                issue.ParentLabelId, Kilograms.Of(issue.QuantityKg).ToString()))
            .Concat(read.Returns.Select(entry => new InventoryProductionCostInputV1(entry.MovementId, ProductionMaterialDirectionV1.Return,
                entry.SourceIssueMovementId, entry.ParentLabelId, Kilograms.Of(entry.QuantityKg).ToString())))
            .OrderBy(input => input.Direction).ThenBy(input => input.MovementId).ToArray();
        AddOutputCost(context, new(result.CompanyId, result.ManufacturingOrderId, result.GenerationId, revision,
            ProductionOutputCostStateV1.Recognized,
            InventoryProductionCostOutboxV1.MaterialOnly,
            InventoryProductionCostTextV1.Tl(totals.InputTotalTl),
            inputs, outputs, scrap, InventoryProductionCostTextV1.Tl(result.Outputs.Sum(output => output.ConsumedTlDifference ?? 0m)), occurredAtUtc,
            metadata.CorrelationId, metadata.ActorId), metadata, recordedAtUtc);
    }

    /// <summary>The output got its class after its closing had gone out: the closing goes out again with it.</summary>
    internal static async Task ReviseOutputClassAsync(InventoryDbContext context, Guid orderId, Guid labelId, string accountClass,
        InventoryCommandMetadata metadata, DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        var generations = await context.ManufacturingCostGenerations.AsNoTracking().Where(row => row.ManufacturingOrderId == orderId)
            .OrderBy(row => row.Id).Select(row => row.Id).ToListAsync(token);
        foreach (var generation in generations)
        {
            if (await LastOutputCostAsync(context, generation, token) is not { State: ProductionOutputCostStateV1.Recognized } last
                || !last.Outputs.Any(output => output.LabelId == labelId && output.AccountClass == InventoryAccountClassV1.Unknown)) continue;
            AddOutputCost(context, last with
            {
                Revision = last.Revision + 1,
                Outputs = [.. last.Outputs.Select(output => output.LabelId == labelId ? output with { AccountClass = accountClass } : output)],
            }, metadata, recordedAtUtc);
        }
    }

    private static async Task<InventoryProductionOutputCostRecordedV1?> LastOutputCostAsync(InventoryDbContext context, Guid generationId,
        CancellationToken token)
    {
        var recorded = await context.OutboxMessages.AsNoTracking().Where(message => message.AggregateId == generationId
                && message.EventType == InventoryProductionCostOutboxV1.OutputCostRecordedEventType)
            .OrderByDescending(message => message.AggregateVersion).Select(message => message.PayloadJson).FirstOrDefaultAsync(token);
        return recorded is null ? null : JsonSerializer.Deserialize<InventoryProductionOutputCostRecordedV1>(recorded, Json)
            ?? throw new InventoryManufacturingCostGenerationException(503, "inventory_manufacturing_cost_unavailable");
    }

    /// <summary>The order was opened again. The same figures go out as reversed; a closing older than this event had none to take back.</summary>
    internal static async Task AddOutputCostReversalAsync(InventoryDbContext context, Guid generationId, long revision,
        InventoryCommandMetadata metadata, DateTimeOffset occurredAtUtc, DateTimeOffset recordedAtUtc, CancellationToken token)
    {
        if (await LastOutputCostAsync(context, generationId, token) is not { } payload) return;
        AddOutputCost(context, payload with
        {
            // A class that came later already used the next number.
            Revision = Math.Max(revision, payload.Revision + 1), State = ProductionOutputCostStateV1.Reversed, OccurredAtUtc = occurredAtUtc, CorrelationId = metadata.CorrelationId,
        }, metadata, recordedAtUtc);
    }

    private static void AddOutputCost(InventoryDbContext context, InventoryProductionOutputCostRecordedV1 payload,
        InventoryCommandMetadata metadata, DateTimeOffset recordedAtUtc) =>
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = Guid.NewGuid(),
            CompanyId = payload.CompanyId,
            EventType = InventoryProductionCostOutboxV1.OutputCostRecordedEventType,
            SchemaVersion = InventoryProductionCostOutboxV1.SchemaVersion,
            SourceOperation = InventoryProductionCostOutboxV1.OutputCostRecordedEventType,
            AggregateType = InventoryProductionCostOutboxV1.OutputCostAggregateType,
            AggregateId = payload.GenerationId,
            AggregateVersion = payload.Revision,
            Sequence = payload.Revision,
            PayloadJson = JsonSerializer.Serialize(payload, Json),
            OccurredAtUtc = payload.OccurredAtUtc,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = recordedAtUtc,
        });

    internal static async Task<Dictionary<Guid, string?>> OutputClassesAsync(InventoryDbContext context,
        Guid[] outputIds, CancellationToken token)
    {
        var commands = await context.Commands.AsNoTracking().Where(row => row.TargetId != null && outputIds.Contains(row.TargetId.Value)
                && (row.CommandName == InventoryManufacturingRealizationContractV1.OutputCommandName
                    || row.CommandName == InventoryManufacturingRealizationContractV2.OutputCommandName))
            .Select(row => new { row.TargetId, row.ResultJson }).ToListAsync(token);
        return commands.ToDictionary(row => row.TargetId!.Value,
            row => JsonSerializer.Deserialize<InventoryManufacturingOutputResultV1>(row.ResultJson, Json)?.OutputClass);
    }

    /// <summary>Follows splits and merges back to the labels the goods came in on. A production output is new goods of the period.</summary>
    internal static async Task<StockOriginV1> OriginAsync(InventoryDbContext context, Guid labelId, CancellationToken token)
    {
        if (await InventoryLabelAccountClasses.RootsAsync(context, labelId, token) is not { } roots) return StockOriginV1.Unknown;
        var counted = await context.OpeningCountLines.AsNoTracking().Where(line => roots.Contains(line.LabelId))
            .Select(line => line.LabelId).Distinct().CountAsync(token);
        var (opening, period) = (counted > 0, counted < roots.Count);
        return (opening, period) switch { (true, false) => StockOriginV1.Opening, (false, true) => StockOriginV1.Period, _ => StockOriginV1.Unknown };
    }
}

using System.Globalization;
using System.Numerics;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

// Consumer-owned projection of Inventory's two production cost events. Kilos and money stay the texts Inventory wrote.
public sealed record ProductionCostRatioV1(string Numerator, string Denominator);

/// <summary>Steel issued to an order or returned from it. A later revision of the same movement replaces the earlier one.</summary>
public sealed record ProductionMaterialRecordedV1(Guid CompanyId, Guid OrderId, Guid MovementId, long Revision, string Direction, Guid? SourceMovementId,
    Guid LabelId, Guid ProductId, Guid LocationId, string OwnerKind, Guid OwnerId, string QuantityKg, string TlStatus, ProductionCostRatioV1? TlAmount,
    string? TlAmountRounded, string AccountClass, string Origin, DateTimeOffset OccurredAtUtc, string CorrelationId)
{
    /// <summary>The working day of the movement when it differs from the day it was recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? BusinessDate { get; init; }
}

public sealed record ProductionCostInputV1(Guid MovementId, string QuantityKg);

public sealed record ProductionCostOutputV1(Guid OutputId, Guid MovementId, Guid LabelId, Guid ProductId, string AccountClass, string QuantityKg, string TlAmount);

public sealed record ProductionCostScrapV1(string Kind, Guid? MovementId, Guid? LabelId, Guid? ProductId, string? AccountClass, string QuantityKg, string? TlAmount);

/// <summary>The cost of one order close: material only. A reversal carries the same figures and takes them back.</summary>
public sealed record ProductionOutputCostRecordedV1(Guid CompanyId, Guid OrderId, Guid GenerationId, long Revision, string State, string CostScope,
    string InputTotalTl, IReadOnlyList<ProductionCostInputV1> Inputs, IReadOnlyList<ProductionCostOutputV1> Outputs, IReadOnlyList<ProductionCostScrapV1> Scrap,
    DateTimeOffset OccurredAtUtc, string CorrelationId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? BusinessDate { get; init; }
}

public static class AccountingProductionCostInboxV1
{
    public const string SourceName = "inventory.outbox.v1";
    public const string MaterialEventType = "inventory.production-material.recorded.v1";
    public const string OutputEventType = "inventory.production-output-cost.recorded.v1";
    public const string ConsumerName = "accounting.production-cost";
    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
        [new(SourceName, MaterialEventType, 1), new(SourceName, OutputEventType, 1)];
}

/// <summary>One order. Amounts are TL texts; <c>CustomerKg</c> is steel that is not ours and has no value here.</summary>
public sealed record AccountingProductionCostOrderV1(Guid OrderId, DateOnly LastDay, string IssuedKg, string CustomerKg, string Material, string Closed,
    string LeftInProgress, string RoundingDifference, IReadOnlyList<string> Reasons);

/// <summary>
/// What is still in production, material only. <c>SemiFinished</c> was closed by its order and stays in the same account until another order
/// uses it. With <c>HasUnknownCost</c> the totals miss steel whose cost is not known yet; that steel is never counted as zero silently.
/// </summary>
public sealed record AccountingProductionCostOverviewV1(Guid CompanyId, string WorkInProgress, string LeftInOrders, string SemiFinished, bool HasUnknownCost,
    IReadOnlyList<AccountingProductionCostOrderV1> Orders, bool HasMoreOrders);

public interface IAccountingProductionCostStoreV1
{
    Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default);
    Task<AccountingProductionCostOverviewV1> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reads the production cost facts. It makes no voucher and changes nothing.</summary>
public sealed class AccountingProductionCostServiceV1(IAccountingProductionCostStoreV1 store, IErpAuthorityRevalidationService authority,
    ICompanyContext company, ICurrentUser user)
{
    public async Task<AccountingApiResult<AccountingProductionCostOverviewV1>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        var actor = user.UserId;
        if (!await Allowed()) return new(AccountingApiStatus.Denied, null, false, null);
        var view = await store.ReadAsync(cancellationToken);
        if (!await Allowed() || view.CompanyId != companyId) return new(AccountingApiStatus.Denied, null, false, null);
        return new(AccountingApiStatus.Ok, view, false, null);

        bool Current() => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId
            && user.IsAuthenticated && actor is not null && user.UserId == actor && user.CanAccessCompany(companyId);
        async Task<bool> Allowed()
        {
            if (!Current()) return false;
            var result = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AccountingJournalsRead, companyId, cancellationToken);
            return Current() && result.IsGranted && result.IsCompanyWide;
        }
    }
}

public static class AccountingProductionCostRulesV1
{
    public const int MaxOrders = 200;

    /// <summary>The overview of every stored fact. Finished orders with nothing left and nothing waiting come last; the totals always cover every order.</summary>
    public static AccountingProductionCostOverviewV1 Overview(Guid companyId, IEnumerable<string> materials, IEnumerable<string> closes)
    {
        var ledger = ProductionCostLedgerV1.From(materials.Select(json => AccountingProductionCostInboxConsumerV1.Material(json)!),
            closes.Select(json => AccountingProductionCostInboxConsumerV1.Output(json)!));
        var orders = ledger.Orders.OrderByDescending(order => order.Reasons.Count > 0 || order.Left != 0m).ThenByDescending(order => order.LastDay).ThenBy(order => order.OrderId)
            .Take(MaxOrders + 1).Select(order => new AccountingProductionCostOrderV1(order.OrderId, order.LastDay, Kg(order.IssuedKg), Kg(order.CustomerKg), Tl(order.Material),
                Tl(order.Closed), Tl(order.Left), Tl(order.Rounding), [.. order.Reasons.Order(StringComparer.Ordinal)])).ToArray();
        return new(companyId, Tl(ledger.LeftInOrders + ledger.SemiFinished), Tl(ledger.LeftInOrders), Tl(ledger.SemiFinished),
            ledger.Pending.Any(item => item.Reason is AccountingManufacturingCostFlowV1.CostPending or ProductionCostLedgerV1.CostWithdrawn), orders.Take(MaxOrders).ToArray(), orders.Length > MaxOrders);
    }

    /// <summary>What was in production at the end of a day: the movements and closes of that day and before, by their latest revision.</summary>
    public static (decimal InProduction, int UnknownCosts, int WaitingOrders) LedgerAt(IEnumerable<string> materials, IEnumerable<string> closes, DateOnly end)
    {
        var ledger = ProductionCostLedgerV1.From(
            materials.Select(json => AccountingProductionCostInboxConsumerV1.Material(json)!).Where(item => ProductionCostLedgerV1.Day(item.BusinessDate, item.OccurredAtUtc) <= end),
            closes.Select(json => AccountingProductionCostInboxConsumerV1.Output(json)!).Where(item => ProductionCostLedgerV1.Day(item.BusinessDate, item.OccurredAtUtc) <= end));
        return (ledger.LeftInOrders + ledger.SemiFinished,
            ledger.Pending.Where(item => item.Reason is AccountingManufacturingCostFlowV1.CostPending or ProductionCostLedgerV1.CostWithdrawn).Select(item => item.MovementId).Distinct().Count(),
            ledger.Orders.Count(order => order.Reasons.Count > 0));
    }

    /// <summary>A later revision fills in only the TL side and a class that was unknown.</summary>
    public static bool SamePhysicalMovement(string storedJson, ProductionMaterialRecordedV1 after)
    {
        ArgumentNullException.ThrowIfNull(after);
        var before = AccountingProductionCostInboxConsumerV1.Material(storedJson)!;
        return before.Direction == after.Direction && before.SourceMovementId == after.SourceMovementId && before.LabelId == after.LabelId && before.ProductId == after.ProductId
            && before.OwnerKind == after.OwnerKind && before.OwnerId == after.OwnerId
            && ProductionCostLedgerV1.Number(before.QuantityKg) == ProductionCostLedgerV1.Number(after.QuantityKg)
            && (before.AccountClass == after.AccountClass || before.AccountClass == "Unknown" || after.AccountClass == "Unknown");
    }

    private static string Tl(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Kg(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>What the current facts of every order add up to, with the voucher lines they would give by role.</summary>
internal sealed record ProductionCostLedgerV1(IReadOnlyList<ProductionCostLedgerOrderV1> Orders, IReadOnlyList<ManufacturingCostEntryV1> Entries,
    IReadOnlyList<ManufacturingCostPendingV1> Pending, decimal SemiFinished)
{
    internal const string InputMissing = "manufacturing_input_missing";
    internal const string InputDifference = "manufacturing_input_difference";
    internal const string ScrapAccountPending = "manufacturing_scrap_account_pending";
    internal const string LeftUnexplained = "manufacturing_left_unexplained";
    /// <summary>A cost or a class that was known and that a later revision took back. It waits under its own name, never as if it had not been known.</summary>
    internal const string CostWithdrawn = "manufacturing_cost_withdrawn";
    internal const string ClassWithdrawn = "manufacturing_stock_class_withdrawn";

    internal decimal LeftInOrders => Orders.Sum(order => order.Left);

    /// <summary>
    /// Only the highest revision of a movement or a close counts. A line whose cost, class or scrap account is not known names its reason and
    /// gives no entry; the kilos and the known TL stay visible. No account number, cost or class is chosen here.
    /// </summary>
    internal static ProductionCostLedgerV1 From(IEnumerable<ProductionMaterialRecordedV1> materials, IEnumerable<ProductionOutputCostRecordedV1> closes)
    {
        var revisions = materials.GroupBy(item => item.MovementId).ToDictionary(group => group.Key, group => group.ToArray());
        var moved = revisions.ToDictionary(group => group.Key, group => group.Value.MaxBy(item => item.Revision)!);
        var costWithdrawn = moved.Values.Where(item => item.TlStatus != "Known" && revisions[item.MovementId].Any(older => older.TlStatus == "Known"))
            .Select(item => item.MovementId).ToHashSet();
        var classWithdrawn = moved.Values.Where(item => item.AccountClass == "Unknown" && revisions[item.MovementId].Any(older => older.AccountClass != "Unknown"))
            .Select(item => item.MovementId).ToHashSet();
        var closed = closes.GroupBy(item => item.GenerationId).Select(group => group.MaxBy(item => item.Revision)!).Where(item => item.State == "Recognized").ToArray();
        var entries = new List<ManufacturingCostEntryV1>();
        var pending = new List<ManufacturingCostPendingV1>();
        var orders = new Dictionary<Guid, ProductionCostLedgerOrderV1>();
        var held = new HashSet<Guid>();
        var semiFinished = 0m;

        ProductionCostLedgerOrderV1 OrderOf(Guid id, DateOnly day)
        {
            if (!orders.TryGetValue(id, out var order)) orders[id] = order = new(id);
            if (day > order.LastDay) order.LastDay = day;
            return order;
        }

        void Hold(Guid source, ProductionCostLedgerOrderV1 order, string reason)
        {
            held.Add(source);
            pending.Add(new(source, order.OrderId, reason));
            if (!order.Reasons.Contains(reason)) order.Reasons.Add(reason);
        }

        foreach (var item in moved.Values.OrderBy(item => Day(item.BusinessDate, item.OccurredAtUtc)).ThenBy(item => item.MovementId))
        {
            var day = Day(item.BusinessDate, item.OccurredAtUtc);
            var order = OrderOf(item.OrderId, day);
            var sign = item.Direction == "Return" ? -1 : 1;
            var kg = sign * Number(item.QuantityKg);
            if (item.OwnerKind == "Counterparty")
            {
                order.CustomerKg += kg;
                continue;
            }

            order.IssuedKg += kg;
            var amount = item.TlStatus == "Known" ? Kurus(item.TlAmount!) : (decimal?)null;
            // A return goes back to the class its own issue came from.
            var issue = item.Direction == "Return" ? item.SourceMovementId is { } id ? moved.GetValueOrDefault(id) : null : item;
            if (amount is { } known)
            {
                order.Material += sign * known;
                if ((issue ?? item).AccountClass == "SemiFinished") semiFinished -= sign * known;
            }

            if (issue is null || issue.OrderId != item.OrderId || issue.Direction != "Issue")
            {
                Hold(item.MovementId, order, AccountingManufacturingCostFlowV1.OriginalMissing);
                continue;
            }

            if (amount is null) Hold(item.MovementId, order, costWithdrawn.Contains(item.MovementId) ? CostWithdrawn : AccountingManufacturingCostFlowV1.CostPending);
            if (issue.AccountClass is "Trade" or "FinishedPurchased") Hold(item.MovementId, order, AccountingManufacturingCostFlowV1.TransferNeeded);
            else if (issue.AccountClass is not ("Production" or "SemiFinished")) Hold(item.MovementId, order, classWithdrawn.Contains(issue.MovementId) ? ClassWithdrawn : AccountingManufacturingCostFlowV1.ClassUnknown);
            if (held.Contains(item.MovementId) || issue.AccountClass == "SemiFinished") continue;
            Post(item.MovementId, day, ManufacturingCostRoleV1.MaterialExpense, ManufacturingCostRoleV1.ProductionStock, sign * amount!.Value, item.OrderId);
            Post(item.MovementId, day, ManufacturingCostRoleV1.WorkInProgress, ManufacturingCostRoleV1.MaterialAbsorbed, sign * amount.Value, item.OrderId);
        }

        foreach (var close in closed.OrderBy(item => Day(item.BusinessDate, item.OccurredAtUtc)).ThenBy(item => item.GenerationId))
        {
            var day = Day(close.BusinessDate, close.OccurredAtUtc);
            var order = OrderOf(close.OrderId, day);
            var total = Number(close.InputTotalTl);
            order.Closed += total;
            semiFinished += close.Outputs.Where(output => output.AccountClass == "SemiFinished").Sum(output => Number(output.TlAmount));

            var inputs = close.Inputs.Select(input => moved.GetValueOrDefault(input.MovementId) is { } item && item.OrderId == close.OrderId
                && Number(item.QuantityKg) == Number(input.QuantityKg) ? item : null).ToArray();
            if (inputs.Any(item => item is null)) Hold(close.GenerationId, order, InputMissing);
            else if (inputs.All(item => item!.TlStatus != "Waiting"))
            {
                var difference = inputs.Where(item => item!.TlStatus == "Known").Sum(item => (item!.Direction == "Return" ? -1 : 1) * Kurus(item.TlAmount!)) - total;
                // Every line was rounded to the kuruş once, so roundings explain at most half a kuruş a line; anything more is another amount.
                if (Math.Abs(difference) <= 0.005m * (close.Inputs.Count + close.Outputs.Count + close.Scrap.Count)) order.Rounding += difference;
                else Hold(close.GenerationId, order, InputDifference);
            }

            if (inputs.Any(item => item is not null && held.Contains(item.MovementId)))
                Hold(close.GenerationId, order, AccountingManufacturingCostFlowV1.MaterialCostPending);
            if (close.Outputs.Any(output => output.AccountClass is not ("FinishedProduced" or "SemiFinished")))
                Hold(close.GenerationId, order, AccountingManufacturingCostFlowV1.ClassUnknown);
            if (close.Scrap.Any(scrap => scrap.Kind != "LossOnly" && Number(scrap.TlAmount!) != 0m)) Hold(close.GenerationId, order, ScrapAccountPending);
            if (held.Contains(close.GenerationId)) continue;
            Post(close.GenerationId, day, ManufacturingCostRoleV1.FinishedGoods, ManufacturingCostRoleV1.WorkInProgress,
                close.Outputs.Where(output => output.AccountClass == "FinishedProduced").Sum(output => Number(output.TlAmount)), close.OrderId);
        }

        foreach (var order in orders.Values)
            if (order.Left < 0m) order.Reasons.Add(LeftUnexplained);
        return new([.. orders.Values], entries, pending, semiFinished);

        void Post(Guid source, DateOnly day, ManufacturingCostRoleV1 debit, ManufacturingCostRoleV1 credit, decimal amount, Guid order)
        {
            if (amount > 0m) entries.Add(new(source, day, debit, credit, amount, order));
            else if (amount < 0m) entries.Add(new(source, day, credit, debit, -amount, order));
        }
    }

    internal static decimal Number(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    /// <summary>The exact amount in kuruş, half away from zero.</summary>
    internal static decimal Kurus(ProductionCostRatioV1 value)
    {
        var (numerator, denominator) = (BigInteger.Parse(value.Numerator, CultureInfo.InvariantCulture), BigInteger.Parse(value.Denominator, CultureInfo.InvariantCulture));
        return (decimal)((numerator * 200 + denominator) / (denominator * 2)) / 100m;
    }

    internal static DateOnly Day(DateOnly? businessDate, DateTimeOffset occurred) =>
        businessDate ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(occurred, Istanbul).DateTime);

    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
}

internal sealed class ProductionCostLedgerOrderV1(Guid orderId)
{
    internal Guid OrderId { get; } = orderId;
    internal DateOnly LastDay { get; set; }
    internal decimal IssuedKg { get; set; }
    internal decimal CustomerKg { get; set; }
    internal decimal Material { get; set; }
    internal decimal Closed { get; set; }

    /// <summary>The kuruş roundings of the inputs less the total Inventory gave out. Shown apart, never moved to a product.</summary>
    internal decimal Rounding { get; set; }
    internal List<string> Reasons { get; } = [];
    internal decimal Left => Material - Closed;
}

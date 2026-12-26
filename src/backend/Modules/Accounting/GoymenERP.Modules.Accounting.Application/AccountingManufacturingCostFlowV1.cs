namespace GoymenERP.Modules.Accounting.Application;

/// <summary>What a kilo of stock is held for (FNS-D278). Finished is our own production only (152, sold to 620). A ready-made profile that was
/// bought is trade goods like any other (153, sold to 621), also when the same product is made here.</summary>
internal enum ManufacturingStockClassV1 { Unknown = 0, Trade = 1, Production = 2, Finished = 3 }

/// <summary>
/// The roles of the 7/A flow. The usual numbers are 150, 153, 152, 710, 711, 721, 731, 151, 620 and 621, but no number is used in code:
/// a role gets its account from the approved mapping only.
/// </summary>
internal enum ManufacturingCostRoleV1
{
    ProductionStock = 1, TradeStock, FinishedGoods, MaterialExpense, MaterialAbsorbed, LabourAbsorbed, OverheadAbsorbed, WorkInProgress,
    CostOfFinishedSales, CostOfTradeSales,
}

internal enum ManufacturingCostMovementKindV1
{
    /// <summary>Stock that enters a class from an opening or a purchase. Its own voucher is not part of this flow.</summary>
    Entry = 1,
    TradeToProduction,
    Issue,
    Output,
    Sale,

    /// <summary>A part or the whole of one sale comes back; it names that sale and takes its class, so only that side changes.</summary>
    SaleReturn,

    /// <summary>
    /// Steel was transferred before its invoice; the invoice changes its cost. The kilos moved already, so only signed TL follows them.
    /// A part that was issued in between comes back as that issue's own new cost and is not in this amount.
    /// </summary>
    TransferCostDifference,

    // Physical or planning facts that change no account: a reservation is no issue, a slit coil is the same steel,
    // and own goods worked on elsewhere stay own goods with their cost.
    Reservation,
    Slitting,
    OutsideProcessing,
    Reversal,
}

/// <summary>One recorded movement. The kilos and the TL amount are Inventory's; a null amount is an unknown cost, never zero.</summary>
internal sealed record ManufacturingCostMovementV1(Guid Id, ManufacturingCostMovementKindV1 Kind, DateOnly Day, Guid ProductId, decimal QuantityKg,
    decimal? Amount, ManufacturingStockClassV1 Class = ManufacturingStockClassV1.Unknown, Guid? OrderId = null, bool CustomerOwned = false,
    Guid? ReversesId = null);

/// <summary>
/// Labour and overhead of one order in one period, as a person states them. How a period total is shared between orders, finished and sold
/// goods is an open rule (DEC-PRDCT-009), so all the shares are input and none is derived here.
/// </summary>
internal sealed record ManufacturingConversionCostV1(Guid Id, DateOnly PeriodEnd, Guid OrderId, decimal Labour, decimal Overhead, decimal ToFinished, decimal ToSold);

internal sealed record ManufacturingCostEntryV1(Guid SourceId, DateOnly Day, ManufacturingCostRoleV1 Debit, ManufacturingCostRoleV1 Credit, decimal Amount, Guid? OrderId);

internal sealed record ManufacturingCostPendingV1(Guid MovementId, Guid? OrderId, string Reason);

/// <summary>One order from its issues to its outputs. What is left in work in progress is shown, never moved to finished goods by itself.</summary>
internal sealed record ManufacturingOrderCostV1(Guid OrderId, decimal IssuedKg, decimal Material, decimal Conversion, decimal OutputKg, decimal Finished,
    decimal CustomerKg, bool MaterialOnly, bool CostOpen)
{
    internal decimal LeftInProgress => Material + Conversion - Finished;
}

internal sealed record ManufacturingClassBalanceV1(Guid ProductId, ManufacturingStockClassV1 Class, decimal QuantityKg, decimal Amount)
{
    /// <summary>TL without kilos, or a negative side: the cost came from another average than the one its class was booked with.</summary>
    internal bool Unexplained => QuantityKg < 0m || Amount < 0m || QuantityKg == 0m && Amount != 0m;
}

/// <summary>
/// FNS-D278: the 7/A cost flow as a TARGET model over synthetic data. It describes no practice verified in Mikro, is bound to no consumer,
/// posts nothing and sends nothing; the official owner of these vouchers does not change. It calculates no stock cost: every amount is
/// Inventory's or a person's. The whole list is folded each time, so a repeated record changes nothing and a cost that arrives later simply
/// completes what waited.
/// </summary>
internal sealed record AccountingManufacturingCostFlowV1(IReadOnlyList<ManufacturingCostEntryV1> Entries, IReadOnlyList<ManufacturingCostPendingV1> Pending,
    IReadOnlyList<ManufacturingOrderCostV1> Orders, IReadOnlyList<ManufacturingClassBalanceV1> Classes)
{
    internal const string CostPending = "manufacturing_cost_pending";
    internal const string MaterialCostPending = "manufacturing_material_cost_pending";
    internal const string ClassUnknown = "manufacturing_stock_class_unknown";
    internal const string TransferNeeded = "manufacturing_class_transfer_needed";
    internal const string ExceedsProgress = "manufacturing_output_exceeds_progress";
    internal const string OrderMissing = "manufacturing_order_missing";
    internal const string OriginalMissing = "manufacturing_original_missing";
    internal const string ReturnExceedsSale = "manufacturing_return_exceeds_sale";
    internal const string ReturnRulePending = "return_cost_difference_rule_pending";

    /// <summary>The movements in the order they were recorded; entries of a period are closed on the given period ends.</summary>
    internal static AccountingManufacturingCostFlowV1 From(IEnumerable<ManufacturingCostMovementV1> movements,
        IEnumerable<ManufacturingConversionCostV1> conversions, IEnumerable<DateOnly> periodEnds)
    {
        var fold = new Fold();
        foreach (var movement in Distinct(movements, item => item.Id).OrderBy(item => item.Day)) fold.Apply(movement);
        foreach (var conversion in Distinct(conversions, item => item.Id).OrderBy(item => item.PeriodEnd)) fold.Apply(conversion);
        return fold.Finish(periodEnds.Distinct().Order());
    }

    /// <summary>The balance of a role on the end of a day: debits less credits.</summary>
    internal decimal Balance(ManufacturingCostRoleV1 role, DateOnly? on = null) => Entries.Where(entry => on is null || entry.Day <= on)
        .Sum(entry => (entry.Debit == role ? entry.Amount : 0m) - (entry.Credit == role ? entry.Amount : 0m));

    /// <summary>Shares a stated total by stated weights so that the parts give the total exactly. The weights are never chosen here.</summary>
    internal static IReadOnlyList<decimal> Share(decimal total, IReadOnlyList<decimal> weights, int scale)
    {
        ArgumentNullException.ThrowIfNull(weights);
        var sum = weights.Sum();
        if (total < 0m || decimal.Round(total, scale) != total || sum <= 0m || weights.Any(weight => weight < 0m))
            throw new ArgumentException("A total and its weights cannot be negative or empty, and the total must fit the scale.", nameof(weights));
        var parts = new decimal[weights.Count];
        decimal given = 0m, passed = 0m;
        for (var index = 0; index < parts.Length; index++)
        {
            // Each part is the difference of two rounded running totals, so the last one closes the total.
            passed += weights[index];
            var until = passed == sum ? total : decimal.Round(total * passed / sum, scale, MidpointRounding.AwayFromZero);
            parts[index] = until - given;
            given = until;
        }

        return parts;
    }

    /// <summary>
    /// A return whose entry lot is unknown: the document amount less the stock cost. The account and the side of a difference are not
    /// decided, so a difference of either sign names a reason and never an entry.
    /// </summary>
    internal static (decimal Difference, string? Reason) ReturnDifference(decimal documentAmount, decimal stockCost) =>
        (documentAmount - stockCost, documentAmount == stockCost ? null : ReturnRulePending);

    private static IEnumerable<T> Distinct<T>(IEnumerable<T> items, Func<T, Guid> id)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(items);
        var seen = new Dictionary<Guid, T>();
        foreach (var item in items)
        {
            if (seen.TryAdd(id(item), item)) yield return item;
            else if (!seen[id(item)].Equals(item)) throw new ArgumentException("One record came twice with different content.", nameof(items));
        }
    }

    private sealed class Order
    {
        internal decimal IssuedKg, Material, Conversion, OutputKg, Finished, CustomerKg;
        internal readonly HashSet<Guid> Open = [];
    }

    private sealed class Fold
    {
        private readonly List<ManufacturingCostEntryV1> entries = [];
        private readonly Dictionary<Guid, ManufacturingCostPendingV1> pending = [];
        private readonly Dictionary<Guid, Order> orders = [];
        private readonly Dictionary<(Guid Product, ManufacturingStockClassV1 Class), (decimal Kg, decimal Amount)> classes = [];
        private readonly Dictionary<Guid, (ManufacturingCostMovementV1 Movement, bool Moved)> applied = [];
        private readonly HashSet<Guid> reversed = [];
        private readonly Dictionary<Guid, decimal> returned = [];

        internal void Apply(ManufacturingCostMovementV1 item)
        {
            var difference = item.Kind == ManufacturingCostMovementKindV1.TransferCostDifference;
            if (item.Id == Guid.Empty || (difference ? item.QuantityKg != 0m : item.QuantityKg <= 0m || item.Amount < 0m)) throw new ArgumentException("A movement needs an id, kilos and no negative amount.", nameof(item));
            if (item.Kind == ManufacturingCostMovementKindV1.Reversal)
            {
                Reverse(item);
                return;
            }

            if (item.Kind == ManufacturingCostMovementKindV1.SaleReturn)
            {
                if (item.ReversesId is not { } sold || !applied.TryGetValue(sold, out var sale) || !sale.Moved || sale.Movement.Kind != ManufacturingCostMovementKindV1.Sale || reversed.Contains(sold))
                {
                    Hold(item, OriginalMissing);
                    return;
                }

                if (sale.Movement.ProductId != item.ProductId || returned.GetValueOrDefault(sold) + item.QuantityKg > sale.Movement.QuantityKg)
                {
                    Hold(item, ReturnExceedsSale);
                    return;
                }

                // The class is the sale's, never the caller's.
                item = item with { Class = sale.Movement.Class };
                var moved = Record(item);
                if (moved) returned[sold] = returned.GetValueOrDefault(sold) + item.QuantityKg;
                applied[item.Id] = (item, moved);
                return;
            }

            applied[item.Id] = (item, Record(item));
        }

        internal void Apply(ManufacturingConversionCostV1 item)
        {
            var total = item.Labour + item.Overhead;
            if (item.Labour < 0m || item.Overhead < 0m || item.ToSold < 0m || item.ToSold > item.ToFinished || item.ToFinished > total)
                throw new ArgumentException("The sold part belongs to the finished part and that to the total.", nameof(item));
            var order = OrderOf(item.OrderId);
            Post(item.Id, item.PeriodEnd, ManufacturingCostRoleV1.WorkInProgress, ManufacturingCostRoleV1.LabourAbsorbed, item.Labour, item.OrderId);
            Post(item.Id, item.PeriodEnd, ManufacturingCostRoleV1.WorkInProgress, ManufacturingCostRoleV1.OverheadAbsorbed, item.Overhead, item.OrderId);
            Post(item.Id, item.PeriodEnd, ManufacturingCostRoleV1.FinishedGoods, ManufacturingCostRoleV1.WorkInProgress, item.ToFinished, item.OrderId);
            Post(item.Id, item.PeriodEnd, ManufacturingCostRoleV1.CostOfFinishedSales, ManufacturingCostRoleV1.FinishedGoods, item.ToSold, item.OrderId);
            order.Conversion += total;
            order.Finished += item.ToFinished;
        }

        internal AccountingManufacturingCostFlowV1 Finish(IEnumerable<DateOnly> periodEnds)
        {
            foreach (var end in periodEnds)
            {
                // What the period absorbed closes against what it spent; work in progress is not touched.
                var absorbed = entries.Where(entry => entry.Day <= end).Sum(entry =>
                    (entry.Credit == ManufacturingCostRoleV1.MaterialAbsorbed ? entry.Amount : 0m) - (entry.Debit == ManufacturingCostRoleV1.MaterialAbsorbed ? entry.Amount : 0m));
                if (absorbed >= 0m) Post(Guid.Empty, end, ManufacturingCostRoleV1.MaterialAbsorbed, ManufacturingCostRoleV1.MaterialExpense, absorbed, null);
                else Post(Guid.Empty, end, ManufacturingCostRoleV1.MaterialExpense, ManufacturingCostRoleV1.MaterialAbsorbed, -absorbed, null);
            }

            return new([.. entries], [.. pending.Values],
                [.. orders.Select(item => new ManufacturingOrderCostV1(item.Key, item.Value.IssuedKg, item.Value.Material, item.Value.Conversion, item.Value.OutputKg,
                    item.Value.Finished, item.Value.CustomerKg, item.Value.Conversion == 0m, item.Value.Open.Count > 0))],
                [.. classes.Select(item => new ManufacturingClassBalanceV1(item.Key.Product, item.Key.Class, item.Value.Kg, item.Value.Amount))]);
        }

        /// <summary>True when the kilos moved between the classes; a held movement is held as a whole.</summary>
        private bool Record(ManufacturingCostMovementV1 item)
        {
            if (item.Kind is ManufacturingCostMovementKindV1.Reservation or ManufacturingCostMovementKindV1.Slitting or ManufacturingCostMovementKindV1.OutsideProcessing)
                return false;
            if (item.Kind is ManufacturingCostMovementKindV1.Issue or ManufacturingCostMovementKindV1.Output && item.OrderId is null)
                return Hold(item, OrderMissing);
            if (item.CustomerOwned)
            {
                // The customer's steel has kilos in the order and no value in our accounts.
                if (item.Kind == ManufacturingCostMovementKindV1.Issue) OrderOf(item.OrderId!.Value).CustomerKg += item.QuantityKg;
                return false;
            }

            if (item.Kind is ManufacturingCostMovementKindV1.Entry or ManufacturingCostMovementKindV1.Sale && item.Class == ManufacturingStockClassV1.Unknown)
                return Hold(item, ClassUnknown);
            var (from, to) = Path(item);
            if (from is { } source && classes.GetValueOrDefault((item.ProductId, source)).Kg < item.QuantityKg) return Hold(item, TransferNeeded);
            if (item.Amount is not { } amount) return Hold(item, CostPending);
            if (item.Kind == ManufacturingCostMovementKindV1.Output)
            {
                var order = OrderOf(item.OrderId!.Value);
                if (order.Open.Count > 0) return Hold(item, MaterialCostPending);
                if (order.Material + order.Conversion - order.Finished < amount) return Hold(item, ExceedsProgress);
            }

            Move(item, from, to, amount, 1);
            foreach (var (debit, credit) in Pairs(item)) Post(item.Id, item.Day, debit, credit, amount, item.OrderId);
            return true;
        }

        private void Reverse(ManufacturingCostMovementV1 item)
        {
            if (item.ReversesId is not { } original || !applied.TryGetValue(original, out var found) || !reversed.Add(original))
            {
                Hold(item, OriginalMissing);
                return;
            }

            var (movement, moved) = found;
            if (returned.GetValueOrDefault(original) > 0m)
            {
                // A sale that partly came back is not also taken back as a whole.
                reversed.Remove(original);
                Hold(item, ReturnExceedsSale);
                return;
            }

            if (moved && movement is { Kind: ManufacturingCostMovementKindV1.SaleReturn, ReversesId: { } sold }) returned[sold] -= movement.QuantityKg;
            pending.Remove(original);
            if (movement.OrderId is { } id) OrderOf(id).Open.Remove(original);
            if (movement is { CustomerOwned: true, Kind: ManufacturingCostMovementKindV1.Issue, OrderId: { } worked }) OrderOf(worked).CustomerKg -= movement.QuantityKg;
            if (!moved) return;
            var (from, to) = Path(movement);
            Move(movement, from, to, movement.Amount!.Value, -1);
            // The mirror of the original's own entries, on the day it is taken back.
            foreach (var entry in entries.Where(entry => entry.SourceId == original).ToArray()) Post(item.Id, item.Day, entry.Credit, entry.Debit, entry.Amount, entry.OrderId);
        }

        private static (ManufacturingStockClassV1? From, ManufacturingStockClassV1? To) Path(ManufacturingCostMovementV1 item) => item.Kind switch
        {
            ManufacturingCostMovementKindV1.Entry => (null, item.Class),
            ManufacturingCostMovementKindV1.TradeToProduction or ManufacturingCostMovementKindV1.TransferCostDifference => (ManufacturingStockClassV1.Trade, ManufacturingStockClassV1.Production),
            ManufacturingCostMovementKindV1.SaleReturn => (null, item.Class),
            ManufacturingCostMovementKindV1.Issue => (ManufacturingStockClassV1.Production, null),
            ManufacturingCostMovementKindV1.Output => (null, ManufacturingStockClassV1.Finished),
            ManufacturingCostMovementKindV1.Sale when item.Class is ManufacturingStockClassV1.Trade or ManufacturingStockClassV1.Finished => (item.Class, null),
            _ => throw new ArgumentException("This movement has no path between the stock classes.", nameof(item)),
        };

        private static IReadOnlyList<(ManufacturingCostRoleV1 Debit, ManufacturingCostRoleV1 Credit)> Pairs(ManufacturingCostMovementV1 item) => item.Kind switch
        {
            ManufacturingCostMovementKindV1.TradeToProduction or ManufacturingCostMovementKindV1.TransferCostDifference => [(ManufacturingCostRoleV1.ProductionStock, ManufacturingCostRoleV1.TradeStock)],
            ManufacturingCostMovementKindV1.SaleReturn when item.Class == ManufacturingStockClassV1.Trade => [(ManufacturingCostRoleV1.TradeStock, ManufacturingCostRoleV1.CostOfTradeSales)],
            ManufacturingCostMovementKindV1.SaleReturn => [(ManufacturingCostRoleV1.FinishedGoods, ManufacturingCostRoleV1.CostOfFinishedSales)],
            ManufacturingCostMovementKindV1.Issue => [(ManufacturingCostRoleV1.MaterialExpense, ManufacturingCostRoleV1.ProductionStock),
                (ManufacturingCostRoleV1.WorkInProgress, ManufacturingCostRoleV1.MaterialAbsorbed)],
            ManufacturingCostMovementKindV1.Output => [(ManufacturingCostRoleV1.FinishedGoods, ManufacturingCostRoleV1.WorkInProgress)],
            ManufacturingCostMovementKindV1.Sale when item.Class == ManufacturingStockClassV1.Trade =>
                [(ManufacturingCostRoleV1.CostOfTradeSales, ManufacturingCostRoleV1.TradeStock)],
            ManufacturingCostMovementKindV1.Sale => [(ManufacturingCostRoleV1.CostOfFinishedSales, ManufacturingCostRoleV1.FinishedGoods)],
            _ => [],
        };

        private void Move(ManufacturingCostMovementV1 item, ManufacturingStockClassV1? from, ManufacturingStockClassV1? to, decimal amount, int sign)
        {
            if (from is { } source) Add(item.ProductId, source, -sign * item.QuantityKg, -sign * amount);
            if (to is { } target) Add(item.ProductId, target, sign * item.QuantityKg, sign * amount);
            if (item.OrderId is not { } id) return;
            var order = OrderOf(id);
            if (item.Kind == ManufacturingCostMovementKindV1.Issue) (order.IssuedKg, order.Material) = (order.IssuedKg + sign * item.QuantityKg, order.Material + sign * amount);
            if (item.Kind == ManufacturingCostMovementKindV1.Output) (order.OutputKg, order.Finished) = (order.OutputKg + sign * item.QuantityKg, order.Finished + sign * amount);
        }

        private void Add(Guid product, ManufacturingStockClassV1 stockClass, decimal kg, decimal amount)
        {
            var balance = classes.GetValueOrDefault((product, stockClass));
            classes[(product, stockClass)] = (balance.Kg + kg, balance.Amount + amount);
        }

        private bool Hold(ManufacturingCostMovementV1 item, string reason)
        {
            pending[item.Id] = new(item.Id, item.OrderId, reason);
            if (item is { Kind: ManufacturingCostMovementKindV1.Issue, OrderId: { } id }) OrderOf(id).Open.Add(item.Id);
            return false;
        }

        private Order OrderOf(Guid id) => orders.TryGetValue(id, out var order) ? order : orders[id] = new();

        private void Post(Guid source, DateOnly day, ManufacturingCostRoleV1 debit, ManufacturingCostRoleV1 credit, decimal amount, Guid? order)
        {
            // A negative difference is the opposite entry, never a negative one.
            if (amount < 0m) entries.Add(new(source, day, credit, debit, -amount, order));
            else if (amount > 0m) entries.Add(new(source, day, debit, credit, amount, order));
        }
    }
}

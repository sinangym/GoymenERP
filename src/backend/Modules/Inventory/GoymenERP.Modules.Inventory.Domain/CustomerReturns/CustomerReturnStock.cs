using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Domain.CustomerReturns;

/// <summary>Kilograms with their pieces; pieces are null on goods that are not counted.</summary>
public sealed record ReturnedGoods(decimal Kilograms, int? Pieces)
{
    public bool IsNothing => Kilograms == 0m && Pieces is null or 0;

    public ReturnedGoods Plus(ReturnedGoods other) => new(Kilograms + other.Kilograms, Pieces is { } pieces ? pieces + (other.Pieces ?? 0) : null);

    public ReturnedGoods Minus(ReturnedGoods other) => new(Kilograms - other.Kilograms, Pieces is { } pieces ? pieces - (other.Pieces ?? 0) : null);
}

public enum CustomerReturnStockRefusal
{
    Invalid = 1,
    ExceedsWaiting = 2,
    ExceedsRejected = 3,
}

/// <summary>
/// SAT-D546: goods a customer brought back lie blocked until a second person accepts or rejects them, in parts if need be. Accepted
/// goods become free stock; rejected goods stay blocked and may only be sent back to that customer. Nothing leaves this count
/// any other way.
/// </summary>
public sealed record CustomerReturnStock(ReturnedGoods Returned, ReturnedGoods Accepted, ReturnedGoods Rejected, ReturnedGoods SentBack)
{
    public static CustomerReturnStock Received(decimal kilograms, int? pieces)
    {
        var nothing = new ReturnedGoods(0m, pieces is null ? null : 0);
        return new(new(kilograms, pieces), nothing, nothing, nothing);
    }

    public ReturnedGoods Waiting => Returned.Minus(Accepted).Minus(Rejected);

    /// <summary>Rejected and still here.</summary>
    public ReturnedGoods ToSendBack => Rejected.Minus(SentBack);

    public (CustomerReturnStock? Stock, CustomerReturnStockRefusal? Refusal) Decide(ReturnedGoods accepted, ReturnedGoods rejected)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        ArgumentNullException.ThrowIfNull(rejected);
        if (!IsPart(accepted, mayBeNothing: true) || !IsPart(rejected, mayBeNothing: true) || accepted.IsNothing && rejected.IsNothing)
        {
            return (null, CustomerReturnStockRefusal.Invalid);
        }

        return Fits(Waiting, accepted.Plus(rejected))
            ? (this with { Accepted = Accepted.Plus(accepted), Rejected = Rejected.Plus(rejected) }, null)
            : (null, CustomerReturnStockRefusal.ExceedsWaiting);
    }

    public (CustomerReturnStock? Stock, CustomerReturnStockRefusal? Refusal) SendBack(ReturnedGoods goods)
    {
        ArgumentNullException.ThrowIfNull(goods);
        if (!IsPart(goods, mayBeNothing: false))
        {
            return (null, CustomerReturnStockRefusal.Invalid);
        }

        return Fits(ToSendBack, goods) ? (this with { SentBack = SentBack.Plus(goods) }, null) : (null, CustomerReturnStockRefusal.ExceedsRejected);
    }

    /// <summary>Counted goods are decided with their pieces, others without; a part has both kilograms and pieces or neither.</summary>
    private bool IsPart(ReturnedGoods goods, bool mayBeNothing) => goods.Kilograms >= 0m && decimal.Round(goods.Kilograms, 3) == goods.Kilograms
        && (Returned.Pieces is null) == (goods.Pieces is null) && goods.Pieces is null or >= 0
        && (goods.Pieces is not { } pieces || pieces > 0 == goods.Kilograms > 0m) && (mayBeNothing || goods.Kilograms > 0m);

    /// <summary>The last pieces take the last kilograms.</summary>
    private static bool Fits(ReturnedGoods available, ReturnedGoods taken) => available.Minus(taken) is var left && left.Kilograms >= 0m
        && (left.Pieces is not { } pieces || pieces >= 0 && pieces > 0 == left.Kilograms > 0m);
}

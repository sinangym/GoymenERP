namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>Whether two recorded people are the same one. A user id is an identifier, so its letter case or punctuation makes no other person.</summary>
public static class PurchaseActor
{
    public static bool Same(string? left, string? right) => left is not null && right is not null
        && (Guid.TryParse(left, out var one) && Guid.TryParse(right, out var other) ? one == other : string.Equals(left, right, StringComparison.Ordinal));
}

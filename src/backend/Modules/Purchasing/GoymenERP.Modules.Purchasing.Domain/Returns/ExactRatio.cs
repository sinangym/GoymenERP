using System.Numerics;
using GoymenERP.BuildingBlocks.Monetary;

namespace GoymenERP.Modules.Purchasing.Domain.Returns;

/// <summary>
/// An exact fraction in lowest terms. A share of a line is a chain of divisions (weighed × billed ÷ accepted, then returned ÷ billed);
/// a Decimal quotient in between can fall just under a half kuruş. Here the only rounding is the last one, <see cref="Round"/>.
/// </summary>
public readonly record struct ExactRatio : IComparable<ExactRatio>
{
    private ExactRatio(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero) throw new DivideByZeroException();
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator) * denominator.Sign;
        (Numerator, Denominator) = (numerator / divisor, denominator / divisor);
    }

    public BigInteger Numerator { get; }

    /// <summary>Always positive.</summary>
    public BigInteger Denominator { get; }

    public static implicit operator ExactRatio(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var mantissa = (new BigInteger((uint)bits[2]) << 64) | (new BigInteger((uint)bits[1]) << 32) | new BigInteger((uint)bits[0]);
        return new(bits[3] < 0 ? -mantissa : mantissa, BigInteger.Pow(10, (bits[3] >> 16) & 0xFF));
    }

    public static ExactRatio operator +(ExactRatio left, ExactRatio right) =>
        new(left.Numerator * right.Denominator + right.Numerator * left.Denominator, left.Denominator * right.Denominator);

    public static ExactRatio operator -(ExactRatio left, ExactRatio right) =>
        new(left.Numerator * right.Denominator - right.Numerator * left.Denominator, left.Denominator * right.Denominator);

    public static ExactRatio operator *(ExactRatio left, ExactRatio right) =>
        new(left.Numerator * right.Numerator, left.Denominator * right.Denominator);

    public static ExactRatio operator /(ExactRatio left, ExactRatio right) =>
        new(left.Numerator * right.Denominator, left.Denominator * right.Numerator);

    public static bool operator >(ExactRatio left, ExactRatio right) => left.CompareTo(right) > 0;

    public static bool operator <(ExactRatio left, ExactRatio right) => left.CompareTo(right) < 0;

    public static bool operator >=(ExactRatio left, ExactRatio right) => left.CompareTo(right) >= 0;

    public static bool operator <=(ExactRatio left, ExactRatio right) => left.CompareTo(right) <= 0;

    public static ExactRatio Max(ExactRatio left, ExactRatio right) => left >= right ? left : right;

    public static ExactRatio Sum(IEnumerable<ExactRatio> values)
    {
        ExactRatio total = 0m;
        foreach (var value in values) total += value;
        return total;
    }

    public int CompareTo(ExactRatio other) => (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);

    /// <summary>Half away from zero, for a quantity.</summary>
    public decimal Round(int scale)
    {
        var units = BigInteger.DivRem(BigInteger.Abs(Numerator) * BigInteger.Pow(10, scale), Denominator, out var remainder);
        if (remainder * 2 >= Denominator) units++;
        return Numerator.Sign * ((decimal)units / (decimal)BigInteger.Pow(10, scale));
    }

    /// <summary>SAT-D11: an amount, half away from zero, once.</summary>
    public decimal Round(Guid currencyId, int scale) => Money.Round(Numerator, Denominator, currencyId, scale).Amount;
}

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// YOL-D118 (SINAN-CEVAP #1189 7657376509, item 4): a bank account's short code in the system. The opening
/// cheque/note file names a bank account by this code (<c>collectionBankAccountCode</c>, <c>ownBankAccountCode</c>),
/// replacing the earlier match on the display name.
/// <para>
/// The rule reuses the existing Settings code rule (sales discount limit group codes): trimmed and upper-cased
/// (invariant), then 1…<see cref="MaximumLength"/> characters of ASCII 'A'–'Z', '0'–'9', '_' or '-', starting with a
/// letter or a digit. Matching is therefore case-insensitive by normalisation: the value is stored normalised and a
/// file value is normalised the same way before it is compared ordinally. The code is unique per company over all
/// bank accounts (proposed and approved alike), enforced by a filtered unique index; a legacy account carries none.
/// </para>
/// </summary>
public static class FinanceBankAccountCode
{
    /// <summary>The Settings reference/discount-group code bound (32), reused rather than a new limit class.</summary>
    public const int MaximumLength = 32;

    /// <summary>The comparable form of a code: trimmed and upper-cased (invariant). Validity is judged separately.</summary>
    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Trim().ToUpperInvariant();
    }

    /// <summary>Whether an already-normalised value is a well-formed code.</summary>
    public static bool IsValid(string? normalized) =>
        normalized is { Length: > 0 and <= MaximumLength }
        && (char.IsAsciiLetterUpper(normalized[0]) || char.IsAsciiDigit(normalized[0]))
        && normalized.All(character => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character)
            || character is '_' or '-');
}

using System.Globalization;

namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// FNS-D136 (S26.1=a, S26.2=a): the company's TL limit above which an accounting journal also needs the General Manager's
/// approval. Registration only: the name is granted to no role, seed or person here (a human gate) and is not Critical.
/// The limit value is entered by people in Settings; nothing is seeded or defaulted.
/// </summary>
public static class SettingsAccountingJournalGmApprovalLimitPermissionsV1
{
    public const string Manage = "settings.accounting-journal-gm-approval-limit.manage";
}

/// <summary><c>LimitTl</c> is invariant decimal text: digits, an optional '.' and at most two decimals, never negative.</summary>
public sealed record RecordAccountingJournalGmApprovalLimitRequestV1(string? ExpectedVersion, string? LimitTl, string? Reason);

public sealed record AccountingJournalGmApprovalLimitVersionViewV1(string Version, string LimitTl, string RecordedBy,
    DateTimeOffset RecordedAtUtc, string Reason);

/// <summary><c>LimitTl</c> null with version "0" means "not recorded": every journal in scope then needs the General Manager.</summary>
public sealed record AccountingJournalGmApprovalLimitViewV1(Guid CompanyId, string? LimitTl, string Version,
    IReadOnlyList<AccountingJournalGmApprovalLimitVersionViewV1> Versions);

public interface ISettingsAccountingJournalGmApprovalLimitAdministrationV1
{
    Task<AccountingJournalGmApprovalLimitViewV1> GetAccountingJournalGmApprovalLimitAsync(
        CancellationToken cancellationToken = default);

    Task<CompanyPolicyCommandResultV1> RecordAccountingJournalGmApprovalLimitAsync(
        RecordAccountingJournalGmApprovalLimitRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A missing row is <c>LimitTl</c> null / version 0, never zero or unlimited (FNS-D136: no limit means the General Manager
/// is always required). Consumer reads require company access, not editor authority.
/// </summary>
public sealed record SettingsAccountingJournalGmApprovalLimitV1(Guid CompanyId, decimal? LimitTl, long Version);

public interface ISettingsAccountingJournalGmApprovalLimitProviderV1
{
    Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// FNS-D136 (S26.1=a, S26.2=a, S26.3=a): the single deterministic rule every consumer (Accounting journal approvals, the
/// Mikro transfer) uses.
/// <list type="bullet">
/// <item>S26.3: a journal carries one currency and no stored TL equivalent; a journal not in Turkish lira always needs the
/// General Manager, whatever the limit (no exchange rate is read). Whether the journal currency is TRY is resolved by the
/// caller from the Settings currency identities; this rule hard-codes no currency id or code.</item>
/// <item>S26.1: no recorded limit → the General Manager is required.</item>
/// <item>S26.2: a recorded limit → required only when the TL journal's total debit is strictly greater than the limit
/// (equal or below → not required).</item>
/// </list>
/// </summary>
public static class SettingsAccountingJournalGmApprovalRuleV1
{
    /// <summary>The stored scale of the limit (TL with kuruş).</summary>
    public const int LimitDecimals = 2;

    /// <summary>The integer digits a <c>decimal(19, 2)</c> column holds.</summary>
    public const int LimitIntegerDigits = 17;

    /// <param name="limitTl">The company's recorded limit in TL, or null when none is recorded.</param>
    /// <param name="journalIsTurkishLira">Whether the journal's single currency is TRY (resolved by the caller).</param>
    /// <param name="totalDebit">The journal's total debit in its own currency.</param>
    public static bool RequiresGeneralManager(decimal? limitTl, bool journalIsTurkishLira, decimal totalDebit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalDebit);
        if (limitTl is { } recorded)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(recorded, nameof(limitTl));
        }

        if (!journalIsTurkishLira || limitTl is not { } limit)
        {
            return true;
        }

        return totalDebit > limit;
    }

    /// <summary>A stored limit is non-negative, has at most two decimals and fits <c>decimal(19, 2)</c>.</summary>
    public static bool IsValidLimit(decimal limitTl) =>
        limitTl >= 0m && decimal.Round(limitTl, LimitDecimals) == limitTl
        && decimal.Truncate(limitTl).ToString(CultureInfo.InvariantCulture).Length <= LimitIntegerDigits;

    /// <summary>
    /// The limit as lossless invariant text: digits (no sign, group separator, exponent or whitespace; no leading zero
    /// other than a single "0"), an optional '.' followed by one or two digits. Never rounded.
    /// </summary>
    public static bool TryParseLimit(string? text, out decimal limitTl)
    {
        limitTl = 0m;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var integer = dot < 0 ? text : text[..dot];
        var fraction = dot < 0 ? string.Empty : text[(dot + 1)..];
        if (integer.Length == 0 || integer.Length > LimitIntegerDigits || !integer.All(char.IsAsciiDigit)
            || (integer.Length > 1 && integer[0] == '0')
            || (dot >= 0 && (fraction.Length == 0 || fraction.Length > LimitDecimals || !fraction.All(char.IsAsciiDigit))))
        {
            return false;
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            || !IsValidLimit(parsed))
        {
            return false;
        }

        limitTl = parsed;
        return true;
    }

    /// <summary>The canonical text of a limit: invariant culture, exactly two decimals.</summary>
    public static string Format(decimal limitTl) => limitTl.ToString("0.00", CultureInfo.InvariantCulture);
}

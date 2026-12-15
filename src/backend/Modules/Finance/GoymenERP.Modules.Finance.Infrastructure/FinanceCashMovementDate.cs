using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D216 (Sinan, 15 December 2026 — "kasada ileri tarih yok"): a cash receipt, a cash payment and a cash-side transfer
/// are dated no later than the company business day (<see cref="FinanceBusinessDay"/>, Europe/Istanbul of the server clock)
/// at the moment they are saved or recorded. A later date is refused (422 <see cref="FutureDatedCode"/>); when the zone
/// cannot be resolved nothing is guessed (503 <see cref="FinanceBusinessDay.BusinessDayUnavailable"/>). Bank movements keep
/// their own date rule; this check is not applied to them.
/// </summary>
internal static class FinanceCashMovementDate
{
    /// <summary>The stable code of a cash movement dated after the business day.</summary>
    public const string FutureDatedCode = "cash_movement_future_dated";

    /// <summary>Null when <paramref name="occurredOn"/> is on or before the business day of <paramref name="now"/>.</summary>
    internal static (CommandOutcome Outcome, ValidationIssue Issue)? Refusal(DateOnly occurredOn, DateTimeOffset now,
        string field = "occurredOn")
    {
        if (!FinanceBusinessDay.TryDateOf(now, out var today))
            return (CommandOutcome.Unavailable, new ValidationIssue(field, FinanceBusinessDay.BusinessDayUnavailable));
        return occurredOn > today ? (CommandOutcome.ValidationFailed, new ValidationIssue(field, FutureDatedCode)) : null;
    }
}

using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Periods;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D264 A2, part 1 (safe hold): a period that was closed and then reopened (an approved
/// <c>accounting.PeriodReopenings</c> row, the period open again) takes a journal only on a General Manager's decision.
/// Normal journal drafts and journal reversal proposals reach that decision through their existing General Manager step
/// (<see cref="Application.AccountingAlwaysGeneralManagerReasonV1.ReopenedPeriod"/>). Every other writer (source vouchers,
/// inventory cost, manufacturing cost difference, invoice line COGS correction and cancellation, fiscal correction, Finance
/// source drafts) has no General Manager release yet (part 2): it is refused with
/// <see cref="AccountingErrorCodes.ReopenedPeriodGeneralManagerPending"/>, writes nothing and its source stays waiting.
/// </summary>
internal static class AccountingReopenedPeriodHoldV1
{
    /// <summary>True when <paramref name="periodId"/> is open again after an approved reopening.</summary>
    public static Task<bool> IsReopenedAsync(AccountingDbContext db, Guid periodId, CancellationToken cancellationToken) =>
        db.Periods.AsNoTracking().AnyAsync(period => period.Id == periodId && period.Status == (int)AccountingPeriodStatus.Open
            && db.PeriodReopenings.Any(reopening => reopening.PeriodId == period.Id && reopening.ApprovedBy != null), cancellationToken);

    /// <summary>Refuses a journal into a reopened period that no General Manager released.</summary>
    public static async Task RefuseAsync(AccountingDbContext db, Guid periodId, CancellationToken cancellationToken)
    {
        if (await IsReopenedAsync(db, periodId, cancellationToken))
            throw new AccountingDomainException(AccountingErrorCodes.ReopenedPeriodGeneralManagerPending,
                "Kapanıp yeniden açılan döneme fiş yalnız Genel Müdür onayıyla yazılır; hiçbir şey kaydedilmedi, kaynak bekliyor.");
    }
}

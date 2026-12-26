using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D264 A2, part 1 (safe hold) inside the posting store: <see cref="ReceiveAsync"/>, the reversal and the correction
/// paths refuse a journal into a closed-then-reopened period (<see cref="AccountingReopenedPeriodHoldV1"/>) unless the
/// call runs under a General Manager's decision (<see cref="ReleasedByGeneralManagerAsync{T}"/>). A normal draft or a
/// reversal proposal approved into such a period waits for the General Manager through its existing step
/// (<see cref="AccountingAlwaysGeneralManagerReasonV1.ReopenedPeriod"/>).
/// </summary>
public sealed partial class AccountingStore
{
    private bool generalManagerRelease;

    private async Task<T> ReleasedByGeneralManagerAsync<T>(Func<Task<T>> post)
    {
        var before = generalManagerRelease;
        generalManagerRelease = true;
        try
        {
            return await post();
        }
        finally
        {
            generalManagerRelease = before;
        }
    }

    private Task RefuseUnreleasedReopenedPeriodAsync(Guid periodId, CancellationToken cancellationToken) =>
        generalManagerRelease ? Task.CompletedTask : AccountingReopenedPeriodHoldV1.RefuseAsync(dbContext, periodId, cancellationToken);

    /// <summary>The requirement with the FNS-D264 A2 reason when the target period is reopened; otherwise unchanged.</summary>
    private async Task<AccountingGeneralManagerRequirementV1> WithReopenedPeriodAsync(AccountingGeneralManagerRequirementV1 requirement,
        Guid periodId, CancellationToken cancellationToken) =>
        await AccountingReopenedPeriodHoldV1.IsReopenedAsync(dbContext, periodId, cancellationToken)
            ? requirement with { Required = true, AlwaysReason = requirement.AlwaysReason ?? AccountingAlwaysGeneralManagerReasonV1.ReopenedPeriod }
            : requirement;
}

using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 test composition only (SENTETIK): the production cut-off guard for a suite that builds its own Finance context, with
/// a fixed cut-off. No opening release gate is composed, so an opening record on or before the cut-off is refused 503.
/// </summary>
internal static class SyntheticFinanceOpeningCutoffGuard
{
    internal static IInterceptor On(ICompanyContext company, DateOnly cutoff) => new FinanceOpeningCutoffGuard(
        new ServiceCollection().AddSingleton(company).AddSingleton(SyntheticFinanceOpeningCutoffDate.Found(cutoff)).BuildServiceProvider());

    /// <summary>The save is refused 422 for <paramref name="field"/> of <paramref name="row"/>; the exception is the guard's own.</summary>
    internal static async Task RefusedAsync(string row, string field, Func<Task> save)
    {
        var refused = await Assert.ThrowsAsync<FinanceOpeningCutoffViolationException>(save);
        Assert.Equal((false, FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, row, field),
            (refused.IsUnavailable, refused.Code, refused.Row, refused.Field));
    }
}

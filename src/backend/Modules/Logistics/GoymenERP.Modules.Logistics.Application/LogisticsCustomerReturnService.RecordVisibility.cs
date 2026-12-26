using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;

namespace GoymenERP.Modules.Logistics.Application;

/// <summary>
/// AG-006 (Q-14): a return is its requester's and also belongs to whoever sees the instruction it comes from. A hidden one answers
/// like a missing one, before the transaction opens: no refusal is recorded under the key and no earlier answer is replayed.
/// </summary>
public sealed partial class LogisticsCustomerReturnService
{
    private readonly LogisticsRecordVisibilityV1 records = recordVisibility ?? new LogisticsRecordVisibilityV1(null);

    private async Task RequireVisibleInstructionAsync(LogisticsCustomerReturnScopeV1 scope, Guid instructionId, CancellationToken token)
    {
        if (!await MappedAsync(() => records.SeesInstructionAsync(scope.CompanyId, scope.ActorId, instructionId, token)))
            throw new LogisticsCustomerReturnServiceException(404, "not_found");
    }

    private async Task RequireVisibleReturnAsync(LogisticsCustomerReturnScopeV1 scope, string permission, Guid customerReturnId,
        CancellationToken token)
    {
        var visibility = await MappedAsync(() => records.MeasureAsync(scope.CompanyId, scope.ActorId, token));
        if (LogisticsRecordVisibilityV1.SeesAll(visibility)) return;
        var found = await GuardedAsync(scope, permission, () => store.FindAsync(customerReturnId, token), token);
        if (found is null || found.CompanyId != scope.CompanyId || (await VisibleAsync(scope, [found], token)).Count == 0)
            throw new LogisticsCustomerReturnServiceException(404, "not_found");
    }

    private async Task<IReadOnlyList<CustomerReturn>> VisibleAsync(LogisticsCustomerReturnScopeV1 scope, IReadOnlyList<CustomerReturn> items,
        CancellationToken token)
    {
        var visibility = await MappedAsync(() => records.MeasureAsync(scope.CompanyId, scope.ActorId, token));
        if (LogisticsRecordVisibilityV1.SeesAll(visibility)) return items;
        var instructions = await MappedAsync(() => records.VisibleInstructionsAsync(visibility,
            [.. items.Select(item => item.LoadingInstructionId)], token));
        return [.. items.Where(item => visibility.Sees(item.RequestedBy) || instructions.Contains(item.LoadingInstructionId))];
    }

    private static async Task<T> MappedAsync<T>(Func<Task<T>> read)
    {
        try { return await read(); }
        catch (LogisticsInstructionServiceException exception)
        { throw new LogisticsCustomerReturnServiceException(exception.Status, exception.Code); }
    }
}

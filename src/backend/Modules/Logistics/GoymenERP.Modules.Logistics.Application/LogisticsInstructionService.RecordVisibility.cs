using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Modules.Logistics.Application;

/// <summary>AG-006 (Q-14): the instruction service's use of the shared gate; a hidden instruction answers 404 before replay, version and state.</summary>
public sealed partial class LogisticsInstructionService
{
    private readonly LogisticsRecordVisibilityV1 records = recordVisibility ?? new LogisticsRecordVisibilityV1(authority);

    private async Task RequireVisibleInstructionAsync(Scope scope, Guid instructionId, CancellationToken token)
    {
        if (!await records.SeesInstructionAsync(scope.CompanyId, scope.ActorId, instructionId, token))
        {
            throw new LogisticsInstructionServiceException(404, "not_found");
        }
    }

    private async Task<LogisticsInstructionPage> ReadVisibleInstructionsAsync(Scope scope, int pageSize, string? cursor,
        LoadingInstructionStatus? status, CancellationToken token)
    {
        try
        {
            var (items, next) = await records.ReadPageAsync(scope.CompanyId, scope.ActorId, pageSize, cursor, async (size, from) =>
            {
                var page = await GuardedAsync(scope, bindings.ReadPermission, () => store.ListInstructionsAsync(size, from, status, token), token);
                return (page.Items, page.NextCursor);
            }, item => item.Instruction.Id, records.VisibleInstructionsAsync, token);
            return new LogisticsInstructionPage(items, next);
        }
        catch (LogisticsStoreException exception)
        {
            throw Store(exception);
        }
    }
}

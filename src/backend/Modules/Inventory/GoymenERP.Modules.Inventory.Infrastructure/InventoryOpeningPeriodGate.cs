using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// The opening period check shared by the opening-stock and opening-cost commands: only an <c>Open</c> answer passes. No
/// reader, a throwing reader, a missing answer or <c>Unavailable</c> is 503 <see cref="InventoryOpeningCodesV1.PeriodUnavailable"/>
/// (fail-closed); <c>Closed</c> is 409 <see cref="InventoryOpeningCodesV1.PeriodClosed"/>. Only cancellation propagates. The
/// caller fences its authority after the read, as after any owner read, and records nothing for the refusal.
/// </summary>
internal static class InventoryOpeningPeriodGate
{
    /// <returns><c>null</c> when the period is open; otherwise the refusal's status and code.</returns>
    internal static async Task<(int Status, string Code)?> RefusalAsync(IInventoryOpeningPeriodReaderV1? reader, Guid companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (reader is null || companyId == Guid.Empty)
        {
            return (503, InventoryOpeningCodesV1.PeriodUnavailable);
        }

        InventoryOpeningPeriodAnswerV1? answer;
        try
        {
            answer = await reader.ReadAsync(companyId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return (503, InventoryOpeningCodesV1.PeriodUnavailable);
        }

        return answer?.State switch
        {
            InventoryOpeningPeriodStateV1.Open => null,
            InventoryOpeningPeriodStateV1.Closed => (409, InventoryOpeningCodesV1.PeriodClosed),
            _ => (503, InventoryOpeningCodesV1.PeriodUnavailable),
        };
    }
}

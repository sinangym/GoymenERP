namespace GoymenERP.Modules.Logistics.Application.Contracts;

/// <summary>
/// AG-006 (Q-14): who prepared a loading instruction and which Sales orders its lines come from. Reads Logistics's own rows only; an
/// id of another company or of no record is simply not in the answer.
/// </summary>
public interface ILogisticsRecordOwnerReadV1
{
    Task<IReadOnlyDictionary<Guid, LogisticsRecordOwnerV1>> InstructionOwnersAsync(IReadOnlyCollection<Guid> instructionIds,
        CancellationToken cancellationToken = default);

    Task<Guid?> InstructionOfDispatchNoteAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default);

    Task<Guid?> InstructionOfPlanExcessAsync(Guid exceptionId, CancellationToken cancellationToken = default);

    Task<Guid?> InstructionOfWeighingDifferenceAsync(Guid recordId, CancellationToken cancellationToken = default);
}

public sealed record LogisticsRecordOwnerV1(string CreatedBy, IReadOnlyCollection<Guid> SalesOrderIds);

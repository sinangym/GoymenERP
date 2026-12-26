using GoymenERP.Modules.Logistics.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>AG-006: the owner facts of Logistics's own records, under the company filter; reads only.</summary>
public sealed partial class LogisticsStore : ILogisticsRecordOwnerReadV1
{
    public async Task<IReadOnlyDictionary<Guid, LogisticsRecordOwnerV1>> InstructionOwnersAsync(IReadOnlyCollection<Guid> instructionIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(instructionIds);
        var companyId = RequireResolvedCompany();
        var ids = instructionIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<Guid, LogisticsRecordOwnerV1>();
        var makers = await dbContext.Instructions.AsNoTracking().Where(row => row.CompanyId == companyId && ids.Contains(row.Id))
            .Select(row => new { row.Id, row.CreatedBy }).ToListAsync(cancellationToken);
        var orders = (await dbContext.Lines.AsNoTracking().Where(line => line.CompanyId == companyId && ids.Contains(line.InstructionId))
            .Select(line => new { line.InstructionId, line.SourceOrderId }).Distinct().ToListAsync(cancellationToken))
            .ToLookup(line => line.InstructionId, line => line.SourceOrderId);
        return makers.ToDictionary(row => row.Id, row => new LogisticsRecordOwnerV1(row.CreatedBy, [.. orders[row.Id]]));
    }

    public Task<Guid?> InstructionOfDispatchNoteAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        return dbContext.DispatchNotes.AsNoTracking().Where(row => row.CompanyId == companyId && row.DispatchNoteId == dispatchNoteId)
            .Select(row => (Guid?)row.InstructionId).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<Guid?> InstructionOfPlanExcessAsync(Guid exceptionId, CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        return dbContext.PlanExcessExceptions.AsNoTracking().Where(row => row.CompanyId == companyId && row.ExceptionId == exceptionId)
            .Select(row => (Guid?)row.InstructionId).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<Guid?> InstructionOfWeighingDifferenceAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        return dbContext.WeighingDifferences.AsNoTracking().Where(row => row.CompanyId == companyId && row.RecordId == recordId)
            .Select(row => (Guid?)row.InstructionId).SingleOrDefaultAsync(cancellationToken);
    }
}

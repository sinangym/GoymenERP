using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

public sealed partial class LogisticsStore : ILogisticsWeightEntryActorReadStoreV1
{
    public async Task<IReadOnlyList<string>?> ReadWeightEnteredByAsync(Guid instructionId, Guid lineId,
        CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var loaded = (int)LoadingShareKind.Loaded;
        var loaders = await dbContext.Shares.AsNoTracking()
            .Where(share => share.CompanyId == companyId && share.InstructionId == instructionId && share.LineId == lineId
                && share.Kind == loaded)
            .Select(share => share.RecordedBy)
            .ToListAsync(cancellationToken);
        var weighers = await dbContext.Weighings.AsNoTracking()
            .Where(weighing => weighing.CompanyId == companyId && weighing.InstructionId == instructionId)
            .Select(weighing => weighing.RecordedBy)
            .ToListAsync(cancellationToken);
        var correctors = await dbContext.WeighingCorrections.AsNoTracking()
            .Where(correction => correction.CompanyId == companyId && correction.InstructionId == instructionId)
            .Select(correction => correction.CorrectedBy)
            .ToListAsync(cancellationToken);
        var actors = loaders.Concat(weighers).Concat(correctors).ToArray();
        return actors.Any(string.IsNullOrWhiteSpace)
            ? null
            : actors.Select(actor => actor!.Trim()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }
}

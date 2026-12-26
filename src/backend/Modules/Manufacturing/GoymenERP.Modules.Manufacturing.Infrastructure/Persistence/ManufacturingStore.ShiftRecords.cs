using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

public sealed partial class ManufacturingStore : IManufacturingShiftRecordStoreV1
{
    public async Task<IReadOnlyList<ManufacturingShiftFactV1>> ReadShiftFactsAsync(Guid workCenterId, DateOnly day, DateTimeOffset dayStartsAtUtc,
        DateTimeOffset dayEndsAtUtc, int limit, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var rows = await dbContext.Facts.AsNoTracking()
            .Where(fact => (fact.ShiftDay == day || (fact.ShiftDay == null && fact.OccurredAtUtc >= dayStartsAtUtc && fact.OccurredAtUtc < dayEndsAtUtc))
                && dbContext.Orders.Any(order => order.Id == fact.OrderId && order.WorkCenterId == workCenterId))
            .OrderBy(fact => fact.OccurredAtUtc).ThenBy(fact => fact.Id)
            .Take(limit).ToListAsync(cancellationToken);
        var ids = rows.Where(row => row.Kind == (int)FactKind.OutputDeclaration).Select(row => row.Id).ToArray();
        var reversed = ids.Length == 0 ? [] : await dbContext.OutputReversals.AsNoTracking().Where(reversal => ids.Contains(reversal.OutputId))
            .GroupBy(reversal => reversal.OutputId).Select(group => new { group.Key, Kg = group.Sum(reversal => reversal.MassKg) })
            .ToDictionaryAsync(group => group.Key, group => group.Kg, cancellationToken);
        return [.. rows.Select(row => new ManufacturingShiftFactV1(row.Id, ((FactKind)row.Kind).ToString(), row.OrderId, row.ParentRollId, row.MassKg,
            row.Kind == (int)FactKind.OutputDeclaration ? reversed.GetValueOrDefault(row.Id) : 0m, (OutputClass?)row.OutputClass, row.OutputPieceCount,
            row.OccurredAtUtc, row.RecordedAtUtc, row is { ShiftDay: { } shiftDay, ShiftCalendarVersion: { } version }
                ? new ProductionShiftV1(shiftDay, row.ShiftStart, row.ShiftEnd, version) : null))];
    }
}

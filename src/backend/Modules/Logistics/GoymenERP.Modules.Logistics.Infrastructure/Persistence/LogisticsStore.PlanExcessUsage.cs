using System.Data;
using System.Globalization;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

public sealed partial class LogisticsStore : ILogisticsPlanExcessMutationStoreV1
{
    private async Task ValidatePlanExcessSnapshotAsync(IReadOnlyList<LoadingInstructionLineRow> lines,
        IReadOnlyList<LoadingShareRow> shares, CancellationToken token)
    {
        var ids = lines.Select(line => line.InstructionId).Distinct().ToArray();
        var approvals = await dbContext.PlanExcessExceptions.AsNoTracking().Where(row => ids.Contains(row.InstructionId) && row.Status == 2).ToArrayAsync(token);
        var uses = await dbContext.PlanExcessUsages.AsNoTracking().Where(row => ids.Contains(row.InstructionId)).ToArrayAsync(token);
        var cancelled = shares.Where(share => share.Kind == (int)LoadingShareKind.ShipmentCancelled)
            .Select(share => (share.InstructionId, share.ShareId)).ToHashSet();
        foreach (var line in lines)
        {
            var own = approvals.Where(row => row.InstructionId == line.InstructionId && row.LineId == line.LineId).ToArray();
            if (own.Sum(row => row.Quantity) != line.ApprovedPlanExcess) throw new InvalidOperationException("Approved exception capacity lacks its actual ledger.");
            var usage = uses.Where(use => use.InstructionId == line.InstructionId && use.LineId == line.LineId).ToArray();
            // A tolerated weighing excess needs no exception; only what is above it draws on the approved ledger.
            var planned = line.Instructed + line.ToleratedWeighingExcess;
            if (usage.Where(use => use.Kind == 1).Sum(use => use.Quantity) != Math.Max(0m, line.Loaded - planned)
                // A cancelled shipment's use stays as evidence and stays spent; it no longer counts as shipped.
                || usage.Where(use => use.Kind == 2 && !cancelled.Contains((use.InstructionId, use.ShareId)))
                    .Sum(use => use.Quantity) != Math.Max(0m, line.Shipped - planned))
                throw new InvalidOperationException("Actual plan excess usage does not reconcile its physical shares.");
            foreach (var use in usage)
                if (!own.Any(row => row.ExceptionId == use.ExceptionId) || !shares.Any(share => share.InstructionId == use.InstructionId
                    && share.LineId == use.LineId && share.ShareId == use.ShareId && share.Quantity >= use.Quantity
                    && (share.Kind == use.Kind || use.Kind == 2 && share.Kind == (int)LoadingShareKind.ShipmentCancelled)))
                    throw new InvalidOperationException("Plan excess usage lacks its actual approved exception and physical share.");
            foreach (var row in own)
            {
                var loaded = usage.Where(use => use.ExceptionId == row.ExceptionId && use.Kind == 1).Sum(use => use.Quantity);
                var shipped = usage.Where(use => use.ExceptionId == row.ExceptionId && use.Kind == 2).Sum(use => use.Quantity);
                if (loaded > row.Quantity || shipped > row.Quantity) throw new InvalidOperationException("Plan excess usage exceeds its independent approved cap.");
            }

            // An exception ships more than it loaded only for goods a cancelled shipment brought back.
            var spent = usage.Where(use => use.Kind == 2 && cancelled.Contains((use.InstructionId, use.ShareId))).Sum(use => use.Quantity);
            if (Carried(usage) > spent) throw new InvalidOperationException("Plan excess usage exceeds its independent approved cap.");
        }
    }
    /// <summary>What the line's exceptions ship beyond what they themselves loaded (goods back from a cancelled shipment).</summary>
    private static decimal Carried(IEnumerable<LogisticsPlanExcessUsageRow> usage) => usage.GroupBy(use => use.ExceptionId)
        .Sum(group => Math.Max(0m, group.Sum(use => use.Kind == 2 ? use.Quantity : -use.Quantity)));

    /// <summary>
    /// The line's plan excess as it can still be used. A cancelled shipment's use is spent for good: the goods it brought back
    /// ship again only on an exception approved after that cancellation.
    /// </summary>
    private async Task<PlanExcessLedger> ReadPlanExcessLedgerAsync(Guid companyId, Guid instructionId, Guid lineId, CancellationToken token)
    {
        var usage = await dbContext.PlanExcessUsages.AsNoTracking().Where(row => row.CompanyId == companyId
            && row.InstructionId == instructionId && row.LineId == lineId).ToArrayAsync(token);
        var cancellations = await (from share in dbContext.Shares.AsNoTracking()
                join cancellation in dbContext.ShipmentCancellations.AsNoTracking()
                    on new { share.CompanyId, share.InstructionId, ShipmentId = share.ShareId }
                    equals new { cancellation.CompanyId, cancellation.InstructionId, cancellation.ShipmentId }
                where share.CompanyId == companyId && share.InstructionId == instructionId && share.LineId == lineId
                    && share.Kind == (int)LoadingShareKind.ShipmentCancelled
                    && cancellation.Status == (int)ShipmentCancellationStatus.Approved
                select new { share.ShareId, cancellation.DecidedAtUtc })
            .ToListAsync(token);
        var ids = cancellations.Select(item => item.ShareId).ToHashSet();
        var spent = usage.Where(use => use.Kind == 2 && ids.Contains(use.ShareId)).Sum(use => use.Quantity);
        return new(usage, spent - Carried(usage), spent > 0m ? cancellations.Max(item => item.DecidedAtUtc) : null);
    }

    private sealed record PlanExcessLedger(IReadOnlyList<LogisticsPlanExcessUsageRow> Usage, decimal Returned,
        DateTimeOffset? CancelledAtUtc)
    {
        public decimal Loaded(Guid exceptionId) => Usage.Where(use => use.ExceptionId == exceptionId && use.Kind == 1).Sum(use => use.Quantity);
        public decimal Shipped(Guid exceptionId) => Usage.Where(use => use.ExceptionId == exceptionId && use.Kind == 2).Sum(use => use.Quantity);

        public decimal AvailableToLoad(LogisticsPlanExcessRow row) =>
            row.Quantity - Math.Max(Loaded(row.ExceptionId), Shipped(row.ExceptionId));

        public decimal AvailableToShip(LogisticsPlanExcessRow row, decimal returned) =>
            Math.Max(0m, Loaded(row.ExceptionId) - Shipped(row.ExceptionId))
            + (row.ApprovedAtUtc > CancelledAtUtc ? Math.Max(0m, Math.Min(returned, AvailableToLoad(row))) : 0m);
    }

    public Task<LogisticsStoreResult?> MutateWithPlanExcessAsync(LogisticsWriteEnvelope envelope, string hash, string command,
        Guid instructionId, Action<LoadingInstruction, DateTimeOffset> mutate, LogisticsMutationAudit audit,
        LogisticsOrderLineAggregateLoadLimit? loadLimit, LogisticsShipmentRiskGateFactsV1? risk,
        IReadOnlyDictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> selections, CancellationToken token) =>
        MutateInstructionCoreAsync(envelope, hash, command, instructionId, mutate, audit, loadLimit, risk, token, planExcessUses: selections);

    private async Task AppendPlanExcessUsesAsync(Guid companyId, LoadingInstruction instruction, IReadOnlyList<LoadingInstructionLineRow> prior,
        IReadOnlyList<LoadingShare> shares, IReadOnlyDictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?>? selections,
        string actor, string correlation, DateTimeOffset now, CancellationToken token)
    {
        if (selections is not null && selections.Any(pair => pair.Value is { Count: > 0 }
            && !shares.Any(share => share.LineId == pair.Key && share.Kind is LoadingShareKind.Loaded or LoadingShareKind.Shipped)))
            throw new LogisticsInstructionServiceException(422, "validation_failed");
        foreach (var share in shares.Where(share => share.Kind is LoadingShareKind.Loaded or LoadingShareKind.Shipped))
        {
            var old = prior.Single(line => line.LineId == share.LineId);
            var before = share.Kind == LoadingShareKind.Loaded ? old.Loaded : old.Shipped;
            // The line after this command: a load may just have added its tolerated excess.
            var planned = old.Instructed + instruction.Lines.Single(line => line.Id == share.LineId).ToleratedWeighingExcessQuantity.Value;
            var required = Math.Max(0m, before + share.Quantity.Value - planned) - Math.Max(0m, before - planned);
            var uses = selections?.GetValueOrDefault(share.LineId);
            if (required == 0m && uses is null or { Count: 0 }) continue;
            // No approval named is "approval required", on whichever transaction the command runs.
            if (uses is null or { Count: 0 }) throw new LogisticsInstructionServiceException(409, LogisticsPlanExcessV1.ApprovalRequired);
            if (dbContext.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
                throw new LogisticsInstructionServiceException(503, LogisticsPlanExcessV1.Unavailable);
            if (uses is null || uses.Count is < 1 or > 500 || uses.Any(use => use is null)
                || uses.Select(use => use.ExceptionId).Distinct().Count() != uses.Count)
                throw new LogisticsInstructionServiceException(409, LogisticsPlanExcessV1.ApprovalRequired);
            var ledger = await ReadPlanExcessLedgerAsync(companyId, instruction.Id, share.LineId, token);
            var returned = ledger.Returned;
            decimal total = 0m;
            foreach (var use in uses)
            {
                if (use.ExceptionId == Guid.Empty || !long.TryParse(use.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                    || version != 2 || use.ExpectedVersion != "2" || !decimal.TryParse(use.Quantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                    || amount <= 0m || amount >= ColumnBound || old.UnitIsKilogram && decimal.Round(amount, 3) != amount
                    || !old.UnitIsKilogram && decimal.Truncate(amount) != amount)
                    throw new LogisticsInstructionServiceException(422, "validation_failed");
                var exception = await dbContext.PlanExcessExceptions.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == companyId
                    && row.ExceptionId == use.ExceptionId && row.InstructionId == instruction.Id && row.LineId == share.LineId, token);
                if (exception is not { Status: 2, Version: 2 } || exception.ApprovedBy is null || exception.ApprovedAtUtc is null)
                    throw new LogisticsInstructionServiceException(409, LogisticsPlanExcessV1.ApprovalRequired);
                var available = share.Kind == LoadingShareKind.Loaded ? ledger.AvailableToLoad(exception) : ledger.AvailableToShip(exception, returned);
                // Returned goods taken by one exception are not offered to the next one of this command.
                if (share.Kind == LoadingShareKind.Shipped)
                    returned -= Math.Max(0m, amount - Math.Max(0m, ledger.Loaded(use.ExceptionId) - ledger.Shipped(use.ExceptionId)));
                if (amount > available) throw new LogisticsInstructionServiceException(409, LogisticsPlanExcessV1.Conflict);
                total = checked(total + amount);
                dbContext.PlanExcessUsages.Add(new() { CompanyId = companyId, ExceptionId = exception.ExceptionId,
                    InstructionId = instruction.Id, LineId = share.LineId, ShareId = share.ShareId,
                    Kind = share.Kind == LoadingShareKind.Loaded ? 1 : 2, Quantity = amount,
                    ActorId = actor, CorrelationId = correlation, RecordedAtUtc = now });
            }
            if (total != required) throw new LogisticsInstructionServiceException(409, LogisticsPlanExcessV1.Conflict);
        }
    }
}

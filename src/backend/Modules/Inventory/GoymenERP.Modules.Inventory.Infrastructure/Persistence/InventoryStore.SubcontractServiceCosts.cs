using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Classes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingOutputClassesV1;
using Codes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingCodesV1;
using CostStatuses = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingCostStatusesV1;
using Statuses = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingStatusesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// URT-D131: goods that came back carry the cost of their material in the average from the day they are here. The invoiced service is linked to
/// the return once and stays beside it: it enters no average, no stamp and no event about the value of the stock.
/// </summary>
public sealed partial class InventoryStore
{
    internal const string LinkSubcontractServiceCommand = "inventory.subcontract-processing.service-cost.v1";

    public async Task<InventorySubcontractServiceCostResultV1> LinkSubcontractServiceCostAsync(LinkInventorySubcontractServiceCostV1 request,
        Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(calculate);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireServiceCostCall(request, metadata);
        if (lossDecisionAuditWriter is null || dbContext.Database.CurrentTransaction is not null || lossDecisionAuditWriter.HasPendingDrafts)
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await LockPhysicalValidationAsync(cancellationToken);
            var payloadHash = GenealogyPayloadHash(request);
            if (await SubcontractReplayAsync(LinkSubcontractServiceCommand, payloadHash, metadata, freshAuthorityFence, cancellationToken) is { } prior)
                return new(request.SubcontractOrderId, request.ProcessingIds, true, prior.CorrelationId);
            var plan = await ServiceCostPlanAsync(request, cancellationToken);
            var now = timeProvider.GetUtcNow();
            var reason = string.Join(", ", plan.Invoices.Select(invoice => $"{invoice.InvoiceDate:yyyy-MM-dd} / {invoice.LineNo}"));
            // A material that had no price on the day of the return is tried again; the service never stands on goods without a cost.
            foreach (var processing in plan.Returns)
                if (await StageSubcontractMaterialCostAsync(processing, await SubcontractLinesAsync(processing.Id, cancellationToken), calculate, reason, metadata,
                        cancellationToken) is { } missing) throw TransferError(missing == InventoryTransferCodesV1.Unavailable ? 503 : 409, missing);

            dbContext.SubcontractProcessingServices.AddRange(plan.Shares.Select(share => new SubcontractProcessingServiceRow
            {
                CompanyId = companyContext.CompanyId, InvoiceLineId = share.InvoiceLineId, SubcontractOrderId = request.SubcontractOrderId, PartNumber = share.PartNumber,
                ProcessingId = share.ProcessingId, ShareTl = share.ShareTl, LinkedBy = metadata.ActorId.Trim(), LinkedAtUtc = now,
                CorrelationId = metadata.CorrelationId.Trim(),
            }));
            AddSubcontractCommand(LinkSubcontractServiceCommand, payloadHash, request.SubcontractOrderId, JsonSerializer.Serialize(request, Json), metadata);
            foreach (var item in plan.Returns)
                Audit(metadata, companyContext.CompanyId, SubcontractProcessingEntityType, item.Id, "inventory.subcontract-processing.service-cost-linked.v1",
                    "LinkServiceCost", versionBefore: null, versionAfter: null, "{}",
                    JsonSerializer.Serialize(plan.Shares.Where(share => share.ProcessingId == item.Id), Json), reason);
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await lossDecisionAuditWriter.WritePendingAsync(transaction.GetDbTransaction(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(request.SubcontractOrderId, request.ProcessingIds, false, metadata.CorrelationId);
        }
        catch (InventoryManufacturingCostGenerationException exception)
        {
            throw SubcontractCostRefusal(exception);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception);
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private void RequireServiceCostCall(LinkInventorySubcontractServiceCostV1 request, InventoryCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireTransferCall(metadata);
        if (request.SubcontractOrderId == Guid.Empty || !IsChoice(request.InvoiceLineIds) || !IsChoice(request.ProcessingIds))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);

        static bool IsChoice(IReadOnlyList<Guid>? ids) => ids is { Count: > 0 and <= InventorySubcontractProcessingApiV1.MaximumInputs }
            && ids.Distinct().Count() == ids.Count && !ids.Contains(Guid.Empty);
    }

    private async Task<ServiceCostPlan> ServiceCostPlanAsync(LinkInventorySubcontractServiceCostV1 request, CancellationToken cancellationToken)
    {
        var processings = await dbContext.SubcontractProcessings.AsNoTracking().Where(row => request.ProcessingIds.Contains(row.Id)
            && row.SubcontractOrderId == request.SubcontractOrderId).ToDictionaryAsync(row => row.Id, cancellationToken);
        if (processings.Count != request.ProcessingIds.Count) throw TransferError(404, Codes.NotFound);
        if (processings.Values.Any(row => row.Status != Statuses.Recorded)) throw TransferError(409, Codes.StateConflict);
        if (await OpenServiceShares().AnyAsync(row => request.ProcessingIds.Contains(row.ProcessingId), cancellationToken))
            throw TransferError(409, Codes.CostAlreadyRecorded);
        var invoices = await OpenServiceInvoiceLines(request.SubcontractOrderId).Where(row => !row.IsShared && row.NetTl > 0m
            && request.InvoiceLineIds.Contains(row.InvoiceLineId)).ToDictionaryAsync(row => row.InvoiceLineId, cancellationToken);
        if (invoices.Count != request.InvoiceLineIds.Count
            || await dbContext.SubcontractProcessingServices.AnyAsync(row => request.InvoiceLineIds.Contains(row.InvoiceLineId), cancellationToken))
            throw TransferError(409, Codes.ServiceInvoiceNotAvailable);

        // ASSUMPTION-KLND123-1: the goods that were accepted, without scrap and loss.
        var weights = request.ProcessingIds.Select(id => processings[id].OutputKg).ToArray();
        var shares = request.InvoiceLineIds.SelectMany(line => InventorySubcontractServiceSharesV1.Split(invoices[line].NetTl, weights)
            .Select((share, index) => new ServiceShare(line, index + 1, request.ProcessingIds[index], share))).ToArray();
        return new([.. request.ProcessingIds.Select(id => processings[id])], shares, [.. request.InvoiceLineIds.Select(line => invoices[line])]);
    }

    /// <summary>Puts the material's cost on the goods, once. Null: it is there; otherwise the code of what is missing.</summary>
    private async Task<string?> StageSubcontractMaterialCostAsync(SubcontractProcessingRow processing, IReadOnlyList<SubcontractProcessingLineRow> lines,
        Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, string reason, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (await ActiveSubcontractCostAsync(processing.Id, cancellationToken) is not null) return null;
        if (lossDecisionAuditWriter is null) return InventoryTransferCodesV1.Unavailable;
        var read = await SubcontractCostSourceAsync(processing.Id, cancellationToken);
        if (read.Issues.Any(issue => issue.Tl is not { Status: InventoryMovementCostStampStatusV1.Known, UnitCostPerKg: > 0m })) return Codes.MaterialCostMissing;
        var input = new InventorySubcontractCostInputV1(processing.ReceivedOn,
            [.. read.Issues.OrderBy(issue => issue.MovementId).Select(issue => new InventorySubcontractCostMaterialV1(issue.MovementId, issue.QuantityKg, issue.Tl.UnitCostPerKg!.Value))],
            [.. lines.Where(line => !IsInput(line)).Select(line => new InventorySubcontractCostOutputV1(line.LabelId, line.LabelCode, line.OutputClass, line.QuantityKg))],
            processing.LossKg);
        var answer = await calculate(input, cancellationToken);
        if (answer.Outcome != InventorySubcontractCostOutcomeV1.Calculated)
            return answer.Outcome switch
            {
                InventorySubcontractCostOutcomeV1.ScrapPriceMissing => Codes.ScrapPriceMissing,
                InventorySubcontractCostOutcomeV1.NotCalculable => Codes.CostNotCalculable,
                _ => InventoryTransferCodesV1.Unavailable,
            };
        var costs = (answer.Lines ?? []).ToDictionary(line => line.LabelId);
        if (answer is not { InputTotalTl: { } total, CalculatorVersion: { } calculator }
            || !costs.Keys.ToHashSet().SetEquals(input.Outputs.Select(output => output.LabelId))) return InventoryTransferCodesV1.Unavailable;
        await using var participant = await SubcontractCostParticipantAsync(cancellationToken);
        await participant.StageAsync(new InventoryManufacturingCostGenerationCommandV1(companyContext.CompanyId, processing.Id, Guid.NewGuid(), "0",
            SubcontractProcessingVersion, InventoryManufacturingCostGenerationStateV1.Recognized,
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input, Json))).ToLowerInvariant(), calculator,
            JsonSerializer.Serialize(new { source = "subcontract-processing", input, answer }, Json),
            [.. read.Outputs.Select(output => new InventoryManufacturingCostGenerationOutputV1(output.FactId, output.ReceiptMovementId, output.LabelId,
                output.DeclaredQuantityKg, costs[output.LabelId].TlPerKg, null, costs[output.LabelId].TlAmount))], reason, timeProvider.GetUtcNow(),
            new InventoryManufacturingCostTotalsV1(total, processing.LossKg, [.. costs.Values.Where(line => line.SeparateScrapExpenseTl is not null)
                .Select(line => new InventoryManufacturingSeparateScrapExpenseV1(line.LabelId, line.SeparateScrapExpenseTl!.Value))])),
            metadata with { IdempotencyKey = $"subcontract-processing:{processing.Id:N}:cost" }, cancellationToken);
        return null;
    }

    private async Task ReverseSubcontractMaterialCostAsync(Guid processingId, string reason, InventoryCommandMetadata metadata, DateTimeOffset occurredAt,
        CancellationToken cancellationToken)
    {
        if (await ActiveSubcontractCostAsync(processingId, cancellationToken) is not { } recorded) return;
        if (lossDecisionAuditWriter is null) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        await using var participant = await SubcontractCostParticipantAsync(cancellationToken);
        await participant.ReverseAsync(new(companyContext.CompanyId, processingId, recorded.GenerationId, recorded.GenerationVersion, SubcontractProcessingVersion,
            reason, occurredAt), metadata with { IdempotencyKey = $"subcontract-processing:{processingId:N}:undo-cost" }, cancellationToken);
    }

    private Task<IInventoryManufacturingCostGenerationParticipantV1> SubcontractCostParticipantAsync(CancellationToken cancellationToken) =>
        InventoryManufacturingCostGenerationParticipant.EnlistAsync(dbContext.Database.GetDbConnection(),
            dbContext.Database.CurrentTransaction!.GetDbTransaction(), companyContext.CompanyId, auditEvents, lossDecisionAuditWriter!, cancellationToken, timeProvider);

    private async Task<InventoryManufacturingCostGenerationResultV1?> ActiveSubcontractCostAsync(Guid processingId, CancellationToken cancellationToken) =>
        await dbContext.ManufacturingCostGenerations.AsNoTracking().Where(generation => generation.ManufacturingOrderId == processingId
            && generation.State == (int)InventoryManufacturingCostGenerationStateV1.Recognized).Select(generation => generation.LastResultJson)
            .SingleOrDefaultAsync(cancellationToken) is { } json ? JsonSerializer.Deserialize<InventoryManufacturingCostGenerationResultV1>(json, Json) : null;

    private static InventoryTransferException SubcontractCostRefusal(InventoryManufacturingCostGenerationException exception) => exception.Code switch
    {
        "inventory_manufacturing_cost_transfer_source_unreadable" or "inventory_manufacturing_cost_physical_source_unreadable" =>
            TransferError(409, Codes.GoodsOnTheWay, exception),
        _ when exception.Status == 409 => TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception),
        _ => TransferError(503, InventoryTransferCodesV1.Unavailable, exception),
    };

    private async Task<InventoryManufacturingCostReadV1> SubcontractCostSourceAsync(Guid processingId, CancellationToken cancellationToken)
    {
        var read = await new InventoryManufacturingCostReadPort(dbContext, companyContext).GetAsync(companyContext.CompanyId, processingId, cancellationToken);
        return read.Outcome == InventoryManufacturingCostReadOutcomeV1.Available && read.Issues.Count > 0 ? read
            : throw TransferError(503, InventoryTransferCodesV1.Unavailable);
    }

    /// <summary>A share of a cancelled invoice is none any more: the return waits for its service again.</summary>
    private IQueryable<SubcontractProcessingServiceRow> OpenServiceShares() => SubcontractServiceShares.Open(dbContext);

    /// <summary>A cancelled invoice charges nothing any more.</summary>
    private IQueryable<SubcontractServiceInvoiceLineRow> OpenServiceInvoiceLines(Guid orderId) => dbContext.SubcontractServiceInvoiceLines.AsNoTracking()
        .Where(row => row.SubcontractOrderId == orderId && !dbContext.PurchaseInvoiceCostReversals.Any(reversal => reversal.SourceEventId == row.SourceEventId));

    private async Task<IReadOnlyList<InventorySubcontractServiceInvoiceLineV1>> ServiceInvoicesAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var rows = await OpenServiceInvoiceLines(orderId).OrderBy(row => row.InvoiceDate).ThenBy(row => row.InvoiceId).ThenBy(row => row.LineNo)
            .Select(row => new { Row = row, Linked = dbContext.SubcontractProcessingServices.Any(service => service.InvoiceLineId == row.InvoiceLineId) })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(item => new InventorySubcontractServiceInvoiceLineV1(item.Row.InvoiceLineId, item.Row.InvoiceId, item.Row.LineNo, item.Row.InvoiceDate,
            Lira(item.Row.NetTl), item.Row.IsShared, item.Linked))];
    }

    private async Task<InventorySubcontractProcessingCostV1> SubcontractProcessingCostAsync(SubcontractProcessingRow row,
        IReadOnlyList<SubcontractProcessingLineRow> lines, CancellationToken cancellationToken)
    {
        var issues = (await SubcontractCostSourceAsync(row.Id, cancellationToken)).Issues;
        decimal? material = issues.All(issue => issue.Tl.Status == InventoryMovementCostStampStatusV1.Known)
            ? issues.Sum(issue => issue.Tl.UnitCostPerKg!.Value * issue.QuantityKg) : null;
        var goods = lines.Where(line => !IsInput(line) && line.OutputClass != Classes.Scrap).Select(line => line.LabelId).ToArray();
        var stock = (await ActiveSubcontractCostAsync(row.Id, cancellationToken))?.Outputs.First(output => output.LabelId == goods[0]).TlUnitCostPerKg;
        // ALS-D176: a price of the material that came after the return is with the goods too, though the return's own record keeps the first one.
        var late = LateDifferencePlacer.Amount(await dbContext.LateDifferenceEntries.AsNoTracking().Where(entry => entry.ManufacturingOrderId == row.Id
            && entry.GenerationId != null).ToListAsync(cancellationToken)).Round(2) * -1m;
        material += late;
        stock += late / row.OutputKg;
        var shares = await OpenServiceShares().Where(share => share.ProcessingId == row.Id).Select(share => share.ShareTl).ToListAsync(cancellationToken);
        var service = shares.Count > 0 ? shares.Sum() : (decimal?)null;
        return new(stock is null ? CostStatuses.MaterialCostMissing : service is null ? CostStatuses.WaitingService : CostStatuses.Recorded,
            material is null ? null : Lira(material.Value), material is null ? null : UnitLira(material.Value / row.InputKg), stock is null ? null : UnitLira(stock.Value),
            service is null ? null : new(Lira(service.Value), UnitLira(service.Value / row.OutputKg),
                await SubcontractServiceShares.SplitAsync(dbContext, companyContext.CompanyId, goods, service.Value, row.OutputKg, cancellationToken)),
            stock is null || service is null ? null : UnitLira(stock.Value + service.Value / row.OutputKg));
    }

    private static string Lira(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    private static string UnitLira(decimal amount) => decimal.Round(amount, 4, MidpointRounding.AwayFromZero).ToString("0.00##", CultureInfo.InvariantCulture);

    private sealed record ServiceShare(Guid InvoiceLineId, int PartNumber, Guid ProcessingId, decimal ShareTl);

    private sealed record ServiceCostPlan(IReadOnlyList<SubcontractProcessingRow> Returns, IReadOnlyList<ServiceShare> Shares,
        IReadOnlyList<SubcontractServiceInvoiceLineRow> Invoices);
}

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Api = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingApiV1;
using Classes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingOutputClassesV1;
using Codes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingCodesV1;
using Realization = GoymenERP.Modules.Inventory.Application.InventoryManufacturingRealizationCodesV1;
using Statuses = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingStatusesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// URT-D127: goods a subcontractor made of ours. The movements are those of production, under the return's own id instead of an order's; the
/// material leaves the subcontractor's place and the goods enter ours.
/// </summary>
public sealed partial class InventoryStore : IInventorySubcontractProcessingStoreV1
{
    internal const string RecordSubcontractProcessingCommand = "inventory.subcontract-processing.record.v1";
    internal const string DecideSubcontractProcessingCommand = "inventory.subcontract-processing.decide.v1";
    internal const string ReverseSubcontractProcessingCommand = "inventory.subcontract-processing.reverse.v1";
    private const string SubcontractProcessingEntityType = "Inventory.SubcontractProcessing";
    /// <summary>A return has no versions of its own order; its movements name the first and only one.</summary>
    private const string SubcontractProcessingVersion = "1";

    public Task<InventorySubcontractProcessingResultV1> RecordSubcontractProcessingAsync(RecordInventorySubcontractProcessingV1 request,
        InventorySubcontractProcessingFactsV1 facts, Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(facts);
        var (processing, lines) = SubcontractProcessingOf(request, facts, metadata);
        return SubcontractProcessingCommandAsync(RecordSubcontractProcessingCommand, processing.Id, request, withCost, metadata, freshAuthorityFence, async token =>
        {
            if (await dbContext.SubcontractProcessings.AnyAsync(row => row.Id == processing.Id, token))
                throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
            if (await dbContext.SubcontractProcessings.AnyAsync(row => row.SubcontractOrderId == processing.SubcontractOrderId
                    && row.DocumentNumber == processing.DocumentNumber && (row.Status == Statuses.Pending || row.Status == Statuses.Recorded), token))
                throw TransferError(409, Codes.DocumentAlreadyRecorded);
            var materials = await RequireSubcontractMaterialsAsync(processing.SubcontractOrderId, [.. lines.Where(IsInput)], token);
            processing.SubcontractorPartyId = materials[lines[0].LabelId].SubcontractorPartyId;
            foreach (var (line, input) in lines.Where(IsInput).Zip(request.Inputs))
            {
                var material = materials[line.LabelId];
                if (material.LabelVersion != input.ExpectedLabelVersion) throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
                (line.LabelCode, line.ProductId) = (material.LabelCode, material.ProductId);
            }

            var codes = lines.Where(line => !IsInput(line)).Select(line => line.LabelCode).ToArray();
            if (await dbContext.Labels.AnyAsync(row => codes.Contains(row.Code), token)) throw TransferError(409, Codes.LabelCodeTaken);
            dbContext.SubcontractProcessings.Add(processing);
            dbContext.SubcontractProcessingLines.AddRange(lines);
            if (processing.Status == Statuses.Recorded) await PostSubcontractProcessingAsync(processing, lines, calculate, metadata, token);
            return ("Record", "inventory.subcontract-processing.recorded.v1", processing.LossReason ?? processing.DocumentNumber);
        }, cancellationToken);
    }

    public async Task<Guid?> ReadWaitingSubcontractLocationAsync(Guid processingId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        return await dbContext.SubcontractProcessings.AsNoTracking().Where(row => row.Id == processingId && row.Status == Statuses.Pending)
            .Select(row => (Guid?)row.LocationId).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<InventorySubcontractProcessingResultV1> DecideSubcontractProcessingAsync(Guid processingId, DecideInventorySubcontractProcessingV1 request,
        Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = SubcontractReason(request.Reason);
        return SubcontractProcessingCommandAsync(DecideSubcontractProcessingCommand, processingId, request, withCost, metadata, freshAuthorityFence, async token =>
        {
            var processing = await SubcontractProcessingAsync(processingId, token);
            if (processing.Status != Statuses.Pending) throw TransferError(409, Codes.StateConflict);
            if (string.Equals(processing.RecordedBy.Trim(), metadata.ActorId.Trim(), StringComparison.OrdinalIgnoreCase))
                throw TransferError(409, Codes.SamePerson);
            Close(processing, request.Approve ? Statuses.Recorded : Statuses.Rejected, reason, metadata);
            if (request.Approve)
            {
                var lines = await SubcontractLinesAsync(processingId, token);
                await RequireSubcontractMaterialsAsync(processing.SubcontractOrderId, [.. lines.Where(IsInput)], token);
                await PostSubcontractProcessingAsync(processing, lines, calculate, metadata, token);
            }

            return request.Approve ? ("Approve", "inventory.subcontract-processing.approved.v1", reason)
                : ("Reject", "inventory.subcontract-processing.rejected.v1", reason);
        }, cancellationToken);
    }

    public Task<InventorySubcontractProcessingResultV1> ReverseSubcontractProcessingAsync(Guid processingId, ReverseInventorySubcontractProcessingV1 request,
        bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = SubcontractReason(request.Reason);
        return SubcontractProcessingCommandAsync(ReverseSubcontractProcessingCommand, processingId, request, withCost, metadata, freshAuthorityFence, async token =>
        {
            var processing = await SubcontractProcessingAsync(processingId, token);
            if (processing.Status is not (Statuses.Pending or Statuses.Recorded)) throw TransferError(409, Codes.StateConflict);
            if (await OpenServiceShares().AnyAsync(row => row.ProcessingId == processingId, token))
                throw TransferError(409, Codes.CostAlreadyRecorded);
            if (processing.Status == Statuses.Recorded)
                await TakeBackSubcontractProcessingAsync(processing, await SubcontractLinesAsync(processingId, token), reason, metadata, token);
            Close(processing, Statuses.Reversed, reason, metadata);
            return ("Reverse", "inventory.subcontract-processing.reversed.v1", reason);
        }, cancellationToken);
    }

    public async Task<InventorySubcontractProcessingsV1> ReadSubcontractProcessingsAsync(Guid subcontractOrderId, string actorId, bool withCost,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (subcontractOrderId == Guid.Empty) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        var held = await HeldSubcontractMaterialAsync(subcontractOrderId, cancellationToken);
        var views = await SubcontractProcessingViewsAsync(dbContext.SubcontractProcessings.Where(row => row.SubcontractOrderId == subcontractOrderId), actorId, withCost, cancellationToken);
        return new(subcontractOrderId, held.Materials, held.HasOther, views, withCost ? await ServiceInvoicesAsync(subcontractOrderId, cancellationToken) : null);
    }

    public async Task<InventorySubcontractProcessingsWaitingV1> ReadWaitingSubcontractProcessingsAsync(string actorId, bool withCost,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        return new(await SubcontractProcessingViewsAsync(
            dbContext.SubcontractProcessings.Where(row => row.Status == InventorySubcontractProcessingStatusesV1.Pending), actorId, withCost, cancellationToken));
    }

    private async Task<List<InventorySubcontractProcessingViewV1>> SubcontractProcessingViewsAsync(
        IQueryable<SubcontractProcessingRow> which, string actorId, bool withCost, CancellationToken cancellationToken)
    {
        var processings = await which.AsNoTracking()
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.Id).ToListAsync(cancellationToken);
        var views = new List<InventorySubcontractProcessingViewV1>();
        foreach (var processing in processings)
            views.Add(await SubcontractProcessingViewAsync(processing, await SubcontractLinesAsync(processing.Id, cancellationToken), actorId, withCost, cancellationToken));
        return views;
    }

    /// <summary>One transaction under the company's stock lock: a second record of the same material always sees the first.</summary>
    private async Task<InventorySubcontractProcessingResultV1> SubcontractProcessingCommandAsync(string command, Guid processingId, object request,
        bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        Func<CancellationToken, Task<(string Operation, string EventType, string Reason)>> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        if (processingId == Guid.Empty) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        try
        {
            return await WithinPhysicalValidationTransactionAsync(async () =>
            {
                await LockPhysicalValidationAsync(cancellationToken);
                var payloadHash = GenealogyPayloadHash(new { processingId, request });
                if (await SubcontractReplayAsync(command, payloadHash, metadata, freshAuthorityFence, cancellationToken) is { } prior)
                {
                    var stored = await dbContext.SubcontractProcessings.AsNoTracking().SingleAsync(row => row.Id == prior.TargetId, cancellationToken);
                    return new InventorySubcontractProcessingResultV1(await SubcontractProcessingViewAsync(stored,
                        await SubcontractLinesAsync(stored.Id, cancellationToken), metadata.ActorId, withCost, cancellationToken), true, prior.CorrelationId);
                }

                var before = await dbContext.SubcontractProcessings.AsNoTracking().Where(row => row.Id == processingId).Select(row => row.Status)
                    .SingleOrDefaultAsync(cancellationToken);
                var (operation, eventType, reason) = await change(cancellationToken);
                var processing = dbContext.SubcontractProcessings.Local.Single(row => row.Id == processingId);
                // What the audit keeps has no cost in it: the reader of the audit may not be a reader of costs.
                var after = JsonSerializer.Serialize(processing, Json);
                AddSubcontractCommand(command, payloadHash, processingId, JsonSerializer.Serialize(new { processingId, processing.Status }, Json), metadata);
                Audit(metadata, companyContext.CompanyId, SubcontractProcessingEntityType, processingId, eventType, operation,
                    versionBefore: null, versionAfter: null, JsonSerializer.Serialize(new { Status = before }, Json), after, reason);
                await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                return new InventorySubcontractProcessingResultV1(await SubcontractProcessingViewAsync(processing,
                    await SubcontractLinesAsync(processingId, cancellationToken), metadata.ActorId, withCost, cancellationToken), false, metadata.CorrelationId);
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (InventoryManufacturingRealizationException exception)
        {
            throw SubcontractRefusal(exception);
        }
        catch (InventoryManufacturingCostGenerationException exception)
        {
            throw exception.Status == 409 && command == ReverseSubcontractProcessingCommand
                ? TransferError(409, Codes.GoodsUsed, exception) : SubcontractCostRefusal(exception);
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

    private async Task<InventoryCommandRow?> SubcontractReplayAsync(string command, string payloadHash, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task>? freshAuthorityFence, CancellationToken cancellationToken)
    {
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash,
            cancellationToken);
        if (prior is null) return null;
        if (freshAuthorityFence is not null) await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        return prior.PayloadHash == payloadHash && string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal)
            ? prior : throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
    }

    private void AddSubcontractCommand(string command, string payloadHash, Guid targetId, string resultJson, InventoryCommandMetadata metadata) =>
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyContext.CompanyId, CommandName = command, IdempotencyKeyHash = GenealogyHash(metadata.IdempotencyKey.Trim()),
            ActorId = metadata.ActorId, PayloadHash = payloadHash, TargetId = targetId, ResultJson = resultJson, CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private (SubcontractProcessingRow Processing, IReadOnlyList<SubcontractProcessingLineRow> Lines) SubcontractProcessingOf(
        RecordInventorySubcontractProcessingV1 request, InventorySubcontractProcessingFactsV1 facts, InventoryCommandMetadata metadata)
    {
        RequireResolvedCompany();
        var now = timeProvider.GetUtcNow();
        if (!InventorySubcontractProcessingRequestV1.IsWellFormed(request, InventoryBusinessDays.DayOf(now)))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        var companyId = companyContext.CompanyId;
        var lines = new List<SubcontractProcessingLineRow>();
        foreach (var input in request.Inputs)
            lines.Add(new SubcontractProcessingLineRow
            {
                CompanyId = companyId, LineId = Guid.NewGuid(), ProcessingId = request.ProcessingId, LineNumber = lines.Count + 1,
                OutputClass = SubcontractProcessingLineRow.Input, LabelId = input.LabelId, QuantityKg = SubcontractKilograms(input.QuantityKg),
                PieceCount = input.PieceCount,
            });
        foreach (var output in request.Outputs)
        {
            var product = facts.Products.GetValueOrDefault(output.ProductId) ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            lines.Add(new SubcontractProcessingLineRow
            {
                CompanyId = companyId, LineId = Guid.NewGuid(), ProcessingId = request.ProcessingId, LineNumber = lines.Count + 1,
                OutputClass = output.OutputClass, LabelId = Guid.NewGuid(), LabelCode = output.LabelCode.Trim(), ProductId = output.ProductId,
                QuantityKg = SubcontractKilograms(output.QuantityKg), PieceCount = output.PieceCount, ProductVersion = output.ProductVersion,
                HeatNumber = Text(output.HeatNumber), CoilNumber = Text(output.CoilNumber), AccountClass = output.AccountClass,
                ProductCode = product.Code, ProductName = product.Name,
            });
        }

        var inputKg = Sum(IsInput);
        var scrapKg = Sum(line => line.OutputClass == Classes.Scrap);
        var outputKg = Sum(line => !IsInput(line)) - scrapKg;
        var lossKg = SubcontractKilograms(request.LossKg, allowZero: true);
        if (inputKg != outputKg + scrapKg + lossKg) throw TransferError(409, Codes.KilogramsNotBalanced);
        if (outputKg <= 0m || (lossKg > 0m) != (request.LossReason is not null)) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        return (new SubcontractProcessingRow
        {
            Id = request.ProcessingId, CompanyId = companyId, SubcontractOrderId = request.SubcontractOrderId, DocumentNumber = request.DocumentNumber.Trim(),
            ReceivedOn = request.ReceivedOn, LocationId = request.LocationId, InputKg = inputKg, OutputKg = outputKg, ScrapKg = scrapKg, LossKg = lossKg,
            LossReason = request.LossReason is null ? null : SubcontractReason(request.LossReason), Process = request.Process,
            TolerancePercent = facts.TolerancePercent, ToleranceSource = facts.ToleranceSource,
            // URT-D6: the tolerance itself is still inside it.
            Status = lossKg * 100m <= facts.TolerancePercent * inputKg ? Statuses.Recorded : Statuses.Pending,
            RecordedBy = metadata.ActorId.Trim(), RecordedAtUtc = now, CorrelationId = metadata.CorrelationId.Trim(),
        }, lines);

        decimal Sum(Func<SubcontractProcessingLineRow, bool> which) => lines.Where(which).Sum(line => line.QuantityKg);
        static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static bool IsInput(SubcontractProcessingLineRow line) => line.OutputClass == SubcontractProcessingLineRow.Input;

    private static decimal SubcontractKilograms(string text, bool allowZero = false)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value < 0m || !allowZero && value == 0m)
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        try
        {
            return Kilograms.Of(value).Value;
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed, exception);
        }
    }

    private static string SubcontractReason(string? reason) =>
        InventorySubcontractProcessingRequestV1.IsReason(reason) ? reason!.Trim() : throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);

    private void Close(SubcontractProcessingRow processing, string status, string reason, InventoryCommandMetadata metadata) =>
        (processing.Status, processing.ClosingReason, processing.ClosedBy, processing.ClosedAtUtc) =
            (status, reason, metadata.ActorId.Trim(), timeProvider.GetUtcNow());

    private async Task<SubcontractProcessingRow> SubcontractProcessingAsync(Guid processingId, CancellationToken cancellationToken) =>
        await dbContext.SubcontractProcessings.SingleOrDefaultAsync(row => row.Id == processingId, cancellationToken)
        ?? throw TransferError(404, Codes.NotFound);

    private async Task<IReadOnlyList<SubcontractProcessingLineRow>> SubcontractLinesAsync(Guid processingId, CancellationToken cancellationToken) =>
        await dbContext.SubcontractProcessingLines.AsNoTracking().Where(row => row.ProcessingId == processingId).OrderBy(row => row.LineNumber)
            .ToListAsync(cancellationToken);

    private async Task<(IReadOnlyList<InventorySubcontractProcessingMaterialV1> Materials, bool HasOther)> HeldSubcontractMaterialAsync(Guid orderId,
        CancellationToken cancellationToken)
    {
        var answer = await new SubcontractCoilExcessReader(dbContext, companyContext).ReadUnreturnedAsync(companyContext.CompanyId, orderId, cancellationToken);
        if (answer.Outcome == UnreturnedSubcontractMaterialOutcomeV1.Unavailable) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var all = answer.Items ?? [];
        var ours = all.Where(item => item.Place == UnreturnedSubcontractMaterialPlaceV1.AtSubcontractor && item.OwnerKind == nameof(StockPartyKind.Company)
            && !item.SharedWithOtherSource && item.QuantityKg is not null).ToArray();
        var ids = ours.Select(item => item.LabelId).ToArray();
        var labels = await dbContext.Labels.AsNoTracking().Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Version, cancellationToken);
        var pieces = (await dbContext.Balances.AsNoTracking().Where(row => ids.Contains(row.LabelId) && row.QuantityKg > 0m
                && row.CustodianKind == (int)StockPartyKind.Counterparty).Select(row => new { row.LabelId, row.PieceCount }).ToListAsync(cancellationToken))
            .GroupBy(row => row.LabelId).ToDictionary(group => group.Key, group => group.Sum(row => row.PieceCount));
        return ([.. ours.Select(item => new InventorySubcontractProcessingMaterialV1(item.LabelId, item.LabelCode,
            labels[item.LabelId].ToString(CultureInfo.InvariantCulture), item.ProductId, item.SubcontractorPartyId, item.QuantityKg!,
            pieces.GetValueOrDefault(item.LabelId) is > 0 and var count ? count : null))], ours.Length != all.Count);
    }

    private async Task<IReadOnlyDictionary<Guid, InventorySubcontractProcessingMaterialV1>> RequireSubcontractMaterialsAsync(Guid orderId,
        IReadOnlyList<SubcontractProcessingLineRow> inputs, CancellationToken cancellationToken)
    {
        var held = (await HeldSubcontractMaterialAsync(orderId, cancellationToken)).Materials.ToLookup(item => item.LabelId);
        var chosen = new Dictionary<Guid, InventorySubcontractProcessingMaterialV1>();
        foreach (var input in inputs)
        {
            if (held[input.LabelId].ToArray() is not [{ } material]) throw TransferError(409, Codes.MaterialNotAvailable);
            if (input.QuantityKg > decimal.Parse(material.QuantityKg, CultureInfo.InvariantCulture)) throw TransferError(409, Codes.MaterialNotEnough);
            chosen.Add(input.LabelId, material);
        }

        return chosen.Values.Select(item => item.SubcontractorPartyId).Distinct().Count() == 1 ? chosen
            : throw TransferError(409, Codes.SeveralSubcontractors);
    }

    /// <summary>All material goes in first, so every output descends from every label.</summary>
    private async Task PostSubcontractProcessingAsync(SubcontractProcessingRow processing, IReadOnlyList<SubcontractProcessingLineRow> lines,
        Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var occurredAt = timeProvider.GetUtcNow();
        foreach (var input in lines.Where(IsInput))
        {
            await using var participant = await SubcontractParticipantAsync(cancellationToken);
            await participant.StageInputIssueAsync(new InventoryManufacturingInputIssueRequestV1(companyId, processing.Id, input.LineId, SubcontractProcessingVersion,
                input.LabelId, await LabelVersionAsync(input.LabelId, cancellationToken), Guid.NewGuid(), KgText(input.QuantityKg), occurredAt,
                PieceCount: input.PieceCount), LineMetadata(metadata, processing.Id, "in", input), cancellationToken);
        }

        var parent = lines.First(IsInput).LabelId;
        foreach (var output in lines.Where(line => !IsInput(line)))
        {
            await using var participant = await SubcontractParticipantAsync(cancellationToken);
            await participant.StageOutputAsync(new InventoryManufacturingOutputRequestV2(companyId, processing.Id, output.LineId, SubcontractProcessingVersion,
                parent, await LabelVersionAsync(parent, cancellationToken), output.OutputClass, output.ProductId, output.ProductVersion!, Guid.NewGuid(),
                output.LabelId, output.LabelCode, output.HeatNumber, output.CoilNumber, [], StockPartyKind.Company, companyId, StockPartyKind.Company, companyId,
                processing.LocationId, BlockState.Free, Guid.NewGuid(), KgText(output.QuantityKg), occurredAt, PieceCount: output.PieceCount,
                AccountClass: output.AccountClass is { } accountClass ? new InventoryOutputAccountClassV1(accountClass, FromProductCard: false) : null),
                LineMetadata(metadata, processing.Id, "out", output), cancellationToken);
        }

        // The goods are here whatever the cost says: a price that is missing leaves it open (URT-D131).
        await StageSubcontractMaterialCostAsync(processing, lines, calculate, processing.DocumentNumber, metadata, cancellationToken);
    }

    /// <summary>The goods leave as they came, then the material goes back to where it was at the cost it left with.</summary>
    private async Task TakeBackSubcontractProcessingAsync(SubcontractProcessingRow processing, IReadOnlyList<SubcontractProcessingLineRow> lines, string reason,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var occurredAt = timeProvider.GetUtcNow();
        await ReverseSubcontractMaterialCostAsync(processing.Id, reason, metadata, occurredAt, cancellationToken);
        foreach (var output in lines.Where(line => !IsInput(line)))
        {
            await using var participant = await SubcontractParticipantAsync(cancellationToken);
            await participant.StageOutputReversalAsync(new InventoryManufacturingOutputReversalRequestV1(companyId, processing.Id, output.LineId, Guid.NewGuid(),
                SubcontractProcessingVersion, output.LabelId, await LabelVersionAsync(output.LabelId, cancellationToken), Guid.NewGuid(),
                KgText(output.QuantityKg), occurredAt, output.PieceCount), LineMetadata(metadata, processing.Id, "undo-out", output), cancellationToken);
        }

        foreach (var input in lines.Where(IsInput))
        {
            var issue = await dbContext.Movements.AsNoTracking().Where(row => row.SourceId == processing.Id && row.SourceLineId == input.LineId
                && row.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind).Select(row => row.Id).SingleAsync(cancellationToken);
            await using var participant = await SubcontractParticipantAsync(cancellationToken);
            await participant.StageInputReturnAsync(new InventoryManufacturingInputReturnRequestV1(companyId, processing.Id, Guid.NewGuid(), SubcontractProcessingVersion,
                input.LabelId, await LabelVersionAsync(input.LabelId, cancellationToken), Guid.NewGuid(), KgText(input.QuantityKg), occurredAt, issue,
                input.PieceCount), LineMetadata(metadata, processing.Id, "undo-in", input), cancellationToken);
        }
    }

    private async Task<InventoryManufacturingRealizationParticipant> SubcontractParticipantAsync(CancellationToken cancellationToken)
    {
        DbTransaction transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        return await InventoryManufacturingRealizationParticipant.EnlistAsync(dbContext.Database.GetDbConnection(), transaction, companyContext.CompanyId,
            kilogramScale, cancellationToken, timeProvider, onStaged: null, processedBySubcontractor: true);
    }

    private async Task<string> LabelVersionAsync(Guid labelId, CancellationToken cancellationToken) =>
        (await dbContext.Labels.AsNoTracking().Where(row => row.Id == labelId).Select(row => (long?)row.Version).SingleOrDefaultAsync(cancellationToken)
            ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable)).ToString(CultureInfo.InvariantCulture);

    private static InventoryCommandMetadata LineMetadata(InventoryCommandMetadata metadata, Guid processingId, string step, SubcontractProcessingLineRow line) =>
        metadata with { IdempotencyKey = $"subcontract-processing:{processingId:N}:{step}:{line.LineNumber}" };

    private static InventoryTransferException SubcontractRefusal(InventoryManufacturingRealizationException exception) => exception.Code switch
    {
        Realization.LabelVersionConflict => TransferError(409, InventoryTransferCodesV1.LabelVersionConflict, exception),
        Realization.OutputLabelAlreadyRegistered or Realization.OutputLotOrLabelConflict => TransferError(409, Codes.LabelCodeTaken, exception),
        Realization.PhysicalStockInsufficient => TransferError(409, Codes.MaterialNotEnough, exception),
        Realization.ParentLabelNotReleasable or Realization.ParentLabelContextConflict => TransferError(409, Codes.MaterialNotAvailable, exception),
        Realization.InvalidQuantity => TransferError(400, InventoryTransferCodesV1.ValidationFailed, exception),
        Realization.ConcurrentChange => TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception),
        InventoryManufacturingOutputReversalCodesV1.Shipped or InventoryManufacturingOutputReversalCodesV1.IssuedToManufacturing
            or InventoryManufacturingOutputReversalCodesV1.Transferred or InventoryManufacturingOutputReversalCodesV1.Allocated
            or InventoryManufacturingOutputReversalCodesV1.Blocked or InventoryManufacturingOutputReversalCodesV1.NotFree
            or InventoryManufacturingOutputReversalCodesV1.ExceedsProduced => TransferError(409, Codes.GoodsUsed, exception),
        _ => TransferError(503, InventoryTransferCodesV1.Unavailable, exception),
    };

    private async Task<InventorySubcontractProcessingViewV1> SubcontractProcessingViewAsync(SubcontractProcessingRow row,
        IReadOnlyList<SubcontractProcessingLineRow> lines, string actorId, bool withCost, CancellationToken cancellationToken) =>
        new(row.Id, row.SubcontractOrderId, row.SubcontractorPartyId, row.DocumentNumber, row.Process, row.Status, row.ReceivedOn, row.LocationId,
            KgText(row.InputKg), KgText(row.OutputKg), KgText(row.ScrapKg), KgText(row.LossKg),
            decimal.Round(row.LossKg * 100m / row.InputKg, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture),
            row.TolerancePercent.ToString("0.####", CultureInfo.InvariantCulture), row.LossReason,
            string.Equals(row.RecordedBy, actorId.Trim(), StringComparison.OrdinalIgnoreCase), row.RecordedAtUtc, row.ClosingReason,
            [.. lines.Where(IsInput).Select(line => new InventorySubcontractProcessingInputViewV1(line.LabelId, line.LabelCode, line.ProductId,
                KgText(line.QuantityKg), line.PieceCount))],
            [.. lines.Where(line => !IsInput(line)).Select(line => new InventorySubcontractProcessingOutputViewV1(line.OutputClass, line.LabelId, line.LabelCode,
                line.ProductId, line.ProductCode!, line.ProductName!, KgText(line.QuantityKg), line.PieceCount))],
            withCost && row.Status == Statuses.Recorded ? await SubcontractProcessingCostAsync(row, lines, cancellationToken) : null);
}

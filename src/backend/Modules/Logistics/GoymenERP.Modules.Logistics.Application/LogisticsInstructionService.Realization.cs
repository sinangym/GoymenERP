using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Logistics.Application;

public sealed partial class LogisticsInstructionService
{
    public async Task<LoadingInstructionResponse> RecordShipmentAsync(Guid instructionId, Guid lineId,
        RecordShipmentRequest request, LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var permission = bindings.ShipmentPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleInstructionAsync(scope, instructionId, cancellationToken);
        ValidateRealization(() => LogisticsRealizationJson.Validate(request), instructionId, lineId);
        var envelope = Envelope(scope, metadata, permission!);
        var hash = LogisticsRequestHash.Compute(LogisticsCommands.RecordShipmentV1, instructionId, new { lineId, request });
        var replay = await FindRealizationReplayAsync(scope, permission, envelope, hash,
            LogisticsCommands.RecordShipmentV1, cancellationToken);
        if (replay is not null) return Replayed(replay);
        var runner = realization ?? throw new LogisticsInstructionServiceException(503, LogisticsRealizationCodesV1.Unavailable);

        return await RunRealizationAsync(scope, permission, envelope, hash, LogisticsCommands.RecordShipmentV1,
            () => RunShipmentWithExcessAsync(runner, request.PlanExcessUses is not null, scope.CompanyId, async (stock, token) =>
            {
                // A winner may have committed between the outer read and the transaction opening.
                var won = await FindRealizationReplayAsync(scope, permission, envelope, hash,
                    LogisticsCommands.RecordShipmentV1, token);
                if (won is not null) return Replayed(won);
                var stored = await ReadRealizationInstructionAsync(scope, permission, instructionId, token);
                var line = stored.Instruction.Lines.SingleOrDefault(candidate => candidate.Id == lineId)
                    ?? throw new LogisticsInstructionServiceException(404, "not_found");
                var quantity = await VerifyUnitAsync(scope, permission, line.UnitId, request.Quantity, stored.EffectiveOn, "shipment", token);
                // Customer account first, then the order line: the payment decision is made before any line lock or stock.
                var payment = await RequirePaymentAsync(scope, permission, envelope, stock, stored, line, request, token);
                // P1: before the Sales source, gates and stock are read. The line's sales order line never changes.
                await GuardedAsync(scope, permission, async () =>
                {
                    await stock.LockSalesOrderLineAsync(line.Source.LineId, token);
                    return true;
                }, token);
                // AK-4 (KLN-D119, SAT-D434): a piece line ships whole pieces (the commercial quantity) and their physical kg; the kg
                // leaves the stock and the pieces leave the label (Inventory PieceCount). A kg line names no separate kg.
                var piece = quantity.Unit == QuantityUnit.Piece;
                if (piece != (request.QuantityKg is not null))
                    throw new LogisticsInstructionServiceException(422, "validation_failed", [new("quantityKg",
                        piece ? LogisticsRuleCodes.PhysicalKilogramsRequired : LogisticsRuleCodes.PhysicalKilogramsOnKilogramLine)]);
                // Inventory counts the label's pieces in an int: a piece count beyond it is the column's refusal (422, nothing
                // read or written further), never an overflow after the instruction was mutated (K3-A P3).
                if (piece && quantity.Value > int.MaxValue)
                    throw new LogisticsInstructionServiceException(422, "validation_failed",
                        [new("shipment.quantity", LogisticsStoreCodes.ValueDoesNotFit)]);
                // KIM-D66: a kg line carries its pieces beside the kg; a piece line's quantity IS the pieces.
                if (piece && request.PieceCount is not null)
                    throw new LogisticsInstructionServiceException(422, "validation_failed",
                        [new("pieceCount", LogisticsRuleCodes.PieceCountNotTrackedOnShipment)]);
                int? shippedPieces = piece ? decimal.ToInt32(quantity.Value) : request.PieceCount;
                Quantity? shippedKg = piece ? Quantity.Positive(ReadWeighingKg(request.QuantityKg!, "quantityKg"), QuantityUnit.Kilogram) : null;
                await RequireShipmentSourceAsync(scope, permission, stored, line, quantity.Value, token);
                var allocation = await GuardedAsync(scope, permission,
                    () => stock.FindAllocationAsync(line.Source.OrderId, line.Source.LineId, request.AllocationId, token), token);
                if (allocation is null) throw new LogisticsInstructionServiceException(404, "not_found");
                if (allocation.CompanyId != scope.CompanyId || allocation.AllocationId != request.AllocationId || allocation.LabelId == Guid.Empty)
                {
                    throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
                }

                if (allocation.SalesOrderId != line.Source.OrderId || allocation.SalesOrderLineId != line.Source.LineId
                    || allocation.ProductId != line.ProductId || line.AllocationId is { } bound && bound != allocation.AllocationId)
                {
                    throw new LogisticsInstructionServiceException(409, LogisticsRealizationCodesV1.AllocationSourceMismatch);
                }

                if (!piece)
                {
                    RequireKilogramLinePieces(allocation, quantity.Value, request.PieceCount);
                }

                // STK-S27 (L-1..L-7, FNS-D30, SAT-D310): the Sales risk gate is read on EVERY execution (a new key, or the same
                // key after a 503), last before the write and never cached. A stop is a terminal 409 recorded under the key, so
                // its replay (answered above) never reads the gate again; a port failure is a 503 that records nothing.
                // Cash covered by collections (S01): a cash customer has no credit limit, so the limit gate is not asked and no
                // exception is consumed. A cash hold already stopped above; credit terms go through the gate unchanged.
                var cashCovered = payment is
                {
                    Terms: SalesPaymentTermsV1.Cash,
                    Result: SalesShipmentPaymentResultV1.Covered or SalesShipmentPaymentResultV1.CoveredWithWeighingDebt,
                };
                // The facts still name the definite shipment for its outbox event; no exception number, so none is consumed.
                var gate = cashCovered
                    ? new LogisticsShipmentRiskGateFactsV1(request.ShipmentId, line.Source.OrderId, instructionId,
                        "cash_covered_by_collections", null, "not_applicable", null, SalesShipmentPaymentGateContractV1.Version)
                    : await ReadShipmentRiskGateAsync(scope, permission, request.ShipmentId, line.Source.OrderId, instructionId, token);
                // WP4 (SAT-D475): the Sales over-delivery gate, read on every execution after the risk gate and last before the write.
                // In the approval band Sales opens (or answers) the line's over-delivery request and the shipment stops (recorded 409);
                // a port failure is a 503 that records nothing.
                await RequireOverDeliveryGateAsync(scope, permission, envelope, line.Source.OrderId, line.Source.LineId, line.UnitId,
                    quantity.Value, request.ShipmentId, instructionId,
                    await ApprovedExcessForSalesAsync(scope, permission, instructionId, line, quantity.Value, request, token), token);
                var shipmentAudit = new LogisticsMutationAudit("logistics.loading-instruction.shipment-recorded.v1", "RecordShipment",
                    cashCovered ? "Definite shipment recorded; peşin, tahsilatla karşılandı" : "Definite shipment recorded");
                var gateStore = store as ILogisticsShipmentRiskGateStoreV1
                    ?? throw new LogisticsInstructionServiceException(503, LogisticsShipmentRiskGateCodesV1.GateUnavailable);
                var expected = long.Parse(request.ExpectedVersion, CultureInfo.InvariantCulture);
                Task<LogisticsStoreResult?> Mutate(CancellationToken ct) => request.PlanExcessUses is null
                    ? gateStore.MutateInstructionWithShipmentRiskGateAsync(envelope, hash, LogisticsCommands.RecordShipmentV1, instructionId,
                        (instruction, _) => instruction.MarkShipped(expected, request.ShipmentId, lineId, quantity, request.OccurredAtUtc, shippedKg, request.PieceCount),
                        shipmentAudit, gate, ct)
                    : store is ILogisticsPlanExcessMutationStoreV1 excessStore
                        ? excessStore.MutateWithPlanExcessAsync(envelope, hash, LogisticsCommands.RecordShipmentV1, instructionId,
                            (instruction, _) => instruction.MarkShipped(expected, request.ShipmentId, lineId, quantity, request.OccurredAtUtc, shippedKg, request.PieceCount),
                            shipmentAudit with { Reason = shipmentAudit.Reason + " (approved plan exception)" },
                            null, gate, new Dictionary<Guid, IReadOnlyList<LogisticsPlanExcessUseV1>?> { [lineId] = request.PlanExcessUses }, ct)
                        : throw new LogisticsInstructionServiceException(503, LogisticsPlanExcessV1.Unavailable);
                var result = await GuardedAsync(scope, permission, () => Mutate(token), token)
                    ?? throw new LogisticsInstructionServiceException(404, "not_found");

                var weightEnteredBy = store is ILogisticsWeightEntryActorReadStoreV1 actorStore
                    ? await GuardedAsync(scope, permission,
                        () => actorStore.ReadWeightEnteredByAsync(instructionId, lineId, token), token)
                    : null;
                var stockRequest = new LogisticsShipmentStockRequestV1(scope.CompanyId, request.ShipmentId, instructionId, lineId,
                    allocation.AllocationId, request.ExpectedAllocationVersion, allocation.LabelId, request.ExpectedLabelVersion,
                    request.MovementId, piece ? request.QuantityKg! : request.Quantity, request.OccurredAtUtc,
                    shippedPieces, WeighingExcess(line, quantity.Value),
                    !stored.Instruction.IsContractProcessingDelivery, weightEnteredBy);
                var staged = await GuardedAsync(scope, permission, () => stock.StageAsync(stockRequest, envelope, token), token);
                if (staged is null || staged.CompanyId != scope.CompanyId || staged.ShipmentId != request.ShipmentId
                    || staged.AllocationId != allocation.AllocationId || staged.LabelId != allocation.LabelId
                    || staged.MovementId != request.MovementId || staged.OutboxMessageId == Guid.Empty
                    || staged.IsReplay != (result.Outcome == LogisticsWriteOutcome.Replayed)
                    || !string.Equals(staged.OriginalCorrelationId, result.OriginalCorrelationId, StringComparison.Ordinal))
                {
                    // An orphan/replay disagreement is never repaired by producing a second physical movement.
                    throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
                }

                return Response(result.Instruction, staged.IsReplay, result.OriginalCorrelationId);
            }, async token =>
            {
                await RequireStillAsync(scope, permission, token);
                await RequireStillAsync(scope, LogisticsRealizationDependenciesV1.InventoryPhysicalAllocationWritePermission, token);
            }, cancellationToken), cancellationToken);
    }

    private async Task<SalesShipmentPaymentGateReadV1?> RequirePaymentAsync(Scope scope, string? permission,
        LogisticsWriteEnvelope envelope, ILogisticsShipmentStockV1 stock, StoredLoadingInstruction stored, LoadingInstructionLine line,
        RecordShipmentRequest request, CancellationToken cancellationToken)
    {
        var instruction = stored.Instruction;
        var stage = new SalesShipmentPaymentStageRequestV1(scope.CompanyId, instruction.CustomerPartyId, instruction.CompanyAccountId,
            instruction.Id, request.ShipmentId, line.Id, request.Quantity, request.QuantityKg,
            [.. instruction.Lines.Select(candidate => PaymentLine(instruction, candidate))]);
        var metadata = new SalesShipmentPaymentMetadataV1(envelope.ActorId, envelope.PermissionCode, [.. envelope.RoleCodes],
            envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey, envelope.SourceChannel);
        SalesShipmentPaymentGateReadV1? read;
        try
        {
            read = await GuardedAsync(scope, permission, () => stock.StagePaymentGateAsync(stage, metadata, cancellationToken), cancellationToken);
        }
        // An unreadable gate stops the shipment; it never falls back to the credit-limit gate. Database failures keep their
        // own path (a deadlock victim is the runner's 409).
        catch (Exception exception) when (exception is not (OperationCanceledException or LogisticsInstructionServiceException or DbException)
            && exception.InnerException is not (DbException or { InnerException: DbException }))
        {
            throw new LogisticsInstructionServiceException(503, SalesShipmentPaymentProblemCodesV1.SourceUnavailable, innerException: exception);
        }
        if (read is null)
        {
            return null;
        }

        RequirePaymentAnswer(read, instruction.Id, request.ShipmentId);

        return read;
    }

    /// <summary>The one reading of a payment gate answer, shared by every shipment path: an answer that does not name this
    /// shipment is 503; a hold is a 409 that records nothing, so the same request can be retried once the money is there.</summary>
    public static void RequirePaymentAnswer(SalesShipmentPaymentGateReadV1 read, Guid instructionId, Guid shipmentId)
    {
        if (read.ShipmentId != shipmentId || read.LoadingInstructionId != instructionId
            || !string.Equals(read.ContractVersion, SalesShipmentPaymentGateContractV1.Version, StringComparison.Ordinal)
            || !Enum.IsDefined(read.Result) || !Enum.IsDefined(read.Terms)
            || (read.Result == SalesShipmentPaymentResultV1.Hold) != (read.HoldReason is not null)
            || read.HoldReason is { } defined && !Enum.IsDefined(defined))
        {
            throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
        }

        // Not terminal: nothing is recorded, so the same request can be retried once the customer's money is there.
        if (read.HoldReason is { } reason)
        {
            throw new LogisticsInstructionServiceException(409, PaymentHoldCode(reason));
        }
    }

    public static SalesShipmentPaymentGateLineV1 PaymentLine(LoadingInstruction instruction, LoadingInstructionLine line)
    {
        string? Kilograms(LoadingShareKind kind)
        {
            var weighed = instruction.Shares.Where(share => share.LineId == line.Id && share.Kind == kind && share.Kilograms is not null)
                .Sum(share => share.Kilograms!.Value.Value);
            return weighed > 0m ? weighed.ToString("0.###", CultureInfo.InvariantCulture) : null;
        }

        return new(line.Id, line.Source.OrderId, line.Source.LineId, line.UnitId, Text(line.InstructedQuantity),
            line.LoadedQuantity.IsZero ? null : Text(line.LoadedQuantity), Kilograms(LoadingShareKind.Loaded),
            line.ShippedQuantity.IsZero ? null : Text(line.ShippedQuantity), Kilograms(LoadingShareKind.Shipped));
    }

    private static string PaymentHoldCode(SalesShipmentPaymentHoldReasonV1 reason) => reason switch
    {
        SalesShipmentPaymentHoldReasonV1.TermsNotSelected => SalesShipmentPaymentProblemCodesV1.TermsNotSelected,
        SalesShipmentPaymentHoldReasonV1.CashNotCovered => SalesShipmentPaymentProblemCodesV1.CashNotCovered,
        SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval => SalesShipmentPaymentProblemCodesV1.CashReceiptPendingApproval,
        SalesShipmentPaymentHoldReasonV1.OpenWeighingDifference => SalesShipmentPaymentProblemCodesV1.OpenWeighingDifference,
        SalesShipmentPaymentHoldReasonV1.WeighingDifferenceOverLimit => SalesShipmentPaymentProblemCodesV1.WeighingDifferenceOverLimit,
        SalesShipmentPaymentHoldReasonV1.WeighingOverApprovalBand => SalesShipmentPaymentProblemCodesV1.WeighingOverApprovalBand,
        SalesShipmentPaymentHoldReasonV1.NoCollection => SalesShipmentPaymentProblemCodesV1.NoCollection,
        _ => SalesShipmentPaymentProblemCodesV1.SourceUnavailable,
    };

    /// <summary>
    /// SAT-D332: a kilogram line's weighed excess below the block percent of the order line may ship; from the approval percent
    /// on, the Sales over-delivery gate (read right after) asks for the approval. Without a readable tolerance nothing passes.
    /// SAT-D15: limits are inclusive, so exactly the block percent is already blocked and exactly the approval percent already
    /// needs the approval (SAT-D332's "above 3%" is its worked example, not a different boundary).
    /// </summary>
    private async Task<bool> WeighedExcessShippableAsync(Scope scope, string? permission, StoredLoadingInstruction stored,
        LoadingInstructionLine line, decimal over, decimal cap, CancellationToken cancellationToken)
    {
        if (line.InstructedQuantity.Unit != QuantityUnit.Kilogram || stored.Instruction.IsContractProcessingDelivery
            || weighingTolerance is null)
        {
            return false;
        }

        var tolerance = await GuardedAsync(scope, permission,
            () => weighingTolerance.ReadToleranceAsync(scope.CompanyId, stored.EffectiveOn, cancellationToken), cancellationToken);
        return tolerance is not null && over * 100m < tolerance.BlockPercent * cap;
    }

    /// <summary>
    /// SAT-D543: the shipped quantity of this instruction line that draws on its approved plan excess after this shipment. Only a
    /// shipment that names the approval counts, and the write reconciles those uses with the same amount or refuses.
    /// </summary>
    private static decimal ApprovedExcessShipped(LoadingInstructionLine line, decimal quantity, RecordShipmentRequest request) =>
        request.PlanExcessUses is null ? 0m : Math.Max(0m, line.ShippedQuantity.Value + quantity
            - line.InstructedQuantity.Value - line.ToleratedWeighingExcessQuantity.Value);

    /// <summary>
    /// SAT-D543: what the Sales gate may take as already approved. Nothing unless EVERY approved plan excess of this line was
    /// approved by someone other than the shipper who also holds the Sales over-delivery approval.
    /// </summary>
    private async Task<decimal> ApprovedExcessForSalesAsync(Scope scope, string? permission, Guid instructionId,
        LoadingInstructionLine line, decimal quantity, RecordShipmentRequest request, CancellationToken token)
    {
        var excess = ApprovedExcessShipped(line, quantity, request);
        if (excess <= 0m || overDeliveryApprovers is null || orderDeliveries is null
            || store is not ILogisticsPlanExcessStoreV1 excessStore) return 0m;
        // SAT-D216: nobody who shipped this order line, earlier or now, counts as its approver.
        var deliveries = await GuardedAsync(scope, permission,
            () => orderDeliveries.ReadOrderDeliveriesAsync(line.Source.OrderId, token), token);
        if (SalesOrderShippersV1.Of(deliveries, line.Source.LineId) is not { } shippers) return 0m;
        var approvers = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var page = await GuardedAsync(scope, permission,
                () => excessStore.ListPlanExcessAsync(instructionId, cursor, token), token);
            foreach (var item in page.Items.Where(item => item.LineId == line.Id && item.Status == "Approved"))
            {
                if (item.ApprovedBy is not { Length: > 0 } approver || approver == scope.ActorId || shippers.Contains(approver)) return 0m;
                approvers.Add(approver);
            }

            cursor = page.NextCursor;
        }
        while (cursor is not null);

        foreach (var approver in approvers)
        {
            if (!await GuardedAsync(scope, permission,
                () => overDeliveryApprovers.MayApproveOverDeliveryAsync(scope.CompanyId, scope.ActorId, approver, token), token))
                return 0m;
        }

        return approvers.Count > 0 ? excess : 0m;
    }

    /// <summary>
    /// SAT-D319: the part of this shipment (before it was marked) that lies in the line's tolerated weighing excess; the
    /// stock participant may take that much from the label's free kilograms. Null when none of it does.
    /// </summary>
    private static string? WeighingExcess(LoadingInstructionLine line, decimal quantity)
    {
        var tolerated = line.ToleratedWeighingExcessQuantity.Value;
        var before = line.ShippedQuantity.Value - line.InstructedQuantity.Value;
        var excess = Math.Clamp(before + quantity, 0m, tolerated) - Math.Clamp(before, 0m, tolerated);
        return excess > 0m ? excess.ToString("0.###", CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// KIM-D66: an allocation tracked in pieces needs the shipped pieces, one that is not refuses them, and its kg and pieces
    /// run out together. Inventory stays the authority; this answers with the field instead of a general quantity refusal.
    /// </summary>
    private static void RequireKilogramLinePieces(LogisticsShipmentAllocationV1 allocation, decimal kilograms, int? pieces)
    {
        var code = (allocation.RemainingPieces, pieces) switch
        {
            (null, null) => null,
            (null, _) => LogisticsRuleCodes.PieceCountNotTrackedOnShipment,
            (_, null) => LogisticsRuleCodes.PieceCountRequiredOnShipment,
            ({ } held, { } sent) when sent <= 0 || sent > held => LogisticsRuleCodes.PieceCountInvalidOnShipment,
            ({ } held, { } sent) when decimal.TryParse(allocation.RemainingKg, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var remaining) && kilograms <= remaining && (sent == held) != (kilograms == remaining)
                => LogisticsRuleCodes.PieceCountInvalidOnShipment,
            _ => null,
        };
        if (code is not null)
            throw new LogisticsInstructionServiceException(422, "validation_failed", [new("pieceCount", code)]);
    }

    private static Task<T> RunShipmentWithExcessAsync<T>(ILogisticsRealizationTransactionRunnerV1 runner, bool hasExcess, Guid companyId,
        Func<ILogisticsShipmentStockV1, CancellationToken, Task<T>> operation, Func<CancellationToken, Task> fence, CancellationToken token) =>
        hasExcess ? runner.ExecutePlanExcessShipmentAsync(companyId, operation, fence, token) : runner.ExecuteShipmentAsync(companyId, operation, fence, token);

    public async Task<LoadingInstructionResponse> RecordDeliveryAsync(Guid instructionId, Guid lineId,
        RecordDeliveryRequest request, LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var permission = bindings.DeliveryPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleInstructionAsync(scope, instructionId, cancellationToken);
        ValidateRealization(() => LogisticsRealizationJson.Validate(request), instructionId, lineId);
        var envelope = Envelope(scope, metadata, permission!);
        var hash = LogisticsRequestHash.Compute(LogisticsCommands.RecordDeliveryV1, instructionId, new { lineId, request });
        var replay = await FindRealizationReplayAsync(scope, permission, envelope, hash,
            LogisticsCommands.RecordDeliveryV1, cancellationToken);
        if (replay is not null) return Replayed(replay);
        var runner = realization ?? throw new LogisticsInstructionServiceException(503, LogisticsRealizationCodesV1.Unavailable);

        return await RunRealizationAsync(scope, permission, envelope, hash, LogisticsCommands.RecordDeliveryV1,
            () => runner.ExecuteDeliveryAsync(scope.CompanyId, async token =>
            {
                var won = await FindRealizationReplayAsync(scope, permission, envelope, hash,
                    LogisticsCommands.RecordDeliveryV1, token);
                if (won is not null) return Replayed(won);
                var stored = await ReadRealizationInstructionAsync(scope, permission, instructionId, token);
                var line = stored.Instruction.Lines.SingleOrDefault(candidate => candidate.Id == lineId)
                    ?? throw new LogisticsInstructionServiceException(404, "not_found");
                var quantity = await VerifyUnitAsync(scope, permission, line.UnitId, request.Quantity, stored.EffectiveOn, "delivery", token);
                var expected = long.Parse(request.ExpectedVersion, CultureInfo.InvariantCulture);
                // Existing domain policy permits delivery of an already shipped share even if the line was later blocked.
                // It binds this exact source shipment and caps its remainder; no account/order/Inventory re-write.
                var result = await GuardedAsync(scope, permission,
                    () => store.MutateInstructionAsync(envelope, hash, LogisticsCommands.RecordDeliveryV1, instructionId,
                        (instruction, _) => instruction.MarkDelivered(expected, request.DeliveryId, lineId, request.SourceShipmentId,
                            quantity, request.OccurredAtUtc),
                        new LogisticsMutationAudit("logistics.loading-instruction.delivery-recorded.v1", "RecordDelivery", "Shipment delivery recorded"), token), token)
                    ?? throw new LogisticsInstructionServiceException(404, "not_found");
                return Response(result.Instruction, result.Outcome == LogisticsWriteOutcome.Replayed, result.OriginalCorrelationId);
            }, token => RequireStillAsync(scope, permission, token), cancellationToken), cancellationToken);
    }

    private static void ValidateRealization(Action validate, Guid instructionId, Guid lineId)
    {
        if (instructionId == Guid.Empty || lineId == Guid.Empty) throw new LogisticsInstructionServiceException(404, "not_found");
        try { validate(); }
        catch (JsonException) { throw new LogisticsInstructionServiceException(400, "validation_failed"); }
    }

    private async Task<StoredLoadingInstruction> ReadRealizationInstructionAsync(Scope scope, string? permission,
        Guid instructionId, CancellationToken cancellationToken) =>
        await GuardedAsync(scope, permission, () => store.FindInstructionAsync(instructionId, cancellationToken), cancellationToken)
        ?? throw new LogisticsInstructionServiceException(404, "not_found");

    private async Task RequireShipmentSourceAsync(Scope scope, string? permission, StoredLoadingInstruction stored,
        LoadingInstructionLine line, decimal shipmentQuantity, CancellationToken cancellationToken)
    {
        SalesOrderLineReferenceAnswerV1 answer;
        try
        {
            answer = await GuardedAsync(scope, permission,
                () => orderLines.GetApprovedLineForLoadingAsync(line.Source.OrderId, line.Source.LineId, stored.EffectiveOn, cancellationToken),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or LogisticsInstructionServiceException))
        {
            throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.SalesProviderUnavailable);
        }

        if (answer is null || answer.Outcome == SalesOrderLineReferenceOutcomeV1.Approved && answer.Line is null)
        {
            throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
        }

        if (answer.Outcome is SalesOrderLineReferenceOutcomeV1.NotFound or SalesOrderLineReferenceOutcomeV1.NotApproved)
        {
            throw new LogisticsInstructionServiceException(409, LogisticsProblemCodesV1.OrderLineState);
        }

        var approved = answer.Line;
        if (answer.Outcome != SalesOrderLineReferenceOutcomeV1.Approved || approved is null
            || approved.CompanyId != scope.CompanyId || approved.OrderId != line.Source.OrderId || approved.LineId != line.Source.LineId)
        {
            throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
        }

        // SAT-D103 / SAT-D104 (EK13): physical shipping goes on across a Sales re-approval. The Sales owner answers only an
        // APPROVED revision — during a re-approval the last approved one (never the pending values), after the approval the
        // new one — and revisions only grow, so an instruction made under an earlier approved revision of the SAME line,
        // customer, product and unit still ships; the quantity caps stay the Sales loading limit's (checked at every load). An
        // answer BELOW the instruction's revision cannot come from the owner and is refused.
        if (approved.PartyId != stored.Instruction.CustomerPartyId || approved.CompanyAccountId != stored.Instruction.CompanyAccountId
            || approved.ProductId != line.ProductId || approved.OrderUnitId != line.UnitId || approved.Revision < line.Source.Revision)
        {
            throw new LogisticsInstructionServiceException(409, LogisticsProblemCodesV1.OrderLineState);
        }

        // SAT-D103 / SAT-D111 (K3-REVIEW-A P1-1 b, defense in depth): the Sales owner's CURRENT loading limit bounds the line's
        // total shipped across every instruction — a load admitted under an earlier, higher cap (a race with a decrease, or a
        // rejection followed by a resubmission) never ships above the quantity Sales now answers. The SAT-D112 floor policy
        // is unchanged (Sales still refuses a decrease below the loaded total); this is only the safety net. The cap is the
        // same owner-resolved loading limit every load is held to (its SAT-D104/D111 value during a re-approval); a producer
        // that answers no limit is not capped here, exactly like the load path's missing limit.
        if (approved.LoadingLimit is { } limit)
        {
            if (limit.CompanyId != approved.CompanyId || limit.OrderId != approved.OrderId || limit.LineId != approved.LineId
                || limit.UnitId != approved.OrderUnitId || limit.SalesOrderVersion != approved.Version || limit.EffectiveOn != stored.EffectiveOn
                || string.IsNullOrWhiteSpace(limit.MaximumAggregateQuantityText))
            {
                throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
            }

            var cap = SalesLineQuantity(limit.MaximumAggregateQuantityText);
            var shipped = await GuardedAsync(scope, permission,
                () => store.SumShippedForOrderLineAsync(line.Source.OrderId, line.Source.LineId, line.UnitId, cancellationToken), cancellationToken);
            if (shipped < 0m)
            {
                throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
            }

            var over = shipped + shipmentQuantity - cap;
            if (over > 0m && !await WeighedExcessShippableAsync(scope, permission, stored, line, over, cap, cancellationToken))
            {
                throw new LogisticsInstructionServiceException(409, LogisticsProblemCodesV1.OrderLineAggregateLimitExceeded,
                    [new("quantity", "sales_shipping_cap_exceeded")]);
            }
        }
    }

    /// <summary>
    /// One read of the Sales gate port for this order and instruction (L-4). Only the embedded exception answer is used
    /// (L-2); an unregistered or failing port, and an answer that is not about THIS question, are 503s that record
    /// nothing (L-7, fail-closed, no automatic retry). A stop is a 409 the caller records as terminal.
    /// </summary>
    private async Task<LogisticsShipmentRiskGateFactsV1> ReadShipmentRiskGateAsync(Scope scope, string? permission,
        Guid shipmentId, Guid salesOrderId, Guid instructionId, CancellationToken cancellationToken)
    {
        var port = shipmentRiskGate
            ?? throw new LogisticsInstructionServiceException(503, LogisticsShipmentRiskGateCodesV1.GateUnavailable);
        SalesShipmentRiskGateReadV1 read;
        try
        {
            read = await GuardedAsync(scope, permission, () => port.GetAsync(salesOrderId, instructionId, cancellationToken),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or LogisticsInstructionServiceException))
        {
            throw new LogisticsInstructionServiceException(503, LogisticsShipmentRiskGateCodesV1.GateUnavailable);
        }

        var decision = LogisticsShipmentRiskGate.Evaluate(read, shipmentId, salesOrderId, instructionId)
            ?? throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
        if (decision.Facts is { } facts) return facts;
        throw new LogisticsInstructionServiceException(409, decision.RefusalCode ?? LogisticsShipmentRiskGateCodesV1.RiskUnavailable,
            [new(LogisticsShipmentRiskGateCodesV1.ExceptionErrorField, decision.ExceptionStatus)]);
    }

    /// <summary>
    /// WP4 (SAT-D475): the Sales over-delivery gate for this shipment — the order line's shipped total before it (Logistics' own
    /// sum, read in the shipment's transaction) plus the attempted quantity, judged by the Sales owner. Pass continues; Held (a
    /// pending request) and Blocked are 409s the caller records as terminal; an unregistered or failing port, or an answer about
    /// another question, is a 503 that records nothing.
    /// </summary>
    private async Task RequireOverDeliveryGateAsync(Scope scope, string? permission, LogisticsWriteEnvelope envelope, Guid orderId,
        Guid orderLineId, Guid unitId, decimal quantity, Guid shipmentId, Guid instructionId, decimal approvedExcess, CancellationToken cancellationToken)
    {
        var port = overDeliveryGate
            ?? throw new LogisticsInstructionServiceException(503, LogisticsOverDeliveryGateCodesV1.GateUnavailable);
        var shipped = await GuardedAsync(scope, permission,
            () => store.SumShippedForOrderLineAsync(orderId, orderLineId, unitId, cancellationToken), cancellationToken);
        if (shipped < 0m)
        {
            throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
        }

        var question = new SalesOverDeliveryGateRequestV1(orderId, orderLineId, instructionId, shipmentId, shipped, quantity,
            new SalesDraftWriteEnvelope(envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes, envelope.CorrelationId,
                envelope.CausationId, envelope.IdempotencyKey, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent),
            approvedExcess);
        SalesOverDeliveryGateReadV1 read;
        try
        {
            read = await GuardedAsync(scope, permission, () => port.EvaluateAsync(question, cancellationToken), cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or LogisticsInstructionServiceException))
        {
            throw new LogisticsInstructionServiceException(503, LogisticsOverDeliveryGateCodesV1.GateUnavailable);
        }

        if (read is null || read.OrderId != orderId || read.LineId != orderLineId
            || !string.Equals(read.ContractVersion, SalesOverDeliveryGateContractV1.Version, StringComparison.Ordinal))
        {
            throw new LogisticsInstructionServiceException(503, LogisticsOverDeliveryGateCodesV1.GateUnavailable);
        }

        switch (read.Result)
        {
            case SalesOverDeliveryGateResultV1.Pass:
                return;
            case SalesOverDeliveryGateResultV1.Held when read.RequestNo is >= 1:
                throw new LogisticsInstructionServiceException(409, LogisticsOverDeliveryGateCodesV1.ApprovalPending,
                    [new(LogisticsOverDeliveryGateCodesV1.ErrorField, LogisticsOverDeliveryGateCodesV1.ApprovalPending)]);
            case SalesOverDeliveryGateResultV1.Blocked:
                throw new LogisticsInstructionServiceException(409, LogisticsOverDeliveryGateCodesV1.Blocked,
                    [new(LogisticsOverDeliveryGateCodesV1.ErrorField, LogisticsOverDeliveryGateCodesV1.Blocked)]);
            default:
                throw new LogisticsInstructionServiceException(503, LogisticsOverDeliveryGateCodesV1.GateUnavailable);
        }
    }

    private async Task<LoadingInstructionResponse> RunRealizationAsync(Scope scope, string? permission,
        LogisticsWriteEnvelope envelope, string hash, string command, Func<Task<LoadingInstructionResponse>> execute,
        CancellationToken cancellationToken)
    {
        LogisticsTerminalRefusal terminal;
        try { return await execute(); }
        catch (LogisticsVersionConflictException)
        {
            terminal = new(409, LogisticsProblemCodesV1.VersionConflict, [new("expectedVersion", "version_conflict")]);
        }
        catch (LogisticsInstructionServiceException exception) when (
            exception.Status == 409 && IsTerminalRealizationConflict(exception.Code))
        {
            terminal = new(409, exception.Code, exception.Errors, exception.Detail);
        }
        catch (LogisticsRuleException exception)
        {
            var code = exception.Code switch
            {
                LogisticsRuleCodes.InstructionNotIssued or LogisticsRuleCodes.InstructionCancelled
                    or LogisticsRuleCodes.InstructionClosed => LogisticsProblemCodesV1.InstructionState,
                LogisticsRuleCodes.LineBlocked => LogisticsProblemCodesV1.LineBlocked,
                LogisticsRuleCodes.DuplicateShareId => LogisticsProblemCodesV1.DuplicateShare,
                LogisticsRuleCodes.ShipmentExceedsLoaded => LogisticsRealizationCodesV1.ShipmentExceedsLoaded,
                LogisticsRuleCodes.DeliveryExceedsShipment => LogisticsRealizationCodesV1.DeliveryExceedsShipment,
                LogisticsRuleCodes.ShipmentNotFound or LogisticsRuleCodes.ShipmentOfAnotherLine => LogisticsRealizationCodesV1.ShipmentSourceInvalid,
                // SAT-D285 (1): the store found the order's exception already consumed by another definite shipment.
                LogisticsShipmentRiskGateCodesV1.ExceptionUsed => LogisticsShipmentRiskGateCodesV1.ExceptionUsed,
                _ => null,
            };
            if (exception.Code == LogisticsRuleCodes.LineNotFound) throw new LogisticsInstructionServiceException(404, "not_found");
            if (code is null) throw new LogisticsInstructionServiceException(422, "validation_failed", [new("instruction", exception.Code)]);
            terminal = new(409, code, [new("instruction", exception.Code)]);
        }
        catch (LogisticsStoreException exception) when (exception.Code == LogisticsStoreCodes.ConcurrentChange)
        {
            var won = await FindRealizationReplayAsync(scope, permission, envelope, hash, command, cancellationToken);
            return won is null ? throw Store(exception) : Replayed(won);
        }
        catch (LogisticsStoreException exception) { throw Store(exception); }

        // The failed transaction has already rolled back. Record only the refusal in a new Logistics-only
        // transaction, and throw AFTER it commits. Lost authority must roll this write back as well.
        try
        {
            await realization!.ExecuteDeliveryAsync(scope.CompanyId, async token =>
            {
                await RequireTerminalRealizationAuthorityAsync(scope, permission, command, token);
                await store.RecordRefusalAsync(envelope, hash, command, terminal, token);
                return true;
            }, token => RequireTerminalRealizationAuthorityAsync(scope, permission, command, token), cancellationToken);
        }
        catch (LogisticsStoreException exception) when (exception.Code == LogisticsStoreCodes.ConcurrentChange)
        {
            var won = await FindRealizationReplayAsync(scope, permission, envelope, hash, command, cancellationToken);
            return won is null ? throw Store(exception) : Replayed(won);
        }
        catch (LogisticsStoreException exception) { throw Store(exception); }

        throw new LogisticsInstructionServiceException(terminal.Status, terminal.Code, terminal.Errors, detail: terminal.Detail);
    }

    private async Task<LogisticsReplay?> FindRealizationReplayAsync(Scope scope, string? permission,
        LogisticsWriteEnvelope envelope, string hash, string command, CancellationToken cancellationToken)
    {
        if (string.Equals(command, LogisticsCommands.RecordShipmentV1, StringComparison.Ordinal))
        {
            // Shipment replay is the same protected operation as first execution. Revalidate the
            // Inventory half before reading any success, refusal or payload-mismatch oracle.
            await RequireStillAsync(scope,
                LogisticsRealizationDependenciesV1.InventoryPhysicalAllocationWritePermission, cancellationToken);
        }

        return await FindReplayAsync(scope, permission, envelope, hash, command, cancellationToken);
    }

    private async Task RequireTerminalRealizationAuthorityAsync(Scope scope, string? permission, string command,
        CancellationToken cancellationToken)
    {
        await RequireStillAsync(scope, permission, cancellationToken);
        if (string.Equals(command, LogisticsCommands.RecordShipmentV1, StringComparison.Ordinal))
        {
            await RequireStillAsync(scope,
                LogisticsRealizationDependenciesV1.InventoryPhysicalAllocationWritePermission, cancellationToken);
        }
    }

    private static bool IsTerminalRealizationConflict(string code) =>
        code is LogisticsRealizationCodesV1.AllocationSourceMismatch or LogisticsProblemCodesV1.OrderLineState
        or LogisticsPlanExcessV1.ApprovalRequired or LogisticsPlanExcessV1.Conflict
        || LogisticsRealizationDependenciesV1.InventoryTerminalConflictCodes.Contains(code)
        || LogisticsShipmentRiskGateCodesV1.TerminalCodes.Contains(code)
        || LogisticsOverDeliveryGateCodesV1.TerminalCodes.Contains(code);
}

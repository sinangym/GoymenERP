using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALC-S5 (B-19; SAT-D306, SAT-D392, SAT-D393, SAT-D396): return to supplier. A return names one recorded goods acceptance of the
/// order; Inventory resolves the label and leaves stock at the original purchase line's unit cost. SAT-D392: that cost is the
/// invoice's unit cost — when it is readable the exit is staged at once. SAT-D393: when it is not, the return carries a manual
/// unit cost and waits; nothing leaves stock until the exception is approved under <c>purchasing.orders.approve</c> (SAT-D396),
/// in ONE host transaction with Inventory's exit. ALS-D91/D92 and F017-e: an explicitly measured purchase-unit undo uses the
/// genuine owner adjustment; only replacement-expected quantity reopens, without reviving previously released allocations.
/// </summary>
public sealed partial class PurchasingService
{
    // decimal(18,4): at most 14 integer digits and four decimals for a TL/kg unit cost (Inventory's "0.####").
    private const int UnitCostScale = 4;
    private const decimal UnitCostUpperBound = 100_000_000_000_000m;

    public async Task<PurchaseSupplierReturnResponseV1> CreateSupplierReturnAsync(Guid orderId, CreatePurchaseSupplierReturnV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var permission = bindings.SupplierReturnPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        if (orderId == Guid.Empty) throw new PurchasingServiceException(404, "not_found");
        try { PurchaseSupplierReturnJsonV1.ValidateCreate(request); }
        catch (JsonException) { throw new PurchasingServiceException(400, "validation_failed"); }
        RequireReturnLineageAdmissible(request);
        var returns = returnStore ?? throw ReturnUnavailable();
        var adjustsReceipt = request.ExpectedPurchaseOrderVersion is not null;
        const string command = PurchaseSupplierReturnCommandsV1.CreateV1;
        var requestHash = PurchasingRequestHash.Compute(command, orderId, new { request });
        var envelope = Envelope(scope, metadata, permission!);
        var replay = await FindReturnReplayAsync(scope, permission, returns, envelope, requestHash, command, cancellationToken);
        if (replay is not null) return await ReturnReplayedAsync(scope, permission, returns, orderId, replay, cancellationToken);

        if (request.ReplacementExpected && !adjustsReceipt)
        {
            // No purchase-unit quantity is inferred from measured stock kilograms on a legacy request.
            throw new PurchasingServiceException(422, PurchaseSupplierReturnCodesV1.ReplacementUnsupported,
                [new("replacementExpected", PurchaseSupplierReturnCodesV1.ReplacementUnsupported)]);
        }

        var stored = await GuardedAsync(scope, permission, () => store.FindOrderAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        if (!adjustsReceipt && stored.Order.Status != PurchaseOrderStatus.Approved)
        {
            throw new PurchasingServiceException(409, PurchaseAcceptanceParticipantCodes.OrderStateConflict);
        }

        var lineId = await GuardedAsync(scope, permission,
                () => returns.FindAcceptanceLineAsync(orderId, request.GoodsAcceptanceId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        if (request.SourceLabelId is null && stored.Order.Lines.SingleOrDefault(line => line.Id == lineId) is { Quantity.Unit: QuantityUnit.Piece }
            && (request.UndoQuantity is not { } undo || !int.TryParse(undo, NumberStyles.None, CultureInfo.InvariantCulture, out var pieces)
                || pieces < 1))
        {
            // AK-3 (KLN-D119): the returned pieces are the undo quantity of a piece line; no count is inferred from kilograms.
            throw new PurchasingServiceException(422, PurchaseSupplierReturnCodesV1.PieceCountRequired,
                [new("undoQuantity", PurchaseSupplierReturnCodesV1.PieceCountRequired)]);
        }
        if (request.SourceLabelId is null && receiptReads is not null
            && stored.Order.Lines.SingleOrDefault(line => line.Id == lineId) is { Quantity.Unit: QuantityUnit.Kilogram }
            && await GuardedAsync(scope, permission, () => receiptReads.GetReceiptAsync(orderId, request.GoodsAcceptanceId, cancellationToken),
                cancellationToken) is { PieceCount: not null })
        {
            // KIM-D128: this path cannot take counted pieces out of the label yet, so nothing is recorded that approval could not post.
            throw new PurchasingServiceException(422, PurchaseSupplierReturnCodesV1.KilogramLinePiecesUnsupported,
                [new("goodsAcceptanceId", PurchaseSupplierReturnCodesV1.KilogramLinePiecesUnsupported)]);
        }
        if (await GuardedAsync(scope, permission, () => returns.ReturnIdExistsAsync(request.ReturnId, cancellationToken), cancellationToken))
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(409, PurchaseSupplierReturnCodesV1.ReturnIdTaken, [new("returnId", PurchaseSupplierReturnCodesV1.ReturnIdTaken)]),
                cancellationToken);
        }

        IReadOnlyList<PurchaseSupplierReturnInvoiceSourceLabelV1>? costSourceLabels = null;
        ReturnLineageDecision? lineage = null;
        try
        {
            if (request.SourceLabelId is { } sourceLabelId)
            {
                // AK-8/AK-8b: a foreign source label is planned from its lineage; every receipt's share, open parts and cost
                // source are decided here, before anything is written. The receipt-label cost-source attribution does not apply.
                var plan = await PlanReturnLineageAsync(scope, permission, returns, stored.Order, lineId, sourceLabelId,
                    request.GoodsAcceptanceId, request.QuantityKg, request.PieceCount, collectRefusal: false, cancellationToken);
                lineage = DecideReturnLineage(plan, request, QuantityRulesAccepted);
            }
            else
            {
                costSourceLabels = await ValidateReturnCostSourcesAsync(scope, permission, orderId, request.GoodsAcceptanceId, request.QuantityKg,
                    request.UndoQuantity, request.CostAllocation, cancellationToken);
            }
        }
        catch (PurchasingServiceException exception) when (exception.Status == 409)
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(exception.Status, exception.Code, exception.Errors, exception.Detail), cancellationToken);
        }

        PurchaseSupplierReturnStatus status;
        PurchaseSupplierReturnCostBasis basis;
        decimal unitCost;
        if (lineage is not null)
        {
            (status, basis, unitCost) = (lineage.Status, lineage.CostBasis, lineage.UnitCostTryPerKg);
        }
        else if (await ReadReturnCostAsync(scope, permission, request.GoodsAcceptanceId, cancellationToken) is { } known)
        {
            if (request.ManualUnitCostTryPerKg is not null)
            {
                return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                    new(409, known.ManualRefusal, [new("manualUnitCostTryPerKg", known.ManualRefusal)]), cancellationToken);
            }

            (status, basis, unitCost) = (PurchaseSupplierReturnStatus.Recorded, known.Basis, known.UnitCostTryPerKg);
        }
        else
        {
            if (request.ManualUnitCostTryPerKg is null)
            {
                return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                    new(409, PurchaseSupplierReturnCodesV1.CostRequired,
                        [new("manualUnitCostTryPerKg", PurchaseSupplierReturnCodesV1.CostRequired)]), cancellationToken);
            }

            (status, basis, unitCost) = (PurchaseSupplierReturnStatus.PendingCostException,
                PurchaseSupplierReturnCostBasis.ManualCostWithException, ParseUnitCost(request.ManualUnitCostTryPerKg));
        }

        var draft = new PurchaseSupplierReturnDraft(request.ReturnId, request.ReturnLineId, orderId, lineId, request.GoodsAcceptanceId,
            request.InventoryMovementId, status, request.SourceBlock, ParseKg(request.QuantityKg), basis, unitCost, request.ReplacementExpected,
            request.Reason.Trim(), request.OccurredAtUtc,
            request.ExpectedPurchaseOrderVersion is null ? null : long.Parse(request.ExpectedPurchaseOrderVersion, CultureInfo.InvariantCulture),
            request.UndoQuantity is null ? null : ParseKg(request.UndoQuantity), request.CostAllocation, costSourceLabels,
            request.SourceLabelId, lineage?.Mode, request.SourceLabelId is null ? null : request.PieceCount, lineage?.Parts);
        try
        {
            StoredPurchaseSupplierReturn saved;
            if (status == PurchaseSupplierReturnStatus.PendingCostException)
            {
                // SAT-D393: no stock moves before the exception approval.
                await RequireStillAsync(scope, permission, cancellationToken);
                saved = await returns.SaveNewAsync(draft, envelope, requestHash, command, cancellationToken);
            }
            else if (adjustsReceipt)
            {
                saved = await StageReturnAdjustmentAsync(scope, permission, draft, draft.ExpectedPurchaseOrderVersion,
                    envelope, requestHash, command, token => returns.SaveNewAsync(draft, envelope, requestHash, command, token),
                    cancellationToken);
            }
            else
            {
                var runner = returnTransactions ?? throw ReturnUnavailable();
                saved = await runner.ExecuteAsync(scope.CompanyId, async (exit, token) =>
                {
                    var staged = await StageReturnExitAsync(scope, exit, draft, envelope, token);
                    // SAT-D456: an amount-measured quantity return left stock at the moving average Inventory read; the
                    // document records that actual unit cost, never the price it was compared with.
                    var recorded = WithStagedStockCost(draft, staged);
                    return await returns.SaveNewAsync(recorded, envelope, requestHash, command, token);
                }, token => RequireStillAsync(scope, permission, token), cancellationToken);
            }

            return new(await DiscloseReturnAsync(scope, permission, orderId, saved, cancellationToken, commandCommitted: true), IsReplay: false, envelope.CorrelationId, CommandReceiptProven: true);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            var won = await FindReturnReplayAsync(scope, permission, returns, envelope, requestHash, command, cancellationToken);
            return won is null ? throw Store(exception) : await ReturnReplayedAsync(scope, permission, returns, orderId, won, cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw Store(exception);
        }
        catch (PurchasingServiceException exception) when (!exception.IsReplay && ReceiptReversalTerminal(exception))
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(exception.Status, exception.Code, exception.Errors, exception.Detail), cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw;
        }
    }

    public Task<PurchaseSupplierReturnResponseV1> ApproveSupplierReturnCostExceptionAsync(Guid orderId, Guid returnId,
        DecidePurchaseSupplierReturnV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideSupplierReturnAsync(orderId, returnId, request, metadata, PurchaseSupplierReturnCommandsV1.ApproveCostExceptionV1, approve: true,
            cancellationToken);

    public Task<PurchaseSupplierReturnResponseV1> RejectSupplierReturnCostExceptionAsync(Guid orderId, Guid returnId,
        DecidePurchaseSupplierReturnV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DecideSupplierReturnAsync(orderId, returnId, request, metadata, PurchaseSupplierReturnCommandsV1.RejectCostExceptionV1, approve: false,
            cancellationToken);

    public async Task<PurchaseSupplierReturnDetailV1> GetSupplierReturnAsync(Guid orderId, Guid returnId, CancellationToken cancellationToken = default)
    {
        var permission = bindings.ReadPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        if (orderId == Guid.Empty || returnId == Guid.Empty) throw new PurchasingServiceException(404, "not_found");
        var returns = returnStore ?? throw ReturnUnavailable();
        var stored = await GuardedAsync(scope, permission, () => returns.FindAsync(orderId, returnId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        return new(await DiscloseReturnAsync(scope, permission, orderId, stored, cancellationToken));
    }

    public async Task<PurchaseSupplierReturnPageV1> GetSupplierReturnsAsync(Guid orderId, int limit = 50, CancellationToken cancellationToken = default)
    {
        var permission = bindings.ReadPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        if (limit is < 1 or > MaximumPageSize) throw new PurchasingServiceException(400, "validation_failed");
        if (orderId == Guid.Empty) throw new PurchasingServiceException(404, "not_found");
        var returns = returnStore ?? throw ReturnUnavailable();
        _ = await GuardedAsync(scope, permission, () => store.FindOrderAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        var rows = await GuardedAsync(scope, permission, () => returns.ListForOrderAsync(orderId, limit + 1, cancellationToken), cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        return new(rows.Take(limit).Select(row => ReturnView(RequireOwnReturn(scope, orderId, row), disclosure)).ToArray(), rows.Count > limit);
    }

    // ---- cost exception decision ----------------------------------------------------------------

    private async Task<PurchaseSupplierReturnResponseV1> DecideSupplierReturnAsync(Guid orderId, Guid returnId,
        DecidePurchaseSupplierReturnV1 request, PurchasingCommandMetadata metadata, string command, bool approve,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        // SAT-D396: the cost exception is approved (or refused) under the order approval permission; the decision is audited.
        var permission = bindings.ApprovePermission;
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        if (orderId == Guid.Empty || returnId == Guid.Empty) throw new PurchasingServiceException(404, "not_found");
        try { PurchaseSupplierReturnJsonV1.ValidateDecision(request); }
        catch (JsonException) { throw new PurchasingServiceException(400, "validation_failed"); }
        var expectedVersion = ParseVersion(request.ExpectedVersion);
        var returns = returnStore ?? throw ReturnUnavailable();
        if (!approve)
        {
            var replayOnly = false;
            while (true)
            {
                PurchasingServiceException? terminal = null;
                try
                {
                    var result = await returns.ExecuteRejectionGuardedAsync<PurchaseSupplierReturnResponseV1?>(async token =>
                    {
                        try
                        {
                            if (replayOnly)
                            {
                                var hash = PurchasingRequestHash.Compute(command, returnId, new { orderId, request });
                                var replay = await FindReturnReplayAsync(scope, permission, returns, Envelope(scope, metadata, permission!), hash, command, token);
                                if (replay is null) throw new PurchasingServiceException(409, PurchasingProblemCodesV1.ConcurrentChange);
                                return await ReturnReplayedAsync(scope, permission, returns, orderId, replay, token, captureRecordedTerminal: true);
                            }
                            return await DecideSupplierReturnCoreAsync(scope, permission, returns, orderId, returnId, request,
                                metadata, command, approve, expectedVersion, token);
                        }
                        catch (RecordedReturnTerminal exception) { terminal = exception.Response; return null; }
                    }, token => RequireStillAsync(scope, permission, token), cancellationToken);
                    if (terminal is not null) throw terminal;
                    return result ?? throw ReturnUnavailable();
                }
                catch (ReturnReplayAfterAbort) when (!replayOnly) { replayOnly = true; }
                catch (PurchasingStoreException exception)
                { await RequireStillAsync(scope, permission, cancellationToken); throw Store(exception); }
            }
        }
        return await DecideSupplierReturnCoreAsync(scope, permission, returns, orderId, returnId, request, metadata,
            command, approve, expectedVersion, cancellationToken);
    }

    private async Task<PurchaseSupplierReturnResponseV1> DecideSupplierReturnCoreAsync(Scope scope, string? permission,
        IPurchaseSupplierReturnStore returns, Guid orderId, Guid returnId, DecidePurchaseSupplierReturnV1 request,
        PurchasingCommandMetadata metadata, string command, bool approve, long expectedVersion, CancellationToken cancellationToken)
    {
        var requestHash = PurchasingRequestHash.Compute(command, returnId, new { orderId, request });
        var envelope = Envelope(scope, metadata, permission!);
        var replay = await FindReturnReplayAsync(scope, permission, returns, envelope, requestHash, command, cancellationToken);
        if (replay is not null) return await ReturnReplayedAsync(scope, permission, returns, orderId, replay, cancellationToken, captureRecordedTerminal: !approve);

        var stored = await GuardedAsync(scope, permission, () => returns.FindAsync(orderId, returnId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        stored = RequireOwnReturn(scope, orderId, stored);
        if (request.ExpectedPurchaseOrderVersion is not null && (!approve || stored.Return.ExpectedPurchaseOrderVersion is null))
            throw new PurchasingServiceException(400, "validation_failed");
        var supplierReturn = new PurchaseSupplierReturn(returnId, stored.Return.Status, stored.Version, stored.RequestedBy);
        var allowSameActor = (returnPolicy ?? PurchaseSupplierReturnPolicyV1.Default).AllowSameActorCostExceptionDecision;
        var actor = scope.ActorId.Trim();
        try
        {
            if (approve) supplierReturn.Approve(expectedVersion, actor, allowSameActor);
            else supplierReturn.Reject(expectedVersion, actor, request.Reason, allowSameActor);
        }
        catch (PurchasingVersionConflictException)
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(409, PurchasingProblemCodesV1.VersionConflict, [new("expectedVersion", PurchasingProblemCodesV1.VersionConflict)]), cancellationToken, captureRecordedTerminal: !approve);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchaseSupplierReturnRuleCodes.NotPending)
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(409, exception.Code, [new("status", exception.Code)]), cancellationToken, captureRecordedTerminal: !approve);
        }
        catch (PurchasingRuleException exception) when (exception.Code is PurchaseSupplierReturnRuleCodes.SameActor
                                                             or PurchaseSupplierReturnRuleCodes.MakerUnknown)
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(409, exception.Code, [new("actor", exception.Code)]), cancellationToken, captureRecordedTerminal: !approve);
        }
        catch (PurchasingRuleException exception)
        {
            throw new PurchasingServiceException(422, exception.Code, [new("reason", exception.Code)]);
        }

        try
        {
            // A foreign-label return carries its own per-receipt choice; the receipt-label cost sources do not describe it.
            if (approve && stored.Return.CostAllocation is null && stored.Return.SourceLabelId is null)
                await ValidateReturnCostSourcesAsync(scope, permission, orderId, stored.Return.GoodsAcceptanceId,
                    Kg(stored.Return.QuantityKg), stored.Return.UndoQuantity is { } undo ? Kg(undo) : null,
                    null, cancellationToken);
            StoredPurchaseSupplierReturn saved;
            if (!approve)
            {
                await RequireStillAsync(scope, permission, cancellationToken);
                saved = await returns.SaveDecisionAsync(orderId, supplierReturn, expectedVersion, envelope, requestHash, command, cancellationToken);
            }
            else if (stored.Return.ExpectedPurchaseOrderVersion is not null)
            {
                // The immutable request keeps its original version. A later approval may name a fresh expected order version
                // explicitly; the current server version is never substituted silently.
                var orderVersion = request.ExpectedPurchaseOrderVersion is null ? stored.Return.ExpectedPurchaseOrderVersion
                    : ParseVersion(request.ExpectedPurchaseOrderVersion);
                saved = await StageReturnAdjustmentAsync(scope, permission, stored.Return, orderVersion, envelope, requestHash,
                    command, token => returns.SaveDecisionAsync(orderId, supplierReturn, expectedVersion, envelope,
                        requestHash, command, token), cancellationToken);
            }
            else
            {
                var runner = returnTransactions ?? throw ReturnUnavailable();
                saved = await runner.ExecuteAsync(scope.CompanyId, async (exit, token) =>
                {
                    _ = await StageReturnExitAsync(scope, exit, stored.Return, envelope, token);
                    return await returns.SaveDecisionAsync(orderId, supplierReturn, expectedVersion, envelope, requestHash, command, token);
                }, token => RequireStillAsync(scope, permission, token), cancellationToken);
            }

            return new(await DiscloseReturnAsync(scope, permission, orderId, saved, cancellationToken, commandCommitted: true), IsReplay: false, envelope.CorrelationId, CommandReceiptProven: true);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            if (!approve) throw new ReturnReplayAfterAbort();
            var won = await FindReturnReplayAsync(scope, permission, returns, envelope, requestHash, command, cancellationToken);
            return won is null ? throw Store(exception) : await ReturnReplayedAsync(scope, permission, returns, orderId, won, cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw Store(exception);
        }
        catch (PurchasingServiceException exception) when (!exception.IsReplay && ReceiptReversalTerminal(exception))
        {
            return await ReturnTerminalAsync(scope, permission, returns, orderId, envelope, requestHash, command,
                new(exception.Status, exception.Code, exception.Errors, exception.Detail), cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw;
        }
    }

    private async Task<StoredPurchaseSupplierReturn> StageReturnAdjustmentAsync(Scope scope, string? permission,
        PurchaseSupplierReturnDraft draft, long? expectedOrderVersion, PurchasingWriteEnvelope envelope,
        string requestHash, string command, Func<CancellationToken, Task<StoredPurchaseSupplierReturn>> writeReturn,
        CancellationToken cancellationToken)
    {
        if (expectedOrderVersion is null || draft.UndoQuantity is null) throw ReturnUnavailable();
        var runner = receiptReversals ?? throw ReturnUnavailable();
        var request = new ReversePurchaseReceiptV1(expectedOrderVersion.Value.ToString(CultureInfo.InvariantCulture),
            draft.ReturnId, draft.ReturnLineId, draft.InventoryMovementId, Kg(draft.UndoQuantity.Value), Kg(draft.QuantityKg),
            draft.SourceBlock, draft.Reason.Trim(), draft.OccurredAtUtc);
        var write = new PurchaseReceiptReversalWriteV1(draft.PurchaseOrderId, draft.GoodsAcceptanceId, request,
            IsSupplierReturn: true, draft.ReplacementExpected, UnitCostText(draft.UnitCostTryPerKg), command, requestHash, draft.CostAllocation);
        return await runner.ExecuteWithWriteAsync(scope.CompanyId, write, envelope,
            (_, token) => writeReturn(token), token => RequireStillAsync(scope, permission, token), cancellationToken);
    }

    /// <summary>
    /// SAT-D306: Inventory stages the exit of the named acceptance's label at the recorded unit cost. Inventory owns the quantity cap
    /// (never more than the receipt), the allocation guard (KLN-D93) and the cost-difference guard (SAT-D371); its refusals reach
    /// the caller with its own code through the host. An answer for another movement fails closed.
    /// </summary>
    private static async Task<PurchaseSupplierReturnExitResultV1> StageReturnExitAsync(Scope scope, IPurchaseSupplierReturnExitV1 exit,
        PurchaseSupplierReturnDraft draft, PurchasingWriteEnvelope envelope, CancellationToken cancellationToken)
    {
        // SAT-D456: a quantity return that records its billed amount is measured on that amount. With a readable average no unit
        // cost is sent (Inventory leaves at the average); on the approved exception path the manual cost is sent with it.
        var amountPart = draft.LineageMode == PurchaseSupplierReturnLineageModeV1.Quantity ? draft.LineageParts?[0] : null;
        var amount = amountPart?.SupplierAmountTry;
        var sendsCost = amount is null || draft.CostBasis == PurchaseSupplierReturnCostBasis.ManualCostWithException;
        var result = await exit.StageExitAsync(new PurchaseSupplierReturnExitRequestV1(scope.CompanyId, draft.ReturnId, draft.ReturnLineId,
            draft.GoodsAcceptanceId, draft.InventoryMovementId, draft.SourceBlock, Kg(draft.QuantityKg),
            sendsCost ? UnitCostText(draft.UnitCostTryPerKg) : string.Empty,
            draft.OccurredAtUtc, draft.CostAllocation, draft.PurchaseOrderId,
            draft.UndoQuantity is { } undo ? Kg(undo) : null, draft.SourceLabelId, draft.LineageMode, draft.PieceCount, draft.LineageParts,
            // SAT-D393 on a quantity return: the stored manual cost reaches Inventory only through an approved exception.
            draft.LineageMode == PurchaseSupplierReturnLineageModeV1.Quantity
                && draft.CostBasis == PurchaseSupplierReturnCostBasis.ManualCostWithException ? true : null, amount), envelope, cancellationToken);
        if (result is null || result.InventoryMovementId != draft.InventoryMovementId) throw ReturnUnavailable();
        return result;
    }

    private static PurchaseSupplierReturnDraft WithStagedStockCost(PurchaseSupplierReturnDraft draft, PurchaseSupplierReturnExitResultV1 staged)
    {
        if (draft.LineageMode != PurchaseSupplierReturnLineageModeV1.Quantity || draft.LineageParts is not [{ SupplierAmountTry: not null } part]
            || draft.CostBasis != PurchaseSupplierReturnCostBasis.InvoiceUnitCost) return draft;
        if (!PurchaseSupplierReturnJsonV1.IsPositiveUnitCost(staged.UnitCostTryPerKg)) throw ReturnUnavailable();
        var cost = ParseUnitCost(staged.UnitCostTryPerKg!);
        return draft with { UnitCostTryPerKg = cost, LineageParts = [part with { UnitCostTryPerKg = cost }] };
    }

    /// <summary>
    /// SAT-D392: the invoice unit cost; ALS-D157: the order's price while no invoice bills the receipt; null when neither can be read.
    /// An unusable answer (non-positive, more than four decimals or out of range) is fail-closed, never rounded.
    /// </summary>
    private async Task<ReturnUnitCost?> ReadReturnCostAsync(Scope scope, string? permission, Guid goodsAcceptanceId, CancellationToken cancellationToken)
    {
        if (returnInvoiceCosts is null) return null;
        var answer = await GuardedAsync(scope, permission, () => returnInvoiceCosts.ReadAsync(scope.CompanyId, goodsAcceptanceId, cancellationToken),
            cancellationToken);
        if (answer is null || answer is { UnitCostTryPerKg: not null, OrderUnitCostTryPerKg: not null })
            throw new PurchasingServiceException(503, PurchaseSupplierReturnCodesV1.InvoiceCostInvalid);
        if ((answer.UnitCostTryPerKg ?? answer.OrderUnitCostTryPerKg) is not { } cost) return null;
        if (cost <= 0m || cost >= UnitCostUpperBound || decimal.Round(cost, UnitCostScale) != cost)
        {
            throw new PurchasingServiceException(503, PurchaseSupplierReturnCodesV1.InvoiceCostInvalid);
        }

        return new(cost, answer.UnitCostTryPerKg is null ? PurchaseSupplierReturnCostBasis.OrderUnitCost : PurchaseSupplierReturnCostBasis.InvoiceUnitCost);
    }

    private sealed record ReturnUnitCost(decimal UnitCostTryPerKg, PurchaseSupplierReturnCostBasis Basis)
    {
        public string ManualRefusal => Basis == PurchaseSupplierReturnCostBasis.OrderUnitCost
            ? PurchaseSupplierReturnCodesV1.OrderCostAvailable : PurchaseSupplierReturnCodesV1.InvoiceCostAvailable;
        public string Source => Basis == PurchaseSupplierReturnCostBasis.OrderUnitCost
            ? PurchaseSupplierReturnCostSourceV1.OrderUnitCost : PurchaseSupplierReturnCostSourceV1.InvoiceUnitCost;
    }

    // ---- replay / views ----------------------------------------------------------------------------

    private async Task<PurchaseSupplierReturnReplay?> FindReturnReplayAsync(Scope scope, string? permission, IPurchaseSupplierReturnStore returns,
        PurchasingWriteEnvelope envelope, string requestHash, string commandName, CancellationToken cancellationToken)
    {
        try
        {
            return await GuardedAsync(scope, permission, () => returns.FindReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }
    }

    private sealed class RecordedReturnTerminal(PurchasingServiceException response) : Exception
    { public PurchasingServiceException Response { get; } = response; }
    private sealed class ReturnReplayAfterAbort : Exception { }

    private async Task<PurchaseSupplierReturnResponseV1> ReturnReplayedAsync(Scope scope, string? permission, IPurchaseSupplierReturnStore returns,
        Guid orderId, PurchaseSupplierReturnReplay replay, CancellationToken cancellationToken, bool captureRecordedTerminal = false)
    {
        if (replay.Refusal is { } refusal)
        {
            var response = new PurchasingServiceException(refusal.Status, refusal.Code, refusal.Errors, isReplay: true, originalCorrelationId: replay.OriginalCorrelationId, detail: refusal.Detail);
            if (captureRecordedTerminal) throw new RecordedReturnTerminal(response);
            throw response;
        }

        if (replay.ReturnId is not { } returnId) throw new PurchasingServiceException(503, "service_unavailable");
        if (replay.Original is { } original)
        {
            if (original.Return.ReturnId != returnId) throw ReturnUnavailable();
            return new(await DiscloseReturnAsync(scope, permission, orderId, original, cancellationToken), IsReplay: true, replay.OriginalCorrelationId, CommandReceiptProven: true);
        }
        // Legacy attempts have no immutable snapshot. They remain readable without inventing a historical response.
        var stored = await GuardedAsync(scope, permission, () => returns.FindAsync(orderId, returnId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(503, "service_unavailable");
        return new(await DiscloseReturnAsync(scope, permission, orderId, stored, cancellationToken), IsReplay: true, replay.OriginalCorrelationId);
    }

    /// <summary>§7/§8: a terminal refusal is recorded under the key before it is answered; a same-key winner is answered as a replay.</summary>
    private async Task<PurchaseSupplierReturnResponseV1> ReturnTerminalAsync(Scope scope, string? permission, IPurchaseSupplierReturnStore returns,
        Guid orderId, PurchasingWriteEnvelope envelope, string requestHash, string commandName, PurchasingTerminalRefusal refusal,
        CancellationToken cancellationToken, bool captureRecordedTerminal = false)
    {
        await RequireStillAsync(scope, permission, cancellationToken);
        try
        {
            await returns.RecordRefusalAsync(envelope, requestHash, commandName, refusal, cancellationToken);
        }
        catch (PurchasingStoreException exception) when (exception.Code == PurchasingStoreCodes.ConcurrentChange)
        {
            if (captureRecordedTerminal) throw new ReturnReplayAfterAbort();
            var won = await FindReturnReplayAsync(scope, permission, returns, envelope, requestHash, commandName, cancellationToken);
            if (won is not null) return await ReturnReplayedAsync(scope, permission, returns, orderId, won, cancellationToken);
        }
        catch (PurchasingStoreException exception)
        {
            throw Store(exception);
        }

        var response = new PurchasingServiceException(refusal.Status, refusal.Code, refusal.Errors, detail: refusal.Detail);
        if (captureRecordedTerminal) throw new RecordedReturnTerminal(response);
        throw response;
    }

    private static StoredPurchaseSupplierReturn RequireOwnReturn(Scope scope, Guid orderId, StoredPurchaseSupplierReturn stored) =>
        stored.CompanyId != scope.CompanyId || stored.Return.PurchaseOrderId != orderId ? throw ReturnUnavailable() : stored;

    private async Task<PurchaseSupplierReturnViewV1> DiscloseReturnAsync(Scope scope, string? permission, Guid orderId,
        StoredPurchaseSupplierReturn stored, CancellationToken cancellationToken, bool commandCommitted = false)
    {
        // Stored replay snapshots retain their original facts; disclosure always belongs to the current caller.
        // S03: a committed mutation is not converted to a command refusal by a later permission measurement.
        if (!commandCommitted) await RequireStillAsync(scope, permission, cancellationToken);
        var disclosure = await DiscloseAsync(scope, cancellationToken);
        return ReturnView(RequireOwnReturn(scope, orderId, stored), disclosure);
    }

    private static PurchaseSupplierReturnViewV1 ReturnView(StoredPurchaseSupplierReturn stored, string disclosure)
    {
        var item = stored.Return;
        var visible = string.Equals(disclosure, PurchasingPriceDisclosureV1.Visible, StringComparison.Ordinal);
        return new(stored.CompanyId, item.ReturnId, item.ReturnLineId, item.PurchaseOrderId, item.PurchaseOrderLineId, item.GoodsAcceptanceId,
            item.InventoryMovementId, item.Status.ToString(), stored.Version.ToString(CultureInfo.InvariantCulture), item.SourceBlock,
            Kg(item.QuantityKg), item.CostBasis.ToString(), visible ? UnitCostText(item.UnitCostTryPerKg) : null, item.ReplacementExpected, item.Reason,
            item.OccurredAtUtc, stored.RequestedBy, stored.RequestedAtUtc, stored.DecidedBy, stored.DecidedAtUtc, stored.DecisionReason,
            item.ExpectedPurchaseOrderVersion?.ToString(CultureInfo.InvariantCulture), item.UndoQuantity is { } undo ? Kg(undo) : null,
            item.CostAllocation, item.CostAllocationSources, item.SourceLabelId, item.LineageMode?.ToString(), item.PieceCount,
            item.LineageParts?.Select(part => new PurchaseSupplierReturnLineagePartViewV1(part.GoodsAcceptanceId, part.PurchaseOrderId,
                part.PurchaseOrderLineId, part.ReturnLineId, part.InventoryMovementId, Kg(part.QuantityKg), part.CostBasis.ToString(),
                visible ? UnitCostText(part.UnitCostTryPerKg) : null, part.PieceCount, part.PendingKg, part.Invoiced,
                visible && part.SupplierUnitPriceTry is { } supplierPrice ? UnitCostText(supplierPrice) : null, part.SupplierPieceQuantity,
                visible && part.SupplierAmountTry is { } supplierAmount ? supplierAmount.ToString("0.##", CultureInfo.InvariantCulture) : null,
                visible ? part.SupplierPriceSource : null)).ToArray())
        {
            PriceDisclosure = visible ? PurchasingPriceDisclosureV1.Visible : PurchasingPriceDisclosureV1.Withheld,
        };
    }

    private static string UnitCostText(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static decimal ParseUnitCost(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static PurchasingServiceException ReturnUnavailable() => new(503, PurchaseSupplierReturnCodesV1.Unavailable);
}

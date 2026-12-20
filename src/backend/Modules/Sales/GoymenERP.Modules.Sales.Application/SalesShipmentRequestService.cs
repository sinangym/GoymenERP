using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-109 — sürümlü sevk talebi (DEC-SAL-003, K-04). The K3 skeleton of <see cref="SalesContractCommitmentService"/>: the own name
/// measured before anything is read, after every awaited read and right before the single save; the replay before any read; one
/// save writes the line ledger, the appended revisions, the attempt and the audit; a stale version or a request above the line is
/// recorded under the key. The order is read from the Sales order store (same module); the shipped quantity of the line is the
/// delivery owner's answer (<see cref="ISalesOrderDeliveryReadPortV1"/>) — a revision or a withdrawal needs it (without it: 503,
/// never a guessed zero). Nothing here moves stock; Logistics is never written.
/// </summary>
public sealed class SalesShipmentRequestService(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    ICorrelationContext correlation,
    ISalesShipmentRequestStore requests,
    ISalesOrderDraftStore orders,
    ISalesOrderDeliveryReadPortV1? deliveries = null,
    ISalesContractCommitmentStore? determinations = null,
    ISalesShippedQuantityConversionPortV1? shippedConversion = null) : ISalesShipmentRequestService
{
    private const string WritePermission = SalesPermissionManifestV1.OrdersDeliveryScheduleWrite;
    private const string ReadPermission = SalesPermissionManifestV1.DraftsRead;

    private static readonly SalesDraftStateAudit RequestedAudit =
        new("sales.shipment-request.requested.v1", "RequestShipment", "Sevk talebi kaydedildi");

    private static readonly SalesDraftStateAudit RevisedAudit =
        new("sales.shipment-request.revised.v1", "ReviseShipmentRequest", "Sevk talebinin yeni sürümü kaydedildi");

    private static readonly SalesDraftStateAudit WithdrawnAudit =
        new("sales.shipment-request.remainder-withdrawn.v1", "WithdrawShipmentRequestRemainder", "Sevk talebinin kalanı geri çekildi");

    public Task<SalesShipmentRequestCommandResult> RequestAsync(Guid orderId, Guid orderLineId,
        CreateSalesShipmentRequestRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestId = Guid.NewGuid();
        var quantity = ParseQuantity(request.Quantity);
        return ChangeAsync(orderId, orderLineId, null, SalesShipmentRequestCommands.RequestV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.Quantity, request.RequestedDate, request.DeliveryAddress }, metadata, needsShipped: false,
            (ledger, line, _, actor, version, now) =>
                ledger.Request(version, requestId, line, quantity, request.RequestedDate, request.DeliveryAddress, actor, now),
            RequestedAudit, cancellationToken);
    }

    public Task<SalesShipmentRequestCommandResult> ReviseAsync(Guid orderId, Guid orderLineId, Guid requestId,
        ReviseSalesShipmentRequestRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var quantity = ParseQuantity(request.Quantity);
        return ChangeAsync(orderId, orderLineId, requestId, SalesShipmentRequestCommands.ReviseV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.Quantity, request.RequestedDate, request.DeliveryAddress, request.Reason }, metadata,
            needsShipped: true,
            (ledger, line, shipped, actor, version, now) => ledger.Revise(version, requestId, line, quantity, request.RequestedDate,
                request.DeliveryAddress, shipped, actor, request.Reason, now),
            RevisedAudit, cancellationToken);
    }

    public Task<SalesShipmentRequestCommandResult> WithdrawRemainderAsync(Guid orderId, Guid orderLineId, Guid requestId,
        WithdrawSalesShipmentRequestRemainderRequest request, SalesCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeAsync(orderId, orderLineId, requestId, SalesShipmentRequestCommands.WithdrawRemainderV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.Reason }, metadata, needsShipped: true,
            (ledger, _, shipped, actor, version, now) => ledger.WithdrawRemainder(version, requestId, shipped, actor, request.Reason, now),
            WithdrawnAudit, cancellationToken);
    }

    public async Task<SalesOrderShipmentRequestsResponse> GetOrderRequestsAsync(Guid orderId,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        if (orderId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var draft = await StoreAsync(scope, ReadPermission, () => orders.FindDraftAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new SalesDraftServiceException(404, "not_found");
        var ledgers = await StoreAsync(scope, ReadPermission,
            () => requests.ListOrderShipmentRequestsAsync(orderId, cancellationToken), cancellationToken);
        var shipped = await ShippedAsync(scope, ReadPermission, draft, required: false, cancellationToken);
        return new SalesOrderShipmentRequestsResponse(orderId,
            [.. ledgers.Select(ledger => View(ledger, draft, shipped))],
            [.. draft.Lines.Select(line => new SalesShipmentRequestLineHoldView(line.Id,
                SalesShipmentRequestLine.HoldOf(draft, line).ToString()))]);
    }

    private async Task<SalesShipmentRequestCommandResult> ChangeAsync(Guid orderId, Guid orderLineId, Guid? requestId,
        string commandName, string expectedVersionText, object canonical, SalesCommandMetadata metadata, bool needsShipped,
        Func<SalesShipmentRequestLedger, SalesShipmentRequestLine, decimal, string, long, DateTimeOffset, SalesShipmentRequestRevision> change,
        SalesDraftStateAudit audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(WritePermission, cancellationToken);
        long expectedVersion;
        try
        {
            expectedVersion = SalesShipmentRequestJson.ParseVersion(expectedVersionText);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        var requestHash = SalesContractCommitmentHash.Compute(commandName, orderLineId, requestId, new { orderId, canonical });
        var envelope = new SalesDraftWriteEnvelope(scope.ActorId, WritePermission, scope.RoleCodes, metadata.CorrelationId,
            metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);
        var replay = await FindReplayAsync(scope, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (orderId == Guid.Empty || orderLineId == Guid.Empty || requestId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var draft = await StoreAsync(scope, WritePermission, () => orders.FindDraftAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new SalesDraftServiceException(404, "not_found");
        var line = SalesShipmentRequestLine.Of(draft, orderLineId) ?? throw new SalesDraftServiceException(404, "not_found");
        SalesDeterminationFence? determinationFence = null;
        if (determinations is not null)
        {
            // R6: a line bound to a bağlantı takes requests only up to its determined product quantity.
            var determined = await StoreAsync(scope, WritePermission,
                () => determinations.FindLineDeterminationAsync(orderLineId, cancellationToken), cancellationToken);
            line = line with { DeterminedQuantity = determined };
            // S16: the save re-reads the determination under the sales order line lock; a share moved meanwhile refuses (409).
            determinationFence = new SalesDeterminationFence(orderLineId, determined);
        }
        var shippedByLine = needsShipped
            ? await ShippedAsync(scope, WritePermission, draft, required: true, cancellationToken)
            : null;
        // A4 / S29: a shipment of this line in another unit without a verified conversion is unknown — the change waits (503).
        var shipped = shippedByLine is null ? 0m
            : shippedByLine.TryGetValue(orderLineId, out var value)
                ? value ?? throw new SalesDraftServiceException(503, "service_unavailable")
                : 0m;

        await RequireStillAsync(scope, WritePermission, cancellationToken);
        SalesShipmentRequestStoreResult result;
        try
        {
            result = await requests.ChangeShipmentRequestsAsync(envelope, requestHash, commandName, orderId, orderLineId, line.UnitId,
                (ledger, now) => change(ledger, line, shipped, scope.ActorId, expectedVersion, now), audit,
                new SalesOrderVersionFence(orderId, draft.Version), cancellationToken, determinationFence);
        }
        catch (SalesVersionConflictException exception)
        {
            return await TerminalAsync(scope, envelope, requestHash, commandName, orderLineId,
                new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ShipmentRequestExceedsLine)
        {
            return await TerminalAsync(scope, envelope, requestHash, commandName, orderLineId,
                new SalesDraftTerminalRefusal(422, SalesShipmentRequestProblemCodesV1.ExceedsLine, [new("quantity", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ShipmentRequestAboveDetermination)
        {
            // R6: the extra share needs its own product determination revision first (the screen offers it on the same page).
            throw new SalesDraftServiceException(422, exception.Code, [new("quantity", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            throw new SalesDraftServiceException(409, SalesDraftProblemCodesV1.StateConflict, [new("state", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ShipmentRequestNotFound)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
        catch (SalesRuleException exception)
        {
            var field = exception.Code switch
            {
                SalesRuleCodes.ShipmentRequestAddressTooLong => "deliveryAddress",
                SalesRuleCodes.ContractReasonRequired or SalesRuleCodes.ContractReasonTooLong => "reason",
                _ => "quantity",
            };
            throw new SalesDraftServiceException(422, exception.Code, [new(field, exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return new SalesShipmentRequestCommandResult(View(result.Ledger, draft, shippedByLine),
            result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId);
    }

    /// <summary>
    /// The delivery owner's shipped totals of the order's lines, each in the line's order unit (A4 / S29: another unit only through
    /// a verified conversion, else that line is null = unknown); the whole answer is null when not required and unavailable. A
    /// malformed answer (another company or order, negative, delivered above shipped) is 503 reference_provider_invalid.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, decimal?>?> ShippedAsync(Scope scope, string permission, SalesOrderDraft draft,
        bool required, CancellationToken cancellationToken)
    {
        var orderId = draft.Id;
        if (deliveries is null)
        {
            if (required)
            {
                throw new SalesDraftServiceException(503, "service_unavailable");
            }

            return null;
        }

        SalesOrderDeliveryReadAnswerV1 answer;
        try
        {
            answer = await deliveries.ReadOrderDeliveriesAsync(orderId, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            if (required)
            {
                throw new SalesDraftServiceException(503, "service_unavailable");
            }

            return null;
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (answer is null || answer.CompanyId != scope.CompanyId || answer.OrderId != orderId)
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        IReadOnlyDictionary<Guid, decimal?> totals;
        try
        {
            totals = await SalesShippedInUnit.SumAsync(scope.CompanyId, [answer],
                draft.AllLines.ToDictionary(line => line.Id, line => line.OrderUnit.UnitId), shippedConversion, cancellationToken);
        }
        catch (SalesShippedAnswerInvalidException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return totals;
    }

    private async Task<SalesShipmentRequestCommandResult> ReplayedAsync(Scope scope, SalesShipmentRequestReplay replay,
        CancellationToken cancellationToken)
    {
        if (replay.Refusal is { } refusal)
        {
            throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors, isReplay: true,
                originalCorrelationId: replay.OriginalCorrelationId);
        }

        var ledger = replay.Ledger!;
        var draft = await StoreAsync(scope, WritePermission, () => orders.FindDraftAsync(ledger.OrderId, cancellationToken),
            cancellationToken) ?? throw new SalesDraftServiceException(404, "not_found");
        var shipped = await ShippedAsync(scope, WritePermission, draft, required: false, cancellationToken);
        return new SalesShipmentRequestCommandResult(View(ledger, draft, shipped), true, replay.OriginalCorrelationId);
    }

    private async Task<SalesShipmentRequestCommandResult> TerminalAsync(Scope scope, SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid orderLineId, SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken)
    {
        await RequireStillAsync(scope, WritePermission, cancellationToken);
        try
        {
            await requests.RecordShipmentRequestRefusalAsync(envelope, requestHash, commandName, orderLineId, refusal, cancellationToken);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, envelope, requestHash, commandName, cancellationToken);
            if (won is not null)
            {
                return await ReplayedAsync(scope, won, cancellationToken);
            }
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors);
    }

    private Task<SalesShipmentRequestReplay?> FindReplayAsync(Scope scope, SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken) =>
        StoreAsync(scope, WritePermission,
            () => requests.FindShipmentRequestReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);

    internal static SalesLineShipmentRequestsView View(SalesShipmentRequestLedger ledger, SalesOrderDraft draft,
        IReadOnlyDictionary<Guid, decimal?>? shippedByLine)
    {
        var line = draft.AllLines.FirstOrDefault(item => item.Id == ledger.OrderLineId);
        var lineQuantity = line?.Quantity.Value ?? 0m;
        // A4: an unknown total (another unit, no verified conversion) is shown as not known, never as 0 shipped.
        decimal? recorded = shippedByLine is null ? null : shippedByLine.TryGetValue(ledger.OrderLineId, out var value) ? value : 0m;
        var shippedKnown = recorded is not null;
        var shipped = recorded ?? 0m;
        var statuses = ledger.Statuses(shipped);
        return new SalesLineShipmentRequestsView(ledger.OrderId, ledger.OrderLineId, ledger.UnitId, Text(lineQuantity),
            Text(ledger.RequestedQuantity), Text(statuses.Sum(item => item.Open)),
            Text(Math.Max(0m, lineQuantity - ledger.RequestedQuantity)), shippedKnown,
            ledger.Version.ToString(CultureInfo.InvariantCulture),
            [.. statuses.Select(status => new SalesShipmentRequestView(status.Current.RequestId, status.Current.Revision,
                Text(status.Current.Quantity), Text(status.Shipped), Text(status.Open), status.Current.RequestedDate,
                status.Current.DeliveryAddress,
                [.. ledger.Revisions.Where(item => item.RequestId == status.Current.RequestId).Select(item =>
                    new SalesShipmentRequestRevisionView(item.Revision, Text(item.Quantity), Text(item.Delta), item.RequestedDate,
                        item.DeliveryAddress, item.Change.ToString(), item.RecordedBy, item.RecordedAtUtc, item.Reason))]))]);
    }

    private static string Text(decimal value) => SalesContractCommitmentJson.Text(value);

    private static decimal ParseQuantity(string text)
    {
        try
        {
            return SalesContractJson.ParseDecimal(text, positive: true);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("quantity", "validation_failed")]);
        }
    }

    // ---- fences -------------------------------------------------------------------------------------------------------------

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            throw new SalesDraftServiceException(401, "unauthenticated");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (!ErpPermissions.IsKnown(permission))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var measured = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!measured.IsGranted || !measured.IsCompanyWide || !Matches(companyId, actorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        return new Scope(companyId, actorId, [.. measured.RoleCodes.Order(StringComparer.Ordinal)]);
    }

    private async Task RequireStillAsync(Scope scope, string permission, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }

    private bool Matches(Guid companyId, string actorId) =>
        currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && companyContext.IsResolved
        && companyContext.CompanyId == companyId
        && currentUser.CanAccessCompany(companyId);

    private async Task<T> StoreAsync<T>(Scope scope, string permission, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        T result;
        try
        {
            result = await read();
        }
        catch (SalesDraftStoreException exception)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw Store(exception);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    private static SalesDraftServiceException Store(SalesDraftStoreException exception) => exception.Code switch
    {
        SalesDraftStoreCodes.SameKeyPayloadMismatch => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch, innerException: exception),
        SalesDraftStoreCodes.ConcurrentChange => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.ConcurrentChange, innerException: exception),
        SalesDraftStoreCodes.CompanyContextMismatch => new SalesDraftServiceException(403, "forbidden", innerException: exception),
        SalesDraftStoreCodes.ValueDoesNotFit => new SalesDraftServiceException(422, "validation_failed", [new("shipmentRequest", exception.Code)], innerException: exception),
        _ => new SalesDraftServiceException(503, "service_unavailable", innerException: exception),
    };

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}

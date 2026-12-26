using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Quantities;
using GoymenERP.Modules.Logistics.Domain.Returns;

namespace GoymenERP.Modules.Logistics.Application;

/// <summary>
/// SAT-D546: refused return goods leave again. A document of its own with its own cancellation; no sale, invoice or account
/// movement. Goods that entered stock leave Inventory's blocked balance in the same transaction and come back to it on
/// cancellation; goods refused before entry only get the document.
/// </summary>
public sealed class LogisticsCustomerReturnSendBackService(
    ILogisticsCustomerReturnScopeV1 scopes,
    ILogisticsCustomerReturnStoreV1 returns,
    ILogisticsCustomerReturnSendBackStoreV1 store,
    ILogisticsCustomerReturnTransactionRunnerV1 transactions,
    LogisticsCustomerReturnBindingsV1 bindings,
    ICorrelationContext correlation,
    TimeProvider timeProvider) : ILogisticsCustomerReturnSendBackServiceV1
{
    private const int ReasonLimit = 1000;

    public async Task<CustomerReturnSendBackResponseV1> RecordAsync(Guid customerReturnId, RecordCustomerReturnSendBackV1 request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (customerReturnId == Guid.Empty || request.SendBackId == Guid.Empty) throw Invalid("sendBackId");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > ReasonLimit) throw Invalid("reason");
        if (request.PieceCount is <= 0) throw Invalid("pieceCount");
        if (request.OccurredAtUtc > timeProvider.GetUtcNow().AddMinutes(5)) throw Invalid("occurredAtUtc");

        var scope = await scopes.RequireAsync(bindings.DecisionPermission, cancellationToken);
        var envelope = Envelope(scope, metadata);
        var hash = LogisticsRequestHash.Compute(LogisticsCustomerReturnSendBackCommandsV1.Record, customerReturnId, request);
        // Approved and Rejected are final, so the branch read here cannot change under the write transaction.
        var peek = await RequireReturnAsync(scope, customerReturnId, cancellationToken);

        async Task<CustomerReturnSendBackResponseV1> WriteAsync(ILogisticsCustomerReturnSendBackStockV1? stock, CancellationToken token)
        {
            var replay = await store.FindSendBackByKeyAsync(LogisticsCustomerReturnSendBackCommandsV1.Record, envelope.IdempotencyKey, token);
            if (replay is not null)
            {
                RequireSame(replay.Document.RecordedBy, replay.CreateRequestHash, scope, hash);
                return new(View(replay), true, replay.CreateCorrelationId);
            }

            if (await store.FindSendBackAsync(request.SendBackId, token) is not null)
                throw new LogisticsCustomerReturnServiceException(409, LogisticsProblemCodesV1.ConcurrentChange);
            var source = await RequireReturnAsync(scope, customerReturnId, token);
            var quantity = Parse(request.Quantity, source.Quantity.Unit, "quantity");
            if (source.PieceCount is null && request.PieceCount is not null
                || source.PieceCount is not null && request.PieceCount is null) throw Invalid("pieceCount");
            if (request.OccurredAtUtc < source.OccurredAtUtc) throw Invalid("occurredAtUtc");
            var entered = source.Status == CustomerReturnStatus.Approved;
            decimal? measuredKg = null;
            if (entered && source.Quantity.Unit == QuantityUnit.Piece)
                measuredKg = Parse(request.MeasuredKg, QuantityUnit.Kilogram, "measuredKg").Value;
            else if (request.MeasuredKg is not null) throw Invalid("measuredKg");

            var earlier = await store.ListSendBacksAsync(customerReturnId, token);
            var document = CustomerReturnSendBack.Record(request.SendBackId, source, earlier.Select(item => item.Document).ToArray(),
                quantity, request.PieceCount, request.Reason, scope.ActorId, request.OccurredAtUtc, timeProvider.GetUtcNow(),
                entered ? Guid.NewGuid() : null);
            if (entered)
            {
                var piecesOfUnit = source.Quantity.Unit == QuantityUnit.Piece;
                if (piecesOfUnit && quantity.Value != decimal.Truncate(quantity.Value)) throw Invalid("quantity");
                await stock!.SendBackAsync(new(scope.CompanyId, document.Id, source.Id, document.InventoryMovementId!.Value,
                    measuredKg ?? quantity.Value, document.OccurredAtUtc,
                    piecesOfUnit ? checked((int)quantity.Value) : request.PieceCount), envelope, token);
            }

            await store.AddSendBackAsync(envelope, hash, document, measuredKg, token);
            return new(View(document, measuredKg), false, envelope.CorrelationId);
        }

        return await RunAsync(scope, peek.Status == CustomerReturnStatus.Approved, WriteAsync, cancellationToken);
    }

    public async Task<CustomerReturnSendBackResponseV1> CancelAsync(Guid sendBackId, CancelCustomerReturnSendBackV1 request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (sendBackId == Guid.Empty) throw Invalid("sendBackId");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > ReasonLimit) throw Invalid("reason");
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expected) || expected <= 0)
            throw Invalid("expectedVersion");

        var scope = await scopes.RequireAsync(bindings.DecisionPermission, cancellationToken);
        var envelope = Envelope(scope, metadata);
        var hash = LogisticsRequestHash.Compute(LogisticsCustomerReturnSendBackCommandsV1.Cancel, sendBackId, request);
        var peek = await RequireDocumentAsync(scope, sendBackId, cancellationToken);

        async Task<CustomerReturnSendBackResponseV1> WriteAsync(ILogisticsCustomerReturnSendBackStockV1? stock, CancellationToken token)
        {
            var replay = await store.FindSendBackByKeyAsync(LogisticsCustomerReturnSendBackCommandsV1.Cancel, envelope.IdempotencyKey, token);
            if (replay is not null)
            {
                RequireSame(replay.Document.CancelledBy!, replay.CancelRequestHash!, scope, hash);
                return new(View(replay), true, replay.CancelCorrelationId!);
            }

            var found = await RequireDocumentAsync(scope, sendBackId, token);
            found.Document.Cancel(expected, scope.ActorId, request.Reason, timeProvider.GetUtcNow());
            if (found.Document.InventoryMovementId is not null)
                await stock!.CancelSendBackAsync(sendBackId, found.Document.CancelledAtUtc!.Value, envelope, token);
            await store.CancelSendBackAsync(envelope, hash, found.Document, token);
            return new(View(found.Document, found.MeasuredKg), false, envelope.CorrelationId);
        }

        return await RunAsync(scope, peek.Document.InventoryMovementId is not null, WriteAsync, cancellationToken);
    }

    public async Task<CustomerReturnSendBackListViewV1> ListAsync(Guid customerReturnId, CancellationToken cancellationToken = default)
    {
        if (customerReturnId == Guid.Empty) throw new LogisticsCustomerReturnServiceException(404, "not_found");
        var scope = await scopes.RequireAsync(bindings.ReadPermission, cancellationToken);
        var source = await returns.FindAsync(customerReturnId, cancellationToken);
        if (source is null || source.CompanyId != scope.CompanyId)
            throw new LogisticsCustomerReturnServiceException(404, "not_found");
        var found = await store.ListSendBacksAsync(customerReturnId, cancellationToken);
        await scopes.RequireStillAsync(scope, bindings.ReadPermission, cancellationToken);
        var sent = found.Where(item => item.Document.Status == CustomerReturnSendBackStatus.Recorded)
            .Sum(item => item.Document.Quantity.Value);
        return new(source.Id, source.Status.ToString(), Text(source.Quantity.Value), source.Quantity.Unit.ToString(), Text(sent),
            source.PieceCount, found.Select(View).ToArray());
    }

    private async Task<CustomerReturnSendBackResponseV1> RunAsync(LogisticsCustomerReturnScopeV1 scope, bool stock,
        Func<ILogisticsCustomerReturnSendBackStockV1?, CancellationToken, Task<CustomerReturnSendBackResponseV1>> write,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!stock)
                return await transactions.ExecuteLogisticsAsync(scope.CompanyId, token => write(null, token),
                    token => scopes.RequireStillAsync(scope, bindings.DecisionPermission, token), cancellationToken);
            return await transactions.ExecuteApprovalAsync(scope.CompanyId, async (held, token) =>
            {
                await held.RequireStillAsync(token);
                return await write(held as ILogisticsCustomerReturnSendBackStockV1
                    ?? throw new LogisticsCustomerReturnServiceException(503, LogisticsCustomerReturnCodesV1.InventoryUnavailable), token);
            }, async (held, token) =>
            {
                await scopes.RequireStillAsync(scope, bindings.DecisionPermission, token);
                await held.RequireStillAsync(token);
            }, cancellationToken);
        }
        catch (CustomerReturnVersionConflictException exception)
        {
            throw new LogisticsCustomerReturnServiceException(409, LogisticsCustomerReturnCodesV1.VersionConflict,
                [new("expectedVersion", "version_conflict")], expectedVersion: exception.ExpectedVersion,
                currentVersion: exception.CurrentVersion);
        }
        catch (CustomerReturnRuleException exception)
        {
            throw new LogisticsCustomerReturnServiceException(409, exception.Code, [new("quantity", exception.Code)]);
        }
        catch (ArgumentOutOfRangeException) { throw Invalid("quantity"); }
    }

    private async Task<CustomerReturn> RequireReturnAsync(LogisticsCustomerReturnScopeV1 scope, Guid customerReturnId,
        CancellationToken cancellationToken)
    {
        var found = await returns.FindAsync(customerReturnId, cancellationToken);
        await scopes.RequireStillAsync(scope, bindings.DecisionPermission, cancellationToken);
        return found is null || found.CompanyId != scope.CompanyId
            ? throw new LogisticsCustomerReturnServiceException(404, "not_found") : found;
    }

    private async Task<CustomerReturnSendBackRecordV1> RequireDocumentAsync(LogisticsCustomerReturnScopeV1 scope, Guid sendBackId,
        CancellationToken cancellationToken)
    {
        var found = await store.FindSendBackAsync(sendBackId, cancellationToken);
        await scopes.RequireStillAsync(scope, bindings.DecisionPermission, cancellationToken);
        return found is null || found.Document.CompanyId != scope.CompanyId
            ? throw new LogisticsCustomerReturnServiceException(404, "not_found") : found;
    }

    private static void RequireSame(string actor, string requestHash, LogisticsCustomerReturnScopeV1 scope, string hash)
    {
        if (actor != scope.ActorId.Trim() || requestHash != hash)
            throw new LogisticsCustomerReturnServiceException(409, LogisticsProblemCodesV1.SameKeyPayloadMismatch);
    }

    private static Quantity Parse(string? value, QuantityUnit unit, string field) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m
            && parsed < 1_000_000_000_000_000m && Quantity.SignificantDecimals(parsed) <= (unit == QuantityUnit.Kilogram ? Quantity.KilogramScale : 0)
            ? Quantity.Positive(parsed, unit) : throw Invalid(field);

    private static LogisticsCustomerReturnServiceException Invalid(string field) =>
        new(422, "validation_failed", [new(field, "validation_failed")]);

    private static string Text(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static CustomerReturnSendBackViewV1 View(CustomerReturnSendBackRecordV1 record) => View(record.Document, record.MeasuredKg);

    private static CustomerReturnSendBackViewV1 View(CustomerReturnSendBack item, decimal? measuredKg) => new(item.Id,
        item.CustomerReturnId, Text(item.Quantity.Value), item.Quantity.Unit.ToString(), item.PieceCount,
        measuredKg is { } kg ? Text(kg) : null, item.Reason, item.RecordedBy, item.OccurredAtUtc, item.Status.ToString(),
        item.Version.ToString(CultureInfo.InvariantCulture), item.CancelledBy, item.CancelledAtUtc, item.CancellationReason);

    private LogisticsWriteEnvelope Envelope(LogisticsCustomerReturnScopeV1 scope, LogisticsCommandMetadata metadata) =>
        new(scope.ActorId, bindings.DecisionPermission, scope.RoleCodes, metadata.CorrelationId, metadata.CausationId,
            metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);
}

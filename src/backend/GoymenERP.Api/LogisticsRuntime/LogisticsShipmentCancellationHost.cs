using System.Data;
using System.Data.Common;
using System.Globalization;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static GoymenERP.Modules.Logistics.Application.Contracts.LogisticsShipmentCancellationV1;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>
/// AG-081: one Serializable transaction per command. On approval the order line is locked, the invoice range is read and locked,
/// Inventory stages the single reversing entry and Logistics records the decision; any refusal rolls all of it back. Nothing is
/// sent to the tax authority.
/// </summary>
public sealed class LogisticsShipmentCancellationHost(LogisticsDbContext db, LogisticsStore store, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, IAuditTransactionWriterV1 auditWriter,
    ISettingsPrerequisiteProvider settings, ISalesOrderLineSerializationLockBinderV1 lineLocks, TimeProvider clock,
    ISalesShipmentPaymentParticipantFactoryV1? payments = null)
{
    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> Roles, string Permission);

    public Task<ShipmentCancellationViewV1> RequestAsync(Guid instructionId, RequestShipmentCancellationV1 request,
        LogisticsCommandMetadata metadata, CancellationToken token = default) =>
        RunAsync(LogisticsPermissionManifestV1.ShipmentCancellationsRequest, [], async scope =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (instructionId == Guid.Empty || request.CancellationId == Guid.Empty || request.ShipmentId == Guid.Empty
                || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > ShipmentCancellation.ReasonMaximumLength)
                throw Error(422, Invalid);
            var envelope = Envelope(scope, metadata);
            var hash = LogisticsRequestHash.Compute(RequestCommand, instructionId, request);
            var cancellation = ShipmentCancellation.Request(request.CancellationId, scope.CompanyId, instructionId, request.ShipmentId,
                request.Reason, scope.ActorId, clock.GetUtcNow());
            var result = await store.RequestShipmentCancellationAsync(envelope, hash, cancellation,
                Version(request.ExpectedInstructionVersion), token) ?? throw Error(404, "not_found");
            return await ViewAsync(request.CancellationId, result, token);
        }, token);

    public Task<ShipmentCancellationViewV1> ApproveAsync(Guid cancellationId, ApproveShipmentCancellationV1 request,
        LogisticsCommandMetadata metadata, CancellationToken token = default) =>
        RunAsync(LogisticsPermissionManifestV1.ShipmentCancellationsDecision, [ErpPermissions.InventoryPhysicalAllocationWrite], async scope =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (cancellationId == Guid.Empty || request.InventoryMovementId == Guid.Empty) throw Error(422, Invalid);
            var expected = Version(request.ExpectedVersion);
            var envelope = Envelope(scope, metadata);
            var hash = LogisticsRequestHash.Compute(ApproveCommand, cancellationId, request);
            var found = await store.FindShipmentCancellationAsync(cancellationId, token) ?? throw Error(404, "not_found");
            var shipmentId = found.Cancellation.ShipmentId;
            var documentRequired = found.EDispatchNumbers.Count > 0;
            if (!await store.HasRecordedAttemptAsync(ApproveCommand, envelope.IdempotencyKey, token))
            {
                found.Cancellation.RequireDecision(expected, scope.ActorId);
                var instruction = (await store.FindInstructionAsync(found.Cancellation.LoadingInstructionId, token))?.Instruction
                    ?? throw Error(404, "not_found");
                var shipment = instruction.RequireShipmentCancellable(shipmentId);
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction!.GetDbTransaction();
                // The customer's used collection is given back first (account lock), in this same transaction.
                if (payments is not null)
                {
                    await using var payment = await payments.EnlistAsync(connection, transaction, scope.CompanyId, token);
                    await payment.ReverseAsync(new SalesShipmentPaymentReverseRequestV1(scope.CompanyId, shipmentId),
                        new SalesShipmentPaymentMetadataV1(scope.ActorId, scope.Permission, [.. scope.Roles], envelope.CorrelationId, envelope.CausationId,
                            envelope.IdempotencyKey, envelope.SourceChannel), token);
                }

                await lineLocks.Bind(connection, transaction).AcquireAsync(
                    instruction.Lines.Single(line => line.Id == shipment.LineId).Source.LineId, token);
                switch (await SalesShipmentInvoiceFenceV1.ReadAsync(connection, transaction, company, shipmentId, token))
                {
                    case SalesShipmentInvoiceHoldV1.Invoiced: throw Error(409, Invoiced);
                    case SalesShipmentInvoiceHoldV1.FinalizedBefore: throw Error(409, CostRecorded);
                }
                // No stock comes back before the goods are verified back (the same refusal the decision gives).
                var back = request.GoodsReturn ?? throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelReturnNotVerified,
                    "Malın geri döndüğü doğrulanmadan sevk iptali onaylanamaz.");
                await using var stock = await InventoryDefiniteShipmentReversalParticipant.EnlistAsync(connection, transaction,
                    scope.CompanyId, settings, token, clock);
                await stock.StageAsync(new InventoryDefiniteShipmentReversalRequestV1(scope.CompanyId, shipmentId, cancellationId, request.InventoryMovementId, clock.GetUtcNow(),
                    back.VerifiedOn, back.Reference),
                    new InventoryCommandMetadata(scope.ActorId, ErpPermissions.InventoryPhysicalAllocationWrite, scope.Roles,
                        envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey, envelope.SourceChannel), token);
            }

            var result = await store.DecideShipmentCancellationAsync(envelope, hash, ApproveCommand, cancellationId,
                (cancellation, instruction, now) =>
                {
                    cancellation.Approve(expected, scope.ActorId,
                        request.GoodsReturn is { } verified ? new ShipmentReturnEvidence(verified.VerifiedOn, verified.Reference) : null,
                        request.OfficialDocument is { } document ? new OfficialDispatchCancellationDocument(document.Number, document.IssuedOn) : null,
                        documentRequired, request.InventoryMovementId, now, request.Note, SalesBusinessDay.DateOf(now));
                    instruction.CancelShipment(instruction.Version, shipmentId, now);
                }, token) ?? throw Error(404, "not_found");
            return await ViewAsync(cancellationId, result, token);
        }, token);

    public Task<ShipmentCancellationViewV1> RejectAsync(Guid cancellationId, RejectShipmentCancellationV1 request,
        LogisticsCommandMetadata metadata, CancellationToken token = default) =>
        RunAsync(LogisticsPermissionManifestV1.ShipmentCancellationsDecision, [], async scope =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (cancellationId == Guid.Empty) throw Error(422, Invalid);
            var expected = Version(request.ExpectedVersion);
            var envelope = Envelope(scope, metadata);
            var hash = LogisticsRequestHash.Compute(RejectCommand, cancellationId, request);
            var result = await store.DecideShipmentCancellationAsync(envelope, hash, RejectCommand, cancellationId,
                (cancellation, _, now) => cancellation.Reject(expected, scope.ActorId, now, request.Note), token)
                ?? throw Error(404, "not_found");
            return await ViewAsync(cancellationId, result, token);
        }, token);

    public Task<ShipmentCancellationListV1> ListAsync(Guid instructionId, CancellationToken token = default) =>
        RunAsync(LogisticsPermissionManifestV1.InstructionsRead, [], async scope => new ShipmentCancellationListV1(scope.CompanyId,
            instructionId, (await store.ListShipmentCancellationsAsync(instructionId, token)).Select(item => View(item, false, "")).ToArray()),
            token);

    private async Task<ShipmentCancellationViewV1> ViewAsync(Guid cancellationId, LogisticsStoreResult result, CancellationToken token) =>
        View(await store.FindShipmentCancellationAsync(cancellationId, token) ?? throw Error(503, "service_unavailable"),
            result.Outcome == LogisticsWriteOutcome.Replayed, result.OriginalCorrelationId);

    private static ShipmentCancellationViewV1 View(StoredShipmentCancellation stored, bool replay, string correlation)
    {
        var value = stored.Cancellation;
        return new ShipmentCancellationViewV1(value.CompanyId, value.Id, value.LoadingInstructionId, value.ShipmentId, value.Status.ToString(),
            value.Version.ToString(CultureInfo.InvariantCulture), value.Reason, value.RequestedBy, value.RequestedAtUtc, value.DecidedBy,
            value.DecidedAtUtc, value.DecisionNote,
            value.Return is { } back ? new ShipmentReturnEvidenceV1(back.VerifiedOn, back.Reference) : null,
            value.OfficialDocument is { } document ? new OfficialDispatchCancellationDocumentV1(document.Number, document.IssuedOn) : null,
            stored.EDispatchNumbers, stored.EDispatchNumbers.Count > 0, replay, correlation);
    }

    private async Task<T> RunAsync<T>(string permission, string[] additional, Func<Scope, Task<T>> work, CancellationToken token)
    {
        var scope = await RequireAsync(permission, additional, token);
        if (db.Database.CurrentTransaction is not null || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts)
            throw Error(503, "service_unavailable");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            var answer = await work(scope);
            await RequireAsync(permission, additional, token);
            await auditWriter.WritePendingAsync(transaction.GetDbTransaction(), token);
            await transaction.CommitAsync(token);
            return answer;
        }
        catch (Exception failure)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            auditWriter.DiscardPending();
            db.ChangeTracker.Clear();
            switch (failure)
            {
                case LogisticsVersionConflictException: throw Error(409, LogisticsProblemCodesV1.ConcurrentChange);
                case LogisticsRuleException rule when rule.Code is LogisticsRuleCodes.ShipmentCancelReturnNotVerified
                    or LogisticsRuleCodes.ShipmentCancelOfficialDocumentRequired:
                    throw Error(422, rule.Code);
                case LogisticsRuleException rule: throw Error(409, rule.Code);
                case InventoryDefiniteShipmentReversalException stock: throw Error(stock.Status, stock.Code);
                case LogisticsStoreException refused when refused.Code == LogisticsStoreCodes.SameKeyPayloadMismatch:
                    throw Error(409, LogisticsProblemCodesV1.SameKeyPayloadMismatch);
                case LogisticsStoreException refused when refused.Code == LogisticsStoreCodes.ConcurrentChange:
                    throw Error(409, LogisticsProblemCodesV1.ConcurrentChange);
                // A shipment of the same instruction holds the line lock and waits for the rows this approval read: one retries.
                case SqlException { Number: 1205 }:
                case DbUpdateException { InnerException: SqlException { Number: 1205 } }:
                case InvalidOperationException { InnerException: SqlException { Number: 1205 } }:
                case InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } }:
                    throw Error(409, LogisticsProblemCodesV1.ConcurrentChange);
                case SalesOrderLineBusyException: throw Error(409, SalesOrderLineSerializationLockContractV1.BusyCode);
                case ArgumentException: throw Error(422, Invalid);
                default: throw;
            }
        }
    }

    private async Task<Scope> RequireAsync(string permission, string[] additional, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw Error(401, "unauthenticated");
        var id = company.IsResolved ? company.CompanyId : Guid.Empty;
        if (id == Guid.Empty || !user.CanAccessCompany(id)) throw Error(403, "forbidden");
        var roles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in additional.Prepend(permission))
        {
            var measured = await authority.RevalidatePermissionScopeAsync(name, id, token);
            if (!measured.IsGranted || !measured.IsCompanyWide) throw Error(403, "forbidden");
            roles.UnionWith(measured.RoleCodes);
        }

        return new Scope(id, user.UserId, roles.Order(StringComparer.Ordinal).ToArray(), permission);
    }

    private static LogisticsWriteEnvelope Envelope(Scope scope, LogisticsCommandMetadata metadata) =>
        metadata is null || string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Length > 128
            || string.IsNullOrWhiteSpace(metadata.CorrelationId)
            ? throw Error(400, Invalid)
            : new LogisticsWriteEnvelope(scope.ActorId, scope.Permission, scope.Roles, metadata.CorrelationId, metadata.CausationId,
                metadata.IdempotencyKey, "Web");

    private static long Version(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version > 0 ? version : throw Error(422, Invalid);

    private static LogisticsInstructionServiceException Error(int status, string code) => new LogisticsInstructionServiceException(status, code);
}

public sealed class SalesInvoiceShipmentCommitReadHost : ISalesInvoiceShipmentCommitReadPortV1
{
    public Task<bool> AnyCancelledAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        IReadOnlyCollection<Guid> shipmentIds, CancellationToken cancellationToken = default) =>
        LogisticsCancelledShipmentReadV1.AnyAsync(connection, transaction, companyId, shipmentIds, cancellationToken);
}

/// <summary>AG-081: the command host and the invoice's commit-time re-read are registered together or not at all.</summary>
public static class LogisticsShipmentCancellationComposition
{
    public static IServiceCollection AddLogisticsShipmentCancellationRuntime(this IServiceCollection services)
    {
        services.TryAddScoped<LogisticsShipmentCancellationHost>();
        services.TryAddScoped<ISalesInvoiceShipmentCommitReadPortV1, SalesInvoiceShipmentCommitReadHost>();
        return services;
    }
}

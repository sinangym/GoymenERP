using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Modules.Logistics.Application;

/// <summary>
/// LOJ-D31 / YOL-D271: the vehicle, driver and carrier of a sales dispatch note. Written while the note is a draft; an approved
/// note is corrected as before, by cancelling it and drafting a new one. An unmasked read does not exist here.
/// </summary>
public sealed class LogisticsDispatchTransportService(
    ILogisticsCustomerReturnScopeV1 scopes,
    ILogisticsDispatchTransportStoreV1 store,
    ILogisticsCustomerReturnTransactionRunnerV1 transactions,
    DispatchTransportBindingsV1 bindings,
    ICorrelationContext correlation,
    TimeProvider timeProvider) : ILogisticsDispatchTransportServiceV1
{
    public async Task<DispatchTransportViewV1> GetAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default)
    {
        var scope = await scopes.RequireAsync(bindings.ReadPermission, cancellationToken);
        var note = await store.FindNoteAsync(dispatchNoteId, cancellationToken);
        var latest = note is null ? null : await store.FindLatestAsync(dispatchNoteId, cancellationToken);
        await scopes.RequireStillAsync(scope, bindings.ReadPermission, cancellationToken);
        return note is null ? throw NotFound() : View(note, latest);
    }

    public async Task<DispatchTransportResponseV1> RecordAsync(Guid dispatchNoteId, RecordDispatchTransportV1 request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expected))
            throw Invalid("expectedVersion", "validation_failed");
        if (request.KeepDriverPhone && request.DriverPhone is not null) throw Invalid("driverPhone", "validation_failed");
        if (request.KeepDriverNationalId && request.DriverNationalId is not null) throw Invalid("driverNationalId", "validation_failed");

        var scope = await scopes.RequireAsync(bindings.RecordPermission, cancellationToken);
        var hash = LogisticsRequestHash.Compute(LogisticsDispatchTransportCodesV1.Command, dispatchNoteId, request);
        var envelope = new LogisticsWriteEnvelope(scope.ActorId, bindings.RecordPermission, scope.RoleCodes, metadata.CorrelationId,
            metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);

        return await transactions.ExecuteLogisticsAsync(scope.CompanyId, WriteAsync,
            token => scopes.RequireStillAsync(scope, bindings.RecordPermission, token), cancellationToken);

        async Task<DispatchTransportResponseV1> WriteAsync(CancellationToken token)
        {
            var note = await store.FindNoteAsync(dispatchNoteId, token) ?? throw NotFound();
            var replay = await store.FindByKeyAsync(envelope.IdempotencyKey, token);
            if (replay is not null)
                return replay.RecordedBy == scope.ActorId.Trim() && replay.RequestHash == hash
                    ? new(View(note, replay), true, replay.CorrelationId)
                    : throw new LogisticsCustomerReturnServiceException(409, LogisticsProblemCodesV1.SameKeyPayloadMismatch);
            if (note.Status != DispatchNoteStatus.Draft)
                throw new LogisticsCustomerReturnServiceException(409, LogisticsDispatchTransportCodesV1.NoteNotDraft);
            var latest = await store.FindLatestAsync(dispatchNoteId, token);
            var current = latest?.Version ?? 0;
            if (current != expected)
                throw new LogisticsCustomerReturnServiceException(409, LogisticsDispatchTransportCodesV1.VersionConflict,
                    [new("expectedVersion", "version_conflict")], expectedVersion: expected, currentVersion: current);
            if (request.KeepDriverPhone && latest?.Transport.DriverPhone is null) throw Invalid("keepDriverPhone", "validation_failed");
            if (request.KeepDriverNationalId && latest?.Transport.DriverNationalId is null) throw Invalid("keepDriverNationalId", "validation_failed");

            DispatchNoteTransport transport;
            try
            {
                transport = DispatchNoteTransport.Create(request.VehiclePlate, request.TrailerPlate, request.CarrierName, request.DriverName,
                    request.KeepDriverPhone ? latest!.Transport.DriverPhone : request.DriverPhone,
                    request.KeepDriverNationalId ? latest!.Transport.DriverNationalId : request.DriverNationalId);
            }
            catch (DispatchNoteTransportException exception) { throw Invalid(exception.Field, exception.Code); }

            var record = new DispatchTransportRecordV1(note.InstructionId, dispatchNoteId, current + 1, transport, scope.ActorId.Trim(),
                timeProvider.GetUtcNow(), hash, envelope.CorrelationId.Trim());
            await store.AddAsync(envelope, record, token);
            return new(View(note, record), false, record.CorrelationId);
        }
    }

    private static DispatchTransportViewV1 View(DispatchTransportNoteV1 note, DispatchTransportRecordV1? record) => new(note.DispatchNoteId,
        (record?.Version ?? 0).ToString(CultureInfo.InvariantCulture), note.Status == DispatchNoteStatus.Draft,
        record?.Transport.VehiclePlate, record?.Transport.TrailerPlate, record?.Transport.CarrierName, record?.Transport.DriverName,
        DispatchNoteTransport.Mask(record?.Transport.DriverPhone), DispatchNoteTransport.Mask(record?.Transport.DriverNationalId),
        record?.RecordedBy, record?.RecordedAtUtc);

    private static LogisticsCustomerReturnServiceException NotFound() => new(404, "not_found");

    private static LogisticsCustomerReturnServiceException Invalid(string field, string code) => new(422, "validation_failed", [new(field, code)]);
}

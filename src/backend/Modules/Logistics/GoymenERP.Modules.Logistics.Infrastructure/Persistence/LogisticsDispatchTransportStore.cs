using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

public sealed class LogisticsDispatchTransportStore(LogisticsDbContext dbContext, ICompanyContext companyContext,
    IAuditEventCollector auditEvents) : ILogisticsDispatchTransportStoreV1
{
    public async Task<DispatchTransportNoteV1?> FindNoteAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default)
    {
        RequireCompany();
        return await dbContext.DispatchNotes.AsNoTracking().Where(note => note.DispatchNoteId == dispatchNoteId)
            .Select(note => new DispatchTransportNoteV1(note.InstructionId, note.DispatchNoteId, (DispatchNoteStatus)note.Status))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<DispatchTransportRecordV1?> FindLatestAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var row = await dbContext.DispatchNoteTransports.AsNoTracking().Where(item => item.DispatchNoteId == dispatchNoteId)
            .OrderByDescending(item => item.Version).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : Record(row);
    }

    public async Task<DispatchTransportRecordV1?> FindByKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var hash = LogisticsStore.IdempotencyKeyHash(idempotencyKey);
        var row = await dbContext.DispatchNoteTransports.AsNoTracking().SingleOrDefaultAsync(item => item.KeyHash == hash, cancellationToken);
        return row is null ? null : Record(row);
    }

    public async Task AddAsync(LogisticsWriteEnvelope envelope, DispatchTransportRecordV1 record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(record);
        var companyId = RequireCompany();
        if (dbContext.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A dispatch transport is written in the caller's Serializable transaction only.");
        var item = record.Transport;
        dbContext.DispatchNoteTransports.Add(new()
        {
            CompanyId = companyId, InstructionId = record.InstructionId, DispatchNoteId = record.DispatchNoteId, Version = record.Version,
            VehiclePlate = item.VehiclePlate, TrailerPlate = item.TrailerPlate, CarrierName = item.CarrierName, DriverName = item.DriverName,
            DriverPhone = item.DriverPhone, DriverNationalId = item.DriverNationalId, RecordedBy = record.RecordedBy,
            RecordedAtUtc = record.RecordedAtUtc, KeyHash = LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey),
            RequestHash = record.RequestHash, CorrelationId = record.CorrelationId,
        });
        // Which facts are present, never the driver's name, phone or identity number.
        auditEvents.Enqueue(new AuditEventDraft(companyId, "logistics.dispatch-note.transport-recorded.v1", "Logistics.DispatchNote",
            record.DispatchNoteId.ToString("D"), "RecordTransport", record.Version == 1 ? null : record.Version - 1, record.Version,
            AuditActorTypes.User, envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes, "{}",
            JsonSerializer.Serialize(new
            {
                version = record.Version, vehiclePlate = item.VehiclePlate, trailerPlate = item.TrailerPlate, carrierName = item.CarrierName,
                hasDriverName = item.DriverName is not null, hasDriverPhone = item.DriverPhone is not null,
                hasDriverNationalId = item.DriverNationalId is not null,
            }),
            "İrsaliyenin araç, şoför ve nakliyeci bilgisi kaydedildi", ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId, envelope.CausationId,
            envelope.IdempotencyKey));
        try { await dbContext.SaveChangesAsync(cancellationToken); }
        catch (Exception exception) when (LogisticsStore.ContainsSqlException(exception, 1205)
            || LogisticsStore.ContainsSqlException(exception, 2601) || LogisticsStore.ContainsSqlException(exception, 2627))
        {
            dbContext.ChangeTracker.Clear();
            throw new LogisticsCustomerReturnServiceException(409, LogisticsProblemCodesV1.ConcurrentChange);
        }
    }

    private Guid RequireCompany() => companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        ? companyContext.CompanyId : throw new InvalidOperationException("A dispatch transport needs the active company.");

    private static DispatchTransportRecordV1 Record(DispatchNoteTransportRow row) => new(row.InstructionId, row.DispatchNoteId, row.Version,
        DispatchNoteTransport.Create(row.VehiclePlate, row.TrailerPlate, row.CarrierName, row.DriverName, row.DriverPhone, row.DriverNationalId),
        row.RecordedBy, row.RecordedAtUtc, row.RequestHash, row.CorrelationId);
}

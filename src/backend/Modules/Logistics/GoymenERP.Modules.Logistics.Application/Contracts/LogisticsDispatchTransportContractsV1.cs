using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Modules.Logistics.Application.Contracts;

/// <summary>
/// LOJ-D31 / YOL-D271. The whole record is replaced by a new version. The phone and the TC identity number are never returned in
/// full, so <c>KeepDriverPhone</c> / <c>KeepDriverNationalId</c> carry the stored value over without retyping it.
/// </summary>
/// <param name="ExpectedVersion">"0" while nothing is recorded.</param>
public sealed record RecordDispatchTransportV1(string ExpectedVersion, string? VehiclePlate = null, string? TrailerPlate = null,
    string? CarrierName = null, string? DriverName = null, string? DriverPhone = null, string? DriverNationalId = null,
    bool KeepDriverPhone = false, bool KeepDriverNationalId = false)
{
    /// <summary>Never the typed values: they hold the driver's phone and identity number.</summary>
    public override string ToString() => nameof(RecordDispatchTransportV1);
}

/// <summary><c>Version</c> is "0" and every field null while nothing is recorded; <c>CanChange</c> only while the note is a draft.</summary>
public sealed record DispatchTransportViewV1(Guid DispatchNoteId, string Version, bool CanChange, string? VehiclePlate, string? TrailerPlate,
    string? CarrierName, string? DriverName, string? DriverPhoneMasked, string? DriverNationalIdMasked, string? RecordedBy,
    DateTimeOffset? RecordedAtUtc);

public sealed record DispatchTransportResponseV1(DispatchTransportViewV1 Transport, bool IsReplay, string OriginalCorrelationId);

public static class LogisticsDispatchTransportCodesV1
{
    public const string Command = "logistics.dispatch-note.transport";
    public const string NoteNotDraft = "logistics_dispatch_transport_note_not_draft";
    public const string VersionConflict = "logistics_dispatch_transport_version_conflict";
}

public sealed record DispatchTransportBindingsV1(string ReadPermission = LogisticsPermissionManifestV1.InstructionsRead,
    string RecordPermission = LogisticsPermissionManifestV1.DispatchNotesCreate);

public sealed record DispatchTransportNoteV1(Guid InstructionId, Guid DispatchNoteId, DispatchNoteStatus Status);

public sealed record DispatchTransportRecordV1(Guid InstructionId, Guid DispatchNoteId, long Version, DispatchNoteTransport Transport,
    string RecordedBy, DateTimeOffset RecordedAtUtc, string RequestHash, string CorrelationId);

public interface ILogisticsDispatchTransportStoreV1
{
    Task<DispatchTransportNoteV1?> FindNoteAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default);
    Task<DispatchTransportRecordV1?> FindLatestAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default);
    Task<DispatchTransportRecordV1?> FindByKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default);

    /// <summary>Requires the caller's open Serializable transaction; the audit event never carries personal data.</summary>
    Task AddAsync(LogisticsWriteEnvelope envelope, DispatchTransportRecordV1 record, CancellationToken cancellationToken = default);
}

public interface ILogisticsDispatchTransportServiceV1
{
    Task<DispatchTransportViewV1> GetAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default);
    Task<DispatchTransportResponseV1> RecordAsync(Guid dispatchNoteId, RecordDispatchTransportV1 request, LogisticsCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

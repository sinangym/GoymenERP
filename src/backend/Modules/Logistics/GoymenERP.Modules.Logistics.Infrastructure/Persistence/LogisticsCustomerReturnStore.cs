using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Quantities;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain.Returns;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// Company-filtered persistence for customer returns. Every write requires the caller's already-open
/// Serializable transaction; this store never opens a weaker transaction or commits the borrowed one.
/// </summary>
public sealed partial class LogisticsCustomerReturnStore(
    LogisticsDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider) : ILogisticsCustomerReturnStoreV1
{
    private const string EntityType = "Logistics.CustomerReturn";
    private const int SuccessOutcome = 1;
    private const int RefusalOutcome = 2;
    private const decimal ColumnBound = 1_000_000_000_000_000m;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CustomerReturnReplayV1?> FindReplayAsync(LogisticsWriteEnvelope envelope, string requestHash,
        string command, CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(command);
        RequireCompany();
        var attempt = await FindAttemptAsync(command, LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey), cancellationToken);
        if (attempt is null) return null;
        RequireSameAttempt(attempt, envelope.ActorId.Trim(), requestHash);
        return Replay(attempt);
    }

    public async Task<CustomerReturnReplayStoreResultV1> RecordRefusalAsync(LogisticsWriteEnvelope envelope,
        string requestHash, string command, CustomerReturnTerminalRefusalV1 refusal,
        CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(command);
        RequireRefusal(refusal);
        var companyId = RequireCompany();
        RequireSerializable();
        var keyHash = LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey);
        var existing = await FindAttemptAsync(command, keyHash, cancellationToken);
        if (existing is not null)
        {
            RequireSameAttempt(existing, envelope.ActorId.Trim(), requestHash);
            return new(Replay(existing), LogisticsWriteOutcome.Replayed);
        }

        var attempt = new CustomerReturnAttemptRow
        {
            CompanyId = companyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = envelope.ActorId.Trim(),
            Outcome = RefusalOutcome,
            CustomerReturnId = null,
            ResultJson = null,
            RefusalJson = JsonSerializer.Serialize(refusal, Json),
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        };
        dbContext.CustomerReturnAttempts.Add(attempt);
        await SaveAsync(cancellationToken);
        return new(Replay(attempt), LogisticsWriteOutcome.Recorded);
    }

    public async Task<CustomerReturn?> FindAsync(Guid customerReturnId, CancellationToken cancellationToken = default)
    {
        RequireCompany();
        if (customerReturnId == Guid.Empty) return null;
        var row = await dbContext.CustomerReturns.AsNoTracking()
            .SingleOrDefaultAsync(item => item.CustomerReturnId == customerReturnId, cancellationToken);
        return row is null ? null : Restore(row);
    }

    public async Task<IReadOnlyList<CustomerReturn>> ListOrderReturnsAsync(Guid salesOrderId,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        if (salesOrderId == Guid.Empty) return [];
        var rows = await dbContext.CustomerReturns.AsNoTracking()
            .Where(item => item.SourceOrderId == salesOrderId)
            .OrderBy(item => item.RequestedAtUtc).ThenBy(item => item.CustomerReturnId)
            .ToListAsync(cancellationToken);
        return rows.Select(Restore).ToArray();
    }

    public async Task<IReadOnlyList<CustomerReturnEntryV1>> ListEnteredAsync(int take,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var rows = await (
                from item in dbContext.CustomerReturns.AsNoTracking()
                join instruction in dbContext.Instructions.AsNoTracking()
                    on new { item.CompanyId, Id = item.LoadingInstructionId } equals new { instruction.CompanyId, instruction.Id }
                join line in dbContext.Lines.AsNoTracking()
                    on new { item.CompanyId, Id = item.LoadingInstructionLineId } equals new { line.CompanyId, Id = line.LineId }
                where item.Status == (int)CustomerReturnStatus.Approved
                orderby item.DecidedAtUtc descending, item.CustomerReturnId
                select new { item, instruction.CustomerPartyId, line.ProductId, instruction.ShipmentKind })
            .Take(take)
            .ToListAsync(cancellationToken);
        return rows.Select(row => new CustomerReturnEntryV1(Restore(row.item), row.CustomerPartyId, row.ProductId,
            row.ShipmentKind == (int)LoadingInstructionShipmentKind.ContractProcessingDelivery)).ToArray();
    }

    public async Task<IReadOnlyList<CustomerReturn>> ListByShipmentsAsync(IReadOnlyCollection<Guid> sourceShipmentIds,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var companyId = companyContext.CompanyId;
        var ids = sourceShipmentIds.Distinct().ToArray();
        var rows = await dbContext.CustomerReturns.AsNoTracking()
            .Where(item => item.CompanyId == companyId && ids.Contains(item.SourceShipmentId))
            .OrderBy(item => item.RequestedAtUtc).ThenBy(item => item.CustomerReturnId)
            .ToListAsync(cancellationToken);
        return rows.Select(Restore).ToArray();
    }

    public async Task<IReadOnlyList<CustomerReturnEntryV1>> ListHeldAsync(int take,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var rows = await (
                from item in dbContext.CustomerReturns.AsNoTracking()
                join instruction in dbContext.Instructions.AsNoTracking()
                    on new { item.CompanyId, Id = item.LoadingInstructionId } equals new { instruction.CompanyId, instruction.Id }
                join line in dbContext.Lines.AsNoTracking()
                    on new { item.CompanyId, Id = item.LoadingInstructionLineId } equals new { line.CompanyId, Id = line.LineId }
                // SAT-D546: refused goods that have all gone back to the customer no longer wait here.
                where item.Status == (int)CustomerReturnStatus.Pending || item.Status == (int)CustomerReturnStatus.Rejected
                    && (dbContext.CustomerReturnSendBacks
                        .Where(sent => sent.CustomerReturnId == item.CustomerReturnId && sent.Status == 1)
                        .Sum(sent => (decimal?)sent.Quantity) ?? 0m) < item.Quantity
                orderby item.OccurredAtUtc, item.CustomerReturnId
                select new { item, instruction.CustomerPartyId, line.ProductId })
            .Take(take)
            .ToListAsync(cancellationToken);
        return rows.Select(row => new CustomerReturnEntryV1(Restore(row.item), row.CustomerPartyId, row.ProductId)).ToArray();
    }

    public async Task<Quantity> SumApprovedForDeliveryAsync(Guid sourceDeliveryId, QuantityUnit unit,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        RequireSerializable();
        // #1279 A P3-3: a customer return is in kilograms or pieces only; the service measure (saat) is never returned.
        if (sourceDeliveryId == Guid.Empty || unit is not (QuantityUnit.Kilogram or QuantityUnit.Piece))
            throw new ArgumentException("Kaynak teslimat ve birim zorunludur.");
        try
        {
            var value = await dbContext.CustomerReturns.AsNoTracking()
                .Where(item => item.SourceDeliveryId == sourceDeliveryId
                    && item.Status == (int)CustomerReturnStatus.Approved && item.QuantityUnit == (int)unit)
                .SumAsync(item => (decimal?)item.Quantity, cancellationToken) ?? 0m;
            return Quantity.Of(value, unit);
        }
        catch (Exception exception) when (ContainsSqlException(exception, 1205))
        {
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iade toplam yarisi kaybedildi; hicbir sey kaydedilmedi.", exception);
        }
    }

    public async Task<CustomerReturnStoreResultV1> StoreRequestAsync(LogisticsWriteEnvelope envelope, string requestHash,
        CustomerReturn customerReturn, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customerReturn);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        var companyId = RequireCompany();
        RequireSerializable();
        if (customerReturn.CompanyId != companyId || customerReturn.Status != CustomerReturnStatus.Pending
            || customerReturn.Version != 1 || customerReturn.DecidedBy is not null || customerReturn.InventoryMovementId is not null)
            throw Refused(LogisticsStoreCodes.CompanyContextMismatch, "Iade istegi aktif sirketin yeni bekleyen kaydi degil.");
        if (!string.Equals(customerReturn.RequestedBy, envelope.ActorId.Trim(), StringComparison.Ordinal))
            throw Refused(LogisticsStoreCodes.SameKeyPayloadMismatch, "Iade istegi aktoru kaydin hazirlayaniyla uyusmuyor.");

        var command = LogisticsCustomerReturnCommandsV1.Request;
        var keyHash = LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey);
        var replay = await FindAttemptAsync(command, keyHash, cancellationToken);
        if (replay is not null)
        {
            RequireSameAttempt(replay, envelope.ActorId.Trim(), requestHash);
            var original = Replay(replay);
            return new(RequireSuccessful(original), LogisticsWriteOutcome.Replayed, original.OriginalCorrelationId);
        }

        if (await dbContext.CustomerReturns.AsNoTracking().AnyAsync(item => item.CustomerReturnId == customerReturn.Id, cancellationToken))
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Bu iade kimligi daha once kullanildi.");
        await ValidateSourceAsync(customerReturn, cancellationToken);
        dbContext.CustomerReturns.Add(ToRow(customerReturn));
        dbContext.CustomerReturnAttempts.Add(Attempt(companyId, command, keyHash, requestHash, envelope, customerReturn));
        Audit(envelope, customerReturn, "logistics.customer-return.requested.v1", "Request", null, 1,
            "Musteri iadesi fiziksel etki olmadan hazirlandi");
        await SaveAsync(cancellationToken);
        return new(customerReturn, LogisticsWriteOutcome.Recorded, envelope.CorrelationId);
    }

    public async Task<CustomerReturnStoreResultV1> StoreDecisionAsync(LogisticsWriteEnvelope envelope, string requestHash,
        string command, CustomerReturn customerReturn, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customerReturn);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireCommand(command);
        var companyId = RequireCompany();
        RequireSerializable();
        if (command is not (LogisticsCustomerReturnCommandsV1.Approve or LogisticsCustomerReturnCommandsV1.Reject))
            throw new ArgumentException("Yalniz iade onayi veya reddi karar olarak kaydedilir.", nameof(command));
        if (customerReturn.CompanyId != companyId || customerReturn.Version != (customerReturn.Weighing is null ? 2 : 3)
            || customerReturn.Status == CustomerReturnStatus.Pending || string.IsNullOrWhiteSpace(customerReturn.DecidedBy))
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iade karari tamamlanmis bir ileri gecis degil.");
        var expectedStatus = command == LogisticsCustomerReturnCommandsV1.Approve
            ? CustomerReturnStatus.Approved : CustomerReturnStatus.Rejected;
        if (customerReturn.Status != expectedStatus
            || !string.Equals(customerReturn.DecidedBy, envelope.ActorId.Trim(), StringComparison.Ordinal))
            throw Refused(LogisticsStoreCodes.SameKeyPayloadMismatch, "Iade komutu, karar durumu veya karar aktoru uyusmuyor.");

        var keyHash = LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey);
        var replay = await FindAttemptAsync(command, keyHash, cancellationToken);
        if (replay is not null)
        {
            RequireSameAttempt(replay, envelope.ActorId.Trim(), requestHash);
            var original = Replay(replay);
            return new(RequireSuccessful(original), LogisticsWriteOutcome.Replayed, original.OriginalCorrelationId);
        }

        var row = await dbContext.CustomerReturns.SingleOrDefaultAsync(item => item.CustomerReturnId == customerReturn.Id,
            cancellationToken) ?? throw Refused(LogisticsStoreCodes.ConcurrentChange, "Bekleyen iade bulunamadi.");
        var before = Restore(row);
        if (before.Status != CustomerReturnStatus.Pending || before.Version + 1 != customerReturn.Version
            || before.Weighing != customerReturn.Weighing || !SameImmutable(before, customerReturn))
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iade baska bir karar veya kaynak degisikligi tasiyor.");
        await ValidateSourceAsync(customerReturn, cancellationToken);

        if (customerReturn.Status == CustomerReturnStatus.Approved)
        {
            var approved = await dbContext.CustomerReturns.AsNoTracking()
                .Where(item => item.SourceDeliveryId == row.SourceDeliveryId
                    && item.Status == (int)CustomerReturnStatus.Approved && item.QuantityUnit == row.QuantityUnit)
                .SumAsync(item => (decimal?)item.Quantity, cancellationToken) ?? 0m;
            if (approved + row.Quantity > row.SourceDeliveredQuantity)
                throw Refused(LogisticsStoreCodes.AggregateLimitExceeded,
                    "Ayni teslimatin onayli iade toplami teslim edilen miktari asamaz.");
        }

        ApplyDecision(row, customerReturn);
        dbContext.CustomerReturnAttempts.Add(Attempt(companyId, command, keyHash, requestHash, envelope, customerReturn));
        Audit(envelope, customerReturn,
            customerReturn.Status == CustomerReturnStatus.Approved
                ? "logistics.customer-return.approved.v1" : "logistics.customer-return.rejected.v1",
            customerReturn.Status == CustomerReturnStatus.Approved ? "Approve" : "Reject", before.Version, customerReturn.Version,
            customerReturn.Status == CustomerReturnStatus.Approved
                ? "Musteri iadesi Inventory telafi hareketiyle onaylandi" : "Musteri iadesi stok etkisi olmadan reddedildi");
        await SaveAsync(cancellationToken);
        return new(customerReturn, LogisticsWriteOutcome.Recorded, envelope.CorrelationId);
    }

    private async Task ValidateSourceAsync(CustomerReturn item, CancellationToken cancellationToken)
    {
        var delivery = await dbContext.Shares.AsNoTracking().SingleOrDefaultAsync(share =>
            share.InstructionId == item.LoadingInstructionId && share.ShareId == item.SourceDeliveryId
            && share.Kind == 3, cancellationToken);
        var line = await dbContext.Lines.AsNoTracking().SingleOrDefaultAsync(candidate =>
            candidate.InstructionId == item.LoadingInstructionId && candidate.LineId == item.LoadingInstructionLineId,
            cancellationToken);
        var expectedUnit = line?.UnitIsKilogram == true ? QuantityUnit.Kilogram : QuantityUnit.Piece;
        if (delivery is null || line is null || delivery.LineId != item.LoadingInstructionLineId
            || delivery.SourceShipmentId != item.SourceShipmentId || delivery.Quantity != item.SourceDeliveredQuantity.Value
            || line.SourceOrderId != item.SourceOrderId || line.SourceOrderLineId != item.SourceOrderLineId
            || line.UnitId != item.UnitId || expectedUnit != item.Quantity.Unit
            || item.SourceDeliveredQuantity.Unit != item.Quantity.Unit)
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iadenin degismez teslimat kaynagi guncel Logistics iziyle uyusmuyor.");
    }

    private CustomerReturnAttemptRow? TrackedAttempt(string command, string keyHash) =>
        dbContext.CustomerReturnAttempts.Local.SingleOrDefault(item => item.CommandName == command && item.IdempotencyKeyHash == keyHash);

    private Task<CustomerReturnAttemptRow?> FindAttemptAsync(string command, string keyHash, CancellationToken cancellationToken) =>
        TrackedAttempt(command, keyHash) is { } tracked
            ? Task.FromResult<CustomerReturnAttemptRow?>(tracked)
            : dbContext.CustomerReturnAttempts.AsNoTracking().SingleOrDefaultAsync(item =>
                item.CommandName == command && item.IdempotencyKeyHash == keyHash, cancellationToken);

    private static CustomerReturnRow ToRow(CustomerReturn item) => new()
    {
        CompanyId = item.CompanyId,
        CustomerReturnId = item.Id,
        LoadingInstructionId = item.LoadingInstructionId,
        LoadingInstructionLineId = item.LoadingInstructionLineId,
        SourceDeliveryId = item.SourceDeliveryId,
        SourceShipmentId = item.SourceShipmentId,
        SourceOrderId = item.SourceOrderId,
        SourceOrderLineId = item.SourceOrderLineId,
        UnitId = item.UnitId,
        QuantityUnit = (int)item.Quantity.Unit,
        Quantity = RequireFits(item.Quantity.Value),
        SourceDeliveredQuantity = RequireFits(item.SourceDeliveredQuantity.Value),
        PieceCount = item.PieceCount,
        Reason = item.Reason,
        RequestedBy = item.RequestedBy,
        OccurredAtUtc = item.OccurredAtUtc,
        RequestedAtUtc = item.RequestedAtUtc,
        Status = (int)item.Status,
        Version = item.Version,
    };

    private static void ApplyDecision(CustomerReturnRow row, CustomerReturn item)
    {
        row.Status = (int)item.Status;
        row.Version = item.Version;
        row.DecidedBy = item.DecidedBy;
        row.DecidedAtUtc = item.DecidedAtUtc;
        row.DecisionNote = item.DecisionNote;
        row.HeldLocation = item.HeldLocation;
        row.HeldResponsible = item.HeldResponsible;
        row.InventoryMovementId = item.InventoryMovementId;
        row.OriginalLabelId = item.OriginalLabelId;
        row.OriginalShipmentMovementId = item.OriginalShipmentMovementId;
    }

    private static CustomerReturn Restore(CustomerReturnRow row)
    {
        var unit = (QuantityUnit)row.QuantityUnit;
        var item = CustomerReturn.Request(row.CustomerReturnId, row.CompanyId, row.LoadingInstructionId,
            row.LoadingInstructionLineId, row.SourceDeliveryId, row.SourceShipmentId, row.SourceOrderId,
            row.SourceOrderLineId, row.UnitId, Quantity.Positive(row.Quantity, unit),
            Quantity.Positive(row.SourceDeliveredQuantity, unit), row.Reason, row.RequestedBy,
            row.OccurredAtUtc, row.RequestedAtUtc, row.PieceCount);
        RestoreWeighing(item, ReadWeighing(row));
        if (row.Status == (int)CustomerReturnStatus.Approved)
            item.Approve(item.Version, row.DecidedBy!, row.InventoryMovementId!.Value, row.OriginalLabelId!.Value,
                row.OriginalShipmentMovementId!.Value, row.DecidedAtUtc!.Value, row.DecisionNote);
        else if (row.Status == (int)CustomerReturnStatus.Rejected)
            item.Reject(item.Version, row.DecidedBy!, row.DecidedAtUtc!.Value, row.DecisionNote, row.HeldLocation, row.HeldResponsible);
        if (item.Version != row.Version || (int)item.Status != row.Status)
            throw new InvalidOperationException("Kalici iade satiri domain gecisiyle yeniden kurulamadi.");
        return item;
    }

    private static bool SameImmutable(CustomerReturn left, CustomerReturn right) =>
        left.CompanyId == right.CompanyId && left.LoadingInstructionId == right.LoadingInstructionId
        && left.LoadingInstructionLineId == right.LoadingInstructionLineId
        && left.SourceDeliveryId == right.SourceDeliveryId && left.SourceShipmentId == right.SourceShipmentId
        && left.SourceOrderId == right.SourceOrderId && left.SourceOrderLineId == right.SourceOrderLineId
        && left.UnitId == right.UnitId && left.Quantity == right.Quantity
        && left.SourceDeliveredQuantity == right.SourceDeliveredQuantity && left.PieceCount == right.PieceCount
        && string.Equals(left.RequestedBy, right.RequestedBy, StringComparison.Ordinal)
        && string.Equals(left.Reason, right.Reason, StringComparison.Ordinal)
        && left.OccurredAtUtc == right.OccurredAtUtc && left.RequestedAtUtc == right.RequestedAtUtc;

    private CustomerReturnAttemptRow Attempt(Guid companyId, string command, string keyHash, string requestHash,
        LogisticsWriteEnvelope envelope, CustomerReturn result) => new()
    {
        CompanyId = companyId,
        CommandName = command,
        IdempotencyKeyHash = keyHash,
        RequestHash = requestHash,
        ActorId = envelope.ActorId.Trim(),
        Outcome = SuccessOutcome,
        CustomerReturnId = result.Id,
        ResultJson = JsonSerializer.Serialize(Snapshot(result), Json),
        RefusalJson = null,
        CorrelationId = envelope.CorrelationId.Trim(),
        RecordedAtUtc = timeProvider.GetUtcNow(),
    };

    private static CustomerReturnReplayV1 Replay(CustomerReturnAttemptRow attempt)
    {
        try
        {
            if (attempt.Outcome == SuccessOutcome && attempt.CustomerReturnId is not null
                && attempt.ResultJson is not null && attempt.RefusalJson is null)
            {
                var snapshot = JsonSerializer.Deserialize<CustomerReturnResultSnapshot>(attempt.ResultJson, Json)
                    ?? throw new InvalidOperationException("Iade denemesinin degismez sonucu bos.");
                RequireSnapshotCoherence(attempt, snapshot);
                return new(Restore(snapshot), null, attempt.CorrelationId);
            }

            if (attempt.Outcome == RefusalOutcome && attempt.CustomerReturnId is null
                && attempt.ResultJson is null && attempt.RefusalJson is not null)
            {
                var refusal = JsonSerializer.Deserialize<CustomerReturnTerminalRefusalV1>(attempt.RefusalJson, Json)
                    ?? throw new InvalidOperationException("Iade denemesinin degismez ret sonucu bos.");
                RequireRefusal(refusal);
                return new(null, refusal, attempt.CorrelationId);
            }

            throw new InvalidOperationException("Iade denemesi tek bir gecerli sonuc veya terminal ret tasimiyor.");
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException
            or CustomerReturnRuleException or CustomerReturnVersionConflictException)
        {
            throw new InvalidOperationException("Iade denemesinin degismez sonucu okunamadi; guncel kayda dusulmez.", exception);
        }
    }

    private static void RequireSnapshotCoherence(CustomerReturnAttemptRow attempt, CustomerReturnResultSnapshot snapshot)
    {
        if (attempt.CustomerReturnId is not Guid customerReturnId
            || snapshot.CustomerReturnId != customerReturnId || snapshot.CompanyId != attempt.CompanyId)
            throw new InvalidOperationException("Iade denemesinin sonucu sirket veya hedef kimligiyle uyusmuyor.");
        var request = attempt.CommandName == LogisticsCustomerReturnCommandsV1.Request;
        var approve = attempt.CommandName == LogisticsCustomerReturnCommandsV1.Approve;
        var reject = attempt.CommandName == LogisticsCustomerReturnCommandsV1.Reject;
        var weighing = attempt.CommandName == LogisticsCustomerReturnCommandsV1.RecordWeighing;
        if (!request && !approve && !reject && !weighing)
            throw new InvalidOperationException("Iade denemesi bilinmeyen komut sonucu tasiyor.");
        if (request && (!string.Equals(snapshot.Status, nameof(CustomerReturnStatus.Pending), StringComparison.Ordinal)
            || snapshot.Version != "1" || !string.Equals(snapshot.RequestedBy, attempt.ActorId, StringComparison.Ordinal)
            || snapshot.DecidedBy is not null || snapshot.DecidedAtUtc is not null || snapshot.DecisionNote is not null
            || snapshot.InventoryMovementId is not null || snapshot.OriginalLabelId is not null
            || snapshot.OriginalShipmentMovementId is not null || snapshot.Weighing is not null))
            throw new InvalidOperationException("Iade istek denemesi ozgun Pending/v1 sonucunu tasimiyor.");
        if (weighing && (snapshot.Status != nameof(CustomerReturnStatus.Pending) || snapshot.Version != "2"
            || snapshot.Weighing is not { } weight || weight.RecordedBy != attempt.ActorId
            || snapshot.DecidedBy is not null || snapshot.DecidedAtUtc is not null || snapshot.DecisionNote is not null
            || snapshot.InventoryMovementId is not null || snapshot.OriginalLabelId is not null || snapshot.OriginalShipmentMovementId is not null))
            throw new InvalidOperationException("İade tartım denemesi özgün ölçümlü Pending/v2 sonucunu taşımıyor.");
        if (approve && (!string.Equals(snapshot.Status, nameof(CustomerReturnStatus.Approved), StringComparison.Ordinal)
            || snapshot.Version != (snapshot.Weighing is null ? "2" : "3") || !string.Equals(snapshot.DecidedBy, attempt.ActorId, StringComparison.Ordinal)
            || snapshot.DecidedAtUtc is null || snapshot.InventoryMovementId is null || snapshot.OriginalLabelId is null
            || snapshot.OriginalShipmentMovementId is null))
            throw new InvalidOperationException("Iade onay denemesi tam Approved/v2 sonucunu tasimiyor.");
        if (reject && (!string.Equals(snapshot.Status, nameof(CustomerReturnStatus.Rejected), StringComparison.Ordinal)
            || snapshot.Version != (snapshot.Weighing is null ? "2" : "3") || !string.Equals(snapshot.DecidedBy, attempt.ActorId, StringComparison.Ordinal)
            || snapshot.DecidedAtUtc is null || snapshot.InventoryMovementId is not null || snapshot.OriginalLabelId is not null
            || snapshot.OriginalShipmentMovementId is not null))
            throw new InvalidOperationException("Iade ret denemesi tam Rejected/v2 sonucunu tasimiyor.");
    }

    private static CustomerReturnResultSnapshot Snapshot(CustomerReturn item) => new(item.Id, item.CompanyId,
        item.LoadingInstructionId, item.LoadingInstructionLineId, item.SourceDeliveryId, item.SourceShipmentId,
        item.SourceOrderId, item.SourceOrderLineId, item.UnitId, (int)item.Quantity.Unit,
        item.Quantity.Value.ToString(CultureInfo.InvariantCulture),
        item.SourceDeliveredQuantity.Value.ToString(CultureInfo.InvariantCulture), item.Status.ToString(),
        item.Version.ToString(CultureInfo.InvariantCulture), item.Reason, item.RequestedBy, item.OccurredAtUtc,
        item.RequestedAtUtc, item.DecidedBy, item.DecidedAtUtc, item.DecisionNote, item.InventoryMovementId,
        item.OriginalLabelId, item.OriginalShipmentMovementId, WeighingView(item.Weighing), item.PieceCount, item.HeldLocation, item.HeldResponsible);

    private static CustomerReturn Restore(CustomerReturnResultSnapshot snapshot)
    {
        var quantity = decimal.Parse(snapshot.Quantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var delivered = decimal.Parse(snapshot.SourceDeliveredQuantity, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var status = Enum.Parse<CustomerReturnStatus>(snapshot.Status, ignoreCase: false);
        var version = long.Parse(snapshot.Version, NumberStyles.None, CultureInfo.InvariantCulture);
        var unit = (QuantityUnit)snapshot.QuantityUnit;
        if (unit is not (QuantityUnit.Kilogram or QuantityUnit.Piece))
            throw new InvalidOperationException("Iade denemesi gecerli miktar birimini tasimiyor.");
        var item = CustomerReturn.Request(snapshot.CustomerReturnId, snapshot.CompanyId, snapshot.LoadingInstructionId,
            snapshot.LoadingInstructionLineId, snapshot.SourceDeliveryId, snapshot.SourceShipmentId,
            snapshot.SourceOrderId, snapshot.SourceOrderLineId, snapshot.UnitId, Quantity.Positive(quantity, unit),
            Quantity.Positive(delivered, unit), snapshot.Reason, snapshot.RequestedBy, snapshot.OccurredAtUtc,
            snapshot.RequestedAtUtc, snapshot.PieceCount);
        RestoreWeighing(item, snapshot.Weighing);
        if (status == CustomerReturnStatus.Approved)
            item.Approve(item.Version, snapshot.DecidedBy!, snapshot.InventoryMovementId!.Value, snapshot.OriginalLabelId!.Value,
                snapshot.OriginalShipmentMovementId!.Value, snapshot.DecidedAtUtc!.Value, snapshot.DecisionNote);
        else if (status == CustomerReturnStatus.Rejected)
            item.Reject(item.Version, snapshot.DecidedBy!, snapshot.DecidedAtUtc!.Value, snapshot.DecisionNote,
                snapshot.HeldLocation, snapshot.HeldResponsible);
        if (item.Status != status || item.Version != version)
            throw new InvalidOperationException("Iade denemesinin durum veya surumu domain sonucu degil.");
        return item;
    }

    private sealed record CustomerReturnResultSnapshot(
        Guid CustomerReturnId,
        Guid CompanyId,
        Guid LoadingInstructionId,
        Guid LoadingInstructionLineId,
        Guid SourceDeliveryId,
        Guid SourceShipmentId,
        Guid SourceOrderId,
        Guid SourceOrderLineId,
        Guid UnitId,
        int QuantityUnit,
        string Quantity,
        string SourceDeliveredQuantity,
        string Status,
        string Version,
        string Reason,
        string RequestedBy,
        DateTimeOffset OccurredAtUtc,
        DateTimeOffset RequestedAtUtc,
        string? DecidedBy,
        DateTimeOffset? DecidedAtUtc,
        string? DecisionNote,
        Guid? InventoryMovementId,
        Guid? OriginalLabelId,
        Guid? OriginalShipmentMovementId,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CustomerReturnWeighingViewV1? Weighing = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PieceCount = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? HeldLocation = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? HeldResponsible = null);

    private void Audit(LogisticsWriteEnvelope envelope, CustomerReturn item, string eventType, string operation,
        long? beforeVersion, long afterVersion, string reason) => auditEvents.Enqueue(new AuditEventDraft(
        item.CompanyId, eventType, EntityType, item.Id.ToString("D"), operation, beforeVersion, afterVersion,
        AuditActorTypes.User, envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes,
        beforeVersion is null ? "{}" : JsonSerializer.Serialize(new { status = CustomerReturnStatus.Pending, version = beforeVersion }),
        item.Weighing is null ? JsonSerializer.Serialize(new { status = item.Status, version = afterVersion, item.SourceDeliveryId, item.Quantity.Value })
            : JsonSerializer.Serialize(new { status = item.Status, version = afterVersion, item.SourceDeliveryId, item.Quantity.Value, weighing = WeighingView(item.Weighing) }),
        reason, ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel,
        envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey));

    private void RequireSerializable()
    {
        var transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        if (transaction is null || transaction.Connection is null || transaction.IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("Musteri iadesi yazmasi sahibinin acik Serializable transaction'ini gerektirir.");
    }

    private Guid RequireCompany() => companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        ? companyContext.CompanyId
        : throw Refused(LogisticsStoreCodes.CompanyContextMismatch, "Aktif sirket baglami olmadan iade islenmez.");

    private static void RequireCommand(string command)
    {
        if (command is not (LogisticsCustomerReturnCommandsV1.Request or LogisticsCustomerReturnCommandsV1.Approve
            or LogisticsCustomerReturnCommandsV1.Reject or LogisticsCustomerReturnCommandsV1.RecordWeighing)) throw new ArgumentException("Bilinmeyen iade komutu.", nameof(command));
    }

    private static void RequireEnvelope(LogisticsWriteEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(envelope.ActorId) || string.IsNullOrWhiteSpace(envelope.PermissionCode)
            || string.IsNullOrWhiteSpace(envelope.CorrelationId) || string.IsNullOrWhiteSpace(envelope.IdempotencyKey)
            || string.IsNullOrWhiteSpace(envelope.SourceChannel) || envelope.RoleCodes is null)
            throw new ArgumentException("Iade yazmasi tam sunucu zarfi ister.", nameof(envelope));
    }

    private static void RequireHash(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash) || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new ArgumentException("Istek ozeti 64 onaltilik karakter olmalidir.", nameof(hash));
    }

    private static void RequireSameAttempt(CustomerReturnAttemptRow attempt, string actor, string requestHash)
    {
        if (!string.Equals(attempt.ActorId, actor, StringComparison.Ordinal)
            || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
            throw Refused(LogisticsStoreCodes.SameKeyPayloadMismatch,
                "Ayni Idempotency-Key baska aktor veya icerikle geldi; ilk sonuc aciklanmaz.");
    }

    private static CustomerReturn RequireSuccessful(CustomerReturnReplayV1 replay) => replay.Return
        ?? throw Refused(LogisticsStoreCodes.ConcurrentChange,
            "Ayni iade anahtarinin terminal ret sonucu vardir; kalici kazanan yeniden okunmalidir.");

    private static void RequireRefusal(CustomerReturnTerminalRefusalV1 refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        var validNotFound = refusal.Status == 404 && string.Equals(refusal.Code, "not_found", StringComparison.Ordinal)
            && refusal.ExpectedVersion is null && refusal.CurrentVersion is null;
        var validVersion = refusal.Status == 409
            && string.Equals(refusal.Code, LogisticsCustomerReturnCodesV1.VersionConflict, StringComparison.Ordinal)
            && refusal.ExpectedVersion is > 0 && refusal.CurrentVersion is > 0;
        if ((!validNotFound && !validVersion) || refusal.Errors is null)
            throw new ArgumentException("Yalniz yetkili not-found veya surum catismasi terminal iade sonucu olabilir.", nameof(refusal));
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try { await dbContext.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException exception)
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iade baska bir yazmayla degisti; hicbir sey kaydedilmedi.", exception);
        }
        catch (Exception exception) when (ContainsSqlException(exception, 1205))
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iade miktar yarisi kaybedildi; hicbir sey kaydedilmedi.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Iade tekillik yarisi kaybedildi; hicbir sey kaydedilmedi.", exception);
        }
    }

    private static bool ContainsSqlException(Exception exception, int number)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is SqlException sql && sql.Number == number) return true;
        return false;
    }

    private static decimal RequireFits(decimal value) => value > 0m && value < ColumnBound
        && Quantity.SignificantDecimals(value) <= Quantity.KilogramScale
        ? value : throw Refused(LogisticsStoreCodes.ValueDoesNotFit, "Iade miktari decimal(18,3) sutununa sigmiyor.");

    private static LogisticsStoreException Refused(string code, string message, Exception? inner = null) => new(code, message, inner);
}

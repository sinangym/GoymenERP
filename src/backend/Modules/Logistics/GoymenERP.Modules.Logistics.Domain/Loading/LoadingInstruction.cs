using GoymenERP.Modules.Logistics.Domain.Quantities;

namespace GoymenERP.Modules.Logistics.Domain.Loading;

public enum LoadingInstructionStatus
{
    Draft = 1,
    Issued = 2,

    /// <summary>F-020: cancelled before any shipment was recorded; nothing is deleted and no further command applies.</summary>
    Cancelled = 3,
}

/// <summary>
/// LOJ-D1: what kind of shipment an instruction carries. Set once at creation, for the whole instruction, so a single
/// instruction never mixes a sale with a subcontract (fason) delivery. A <see cref="ContractProcessingDelivery"/> returns
/// the counterparty's own processed goods to it (LOJ-D2/D5): no sales allocation, revenue or cost is created (LOJ-D3), the
/// vehicle is weighed before the definite shipment (LOJ-D12) and the net kilograms are a fact only — the split to the
/// lines belongs to Sales' invoice calculator, never to Logistics.
/// </summary>
public enum LoadingInstructionShipmentKind
{
    /// <summary>A sale of the company's own goods (every instruction created before LOJ-D1).</summary>
    Sale = 1,

    /// <summary>LOJ-D1: a subcontract ("fason teslim") delivery of the counterparty's own goods.</summary>
    ContractProcessingDelivery = 2,
}

/// <summary>How a loaded quantity was established (§7.4): read per package, or a vehicle total spread over packages.</summary>
public enum MeasurementKind
{
    /// <summary>Measured on the package or label itself.</summary>
    Measured = 1,

    /// <summary>Allocated to the package from a vehicle weighing; not an individual measurement.</summary>
    AllocatedFromVehicleWeight = 2,
}

/// <summary>
/// A loading instruction for one company towards one customer (#275 §7.4, §5). The customer is
/// named twice on purpose: the Party (who) and the CompanyPartyAccount (the commercial
/// relationship of that Party in THIS company, which holds its active state) — a Party alone is
/// not a customer of a company. Both are identities only; that the account belongs to the Party
/// and is active is Cari's check at integration (dependency_wait).
/// <para>
/// An instruction is NOT a definite shipment: it says what should be loaded. What actually gets
/// loaded, shipped and delivered are separate shares per line, each capped by the one before
/// it, so a loaded sub-share is never subtracted twice (§13: 6.000 allocated, 4.000 loaded,
/// 3.800 shipped → 200 loaded-not-shipped stays visible). A delivery names its source shipment
/// (§7.4: shortage, damage, rejection and return are tied to the shipment they belong to). The
/// physical stock exit and the allocation consumption of a definite shipment belong to
/// Inventory (T11/T12) and are one transaction with the shipped share; this record books
/// nothing physical.
/// </para>
/// <para>
/// This aggregate is the single authority for every share bound; each refusal carries a
/// <see cref="LogisticsRuleCodes"/> code.
/// </para>
/// </summary>
public sealed class LoadingInstruction
{
    private readonly List<LoadingInstructionLine> lines = [];
    private readonly List<LoadingShare> shares = [];
    private readonly List<DispatchNoteDraft> dispatchNotes = [];
    private readonly List<VehicleWeighingCorrection> weighingCorrections = [];

    private LoadingInstruction(Guid id, Guid companyId, Guid customerPartyId, Guid companyAccountId, DateTimeOffset now)
    {
        Id = Identity.Require(id, nameof(id));
        CompanyId = Identity.Require(companyId, nameof(companyId));
        CustomerPartyId = Identity.Require(customerPartyId, nameof(customerPartyId));
        CompanyAccountId = Identity.Require(companyAccountId, nameof(companyAccountId));
        CreatedAtUtc = now.ToUniversalTime();
        UpdatedAtUtc = CreatedAtUtc;
    }

    public Guid Id { get; }
    public Guid CompanyId { get; }
    public Guid CustomerPartyId { get; }

    /// <summary>The customer's CompanyPartyAccount in this company (Cari identity only).</summary>
    public Guid CompanyAccountId { get; }

    /// <summary>LOJ-D1: the instruction's shipment kind, fixed at creation.</summary>
    public LoadingInstructionShipmentKind ShipmentKind { get; private set; } = LoadingInstructionShipmentKind.Sale;

    public LoadingInstructionStatus Status { get; private set; } = LoadingInstructionStatus.Draft;
    public long Version { get; private set; } = 1;

    /// <summary>F-020: who cancelled the instruction, when and why; all null until it is cancelled.</summary>
    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }
    public string? ClosedBy { get; private set; }
    public DateTimeOffset? ClosedAtUtc { get; private set; }
    public string? CloseReason { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>Read-only views; the lists behind them never leave this record.</summary>
    public IReadOnlyList<LoadingInstructionLine> Lines => lines.AsReadOnly();

    /// <summary>Every recorded load, shipment and delivery share, in order.</summary>
    public IReadOnlyList<LoadingShare> Shares => shares.AsReadOnly();

    /// <summary>The instruction's manual weighbridge record (AT-053), or null while none is recorded.</summary>
    public VehicleWeighing? Weighing { get; private set; }

    /// <summary>
    /// LOJ-D13: the reasoned corrections of <see cref="Weighing"/>, in order. Append-only: the original record and every
    /// earlier correction stay as they were (audit trail); the last one states the current weighing.
    /// </summary>
    public IReadOnlyList<VehicleWeighingCorrection> WeighingCorrections => weighingCorrections.AsReadOnly();

    /// <summary>
    /// LOJ-D13: the revision of the weighing record — 0 with no weighing, 1 for the original, +1 per correction.
    /// </summary>
    public int WeighingRevision => Weighing is null ? 0 : VehicleWeighingCorrection.OriginalRevision + weighingCorrections.Count;

    /// <summary>LOJ-D17: the unload weighing recorded after the cancel, or null while none is recorded.</summary>
    public UnloadWeighing? UnloadWeighing { get; private set; }

    /// <summary>
    /// LOJ-D17 (3): <see cref="UnloadRecordState.Missing"/> ("indirme kaydı yok") while a cancelled instruction with loaded goods has
    /// no unload weighing; <see cref="UnloadRecordState.Recorded"/> once it has one; otherwise nothing is to be unloaded.
    /// </summary>
    public UnloadRecordState UnloadRecord =>
        UnloadWeighing is not null ? UnloadRecordState.Recorded
        : Status == LoadingInstructionStatus.Cancelled && HasLoadedGoods ? UnloadRecordState.Missing
        : UnloadRecordState.NotApplicable;

    private bool HasLoadedGoods => lines.Any(line => !line.LoadedQuantity.IsZero);

    /// <summary>The dispatch notes prepared from this instruction's shipments (AT-055), in creation order; a read-only view.</summary>
    public IReadOnlyList<DispatchNoteDraft> DispatchNotes => dispatchNotes.AsReadOnly();

    /// <summary>
    /// How many dispatch-note steps (create, approve, cancel, e-İrsaliye number) this instruction has taken; each note records
    /// the step of each of its transitions, so the rebuild replays them in their order.
    /// </summary>
    public int DispatchSteps { get; private set; }

    public static LoadingInstruction Create(Guid id, Guid companyId, Guid customerPartyId, Guid companyAccountId, DateTimeOffset now,
        LoadingInstructionShipmentKind shipmentKind = LoadingInstructionShipmentKind.Sale)
    {
        if (!Enum.IsDefined(shipmentKind))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentKindRequired, "Sevk türü (satış / fason teslim) belirtilmelidir.");
        }

        return new LoadingInstruction(id, companyId, customerPartyId, companyAccountId, now) { ShipmentKind = shipmentKind };
    }

    /// <summary>LOJ-D1: true for a subcontract ("fason teslim") delivery instruction.</summary>
    public bool IsContractProcessingDelivery => ShipmentKind == LoadingInstructionShipmentKind.ContractProcessingDelivery;

    /// <summary>
    /// What should be loaded for one product, from the sales order line it serves (its identity
    /// binding: order, line, revision — §5 "her olayın kaynak kimliği vardır"; LOG-4 D4: only an
    /// APPROVED line is a need, the Sales owner answers that at command time), in a Settings unit (identity only; the unit's
    /// profile and the quantity's scale are verified by the Application layer), optionally
    /// drawing from one Inventory allocation. Loading is a sub-share of the allocation, never a
    /// second reservation.
    /// </summary>
    public LoadingInstructionLine AddLine(long expectedVersion, Guid lineId, SourceOrderLineRef source, Guid productId, Guid unitId,
        Guid? allocationId, Quantity instructed, DateTimeOffset now, LoadingRequestLink requestLink = default)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Draft, LogisticsRuleCodes.InstructionNotDraft, "Yalnız taslak talimata satır eklenebilir.");
        Identity.Require(lineId, nameof(lineId));
        SourceOrderLineRef.Require(source);
        Identity.Require(productId, nameof(productId));
        Identity.Require(unitId, nameof(unitId));
        if (allocationId == Guid.Empty)
        {
            throw new ArgumentException("Kimlik boş olamaz.", nameof(allocationId));
        }

        if (instructed.IsZero)
        {
            throw new ArgumentOutOfRangeException(nameof(instructed), "Talimat miktarı sıfırdan büyük olmalıdır.");
        }

        if (lines.Any(line => line.Id == lineId))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateLineId, "Aynı talimat satırı kimliği ikinci kez eklenemez.");
        }

        var line = new LoadingInstructionLine(lineId, source, productId, unitId, allocationId, instructed, requestLink);
        lines.Add(line);
        Touch(now);
        return line;
    }

    public void Issue(long expectedVersion, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Draft, LogisticsRuleCodes.InstructionNotDraft, "Yalnız taslak talimat yayımlanabilir.");
        if (lines.Count == 0)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InstructionWithoutLines, "Satırsız talimat yayımlanamaz.");
        }

        Status = LoadingInstructionStatus.Issued;
        Touch(now);
    }

    /// <summary>
    /// F-020 (LOJ-D6..D8): cancels a Draft or Issued instruction with a reason while no shipment is recorded. Nothing is deleted: the
    /// lines, shares, weighing and dispatch notes stay as they are and the cancel marks (who, when, why) are kept on the instruction.
    /// Loaded-but-not-shipped quantity leaves the instruction's plan by the status itself (no shipment, so no stock movement); a
    /// recorded shipment share refuses the cancel. A cancelled instruction cannot be cancelled again or changed.
    /// <para>
    /// LOJ-D18: the cancel does not release the physical allocation the lines name (<see cref="LoadingInstructionLine.AllocationId"/>).
    /// The allocation stays with the Sales order and a new instruction may name the same goods (the same allocation id) again;
    /// releasing it is a separate, audited Inventory operation (DEC-STK-005), never a side effect of this cancel.
    /// </para>
    /// </summary>
    public void CancelInstruction(long expectedVersion, string cancelledBy, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireActor(cancelledBy, "Talimatı iptal eden kullanıcı belirtilmelidir.", nameof(cancelledBy));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > DispatchNoteCancelReasonMaximumLength)
        {
            throw new ArgumentException("İptal gerekçesi boş olamaz ve en fazla 500 karakterdir.", nameof(reason));
        }

        RequireNotCancelled();
        if (shares.Any(share => share.Kind == LoadingShareKind.Shipped))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InstructionShipped, "Sevki kaydedilmiş talimat iptal edilemez.");
        }

        CancelledBy = cancelledBy.Trim();
        CancelledAtUtc = now.ToUniversalTime();
        CancelReason = reason.Trim();
        Status = LoadingInstructionStatus.Cancelled;
        Touch(now);
    }

    /// <summary>
    /// SAT-D539: closes the unshipped remainder of an issued instruction with a reason. Shipped goods keep their deliveries, weighings
    /// and notes; nothing further is loaded or shipped, and the Sales line's open quantity may be instructed again. One-way.
    /// </summary>
    public void CloseRemainder(long expectedVersion, string closedBy, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "Yalnız yayımlanmış talimatın kalanı kapatılır.");
        RequireNotClosed();
        RequireActor(closedBy, "Kalanı kapatan kullanıcı belirtilmelidir.", nameof(closedBy));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > DispatchNoteCancelReasonMaximumLength)
        {
            throw new ArgumentException("Kapatma gerekçesi boş olamaz ve en fazla 500 karakterdir.", nameof(reason));
        }

        if (lines.All(line => line.ShippedQuantity.IsZero)
            || lines.All(line => line.ShippedQuantity.Value >= line.InstructedQuantity.Value))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InstructionNothingToClose,
                "Kalan kapatma yalnız kısmen sevk edilmiş talimatta yapılır; hiç sevk yoksa talimat iptal edilir.");
        }

        RestoreRemainderClosed(closedBy.Trim(), reason.Trim(), now);
    }

    /// <summary>The stored close replayed by the store: a later shipment cancellation must not make the rebuild refuse it.</summary>
    public void RestoreRemainderClosed(string closedBy, string reason, DateTimeOffset now)
    {
        ClosedBy = closedBy;
        ClosedAtUtc = now.ToUniversalTime();
        CloseReason = reason;
        Touch(now);
    }

    private void RequireNotClosed()
    {
        if (ClosedAtUtc is not null)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InstructionClosed, "Kalanı kapatılmış talimatta yükleme ve sevk yapılamaz.");
        }
    }

    private void RequireNotCancelled()
    {
        if (Status == LoadingInstructionStatus.Cancelled)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InstructionCancelled, "İptal edilmiş talimat değiştirilemez.");
        }
    }

    /// <summary>A quality or ownership block on a line (its source is Inventory/Quality): loads and shipments are refused while it stands.</summary>
    public void BlockLine(long expectedVersion, Guid lineId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireNotCancelled();
        FindLine(lineId).SetBlocked(true);
        Touch(now);
    }

    public void UnblockLine(long expectedVersion, Guid lineId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireNotCancelled();
        FindLine(lineId).SetBlocked(false);
        Touch(now);
    }

    /// <summary>
    /// Records what was actually loaded against a line, with how it was measured. Never more than
    /// what remains to load; a blocked line loads nothing; the same load id is one load.
    /// </summary>
    public LoadingShare RecordLoad(long expectedVersion, Guid loadId, Guid lineId, Quantity loaded,
        MeasurementKind measurement, DateTimeOffset now, Quantity? kilograms = null, decimal? weighingApprovalPercent = null)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "Yükleme yalnız yayımlanmış talimata kaydedilir.");
        RequireNotClosed();
        if (!Enum.IsDefined(measurement))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.MeasurementRequired, "Ölçüm niteliği belirtilmelidir.");
        }

        if (IsContractProcessingDelivery && Weighing is not null)
        {
            // LOJ-D12: the weighed net is the delivery's kilograms; a load after the weighing would leave it out of the net.
            throw new LogisticsRuleException(LogisticsRuleCodes.ContractProcessingLoadAfterWeighing,
                "Fason teslimde araç tartıldıktan sonra yükleme kaydedilemez.");
        }

        var line = FindLine(lineId);
        RequireNotBlocked(line, "Bloklu satıra yükleme kaydedilemez.");
        if (!IsContractProcessingDelivery && weighingApprovalPercent is { } percent)
        {
            line.Tolerate(loaded, percent);
        }

        RequirePositiveShare(loadId, loaded, line.RemainingToLoad, LogisticsRuleCodes.LoadExceedsInstructed,
            "Yüklenen pay talimatın yüklenmemiş kalanını aşamaz.");
        RequirePhysicalKilograms(line, kilograms);
        line.AddLoaded(loaded);
        return Add(new LoadingShare(loadId, line.Id, LoadingShareKind.Loaded, loaded, measurement, null, now.ToUniversalTime(),
            kilograms), now);
    }

    /// <summary>
    /// Marks part of the loaded share as definitely shipped. Shipped is taken from LOADED only,
    /// never from the instruction again, so nothing is decremented twice. A blocked line ships
    /// nothing, even when it was loaded before the block (§7.4 "kalite bloku … engellenir", Ö3
    /// "sevk serbestliği yok"). The stock exit and the allocation consumption that go with a
    /// definite shipment are Inventory's (T11/T12) and belong in the same transaction as this share.
    /// </summary>
    public LoadingShare MarkShipped(long expectedVersion, Guid shipmentId, Guid lineId, Quantity shipped, DateTimeOffset now,
        Quantity? kilograms = null, int? pieceCount = null)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "Sevk yalnız yayımlanmış talimatta kaydedilir.");
        RequireNotClosed();
        if (IsContractProcessingDelivery && Weighing is null)
        {
            // LOJ-D12: a subcontract delivery's net kilograms come from the weighbridge; no weighing, no definite shipment.
            throw new LogisticsRuleException(LogisticsRuleCodes.ContractProcessingShipmentWithoutWeighing,
                "Tartısız fason teslim kaydedilemez; önce kantar tartımı girilmelidir.");
        }

        var line = FindLine(lineId);
        RequireNotBlocked(line, "Bloklu satırdan sevk kaydedilemez.");
        RequirePositiveShare(shipmentId, shipped, line.LoadedNotShipped, LogisticsRuleCodes.ShipmentExceedsLoaded,
            "Sevk edilen pay yüklenmiş ama sevk edilmemiş payı aşamaz.");
        RequirePhysicalKilograms(line, kilograms);
        if (kilograms is { } shippedKg && shippedKg.IsGreaterThan(PhysicalKilograms(line.Id, LoadingShareKind.Loaded)
                .Subtract(PhysicalKilograms(line.Id, LoadingShareKind.Shipped))))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentExceedsLoaded,
                "Adetli satırda sevk edilen kg yüklenmiş ama sevk edilmemiş kg'yi aşamaz.");
        }

        if (pieceCount is { } pieces && (pieces <= 0 || shipped.Unit != QuantityUnit.Kilogram))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.PieceCountInvalidOnShipment,
                "Sevk adedi yalnız kg satırında ve sıfırdan büyük tam sayı olarak kaydedilir.");
        }

        line.AddShipped(shipped);
        return Add(new LoadingShare(shipmentId, line.Id, LoadingShareKind.Shipped, shipped, null, null, now.ToUniversalTime(),
            kilograms, pieceCount), now);
    }

    /// <summary>
    /// Marks part of a definite shipment as delivered. The delivery names its source shipment and
    /// is bounded by that shipment's undelivered remainder (§7.4). A block on the line does NOT
    /// stop this record (Business #66 5730092974, LOG-3): a block acts forward — it refuses new
    /// loads, shipments and use — but a shipment recorded BEFORE the block is a physical fact, and
    /// its delivery may still be completed, only up to that shipment's undelivered remainder. This
    /// record creates no new load, shipment or stock exit and lifts no block; a delivery without a
    /// real shipment, on another line's shipment, or above the remainder is refused whole with no
    /// version effect; the same delivery id again is one delivery. The line-level cap is a second
    /// guard that reports <see cref="LogisticsRuleCodes.InternalInvariant"/> (ORG #291 P3-1):
    /// it cannot be reached, because every shipment's remainder sums to the line's.
    /// </summary>
    public LoadingShare MarkDelivered(long expectedVersion, Guid deliveryId, Guid lineId, Guid shipmentId,
        Quantity delivered, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "Teslim yalnız yayımlanmış talimatta kaydedilir.");
        var line = FindLine(lineId);
        var shipment = FindShipment(shipmentId);
        if (shipment.LineId != line.Id)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentOfAnotherLine, "Teslim, başka satırın sevkine bağlanamaz.");
        }

        RequirePositiveShare(deliveryId, delivered, UndeliveredOf(shipment), LogisticsRuleCodes.DeliveryExceedsShipment,
            "Teslim edilen pay kaynak sevkin teslim edilmemiş kalanını aşamaz.");
        if (delivered.IsGreaterThan(line.ShippedNotDelivered))
        {
            // Unreachable by construction: the per-shipment cap above already bounds this. Kept
            // as a second guard, so it reports itself as one (LOG-3, ORG #291 P3-1).
            throw new LogisticsRuleException(LogisticsRuleCodes.InternalInvariant,
                "Teslim edilen pay sevk edilmiş ama teslim edilmemiş payı aşamaz (iç değişmez).");
        }

        line.AddDelivered(delivered);
        return Add(new LoadingShare(deliveryId, line.Id, LoadingShareKind.Delivered, delivered, null, shipment.ShareId,
            now.ToUniversalTime()), now);
    }

    /// <summary>
    /// Records the vehicle's manual weighbridge record (AT-053; OPEN-003: entered by hand). The backend
    /// calculates the net from the two weighings and the declared direction (WGT-001, refused when they
    /// contradict it) and keeps, as facts, the kilograms loaded on the instruction at this moment and the
    /// signed difference net − loaded (WGT-002). The difference is never judged: its tolerance is OPEN-004
    /// (DEC-STK-009), so no share is refused or adjusted because of it. One record per instruction: how a
    /// wrong entry is corrected is not decided, so a second record is refused (fail closed) rather than
    /// replacing the first. Nothing physical is written; Inventory is not touched.
    /// </summary>
    public VehicleWeighing RecordWeighing(long expectedVersion, Guid weighingId, WeighingDirection direction, Quantity firstWeighing,
        Quantity secondWeighing, string recordedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "Kantar tartımı yalnız yayımlanmış talimata kaydedilir.");
        Identity.Require(weighingId, nameof(weighingId));
        if (string.IsNullOrWhiteSpace(recordedBy))
        {
            throw new ArgumentException("Tartımı kaydeden kullanıcı belirtilmelidir.", nameof(recordedBy));
        }

        if (Weighing is not null)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.WeighingAlreadyRecorded,
                "Bu talimatın kantar tartımı zaten kayıtlı; ikinci tartım kaydedilmez, yanlış giriş gerekçeli düzeltmeyle düzeltilir.");
        }

        var net = WeighbridgeCalculator.Net(direction, firstWeighing, secondWeighing);
        // AK-4 (KLN-D119): a piece line weighs in with its loads' physical kilograms; a kg line with its loaded quantity.
        var loaded = LoadedPhysicalKilograms();
        Weighing = new VehicleWeighing(weighingId, direction, firstWeighing, secondWeighing, net, loaded,
            WeighbridgeCalculator.Difference(net, loaded), shares.Count, recordedBy.Trim(), now.ToUniversalTime());
        Touch(now);
        return Weighing;
    }

    /// <summary>
    /// LOJ-D13: a reasoned correction of the weighing after the vehicle left — the weighing was found to be entered wrongly once a
    /// definite shipment was recorded. The authorized actor (the permission is the Application's) enters the two weighings again
    /// with a reason; the backend recalculates the net with the same calculator (WGT-001) and the signed difference against the
    /// loaded snapshot of the original record (WGT-002, no tolerance verdict: OPEN-004). Nothing is overwritten: the original
    /// record and earlier corrections stay for the audit trail and the revision rises by one. Logistics books no invoice: a
    /// difference on an invoiced delivery is closed by a Sales difference invoice (SAT-D312 (3)). Before any shipment the
    /// record is not "after exit" and its correction rule is not decided, so it is refused (fail closed). Nothing physical is
    /// written; Inventory is not touched.
    /// </summary>
    public VehicleWeighingCorrection CorrectWeighing(long expectedVersion, Guid correctionId, WeighingDirection direction,
        Quantity firstWeighing, Quantity secondWeighing, string reason, string correctedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireNotCancelled();
        Identity.Require(correctionId, nameof(correctionId));
        RequireActor(correctedBy, "Düzeltmeyi kaydeden kullanıcı belirtilmelidir.", nameof(correctedBy));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > WeighingCorrectionReasonMaximumLength)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.WeighingCorrectionReasonRequired,
                "Tartı düzeltmesinin gerekçesi girilmeli ve en çok 500 karakter olmalıdır.");
        }

        var original = Weighing ?? throw new LogisticsRuleException(LogisticsRuleCodes.WeighingNotRecorded,
            "Düzeltilecek kantar tartımı kayıtlı değil.");
        if (shares.All(share => share.Kind != LoadingShareKind.Shipped))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.WeighingCorrectionBeforeShipment,
                "Tartı düzeltmesi yalnız araç çıktıktan (kesin sevk kaydedildikten) sonra girilir.");
        }

        if (correctionId == original.WeighingId || weighingCorrections.Any(correction => correction.CorrectionId == correctionId))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateWeighingCorrectionId, "Bu düzeltme kimliği zaten kullanıldı.");
        }

        var net = WeighbridgeCalculator.Net(direction, firstWeighing, secondWeighing);
        var previousNet = weighingCorrections.Count == 0 ? original.Net : weighingCorrections[^1].Net;
        var correction = new VehicleWeighingCorrection(correctionId, WeighingRevision + 1, direction, firstWeighing, secondWeighing,
            net, previousNet, WeighbridgeCalculator.Difference(net, original.LoadedAtWeighing), reason.Trim(), shares.Count,
            correctedBy.Trim(), now.ToUniversalTime());
        weighingCorrections.Add(correction);
        Touch(now);
        return correction;
    }

    /// <summary>LOJ-D13: the longest reason a weighing correction takes (the same bound as a dispatch-note cancel reason).</summary>
    public const int WeighingCorrectionReasonMaximumLength = DispatchNoteCancelReasonMaximumLength;

    /// <summary>
    /// LOJ-D17: records the unload weighing (indirme tartısı) of a cancelled instruction's vehicle — a manual record, no weighbridge
    /// hardware. The backend calculates the net with the loading weighing's calculator (WGT-001, refused when the weighings
    /// contradict the direction) and keeps, as facts, the kilograms loaded on the instruction when it was cancelled and the signed
    /// difference net − loaded (WGT-002). A difference is a warning (<see cref="UnloadWeighing.DifferenceWarning"/>), never a
    /// refusal: the cancel stays as it is (LOJ-D17 (2)). Without this record the cancel is still valid and the instruction reads
    /// "indirme kaydı yok" (LOJ-D17 (3)). Only a cancelled instruction with loaded goods takes it, once — how a wrong entry is
    /// corrected is not decided, so a second record is refused (fail closed) rather than replacing the first. Nothing physical is
    /// written: the goods never left the warehouse, so no stock movement exists and Inventory is not touched (LOJ-D17 (4)); the
    /// order line's physical allocation is not this record's either (LOJ-D16).
    /// </summary>
    public UnloadWeighing RecordUnloadWeighing(long expectedVersion, Guid weighingId, WeighingDirection direction, Quantity firstWeighing,
        Quantity secondWeighing, string recordedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Cancelled, LogisticsRuleCodes.InstructionNotCancelled,
            "İndirme tartısı yalnız iptal edilmiş talimata kaydedilir.");
        Identity.Require(weighingId, nameof(weighingId));
        RequireActor(recordedBy, "İndirme tartısını kaydeden kullanıcı belirtilmelidir.", nameof(recordedBy));
        if (UnloadWeighing is not null)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.UnloadWeighingAlreadyRecorded,
                "Bu talimatın indirme tartısı zaten kayıtlı; düzeltme kuralı karara bağlanmadığı için ikinci tartı kaydedilmez.");
        }

        if (!HasLoadedGoods)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.UnloadNothingLoaded, "Talimatta araca yüklenmiş mal yok; indirme tartısı kaydedilmez.");
        }

        var net = WeighbridgeCalculator.Net(direction, firstWeighing, secondWeighing);
        var loaded = LoadedPhysicalKilograms();
        UnloadWeighing = new UnloadWeighing(weighingId, direction, firstWeighing, secondWeighing, net, loaded,
            WeighbridgeCalculator.Difference(net, loaded), recordedBy.Trim(), now.ToUniversalTime());
        Touch(now);
        return UnloadWeighing;
    }

    /// <summary>
    /// Prepares a dispatch-note (irsaliye) DRAFT from definite shipments of this instruction (AT-055; master v3 §7.8, L-08).
    /// Every named shipment must be a recorded shipment of this instruction, named once, and not on a non-cancelled dispatch
    /// note — a shipment is on at most one (AT-055: "aynı sevkiyat gerçekleşmesi iki kez irsaliyeye bağlanamaz"); a cancelled
    /// note released its shipments (user decision 2026-09-30: correction = cancel + new draft). Each line carries the
    /// shipment's shipped quantity only, in recording order. A block on the line does not stop the draft: the shipment already
    /// happened (LOG-3, a block acts forward), and a note books nothing physical. A note id is never reused, not even after
    /// its note was cancelled.
    /// </summary>
    public DispatchNoteDraft CreateDispatchNoteDraft(long expectedVersion, Guid dispatchNoteId, IReadOnlyCollection<Guid> shipmentIds,
        string createdBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "İrsaliye taslağı yalnız yayımlanmış talimatın sevklerinden hazırlanır.");
        Identity.Require(dispatchNoteId, nameof(dispatchNoteId));
        ArgumentNullException.ThrowIfNull(shipmentIds);
        RequireActor(createdBy, "İrsaliye taslağını hazırlayan kullanıcı belirtilmelidir.", nameof(createdBy));
        if (shipmentIds.Count == 0 || shipmentIds.Any(id => id == Guid.Empty) || shipmentIds.Distinct().Count() != shipmentIds.Count)
        {
            throw new ArgumentException("İrsaliye taslağı en az bir sevki, her birini bir kez adlandırır.", nameof(shipmentIds));
        }

        if (dispatchNotes.Any(note => note.DispatchNoteId == dispatchNoteId))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateDispatchNoteId, "Aynı irsaliye kimliği ikinci kez kullanılamaz.");
        }

        var linked = dispatchNotes.Where(note => note.HoldsShipments).SelectMany(note => note.Lines).Select(line => line.ShipmentId).ToHashSet();
        var chosen = new List<LoadingShare>(shipmentIds.Count);
        foreach (var shipmentId in shipmentIds)
        {
            var shipment = FindShipment(shipmentId);
            if (linked.Contains(shipmentId))
            {
                throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentAlreadyDispatched,
                    "Bu sevk gerçekleşmesi zaten iptal edilmemiş bir irsaliyeye bağlı; ikinci kez bağlanamaz.");
            }

            chosen.Add(shipment);
        }

        var lines = chosen.OrderBy(shipment => IndexOfShare(shipment.ShareId))
            .Select((shipment, index) => new DispatchNoteLine(index + 1, shipment.ShareId, shipment.LineId, shipment.Quantity,
                shipment.Kilograms, shipment.PieceCount))
            .ToArray();
        var draft = new DispatchNoteDraft(dispatchNoteId, DispatchNoteStatus.Draft, Array.AsReadOnly(lines), shares.Count, createdBy.Trim(),
            now.ToUniversalTime(), DispatchSteps + 1);
        dispatchNotes.Add(draft);
        DispatchSteps++;
        Touch(now);
        return draft;
    }

    /// <summary>
    /// Approves (finalises) a DRAFT dispatch note (user decision 2026-09-30). The note becomes <see cref="DispatchNoteStatus.Approved"/>;
    /// its system number is assigned right after, in the same save, by <see cref="AssignDispatchNoteNumber"/> from the company's
    /// gap-free series (the series lives outside this aggregate). An approved note is never deleted, only cancelled. Who may
    /// approve is the permission's, except the note's preparer: ROL-D14 (maker ≠ checker, kept by YOL-D23) refuses the one who
    /// created the draft (it closes ASSUMPTION-AT055-APPROVER).
    /// </summary>
    public DispatchNoteDraft ApproveDispatchNote(long expectedVersion, Guid dispatchNoteId, string approvedBy, DateTimeOffset now) =>
        ApproveDispatchNoteCore(expectedVersion, dispatchNoteId, approvedBy, now, refusePreparer: true);

    /// <summary>
    /// Rebuilds a STORED approval step while the aggregate is restored from its rows. The approval was decided under the rules
    /// in force when it was recorded — a note approved by its preparer before ROL-D14 was enforced (WP6) is history, not a new
    /// decision — so the preparer check is not repeated; every state and step check still is.
    /// </summary>
    public DispatchNoteDraft RestoreDispatchNoteApproval(long expectedVersion, Guid dispatchNoteId, string approvedBy, DateTimeOffset approvedAtUtc) =>
        ApproveDispatchNoteCore(expectedVersion, dispatchNoteId, approvedBy, approvedAtUtc, refusePreparer: false);

    private DispatchNoteDraft ApproveDispatchNoteCore(long expectedVersion, Guid dispatchNoteId, string approvedBy, DateTimeOffset now,
        bool refusePreparer)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "İrsaliye yalnız yayımlanmış talimatta onaylanır.");
        RequireActor(approvedBy, "İrsaliyeyi onaylayan kullanıcı belirtilmelidir.", nameof(approvedBy));
        var (index, note) = FindDispatchNote(dispatchNoteId);
        if (note.Status != DispatchNoteStatus.Draft)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DispatchNoteState, "Yalnız taslak irsaliye onaylanır.");
        }

        if (refusePreparer && string.Equals(note.CreatedBy.Trim(), approvedBy.Trim(), StringComparison.Ordinal))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DispatchNoteSelfApproval,
                "İrsaliye taslağını hazırlayan kişi kendi irsaliyesini onaylayamaz.");
        }

        var approved = note with
        {
            Status = DispatchNoteStatus.Approved,
            ApprovedBy = approvedBy.Trim(),
            ApprovedAtUtc = now.ToUniversalTime(),
            ApprovedStep = DispatchSteps + 1,
        };
        dispatchNotes[index] = approved;
        DispatchSteps++;
        Touch(now);
        return approved;
    }

    /// <summary>
    /// Gives the note approved by the LAST step its system number (once; no version step of its own — it is part of the
    /// approval's save). The number must not be on another note of this instruction; the company-wide uniqueness and the
    /// gap-free sequence are the series owner's (the store, in the same transaction) and SQL Server's unique key.
    /// </summary>
    public DispatchNoteDraft AssignDispatchNoteNumber(Guid dispatchNoteId, DispatchNoteNumber number)
    {
        ArgumentNullException.ThrowIfNull(number);
        var (index, note) = FindDispatchNote(dispatchNoteId);
        if (note.Status != DispatchNoteStatus.Approved || note.Number is not null || note.ApprovedStep != DispatchSteps
            || dispatchNotes.Any(other => other.Number == number))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.InternalInvariant, "İç tutarsızlık: numara yalnız az önce onaylanan irsaliyeye bir kez verilir.");
        }

        var numbered = note with { Number = number };
        dispatchNotes[index] = numbered;
        return numbered;
    }

    /// <summary>
    /// Cancels a draft or an approved dispatch note with a reason (user decision 2026-09-30): nothing is deleted — the note, its
    /// lines and its number stay visible — but its shipments are released, so they can be put on a new note. A cancelled note
    /// cannot be cancelled again or changed. Cancelling an official e-İrsaliye at GİB is outside this system (DEC-INT-001).
    /// </summary>
    public DispatchNoteDraft CancelDispatchNote(long expectedVersion, Guid dispatchNoteId, string cancelledBy, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "İrsaliye yalnız yayımlanmış talimatta iptal edilir.");
        RequireActor(cancelledBy, "İrsaliyeyi iptal eden kullanıcı belirtilmelidir.", nameof(cancelledBy));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > DispatchNoteCancelReasonMaximumLength)
        {
            throw new ArgumentException("İptal gerekçesi boş olamaz ve en fazla 500 karakterdir.", nameof(reason));
        }

        var (index, note) = FindDispatchNote(dispatchNoteId);
        if (note.Status == DispatchNoteStatus.Cancelled || (note.Status == DispatchNoteStatus.Approved && note.Number is null))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DispatchNoteState, "İptal edilmiş irsaliye yeniden iptal edilemez.");
        }

        var cancelled = note with
        {
            Status = DispatchNoteStatus.Cancelled,
            CancelledBy = cancelledBy.Trim(),
            CancelledAtUtc = now.ToUniversalTime(),
            CancelReason = reason.Trim(),
            CancelledStep = DispatchSteps + 1,
        };
        dispatchNotes[index] = cancelled;
        DispatchSteps++;
        Touch(now);
        return cancelled;
    }

    /// <summary>
    /// Records the official e-İrsaliye number of an APPROVED note, once (entered by the user now; a later integration may write
    /// it the same way). It is kept apart from the system number and must be unique per company when present: this aggregate
    /// refuses a number already on one of its notes (cancelled ones too); the store checks the company and SQL Server holds it
    /// as a filtered unique key. Format: the GİB document number — three letters/digits and thirteen digits (year + sequence).
    /// </summary>
    public DispatchNoteDraft SetEDispatchNumber(long expectedVersion, Guid dispatchNoteId, string eDispatchNumber, string setBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(LoadingInstructionStatus.Issued, LogisticsRuleCodes.InstructionNotIssued, "e-İrsaliye numarası yalnız yayımlanmış talimatta kaydedilir.");
        RequireActor(setBy, "e-İrsaliye numarasını kaydeden kullanıcı belirtilmelidir.", nameof(setBy));
        if (!IsEDispatchNumber(eDispatchNumber))
        {
            throw new ArgumentException("e-İrsaliye numarası üç harf/rakam ve on üç rakamdır (ör. ABC2026000000001).", nameof(eDispatchNumber));
        }

        var (index, note) = FindDispatchNote(dispatchNoteId);
        if (note.Status != DispatchNoteStatus.Approved || note.Number is null || note.EDispatchNumber is not null)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DispatchNoteState,
                "e-İrsaliye numarası yalnız onaylanmış ve numarası henüz kaydedilmemiş irsaliyeye bir kez kaydedilir.");
        }

        if (dispatchNotes.Any(other => string.Equals(other.EDispatchNumber, eDispatchNumber, StringComparison.Ordinal)))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.EDispatchNumberInUse, "Bu e-İrsaliye numarası başka bir irsaliyede kayıtlı.");
        }

        var recorded = note with
        {
            EDispatchNumber = eDispatchNumber,
            EDispatchNumberSetBy = setBy.Trim(),
            EDispatchNumberSetAtUtc = now.ToUniversalTime(),
            EDispatchNumberStep = DispatchSteps + 1,
        };
        dispatchNotes[index] = recorded;
        DispatchSteps++;
        Touch(now);
        return recorded;
    }

    /// <summary>The longest cancellation reason kept (the column's width).</summary>
    public const int DispatchNoteCancelReasonMaximumLength = 500;

    /// <summary>The GİB e-document number shape: 3 upper-case letters/digits, then 13 digits (4-digit year + 9-digit sequence).</summary>
    public static bool IsEDispatchNumber(string? value) =>
        value is { Length: 16 } && value.Take(3).All(character => character is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
        && value.Skip(3).All(char.IsAsciiDigit);

    /// <summary>The non-cancelled dispatch note a shipment is on (AT-055), or null while it is on none.</summary>
    public Guid? DispatchNoteOf(Guid shipmentId) =>
        dispatchNotes.FirstOrDefault(note => note.HoldsShipments && note.Lines.Any(line => line.ShipmentId == shipmentId))?.DispatchNoteId;

    private (int Index, DispatchNoteDraft Note) FindDispatchNote(Guid dispatchNoteId)
    {
        var index = dispatchNotes.FindIndex(note => note.DispatchNoteId == dispatchNoteId);
        return index < 0
            ? throw new LogisticsRuleException(LogisticsRuleCodes.DispatchNoteNotFound, "İrsaliye bu talimatta bulunamadı.")
            : (index, dispatchNotes[index]);
    }

    private static void RequireActor(string actor, string message, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(actor))
        {
            throw new ArgumentException(message, parameterName);
        }
    }

    private int IndexOfShare(Guid shareId)
    {
        for (var index = 0; index < shares.Count; index++)
        {
            if (shares[index].ShareId == shareId)
            {
                return index;
            }
        }

        throw new LogisticsRuleException(LogisticsRuleCodes.InternalInvariant, "İç tutarsızlık: sevk pay listesinde yok.");
    }

    /// <summary>What a definite shipment still has undelivered: its quantity minus the deliveries that name it.</summary>
    public Quantity UndeliveredOf(Guid shipmentId) => UndeliveredOf(FindShipment(shipmentId));

    /// <summary>
    /// AG-081: the definite shipment may be cancelled in full only while nothing built on it exists — no delivery, no active
    /// dispatch note — and never on a subcontract delivery. Invoice, official document and returned goods are the host's fences.
    /// </summary>
    public LoadingShare RequireShipmentCancellable(Guid shipmentId)
    {
        RequireNotCancelled();
        if (IsContractProcessingDelivery)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelNotSupported, "Fason teslim sevki iptal edilemez.");
        }

        var shipment = FindShipment(shipmentId);
        if (shares.Any(share => share.Kind == LoadingShareKind.Delivered && share.SourceShipmentId == shipmentId))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelDelivered, "Teslimi kaydedilmiş sevk iptal edilemez.");
        }

        if (DispatchNoteOf(shipmentId) is not null)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelDispatchNoteActive,
                "Sevkin etkin irsaliyesi var; önce irsaliye iptal edilmelidir.");
        }

        return shipment;
    }

    /// <summary>AG-081: records the full cancellation; the quantity is loaded and not shipped again.</summary>
    public LoadingShare CancelShipment(long expectedVersion, Guid shipmentId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var shipment = RequireShipmentCancellable(shipmentId);
        FindLine(shipment.LineId).RemoveShipped(shipment.Quantity);
        var cancelled = shipment with { Kind = LoadingShareKind.ShipmentCancelled, CancelledSharesBefore = shares.Count };
        shares[shares.IndexOf(shipment)] = cancelled;
        Touch(now);
        return cancelled;
    }

    private Quantity UndeliveredOf(LoadingShare shipment) =>
        shares.Where(share => share.Kind == LoadingShareKind.Delivered && share.SourceShipmentId == shipment.ShareId)
            .Aggregate(shipment.Quantity, (left, delivery) => left.Subtract(delivery.Quantity));

    /// <summary>
    /// AK-4 (KLN-D119): a piece (non-kilogram) line's load and shipment carry the physical kilograms of the pieces (the label kg
    /// leaving with them) beside the piece count — required there and refused on a kg line, whose quantity already is kg.
    /// </summary>
    private static void RequirePhysicalKilograms(LoadingInstructionLine line, Quantity? kilograms)
    {
        if (line.InstructedQuantity.Unit == QuantityUnit.Kilogram)
        {
            if (kilograms is not null)
                throw new LogisticsRuleException(LogisticsRuleCodes.PhysicalKilogramsOnKilogramLine,
                    "Kilogram satırında ayrıca fiziksel kg girilmez; miktar zaten kg'dir.");
            return;
        }

        if (kilograms is not { } value || value.Unit != QuantityUnit.Kilogram || value.IsZero)
            throw new LogisticsRuleException(LogisticsRuleCodes.PhysicalKilogramsRequired,
                "Adetli satırda yüklenen ve sevk edilen adedin fiziksel kg'si girilmelidir.");
    }

    /// <summary>AK-4: the physical kilograms of one line's shares of a kind (zero for a kg line, whose shares carry none).</summary>
    public Quantity PhysicalKilograms(Guid lineId, LoadingShareKind kind) =>
        Quantity.Of(shares.Where(share => share.LineId == lineId && share.Kind == kind && share.Kilograms is not null)
            .Aggregate(Quantity.Zero(QuantityUnit.Kilogram), (sum, share) => sum.Add(share.Kilograms!.Value)).Value, QuantityUnit.Kilogram);

    /// <summary>
    /// AK-4: the kilograms on the vehicle — a kg line's loaded quantity plus a piece line's loads' physical kilograms. Re-read
    /// through Of so equal kilograms print equally (3.0 → 3), as every entered quantity does.
    /// </summary>
    private Quantity LoadedPhysicalKilograms() =>
        Quantity.Of(lines.Aggregate(Quantity.Zero(QuantityUnit.Kilogram), (sum, line) => sum.Add(
            line.InstructedQuantity.Unit == QuantityUnit.Kilogram ? line.LoadedQuantity : PhysicalKilograms(line.Id, LoadingShareKind.Loaded))).Value,
            QuantityUnit.Kilogram);

    private LoadingShare FindShipment(Guid shipmentId) =>
        shares.FirstOrDefault(share => share.ShareId == shipmentId && share.Kind == LoadingShareKind.Shipped)
        ?? throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentNotFound, "Kaynak sevk kaydı bulunamadı.");

    private void RequirePositiveShare(Guid shareId, Quantity quantity, Quantity available, string tooMuchCode, string tooMuch)
    {
        Identity.Require(shareId, nameof(shareId));
        if (shares.Any(share => share.ShareId == shareId))
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.DuplicateShareId, "Aynı pay kaydı ikinci kez işlenemez.");
        }

        if (quantity.IsZero)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Pay miktarı sıfırdan büyük olmalıdır.");
        }

        if (quantity.IsGreaterThan(available))
        {
            throw new LogisticsRuleException(tooMuchCode, tooMuch);
        }
    }

    private static void RequireNotBlocked(LoadingInstructionLine line, string message)
    {
        if (line.IsBlocked)
        {
            throw new LogisticsRuleException(LogisticsRuleCodes.LineBlocked, message);
        }
    }

    private LoadingShare Add(LoadingShare share, DateTimeOffset now)
    {
        shares.Add(share);
        Touch(now);
        return share;
    }

    private LoadingInstructionLine FindLine(Guid lineId) =>
        lines.FirstOrDefault(line => line.Id == lineId)
        ?? throw new LogisticsRuleException(LogisticsRuleCodes.LineNotFound, "Talimat satırı bulunamadı.");

    private void RequireStatus(LoadingInstructionStatus required, string code, string message)
    {
        if (Status != required)
        {
            throw new LogisticsRuleException(code, message);
        }
    }

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion != Version)
        {
            throw new LogisticsVersionConflictException(expectedVersion, Version);
        }
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
    }
}

public enum LoadingShareKind
{
    Loaded = 1,
    Shipped = 2,
    Delivered = 3,

    /// <summary>AG-081: a definite shipment cancelled in full. Every reader of definite shipments filters <see cref="Shipped"/>, so a
    /// cancelled one no longer counts; the row stays, with its cancellation record beside it.</summary>
    ShipmentCancelled = 4,
}

/// <summary>
/// One recorded share. Measurement is set for loads only; SourceShipmentId for deliveries only
/// (§7.4: shortage, damage, rejection and return are tied to the source shipment). Not a
/// document, not a stock movement.
/// </summary>
public sealed record LoadingShare(Guid ShareId, Guid LineId, LoadingShareKind Kind, Quantity Quantity,
    MeasurementKind? Measurement, Guid? SourceShipmentId, DateTimeOffset RecordedAtUtc, Quantity? Kilograms = null,
    int? PieceCount = null, int? CancelledSharesBefore = null);

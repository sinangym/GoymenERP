using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Domain.Transfers;

public enum InventoryTransferStatus
{
    Planned = 1,
    InTransit = 2,
    PartiallyAccepted = 3,
    Accepted = 4,

    /// <summary>KLN-D20: the dispatch was reversed by a separate movement before any acceptance; terminal.</summary>
    DispatchCancelled = 5,

    /// <summary>
    /// KLN-D23: every line is terminal and at least one line was written off as an approved transit loss (the rest
    /// were received). A transfer whose every line was received stays <see cref="Accepted"/>; terminal.
    /// </summary>
    Closed = 6,
}

public enum InventoryTransferLineStatus
{
    Planned = 1,
    InTransit = 2,
    Accepted = 3,
    DispatchCancelled = 4,

    /// <summary>KLN-D23 (c): the pending label was written off as an approved transit loss; terminal.</summary>
    WrittenOff = 5,
    PartiallyAccepted = 6,
}

/// <summary>An outgoing or incoming delivery-document identity. Its kind is an owner token, not a closed policy list.</summary>
public sealed record InventoryTransferDocumentReference
{
    public InventoryTransferDocumentReference(string kind, Guid id, Guid? lineId = null)
    {
        var normalized = kind?.Trim();
        Kind = string.IsNullOrWhiteSpace(normalized) || normalized.Length > 64 || normalized.Any(char.IsControl)
            ? throw Invalid("Belge türü 1-64 karakter olmalıdır.")
            : normalized;
        Id = id == Guid.Empty ? throw Invalid("Belge kimliği zorunludur.") : id;
        LineId = lineId == Guid.Empty ? throw Invalid("Belge satırı verildiyse boş olamaz.") : lineId;
    }

    public string Kind { get; }
    public Guid Id { get; }
    public Guid? LineId { get; }

    private static InventoryRuleException Invalid(string message) =>
        new(InventoryRuleCodes.InvalidTransfer, message);
}

public sealed record InventoryTransferPlanLine
{
    public InventoryTransferPlanLine(Guid LineId, Guid LabelId, long ExpectedLabelVersion, Kilograms PlannedQuantity)
        : this(LineId, LabelId, ExpectedLabelVersion, StockPhysicalQuantityV1.FromKilograms(PlannedQuantity)) { }
    private InventoryTransferPlanLine(Guid lineId, Guid labelId, long version, StockPhysicalQuantityV1 quantity)
    { LineId = lineId; LabelId = labelId; ExpectedLabelVersion = version; PhysicalPlannedQuantity = quantity; }
    public static InventoryTransferPlanLine InBaseUnit(Guid lineId, Guid labelId, long version, StockBaseUnitBindingV1 binding, decimal quantity) =>
        new(lineId, labelId, version, StockPhysicalQuantityV1.InBaseUnit(binding, quantity));
    public Guid LineId { get; }
    public Guid LabelId { get; }
    public long ExpectedLabelVersion { get; }
    public Kilograms PlannedQuantity => PhysicalPlannedQuantity.RequireKilograms();
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1 PhysicalPlannedQuantity { get; }
}

/// <summary>
/// The exact stored buckets of one planned label at dispatch. Supplying every bucket makes a dispatch a whole-label
/// operation while preserving Free/Blocked state losslessly. Active-allocation checks remain the writer's SQL race gate.
/// </summary>
public sealed record InventoryTransferDispatchLine(
    Guid LineId,
    long LabelVersion,
    IReadOnlyList<StockBalance> Buckets);

public sealed record InventoryTransferBaseBucketSelection(int Sequence, decimal Quantity);

public sealed record InventoryTransferAcceptedLineState(
    Guid LineId,
    DateTimeOffset AcceptedAtUtc,
    InventoryTransferDocumentReference IncomingDocument)
{
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1? PhysicalQuantity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<InventoryTransferBaseBucketSelection>? BaseBuckets { get; init; }
}

/// <summary>KLN-D23 (c): an approved transit-loss decision of one still pending line.</summary>
public sealed record InventoryTransferWrittenOffLineState(Guid LineId, DateTimeOffset WrittenOffAtUtc);

/// <summary>
/// One dispatched bucket. <paramref name="Pieces"/> (KLN-D119, AK-2b) is the bucket's stored piece count on a
/// piece-tracking label and null on a kg-only label; every transfer leg moves the bucket's pieces with its kilograms.
/// </summary>
public sealed record InventoryTransferBucketEffect
{
    public InventoryTransferBucketEffect(StockPosition Position, Kilograms Quantity, PieceCount? Pieces = null)
        : this(Position, StockPhysicalQuantityV1.FromKilograms(Quantity), Pieces) { }
    internal InventoryTransferBucketEffect(StockPosition position, StockPhysicalQuantityV1 quantity, PieceCount? pieces = null)
    { Position = position; PhysicalQuantity = quantity; Pieces = pieces; }
    public StockPosition Position { get; }
    public Kilograms Quantity => PhysicalQuantity.RequireKilograms();
    public PieceCount? Pieces { get; }
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1 PhysicalQuantity { get; }
    internal StockMovementLine MovementLine(StockDirection direction) => PhysicalQuantity.Binding is { } binding
        ? StockMovementLine.InBaseUnit(Position, direction, binding, PhysicalQuantity.Value) : new(Position, direction, Quantity, Pieces);
}

public sealed record InventoryTransferLineEffect
{
    public InventoryTransferLineEffect(Guid LineId, Guid LabelId, Kilograms PlannedQuantity, Kilograms ActualQuantity, decimal DifferenceKg,
        IReadOnlyList<InventoryTransferBucketEffect> Buckets)
        : this(LineId, LabelId, StockPhysicalQuantityV1.FromKilograms(PlannedQuantity), StockPhysicalQuantityV1.FromKilograms(ActualQuantity), DifferenceKg, Buckets) { }
    internal InventoryTransferLineEffect(Guid lineId, Guid labelId, StockPhysicalQuantityV1 planned, StockPhysicalQuantityV1 actual, decimal difference,
        IReadOnlyList<InventoryTransferBucketEffect> buckets)
    { LineId = lineId; LabelId = labelId; PhysicalPlannedQuantity = planned; PhysicalActualQuantity = actual; PhysicalDifference = difference; Buckets = buckets; }
    public Guid LineId { get; }
    public Guid LabelId { get; }
    public Kilograms PlannedQuantity => PhysicalPlannedQuantity.RequireKilograms();
    public Kilograms ActualQuantity => PhysicalActualQuantity.RequireKilograms();
    public decimal DifferenceKg { get { _ = ActualQuantity; return PhysicalDifference; } }
    public IReadOnlyList<InventoryTransferBucketEffect> Buckets { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1 PhysicalPlannedQuantity { get; }
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1 PhysicalActualQuantity { get; }
    [System.Text.Json.Serialization.JsonIgnore] public decimal PhysicalDifference { get; }
    public PieceCount? ActualPieces => Buckets.All(bucket => bucket.Pieces is not null) && Buckets.Count != 0
        ? Buckets.Aggregate(PieceCount.Zero, (sum, bucket) => sum + bucket.Pieces!.Value) : null;
}

public sealed record InventoryTransferDispatchEffect(
    Guid TransferId,
    long TransferVersion,
    InventoryTransferDocumentReference OutgoingDocument,
    DateTimeOffset DispatchedAtUtc,
    IReadOnlyList<InventoryTransferLineEffect> Lines)
{
    public StockMovement Movement(Guid movementId, Guid companyId) => new(
        movementId,
        companyId,
        StockMovementKind.TransferDispatch,
        DispatchedAtUtc,
        new StockSourceReference(InventoryTransfer.SourceKind, TransferId),
        Lines.SelectMany(line => line.Buckets)
            .Select(bucket => bucket.MovementLine(StockDirection.Out)));
}

public sealed record InventoryTransferAcceptanceEffect(
    Guid TransferId,
    long TransferVersion,
    InventoryTransferDocumentReference IncomingDocument,
    DateTimeOffset AcceptedAtUtc,
    InventoryTransferLineEffect Line)
{
    public StockMovement Movement(Guid movementId, Guid companyId) => new(
        movementId,
        companyId,
        StockMovementKind.TransferAccept,
        AcceptedAtUtc,
        new StockSourceReference(InventoryTransfer.SourceKind, TransferId, Line.LineId),
        Line.Buckets.Select(bucket => bucket.MovementLine(StockDirection.In)));
}

/// <summary>
/// KLN-D21: the automatic fire of a receipt shortage. The receiver's entered kilograms are final; the dispatched
/// label is first accepted whole at the destination and this separate Out line then removes the missing kilograms
/// from that destination bucket. No tolerance and no extra approval apply (an application reading, revocable).
/// </summary>
public sealed record InventoryTransferReceiptShortageEffect(
    Guid TransferId,
    Guid LineId,
    DateTimeOffset ReceivedAtUtc,
    InventoryTransferBucketEffect Bucket)
{
    public StockMovement Movement(Guid movementId, Guid companyId) => new(
        movementId,
        companyId,
        StockMovementKind.TransferReceiptShortage,
        ReceivedAtUtc,
        new StockSourceReference(InventoryTransfer.SourceKind, TransferId, LineId),
        [new StockMovementLine(Bucket.Position, StockDirection.Out, Bucket.Quantity, Bucket.Pieces)]);
}

/// <summary>
/// B-22c: one received line. <see cref="Acceptance"/> always moves the whole dispatched label to the destination;
/// a shortage adds <see cref="Shortage"/>; an overage is only reported here, because KLN-D24 keeps the excess out of
/// stock until a different person approves it.
/// </summary>
public sealed record InventoryTransferReceiptEffect(
    InventoryTransferAcceptanceEffect Acceptance,
    Kilograms DispatchedQuantity,
    Kilograms ReceivedQuantity,
    Kilograms ShortageQuantity,
    Kilograms OverageQuantity,
    InventoryTransferReceiptShortageEffect? Shortage)
{
    /// <summary>KLN-D119: the dispatched pieces of a piece-tracking label, else null.</summary>
    public PieceCount? DispatchedPieces { get; init; }

    /// <summary>KLN-D119: the receiver's counted pieces of a piece-tracking label, else null.</summary>
    public PieceCount? ReceivedPieces { get; init; }

    /// <summary>KLN-D119: the missing pieces (moved out with the shortage kilograms), else null.</summary>
    public PieceCount? ShortagePieces { get; init; }

    /// <summary>KLN-D119: the excess pieces (waiting with the excess kilograms for approval), else null.</summary>
    public PieceCount? OveragePieces { get; init; }
}

/// <summary>KLN-D24: the approved receipt excess, one In line on the received destination bucket.</summary>
public sealed record InventoryTransferReceiptOverageEffect(
    Guid TransferId,
    Guid LineId,
    DateTimeOffset ApprovedAtUtc,
    InventoryTransferBucketEffect Bucket)
{
    public StockMovement Movement(Guid movementId, Guid companyId) => new(
        movementId,
        companyId,
        StockMovementKind.TransferReceiptOverage,
        ApprovedAtUtc,
        new StockSourceReference(InventoryTransfer.SourceKind, TransferId, LineId),
        [new StockMovementLine(Bucket.Position, StockDirection.In, Bucket.Quantity, Bucket.Pieces)]);
}

/// <summary>
/// KLN-D23 (c): the approved transit loss of one pending line. The dispatched kilograms already left the source at
/// dispatch, so the loss changes no balance: every dispatched bucket is recorded as an In and an Out of the same
/// kilograms on its exact source position, which keeps the written-off quantity a movement fact of its own.
/// </summary>
public sealed record InventoryTransferTransitLossEffect(
    Guid TransferId,
    long TransferVersion,
    DateTimeOffset WrittenOffAtUtc,
    InventoryTransferLineEffect Line)
{
    public StockMovement Movement(Guid movementId, Guid companyId) => new(
        movementId,
        companyId,
        StockMovementKind.TransferTransitLoss,
        WrittenOffAtUtc,
        new StockSourceReference(InventoryTransfer.SourceKind, TransferId, Line.LineId),
        Line.Buckets.SelectMany(bucket => new[]
        {
            bucket.MovementLine(StockDirection.In),
            bucket.MovementLine(StockDirection.Out),
        }));
}

/// <summary>
/// KLN-D20: the reverse of a whole dispatch. The dispatch row and its movement stay; this separate inbound movement
/// puts every dispatched bucket back at its exact source position (same block, owner, custodian and location). Cost is
/// not touched here: KLN-D64 (2), while transfers do not post to the cost ledger the cancellation does not either. When
/// transfer cost posting starts, the reverse re-enters the source at the unit cost used at dispatch, never at the source's
/// average at cancel time (KLN-D64 (1), <see cref="Costing.AverageCostCalculator.ApplyTransferDispatchCancel"/>).
/// </summary>
public sealed record InventoryTransferDispatchCancellationEffect(
    Guid TransferId,
    long TransferVersion,
    DateTimeOffset CancelledAtUtc,
    IReadOnlyList<InventoryTransferLineEffect> Lines)
{
    public StockMovement Movement(Guid movementId, Guid companyId) => new(
        movementId,
        companyId,
        StockMovementKind.TransferDispatchCancellation,
        CancelledAtUtc,
        new StockSourceReference(InventoryTransfer.SourceKind, TransferId),
        Lines.SelectMany(line => line.Buckets)
            .Select(bucket => bucket.MovementLine(StockDirection.In)));
}

/// <summary>
/// DEC-STK-008 / INV-R20: a same-company two-leg transfer. Planning changes no stock. Dispatch derives the actual
/// shipped quantity from every stored bucket of every named label and moves those whole labels into transit. Acceptance
/// moves one whole dispatched label to the target context; accepting a subset of lines is the supported partial-accept
/// grain. B-22c receipt adds the receiver's weighed kilograms: a shortage is a separate automatic fire (KLN-D21), an
/// excess waits for a maker-checker approval (KLN-D24) and a pending label may be written off as an approved transit
/// loss (KLN-D23 (c)). Loss, damage and missing acceptance remain separate events.
/// </summary>
public sealed class InventoryTransfer
{
    public const string SourceKind = "inventory.transfer";

    private readonly Line[] lines;

    public InventoryTransfer(
        Guid id,
        Guid companyId,
        Guid sourceLocationId,
        StockCustodian sourceCustodian,
        Guid destinationLocationId,
        StockCustodian destinationCustodian,
        DateTimeOffset plannedAtUtc,
        IEnumerable<InventoryTransferPlanLine> lines)
    {
        Id = RequireId(id, "Transfer");
        CompanyId = RequireId(companyId, "Şirket");
        SourceLocationId = RequireId(sourceLocationId, "Kaynak konum");
        DestinationLocationId = RequireId(destinationLocationId, "Hedef konum");
        SourceCustodian = sourceCustodian.Id == Guid.Empty ? throw Invalid("Kaynak gözeten zorunludur.") : sourceCustodian;
        DestinationCustodian = destinationCustodian.Id == Guid.Empty ? throw Invalid("Hedef gözeten zorunludur.") : destinationCustodian;
        if (SourceLocationId == DestinationLocationId && SourceCustodian == DestinationCustodian)
        {
            throw Invalid("Transfer hedefi kaynak fiziksel yerinden farklı olmalıdır.");
        }

        RequireUtc(plannedAtUtc, "Plan zamanı");
        PlannedAtUtc = plannedAtUtc;
        ArgumentNullException.ThrowIfNull(lines);
        this.lines = [.. lines.Select(CreateLine)];
        if (this.lines.Any(line => line.PhysicalPlannedQuantity.Binding is { } binding && binding.CompanyId != companyId))
            throw Invalid("Plan miktarının şirketi transfer şirketiyle aynı olmalıdır.");
        if (this.lines.Length == 0 || this.lines.Select(line => line.LineId).Distinct().Count() != this.lines.Length
            || this.lines.Select(line => line.LabelId).Distinct().Count() != this.lines.Length)
        {
            throw Invalid("Transfer en az bir benzersiz satır ve etiket içermelidir.");
        }
    }

    public Guid Id { get; }
    public Guid CompanyId { get; }
    public Guid SourceLocationId { get; }
    public StockCustodian SourceCustodian { get; }
    public Guid DestinationLocationId { get; }
    public StockCustodian DestinationCustodian { get; }
    public DateTimeOffset PlannedAtUtc { get; }
    public DateTimeOffset? DispatchedAtUtc { get; private set; }
    public DateTimeOffset? DispatchCancelledAtUtc { get; private set; }
    public InventoryTransferDocumentReference? OutgoingDocument { get; private set; }
    public long Version { get; private set; } = 1;
    public InventoryTransferStatus Status { get; private set; } = InventoryTransferStatus.Planned;
    public IReadOnlyList<InventoryTransferLineSnapshot> Lines =>
        [.. lines.Select(line => line.Snapshot())];

    public static InventoryTransfer Restore(
        Guid id,
        Guid companyId,
        Guid sourceLocationId,
        StockCustodian sourceCustodian,
        Guid destinationLocationId,
        StockCustodian destinationCustodian,
        DateTimeOffset plannedAtUtc,
        IEnumerable<InventoryTransferPlanLine> plannedLines,
        long storedVersion,
        InventoryTransferStatus storedStatus,
        DateTimeOffset? dispatchedAtUtc,
        InventoryTransferDocumentReference? outgoingDocument,
        IEnumerable<InventoryTransferDispatchLine>? dispatchedLines,
        IEnumerable<InventoryTransferAcceptedLineState>? acceptedLines,
        DateTimeOffset? dispatchCancelledAtUtc = null,
        IEnumerable<InventoryTransferWrittenOffLineState>? writtenOffLines = null)
    {
        var transfer = new InventoryTransfer(id, companyId, sourceLocationId, sourceCustodian,
            destinationLocationId, destinationCustodian, plannedAtUtc, plannedLines);
        var accepted = acceptedLines?.OrderBy(line => line.AcceptedAtUtc).ThenBy(line => line.LineId).ToArray() ?? [];
        var writtenOff = writtenOffLines?.ToArray() ?? [];
        if (storedStatus == InventoryTransferStatus.Planned)
        {
            if (storedVersion != 1 || dispatchedAtUtc is not null || outgoingDocument is not null
                || dispatchedLines is not null || accepted.Length != 0 || writtenOff.Length != 0)
            {
                throw Invalid("Kayıtlı planlanmış transfer durumu tutarsız.");
            }

            return transfer;
        }

        if (dispatchedAtUtc is null || outgoingDocument is null || dispatchedLines is null)
        {
            throw Invalid("Kayıtlı yoldaki transferin çıkış bilgisi eksik.");
        }

        transfer.Dispatch(1, dispatchedAtUtc.Value, outgoingDocument, dispatchedLines);
        if (dispatchCancelledAtUtc is { } cancelledAtUtc)
        {
            if (accepted.Length != 0 || writtenOff.Length != 0)
            {
                throw Invalid("İptal edilmiş transfer çıkışında kabul veya kayıp kaydı olamaz.");
            }

            transfer.CancelDispatch(transfer.Version, cancelledAtUtc);
        }

        // Acceptances and write-offs are replayed in their recorded order; a line in both is refused by the second.
        var events = accepted
            .Select(acceptance => (At: acceptance.AcceptedAtUtc, acceptance.LineId,
                Acceptance: (InventoryTransferAcceptedLineState?)acceptance,
                WriteOff: (InventoryTransferWrittenOffLineState?)null))
            .Concat(writtenOff.Select(writeOff => (At: writeOff.WrittenOffAtUtc, writeOff.LineId,
                Acceptance: (InventoryTransferAcceptedLineState?)null, WriteOff: (InventoryTransferWrittenOffLineState?)writeOff)))
            .OrderBy(item => item.At)
            .ThenBy(item => item.LineId)
            .ToArray();
        foreach (var item in events)
        {
            if (item.Acceptance is { } acceptance)
            {
                if (acceptance.PhysicalQuantity is { } quantity)
                    transfer.AcceptBaseLine(transfer.Version, acceptance.LineId, acceptance.AcceptedAtUtc, acceptance.IncomingDocument, quantity, acceptance.BaseBuckets);
                else transfer.AcceptLine(transfer.Version, acceptance.LineId, acceptance.AcceptedAtUtc, acceptance.IncomingDocument);
            }
            else if (item.WriteOff is { } writeOff)
            {
                transfer.WriteOffLine(transfer.Version, writeOff.LineId, writeOff.WrittenOffAtUtc);
            }
        }

        if (transfer.Version != storedVersion || transfer.Status != storedStatus)
        {
            throw Invalid("Kayıtlı transfer sürümü veya durumu olaylarıyla uyuşmuyor.");
        }

        return transfer;
    }

    public InventoryTransferDispatchEffect Dispatch(
        long expectedVersion,
        DateTimeOffset dispatchedAtUtc,
        InventoryTransferDocumentReference outgoingDocument,
        IEnumerable<InventoryTransferDispatchLine> actualLines)
    {
        RequireVersion(expectedVersion);
        RequireUtc(dispatchedAtUtc, "Çıkış zamanı");
        if (dispatchedAtUtc < PlannedAtUtc)
        {
            throw Invalid("Çıkış zamanı transfer planından önce olamaz.");
        }
        ArgumentNullException.ThrowIfNull(outgoingDocument);
        ArgumentNullException.ThrowIfNull(actualLines);
        if (Status != InventoryTransferStatus.Planned)
        {
            throw Invalid("Yalnız planlanmış transfer yola çıkarılabilir.");
        }

        var supplied = actualLines.ToArray();
        if (supplied.Length != lines.Length || supplied.Select(line => line.LineId).Distinct().Count() != supplied.Length)
        {
            throw Invalid("Çıkış bütün transfer satırlarını tam bir kez içermelidir.");
        }

        var effects = new List<InventoryTransferLineEffect>(lines.Length);
        foreach (var line in lines)
        {
            var actual = supplied.SingleOrDefault(candidate => candidate.LineId == line.LineId)
                ?? throw Invalid("Çıkış bütün transfer satırlarını içermelidir.");
            effects.Add(ValidateDispatch(line, actual));
        }

        foreach (var effect in effects)
        {
            var line = lines.Single(candidate => candidate.LineId == effect.LineId);
            line.Dispatch(effect);
        }

        Version = checked(Version + 1);
        Status = InventoryTransferStatus.InTransit;
        DispatchedAtUtc = dispatchedAtUtc;
        OutgoingDocument = outgoingDocument;
        return new(Id, Version, outgoingDocument, dispatchedAtUtc, effects.ToArray());
    }

    public InventoryTransferAcceptanceEffect AcceptLine(
        long expectedVersion,
        Guid lineId,
        DateTimeOffset acceptedAtUtc,
        InventoryTransferDocumentReference incomingDocument)
    {
        RequireVersion(expectedVersion);
        RequireUtc(acceptedAtUtc, "Kabul zamanı");
        ArgumentNullException.ThrowIfNull(incomingDocument);
        if (Status is not (InventoryTransferStatus.InTransit or InventoryTransferStatus.PartiallyAccepted))
        {
            throw Invalid("Yalnız yoldaki transfer satırı kabul edilebilir.");
        }

        if (DispatchedAtUtc is null || acceptedAtUtc < DispatchedAtUtc)
        {
            throw Invalid("Kabul zamanı transfer çıkışından önce olamaz.");
        }

        var line = lines.SingleOrDefault(candidate => candidate.LineId == lineId)
            ?? throw Invalid("Transfer satırı bulunamadı.");
        if (line.Status != InventoryTransferLineStatus.InTransit || line.Effect is null)
        {
            throw Invalid("Transfer satırı yolda değil veya daha önce kabul edildi.");
        }

        var targetBuckets = line.Effect.Buckets
            .Select(bucket => new InventoryTransferBucketEffect(
                bucket.Position.Relocate(DestinationCustodian, DestinationLocationId), bucket.PhysicalQuantity, bucket.Pieces))
            .ToArray();
        line.Accept(acceptedAtUtc, incomingDocument);
        Version = checked(Version + 1);
        Status = Settle();
        var effect = line.Effect with { Buckets = targetBuckets };
        return new(Id, Version, incomingDocument, acceptedAtUtc, effect);
    }

    /// <summary>URN-D28: only the declared real base quantity enters the destination. The rest remains in transit.
    /// No automatic loss, tolerance or proportional distribution across blocks is selected here.</summary>
    public InventoryTransferAcceptanceEffect AcceptBaseLine(long expectedVersion, Guid lineId, DateTimeOffset acceptedAtUtc,
        InventoryTransferDocumentReference incomingDocument, StockPhysicalQuantityV1 received, IReadOnlyList<InventoryTransferBaseBucketSelection>? selected = null)
    {
        RequireVersion(expectedVersion); RequireUtc(acceptedAtUtc, "Kabul zamanı"); ArgumentNullException.ThrowIfNull(incomingDocument);
        var line = lines.SingleOrDefault(item => item.LineId == lineId) ?? throw Invalid("Transfer satırı bulunamadı.");
        if (Status is not (InventoryTransferStatus.InTransit or InventoryTransferStatus.PartiallyAccepted) || DispatchedAtUtc is null
            || acceptedAtUtc < DispatchedAtUtc || line.Status is not (InventoryTransferLineStatus.InTransit or InventoryTransferLineStatus.PartiallyAccepted)
            || line.Effect is not { } original || original.PhysicalActualQuantity.Binding is not { } binding || received.Binding != binding
            || received.Value <= 0 || received.Value > original.PhysicalActualQuantity.Value - line.AcceptedBaseQuantity)
            throw Invalid("Kabul gerçek yoldaki temel birim miktarını ve aynı donmuş birim kanıtını ister.");
        var selection = selected?.ToArray() ?? (original.Buckets.Count == 1
            ? [new InventoryTransferBaseBucketSelection(1, received.Value)]
            : line.AcceptedBaseQuantity == 0 && received.Value == original.PhysicalActualQuantity.Value
                ? original.Buckets.Select((bucket, index) => new InventoryTransferBaseBucketSelection(index + 1, bucket.PhysicalQuantity.Value)).ToArray()
                : throw Invalid("Birden çok fiziksel kovada kısmi kabul için gerçek kaynak kova seçimi gereklidir."));
        if (selection.Length < 1 || selection.Length > original.Buckets.Count || selection.Select(x => x.Sequence).Distinct().Count() != selection.Length
            || selection.Any(x => x.Sequence < 1 || x.Sequence > original.Buckets.Count || x.Quantity <= 0
                || x.Quantity > original.Buckets[x.Sequence - 1].PhysicalQuantity.Value - line.AcceptedBuckets.GetValueOrDefault(x.Sequence))
            || selection.Sum(x => x.Quantity) != received.Value)
            throw Invalid("Seçilen gerçek kova miktarı yoldaki kaynak miktarını aşamaz.");
        var buckets = selection.OrderBy(x => x.Sequence).Select(item => new InventoryTransferBucketEffect(
            original.Buckets[item.Sequence - 1].Position.Relocate(DestinationCustodian, DestinationLocationId),
            StockPhysicalQuantityV1.InBaseUnit(binding, item.Quantity))).ToArray();
        line.AcceptBase(acceptedAtUtc, incomingDocument, received.Value, selection);
        Version = checked(Version + 1); Status = Settle();
        return new(Id, Version, incomingDocument, acceptedAtUtc, new(line.LineId, line.LabelId,
            original.PhysicalPlannedQuantity, received, received.Value - original.PhysicalPlannedQuantity.Value, buckets));
    }

    /// <summary>
    /// B-22c receipt of one in-transit line with the receiver's weighed kilograms (KLN-D21: the entered kg is final).
    /// The whole dispatched label is accepted at the destination exactly as <see cref="AcceptLine"/> does. A shortage
    /// becomes a separate automatic fire movement; an overage is only reported (KLN-D24 approval comes later). A
    /// KLN-D91: a label dispatched in more than one block/lot bucket is received only with its full dispatched kilograms;
    /// a difference is refused and never split over the buckets.
    /// </summary>
    public InventoryTransferReceiptEffect ReceiveLine(
        long expectedVersion,
        Guid lineId,
        DateTimeOffset receivedAtUtc,
        InventoryTransferDocumentReference incomingDocument,
        Kilograms receivedQuantity,
        PieceCount? receivedPieces = null)
    {
        if (receivedQuantity.Value <= 0m)
        {
            throw Invalid("Teslim alınan miktar sıfırdan büyük olmalıdır.");
        }

        var candidate = lines.SingleOrDefault(item => item.LineId == lineId);
        if (candidate?.Effect is { } dispatched && dispatched.Buckets.Count != 1
            && (receivedQuantity != dispatched.ActualQuantity
                || (receivedPieces is { } multiPieces && dispatched.ActualPieces is { } multiDispatched
                    && multiPieces != multiDispatched)))
        {
            throw Invalid("Birden çok blok veya partiyle sevk edilen etiket yalnız tam miktarla teslim alınır.");
        }

        if (candidate?.Effect is { } tracked)
        {
            RequireReceivedPieces(tracked, receivedQuantity, receivedPieces);
        }

        var acceptance = AcceptLine(expectedVersion, lineId, receivedAtUtc, incomingDocument);
        var dispatchedQuantity = acceptance.Line.ActualQuantity;
        var shortage = dispatchedQuantity > receivedQuantity
            ? Kilograms.Of(dispatchedQuantity.Value - receivedQuantity.Value)
            : Kilograms.Zero;
        var overage = receivedQuantity > dispatchedQuantity
            ? Kilograms.Of(receivedQuantity.Value - dispatchedQuantity.Value)
            : Kilograms.Zero;
        var dispatchedPieces = acceptance.Line.ActualPieces;
        PieceCount? shortagePieces = dispatchedPieces is { } sent && receivedPieces is { } got
            ? PieceCount.Of(Math.Max(0, sent.Value - got.Value))
            : null;
        PieceCount? overagePieces = dispatchedPieces is { } sentAgain && receivedPieces is { } gotAgain
            ? PieceCount.Of(Math.Max(0, gotAgain.Value - sentAgain.Value))
            : null;
        var shortageEffect = shortage.Value > 0m
            ? new InventoryTransferReceiptShortageEffect(Id, lineId, receivedAtUtc,
                new InventoryTransferBucketEffect(acceptance.Line.Buckets[0].Position, shortage, shortagePieces))
            : null;
        return new(acceptance, dispatchedQuantity, receivedQuantity, shortage, overage, shortageEffect)
        {
            DispatchedPieces = dispatchedPieces,
            ReceivedPieces = receivedPieces,
            ShortagePieces = shortagePieces,
            OveragePieces = overagePieces,
        };
    }

    /// <summary>
    /// KLN-D119 (AK-2b): a piece-tracking label is received with the receiver's counted pieces, a kg-only label without
    /// them. The received pieces and kilograms are both positive. A piece difference moves together with a kilogram
    /// difference in the same direction (a missing piece is missing kilograms; an excess piece is excess kilograms): the
    /// shortage fire and the excess approval are each one line, so a piece difference without such a kilogram difference
    /// is refused rather than split into a second movement. A received count equal to the dispatched one is always valid.
    /// </summary>
    private static void RequireReceivedPieces(InventoryTransferLineEffect dispatched, Kilograms receivedQuantity,
        PieceCount? receivedPieces)
    {
        var dispatchedPieces = dispatched.ActualPieces;
        if (dispatchedPieces is null && receivedPieces is not null)
        {
            throw new InventoryRuleException(InventoryRuleCodes.PieceCountNotTracked,
                "Adetsiz sevk edilen etiket adetle teslim alınmaz.");
        }

        if (dispatchedPieces is not { } sent)
        {
            return;
        }

        if (receivedPieces is not { } got)
        {
            throw new InventoryRuleException(InventoryRuleCodes.PieceCountRequired,
                "Adetli sevk edilen etiket teslim alınan adetle kaydedilir.");
        }

        if (got.Value == 0)
        {
            throw new InventoryRuleException(InventoryRuleCodes.InvalidPieceCount,
                "Teslim alınan adet sıfırdan büyük olmalıdır.");
        }

        var pieceSign = Math.Sign(got.Value - sent.Value);
        if (pieceSign != 0 && pieceSign != Math.Sign(receivedQuantity.Value - dispatched.ActualQuantity.Value))
        {
            throw new InventoryRuleException(InventoryRuleCodes.InvalidPieceCount,
                "Adet farkı aynı yönde bir kilogram farkıyla birlikte kaydedilir.");
        }
    }

    /// <summary>
    /// KLN-D24: the stock effect of an approved receipt excess on an already received single-bucket line. It changes
    /// no transfer state; the maker-checker rule and the excess quantity are the writer's stored facts.
    /// </summary>
    public InventoryTransferReceiptOverageEffect ReceiptOverage(
        Guid lineId,
        Kilograms overageQuantity,
        DateTimeOffset approvedAtUtc,
        PieceCount? overagePieces = null)
    {
        RequireUtc(approvedAtUtc, "Onay zamanı");
        if (overageQuantity.Value <= 0m)
        {
            throw Invalid("Fazla teslim miktarı sıfırdan büyük olmalıdır.");
        }

        var line = lines.SingleOrDefault(candidate => candidate.LineId == lineId)
            ?? throw Invalid("Transfer satırı bulunamadı.");
        if (line.Status != InventoryTransferLineStatus.Accepted || line.Effect is null
            || line.AcceptedAtUtc is not { } acceptedAtUtc)
        {
            throw Invalid("Fazla teslim yalnız teslim alınmış satırda onaylanabilir.");
        }

        if (line.Effect.Buckets.Count != 1)
        {
            // KLN-D91: a multi-block label is received only in full, so it never carries an excess to approve.
            throw Invalid("Birden çok blok veya partiyle sevk edilen etiket yalnız tam miktarla teslim alınır.");
        }

        if (approvedAtUtc < acceptedAtUtc)
        {
            throw Invalid("Onay zamanı teslim almadan önce olamaz.");
        }

        if ((line.Effect.ActualPieces is null) != (overagePieces is null))
        {
            // KLN-D119: the excess of a piece-tracking label names its pieces (zero when only kilograms are in excess);
            // a kg-only label's excess never does.
            throw new InventoryRuleException(overagePieces is null ? InventoryRuleCodes.PieceCountRequired
                : InventoryRuleCodes.PieceCountNotTracked, "Adetli etiketin fazlası adetle, adetsiz etiketinki adetsiz onaylanır.");
        }

        var position = line.Effect.Buckets[0].Position.Relocate(DestinationCustodian, DestinationLocationId);
        return new(Id, lineId, approvedAtUtc, new InventoryTransferBucketEffect(position, overageQuantity, overagePieces));
    }

    /// <summary>
    /// KLN-D23 (c): writes one pending (in-transit) line off as an approved transit loss. The maker-checker approval is
    /// the writer's stored fact; this method guards the transfer state. A transfer closes only when no pending line is
    /// left; <see cref="InventoryTransferStatus.Closed"/> marks one that closed with at least one written-off line.
    /// </summary>
    public InventoryTransferTransitLossEffect WriteOffLine(
        long expectedVersion,
        Guid lineId,
        DateTimeOffset writtenOffAtUtc)
    {
        RequireVersion(expectedVersion);
        RequireUtc(writtenOffAtUtc, "Kayıp zamanı");
        if (Status is not (InventoryTransferStatus.InTransit or InventoryTransferStatus.PartiallyAccepted))
        {
            throw Invalid("Yalnız yoldaki transfer satırı kayıp olarak kapatılabilir.");
        }

        if (DispatchedAtUtc is null || writtenOffAtUtc < DispatchedAtUtc)
        {
            throw Invalid("Kayıp zamanı transfer çıkışından önce olamaz.");
        }

        var line = lines.SingleOrDefault(candidate => candidate.LineId == lineId)
            ?? throw Invalid("Transfer satırı bulunamadı.");
        if (line.Status != InventoryTransferLineStatus.InTransit || line.Effect is null)
        {
            throw Invalid("Transfer satırı yolda değil veya daha önce kapatıldı.");
        }

        line.WriteOff(writtenOffAtUtc);
        Version = checked(Version + 1);
        Status = Settle();
        return new(Id, Version, writtenOffAtUtc, line.Effect);
    }

    private InventoryTransferStatus Settle()
    {
        if (lines.All(line => line.Status is InventoryTransferLineStatus.Accepted
                or InventoryTransferLineStatus.WrittenOff))
        {
            return lines.Any(line => line.Status == InventoryTransferLineStatus.WrittenOff)
                ? InventoryTransferStatus.Closed
                : InventoryTransferStatus.Accepted;
        }

        return lines.Any(line => line.Status is InventoryTransferLineStatus.Accepted or InventoryTransferLineStatus.PartiallyAccepted)
            ? InventoryTransferStatus.PartiallyAccepted
            : InventoryTransferStatus.InTransit;
    }

    /// <summary>
    /// KLN-D20: reverses the whole dispatch. Only an in-transit transfer whose every line is still in transit can be
    /// cancelled; an accepted or partially accepted transfer never can. The cancellation window (KLN-D25/D27) is decided
    /// by <see cref="InventoryTransferCancelWindow"/> before this is called; this method only guards the stock state.
    /// </summary>
    public InventoryTransferDispatchCancellationEffect CancelDispatch(long expectedVersion, DateTimeOffset cancelledAtUtc)
    {
        RequireVersion(expectedVersion);
        RequireUtc(cancelledAtUtc, "İptal zamanı");
        if (Status != InventoryTransferStatus.InTransit
            || lines.Any(line => line.Status != InventoryTransferLineStatus.InTransit || line.Effect is null))
        {
            throw Invalid("Yalnız hiçbir satırı kabul edilmemiş yoldaki transferin çıkışı iptal edilebilir.");
        }

        if (DispatchedAtUtc is null || cancelledAtUtc < DispatchedAtUtc)
        {
            throw Invalid("İptal zamanı transfer çıkışından önce olamaz.");
        }

        var effects = lines.Select(line => line.Effect!).ToArray();
        foreach (var line in lines)
        {
            line.CancelDispatch();
        }

        Version = checked(Version + 1);
        Status = InventoryTransferStatus.DispatchCancelled;
        DispatchCancelledAtUtc = cancelledAtUtc;
        return new(Id, Version, cancelledAtUtc, effects);
    }

    private InventoryTransferLineEffect ValidateDispatch(Line line, InventoryTransferDispatchLine actual)
    {
        if (actual.LabelVersion != line.ExpectedLabelVersion || actual.LabelVersion < 1)
        {
            throw Invalid("Etiket sürümü planla tam eşleşmelidir.");
        }

        if (actual.Buckets is null || actual.Buckets.Count == 0)
        {
            throw Invalid("Etiketin çıkışta pozitif stok bakiyesi olmalıdır.");
        }

        var effects = new List<InventoryTransferBucketEffect>(actual.Buckets.Count);
        foreach (var bucket in actual.Buckets)
        {
            if (bucket is null || bucket.Position is null || bucket.PhysicalQuantity.Value <= 0m
                || bucket.PhysicalQuantity.Binding != line.PhysicalPlannedQuantity.Binding
                || bucket.Position.CompanyId != CompanyId || bucket.Position.LabelId != line.LabelId
                || bucket.Position.LocationId != SourceLocationId || bucket.Position.Custodian != SourceCustodian)
            {
                throw Invalid("Etiketin bütün bakiyeleri planlanan kaynak şirket/konum/gözeten bağlamında olmalıdır.");
            }

            effects.Add(new(bucket.Position, bucket.PhysicalQuantity, bucket.Pieces));
        }

        if (effects.Select(effect => effect.Position.Block).Distinct().Count() != effects.Count
            || effects.Select(effect => new
            {
                effect.Position.CompanyId,
                effect.Position.Owner,
                effect.Position.Custodian,
                effect.Position.LocationId,
                effect.Position.ProductId,
                effect.Position.LabelId,
            }).Distinct().Count() != 1)
        {
            throw Invalid("Bir etiketin çıkış bakiyeleri tek fiziksel parçayı ve benzersiz blok kovalarını göstermelidir.");
        }

        var actualValue = effects.Sum(effect => effect.PhysicalQuantity.Value);
        var actualQuantity = line.PhysicalPlannedQuantity.Binding is { } binding
            ? StockPhysicalQuantityV1.InBaseUnit(binding, actualValue) : StockPhysicalQuantityV1.FromKilograms(Kilograms.Positive(actualValue));
        return new(line.LineId, line.LabelId, line.PhysicalPlannedQuantity, actualQuantity,
            actualValue - line.PhysicalPlannedQuantity.Value, effects.ToArray());
    }

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion < 1 || expectedVersion != Version)
        {
            throw Invalid("Transfer sürümü güncel değil.");
        }
    }

    private static Line CreateLine(InventoryTransferPlanLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.LineId == Guid.Empty || line.LabelId == Guid.Empty || line.ExpectedLabelVersion < 1
            || line.PhysicalPlannedQuantity.Value <= 0m)
        {
            throw Invalid("Transfer satırı kimlik, etiket sürümü ve pozitif plan miktarı ister.");
        }

        return new(line.LineId, line.LabelId, line.ExpectedLabelVersion, line.PhysicalPlannedQuantity);
    }

    private static Guid RequireId(Guid id, string what) =>
        id == Guid.Empty ? throw Invalid($"{what} kimliği zorunludur.") : id;

    private static void RequireUtc(DateTimeOffset value, string what)
    {
        if (value.Offset != TimeSpan.Zero) throw Invalid($"{what} UTC olmalıdır.");
    }

    private static InventoryRuleException Invalid(string message) =>
        new(InventoryRuleCodes.InvalidTransfer, message);

    private sealed class Line(Guid lineId, Guid labelId, long expectedLabelVersion, StockPhysicalQuantityV1 plannedQuantity)
    {
        public Guid LineId { get; } = lineId;
        public Guid LabelId { get; } = labelId;
        public long ExpectedLabelVersion { get; } = expectedLabelVersion;
        public StockPhysicalQuantityV1 PhysicalPlannedQuantity { get; } = plannedQuantity;
        public InventoryTransferLineStatus Status { get; private set; } = InventoryTransferLineStatus.Planned;
        public InventoryTransferLineEffect? Effect { get; private set; }

        public void Dispatch(InventoryTransferLineEffect effect)
        {
            Effect = effect;
            Status = InventoryTransferLineStatus.InTransit;
        }

        public DateTimeOffset? AcceptedAtUtc { get; private set; }
        public InventoryTransferDocumentReference? IncomingDocument { get; private set; }

        public void Accept(DateTimeOffset acceptedAtUtc, InventoryTransferDocumentReference incomingDocument)
        {
            AcceptedAtUtc = acceptedAtUtc;
            IncomingDocument = incomingDocument;
            Status = InventoryTransferLineStatus.Accepted;
        }

        public Dictionary<int, decimal> AcceptedBuckets { get; } = [];
        public decimal AcceptedBaseQuantity { get; private set; }
        public void AcceptBase(DateTimeOffset at, InventoryTransferDocumentReference document, decimal quantity, IReadOnlyList<InventoryTransferBaseBucketSelection> selected)
        {
            foreach (var item in selected) AcceptedBuckets[item.Sequence] = checked(AcceptedBuckets.GetValueOrDefault(item.Sequence) + item.Quantity);
            AcceptedBaseQuantity = checked(AcceptedBaseQuantity + quantity); AcceptedAtUtc = at; IncomingDocument = document;
            Status = AcceptedBaseQuantity == Effect!.PhysicalActualQuantity.Value ? InventoryTransferLineStatus.Accepted : InventoryTransferLineStatus.PartiallyAccepted;
        }
        public void CancelDispatch() => Status = InventoryTransferLineStatus.DispatchCancelled;

        public DateTimeOffset? WrittenOffAtUtc { get; private set; }

        public void WriteOff(DateTimeOffset writtenOffAtUtc)
        {
            WrittenOffAtUtc = writtenOffAtUtc;
            Status = InventoryTransferLineStatus.WrittenOff;
        }

        public InventoryTransferLineSnapshot Snapshot() => new(LineId, LabelId, ExpectedLabelVersion,
            PhysicalPlannedQuantity, Effect?.PhysicalActualQuantity, Effect?.PhysicalDifference, Status, AcceptedAtUtc, IncomingDocument);
    }
}

public sealed record InventoryTransferLineSnapshot
{
    public InventoryTransferLineSnapshot(Guid lineId, Guid labelId, long expectedLabelVersion, Kilograms plannedQuantity,
        Kilograms? actualQuantity, decimal? differenceKg, InventoryTransferLineStatus status, DateTimeOffset? acceptedAtUtc,
        InventoryTransferDocumentReference? incomingDocument)
        : this(lineId, labelId, expectedLabelVersion, StockPhysicalQuantityV1.FromKilograms(plannedQuantity),
            actualQuantity is { } actual ? StockPhysicalQuantityV1.FromKilograms(actual) : null, differenceKg, status, acceptedAtUtc, incomingDocument) { }
    internal InventoryTransferLineSnapshot(Guid lineId, Guid labelId, long expectedLabelVersion, StockPhysicalQuantityV1 planned,
        StockPhysicalQuantityV1? actual, decimal? difference, InventoryTransferLineStatus status, DateTimeOffset? acceptedAtUtc,
        InventoryTransferDocumentReference? incomingDocument)
    { LineId = lineId; LabelId = labelId; ExpectedLabelVersion = expectedLabelVersion; PhysicalPlannedQuantity = planned; PhysicalActualQuantity = actual;
      PhysicalDifference = difference; Status = status; AcceptedAtUtc = acceptedAtUtc; IncomingDocument = incomingDocument; }
    public Guid LineId { get; }
    public Guid LabelId { get; }
    public long ExpectedLabelVersion { get; }
    public Kilograms PlannedQuantity => PhysicalPlannedQuantity.RequireKilograms();
    public Kilograms? ActualQuantity => PhysicalActualQuantity?.RequireKilograms();
    public decimal? DifferenceKg { get { _ = PlannedQuantity; return PhysicalDifference; } }
    public InventoryTransferLineStatus Status { get; }
    public DateTimeOffset? AcceptedAtUtc { get; }
    public InventoryTransferDocumentReference? IncomingDocument { get; }
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1 PhysicalPlannedQuantity { get; }
    [System.Text.Json.Serialization.JsonIgnore] public StockPhysicalQuantityV1? PhysicalActualQuantity { get; }
    [System.Text.Json.Serialization.JsonIgnore] public decimal? PhysicalDifference { get; }
}

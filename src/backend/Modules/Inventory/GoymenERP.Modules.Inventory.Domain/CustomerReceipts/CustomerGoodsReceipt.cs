using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Domain.CustomerReceipts;

/// <summary>
/// The one place that says which papers a customer goods receipt needs. <see cref="Default"/> asks for the customer's
/// dispatch/document number with its date and for the weighing ticket. Whether a receipt may be recorded without one of
/// them is an open business question (Q-20261222-11); relaxing it is a change here only: the stored columns are nullable.
/// </summary>
public sealed record CustomerGoodsReceiptEvidenceRule(bool DocumentRequired, bool WeighingRequired)
{
    public static CustomerGoodsReceiptEvidenceRule Default { get; } = new(DocumentRequired: true, WeighingRequired: true);
}

/// <summary>
/// The papers the goods came with. A document is a number and its date together; a missing paper is null, never a
/// placeholder text. The weighed kilograms themselves are on the lines and are always required.
/// </summary>
public sealed record CustomerGoodsReceiptEvidence
{
    public const int MaximumReferenceLength = 64;

    public CustomerGoodsReceiptEvidence(string? documentNumber, DateOnly? documentDate, string? weighingTicketNumber,
        CustomerGoodsReceiptEvidenceRule? rule = null)
    {
        var applied = rule ?? CustomerGoodsReceiptEvidenceRule.Default;
        DocumentNumber = Reference(documentNumber);
        DocumentDate = documentDate == default(DateOnly) ? null : documentDate;
        WeighingTicketNumber = Reference(weighingTicketNumber);
        if ((DocumentNumber is null) != (DocumentDate is null) || (applied.DocumentRequired && DocumentNumber is null))
        {
            throw new InventoryRuleException(InventoryRuleCodes.CustomerReceiptDocumentRequired,
                "Müşterinin irsaliye/belge numarası ve tarihi birlikte zorunludur.");
        }

        if (applied.WeighingRequired && WeighingTicketNumber is null)
        {
            throw new InventoryRuleException(InventoryRuleCodes.CustomerReceiptWeighingRequired,
                "Tartı fişi numarası zorunludur.");
        }
    }

    public string? DocumentNumber { get; }

    public DateOnly? DocumentDate { get; }

    public string? WeighingTicketNumber { get; }

    private static string? Reference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= MaximumReferenceLength && !trimmed.Any(char.IsControl)
            ? trimmed
            : throw new InventoryRuleException(InventoryRuleCodes.InvalidCustomerReceipt,
                "Belge ve tartı fişi numarası en fazla 64 karakterdir ve kontrol karakteri içermez.");
    }
}

/// <summary>One received piece: its new label, its lot (heat/coil null = unknown), the weighed kilograms and, when counted, its pieces.</summary>
public sealed record CustomerGoodsReceiptLine(Guid Id, MaterialLot Lot, MaterialLabel Label, Kilograms Quantity,
    PieceCount? Pieces = null);

/// <summary>
/// URT-D38 (AG-042): goods a customer brings to be processed. The goods stay the customer's: every position is owned by that
/// Counterparty and kept by the company, so the receipt never enters the company's stock value (the moving average skips
/// stock another party owns). Every line becomes exactly one receipt movement; a wrong line is undone by its own reverse
/// movement, never edited.
/// </summary>
public sealed class CustomerGoodsReceipt
{
    /// <summary>The source kind of the receipt movement and of its reversal: the receipt document and its line.</summary>
    public const string SourceKind = "inventory.customer-goods-receipt";

    public const int MaximumLines = 100;
    public const int MaximumNoteLength = 1000;

    private readonly CustomerGoodsReceiptLine[] lines;

    public CustomerGoodsReceipt(Guid id, Guid companyId, Guid ownerPartyId, Guid locationId, DateOnly receivedOn,
        CustomerGoodsReceiptEvidence evidence, string? note, IEnumerable<CustomerGoodsReceiptLine> lines)
    {
        Id = StockIds.Require(id, "Müşteri malı kabulü");
        CompanyId = StockIds.Require(companyId, "Kabulün şirketi");
        OwnerPartyId = StockIds.Require(ownerPartyId, "Mal sahibi");
        LocationId = StockIds.Require(locationId, "Kabul konumu");
        ReceivedOn = receivedOn == default ? throw Invalid("Kabul tarihi zorunludur.") : receivedOn;
        ArgumentNullException.ThrowIfNull(evidence);
        Evidence = evidence;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (Note?.Length > MaximumNoteLength)
        {
            throw Invalid("Not en fazla 1000 karakterdir.");
        }

        ArgumentNullException.ThrowIfNull(lines);
        this.lines = [.. lines];
        Validate();
    }

    public Guid Id { get; }

    public Guid CompanyId { get; }

    public Guid OwnerPartyId { get; }

    public Guid LocationId { get; }

    public DateOnly ReceivedOn { get; }

    public CustomerGoodsReceiptEvidence Evidence { get; }

    public string? Note { get; }

    public IReadOnlyList<CustomerGoodsReceiptLine> Lines => lines;

    /// <summary>The customer owns the piece, the company keeps it at the receipt location, free.</summary>
    public StockPosition PositionOf(CustomerGoodsReceiptLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return PositionOf(CompanyId, OwnerPartyId, LocationId, line.Label);
    }

    public static StockPosition PositionOf(Guid companyId, Guid ownerPartyId, Guid locationId, MaterialLabel label) =>
        new(companyId, new StockOwner(StockPartyKind.Counterparty, ownerPartyId),
            new StockCustodian(StockPartyKind.Company, companyId), locationId, label, BlockState.Free);

    /// <summary>The one receipt of a line: the movement id is the line id.</summary>
    public StockMovement ReceiptOf(CustomerGoodsReceiptLine line, DateTimeOffset recordedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new StockMovement(line.Id, CompanyId, StockMovementKind.Receipt, recordedAtUtc,
            new StockSourceReference(SourceKind, Id, line.Id),
            [new StockMovementLine(PositionOf(line), StockDirection.In, line.Quantity, line.Pieces)]);
    }

    /// <summary>The undo of one stored line: the whole received piece leaves the position it was received at.</summary>
    public static StockMovement ReversalOf(Guid movementId, Guid receiptId, Guid lineId, StockPosition position,
        Kilograms quantity, PieceCount? pieces, DateTimeOffset recordedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(position);
        return new StockMovement(movementId, position.CompanyId, StockMovementKind.CustomerGoodsReceiptReversal,
            recordedAtUtc, new StockSourceReference(SourceKind, receiptId, lineId),
            [new StockMovementLine(position, StockDirection.Out, quantity, pieces)]);
    }

    private void Validate()
    {
        if (OwnerPartyId == CompanyId)
        {
            throw Invalid("Müşteri malının sahibi şirketin kendisi olamaz.");
        }

        if (lines.Length is 0 or > MaximumLines)
        {
            throw Invalid("Kabul en az 1, en fazla 100 parça içerir.");
        }

        foreach (var line in lines)
        {
            if (line is null || line.Lot is null || line.Label is null)
            {
                throw Invalid("Kabul satırı lot ve etiket içerir.");
            }

            _ = StockIds.Require(line.Id, "Kabul satırı");
            if (line.Quantity.Value <= 0m)
            {
                throw new InventoryRuleException(InventoryRuleCodes.QuantityNotPositive,
                    "Tartılan miktar sıfırdan büyük olmalıdır.");
            }

            if (line.Lot.CompanyId != CompanyId || line.Label.CompanyId != CompanyId)
            {
                throw new InventoryRuleException(InventoryRuleCodes.LabelCompanyMismatch,
                    "Kabul edilen parça ve lotu kabulün şirketinde kayıtlıdır.");
            }

            if (line.Label.LotId != line.Lot.Id || line.Label.ProductId != line.Lot.ProductId)
            {
                throw Invalid("Etiket kendi lotunu ve lotun ürününü adlandırır.");
            }
        }

        if (lines.Select(line => line.Id).Distinct().Count() != lines.Length
            || lines.Select(line => line.Lot.Id).Distinct().Count() != lines.Length
            || lines.Select(line => line.Label.Id).Distinct().Count() != lines.Length
            || lines.Select(line => line.Label.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != lines.Length)
        {
            throw Invalid("Bir parça bir kabulde bir kez yazılır: etiket kodu tekildir.");
        }
    }

    private static InventoryRuleException Invalid(string message) =>
        new(InventoryRuleCodes.InvalidCustomerReceipt, message);
}

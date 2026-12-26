using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Domain.Invoices;

/// <summary>
/// The lifecycle of a sales invoice. API-32 records <see cref="Draft"/>; API-33 adds the internal approval
/// (<see cref="PendingApproval"/>, <see cref="Approved"/>, <see cref="Rejected"/>) and the pre-approval <see cref="Cancelled"/>;
/// the official-document match (API-35) records no state; the finalisation (API-36) adds <see cref="Finalized"/> — never a silent jump.
/// <c>Approved → Finalized</c> needs the recorded match.
/// <c>Draft → PendingApproval → Approved | Rejected</c>; <c>Draft | PendingApproval → Cancelled</c>. Rejected and Cancelled are
/// terminal and release the shipment shares (SAT-D94); a rejected draft is corrected as a new draft.
/// </summary>
public enum SalesInvoiceState
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Rejected = 4,
    Cancelled = 5,

    /// <summary>API-36 (SAT-D208): the matched invoice is final; its open items are offered to Finance.
    /// Its original facts are immutable; only the separate proved official-cancellation command may release its shares.</summary>
    Finalized = 6,

    /// <summary>SAT-D96: externally cancelled official document; original finalization is retained.</summary>
    OfficiallyCancelled = 7,
}

/// <summary>
/// The approval and cancellation facts of an invoice (API-33): who submitted it and when, who approved or rejected it (never the
/// preparer, SAT-D88/D204) with the optional free-text reason, and who cancelled it before approval with the optional reason.
/// </summary>
public sealed record SalesInvoiceDecisionFacts(
    string? SubmittedBy,
    DateTimeOffset? SubmittedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    string? CancelledBy,
    DateTimeOffset? CancelledAtUtc,
    string? CancellationReason)
{
    public static SalesInvoiceDecisionFacts None { get; } = new(null, null, null, null, null, null, null, null);
}

/// <summary>
/// The invoice's rate (SAT-D90 / SAT-D170 rate day, SAT-D172: written on the invoice as a number when the rate is added and never
/// re-read; SAT-D226: the TL equivalent uses exactly this rate): the TCMB selling rate of the bulletin day the resolver answered,
/// the functional currency (TL) and its money scale.
/// </summary>
public sealed record SalesInvoiceRateSnapshot(decimal Rate, DateOnly RateDay, DateOnly BulletinDate, Guid FunctionalCurrencyId,
    int FunctionalScale);

/// <summary>
/// The invoice header: one customer (party + company account), one currency at the money profile's scale (the price basis order's
/// profile), the server business day the draft was prepared on (the official invoice date comes with the match, SAT-D86), and the
/// rate for a foreign-currency invoice (null for TL).
/// </summary>
public sealed record SalesInvoiceHeader(
    Guid PartyId,
    Guid CompanyAccountId,
    Guid CurrencyId,
    Guid MoneyProfileId,
    string MoneyProfileVersion,
    int AmountScale,
    DateOnly BusinessDate,
    SalesInvoiceRateSnapshot? Rate);

/// <summary>
/// One share an invoice line takes: EITHER a shipment share (MOD-06, AT-055 per share, SAT-D94: the approved dispatch note line,
/// its shipment and the Sales order line it serves, the WHOLE shipped quantity) OR — B2c-3 (SINAN-CEVAP #1189 7567469098 item 2,
/// 7592231410) — a chosen quantity of a service (HZM) order line, which needs no dispatch note: then <see cref="ShipmentId"/>,
/// <see cref="DispatchNoteId"/>, <see cref="DispatchNoteNumber"/> and <see cref="NoteLineNo"/> are all null and
/// <see cref="ShipmentDate"/> is the invoice preparation day ("Fatura hazırlama günü": the due date and the rate day basis of the
/// line). Both carry the price basis revision (SAT-D103/D114/D115 gate) with its commercial fields and tax snapshot.
/// </summary>
public sealed record SalesInvoiceShareInput(
    Guid LineId,
    Guid? ShipmentId,
    Guid? DispatchNoteId,
    string? DispatchNoteNumber,
    int? NoteLineNo,
    DateOnly ShipmentDate,
    Guid SalesOrderId,
    Guid SalesOrderLineId,
    int PriceBasisRevision,
    Guid ProductId,
    Guid UnitId,
    decimal Quantity,
    string QuantityText,
    CommercialDraftFields Commercial,
    SalesLineTaxSnapshot Tax,
    decimal? TheoreticalKilograms = null,
    decimal? ActualKilograms = null,
    bool? ServiceUnitIsKilogram = null)
{
    /// <summary>
    /// SAT-D434 / SAT-D435 (AK-4): a piece line is invoiced as pieces × piece price (<see cref="Quantity"/> is whole pieces); its
    /// theoretical kg (pieces × the kg/unit pinned at approval, SAT-D437, 3 decimals per URN-D9) and actual kg (the scale kg the
    /// weighing difference carried to the share) travel as information only and never change an amount. A kg line carries neither.
    /// SAT-D473: a piece line approved without a kg/unit carries its actual kg only; its theoretical kg (and kg price) is unavailable.
    /// </summary>
    public bool CarriesKilogramInformation => TheoreticalKilograms is not null || ActualKilograms is not null;

    /// <summary>B2c-3: a service-line share (no shipment, no dispatch note); <see cref="ShipmentDate"/> is the preparation day.</summary>
    public bool IsServiceLine => ShipmentId is null;

    /// <summary>
    /// The kilograms this share weighs for the kg price (TK4/TK6): a piece share its kg information (theoretical or actual, by
    /// <paramref name="actual"/>), a kg share its quantity; a service share its quantity only in a kg unit (SINAN-CEVAP 7578572430
    /// item 3: a saat/sefer/adet service line has no kg, so it is unavailable).
    /// </summary>
    public decimal? KilogramsFor(bool actual) => CarriesKilogramInformation
        ? actual ? ActualKilograms : TheoreticalKilograms
        : IsServiceLine && ServiceUnitIsKilogram != true ? null : Quantity;

    /// <summary>
    /// B2c-3 (SINAN-CEVAP 7592231410): a chosen quantity of a service (HZM) order line on the invoice prepared on
    /// <paramref name="preparationDay"/>; no dispatch facts and no kg information (it was never weighed).
    /// </summary>
    public static SalesInvoiceShareInput ServiceLine(Guid lineId, DateOnly preparationDay, Guid salesOrderId, Guid salesOrderLineId,
        int priceBasisRevision, Guid productId, Guid unitId, bool unitIsKilogram, decimal quantity, string quantityText,
        CommercialDraftFields commercial, SalesLineTaxSnapshot tax) =>
        new(lineId, null, null, null, null, preparationDay, salesOrderId, salesOrderLineId, priceBasisRevision, productId, unitId,
            quantity, quantityText, commercial, tax, ServiceUnitIsKilogram: unitIsKilogram);
}

/// <summary>One instalment of the invoice's payable amount (SAT-D124: the last takes the remainder) with its due date (SAT-D129).</summary>
public sealed record SalesInvoiceInstalment(int SequenceNo, DateOnly DueDate, string SharePercent, Money Amount);

/// <summary>A stored invoice line: the share, the frozen amounts (invoice currency) and the TL amounts of a foreign-currency invoice.</summary>
public sealed class SalesInvoiceLine
{
    internal SalesInvoiceLine(int lineNo, SalesInvoiceShareInput share, decimal netUnitPrice, decimal vatPercent, decimal? withholdingShare,
        SalesInvoiceAmountSet amounts, SalesInvoiceFunctionalLine? functional)
    {
        LineNo = lineNo >= 1 ? lineNo : throw new ArgumentOutOfRangeException(nameof(lineNo));
        Share = share;
        NetUnitPrice = netUnitPrice;
        VatPercent = vatPercent;
        WithholdingShare = withholdingShare;
        Amounts = amounts;
        Functional = functional;
    }

    public Guid Id => Share.LineId;

    public int LineNo { get; }

    public SalesInvoiceShareInput Share { get; }

    public decimal NetUnitPrice { get; }

    public decimal VatPercent { get; }

    public decimal? WithholdingShare { get; }

    public SalesInvoiceAmountSet Amounts { get; }

    public SalesInvoiceFunctionalLine? Functional { get; }
}

/// <summary>
/// A sales invoice draft (S5 API-32; SAT-D7 manual flow: the ERP prepares and checks, the official invoice is issued in the
/// external program — there is no "Fatura Kes" here). One company (server-resolved, immutable), one customer, one currency, one
/// rate, one due plan (SAT-D101), 1–500 shares — whole shipment shares, each at most once on an active invoice (AT-055, SAT-D94),
/// and (B2c-3) chosen quantities of service order lines, each line once per invoice and never above its cap. Amounts
/// come from <see cref="SalesInvoiceCalculator"/> once, at creation, and are frozen; the instalments split the payable amount
/// (SAT-D124). The document number is a technical display identifier (Ö8), never the official invoice number.
/// </summary>
public sealed partial class SalesInvoice
{
    public const int MaximumLines = SalesOrderDraft.MaximumLines;
    public const int MaximumDocumentNoLength = SalesOrderDraft.MaximumDocumentNoLength;
    public const int MaximumActorLength = SalesOrderDraft.MaximumActorLength;
    public const int MaximumDispatchNumberLength = 64;

    /// <summary>AK-4: the kg information's stored scale (Ö2: kilograms carry at most three decimals).</summary>
    public const int KilogramInformationScale = 3;
    public const int MaximumReasonLength = SalesOrderDraft.MaximumRejectionReasonLength;

    private readonly List<SalesInvoiceLine> lines = [];
    private readonly List<SalesInvoiceInstalment> instalments = [];

    private SalesInvoice(Guid id, Guid companyId, string documentNo, SalesInvoiceHeader header, string createdBy, DateTimeOffset createdAtUtc,
        long version)
    {
        Id = Identity.Require(id, nameof(id));
        CompanyId = Identity.Require(companyId, nameof(companyId));
        DocumentNo = RequireText(documentNo, MaximumDocumentNoLength, nameof(documentNo));
        Header = header;
        CreatedBy = RequireText(createdBy, MaximumActorLength, nameof(createdBy));
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        Version = version >= 1 ? version : throw new ArgumentOutOfRangeException(nameof(version));
    }

    public Guid Id { get; }

    public Guid CompanyId { get; }

    public string DocumentNo { get; }

    public SalesInvoiceHeader Header { get; }

    public SalesInvoiceState State { get; private set; } = SalesInvoiceState.Draft;

    /// <summary>Optimistic concurrency: 1 at creation; every later command (API-33…36) advances it by one.</summary>
    public long Version { get; private set; }

    public SalesInvoiceDecisionFacts Decision { get; private set; } = SalesInvoiceDecisionFacts.None;

    /// <summary>
    /// True when the shares are held by this invoice (AT-055, SAT-D94): a draft, a pending or an approved invoice. A rejected or
    /// cancelled invoice has released them (the store stamps the line's <c>ReleasedAtUtc</c> in the same save).
    /// </summary>
    public bool HoldsShares => State is SalesInvoiceState.Draft or SalesInvoiceState.PendingApproval or SalesInvoiceState.Approved
        or SalesInvoiceState.Finalized;

    public string CreatedBy { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public IReadOnlyList<SalesInvoiceLine> Lines => lines.AsReadOnly();

    public IReadOnlyList<SalesInvoiceInstalment> Instalments => instalments.AsReadOnly();

    /// <summary>The invoice-currency totals: exact sums of the frozen lines (never re-rounded).</summary>
    public SalesInvoiceAmountSet Totals => SalesInvoiceCalculator.Sum([.. lines.Select(line => line.Amounts)], Header.CurrencyId,
        Header.AmountScale);

    /// <summary>The TL totals of a foreign-currency invoice (sums of the lines = sums of the VAT groups, SAT-D223); null for TL.</summary>
    public SalesInvoiceAmountSet? FunctionalTotals => Header.Rate is { } rate
        ? SalesInvoiceCalculator.Sum([.. lines.Select(line => line.Functional!.Amounts)], rate.FunctionalCurrencyId, rate.FunctionalScale)
        : null;

    /// <summary>
    /// Records a draft. The shares are checked here (unique line and shipment ids, positive quantities, a known dispatch number);
    /// the amounts are the calculator's (a share without a price, a price in another unit or a tax without a source is refused,
    /// never a zero amount); the due plan's instalments split the payable amount (SAT-D124; a plan the amount cannot be split into
    /// is refused, SAT-D157).
    /// </summary>
    public static SalesInvoice Create(Guid id, Guid companyId, string documentNo, SalesInvoiceHeader header,
        IReadOnlyList<SalesInvoiceShareInput> shares, IReadOnlyList<SalesDueDate> dueDates, SalesDueTerms dueTerms, string createdBy,
        DateTimeOffset now, Guid kilogramUnitId = default)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(dueDates);
        ArgumentNullException.ThrowIfNull(dueTerms);
        RequireHeader(header);
        if (shares.Count == 0)
        {
            throw new SalesRuleException(SalesRuleCodes.InvoiceWithoutLines, "Satırsız fatura taslağı kaydedilmez.");
        }

        if (shares.Count > MaximumLines)
        {
            throw new SalesRuleException(SalesRuleCodes.TooManyLines, $"Bir fatura taslağı en fazla {MaximumLines} satır taşır.");
        }

        var lineIds = new HashSet<Guid>();
        var shipments = new HashSet<Guid>();
        var serviceLines = new HashSet<Guid>();
        foreach (var share in shares)
        {
            ArgumentNullException.ThrowIfNull(share);
            RequireShare(share);
            if (!lineIds.Add(share.LineId))
            {
                throw new SalesRuleException(SalesRuleCodes.DuplicateLineId, "Aynı satır kimliği ikinci kez verilemez.");
            }

            if (share.ShipmentId is { } shipmentId && !shipments.Add(shipmentId))
            {
                throw new SalesRuleException(SalesRuleCodes.InvoiceShareDuplicated, "Aynı sevk payı bir faturada iki kez yer alamaz.");
            }

            if (share.IsServiceLine && !serviceLines.Add(share.SalesOrderLineId))
            {
                throw new SalesRuleException(SalesRuleCodes.InvoiceServiceLineDuplicated,
                    "Aynı hizmet satırı bir faturada iki kez yer alamaz; miktarı tek satırda verilir.");
            }
        }

        if (dueDates.Count != dueTerms.Instalments.Count || dueDates.Any(date => date is null || !date.IsResolved)
            || dueDates.Select(date => date.SequenceNo).SequenceEqual(dueTerms.Instalments.Select(instalment => instalment.SequenceNo)) is false)
        {
            throw new SalesRuleException(SalesRuleCodes.InvoiceDueDateMissing, "Faturanın her taksitinin vade tarihi bilinmelidir.");
        }

        var conversion = header.Rate is { } rate
            ? new SalesInvoiceFunctionalConversion(ExchangeRate.Of(header.CurrencyId, rate.FunctionalCurrencyId, rate.Rate), rate.FunctionalScale)
            : null;
        // SAT-D541 (a): a piece share priced per kilogram is invoiced on the scale kg it carries (ActualKilograms); without the
        // kilogram identity, or without a scale kg, it has no amount and the invoice is refused (never the theoretical weight).
        var inputs = shares.Select((share, index) => new SalesInvoiceLineInput(share.LineId, index + 1, share.UnitId, share.Quantity,
            share.Commercial, share.Tax, kilogramUnitId != Guid.Empty && share.Commercial.PriceUnitId == kilogramUnitId
                && share.UnitId != kilogramUnitId ? share.ActualKilograms : null)).ToList();
        var amounts = SalesInvoiceCalculator.Calculate(inputs, header.CurrencyId, header.AmountScale, conversion);
        if (!amounts.IsComputed)
        {
            throw amounts.State switch
            {
                SalesInvoiceAmountsState.TaxUnavailable => new SalesRuleException(SalesRuleCodes.InvoiceTaxUnavailable,
                    "Bir satırın vergisi kaynak bekliyor; fatura taslağı kaydedilmez."),
                SalesInvoiceAmountsState.AmountOutOfRange => new SalesRuleException(SalesRuleCodes.InvoiceAmountOutOfRange,
                    "Fatura tutarı tam olarak tutulamıyor; taslak kaydedilmez."),
                _ => new SalesRuleException(SalesRuleCodes.InvoiceLineUnpriced,
                    "Bir satırın fiyatı yok ya da sipariş biriminde değil; fatura taslağı kaydedilmez."),
            };
        }

        var invoice = new SalesInvoice(id, companyId, documentNo, header, createdBy, now, version: 1);
        var byLine = amounts.Lines.ToDictionary(line => line.LineId);
        for (var index = 0; index < shares.Count; index++)
        {
            var computed = byLine[shares[index].LineId];
            invoice.lines.Add(new SalesInvoiceLine(index + 1, shares[index], computed.NetUnitPrice, computed.VatPercent,
                computed.WithholdingShare, computed.Amounts, computed.Functional));
        }

        var split = SalesDueDateCalculator.SplitAmount(dueTerms, amounts.Totals!.Payable);
        for (var index = 0; index < split.Count; index++)
        {
            invoice.instalments.Add(new SalesInvoiceInstalment(split[index].SequenceNo, dueDates[index].DueDate!.Value,
                dueDates[index].SharePercent, split[index].Amount));
        }

        return invoice;
    }

    /// <summary>Sends the draft for internal approval: <c>Draft → PendingApproval</c> (the submitter is recorded).</summary>
    public void Submit(long expectedVersion, string actorId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        RequireState(SalesInvoiceState.Draft, "Yalnız taslak fatura onaya gönderilir.");
        State = SalesInvoiceState.PendingApproval;
        Decision = Decision with { SubmittedBy = actor, SubmittedAtUtc = now.ToUniversalTime() };
        Advance();
    }

    /// <summary>
    /// Approves a pending invoice: <c>PendingApproval → Approved</c>. The approver is never the preparer or the submitter
    /// (SAT-D88/D204, <see cref="SalesRuleCodes.InvoiceSelfApproval"/>); the permission fence is the service's. Nothing else is
    /// produced here — the official match (API-35) and the finalisation (API-36) are later slices.
    /// </summary>
    public void Approve(long expectedVersion, string actorId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        RequireState(SalesInvoiceState.PendingApproval, "Yalnız onay bekleyen fatura onaylanır.");
        RequireNotPreparer(actor);
        State = SalesInvoiceState.Approved;
        Decision = Decision with { DecidedBy = actor, DecidedAtUtc = now.ToUniversalTime(), DecisionReason = null };
        Advance();
    }

    /// <summary>
    /// Rejects a pending invoice: <c>PendingApproval → Rejected</c> with an optional free-text reason. Rejected is terminal and
    /// releases the shares; the correction is a new draft. The decider is never the preparer or the submitter.
    /// </summary>
    public void Reject(long expectedVersion, string actorId, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        var text = RequireReason(reason);
        RequireState(SalesInvoiceState.PendingApproval, "Yalnız onay bekleyen fatura reddedilir.");
        RequireNotPreparer(actor);
        State = SalesInvoiceState.Rejected;
        Decision = Decision with { DecidedBy = actor, DecidedAtUtc = now.ToUniversalTime(), DecisionReason = text };
        Advance();
    }

    /// <summary>
    /// Cancels an invoice before its approval: <c>Draft | PendingApproval → Cancelled</c> (terminal; the shares are released).
    /// An approved invoice is not cancelled here: its official reverse record, the allocated-payment warning (SAT-D96) and the
    /// e-invoice warning belong to the later slice that has the Finance allocation port.
    /// </summary>
    public void Cancel(long expectedVersion, string actorId, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        var text = RequireReason(reason);
        if (State is not (SalesInvoiceState.Draft or SalesInvoiceState.PendingApproval))
        {
            throw StateConflict("Yalnız onaya girmemiş ya da onay bekleyen fatura iptal edilir.");
        }

        State = SalesInvoiceState.Cancelled;
        Decision = Decision with { CancelledBy = actor, CancelledAtUtc = now.ToUniversalTime(), CancellationReason = text };
        Advance();
    }

    /// <summary>
    /// Rebuilds a stored invoice from its rows: the frozen amounts are taken as stored (never recomputed), but every line must be
    /// internally consistent (gross = net + VAT, payable = gross − withholding, TL present exactly on a foreign-currency invoice)
    /// and the instalments must add up to the payable total. A corrupt row is refused, never repaired.
    /// </summary>
    public static SalesInvoice Restore(Guid id, Guid companyId, string documentNo, SalesInvoiceHeader header, SalesInvoiceState state,
        long version, string createdBy, DateTimeOffset createdAtUtc, IReadOnlyList<SalesInvoiceLine> storedLines,
        IReadOnlyList<SalesInvoiceInstalment> storedInstalments, SalesInvoiceDecisionFacts? decision = null)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(storedLines);
        ArgumentNullException.ThrowIfNull(storedInstalments);
        var facts = decision ?? SalesInvoiceDecisionFacts.None;
        var invoice = new SalesInvoice(id, companyId, documentNo, header, createdBy, createdAtUtc, version) { State = state, Decision = facts };
        if (!Enum.IsDefined(state) || storedLines.Count is 0 or > MaximumLines || storedInstalments.Count == 0
            || !DecisionIsConsistent(state, createdBy, facts))
        {
            throw new InvalidOperationException("Kayıtlı fatura satırları, taksitleri ya da karar bilgisi okunamadı.");
        }

        for (var index = 0; index < storedLines.Count; index++)
        {
            var line = storedLines[index];
            if (line.LineNo != index + 1 || line.Amounts.Net.CurrencyId != header.CurrencyId
                || (header.Rate is null) != (line.Functional is null)
                || SalesInvoiceCalculator.Set(line.Amounts.Net, line.Amounts.Vat, line.Amounts.Withholding) != line.Amounts)
            {
                throw new InvalidOperationException("Kayıtlı fatura satırı tutarları birbirini tutmuyor.");
            }

            invoice.lines.Add(line);
        }

        invoice.instalments.AddRange(storedInstalments);
        var payable = invoice.Totals.Payable;
        if (storedInstalments.Aggregate(Money.Zero(payable.CurrencyId, payable.Scale), (sum, item) => sum.Add(item.Amount)) != payable)
        {
            throw new InvalidOperationException("Kayıtlı fatura taksitleri ödenecek tutarı tutmuyor.");
        }

        return invoice;
    }

    /// <summary>Builds a stored line (the store's restore path); the amounts are checked by <see cref="Restore"/>.</summary>
    public static SalesInvoiceLine StoredLine(int lineNo, SalesInvoiceShareInput share, decimal netUnitPrice, decimal vatPercent,
        decimal? withholdingShare, SalesInvoiceAmountSet amounts, SalesInvoiceFunctionalLine? functional)
    {
        RequireShare(share);
        return new SalesInvoiceLine(lineNo, share, netUnitPrice, vatPercent, withholdingShare, amounts, functional);
    }

    internal static bool DecisionIsConsistent(SalesInvoiceState state, string createdBy, SalesInvoiceDecisionFacts facts)
    {
        var submitted = facts.SubmittedBy is not null && facts.SubmittedAtUtc is not null;
        var submittedNone = facts.SubmittedBy is null && facts.SubmittedAtUtc is null;
        var decided = facts.DecidedBy is not null && facts.DecidedAtUtc is not null;
        var decidedNone = facts.DecidedBy is null && facts.DecidedAtUtc is null && facts.DecisionReason is null;
        var cancelled = facts.CancelledBy is not null && facts.CancelledAtUtc is not null;
        var cancelledNone = facts.CancelledBy is null && facts.CancelledAtUtc is null && facts.CancellationReason is null;
        var decidedByOther = !decided || (!string.Equals(facts.DecidedBy, createdBy, StringComparison.Ordinal)
            && !string.Equals(facts.DecidedBy, facts.SubmittedBy, StringComparison.Ordinal));
        return state switch
        {
            SalesInvoiceState.Draft => submittedNone && decidedNone && cancelledNone,
            SalesInvoiceState.PendingApproval => submitted && decidedNone && cancelledNone,
            SalesInvoiceState.Approved or SalesInvoiceState.Finalized => submitted && decided && facts.DecisionReason is null && cancelledNone
                && decidedByOther,
            SalesInvoiceState.Rejected => submitted && decided && cancelledNone && decidedByOther,
            SalesInvoiceState.Cancelled => cancelled && decidedNone,
            SalesInvoiceState.OfficiallyCancelled => submitted && decided && decidedByOther
                && facts.DecisionReason is null && cancelled && !string.IsNullOrWhiteSpace(facts.CancellationReason),
            _ => false,
        };
    }

    private void RequireState(SalesInvoiceState expected, string message)
    {
        if (State != expected)
        {
            throw StateConflict(message);
        }
    }

    private void RequireNotPreparer(string actor)
    {
        if (string.Equals(actor, CreatedBy, StringComparison.Ordinal)
            || string.Equals(actor, Decision.SubmittedBy, StringComparison.Ordinal))
        {
            throw new SalesRuleException(SalesRuleCodes.InvoiceSelfApproval,
                "Faturayı hazırlayan ya da onaya gönderen kişi aynı faturaya karar veremez; başkası karar verir.");
        }
    }

    private static string? RequireReason(string? reason)
    {
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        return text is { Length: > MaximumReasonLength }
            ? throw new SalesRuleException(SalesRuleCodes.ApprovalReasonTooLong, $"Neden en fazla {MaximumReasonLength} karakterdir.")
            : text;
    }

    private static string RequireActor(string actorId) => RequireText(actorId, MaximumActorLength, nameof(actorId));

    private SalesRuleException StateConflict(string message) => new(SalesRuleCodes.StateConflict, $"{message} (durum: {State}).");

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion != Version)
        {
            throw new SalesVersionConflictException(expectedVersion, Version);
        }
    }

    private void Advance() => Version = checked(Version + 1);

    private static void RequireHeader(SalesInvoiceHeader header)
    {
        Identity.Require(header.PartyId, nameof(header.PartyId));
        Identity.Require(header.CompanyAccountId, nameof(header.CompanyAccountId));
        Identity.Require(header.CurrencyId, nameof(header.CurrencyId));
        Identity.Require(header.MoneyProfileId, nameof(header.MoneyProfileId));
        RequireText(header.MoneyProfileVersion, 128, nameof(header.MoneyProfileVersion));
        if (header.AmountScale is < 0 or > Money.MaximumScale)
        {
            throw new ArgumentOutOfRangeException(nameof(header), "Tutar ölçeği geçersiz.");
        }

        if (header.Rate is { } rate && (rate.Rate <= 0m || rate.FunctionalCurrencyId == Guid.Empty
            || rate.FunctionalCurrencyId == header.CurrencyId || rate.FunctionalScale is < 0 or > Money.MaximumScale))
        {
            throw new ArgumentException("Fatura kuru geçersiz.", nameof(header));
        }
    }

    private static void RequireShare(SalesInvoiceShareInput share)
    {
        Identity.Require(share.LineId, nameof(share.LineId));
        Identity.Require(share.SalesOrderId, nameof(share.SalesOrderId));
        Identity.Require(share.SalesOrderLineId, nameof(share.SalesOrderLineId));
        Identity.Require(share.ProductId, nameof(share.ProductId));
        Identity.Require(share.UnitId, nameof(share.UnitId));
        RequireText(share.QuantityText, 128, nameof(share.QuantityText));
        ArgumentNullException.ThrowIfNull(share.Commercial);
        ArgumentNullException.ThrowIfNull(share.Tax);
        if (share.IsServiceLine)
        {
            // B2c-3: exactly one source — a service-line share carries no dispatch fact at all and no kg information.
            if (share.DispatchNoteId is not null || share.DispatchNoteNumber is not null || share.NoteLineNo is not null
                || share.CarriesKilogramInformation || share.ServiceUnitIsKilogram is null || share.Quantity <= 0m
                || share.PriceBasisRevision < 0)
            {
                throw new ArgumentException("Hizmet satırı payı irsaliye bilgisi ya da kg bilgisi taşımaz; miktarı pozitiftir.", nameof(share));
            }

            return;
        }

        if (share.ServiceUnitIsKilogram is not null)
        {
            throw new ArgumentException("Sevk payı hizmet birimi bilgisi taşımaz.", nameof(share));
        }

        Identity.Require(share.ShipmentId!.Value, nameof(share.ShipmentId));
        Identity.Require(share.DispatchNoteId ?? Guid.Empty, nameof(share.DispatchNoteId));
        RequireText(share.DispatchNoteNumber, MaximumDispatchNumberLength, nameof(share.DispatchNoteNumber));
        if (share.Quantity <= 0m || share.NoteLineNo is not >= 1 || share.PriceBasisRevision < 0)
        {
            throw new ArgumentException("Sevk payının miktarı, irsaliye satırı ya da revizyonu geçersiz.", nameof(share));
        }

        // AK-4: a piece line always carries its actual (scale) kg; SAT-D473: its theoretical kg only when a kg/unit was pinned at
        // approval. Each present value is positive with at most the kilogram scale (3 decimals); a theoretical kg never travels alone.
        if (share.CarriesKilogramInformation && (share.ActualKilograms is not { } actual || actual <= 0m
            || decimal.Round(actual, KilogramInformationScale, MidpointRounding.AwayFromZero) != actual
            || share.TheoreticalKilograms is { } theoretical && (theoretical <= 0m
                || decimal.Round(theoretical, KilogramInformationScale, MidpointRounding.AwayFromZero) != theoretical)))
        {
            throw new ArgumentException("Adetli fatura satırının gerçek kg bilgisi pozitif olmalı; teorik kg varsa pozitif olmalıdır.", nameof(share));
        }
    }

    private static string RequireText(string? value, int maximumLength, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Değer boş olamaz.", parameterName);
        }

        var text = value.Trim();
        return text.Length <= maximumLength
            ? text
            : throw new ArgumentException($"Değer en fazla {maximumLength} karakterdir.", parameterName);
    }
}

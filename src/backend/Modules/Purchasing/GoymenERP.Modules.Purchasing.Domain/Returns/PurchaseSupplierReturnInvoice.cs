using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Domain.Returns;

/// <summary>AG-080: a supplier return invoice is approved, then finalised with its official identity, then accepted by Finance.</summary>
public enum PurchaseSupplierReturnInvoiceStatus { Draft = 1, Approved = 2, FinancePending = 3, FinanceAccepted = 4, Cancelled = 5 }

/// <summary>Which net price a line is billed at: the original invoice line (SAT-D392) or the selected order's net price (SAT-D451/D453).</summary>
public enum PurchaseSupplierReturnInvoicePriceBasis { OriginalInvoiceLine = 1, SelectedOrderNetPrice = 2 }

/// <summary>One share of a recorded physical return that a line bills. The stock movement already exists; it is only referenced.
/// <see cref="QuantityReason"/> is set only when the return recorded no purchase quantity and the preparer entered it here;
/// <see cref="PayableBeforeEntry"/> is then what the share was held at while its quantity was unknown, for the approver to compare; null when
/// even that amount could not be known.</summary>
public sealed record PurchaseSupplierReturnInvoiceSource(Guid SupplierReturnId, Guid SupplierReturnLineId, Guid GoodsAcceptanceId,
    Guid OrderId, Guid OrderLineId, Guid InventoryMovementId, decimal Quantity, decimal QuantityKg, string? QuantityReason = null,
    decimal? PayableBeforeEntry = null);

/// <summary>The money of one line, produced by the return calculator. This record only carries and checks it; it computes no price.</summary>
public sealed record PurchaseSupplierReturnInvoiceLineAmounts(Guid LineId, PurchaseSupplierReturnInvoicePriceBasis PriceBasis,
    PurchaseInvoiceAmounts Amounts, PurchaseInvoiceAmounts? FunctionalAmounts);

/// <summary>One billed original invoice line. Product, unit, type, purpose and VAT percent are copied from the original line.</summary>
public sealed record PurchaseSupplierReturnInvoiceLine(Guid Id, int LineNo, Guid OriginalInvoiceLineId, Guid ProductId, Guid UnitId,
    string ItemType, string LinePurpose, decimal VatPercent, decimal Quantity, IReadOnlyList<PurchaseSupplierReturnInvoiceSource> Sources);

/// <summary>What the preparer selects for one line; everything else comes from the original invoice.</summary>
public sealed record PurchaseSupplierReturnInvoiceLineSelection(Guid Id, int LineNo, Guid OriginalInvoiceLineId,
    IReadOnlyList<PurchaseSupplierReturnInvoiceSource> Sources);

/// <summary>The frozen facts of the original, Finance-accepted purchase invoice. <see cref="Version"/> is the finalised version Finance
/// admitted, not the later acknowledgement: Finance refuses a return against any other version.</summary>
public sealed record PurchaseSupplierReturnInvoiceOriginal(Guid InvoiceId, long Version, Guid AdmissionId, Guid SupplierPartyId,
    Guid CompanyAccountId, Guid CurrencyId, Guid FunctionalCurrencyId, int MoneyScale, int FunctionalScale, decimal? OfficialRate, DateOnly InvoiceDate);

/// <summary>The official document is issued outside the ERP (DEC-FIN-003); its identity is only recorded here.</summary>
public sealed record PurchaseSupplierReturnInvoiceOfficialIdentity(string DocumentNo, DateOnly DocumentDate, Guid? Ettn);

/// <summary>What the official document says for one line, in the document currency.</summary>
public sealed record PurchaseSupplierReturnInvoiceOfficialLine(Guid LineId, decimal Quantity, PurchaseInvoiceAmounts Amounts);

/// <summary>An official document that does not match the calculated lines, with the reason; kept for review and never booked.</summary>
public sealed record PurchaseSupplierReturnInvoiceDifference(PurchaseSupplierReturnInvoiceOfficialIdentity Official,
    IReadOnlyList<PurchaseSupplierReturnInvoiceOfficialLine> Lines, string Reason, string RecordedBy, DateTimeOffset RecordedAtUtc);

/// <summary>The part of the return the user puts on one open installment of the original invoice.</summary>
public sealed record PurchaseSupplierReturnInvoiceInstallment(Guid OpenItemId, decimal Amount);

/// <summary>What Finance is asked with; null <see cref="Installments"/>: the user chose none. A choice never changes. Only after Finance
/// itself refused it (<see cref="RefusalReason"/>) may a new one follow. <see cref="RefusalOverriddenAtUtc"/>: Finance accepted this very choice
/// after all, because two requests asked with it at once; the refusal stays as history and no longer describes the document.</summary>
public sealed record PurchaseSupplierReturnInvoiceInstallmentChoice(PurchaseSupplierReturnInvoiceInstallment[]? Installments,
    string ChosenBy, DateTimeOffset ChosenAtUtc, string? RefusalReason = null, DateTimeOffset? RefusedAtUtc = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RefusalOverriddenAtUtc = null);

/// <summary>
/// AG-080 (DEC-FIN-003/004, SAT-D392/D393): the financial document of goods that already went back to the supplier. It moves no
/// stock and reopens no order remainder: both happened with the physical return. Maker and checker differ. Without calculated
/// amounts it can be prepared or cancelled, but neither approved nor finalised.
/// </summary>
public sealed class PurchaseSupplierReturnInvoice
{
    public const int MaximumLines = 500;
    public const int MaximumSources = 1000;
    public const int MaximumReasonLength = 2000;
    public const string SourceMismatch = "purchasing_supplier_return_invoice_source_mismatch";
    public const string OriginalNotAccepted = "purchasing_supplier_return_invoice_original_not_accepted";
    public const string StateConflict = "purchasing_supplier_return_invoice_state_conflict";
    public const string AmountsUnavailable = "purchasing_supplier_return_invoice_amounts_unavailable";
    public const string AmountsStale = "purchasing_supplier_return_invoice_amounts_stale";

    /// <summary>The return got a recorded quantity after one was entered by hand, and they differ.</summary>
    public const string EnteredQuantityDiffers = "purchasing_supplier_return_invoice_entered_quantity_differs";
    public const string ReviewRequired = "purchasing_supplier_return_invoice_review_required";
    public const string OfficialMismatch = "purchasing_supplier_return_invoice_official_mismatch";
    public const string FinanceRefused = "purchasing_supplier_return_invoice_finance_refused";

    /// <summary>The document already carries an installment choice Finance may have accepted; another one is never put in its place.</summary>
    public const string InstallmentsFixed = "purchasing_supplier_return_invoice_installments_fixed";
    public const int MaximumDifferences = 50;
    public const string MakerChecker = "purchasing_supplier_return_invoice_maker_checker";

    private PurchaseSupplierReturnInvoice(Guid id, Guid companyId, PurchaseSupplierReturnInvoiceOriginal original,
        PurchaseSupplierReturnInvoiceLine[] lines, string preparedBy, DateTimeOffset preparedAtUtc)
    {
        Id = id; CompanyId = companyId; Original = original; Lines = Array.AsReadOnly(lines);
        PreparedBy = preparedBy; PreparedAtUtc = preparedAtUtc; Version = 1;
    }

    public Guid Id { get; }
    public Guid CompanyId { get; }
    public PurchaseSupplierReturnInvoiceOriginal Original { get; }
    public IReadOnlyList<PurchaseSupplierReturnInvoiceLine> Lines { get; }
    public string PreparedBy { get; }
    public DateTimeOffset PreparedAtUtc { get; }
    public long Version { get; private set; }
    public PurchaseSupplierReturnInvoiceStatus Status { get; private set; } = PurchaseSupplierReturnInvoiceStatus.Draft;

    /// <summary>Null until the calculator priced every line.</summary>
    public IReadOnlyList<PurchaseSupplierReturnInvoiceLineAmounts>? LineAmounts { get; private set; }

    /// <summary>Set instead of amounts when the calculation needs a review; the document then only waits, is priced again or is cancelled.</summary>
    public IReadOnlyList<PurchaseSupplierReturnInvoiceReviewItem>? Review { get; private set; }
    public IReadOnlyList<PurchaseSupplierReturnInvoiceDifference> Differences { get; private set; } = [];
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAtUtc { get; private set; }
    public PurchaseSupplierReturnInvoiceOfficialIdentity? Official { get; private set; }
    public string? FinalizedBy { get; private set; }
    public DateTimeOffset? FinalizedAtUtc { get; private set; }
    public long? FinalizedVersion { get; private set; }

    /// <summary>The choices Finance was or will be asked with, oldest first; empty before finalisation.</summary>
    public IReadOnlyList<PurchaseSupplierReturnInvoiceInstallmentChoice> InstallmentChoices { get; private set; } = [];
    public DateTimeOffset? FinanceAcceptedAtUtc { get; private set; }

    /// <summary>Set when Finance had accepted an earlier choice than the current one; null: it accepted the current one, or none yet.</summary>
    public int? AcceptedInstallmentChoice { get; private set; }

    /// <summary>What Finance accepted, or is asked with while it has not; null before finalisation.</summary>
    public PurchaseSupplierReturnInvoiceInstallmentChoice? EffectiveInstallmentChoice =>
        AcceptedInstallmentChoice is { } index ? InstallmentChoices[index] : InstallmentChoices.LastOrDefault();
    public string? CancelledBy { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }

    public PurchaseInvoiceAmounts? Amounts => LineAmounts is null ? null : Sum(LineAmounts.Select(line => line.Amounts));

    public PurchaseInvoiceAmounts? FunctionalAmounts => LineAmounts is null || Original.OfficialRate is null
        ? null : Sum(LineAmounts.Select(line => line.FunctionalAmounts!));

    /// <summary>Opens a draft against one Finance-accepted purchase invoice. Every source must be a receipt share that invoice billed.</summary>
    public static PurchaseSupplierReturnInvoice Draft(Guid id, PurchaseIncomingInvoice original,
        IEnumerable<PurchaseSupplierReturnInvoiceLineSelection> selections, string preparedBy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(selections);
        if (original.Status != PurchaseIncomingInvoiceStatus.FinanceAccepted || original.AdmissionId is not { } admission
            || original.FinalizedVersion is not { } admittedVersion)
            throw new PurchasingRuleException(OriginalNotAccepted, "İade faturası yalnız Finans'ın kabul ettiği alış faturasına bağlanır.");
        var lines = new List<PurchaseSupplierReturnInvoiceLine>();
        foreach (var selection in selections)
        {
            ArgumentNullException.ThrowIfNull(selection);
            ArgumentNullException.ThrowIfNull(selection.Sources);
            var line = original.Lines.SingleOrDefault(item => item.Id == selection.OriginalInvoiceLineId)
                ?? throw Mismatch("İade satırının orijinal fatura satırı bulunamadı.");
            foreach (var share in selection.Sources.GroupBy(source => source.GoodsAcceptanceId))
            {
                var match = original.Matches.SingleOrDefault(item => item.AcceptanceId == share.Key && item.InvoiceLineId == line.Id
                    && item.ServiceTypeId is null) ?? throw Mismatch("İade edilen kabul bu fatura satırında faturalanmamış.");
                if (share.Any(source => source.OrderId != match.OrderId || source.OrderLineId != match.OrderLineId)
                    || share.Sum(source => source.Quantity) > match.Quantity)
                    throw Mismatch("İade payı faturalanan kabul payıyla uyuşmuyor.");
            }

            lines.Add(new(selection.Id, selection.LineNo, line.Id, line.ProductId, line.UnitId, line.ItemType, line.LinePurpose,
                line.VatPercent, selection.Sources.Sum(source => source.Quantity), selection.Sources));
        }

        return Create(id, original.CompanyId, new(original.Id, admittedVersion, admission, original.SupplierPartyId,
            original.CompanyAccountId, original.CurrencyId, original.FunctionalCurrencyId, original.MoneyScale, original.FunctionalScale,
            original.OfficialRate, original.Source.InvoiceDate), lines, preparedBy, now);
    }

    internal static PurchaseSupplierReturnInvoice Create(Guid id, Guid companyId, PurchaseSupplierReturnInvoiceOriginal original,
        IEnumerable<PurchaseSupplierReturnInvoiceLine> lines, string preparedBy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var value in new[] { id, companyId, original.InvoiceId, original.AdmissionId, original.SupplierPartyId,
            original.CompanyAccountId, original.CurrencyId, original.FunctionalCurrencyId }) Identity.Require(value, nameof(id));
        if (original.Version < 1 || original.InvoiceDate == default || original.MoneyScale is < 0 or > PurchaseIncomingInvoice.MaximumStoredScale
            || original.FunctionalScale is < 0 or > PurchaseIncomingInvoice.MaximumStoredScale
            || (original.CurrencyId != original.FunctionalCurrencyId) != (original.OfficialRate is > 0)
            || (original.CurrencyId == original.FunctionalCurrencyId && original.OfficialRate is not null))
            throw Mismatch("Orijinal fatura bilgisi geçersiz.");
        var frozen = lines.ToArray();
        if (frozen.Length is 0 or > MaximumLines || frozen.Any(line => line is null)
            || frozen.Select(line => line.Id).Distinct().Count() != frozen.Length
            || frozen.Select(line => line.OriginalInvoiceLineId).Distinct().Count() != frozen.Length
            || frozen.Select(line => line.LineNo).Distinct().Count() != frozen.Length)
            throw Mismatch("İade faturası satırları tekil olmalıdır.");
        foreach (var line in frozen)
        {
            if (line.Id == Guid.Empty || line.LineNo < 1 || line.OriginalInvoiceLineId == Guid.Empty || line.ProductId == Guid.Empty
                || line.UnitId == Guid.Empty || string.IsNullOrWhiteSpace(line.ItemType)
                || line.LinePurpose is not ("production-input" or "resale") || line.VatPercent is < 0 or > 100
                || line.Sources is not { Count: > 0 } || !Stored(line.Quantity)
                || line.Sources.Sum(source => source.Quantity) != line.Quantity)
                throw Mismatch("İade faturası satırının kaynağı geçersiz.");
        }

        var sources = frozen.SelectMany(line => line.Sources).ToArray();
        if (sources.Length > MaximumSources || sources.Any(source => source is null || source.SupplierReturnId == Guid.Empty
                || source.SupplierReturnLineId == Guid.Empty || source.GoodsAcceptanceId == Guid.Empty || source.OrderId == Guid.Empty
                || source.OrderLineId == Guid.Empty || source.InventoryMovementId == Guid.Empty || !Stored(source.Quantity)
                || !Stored(source.QuantityKg) || !ValidQuantityReason(source.QuantityReason)
                || (source.QuantityReason is null && source.PayableBeforeEntry is not null) || source.PayableBeforeEntry < 0m)
            || frozen.Any(line => line.Sources.Select(source => source.SupplierReturnLineId).Distinct().Count() != line.Sources.Count))
            throw Mismatch("Fiziksel iade payı geçersiz veya tekrarlı.");
        return new(id, companyId, original, frozen.OrderBy(line => line.LineNo)
            .Select(line => line with { Sources = Array.AsReadOnly(line.Sources.ToArray()) }).ToArray(), Actor(preparedBy), now.ToUniversalTime());
    }

    /// <summary>Takes the calculator's result for every line. A draft may be priced again; an approved document never is.</summary>
    public void SetAmounts(long expectedVersion, IEnumerable<PurchaseSupplierReturnInvoiceLineAmounts> amounts)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.Draft);
        ArgumentNullException.ThrowIfNull(amounts);
        var frozen = amounts.ToArray();
        if (frozen.Any(item => item is null) || frozen.Length != Lines.Count
            || !frozen.Select(item => item.LineId).ToHashSet().SetEquals(Lines.Select(line => line.Id)))
            throw Mismatch("Her satırın tutarı bir kez verilmelidir.");
        foreach (var item in frozen)
        {
            if (!Enum.IsDefined(item.PriceBasis) || item.Amounts is null
                || (Original.OfficialRate is not null) != (item.FunctionalAmounts is not null))
                throw Mismatch("Satır tutarının dayanağı veya para birimi geçersiz.");
            item.Amounts.Validate(Original.MoneyScale);
            item.FunctionalAmounts?.Validate(Original.FunctionalScale);
            if (item.Amounts.Net <= 0 || item.FunctionalAmounts is { Net: <= 0 }) throw Mismatch("Satır tutarı sıfırdan büyük olmalıdır.");
        }

        var byLine = frozen.ToDictionary(item => item.LineId);
        LineAmounts = Array.AsReadOnly(Lines.Select(line => byLine[line.Id]).ToArray()); Review = null;
        Version = checked(Version + 1);
    }

    /// <summary>The calculation is not usable: the amounts are dropped and the reasons kept.</summary>
    public void HoldForReview(long expectedVersion, IReadOnlyCollection<PurchaseSupplierReturnInvoiceReviewItem> items)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.Draft);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0 || items.Any(item => item is null || string.IsNullOrWhiteSpace(item.Reason) || string.IsNullOrWhiteSpace(item.Component)
            || Lines.All(line => line.Id != item.LineId))) throw Mismatch("İnceleme nedeni bir iade satırına ait olmalıdır.");
        LineAmounts = null; Review = Array.AsReadOnly(items.ToArray()); Version = checked(Version + 1);
    }

    public void Approve(long expectedVersion, string approvedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.Draft);
        var actor = Actor(approvedBy);
        if (actor == PreparedBy) throw new PurchasingRuleException(MakerChecker, "Hazırlayan kendi iade faturasını onaylayamaz.");
        if (Review is not null) throw new PurchasingRuleException(ReviewRequired, "Hesap inceleme bekliyor; iade faturası onaylanamaz.");
        if (LineAmounts is null) throw new PurchasingRuleException(AmountsUnavailable, "İade faturasının tutarı hesaplanmadan onaylanamaz.");
        ApprovedBy = actor; ApprovedAtUtc = now.ToUniversalTime();
        Status = PurchaseSupplierReturnInvoiceStatus.Approved; Version = checked(Version + 1);
    }

    /// <summary>
    /// Freezes the document with its official identity, only when every official line equals the calculated one. The caller stages the
    /// one finalised event in the same transaction.
    /// </summary>
    public void Finalize(long expectedVersion, PurchaseSupplierReturnInvoiceOfficialIdentity official,
        IReadOnlyCollection<PurchaseSupplierReturnInvoiceOfficialLine> officialLines, string finalizedBy, DateTimeOffset now,
        IReadOnlyCollection<PurchaseSupplierReturnInvoiceInstallment>? installments = null)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.Approved);
        RequireOfficial(official, officialLines);
        var actor = Actor(finalizedBy);
        if (!Reconciles(officialLines))
            throw new PurchasingRuleException(OfficialMismatch, "Resmî iade faturasının satırları hesaplanan tutarlarla uyuşmuyor; fark gerekçesiyle incelemeye alınmalıdır.");
        InstallmentChoices = Array.AsReadOnly(new[] { Choice(installments, actor, now) });
        Official = official; FinalizedBy = actor; FinalizedAtUtc = now.ToUniversalTime();
        Status = PurchaseSupplierReturnInvoiceStatus.FinancePending; Version = checked(Version + 1); FinalizedVersion = Version;
    }

    /// <summary>Keeps a mismatching official document and its reason. The calculated amounts do not change and nothing is booked.</summary>
    public void RecordDifference(long expectedVersion, PurchaseSupplierReturnInvoiceOfficialIdentity official,
        IReadOnlyCollection<PurchaseSupplierReturnInvoiceOfficialLine> officialLines, string reason, string recordedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.Approved);
        RequireOfficial(official, officialLines);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaximumReasonLength)
            throw new ArgumentException("Fark gerekçesi zorunludur.", nameof(reason));
        if (Reconciles(officialLines) || Differences.Count >= MaximumDifferences) throw WrongState();
        Differences = Array.AsReadOnly(Differences.Append(new(official, Array.AsReadOnly(officialLines.ToArray()), reason.Trim(), Actor(recordedBy),
            now.ToUniversalTime())).ToArray());
        Version = checked(Version + 1);
    }

    private bool Reconciles(IReadOnlyCollection<PurchaseSupplierReturnInvoiceOfficialLine> officialLines) => Lines.Zip(LineAmounts!).All(pair =>
        officialLines.Single(line => line.LineId == pair.First.Id) is var official
        && official.Quantity == pair.First.Quantity && official.Amounts == pair.Second.Amounts);

    private void RequireOfficial(PurchaseSupplierReturnInvoiceOfficialIdentity official,
        IReadOnlyCollection<PurchaseSupplierReturnInvoiceOfficialLine> officialLines)
    {
        ArgumentNullException.ThrowIfNull(official);
        ArgumentNullException.ThrowIfNull(officialLines);
        if (string.IsNullOrWhiteSpace(official.DocumentNo) || official.DocumentNo.Length > 128 || official.DocumentNo != official.DocumentNo.Trim()
            || official.DocumentDate == default || official.Ettn == Guid.Empty)
            throw new ArgumentException("Resmî iade faturasının numarası ve tarihi zorunludur.", nameof(official));
        if (officialLines.Count != Lines.Count || officialLines.Any(line => line?.Amounts is null || line.Quantity <= 0m)
            || !officialLines.Select(line => line.LineId).ToHashSet().SetEquals(Lines.Select(line => line.Id)))
            throw new ArgumentException("Resmî faturanın her satırı bir kez girilmelidir.", nameof(officialLines));
        foreach (var line in officialLines) line.Amounts.Validate(Original.MoneyScale);
    }

    /// <summary>Finance proved that it did not take the current choice; the user may then choose again.</summary>
    public void RefuseInstallments(long expectedVersion, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.FinancePending);
        if (InstallmentChoices[^1].RefusalReason is not null) throw WrongState();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaximumReasonLength) throw new ArgumentException("Ret nedeni zorunludur.", nameof(reason));
        InstallmentChoices = Array.AsReadOnly(InstallmentChoices.SkipLast(1)
            .Append(InstallmentChoices[^1] with { RefusalReason = reason.Trim(), RefusedAtUtc = now.ToUniversalTime() }).ToArray());
        Version = checked(Version + 1);
    }

    public void ChooseInstallments(long expectedVersion, IReadOnlyCollection<PurchaseSupplierReturnInvoiceInstallment>? installments, string chosenBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.FinancePending);
        if (InstallmentChoices[^1].RefusalReason is null)
            throw new PurchasingRuleException(InstallmentsFixed, "Taksit seçimi belgeyle saklandı; Finans reddetmeden değiştirilemez.");
        InstallmentChoices = Array.AsReadOnly(InstallmentChoices.Append(Choice(installments, Actor(chosenBy), now)).ToArray());
        Version = checked(Version + 1);
    }

    /// <summary>The same installments and amounts as the current choice, in any order.</summary>
    public bool IsCurrentChoice(IReadOnlyCollection<PurchaseSupplierReturnInvoiceInstallment> installments) =>
        InstallmentChoices is [.., { Installments: { } current }] && current.Length == installments.Count && current.ToHashSet().SetEquals(installments);

    private PurchaseSupplierReturnInvoiceInstallmentChoice Choice(IReadOnlyCollection<PurchaseSupplierReturnInvoiceInstallment>? installments, string actor, DateTimeOffset now)
    {
        if (installments is not null && (installments.Count == 0 || installments.Any(item => item is null || item.OpenItemId == Guid.Empty || item.Amount <= 0m
            || decimal.Round(item.Amount, Original.MoneyScale) != item.Amount) || installments.Select(item => item.OpenItemId).Distinct().Count() != installments.Count))
            throw new ArgumentException("Taksit seçimi dolu, tekil ve para birimi ondalığında olmalıdır.", nameof(installments));
        return new(installments?.ToArray(), actor, now.ToUniversalTime());
    }

    /// <summary>Finance's answer to the frozen document; its acceptance identity is this document's own id.
    /// <paramref name="earlierChoice"/>: the acceptance carries this earlier choice; the later ones stay in the history unused.</summary>
    public void AcknowledgeFinance(long expectedVersion, Guid acceptanceId, DateTimeOffset now, int? earlierChoice = null)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseSupplierReturnInvoiceStatus.FinancePending);
        if (acceptanceId != Id) throw Mismatch("Finans kabul kimliği uyuşmuyor.");
        if (earlierChoice is { } index && (index < 0 || index >= InstallmentChoices.Count - 1)) throw Mismatch("Kabul edilen taksit seçimi belgede yok.");
        AcceptedInstallmentChoice = earlierChoice;
        FinanceAcceptedAtUtc = now.ToUniversalTime();
        var accepted = earlierChoice ?? InstallmentChoices.Count - 1;
        InstallmentChoices = Array.AsReadOnly(InstallmentChoices.Select((choice, position) => position == accepted && choice.RefusalReason is not null
            ? choice with { RefusalOverriddenAtUtc = FinanceAcceptedAtUtc } : choice).ToArray());
        Status = PurchaseSupplierReturnInvoiceStatus.FinanceAccepted; Version = checked(Version + 1);
    }

    /// <summary>Only before finalisation. The goods have left; cancelling releases the shares for another document, nothing else.</summary>
    public void Cancel(long expectedVersion, string cancelledBy, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        if (Status is not (PurchaseSupplierReturnInvoiceStatus.Draft or PurchaseSupplierReturnInvoiceStatus.Approved)) throw WrongState();
        var actor = Actor(cancelledBy);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaximumReasonLength)
            throw new ArgumentException("İptal gerekçesi zorunludur.", nameof(reason));
        CancelledBy = actor; CancelledAtUtc = now.ToUniversalTime(); CancellationReason = reason.Trim();
        Status = PurchaseSupplierReturnInvoiceStatus.Cancelled; Version = checked(Version + 1);
    }

    public PurchaseSupplierReturnInvoiceSnapshot Capture() => new(1, Id, CompanyId, Original, Lines.ToArray(), PreparedBy, PreparedAtUtc,
        Version, Status, LineAmounts?.ToArray(), ApprovedBy, ApprovedAtUtc, Official, FinalizedBy, FinalizedAtUtc, FinalizedVersion,
        FinanceAcceptedAtUtc, CancelledBy, CancelledAtUtc, CancellationReason, Review?.ToArray(), Differences.Count == 0 ? null : Differences.ToArray(),
        InstallmentChoices is [] or [{ Installments: null, RefusalReason: null }] ? null : InstallmentChoices.ToArray(),
        AcceptedInstallmentChoice);

    /// <summary>Replays the stored facts through the same rules; a history that breaks them never becomes a usable document.</summary>
    public static PurchaseSupplierReturnInvoice Restore(PurchaseSupplierReturnInvoiceSnapshot stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (stored.SchemaVersion != 1 || !Enum.IsDefined(stored.Status) || stored.Lines is null) throw Corrupt();
        var invoice = Create(stored.Id, stored.CompanyId, stored.Original, stored.Lines, stored.PreparedBy, stored.PreparedAtUtc);
        // A draft may have been priced more than once: the replay continues from the last pricing.
        if (stored.LineAmounts is not null && stored.Review is not null) throw Corrupt();
        if (stored.LineAmounts is not null || stored.Review is not null)
        {
            if (stored.LineAmounts is { } amounts) invoice.SetAmounts(1, amounts); else invoice.HoldForReview(1, stored.Review!);
            var later = (stored.ApprovedBy is null ? 0 : 1) + (stored.Official is null ? 0 : 1) + (stored.Differences?.Length ?? 0)
                + (stored.FinanceAcceptedAtUtc is null ? 0 : 1) + (stored.CancelledBy is null ? 0 : 1)
                + (stored.InstallmentChoices is { Length: > 0 } made ? made.Length - 1 + made.Count(item => item.RefusalReason is not null) : 0);
            if (stored.Version - later < invoice.Version) throw Corrupt();
            invoice.Version = stored.Version - later;
        }

        if (stored.ApprovedBy is { } approver)
            invoice.Approve(invoice.Version, approver, stored.ApprovedAtUtc ?? throw Corrupt());
        foreach (var item in stored.Differences ?? [])
            invoice.RecordDifference(invoice.Version, item.Official, item.Lines, item.Reason, item.RecordedBy, item.RecordedAtUtc);
        if (stored.Official is { } official) // Finalisation proved the official lines equal to the calculated ones.
            invoice.Finalize(invoice.Version, official, invoice.Lines.Zip(invoice.LineAmounts ?? throw Corrupt(),
                (line, money) => new PurchaseSupplierReturnInvoiceOfficialLine(line.Id, line.Quantity, money.Amounts)).ToArray(), stored.FinalizedBy ?? throw Corrupt(), stored.FinalizedAtUtc ?? throw Corrupt(),
                stored.InstallmentChoices?.FirstOrDefault()?.Installments);
        foreach (var (item, index) in (stored.InstallmentChoices ?? []).Select((item, index) => (item, index)))
        {
            if (index > 0) invoice.ChooseInstallments(invoice.Version, item.Installments, item.ChosenBy, item.ChosenAtUtc);
            if (item.RefusalReason is { } refusal) invoice.RefuseInstallments(invoice.Version, refusal, item.RefusedAtUtc ?? throw Corrupt());
        }

        if (stored.AcceptedInstallmentChoice is { } accepted && (accepted < 0 || accepted >= invoice.InstallmentChoices.Count - 1)) throw Corrupt();
        if (stored.FinanceAcceptedAtUtc is { } acceptedAt) invoice.AcknowledgeFinance(invoice.Version, invoice.Id, acceptedAt, stored.AcceptedInstallmentChoice);
        if (stored.CancelledBy is { } canceller)
            invoice.Cancel(invoice.Version, canceller, stored.CancellationReason ?? throw Corrupt(), stored.CancelledAtUtc ?? throw Corrupt());
        if (invoice.Version != stored.Version || invoice.Status != stored.Status || invoice.FinalizedVersion != stored.FinalizedVersion
            || invoice.ApprovedAtUtc != stored.ApprovedAtUtc || invoice.FinalizedBy != stored.FinalizedBy
            || invoice.FinalizedAtUtc != stored.FinalizedAtUtc || invoice.CancelledAtUtc != stored.CancelledAtUtc
            || invoice.CancellationReason != stored.CancellationReason
            || invoice.AcceptedInstallmentChoice != stored.AcceptedInstallmentChoice) throw Corrupt();
        return invoice;
    }

    private static PurchaseInvoiceAmounts Sum(IEnumerable<PurchaseInvoiceAmounts> values) => values.Aggregate(new PurchaseInvoiceAmounts(0m, 0m, 0m),
        (total, item) => new(checked(total.Net + item.Net), checked(total.Vat + item.Vat), checked(total.Withholding + item.Withholding)));

    /// <summary>Null, or a trimmed text of the usual reason length.</summary>
    public static bool ValidQuantityReason(string? value) => value is null || (value.Length is > 0 and <= MaximumReasonLength && value == value.Trim());

    private static bool Stored(decimal value) => value > 0 && value <= PurchaseIncomingInvoice.MaximumStoredQuantity
        && decimal.Round(value, PurchaseIncomingInvoice.MaximumStoredScale) == value;

    private void RequireVersion(long value)
    {
        if (value < 1) throw new ArgumentOutOfRangeException(nameof(value));
        if (value != Version) throw new PurchasingVersionConflictException(value, Version);
    }

    private void RequireStatus(PurchaseSupplierReturnInvoiceStatus value)
    {
        if (Status != value) throw WrongState();
    }

    private static string Actor(string value) => string.IsNullOrWhiteSpace(value) || value.Trim().Length > 128
        ? throw new ArgumentException("İşlemi yapan kişi zorunludur.") : value.Trim();
    private static PurchasingRuleException Mismatch(string message) => new(SourceMismatch, message);
    private static PurchasingRuleException WrongState() => new(StateConflict, "İade faturası bu işleme uygun durumda değil.");
    private static InvalidOperationException Corrupt() => new("İade faturası geçmişi ve sürümü uyuşmuyor.");
}

/// <summary>Versioned persistence shape of <see cref="PurchaseSupplierReturnInvoice"/>.</summary>
public sealed record PurchaseSupplierReturnInvoiceSnapshot(int SchemaVersion, Guid Id, Guid CompanyId,
    PurchaseSupplierReturnInvoiceOriginal Original, PurchaseSupplierReturnInvoiceLine[] Lines, string PreparedBy, DateTimeOffset PreparedAtUtc,
    long Version, PurchaseSupplierReturnInvoiceStatus Status, PurchaseSupplierReturnInvoiceLineAmounts[]? LineAmounts, string? ApprovedBy,
    DateTimeOffset? ApprovedAtUtc, PurchaseSupplierReturnInvoiceOfficialIdentity? Official, string? FinalizedBy, DateTimeOffset? FinalizedAtUtc,
    long? FinalizedVersion, DateTimeOffset? FinanceAcceptedAtUtc, string? CancelledBy, DateTimeOffset? CancelledAtUtc, string? CancellationReason,
    PurchaseSupplierReturnInvoiceReviewItem[]? Review = null, PurchaseSupplierReturnInvoiceDifference[]? Differences = null,
    PurchaseSupplierReturnInvoiceInstallmentChoice[]? InstallmentChoices = null,
    int? AcceptedInstallmentChoice = null);

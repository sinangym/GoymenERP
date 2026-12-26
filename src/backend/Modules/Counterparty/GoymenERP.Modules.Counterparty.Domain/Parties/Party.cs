namespace GoymenERP.Modules.Counterparty.Domain.Parties;

public sealed class Party
{
    /// <summary>Upper bound of the official legal name (resmi unvan), as the persisted column.</summary>
    public const int LegalNameMaximumLength = 250;

    /// <summary>Upper bound of the optional trade name (ticari ad), as the persisted column.</summary>
    public const int TradeNameMaximumLength = 200;

    /// <summary>KIM-D62: upper bound of the optional tax office (vergi dairesi), as the persisted column.</summary>
    public const int TaxOfficeMaximumLength = 100;

    /// <summary>KIM-D65: upper bound of a foreign Cari's own tax or company number, as the persisted column.</summary>
    public const int ForeignTaxNumberMaximumLength = 50;

    /// <summary>
    /// KIM-D65/KIM-D77: numbers that stand in for a foreign or unregistered buyer on a document. They are never a Cari's tax
    /// number nor its foreign tax number; a foreign Cari whose number is unknown carries its country alone.
    /// </summary>
    public static IReadOnlyList<string> TaxIdentityPlaceholders { get; } = ["1111111111", "2222222222", "11111111111"];

    private Party()
    {
    }

    public Party(
        Guid id,
        PartyCode partyCode,
        PartyKind kind,
        string legalName,
        string? tradeName = null,
        string? taxOffice = null,
        string? foreignTaxCountryCode = null,
        string? foreignTaxNumber = null)
    {
        Id = RequireId(id, nameof(id));
        Code = PartyCode.Parse(partyCode.Value);
        Kind = RequireKnownKind(kind);
        LegalName = RequireText(legalName, nameof(legalName), LegalNameMaximumLength);
        TradeName = NormalizeOptionalText(tradeName, nameof(tradeName), TradeNameMaximumLength);
        TaxOffice = NormalizeTaxOffice(taxOffice);
        (ForeignTaxCountryCode, ForeignTaxNumber) = NormalizeForeignTaxIdentity(foreignTaxCountryCode, foreignTaxNumber);
        var now = DateTimeOffset.UtcNow;
        CreatedAtUtc = now;
        UpdatedAtUtc = now;
    }

    public Guid Id { get; private set; }

    public PartyCode Code { get; private set; }

    public PartyKind Kind { get; private set; }

    public string LegalName { get; private set; } = string.Empty;

    public string? TradeName { get; private set; }

    /// <summary>
    /// AT-009: the party's VKN or TCKN (canonical digits, checksum-valid), or null while none has been entered. One number
    /// per party: the party is the legal counterparty shared by every Göymen company (DEC-CAR-001).
    /// </summary>
    public string? TaxIdentityNumber { get; private set; }

    /// <summary>
    /// KIM-D62: the tax office (vergi dairesi) of the party's VKN/TCKN, or null. Not in CARI-DEC-004's critical list, so it
    /// is not a maker-checker field; group-wide like the number itself.
    /// </summary>
    public string? TaxOffice { get; private set; }

    /// <summary>
    /// KIM-D65: a foreign Cari's country (ISO 3166-1 alpha-2, never TR) and that country's tax or company number, or both
    /// null. A placeholder number never goes into <see cref="TaxIdentityNumber"/>; document placeholders are produced at
    /// document time only.
    /// </summary>
    public string? ForeignTaxCountryCode { get; private set; }

    /// <summary>KIM-D65: see <see cref="ForeignTaxCountryCode"/>.</summary>
    public string? ForeignTaxNumber { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// KIM-D63 / YOL-D178: a draft cari (opened with missing information, e.g. by a purchaser) may be used on an order but
    /// not on an official document or a payment until it is complete and activated. Stored caris before 52799 are not drafts.
    /// </summary>
    public bool IsDraft { get; private set; }

    /// <summary>Creates the party as a draft (KIM-D63). Only a new party may start as a draft.</summary>
    internal void MarkAsNewDraft()
    {
        if (Version != 1 || IsDraft) throw new InvalidOperationException("Yalnız yeni bir cari taslak olarak açılabilir.");
        IsDraft = true;
    }

    /// <summary>KIM-D63: the draft becomes a regular cari. False when it is not a draft (no change, no version).</summary>
    internal bool ActivateDraft(DateTimeOffset utcNow)
    {
        if (!IsDraft) return false;
        if (MergedIntoPartyId is not null) throw new InvalidOperationException("Birleştirilmiş cari aktive edilemez.");
        IsDraft = false;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// F-027 / EK-18 #76: the surviving party this duplicate was merged into, or null while it was never merged. Set once
    /// and never cleared: there is no unmerge (#77); a wrong merge is corrected by opening a new card and reversing the
    /// moved links with a reason chain, never by editing or deleting this value.
    /// </summary>
    public Guid? MergedIntoPartyId { get; private set; }

    /// <summary>
    /// YOL-D31 (WP14): the Göymen group company this party IS, when someone linked it on the card; null otherwise. A party is a
    /// group company only through this link — never by a tax-number match. Group-wide like the party itself.
    /// </summary>
    public Guid? GroupCompanyId { get; private set; }

    public long Version { get; private set; } = 1;

    public byte[] RowVersion { get; private set; } = [];

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>
    /// AT-009 first entry: allowed only while the party has no number. Replacing an existing number is never done here:
    /// it is a change request a second person approves (<see cref="ApplyApprovedTaxIdentityChange"/>). KIM-D79: a party
    /// carrying a foreign tax identity gets no VKN/TCKN here; one Cari carries one kind of tax identity.
    /// </summary>
    internal void EnterTaxIdentityNumber(TaxIdentityNumber number, DateTimeOffset utcNow)
    {
        RequireParsed(number);
        if (TaxIdentityNumber is not null)
        {
            throw new InvalidOperationException(
                "Kayıtlı vergi/kimlik numarası doğrudan değiştirilemez; değişiklik ikinci kişi onayı gerektirir.");
        }

        RequireNoForeignTaxIdentity();

        TaxIdentityNumber = number.Value;
        Touch(utcNow);
    }

    /// <summary>
    /// AT-009 approved change: the approved request's proposal replaces the number that was current when the request was
    /// made. A party whose number moved since then is not changed (the request is stale).
    /// </summary>
    internal void ApplyApprovedTaxIdentityChange(
        string? expectedCurrentNumber,
        TaxIdentityNumber proposed,
        DateTimeOffset utcNow)
    {
        RequireParsed(proposed);
        RequireNoForeignTaxIdentity();
        if (!string.Equals(TaxIdentityNumber, expectedCurrentNumber, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Vergi/kimlik numarası talepten sonra değişmiş; talep güncel değil.");
        }

        if (string.Equals(TaxIdentityNumber, proposed.Value, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Önerilen vergi/kimlik numarası mevcut numarayla aynı.");
        }

        TaxIdentityNumber = proposed.Value;
        Touch(utcNow);
    }

    /// <summary>
    /// F-027 / C-02 trade name edit: the optional trade name (ticari ad) is a basic card field, changed directly with the
    /// basic-update permission and audited (ALS-D97). Blank clears it. Returns false and leaves the version untouched when
    /// the normalized value is the one already stored, so a repeated save is not a business change. The legal name is
    /// never changed here (ALS-D111/D113 give it its own maker-checker path).
    /// </summary>
    internal bool ChangeTradeName(string? tradeName, DateTimeOffset utcNow)
    {
        var normalized = NormalizeOptionalText(tradeName, nameof(tradeName), TradeNameMaximumLength);
        if (string.Equals(TradeName, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        TradeName = normalized;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// YOL-D31 (WP14): link the party to a group company, or clear the link with null. Returns false and leaves the version
    /// untouched when the value is the stored one, so a repeated save is not a business change.
    /// </summary>
    internal bool ChangeGroupCompany(Guid? groupCompanyId, DateTimeOffset utcNow)
    {
        if (groupCompanyId == Guid.Empty)
        {
            throw new ArgumentException("Grup şirketi kimliği boş olamaz.", nameof(groupCompanyId));
        }

        if (GroupCompanyId == groupCompanyId)
        {
            return false;
        }

        GroupCompanyId = groupCompanyId;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// KIM-D62 (P2-c): an opening batch linking this party to another company fills a blank tax office from its file; a
    /// stored tax office is never replaced here (a difference is the batch's warning). Returns false and leaves the version
    /// untouched when nothing is filled.
    /// </summary>
    internal bool FillBlankTaxOffice(string? taxOffice, DateTimeOffset utcNow)
    {
        var normalized = NormalizeTaxOffice(taxOffice);
        if (normalized is null || TaxOffice is not null)
        {
            return false;
        }

        TaxOffice = normalized;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// KIM-D62: the tax office edit (set, change or clear). A tax office belongs to a VKN/TCKN, so a non-null value needs
    /// the party's number. Returns false and leaves the version untouched when the value is the stored one.
    /// </summary>
    internal bool ChangeTaxOffice(string? taxOffice, DateTimeOffset utcNow)
    {
        var normalized = NormalizeTaxOffice(taxOffice);
        if (normalized is not null && TaxIdentityNumber is null)
        {
            throw new InvalidOperationException("Vergi dairesi yalnız vergi/kimlik numarası olan cariye yazılır.");
        }

        if (string.Equals(TaxOffice, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        TaxOffice = normalized;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// KIM-D73 first entry, with KIM-D77: a foreign Cari's country (required) and, when known, its tax number. Allowed while
    /// the party carries no foreign number and either no country or the same country: the country alone, or the number
    /// added to the country already stored, is a first entry (nothing stored is replaced). Replacing a stored country or
    /// number is never done here: it needs a second person's approval (<see cref="CanEnterForeignTaxIdentity"/> is the
    /// test). KIM-D79: a party with a VKN/TCKN gets no foreign identity. Returns false and leaves the version untouched
    /// when nothing new is entered. Values are normalized as
    /// <see cref="NormalizeForeignTaxIdentity(string?, string?)"/> stores them.
    /// </summary>
    internal bool EnterForeignTaxIdentity(string? countryCode, string? number, DateTimeOffset utcNow)
    {
        var (country, value) = NormalizeForeignTaxIdentity(countryCode, number);
        if (country is null)
        {
            throw new ArgumentException("Yurt dışı vergi kimliğinde ülke zorunludur.", nameof(countryCode));
        }

        if (TaxIdentityNumber is not null)
        {
            throw new InvalidOperationException(
                "VKN/TCKN'si olan cariye yurt dışı vergi kimliği girilemez; bir cari tek tür vergi kimliği taşır.");
        }

        if (!CanEnterForeignTaxIdentity(country))
        {
            throw new InvalidOperationException(
                "Kayıtlı yurt dışı vergi kimliği doğrudan değiştirilemez; değişiklik ikinci kişi onayı gerektirir.");
        }

        if (ForeignTaxCountryCode is not null && value is null)
        {
            return false;
        }

        ForeignTaxCountryCode = country;
        ForeignTaxNumber = value;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// KIM-D73/KIM-D77: whether a first entry for <paramref name="countryCode"/> (already normalized) replaces nothing
    /// stored: no foreign number yet, and no country or the same one.
    /// </summary>
    internal bool CanEnterForeignTaxIdentity(string countryCode) =>
        ForeignTaxNumber is null
        && (ForeignTaxCountryCode is null || string.Equals(ForeignTaxCountryCode, countryCode, StringComparison.Ordinal));

    /// <summary>
    /// KIM-D80 approved change or removal: the approved request's proposal (a country with an optional number, or neither
    /// for a removal) replaces the foreign identity that was current when the request was made. A party whose foreign
    /// identity moved since then is not changed (the request is stale). KIM-D79: a party with a VKN/TCKN carries no foreign
    /// identity, so it has none to change.
    /// </summary>
    internal void ApplyApprovedForeignTaxIdentityChange(
        string expectedCurrentCountryCode,
        string? expectedCurrentNumber,
        string? proposedCountryCode,
        string? proposedNumber,
        DateTimeOffset utcNow)
    {
        var (country, value) = NormalizeForeignTaxIdentity(proposedCountryCode, proposedNumber);
        if (TaxIdentityNumber is not null)
        {
            throw new InvalidOperationException(
                "VKN/TCKN'si olan caride yurt dışı vergi kimliği yoktur; bir cari tek tür vergi kimliği taşır.");
        }

        if (!string.Equals(ForeignTaxCountryCode, expectedCurrentCountryCode, StringComparison.Ordinal)
            || !string.Equals(ForeignTaxNumber, expectedCurrentNumber, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Yurt dışı vergi kimliği talepten sonra değişmiş; talep güncel değil.");
        }

        if (string.Equals(ForeignTaxCountryCode, country, StringComparison.Ordinal)
            && string.Equals(ForeignTaxNumber, value, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Önerilen yurt dışı vergi kimliği kayıtlı kimlikle aynı.");
        }

        ForeignTaxCountryCode = country;
        ForeignTaxNumber = value;
        Touch(utcNow);
    }

    private void RequireNoForeignTaxIdentity()
    {
        if (ForeignTaxCountryCode is not null)
        {
            throw new InvalidOperationException(
                "Yurt dışı vergi kimliği olan cariye VKN/TCKN girilemez; bir cari tek tür vergi kimliği taşır.");
        }
    }

    /// <summary>The tax office as stored (trimmed, blank as null, at most <see cref="TaxOfficeMaximumLength"/>, no control).</summary>
    public static string? NormalizeTaxOffice(string? taxOffice)
    {
        var normalized = NormalizeOptionalText(taxOffice, nameof(taxOffice), TaxOfficeMaximumLength);
        return normalized is not null && normalized.Any(char.IsControl)
            ? throw new ArgumentException("Vergi dairesi kontrol karakteri içeremez.", nameof(taxOffice))
            : normalized;
    }

    /// <summary>
    /// KIM-D65 with KIM-D77: both null, or a two-letter upper-case country other than TR with an optional number of at most
    /// <see cref="ForeignTaxNumberMaximumLength"/> characters (trimmed, blank as null, no control characters). A number
    /// without a country is refused, and so is a placeholder (<see cref="TaxIdentityPlaceholders"/>): an unknown number
    /// stays empty.
    /// </summary>
    public static (string? CountryCode, string? Number) NormalizeForeignTaxIdentity(string? countryCode, string? number) =>
        NormalizeForeignTaxIdentity(countryCode, number, refusePlaceholder: true);

    /// <summary>
    /// KIM-D80: the foreign identity a party has STORED, as a change request records it (the same rules as
    /// <see cref="NormalizeForeignTaxIdentity(string?, string?)"/> and the database check, except that a placeholder
    /// saved before KIM-D77 is taken as it is). Such a number is what the approved change or removal replaces; refusing
    /// it here would leave that party with no way out (its first entry is not direct either).
    /// </summary>
    internal static (string? CountryCode, string? Number) NormalizeStoredForeignTaxIdentity(
        string? countryCode, string? number) =>
        NormalizeForeignTaxIdentity(countryCode, number, refusePlaceholder: false);

    private static (string? CountryCode, string? Number) NormalizeForeignTaxIdentity(
        string? countryCode, string? number, bool refusePlaceholder)
    {
        var country = NormalizeOptionalText(countryCode, nameof(countryCode), 2)?.ToUpperInvariant();
        var value = NormalizeOptionalText(number, nameof(number), ForeignTaxNumberMaximumLength);
        if (country is null && value is null)
        {
            return (null, null);
        }

        if (country is null)
        {
            throw new ArgumentException("Yurt dışı vergi numarası ülkeyle birlikte girilir.", nameof(countryCode));
        }

        if (country.Length != 2 || country.Any(character => character is < 'A' or > 'Z') || country == "TR")
        {
            throw new ArgumentOutOfRangeException(nameof(countryCode), "Ülke kodu TR dışında iki Latin harfi olmalıdır.");
        }

        if (value is null)
        {
            return (country, null);
        }

        if (value.Any(char.IsControl))
        {
            throw new ArgumentException("Yabancı vergi numarası kontrol karakteri içeremez.", nameof(number));
        }

        return refusePlaceholder && TaxIdentityPlaceholders.Contains(value, StringComparer.Ordinal)
            ? throw new ArgumentException(
                "Yer tutucu numara yurt dışı vergi numarası olarak yazılamaz; numara bilinmiyorsa boş bırakılır.",
                nameof(number))
            : (country, value);
    }

    /// <summary>The trade name as <see cref="ChangeTradeName"/> would store it (trimmed, blank as null, bounded).</summary>
    public static string? NormalizeTradeName(string? tradeName) =>
        NormalizeOptionalText(tradeName, nameof(tradeName), TradeNameMaximumLength);

    /// <summary>
    /// The official legal name (resmi/hukuki unvan) write. It stays required (trimmed, at most
    /// <see cref="LegalNameMaximumLength"/>); blank is refused, never stored. Returns false and leaves the version untouched
    /// when the normalized value is the one already stored, so a repeated save is not a business change. ALS-D111/D113
    /// (replacing the one-step ALS-D110 path): the only command that reaches it is the approval of a
    /// <see cref="PartyLegalNameChangeRequest"/> by a person other than its proposer
    /// (<see cref="ApplyApprovedLegalNameChange"/>); the name does not move before that approval.
    /// </summary>
    internal bool ChangeLegalName(string legalName, DateTimeOffset utcNow)
    {
        var normalized = NormalizeLegalName(legalName);
        if (string.Equals(LegalName, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        LegalName = normalized;
        Touch(utcNow);
        return true;
    }

    /// <summary>
    /// ALS-D111/D113 approved change: the approved request's proposal replaces the legal name that was current when the
    /// request was made. A party whose legal name moved since then is not changed (the request is stale), and a proposal
    /// equal to the stored name is never an approval.
    /// </summary>
    internal void ApplyApprovedLegalNameChange(string expectedCurrentLegalName, string proposedLegalName, DateTimeOffset utcNow)
    {
        if (!string.Equals(LegalName, expectedCurrentLegalName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resmi unvan talepten sonra değişmiş; talep güncel değil.");
        }

        if (!ChangeLegalName(proposedLegalName, utcNow))
        {
            throw new InvalidOperationException("Önerilen resmi unvan mevcut unvanla aynı.");
        }
    }

    /// <summary>
    /// The legal name as <see cref="ChangeLegalName"/> would store it (trimmed, bounded). Blank throws
    /// <see cref="ArgumentException"/>; too long throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public static string NormalizeLegalName(string? legalName) =>
        RequireText(legalName!, nameof(legalName), LegalNameMaximumLength);

    /// <summary>
    /// F-027 / EK-18 #76: this duplicate is merged into <paramref name="survivor"/>. The duplicate becomes passive at
    /// group level and points at the survivor for good (no unmerge, #77). A party is never merged into itself, a party
    /// already merged is never merged again, and a party already merged away is never a survivor. Nothing else changes
    /// here: the duplicate keeps its code, names and tax identity as history.
    /// </summary>
    internal void MergeInto(Party survivor, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(survivor);
        if (survivor.Id == Id)
        {
            throw new InvalidOperationException("Cari kendisiyle birleştirilemez.");
        }

        if (MergedIntoPartyId is not null)
        {
            throw new InvalidOperationException("Bu cari daha önce başka bir cariyle birleştirilmiş.");
        }

        if (survivor.MergedIntoPartyId is not null)
        {
            throw new InvalidOperationException("Başka bir cariyle birleştirilmiş cari birleştirme hedefi olamaz.");
        }

        MergedIntoPartyId = survivor.Id;
        IsActive = false;
        Touch(utcNow);
    }

    internal void Touch(DateTimeOffset utcNow)
    {
        UpdatedAtUtc = utcNow;
        Version++;
    }

    private static void RequireParsed(TaxIdentityNumber number)
    {
        if (string.IsNullOrEmpty(number.Value))
        {
            throw new ArgumentException("Vergi/kimlik numarası doğrulanmadan kaydedilemez.", nameof(number));
        }
    }

    private static PartyKind RequireKnownKind(PartyKind kind)
    {
        return Enum.IsDefined(kind)
            ? kind
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, "Geçersiz taraf türü.");
    }

    private static Guid RequireId(Guid value, string parameterName)
    {
        return value == Guid.Empty
            ? throw new ArgumentException("Kimlik boş olamaz.", parameterName)
            : value;
    }

    private static string RequireText(string value, string parameterName, int maximumLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("Değer boş olamaz.", parameterName);
        }

        if (normalized.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"Değer {maximumLength} karakterden uzun olamaz.");
        }

        return normalized;
    }

    private static string? NormalizeOptionalText(
        string? value,
        string parameterName,
        int maximumLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"Değer {maximumLength} karakterden uzun olamaz.");
        }

        return normalized;
    }
}

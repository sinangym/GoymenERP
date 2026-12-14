using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GoymenERP.BuildingBlocks.Ai;

/// <summary>
/// AI-D78 (SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP, S1/S10/S11/S12): the content types that may leave for an external
/// model once personal data is masked. Each one has an administrator switch in Settings; the switches come OPEN on
/// 1 January (S10) and an administrator can close any of them. A closed type never leaves: in free text its values are
/// masked like personal data, as a structured field it is dropped.
/// </summary>
public enum AiEgressContentTypeV1
{
    Amount = 1,
    Quantity = 2,
    Product = 3,
    Unit = 4,
    Date = 5,
    Ratio = 6,
    Margin = 7,
    ContractPrice = 8,
    Balance = 9,
    FreeText = 10,
    Image = 11,
}

/// <summary>
/// The administrator switches in force (AI-D4 switches kept by AI-D78/S10). Only the CLOSED set is stored, so a type added
/// later starts open exactly like the decision says; the master on/off is <see cref="AiExternalEgressPolicyV1.ExternalEnabled"/>.
/// </summary>
public sealed record AiEgressContentSwitchesV1
{
    public IReadOnlySet<AiEgressContentTypeV1> Closed { get; }

    public string PolicyReference { get; }

    public AiEgressContentSwitchesV1(IEnumerable<AiEgressContentTypeV1> closed, string policyReference)
    {
        ArgumentNullException.ThrowIfNull(closed);
        ArgumentException.ThrowIfNullOrWhiteSpace(policyReference);
        var copy = closed.ToHashSet();
        if (copy.Any(type => !Enum.IsDefined(type))) throw new ArgumentException("Invalid content type.");
        Closed = new System.Collections.ObjectModel.ReadOnlySet<AiEgressContentTypeV1>(copy);
        PolicyReference = policyReference;
    }

    /// <summary>S10: every type open (the 1 January default). The master switch still decides whether anything leaves.</summary>
    public static AiEgressContentSwitchesV1 AllOpen(string policyReference) => new([], policyReference);

    public bool IsOpen(AiEgressContentTypeV1 type) => Enum.IsDefined(type) && !Closed.Contains(type);
}

/// <summary>The personal-data kinds AI-D78 masks inside the company. A kind only; the value is never reported.</summary>
public enum AiPersonalDataKindV1
{
    PersonName = 1,
    Phone = 2,
    Email = 3,
    NationalId = 4,
    Iban = 5,
    Address = 6,
    SoleProprietorTitle = 7,
    PersonalTaxId = 8,
    /// <summary>A long number the masker cannot tell apart from a phone, identity or account number (fail-closed).</summary>
    UnclassifiedNumber = 9,
    /// <summary>A counterparty title (legal person included) coded as <c>CARI-n</c>. Not personal data, but never leaves raw.</summary>
    CounterpartyTitle = 10,
    /// <summary>A value of a content type the administrator closed (S10), masked in free text.</summary>
    ClosedContentValue = 11,
}

/// <summary>
/// One counterparty the company knows (customer or supplier): its title, whether it is a sole proprietorship (the title
/// carries a person name, S1) and, for a person, the tax number. Read inside the company from the Counterparty owner;
/// the entry never leaves and is never written to a log, audit row or learning set.
/// </summary>
public sealed record AiCounterpartyDictionaryEntryV1(Guid PartyId, string Title, bool SoleProprietor, string? PersonalTaxId)
{
    public override string ToString() => $"{nameof(AiCounterpartyDictionaryEntryV1)} {{ PartyId = {PartyId}, Title = <redacted> }}";
}

/// <summary>
/// The company's own lookup lists for one request (AI-D78 implementation note: "kişi adı sözlüğü (cari yetkilileri,
/// kullanıcılar, personel)"). Supplied by the host from owner read ports, company-scoped, held in memory only.
/// </summary>
public sealed class AiPersonalDataDictionaryV1
{
    private readonly string[] personNames;
    private readonly AiCounterpartyDictionaryEntryV1[] counterparties;

    public AiPersonalDataDictionaryV1(IEnumerable<string> personNames, IEnumerable<AiCounterpartyDictionaryEntryV1> counterparties)
    {
        ArgumentNullException.ThrowIfNull(personNames);
        ArgumentNullException.ThrowIfNull(counterparties);
        this.personNames = [.. personNames.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim())
            .Where(name => name.Length >= AiTurkishTextV1.MinimumDictionaryTermLength).Distinct(StringComparer.Ordinal)];
        this.counterparties = [.. counterparties.Where(entry => entry is not null && entry.PartyId != Guid.Empty
            && !string.IsNullOrWhiteSpace(entry.Title))];
    }

    public static AiPersonalDataDictionaryV1 Empty { get; } = new([], []);

    public IReadOnlyList<string> PersonNames => personNames;

    public IReadOnlyList<AiCounterpartyDictionaryEntryV1> Counterparties => counterparties;

    public override string ToString() => $"{nameof(AiPersonalDataDictionaryV1)} {{ Names = {personNames.Length}, Counterparties = {counterparties.Length} }}";
}

/// <summary>
/// AI-D78 masking for one outbound request. Everything that may identify a person — names (dictionary and name shapes),
/// phone, e-mail, national id, IBAN, address lines, sole-proprietor titles and a person's tax number — is replaced by a
/// token before anything is built; every counterparty title becomes <c>CARI-n</c>. Amounts, quantities, products, units,
/// dates and ratios stay as they are unless the administrator closed that type (S10, S12). The token map lives only in
/// this object: it is never serialized, logged, audited or written to the learning set, and it is cleared on dispose.
/// Restoring (model output back to raw values) happens only on the server.
/// </summary>
public sealed partial class AiPersonalDataMaskingSessionV1 : IDisposable
{
    public const string CounterpartyCodePrefix = "CARI-";

    private readonly AiPersonalDataDictionaryV1 dictionary;
    private readonly AiEgressContentSwitchesV1 switches;
    private readonly Dictionary<(AiPersonalDataKindV1 Kind, string Folded), string> tokensByValue = new();
    private readonly Dictionary<string, string> valuesByToken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> partiesByCode = new(StringComparer.Ordinal);
    private readonly Dictionary<AiPersonalDataKindV1, int> counters = new();
    private readonly List<string> rawValues = [];
    private bool disposed;

    public AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1 dictionary, AiEgressContentSwitchesV1 switches)
    {
        this.dictionary = dictionary ?? throw new ArgumentNullException(nameof(dictionary));
        this.switches = switches ?? throw new ArgumentNullException(nameof(switches));
    }

    public AiEgressContentSwitchesV1 Switches => switches;

    /// <summary>How many values this session masked, per kind (counts only, for the security-event record).</summary>
    public IReadOnlyDictionary<AiPersonalDataKindV1, int> MaskedCounts
    {
        get { ObjectDisposedException.ThrowIf(disposed, this); return new Dictionary<AiPersonalDataKindV1, int>(counters); }
    }

    /// <summary>
    /// Masks one piece of free text. Returns <c>null</c> when the text may not leave at all: the administrator closed
    /// free text, or after masking the residual check still sees something personal (fail-closed, AI-D78).
    /// </summary>
    public string? MaskFreeText(string text)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(text);
        if (!switches.IsOpen(AiEgressContentTypeV1.FreeText)) return null;
        var masked = Mask(text);
        return Inspect(masked).IsClean ? masked : null;
    }

    /// <summary>
    /// Masks a value that is not free text but must still pass the same masker (a document line, an identifier, a
    /// title). Same fail-closed answer as <see cref="MaskFreeText"/>, without the free-text switch.
    /// </summary>
    public string? MaskValue(string value)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(value);
        var masked = Mask(value);
        return Inspect(masked).IsClean ? masked : null;
    }

    /// <summary>Codes one known counterparty without free text (for example a matched party on a draft).</summary>
    public string CodeCounterparty(AiCounterpartyDictionaryEntryV1 entry)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(entry);
        return Token(AiPersonalDataKindV1.CounterpartyTitle, entry.Title, entry.PartyId);
    }

    /// <summary>
    /// The last check before bytes leave: true only when the text holds no personal-data shape, no raw value this
    /// session masked and no dictionary term. Used again by the transport gate on the decoded request body.
    /// </summary>
    public AiEgressInspectionV1 Inspect(string outboundText)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(outboundText);
        var findings = new SortedSet<AiPersonalDataKindV1>(AiPersonalDataPatternsV1.Detect(outboundText, switches));
        var folded = AiTurkishTextV1.Fold(outboundText);
        if (rawValues.Any(raw => AiTurkishTextV1.ContainsTerm(folded, AiTurkishTextV1.Fold(raw))))
            findings.Add(AiPersonalDataKindV1.PersonName);
        if (dictionary.PersonNames.Any(name => AiTurkishTextV1.ContainsTerm(folded, AiTurkishTextV1.Fold(name))))
            findings.Add(AiPersonalDataKindV1.PersonName);
        foreach (var entry in dictionary.Counterparties)
        {
            if (AiTurkishTextV1.TitleAliases(entry.Title).Any(alias => AiTurkishTextV1.ContainsTerm(folded, alias)))
                findings.Add(entry.SoleProprietor ? AiPersonalDataKindV1.SoleProprietorTitle : AiPersonalDataKindV1.CounterpartyTitle);
            if (entry.PersonalTaxId is { Length: > 0 } taxId && outboundText.Contains(taxId, StringComparison.Ordinal))
                findings.Add(AiPersonalDataKindV1.PersonalTaxId);
        }

        return new AiEgressInspectionV1([.. findings]);
    }

    /// <summary>Puts raw values back into model text on the server. Unknown tokens stay as they are and are counted.</summary>
    public AiRestoredTextV1 Restore(string modelText)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(modelText);
        var unknown = 0;
        var restored = AiPersonalDataPatternsV1.TokenPattern().Replace(modelText, match =>
        {
            if (valuesByToken.TryGetValue(match.Value, out var raw)) return raw;
            unknown++;
            return match.Value;
        });
        return new AiRestoredTextV1(restored, unknown);
    }

    /// <summary>Restores every string value of a JSON document (keys and structure unchanged), so escaping stays valid.</summary>
    public string RestoreJson(string json, out int unknownTokens)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(json);
        var node = JsonNode.Parse(json);
        var unknown = 0;
        var restored = RestoreNode(node, ref unknown);
        unknownTokens = unknown;
        return restored?.ToJsonString() ?? "null";
    }

    /// <summary>The local decode of a <c>CARI-n</c> code back to the party (AI-D78: matching only inside the company).</summary>
    public bool TryResolveCounterparty(string code, out Guid partyId)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return partiesByCode.TryGetValue(code ?? string.Empty, out partyId);
    }

    public void Dispose()
    {
        tokensByValue.Clear();
        valuesByToken.Clear();
        partiesByCode.Clear();
        counters.Clear();
        rawValues.Clear();
        disposed = true;
    }

    public override string ToString() => nameof(AiPersonalDataMaskingSessionV1);

    private JsonNode? RestoreNode(JsonNode? node, ref int unknown)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var name in obj.Select(pair => pair.Key).ToArray())
                    obj[name] = RestoreNode(obj[name], ref unknown);
                return obj;
            case JsonArray array:
                for (var index = 0; index < array.Count; index++)
                    array[index] = RestoreNode(array[index], ref unknown);
                return array;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                var result = Restore(value.GetValue<string>());
                unknown += result.UnknownTokenCount;
                return JsonValue.Create(result.Text);
            default:
                return node?.DeepClone();
        }
    }

    private string Mask(string text)
    {
        // Order matters: address lines first (a token's own text must not look like an address marker), then structured
        // shapes (their digits would otherwise look like numbers),
        // then dictionary titles (longest first) and names, then name shapes, then the closed content types.
        var result = AiPersonalDataPatternsV1.AddressLinePattern().Replace(text, match => Token(AiPersonalDataKindV1.Address, match.Value));
        result = AiPersonalDataPatternsV1.EmailPattern().Replace(result, match => Token(AiPersonalDataKindV1.Email, match.Value));
        result = AiPersonalDataPatternsV1.IbanPattern().Replace(result, match => Token(AiPersonalDataKindV1.Iban, match.Value));
        foreach (var entry in dictionary.Counterparties.Where(entry => entry.PersonalTaxId is { Length: > 0 }))
            result = result.Replace(entry.PersonalTaxId!, Token(AiPersonalDataKindV1.PersonalTaxId, entry.PersonalTaxId!), StringComparison.Ordinal);
        result = AiPersonalDataPatternsV1.NumberRunPattern().Replace(result, match =>
            AiPersonalDataPatternsV1.ClassifyNumberRun(match.Value) is { } kind ? Token(kind, match.Value) : match.Value);

        foreach (var (entry, alias) in dictionary.Counterparties
                     .SelectMany(entry => AiTurkishTextV1.TitleAliases(entry.Title).Select(alias => (entry, alias)))
                     .OrderByDescending(pair => pair.alias.Length))
        {
            result = AiTurkishTextV1.ReplaceTerm(result, alias, original =>
            {
                rawValues.Add(original);
                return Token(AiPersonalDataKindV1.CounterpartyTitle, entry.Title, entry.PartyId);
            });
        }

        foreach (var name in dictionary.PersonNames.OrderByDescending(name => name.Length))
            result = AiTurkishTextV1.ReplaceTerm(result, AiTurkishTextV1.Fold(name), original => Token(AiPersonalDataKindV1.PersonName, original));

        result = AiPersonalDataPatternsV1.MaskNameShapes(result, original => Token(AiPersonalDataKindV1.PersonName, original));

        if (!switches.IsOpen(AiEgressContentTypeV1.Amount) || !switches.IsOpen(AiEgressContentTypeV1.Balance)
            || !switches.IsOpen(AiEgressContentTypeV1.Margin) || !switches.IsOpen(AiEgressContentTypeV1.ContractPrice))
        {
            // In free text an amount cannot be told apart by meaning (price, balance, margin, contract price): any closed
            // money type masks every currency amount (narrowing, fail-closed).
            result = AiPersonalDataPatternsV1.CurrencyAmountPattern().Replace(result, match => Token(AiPersonalDataKindV1.ClosedContentValue, match.Value));
        }

        if (!switches.IsOpen(AiEgressContentTypeV1.Ratio) || !switches.IsOpen(AiEgressContentTypeV1.Margin))
            result = AiPersonalDataPatternsV1.PercentPattern().Replace(result, match => Token(AiPersonalDataKindV1.ClosedContentValue, match.Value));

        if (!switches.IsOpen(AiEgressContentTypeV1.Date))
            result = AiPersonalDataPatternsV1.DatePattern().Replace(result, match => Token(AiPersonalDataKindV1.ClosedContentValue, match.Value));

        return result;
    }

    private string Token(AiPersonalDataKindV1 kind, string raw, Guid? partyId = null)
    {
        var key = (kind, AiTurkishTextV1.Fold(raw));
        if (tokensByValue.TryGetValue(key, out var existing)) return existing;
        var next = counters.GetValueOrDefault(kind) + 1;
        counters[kind] = next;
        var number = next.ToString(CultureInfo.InvariantCulture);
        var token = kind == AiPersonalDataKindV1.CounterpartyTitle
            ? CounterpartyCodePrefix + number
            : $"[[{AiPersonalDataPatternsV1.TokenName(kind)}:{number}]]";
        tokensByValue[key] = token;
        valuesByToken[token] = raw;
        rawValues.Add(raw);
        if (partyId is { } id) partiesByCode[token] = id;
        return token;
    }
}

/// <summary>What the residual check saw. Kinds only.</summary>
public sealed record AiEgressInspectionV1(IReadOnlyList<AiPersonalDataKindV1> Findings)
{
    public bool IsClean => Findings.Count == 0;
}

/// <summary>Shape detectors for AI-D78. Pattern shapes, not business thresholds; a false hit only masks more.</summary>
public static partial class AiPersonalDataPatternsV1
{
    /// <summary>Digits in a run that, unless shaped like an amount, are treated as a phone or identity number.</summary>
    private const int ContactNumberMinimumDigits = 7;

    [GeneratedRegex(@"\[\[[a-z-]+:[0-9]{1,6}\]\]|CARI-[0-9]{1,6}(?![0-9])", RegexOptions.CultureInvariant)]
    internal static partial Regex TokenPattern();

    [GeneratedRegex(@"[^\s@<>()\[\],;:""']+@[^\s@<>()\[\],;:""']+\.[^\s@<>()\[\],;:""']+", RegexOptions.CultureInvariant)]
    internal static partial Regex EmailPattern();

    [GeneratedRegex(@"\b[A-Z]{2}[0-9]{2}(?:[ ]?[A-Z0-9]){11,30}\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    internal static partial Regex IbanPattern();

    /// <summary>A run of digits joined by spaces, dashes, dots, slashes or brackets, optionally after a plus sign.</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\+?\(?[0-9](?:[0-9]|[ \-./()](?=[0-9(]))*(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    internal static partial Regex NumberRunPattern();

    /// <summary>An amount or quantity shape: thousands groups of three and an optional decimal part (both conventions).</summary>
    [GeneratedRegex(@"\A(?:[0-9]{1,3}(?:([., \u00A0])[0-9]{3})(?:\1[0-9]{3})*(?:[.,][0-9]{1,4})?|(?:0|[1-9][0-9]{0,8})(?:[.,][0-9]{1,4})?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex AmountShapePattern();

    /// <summary>A calendar date shape (day.month.year, year-month-day). Dates go out (AI-D78) unless the switch is closed.</summary>
    [GeneratedRegex(@"\A(?:[0-9]{1,2}[./\-][0-9]{1,2}[./\-][0-9]{2,4}|[0-9]{4}-[0-9]{2}-[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex DateShapePattern();

    [GeneratedRegex(@"(?<![0-9])(?:[0-9]{1,2}[./\-][0-9]{1,2}[./\-][0-9]{2,4}|[0-9]{4}-[0-9]{2}-[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant)]
    internal static partial Regex DatePattern();

    [GeneratedRegex(
        @"(?:[₺$€£]\s?[0-9][0-9.,]*)|(?:[0-9][0-9.,]*\s?(?:₺|\$|€|£|(?<![A-Za-z])(?:TL|TRY|USD|EUR|GBP)(?![A-Za-z])))",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    internal static partial Regex CurrencyAmountPattern();

    [GeneratedRegex(@"(?:%\s?[0-9][0-9.,]*)|(?:[0-9][0-9.,]*\s?%)", RegexOptions.CultureInvariant)]
    internal static partial Regex PercentPattern();

    /// <summary>
    /// A line holding a Turkish address marker (mahalle, cadde, sokak, bulvar, kapı/daire/kat numarası, posta kodu).
    /// The whole line is masked: a partial address is still personal data (fail-closed).
    /// </summary>
    [GeneratedRegex(
        @"[^\r\n]*(?<![\p{L}])(?:mah(?:\.|alle(?:si)?)|cad(?:\.|de(?:si)?)|sok(?:\.|ak)|sk\.|bulvar[ıi]?|blv\.|apt\.|apartman[ıi]?|site(?:si)?\s|no\s?:|kat\s?:|daire\s?:|posta\s+kodu)(?![\p{L}])[^\r\n]*",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    internal static partial Regex AddressLinePattern();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<given>\p{Lu}\p{Ll}+)(?<rest>(?:\s+(?:\p{Lu}\p{Ll}+|\p{Lu}{2,}))+)(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex GivenNameSurnamePattern();

    [GeneratedRegex(@"(?:(?<![\p{L}\p{N}])\p{Lu}\p{Ll}+(?:\s+\p{Lu}\p{Ll}+)?\s+(?:Bey|Hanım|Hanim|Bay|Bayan)(?![\p{L}\p{N}]))|(?:(?<![\p{L}\p{N}])(?:Sayın|Sayin|Sn\.)\s+\p{Lu}\p{Ll}+(?:\s+\p{Lu}\p{Ll}+)*)", RegexOptions.CultureInvariant)]
    private static partial Regex HonorificPattern();

    /// <summary>Common Turkish given names (public, generic; not people of this company). A hit only masks more.</summary>
    public static readonly IReadOnlyList<string> CommonGivenNames =
    [
        "Ahmet", "Mehmet", "Mustafa", "Ali", "Hüseyin", "Hasan", "İbrahim", "İsmail", "Osman", "Yusuf", "Murat", "Ömer",
        "Ramazan", "Halil", "Süleyman", "Abdullah", "Mahmut", "Recep", "Salih", "Fatih", "Kadir", "Emre", "Hakan", "Adem",
        "Kemal", "Yaşar", "Bekir", "Musa", "Metin", "Orhan", "Serkan", "Burak", "Sinan", "Erkan", "Cem", "Volkan", "Gökhan",
        "Tolga", "Onur", "Selim", "Cengiz", "Levent", "Tuncay", "Kerem", "Emir", "Eren", "Barış", "Uğur", "Oğuz", "Serdar",
        "Fatma", "Ayşe", "Emine", "Hatice", "Zeynep", "Elif", "Meryem", "Şerife", "Zehra", "Sultan", "Hanife", "Merve",
        "Havva", "Özlem", "Esra", "Yasemin", "Leyla", "Hülya", "Derya", "Gül", "Sevgi", "Ebru", "Aslı", "Seda", "Gizem",
        "Büşra", "Kübra", "Tuğba", "Burcu", "Pınar", "Nur", "Melek", "Selin", "Ece", "Dilek", "Sibel", "Esin", "Nazlı",
    ];

    private static readonly HashSet<string> FoldedGivenNames = CommonGivenNames.Select(AiTurkishTextV1.Fold).ToHashSet(StringComparer.Ordinal);

    /// <summary>Every personal-data shape still present in <paramref name="text"/> (kinds only).</summary>
    public static IReadOnlyList<AiPersonalDataKindV1> Detect(string text, AiEgressContentSwitchesV1 switches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(switches);
        var stripped = TokenPattern().Replace(text, " ");
        var findings = new SortedSet<AiPersonalDataKindV1>();
        if (EmailPattern().IsMatch(stripped)) findings.Add(AiPersonalDataKindV1.Email);
        if (IbanPattern().IsMatch(stripped)) findings.Add(AiPersonalDataKindV1.Iban);
        foreach (Match match in NumberRunPattern().Matches(stripped))
            if (ClassifyNumberRun(match.Value) is { } kind) findings.Add(kind);
        if (AddressLinePattern().IsMatch(stripped)) findings.Add(AiPersonalDataKindV1.Address);
        if (HasNameShape(stripped)) findings.Add(AiPersonalDataKindV1.PersonName);
        return [.. findings];
    }

    /// <summary>
    /// A digit run is left alone only when it is clearly an amount/quantity or a date and short enough not to be a
    /// contact or identity number. Eleven digits are a national-id shape; any other run of seven or more digits that is
    /// not amount- or date-shaped is a phone or account number (fail-closed).
    /// </summary>
    public static AiPersonalDataKindV1? ClassifyNumberRun(string run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var digits = run.Count(char.IsAsciiDigit);
        if (digits < ContactNumberMinimumDigits) return null;
        var trimmed = run.Trim();
        if (DateShapePattern().IsMatch(trimmed)) return null;
        if (AmountShapePattern().IsMatch(trimmed) && !trimmed.StartsWith('0') && !trimmed.StartsWith('+')) return null;
        if (digits == 11 && trimmed[0] != '0' && trimmed.All(char.IsAsciiDigit)) return AiPersonalDataKindV1.NationalId;
        if (trimmed.StartsWith('+') || trimmed.StartsWith('0') || trimmed.StartsWith('(') || digits is >= 10 and <= 13)
            return AiPersonalDataKindV1.Phone;
        return AiPersonalDataKindV1.UnclassifiedNumber;
    }

    internal static string MaskNameShapes(string text, Func<string, string> token)
    {
        var result = HonorificPattern().Replace(text, match => token(match.Value));
        return GivenNameSurnamePattern().Replace(result, match =>
            FoldedGivenNames.Contains(AiTurkishTextV1.Fold(match.Groups["given"].Value)) ? token(match.Value) : match.Value);
    }

    private static bool HasNameShape(string text) =>
        HonorificPattern().IsMatch(text)
        || GivenNameSurnamePattern().Matches(text).Any(match => FoldedGivenNames.Contains(AiTurkishTextV1.Fold(match.Groups["given"].Value)));

    internal static string TokenName(AiPersonalDataKindV1 kind) => kind switch
    {
        AiPersonalDataKindV1.PersonName => "kisi",
        AiPersonalDataKindV1.Phone => "telefon",
        AiPersonalDataKindV1.Email => "eposta",
        AiPersonalDataKindV1.NationalId => "kimlik-no",
        AiPersonalDataKindV1.Iban => "iban",
        AiPersonalDataKindV1.Address => "adres",
        AiPersonalDataKindV1.SoleProprietorTitle => "sahis-unvan",
        AiPersonalDataKindV1.PersonalTaxId => "vergi-no",
        AiPersonalDataKindV1.UnclassifiedNumber => "numara",
        AiPersonalDataKindV1.ClosedContentValue => "kapali-deger",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

/// <summary>
/// Turkish-aware folding with a one-to-one character map (positions in the folded text equal positions in the
/// original), so a dictionary term found in folded text is replaced at the same place in the original text.
/// </summary>
public static class AiTurkishTextV1
{
    /// <summary>Dictionary terms shorter than this are ignored: a two-letter "name" would mask ordinary words.</summary>
    public const int MinimumDictionaryTermLength = 3;

    private static readonly string[] LegalSuffixes =
    [
        "a.ş.", "a.s.", "aş", "as", "anonim şirketi", "ltd. şti.", "ltd.şti.", "ltd şti", "limited şirketi", "şti.", "sti.",
        "san. ve tic.", "san. tic.", "tic. ve san.", "sanayi ve ticaret", "ticaret", "tic.", "san.",
    ];

    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(character switch
            {
                'İ' or 'I' or 'ı' or 'i' => 'i',
                'Ç' or 'ç' => 'c',
                'Ğ' or 'ğ' => 'g',
                'Ö' or 'ö' => 'o',
                'Ş' or 'ş' => 's',
                'Ü' or 'ü' => 'u',
                'Â' or 'â' => 'a',
                'Î' or 'î' => 'i',
                'Û' or 'û' => 'u',
                _ => char.ToLowerInvariant(character),
            });
        }

        return builder.ToString();
    }

    /// <summary>The folded title and, when a legal-form suffix is present, the title without it (if still two words).</summary>
    public static IReadOnlyList<string> TitleAliases(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var folded = Regex.Replace(Fold(title.Trim()), @"\s+", " ");
        var aliases = new List<string> { folded };
        foreach (var suffix in LegalSuffixes.Select(Fold).OrderByDescending(suffix => suffix.Length))
        {
            if (folded.EndsWith(" " + suffix, StringComparison.Ordinal))
            {
                var shorter = folded[..^(suffix.Length + 1)].TrimEnd(' ', ',', '.');
                if (shorter.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2 && shorter.Length >= MinimumDictionaryTermLength)
                    aliases.Add(shorter);
            }
        }

        return [.. aliases.Where(alias => alias.Length >= MinimumDictionaryTermLength).Distinct(StringComparer.Ordinal)];
    }

    public static bool ContainsTerm(string foldedText, string foldedTerm) =>
        foldedTerm.Length >= MinimumDictionaryTermLength && IndexOfTerm(foldedText, foldedTerm, 0) >= 0;

    /// <summary>Replaces every whole-word occurrence of <paramref name="foldedTerm"/> (matched on folded text).</summary>
    public static string ReplaceTerm(string text, string foldedTerm, Func<string, string> replacement)
    {
        if (foldedTerm.Length < MinimumDictionaryTermLength) return text;
        var builder = new StringBuilder();
        var folded = Fold(text);
        var position = 0;
        while (true)
        {
            var index = IndexOfTerm(folded, foldedTerm, position);
            if (index < 0) break;
            builder.Append(text, position, index - position);
            builder.Append(replacement(text.Substring(index, foldedTerm.Length)));
            position = index + foldedTerm.Length;
        }

        if (position == 0) return text;
        builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }

    private static int IndexOfTerm(string folded, string term, int start)
    {
        var index = start;
        while ((index = folded.IndexOf(term, index, StringComparison.Ordinal)) >= 0)
        {
            var before = index == 0 || !char.IsLetterOrDigit(folded[index - 1]);
            var end = index + term.Length;
            var after = end >= folded.Length || !char.IsLetterOrDigit(folded[end]);
            if (before && after) return index;
            index++;
        }

        return -1;
    }
}

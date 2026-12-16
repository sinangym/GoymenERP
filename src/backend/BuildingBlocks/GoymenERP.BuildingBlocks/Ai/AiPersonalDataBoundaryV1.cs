using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GoymenERP.BuildingBlocks.Ai;

/// <summary>
/// AI-D78 (SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP, S1/S10/S11/S12): the content types that may leave for an external
/// model once personal data is masked. Each one has an administrator switch in Settings; the switches come OPEN on
/// 1 January (S10) and an administrator can close any of them. A closed type is masked wherever it can be recognized in text
/// and the rest of the text leaves (Sinan, P2-a: "Tanınanı maskele, gerisi gitsin"); closing free text keeps every text in
/// and a closed image type keeps every image in.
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

    /// <summary>True when the administrator closed free text altogether: no text leaves.</summary>
    public bool FreeTextClosed => Closed.Contains(AiEgressContentTypeV1.FreeText);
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

    /// <summary>Restored text keeps its characters (no \u escaping of Turkish letters); structural escaping still applies.</summary>
    private static readonly JsonSerializerOptions RestoreJsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };

    private readonly AiPersonalDataDictionaryV1 dictionary;
    private readonly AiEgressContentSwitchesV1 switches;
    private readonly Dictionary<(AiPersonalDataKindV1 Kind, string Folded), string> tokensByValue = new();
    private readonly Dictionary<string, string> valuesByToken = new(StringComparer.Ordinal);

    /// <summary>
    /// Stands in for an issued token while number runs are masked: a private-use mark, never a digit or a sign, so it
    /// splits runs. Inspection takes issued tokens out with a space (which joins runs, the stricter side) except a masked
    /// closed value, whose own mark keeps the unit context after a list (see Detect).
    /// </summary>
    private const string IssuedTokenShield = "\uE001";

    private const string ClosedValueTokenPrefix = "[[kapali-deger:";
    private readonly Dictionary<string, Guid> partiesByCode = new(StringComparer.Ordinal);
    private readonly Dictionary<AiPersonalDataKindV1, int> counters = new();
    private readonly List<string> rawValues = [];
    private readonly HashSet<string> structuralTerms = new(StringComparer.Ordinal);
    private bool disposed;

    public AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1 dictionary, AiEgressContentSwitchesV1 switches)
    {
        this.dictionary = dictionary ?? throw new ArgumentNullException(nameof(dictionary));
        this.switches = switches ?? throw new ArgumentNullException(nameof(switches));
    }

    public AiEgressContentSwitchesV1 Switches => switches;

    /// <summary>
    /// Declares identifiers the server itself writes into a request (tool ids, versions, field names). They are not
    /// content: the closed-content-type recognizers skip them, as the gate skips the configured model name. Personal
    /// data detection still sees them.
    /// </summary>
    public void DeclareStructuralTerms(IEnumerable<string?> terms)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(terms);
        foreach (var term in terms)
        {
            if (!string.IsNullOrWhiteSpace(term)) structuralTerms.Add(term.Trim());
        }
    }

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
        if (switches.FreeTextClosed) return null;
        var masked = Mask(AiTurkishTextV1.Normalize(text));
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
        var masked = Mask(AiTurkishTextV1.Normalize(value));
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
        var normalized = AiTurkishTextV1.Normalize(outboundText);
        var findings = new SortedSet<AiPersonalDataKindV1>(
            AiPersonalDataPatternsV1.Detect(normalized, switches, structuralTerms, valuesByToken.Keys));
        var folded = AiTurkishTextV1.Fold(normalized);
        var digitsOnly = new string(normalized.Where(char.IsAsciiDigit).ToArray());
        if (rawValues.Any(raw => AiTurkishTextV1.ContainsTerm(folded, AiTurkishTextV1.Fold(raw))))
            findings.Add(AiPersonalDataKindV1.PersonName);
        if (dictionary.PersonNames.Any(name => AiTurkishTextV1.ContainsTerm(folded, AiTurkishTextV1.Fold(name))))
            findings.Add(AiPersonalDataKindV1.PersonName);
        foreach (var entry in dictionary.Counterparties)
        {
            if (AiTurkishTextV1.TitleAliases(entry.Title).Any(alias => AiTurkishTextV1.ContainsTerm(folded, alias)))
                findings.Add(entry.SoleProprietor ? AiPersonalDataKindV1.SoleProprietorTitle : AiPersonalDataKindV1.CounterpartyTitle);
            if (entry.PersonalTaxId is { Length: > 0 } taxId && digitsOnly.Contains(taxId, StringComparison.Ordinal))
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
        var restored = modelText;
        // Raw values never hold issued tokens, but a second pass is cheap insurance against a nested token.
        for (var pass = 0; pass < 2; pass++)
        {
            var unknownThisPass = 0;
            restored = AiPersonalDataPatternsV1.TokenPattern().Replace(restored, match =>
            {
                if (valuesByToken.TryGetValue(match.Value, out var raw)) return raw;
                unknownThisPass++;
                return match.Value;
            });
            unknown = unknownThisPass;
        }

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
        return restored?.ToJsonString(RestoreJsonOptions) ?? "null";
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
        structuralTerms.Clear();
        disposed = true;
    }

    public override string ToString() => nameof(AiPersonalDataMaskingSessionV1);

    private JsonNode? RestoreNode(JsonNode? node, ref int unknown)
    {
        switch (node)
        {
            case JsonObject obj:
                // Containers are restored in place; only a replaced leaf is assigned back (a node keeps one parent).
                foreach (var name in obj.Select(pair => pair.Key).ToArray())
                {
                    var child = obj[name];
                    var restored = RestoreNode(child, ref unknown);
                    if (!ReferenceEquals(restored, child)) obj[name] = restored;
                }

                return obj;
            case JsonArray array:
                for (var index = 0; index < array.Count; index++)
                {
                    var child = array[index];
                    var restored = RestoreNode(child, ref unknown);
                    if (!ReferenceEquals(restored, child)) array[index] = restored;
                }

                return array;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String && value.TryGetValue(out string? original):
                var result = Restore(original);
                unknown += result.UnknownTokenCount;
                return JsonValue.Create(result.Text);
            default:
                return node;
        }
    }

    private string Mask(string text)
    {
        // Order matters: address lines first (a token's own text must not look like an address marker), then structured
        // shapes (their digits would otherwise look like numbers), then dictionary titles (longest first) and names, then
        // name shapes, then recognizable values of closed content types.
        var result = AiPersonalDataPatternsV1.ReplaceOnFolded(text, AiPersonalDataPatternsV1.AddressLinePattern(),
            match => Token(AiPersonalDataKindV1.Address, match));
        result = AiPersonalDataPatternsV1.EmailPattern().Replace(result, match => Token(AiPersonalDataKindV1.Email, match.Value));
        result = AiPersonalDataPatternsV1.IbanPattern().Replace(result, match =>
            AiPersonalDataPatternsV1.IsIban(match.Value) ? Token(AiPersonalDataKindV1.Iban, match.Value) : match.Value);
        foreach (var entry in dictionary.Counterparties.Where(entry => entry.PersonalTaxId is { Length: > 0 }))
            result = result.Replace(entry.PersonalTaxId!, Token(AiPersonalDataKindV1.PersonalTaxId, entry.PersonalTaxId!), StringComparison.Ordinal);
        // Tokens issued so far are shielded while number runs are judged: a token's own digits and brackets never join
        // a run, and every square bracket left in the text is raw text that separates digit groups like any other sign.
        // A closed-value token already in the text (written back from an earlier call) stands in for a unit word: it gets
        // its own joiner mark, so digit groups around it are judged together when they read as one plain number and
        // apart, each with its unit, otherwise ("100 [birim] 25.000 TL").
        var shielded = new Queue<string>();
        var closedValues = new List<string>();
        result = AiPersonalDataPatternsV1.TokenPattern().Replace(result, match =>
        {
            if (!valuesByToken.ContainsKey(match.Value)) return match.Value;
            if (match.Value.StartsWith(ClosedValueTokenPrefix, StringComparison.Ordinal))
            {
                // Beyond the joiner capacity the token becomes a plain space: digits around it join (stricter, never open).
                if (closedValues.Count >= AiPersonalDataPatternsV1.ClosedValueJoinerCapacity) return " ";
                closedValues.Add(match.Value);
                return AiPersonalDataPatternsV1.ClosedValueJoiner(closedValues.Count - 1).ToString();
            }

            shielded.Enqueue(match.Value);
            return IssuedTokenShield;
        });
        result = MaskNumberRuns(result);
        result = string.Concat(result.Split(IssuedTokenShield).Select((part, index) => index == 0 ? part : shielded.Dequeue() + part));
        result = string.Concat(result.Select(character => AiPersonalDataPatternsV1.ClosedValueJoinerIndex(character) is { } index
            ? closedValues[index]
            : character.ToString()));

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
        // Closed content types last: what is recognizable is masked, the rest of the text leaves (P2-a, option B).
        return AiClosedContentRecognizersV1.Mask(result, switches, original => Token(AiPersonalDataKindV1.ClosedContentValue, original));
    }

    private string MaskNumberRuns(string text, bool measuredAtEnd = false)
    {
        var context = text;
        return AiPersonalDataPatternsV1.NumberRunPattern().Replace(text, match =>
        {
            var end = match.Index + match.Length;
            var measured = AiPersonalDataPatternsV1.FollowedByMeasure(context, end) || (measuredAtEnd && end == context.Length);
            if (!match.Value.Any(AiPersonalDataPatternsV1.IsClosedValueJoiner))
                return AiPersonalDataPatternsV1.ClassifyNumberRun(match.Value, measured) is { } kind ? Token(kind, match.Value) : match.Value;
            // Plain digit groups on every side of the written-back unit read as one number: judged together.
            var parts = match.Value.Split(match.Value.Where(AiPersonalDataPatternsV1.IsClosedValueJoiner).Distinct().ToArray());
            if (parts.All(part => part.Trim().Length > 0 && part.All(character => char.IsAsciiDigit(character) || char.IsWhiteSpace(character))))
                return AiPersonalDataPatternsV1.ClassifyNumberRun(match.Value, measured) is { } joined ? Token(joined, match.Value) : match.Value;
            // Otherwise the joined run is judged too: from an identity length it is a number unless it reads as values
            // (Sinan's list, a count and one formatted amount); otherwise a number split by the unit never goes in pieces.
            if (AiPersonalDataPatternsV1.IsNumberAcrossUnits(parts, measured))
                return Token(AiPersonalDataKindV1.Phone, match.Value);
            // Each part is judged with the unit after it; the last one keeps the run's own context.
            var builder = new StringBuilder();
            var cursor = 0;
            foreach (var joiner in match.Value.Select((character, index) => (character, index))
                         .Where(pair => AiPersonalDataPatternsV1.IsClosedValueJoiner(pair.character)))
            {
                builder.Append(MaskNumberRuns(match.Value[cursor..joiner.index], measuredAtEnd: true)).Append(joiner.character);
                cursor = joiner.index + 1;
            }

            return builder.Append(MaskNumberRuns(match.Value[cursor..], measuredAtEnd: measured)).ToString();
        });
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
        // A closed content value is not personal: the recognizers find it again, so it is not a name candidate.
        if (kind != AiPersonalDataKindV1.ClosedContentValue) rawValues.Add(raw);
        if (partyId is { } id) partiesByCode[token] = id;
        return token;
    }
}

/// <summary>What the residual check saw. Kinds only.</summary>
public sealed record AiEgressInspectionV1(IReadOnlyList<AiPersonalDataKindV1> Findings)
{
    public bool IsClean => Findings.Count == 0;
}

/// <summary>
/// Shape detectors for AI-D78. Pattern shapes, not business thresholds; a false hit only masks more. Every detector
/// runs on normalized text (<see cref="AiTurkishTextV1.Normalize"/>) and the case- and Turkish-letter-sensitive ones on
/// folded text, so the way a value is typed (letter case, compatibility characters, invisible characters, unusual
/// spacing or separators) does not change what is found.
/// </summary>
public static partial class AiPersonalDataPatternsV1
{
    /// <summary>A digit run shorter than this is never a contact or identity number.</summary>
    private const int ContactNumberMinimumDigits = 7;

    /// <summary>A lone count of at most this many digits beside a date or an amount is a quantity, not part of a number.</summary>
    private const int ShortCountMaximumDigits = 3;

    /// <summary>A single count of at most this many digits next to a calendar date is a quantity ("15.01.2027 1250").</summary>
    private const int DateCountMaximumDigits = 4;

    /// <summary>A run of decimal amounts only is a price list from this many amounts on.</summary>
    private const int PriceListMinimumAmounts = 3;

    /// <summary>Formatted amounts followed by a unit or currency word are a list of quantities or prices from this many on.</summary>
    private const int MeasuredListMinimumAmounts = 2;

    /// <summary>Stands in for a masked closed value during detection: neither a letter nor a digit.</summary>
    private const string ClosedValueMarker = "\uE000";

    /// <summary>A single count next to a calendar date and followed by a unit word may have this many digits.</summary>
    private const int DateMeasuredCountMaximumDigits = 5;

    /// <summary>The business year range a date must fall in when its run reaches an identity length.</summary>
    private const int CalendarYearMinimum = 2000;

    private const int CalendarYearMaximum = 2099;

    /// <summary>How far after a digit run a unit or currency word is looked for.</summary>
    private const int MeasureLookaheadCharacters = 16;

    /// <summary>From this many digits a run is never treated as an amount or quantity (phone and identity lengths).</summary>
    private const int IdentityLengthDigits = 10;

    /// <summary>Digits of a Turkish national identity number.</summary>
    private const int NationalIdDigits = 11;

    /// <summary>An IBAN body holds at least this many digits; fewer means a product or document code.</summary>
    private const int IbanMinimumDigits = 12;

    /// <summary>
    /// Any other punctuation or symbol (Unicode P and S classes, currency signs and square brackets included) between
    /// digit groups: everything except the dashes, dots, slashes, commas, brackets and middle dots the run already treats
    /// as its own separators. Issued tokens are shielded before runs are judged (masking) or taken out (inspection), so a
    /// square bracket that reaches a run is raw text.
    /// </summary>
    private const string OtherSeparatorClass = @"[\p{P}\p{S}-[\-\p{Pd}./(),_\u00B7\u2219\u22C5]]";

    /// <summary>
    /// Private-use marks that stand in, while number runs are masked, for closed-value tokens written back from an earlier
    /// call: one mark per token, never a digit or a sign. Input text never holds them (normalization drops private use).
    /// </summary>
    private const char ClosedValueJoinerFirst = '\uE100';
    internal const int ClosedValueJoinerCapacity = 0x800;

    internal static char ClosedValueJoiner(int index) => (char)(ClosedValueJoinerFirst + index);

    internal static bool IsClosedValueJoiner(char character) =>
        character >= ClosedValueJoinerFirst && character < ClosedValueJoinerFirst + ClosedValueJoinerCapacity;

    internal static int? ClosedValueJoinerIndex(char character) =>
        IsClosedValueJoiner(character) ? character - ClosedValueJoinerFirst : null;

    /// <summary>
    /// A run split by written-back units whose parts are not all plain: judged joined, it is a number from an identity
    /// length on, unless it reads as values (a benign run such as Sinan's list, or one count, short or formatted, and one
    /// formatted amount: "500 [birim] 1.250.000 TL", "1.000 [birim] 1.250,00 TL").
    /// </summary>
    internal static bool IsNumberAcrossUnits(string[] parts, bool followedByMeasure)
    {
        // Calendar dates, alone or inside a part, are dates, not digits of a number.
        var trimmed = parts
            .Select(part => string.Join(" ", part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(token => token.Trim(',', ';'))
                .Where(token => token.Length > 0 && !IsCalendarDate(token, strict: true))))
            .Where(part => part.Length > 0)
            .ToArray();
        var joined = string.Join(" ", trimmed);
        if (joined.Count(char.IsAsciiDigit) < IdentityLengthDigits || IsBenignRun(joined, followedByMeasure)) return false;
        // One count (a short plain count not led by zero, or a formatted quantity) and one formatted amount: the same
        // reading as the raw "500 adet 1.250.000 TL" or "1.000 adet 1.250,00 TL", where the unit word splits the run.
        return !(trimmed.Length == 2
            && ((trimmed[0].Length is > 0 and <= ShortCountMaximumDigits && trimmed[0].All(char.IsAsciiDigit)
                    && !(trimmed[0].Length > 1 && trimmed[0][0] == '0'))
                || FormattedAmountPattern().IsMatch(trimmed[0]))
            && FormattedAmountPattern().IsMatch(trimmed[1]));
    }

    /// <summary>The run's own separators: dashes, dots, slashes, brackets, commas, underscores and middle dots.</summary>
    private const string RunSeparatorClass = @"[\-\p{Pd}./(),_\u00B7\u2219\u22C5]";

    /// <summary>Whitespace and edge punctuation trimmed off a run before it is judged, in any order.</summary>
    private static readonly char[] RunEdgeCharacters = [' ', '\t', '\u00A0', '-', '/', '.', '(', ')', ',', '_'];

    [GeneratedRegex(@"\p{Sc}[^\S\r\n]*[0-9][0-9.,]*\s*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyBeforeLastValuePattern();

    /// <summary>
    /// The legacy free-text digit screen (AI-D4); the gate is never looser than it (parity rule).
    /// Separators count only between two digits (a sign after the last digit is not part of the run), and every square
    /// bracket left after the issued tokens are taken out counts as a separator, so digits split by a bracket pair fail
    /// closed. The mark of a masked closed value is a unit here (it splits runs like a unit word); a closed-value token
    /// written back between digit groups is judged when masking (see MaskNumberRuns).
    /// </summary>
    [GeneratedRegex(@"[0-9](?:(?:[\s\-\p{Pd}.()/,_\u00B7\u2219\u22C5\[\]]|" + OtherSeparatorClass + @")*[0-9]){6,}", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyDigitSequencePattern();

    [GeneratedRegex(@"\[\[[a-z-]+:[0-9]{1,6}\]\]|CARI-[0-9]{1,6}(?![0-9])", RegexOptions.CultureInvariant)]
    internal static partial Regex TokenPattern();

    [GeneratedRegex(@"[^\s@<>()\[\],;:""']+@[^\s@<>()\[\],;:""']+\.[^\s@<>()\[\],;:""']+", RegexOptions.CultureInvariant)]
    internal static partial Regex EmailPattern();

    /// <summary>An IBAN candidate: country code, check digits and a body with any spacing; <see cref="IsIban"/> decides.</summary>
    [GeneratedRegex(@"[A-Z]{2}[0-9]{2}(?:[\s\-]*[A-Z0-9]){11,30}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    internal static partial Regex IbanPattern();

    /// <summary>
    /// A run of digits joined by horizontal whitespace, dashes (any Unicode dash), dots, slashes, brackets or any other
    /// punctuation or symbol (<see cref="OtherSeparatorClass"/>), optionally after a plus sign. No letter boundary: a
    /// number written right after or before a word is still a number.
    /// </summary>
    [GeneratedRegex(@"\+?\(?[0-9](?:[0-9]|(?:[^\S\r\n]*(?:[\-\p{Pd}./(),_\u00B7\u2219\u22C5\uE100-\uE8FF]|" + OtherSeparatorClass + @"))+[^\S\r\n]*(?=[0-9]|\([^\S\r\n]*[0-9])|[^\S\r\n]+(?=[0-9]|\([^\S\r\n]*[0-9]))*", RegexOptions.CultureInvariant)]
    internal static partial Regex NumberRunPattern();

    /// <summary>
    /// Another punctuation or symbol between two digit groups (":", ";", "|", "*", "+", "=", "%", "#", quotes, "×" …).
    /// Inside a run it only splits groups; the colon of a clock time ("08:30") is kept by <see cref="SplitOtherSeparators"/>.
    /// </summary>
    [GeneratedRegex(@"(?<=[0-9])(?:[^\S\r\n]*" + RunSeparatorClass + @")*(?:[^\S\r\n]*" + OtherSeparatorClass + @")(?:[^\S\r\n]*(?:" + RunSeparatorClass + "|" + OtherSeparatorClass + @"))*[^\S\r\n]*(?=[0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex OtherSeparatorPattern();

    /// <summary>
    /// The colon of a two-digit clock time: an hour 00–23 not led by another digit, nor by a digit group joined with
    /// another punctuation sign, then minutes 00–59 that end the same way. A clock glued to more digits is no clock.
    /// </summary>
    [GeneratedRegex(@"(?<![0-9])(?<![0-9][^\S\r\n]*" + OtherSeparatorClass + @"[^\S\r\n]*)(?:[01][0-9]|2[0-3])\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClockHourEndPattern();

    [GeneratedRegex(@"\A[0-5][0-9](?![0-9])(?![^\S\r\n]*" + OtherSeparatorClass + @"[^\S\r\n]*[0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex ClockMinutesStartPattern();

    /// <summary>
    /// Every other punctuation separator becomes a space, so its groups are judged like space-separated groups; a clock
    /// colon stays and the group reads as a clock time ("08:30").
    /// </summary>
    internal static string SplitOtherSeparators(string run) =>
        OtherSeparatorPattern().Replace(run, match =>
            match.Value == ":" && ClockHourEndPattern().IsMatch(run.AsSpan(0, match.Index).ToString())
                && ClockMinutesStartPattern().IsMatch(run.AsSpan(match.Index + 1).ToString())
                ? ":"
                : " ");

    /// <summary>An amount or quantity shape: thousands groups of three and an optional decimal part (both conventions).</summary>
    [GeneratedRegex(@"\A(?:[0-9]{1,3}(?:([., ])[0-9]{3})(?:\1[0-9]{3})*(?:[.,][0-9]{1,4})?|(?:0|[1-9][0-9]{0,8})(?:[.,][0-9]{1,4})?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex AmountShapePattern();

    /// <summary>
    /// A formatted amount: thousands dots and/or a decimal part ("1.250", "12,5", "12,50", "12.50"), never a bare digit
    /// group. The whole-number part is one to three digits not led by zero, or a lone "0" before a decimal part, so a
    /// number led by its trunk zero is never an amount.
    /// </summary>
    [GeneratedRegex(@"\A(?:0(?:,[0-9]{1,2}|\.[0-9]{2})|[1-9][0-9]{0,2}(?:(?:\.[0-9]{3})+(?:,[0-9]{1,2})?|,[0-9]{1,2}|\.[0-9]{2}))\z", RegexOptions.CultureInvariant)]
    private static partial Regex FormattedAmountPattern();

    /// <summary>A clock time ("08.30", "14:05").</summary>
    [GeneratedRegex(@"\A(?:[01][0-9]|2[0-3])[.:][0-5][0-9]\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimeOfDayPattern();

    /// <summary>
    /// A unit or currency word right after a run (on FOLDED text), from the same word lists as the closed-type recognizers.
    /// In the residual check a masked closed value counts too (as the marker Detect puts in its place): when the
    /// administrator closes the unit type, the unit word is already a token and the check must judge the run as the
    /// masker did.
    /// </summary>
    [GeneratedRegex(@"\A[ \t\u00A0]*(?:\uE000|[\uE100-\uE8FF]|[₺$€£]|(?:" + AiClosedContentRecognizersV1.UnitWords + @")(?![\p{L}])|"
        + AiClosedContentRecognizersV1.CurrencyWord + ")", RegexOptions.CultureInvariant)]
    private static partial Regex MeasureWordPattern();

    /// <summary>An amount with a Turkish decimal part ("12,50", "1.250,00"): a price, never a digit group of a number.</summary>
    [GeneratedRegex(@"\A(?:0|[1-9][0-9]{0,2}(?:\.[0-9]{3})*),[0-9]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalAmountPattern();

    /// <summary>A calendar date shape (day.month.year, year-month-day). Dates go out (AI-D78).</summary>
    [GeneratedRegex(@"\A(?:[0-9]{1,2}[./\-][0-9]{1,2}[./\-][0-9]{2,4}|[0-9]{4}-[0-9]{2}-[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex DateShapePattern();

    /// <summary>
    /// A line holding a Turkish address marker, matched on FOLDED text (lower case, Turkish letters to ASCII): mahalle,
    /// cadde, sokak, bulvar, apartman, site and their common abbreviations, door/floor/flat numbers ("no:", "d:", except
    /// right after a document word such as "sipariş no:"; "no 45" without a colon right after a road word such as
    /// "Ankara Yolu No 45"), postal code. The
    /// whole line is masked: a partial address is still personal data (fail-closed).
    /// </summary>
    [GeneratedRegex(
        @"[^\r\n]*(?<![\p{L}])(?:mah(?:alle(?:si)?)?\.?|mh\.?|cad(?:de(?:si)?)?\.?|cd\.?|sok(?:ak|agi)?\.?|sk\.?|bulvar(?:i)?|blv\.?|bul\.|apt\.?|apartman(?:i)?|site(?:si)?(?=\s)|kat\s?:|daire\s?:|(?<=(?:yolu|yol|cadde(?:si)?|sokag?i|bulvari|caddesi|asfalti|asfalt|cevre\s+yolu|otoyolu)\s*,?\s*(?:kapi\s+)?)no\.?\s*(?=[0-9])|(?<!(?:siparis|fatura|irsaliye|teklif|belge|evrak|fis|makbuz|dosya|referans|ref|stok|urun|kalem|seri|parti|lot|sevk|emri|emir|kayit|talep|proje|sozlesme|siparisi|faturasi|irsaliyesi)\s*\.?\s*)(?<!-)(?:no|d)\s?:|posta\s+kodu)(?![\p{L}])[^\r\n]*",
        RegexOptions.CultureInvariant)]
    internal static partial Regex AddressLinePattern();

    /// <summary>A letter word (on folded text).</summary>
    [GeneratedRegex(@"\p{L}+", RegexOptions.CultureInvariant)]
    private static partial Regex WordPattern();

    /// <summary>Honorifics on FOLDED text: one or two words before bey/hanim/bay/bayan, or sayin/sn. before a name.</summary>
    [GeneratedRegex(@"(?:(?<![\p{L}])\p{L}+(?:[\s\-]+\p{L}+)?\s+(?:bey|hanim|bay|bayan)(?![\p{L}]))|(?:(?<![\p{L}])(?:sayin|sn)(?:\.\s*|\s+)(?:(?:dr|prof|doc|av|muh|uzm|op|ecz)\.?\s*)*[""'\u201C\u201D\u2018\u2019\u00AB\u00BB]?\p{L}+(?:[\s\-]+\p{L}+)?[""'\u201C\u201D\u2018\u2019\u00AB\u00BB]?)", RegexOptions.CultureInvariant)]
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

    /// <summary>
    /// Every personal-data shape still present in <paramref name="text"/> (kinds only), and any recognizable value of a
    /// content type the administrator closed. With free text closed, every non-empty text is a finding. With
    /// <paramref name="issuedTokens"/>, only the tokens a session really issued are taken out before the check; any other
    /// token-shaped text is raw text, and its digits count.
    /// </summary>
    public static IReadOnlyList<AiPersonalDataKindV1> Detect(string text, AiEgressContentSwitchesV1 switches,
        IReadOnlyCollection<string>? structuralTerms = null, IReadOnlyCollection<string>? issuedTokens = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(switches);
        var normalized = AiTurkishTextV1.Normalize(text);
        // A masked closed value stays visible to the number-run context (a masked unit word still follows a list).
        var stripped = TokenPattern().Replace(normalized, match =>
            issuedTokens is not null && !issuedTokens.Contains(match.Value) ? match.Value
            : match.Value.StartsWith("[[kapali-deger:", StringComparison.Ordinal) ? ClosedValueMarker : " ");
        var findings = new SortedSet<AiPersonalDataKindV1>();
        if (switches.FreeTextClosed && !string.IsNullOrWhiteSpace(stripped.Replace(ClosedValueMarker, " ", StringComparison.Ordinal)))
            findings.Add(AiPersonalDataKindV1.ClosedContentValue);
        if (AiClosedContentRecognizersV1.ContainsClosedValue(normalized, switches, structuralTerms)) findings.Add(AiPersonalDataKindV1.ClosedContentValue);
        if (EmailPattern().IsMatch(stripped)) findings.Add(AiPersonalDataKindV1.Email);
        if (IbanPattern().Matches(stripped).Any(match => IsIban(match.Value))) findings.Add(AiPersonalDataKindV1.Iban);
        foreach (Match match in NumberRunPattern().Matches(stripped))
            if (ClassifyNumberRun(match.Value, FollowedByMeasure(stripped, match.Index + match.Length)) is { } kind)
                findings.Add(kind);
        foreach (Match match in LegacyDigitSequencePattern().Matches(stripped))
            if (!IsBenignRun(match.Value, FollowedByMeasure(stripped, match.Index + match.Length)))
                findings.Add(AiPersonalDataKindV1.UnclassifiedNumber);
        var folded = AiTurkishTextV1.Fold(stripped);
        if (AddressLinePattern().IsMatch(folded)) findings.Add(AiPersonalDataKindV1.Address);
        if (HasNameShape(stripped)) findings.Add(AiPersonalDataKindV1.PersonName);
        return [.. findings];
    }

    /// <summary>An IBAN candidate is an IBAN when its body holds enough digits (a product code does not).</summary>
    public static bool IsIban(string candidate) => candidate.Count(char.IsAsciiDigit) >= IbanMinimumDigits;

    /// <summary>
    /// A digit run is left alone only when it is an amount/quantity or a date (shorter than identity numbers), or a
    /// space-separated list of such values that is not grouped like a phone number. Eleven plain digits are a
    /// national-id shape; any other run of seven or more digits is a phone or other contact number (fail-closed).
    /// </summary>
    public static AiPersonalDataKindV1? ClassifyNumberRun(string run, bool followedByMeasure = false)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (IsBenignRun(run, followedByMeasure)) return null;
        var trimmed = run.Trim();
        var digits = trimmed.Count(char.IsAsciiDigit);
        if (digits == NationalIdDigits && trimmed[0] != '0' && trimmed.All(char.IsAsciiDigit)) return AiPersonalDataKindV1.NationalId;
        if (trimmed.StartsWith('+') || trimmed.StartsWith('0') || trimmed.StartsWith('(') || digits >= IdentityLengthDigits)
            return AiPersonalDataKindV1.Phone;
        return AiPersonalDataKindV1.UnclassifiedNumber;
    }

    /// <summary>
    /// Whether a digit run may leave as it is. The rules run in this order (README "Number runs" shows the same table):
    /// A. (Sinan, Issue #1189 7731948908) three or more formatted amounts followed by a unit or currency word go,
    ///    whatever their length;
    /// H. from ten digits on the run is a number, whatever its context, except dated values: at least one 2000–2099
    ///    calendar date and otherwise nothing, a single group of fewer than seven digits, or formatted amounts followed by
    ///    a unit or currency word, below ten digits together or three or more of them; every rule below applies only to
    ///    shorter runs;
    /// 0. a count, a comma and a space, then one amount, below ten digits ("40, 1.250,50");
    /// 1. fewer than seven digits, or a single amount/date token;
    /// 2. consecutive plain groups reaching seven digits, a plain group led by zero, or an unformatted group: a number;
    ///    a clock time counts only beside a calendar date; a date counts as a date only with a valid day/month and, from
    ///    ten digits on, a four-digit year in the business range;
    /// 3. formatted groups only: below seven digits; three or more comma-decimal prices below ten digits; or two or more
    ///    formatted amounts followed by a unit or currency word;
    /// 4. a calendar date and one count (at most four digits, five when a unit follows);
    /// 5. (subsumed by H);
    /// 6. one short count written last after a date or an amount;
    /// 7. otherwise plain and formatted digits together must stay below seven.
    /// This keeps the gate at least as strict as the legacy digit screen outside amounts, dates and these lists.
    /// </summary>
    private static bool IsBenignRun(string run, bool followedByMeasure)
    {
        // A currency sign written right before the last value marks the list as amounts, like a currency word after it
        // ("₺1.250 ₺2.400 ₺3.150"); a sign in the middle of the run does not.
        followedByMeasure |= CurrencyBeforeLastValuePattern().IsMatch(run);
        run = SplitOtherSeparators(new string([.. run.Select(character => IsClosedValueJoiner(character) ? ' ' : character)]));
        // Rule A, Sinan's decision (Issue #1189, 7731948908, P2-1 option A): a list of at least three formatted amounts
        // ending with a unit or currency word is prices or quantities and goes whatever its length; the risk of a number
        // deliberately written that way is accepted.
        if (followedByMeasure && IsMeasuredAmountList(run)) return true;
        // Rule H, the hard invariant: from an identity length on a run is a number, whatever its context, unless it is
        // dated values only (see IsDatedValues). Rules 0–7 below apply only to shorter runs.
        var runDigits = run.Count(char.IsAsciiDigit);
        if (runDigits >= IdentityLengthDigits) return IsDatedValues(run, followedByMeasure);

        // Rule 0, a count and a decimal price separated by a comma and a space ("KUTU-40, 1.250,50 TL"): judged as two values,
        // only in this exact shape and below an identity length. Any other comma-separated run is judged whole.
        var parts = run.Split(", ", StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2
            && parts[0].Trim() is { Length: > 0 and <= ShortCountMaximumDigits } count && count.All(char.IsAsciiDigit)
            && DecimalAmountPattern().IsMatch(parts[1].Trim()))
            return true;

        return IsBenignRunPart(run, followedByMeasure);
    }

    /// <summary>At least three groups, each a formatted amount (thousands dots and/or a decimal part).</summary>
    internal static bool IsMeasuredAmountList(string run)
    {
        var groups = run.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(token => token.Trim(',', ';')).ToArray();
        return groups.Length >= PriceListMinimumAmounts && groups.All(group => FormattedAmountPattern().IsMatch(group));
    }

    /// <summary>
    /// Rule H's exception, for runs of ten or more digits: at least one calendar date (four-digit year in the business
    /// range), and the other groups are either none ("15.01.2027 15.02.2027"), one group shorter than a contact number
    /// ("15.01.2027 12500 adet"), or formatted amounts followed by a unit or currency word whose digits together stay below
    /// an identity length ("15.01.2027 1.250.000,00 TL", "15.01.2027 1.250 2.500 adet"), or that form Sinan's list of three
    /// or more amounts (rule A).
    /// </summary>
    private static bool IsDatedValues(string run, bool followedByMeasure)
    {
        var groups = run.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.Trim(',', ';'))
            .Where(token => token.Any(char.IsAsciiDigit))
            .ToArray();
        // One clock time right after a date belongs to the date ("15.01.2027 08:30 100 adet", "15.01.2027 08:30, 1.250
        // adet"), but its digits still count toward the length of the other values: with the clock they stay below an
        // identity length (a clock glued to more digits by punctuation is no clock, see SplitOtherSeparators).
        var exemptClock = -1;
        for (var index = 1; index < groups.Length && exemptClock < 0; index++)
            if (TimeOfDayPattern().IsMatch(groups[index]) && IsCalendarDate(groups[index - 1], strict: true))
                exemptClock = index;
        var others = groups.Where((token, index) => index != exemptClock && !IsCalendarDate(token, strict: true)).ToArray();
        if (others.Length + (exemptClock >= 0 ? 1 : 0) == groups.Length) return false;
        if (others.Length == 0) return true;
        var clockDigits = exemptClock >= 0 ? groups[exemptClock].Count(char.IsAsciiDigit) : 0;
        if (others.Length == 1 && others[0].Count(char.IsAsciiDigit) is var single
            && single < ContactNumberMinimumDigits && single + clockDigits < IdentityLengthDigits) return true;
        if (!followedByMeasure || !others.All(token => FormattedAmountPattern().IsMatch(token))) return false;
        // Below an identity length all together (the exempt clock included), or Sinan's list form (three or more
        // amounts, rule A); two dated amounts reaching an identity length stay a number, as they do without the date.
        return others.Sum(token => token.Count(char.IsAsciiDigit)) + clockDigits < IdentityLengthDigits
            || others.Length >= PriceListMinimumAmounts;
    }

    /// <summary>True when a unit or currency word (or a masked closed value) follows position <paramref name="end"/>.</summary>
    internal static bool FollowedByMeasure(string text, int end)
    {
        if (end >= text.Length) return false;
        var window = AiTurkishTextV1.Fold(text.Substring(end, Math.Min(MeasureLookaheadCharacters, text.Length - end)));
        return MeasureWordPattern().IsMatch(window);
    }

    private static bool IsBenignRunPart(string run, bool followedByMeasure)
    {
        var trimmed = run.Trim(RunEdgeCharacters);
        var digits = trimmed.Count(char.IsAsciiDigit);
        // Rule 1.
        if (digits < ContactNumberMinimumDigits) return true;
        if (IsBenignToken(trimmed)) return true;
        var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2) return false;
        var consecutivePlainDigits = 0;
        var plainGroups = 0;
        var plainDigits = 0;
        var amountDigits = 0;
        var calendarDates = 0;
        var decimalAmountsOnly = true;
        var properAmountsOnly = true;
        var amountTokens = 0;
        var timeDigits = 0;
        var timeTokens = 0;
        var exemptClockTimes = 0;
        var previousWasCalendarDate = false;
        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index];
            var afterDate = previousWasCalendarDate;
            previousWasCalendarDate = false;
            if (token.All(char.IsAsciiDigit))
            {
                if (token.Length > 1 && token[0] == '0') return false;
                plainGroups++;
                plainDigits += token.Length;
                consecutivePlainDigits += token.Length;
                if (consecutivePlainDigits >= ContactNumberMinimumDigits) return false;
                continue;
            }

            consecutivePlainDigits = 0;
            // A clock time may close a comma list ("08:30, 1.250 adet"); only its own digits count.
            if (TimeOfDayPattern().IsMatch(token.TrimEnd(',', ';')))
            {
                CountClockTime(token.Count(char.IsAsciiDigit), afterDate);
                continue;
            }

            if (!IsFormattedValue(token)) return false;
            // Only a real calendar date stays out of the count; anything else formatted counts toward a number length.
            if (IsCalendarDate(token, strict: false))
            {
                calendarDates++;
                previousWasCalendarDate = true;
                continue;
            }

            amountTokens++;
            amountDigits += token.Count(char.IsAsciiDigit);
            if (!DecimalAmountPattern().IsMatch(token)) decimalAmountsOnly = false;
            if (!FormattedAmountPattern().IsMatch(token)) properAmountsOnly = false;
        }

        // A clock time is exempt only once, right after a calendar date ("15.01.2027 08.30"); any other clock-shaped
        // group counts like an amount.
        if (timeTokens > 0)
        {
            amountDigits += timeDigits;
            amountTokens += timeTokens;
            decimalAmountsOnly = false;
        }

        void CountClockTime(int clockDigits, bool rightAfterDate)
        {
            if (rightAfterDate && exemptClockTimes == 0)
            {
                exemptClockTimes++;
                return;
            }

            timeDigits += clockDigits;
            timeTokens++;
        }

        // Rule 3, formatted groups only: below a contact length; or a price list of at least three comma-decimal amounts
        // below an identity length; or at least two properly written amounts followed by a unit or currency word.
        if (plainGroups == 0)
            return amountDigits < ContactNumberMinimumDigits
                || (decimalAmountsOnly && amountTokens >= PriceListMinimumAmounts)
                || (followedByMeasure && properAmountsOnly && amountTokens >= MeasuredListMinimumAmounts);
        // Rule 4: a date and one count written next to it ("15.01.2027 100 adet", "2027-01-15 1250").
        if (calendarDates > 0 && amountDigits == 0 && plainGroups == 1
            && plainDigits <= (followedByMeasure ? DateMeasuredCountMaximumDigits : DateCountMaximumDigits))
            return true;
        // (Rule 5 is rule H: runs of ten or more digits never reach this method.)
        // Rule 6: one short count written after a date or an amount ("12.01.2027 5", "1.250,00 3"). A number's prefix
        // comes first, so a short plain group in front is not exempt.
        if (plainGroups == 1 && plainDigits <= ShortCountMaximumDigits && tokens[^1].All(char.IsAsciiDigit)) return true;
        // Rule 7: otherwise plain groups mixed with formatted ones reaching a contact length are a number.
        return plainDigits + amountDigits < ContactNumberMinimumDigits;
    }

    /// <summary>
    /// A date shape whose day and month are in range and whose year has two or four digits. Strict (a run that reaches an
    /// identity length): only a four-digit year in the business range counts, so a number cannot pass as a date.
    /// </summary>
    private static bool IsCalendarDate(string token, bool strict)
    {
        if (!DateShapePattern().IsMatch(token)) return false;
        var parts = token.Split(['.', '/', '-']);
        if (parts.Length != 3) return false;
        var yearFirst = parts[0].Length == 4;
        var year = yearFirst ? parts[0] : parts[2];
        if (year.Length is not (2 or 4)) return false;
        if (strict && (year.Length != 4
            || int.Parse(year, CultureInfo.InvariantCulture) is < CalendarYearMinimum or > CalendarYearMaximum))
            return false;
        var day = int.Parse(yearFirst ? parts[2] : parts[0], CultureInfo.InvariantCulture);
        var month = int.Parse(parts[1], CultureInfo.InvariantCulture);
        return day is >= 1 and <= 31 && month is >= 1 and <= 12;
    }

    /// <summary>A date, or an amount written with a thousands separator or a decimal part (never an identity length).</summary>
    private static bool IsFormattedValue(string token) =>
        token.Count(char.IsAsciiDigit) < IdentityLengthDigits
        && (DateShapePattern().IsMatch(token)
            || (AmountShapePattern().IsMatch(token) && token.IndexOfAny(['.', ',', ' ']) > 0
                && !(token.Length > 1 && token[0] == '0' && char.IsAsciiDigit(token[1]))));

    private static bool IsBenignToken(string token)
    {
        var digits = token.Count(char.IsAsciiDigit);
        if (digits >= IdentityLengthDigits) return false;
        if (DateShapePattern().IsMatch(token)) return true;
        var leadingZero = token.Length > 1 && token[0] == '0' && char.IsAsciiDigit(token[1]);
        return !leadingZero && AmountShapePattern().IsMatch(token);
    }

    /// <summary>Replaces every match of <paramref name="pattern"/> found on the folded text at the same place in the original.</summary>
    internal static string ReplaceOnFolded(string text, Regex pattern, Func<string, string> token)
    {
        var folded = AiTurkishTextV1.Fold(text);
        var matches = pattern.Matches(folded);
        if (matches.Count == 0) return text;
        var builder = new StringBuilder();
        var position = 0;
        foreach (Match match in matches)
        {
            if (match.Length == 0) continue;
            builder.Append(text, position, match.Index - position);
            builder.Append(token(text.Substring(match.Index, match.Length)));
            position = match.Index + match.Length;
        }

        builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }

    /// <summary>
    /// Masks honorific forms and every common given name in any letter case, together with the word that follows it
    /// (a surname, also in any case). A false hit only masks more.
    /// </summary>
    internal static string MaskNameShapes(string text, Func<string, string> token)
    {
        var result = ReplaceOnFolded(text, HonorificPattern(), token);
        var spans = GivenNameSpans(result);
        if (spans.Count == 0) return result;
        var builder = new StringBuilder();
        var position = 0;
        foreach (var (start, length) in spans)
        {
            builder.Append(result, position, start - position);
            builder.Append(token(result.Substring(start, length)));
            position = start + length;
        }

        builder.Append(result, position, result.Length - position);
        return builder.ToString();
    }

    /// <summary>Turkish case and possessive endings written without an apostrophe ("Ahmetle", "Ayşe'ye").</summary>
    private static readonly string[] NameSuffixes =
    [
        "le", "la", "yle", "yla", "e", "a", "ye", "ya", "i", "u", "yi", "yu", "in", "un", "nin", "nun", "de", "da", "te", "ta",
        "den", "dan", "ten", "tan", "ler", "lar", "ciler", "cilar", "ci", "cu", "gil", "giller",
    ];

    private static bool IsGivenName(string foldedWord)
    {
        if (FoldedGivenNames.Contains(foldedWord)) return true;
        foreach (var suffix in NameSuffixes)
        {
            if (foldedWord.Length > suffix.Length && foldedWord.EndsWith(suffix, StringComparison.Ordinal)
                && FoldedGivenNames.Contains(foldedWord[..^suffix.Length]))
                return true;
        }

        return false;
    }

    private static List<(int Start, int Length)> GivenNameSpans(string text)
    {
        // Tokens become opaque non-space placeholders: a span never reaches across an issued token (no token in a token).
        var folded = AiTurkishTextV1.Fold(TokenPattern().Replace(text, match => new string('#', match.Length)));
        var words = WordPattern().Matches(folded).ToArray();
        var spans = new List<(int, int)>();
        for (var index = 0; index < words.Length; index++)
        {
            if (!IsGivenName(words[index].Value)) continue;
            var start = words[index].Index;
            var end = start + words[index].Length;
            // A given name takes the following word (surname) with it; a second given name ("Mehmet Ali") takes one more.
            var taken = 0;
            while (index + 1 < words.Length && taken < 2 && IsNameGap(folded[end..words[index + 1].Index]))
            {
                var nextIsGiven = IsGivenName(words[index + 1].Value);
                end = words[index + 1].Index + words[index + 1].Length;
                index++;
                taken++;
                if (!nextIsGiven) break;
            }

            spans.Add((start, end - start));
        }

        return spans;
    }

    private static bool IsNameGap(string gap) =>
        gap.Length > 0 && gap.All(character => char.IsWhiteSpace(character) || character is '-' or '\'' or '\u2019');

    private static bool HasNameShape(string text) =>
        HonorificPattern().IsMatch(AiTurkishTextV1.Fold(text)) || GivenNameSpans(text).Count > 0;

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
/// original), so a term found in folded text is replaced at the same place in the original text.
/// </summary>
public static class AiTurkishTextV1
{
    /// <summary>Dictionary terms shorter than this are ignored: a two-letter "name" would mask ordinary words.</summary>
    public const int MinimumDictionaryTermLength = 3;

    private static readonly string[] LegalSuffixes =
    [
        "a.ş.", "a.s.", "aş", "as", "anonim şirketi", "ltd. şti.", "ltd.şti.", "ltd şti", "ltd.", "ltd", "limited şirketi",
        "limited", "şti.", "sti.", "şti", "san. ve tic.", "san. tic.", "tic. ve san.", "sanayi ve ticaret", "sanayi", "ticaret",
        "tic.", "tic", "san.", "san", "ve", "ith. ihr.", "ithalat ihracat", "paz.", "pazarlama", "inş.", "inşaat", "ltd.şti",
    ];

    /// <summary>
    /// Compatibility normalization (NFKC) and removal of invisible format characters (zero-width and direction marks),
    /// so a value cannot hide behind lookalike or invisible characters. Applied before every detection and masking.
    /// </summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var composed = text.Normalize(NormalizationForm.FormKC);
        var builder = new StringBuilder(composed.Length);
        foreach (var rune in composed.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            // Format characters hide what is around them; private-use characters are reserved for internal markers.
            if (category is UnicodeCategory.Format or UnicodeCategory.PrivateUse) continue;
            // A combining mark or variation selector that does not sit on a letter only hides what is around it.
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
                && (builder.Length == 0 || !char.IsLetter(builder[^1])))
                continue;
            // Decimal digits of every script, supplementary planes included, leave as ASCII digits.
            if (category == UnicodeCategory.DecimalDigitNumber && !(rune.IsAscii && Rune.IsDigit(rune)))
            {
                builder.Append((char)('0' + (int)Rune.GetNumericValue(rune)));
                continue;
            }

            builder.Append(rune.ToString());
        }

        return builder.ToString();
    }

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

    /// <summary>
    /// The folded title and its shorter forms: legal-form and trade suffixes are stripped repeatedly ("… San. ve Tic.
    /// Ltd. Şti." → "…"), each form kept while it still has two words.
    /// </summary>
    public static IReadOnlyList<string> TitleAliases(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var folded = Regex.Replace(Fold(Normalize(title).Trim()), @"\s+", " ");
        var aliases = new List<string> { folded };
        var suffixes = LegalSuffixes.Select(Fold).OrderByDescending(suffix => suffix.Length).ToArray();
        var current = folded;
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var suffix in suffixes)
            {
                if (!current.EndsWith(" " + suffix, StringComparison.Ordinal)) continue;
                var shorter = current[..^(suffix.Length + 1)].TrimEnd(' ', ',', '.');
                if (shorter.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 2 || shorter.Length < MinimumDictionaryTermLength) break;
                aliases.Add(shorter);
                current = shorter;
                changed = true;
                break;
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

    /// <summary>Turkish endings written straight onto a name or title ("…yla", "…'nin" without the apostrophe).</summary>
    private static readonly HashSet<string> TermSuffixes = new(StringComparer.Ordinal)
    {
        "le", "la", "yle", "yla", "e", "a", "ye", "ya", "i", "u", "yi", "yu", "in", "un", "nin", "nun", "de", "da", "te", "ta",
        "den", "dan", "ten", "tan", "ler", "lar", "dir", "dur", "tir", "tur",
    };

    private static bool IsSuffixOnly(string folded, int start)
    {
        var end = start;
        while (end < folded.Length && char.IsLetter(folded[end])) end++;
        return (end == folded.Length || !char.IsLetterOrDigit(folded[end])) && TermSuffixes.Contains(folded[start..end]);
    }

    private static int IndexOfTerm(string folded, string term, int start)
    {
        var index = start;
        while ((index = folded.IndexOf(term, index, StringComparison.Ordinal)) >= 0)
        {
            var before = index == 0 || !char.IsLetterOrDigit(folded[index - 1]);
            var end = index + term.Length;
            var after = end >= folded.Length || !char.IsLetterOrDigit(folded[end]) || IsSuffixOnly(folded, end);
            if (before && after) return index;
            index++;
        }

        return -1;
    }
}

using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Application;

/// <summary>One approved, immutable unit-profile version and the decision it comes from.</summary>
public sealed record ApprovedUnitProfileEntry(
    Guid CompanyId,
    Guid UnitId,
    string UnitCode,
    string DimensionCode,
    bool IsKilogram,
    Guid ProfileId,
    long Version,
    int Scale,
    bool IsActive,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveThrough,
    string Source);

/// <summary>
/// The approved unit profiles, as versioned, reviewed source data (T02-a).
/// <para>
/// <b>Why source data and not a table:</b> the approved profiles are fixed and nothing may edit them
/// at runtime — a new approval is a new version, reviewed like code. Keeping it here means no
/// migration, no seed write, no DbContext and no host change, and every value is visible in the
/// diff that introduces it. When profiles become user-maintained, a persistent provider replaces
/// this class behind the same port.
/// </para>
/// <para>
/// A malformed catalog is refused as a whole with <c>settings_profile_invalid</c>: an empty
/// identity, blank code or dimension, a negative scale, a non-positive version, a window that
/// ends before it starts, a repeated (company, unit, version) or two versions of one unit whose
/// windows overlap. Nothing is repaired or skipped.
/// </para>
/// </summary>
public sealed class ApprovedUnitProfileCatalog
{
    /// <summary>GDC, Göymen Demir Çelik — the permanent company identity pinned by the
    /// Organization seed and its <c>AddCompanyFiscalRuntimeSeed</c> migration guard.</summary>
    public static readonly Guid GdcCompanyId = Guid.Parse("10000000-0000-0000-0000-000000000001");

    /// <summary>GSP — the permanent company identity pinned by the same Organization seed migration.</summary>
    public static readonly Guid GspCompanyId = Guid.Parse("10000000-0000-0000-0000-000000000002");

    /// <summary>GIN — the permanent company identity pinned by the same Organization seed migration.
    /// It stays invoice-closed (DEC-ORG-005); a unit profile does not change that.</summary>
    public static readonly Guid GinCompanyId = Guid.Parse("10000000-0000-0000-0000-000000000003");

    /// <summary>KLN-D119: a piece count is a whole number, so the piece profile carries no decimals.</summary>
    public const int PieceScale = 0;

    /// <summary>
    /// GDC kg, version 1. Values and sources:
    /// <list type="bullet">
    /// <item>company GDC and unit kg: Ö1 (GDC band/coil, kg→kg) and Ö2 "first acceptance
    /// profile GDC/TRY", Sinan's decisions of 2026-09-18 (#66 5722637822; #275
    /// <c>docs/decisions/SINAN_KARARLARI_2026-09-18_O1_O8_VE_SON_ASAMA.md</c>);</item>
    /// <item>dimension <c>weight</c>: Master §28.1, "Boyut: Ağırlık → iç birim: kg";</item>
    /// <item>scale 3: Ö2, "kg ... en fazla 3 ondalık";</item>
    /// <item>effective from 2026-09-18 with no end: Ö2, "profil onaydan itibaren sürümlü,
    /// bitişsizse açıkça süresiz" — the approval is that decision's date;</item>
    /// <item>profile id and version: technical, the implementer's work (Ö2); UUIDv5 name
    /// "unit-profile:10000000-0000-0000-0000-000000000001:kg:v1" in the namespace documented on
    /// <see cref="SettingsUnitIdentitiesV1"/>.</item>
    /// </list>
    /// No rounding method is implied: Ö2 leaves the final commercial rounding open.
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GdcKilogramV1 = new(
        GdcCompanyId,
        SettingsUnitIdentitiesV1.Kilogram,
        UnitCode: "kg",
        DimensionCode: "weight",
        IsKilogram: true,
        ProfileId: Guid.Parse("4a790fdc-2a6b-5126-835f-d3a13d28b71c"),
        Version: 1,
        Scale: 3,
        IsActive: true,
        EffectiveFrom: new DateOnly(2026, 9, 18),
        EffectiveThrough: null,
        Source: "Sinan Ö1/Ö2 2026-09-18 (#66 5722637822); Master §28.1");

    /// <summary>
    /// GSP kg, version 1: the same kg profile as GDC (dimension weight, scale 3), as its own
    /// per-company version. SAT-D18 (Sinan, 2026-10-26,
    /// <c>docs/decisions/SINAN_KARARLARI_2026-10-26_SATIS_EK.md</c>); effective from that date with no
    /// end. Profile id: UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000002:kg:v1".
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GspKilogramV1 = GdcKilogramV1 with
    {
        CompanyId = GspCompanyId,
        ProfileId = Guid.Parse("0002612c-0804-5b12-a3bc-d94d1e84f25a"),
        EffectiveFrom = new DateOnly(2026, 10, 26),
        Source = "SAT-D18 (SINAN_KARARLARI_2026-10-26_SATIS_EK.md); values Sinan Ö1/Ö2 2026-09-18; Master §28.1",
    };

    /// <summary>
    /// GIN kg, version 1: as <see cref="GspKilogramV1"/> (SAT-D18). GIN stays invoice-closed
    /// (DEC-ORG-005). Profile id: UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000003:kg:v1".
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GinKilogramV1 = GdcKilogramV1 with
    {
        CompanyId = GinCompanyId,
        ProfileId = Guid.Parse("220904ee-a6ff-5cc4-9169-336c66328cd5"),
        EffectiveFrom = new DateOnly(2026, 10, 26),
        Source = "SAT-D18 (SINAN_KARARLARI_2026-10-26_SATIS_EK.md); values Sinan Ö1/Ö2 2026-09-18; Master §28.1",
    };

    /// <summary>
    /// GDC piece (adet), version 1 (AK-1). Values and sources:
    /// <list type="bullet">
    /// <item>unit piece: SAT-D434/SAT-D435 and KLN-D119 (Sinan, 2026-11-21,
    /// <c>docs/decisions/SINAN_KARARLARI_2026-11-21_TREN_KAPANIS.md</c>, answers 19 and 25): goods are sold and bought by
    /// the piece and the stock label carries a piece count; the identity, code <c>adet</c> and dimension <c>count</c> are
    /// the existing standard identity (ALS-D43/D51, <see cref="SettingsUnitIdentitiesV1.Piece"/>);</item>
    /// <item>scale 0 (<see cref="PieceScale"/>): a piece count is a whole number (KLN-D119 "etiket adet + kg");</item>
    /// <item>effective from that decision's date with no end;</item>
    /// <item>profile id: UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000001:piece:v1" in the namespace documented on
    /// <see cref="SettingsUnitIdentitiesV1"/>.</item>
    /// </list>
    /// A profile only lets the company use the unit; every module still refuses what it does not support yet (purchase and
    /// loading lines stay kilogram-only until AK-3/AK-4). Metre is not opened here.
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GdcPieceV1 = new(
        GdcCompanyId,
        SettingsUnitIdentitiesV1.Piece,
        UnitCode: "adet",
        DimensionCode: "count",
        IsKilogram: false,
        ProfileId: Guid.Parse("a2d30cad-e3ac-5484-adbc-d56daa5304f6"),
        Version: 1,
        Scale: PieceScale,
        IsActive: true,
        EffectiveFrom: new DateOnly(2026, 11, 21),
        EffectiveThrough: null,
        Source: "SAT-D434/SAT-D435, KLN-D119 (SINAN_KARARLARI_2026-11-21_TREN_KAPANIS.md); identity ALS-D43/D51");

    /// <summary>GSP piece, version 1: as <see cref="GdcPieceV1"/>. UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000002:piece:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GspPieceV1 = GdcPieceV1 with
    {
        CompanyId = GspCompanyId,
        ProfileId = Guid.Parse("0e1c5ef9-2882-5f3e-af45-21ce4f1e5fad"),
    };

    /// <summary>GIN piece, version 1: as <see cref="GdcPieceV1"/>; GIN stays invoice-closed (DEC-ORG-005).
    /// UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000003:piece:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GinPieceV1 = GdcPieceV1 with
    {
        CompanyId = GinCompanyId,
        ProfileId = Guid.Parse("5ba81ac9-9bea-587b-afbd-d407f541fdc1"),
    };

    /// <summary>KIM-D125 / SINAN-CEVAP 2026-12-09: a trip count is a whole number, so the sefer profile carries no decimals.</summary>
    public const int TripScale = 0;

    /// <summary>
    /// GDC sefer (trip), version 1. SINAN-CEVAP 2026-12-09 on Issue #1189 ("'Sefer' birimi: Evet, eklensin": tam sayı,
    /// kg dönüşümü yok, şirket birim profilinde açık; KIM-D67, KIM-D108, KIM-D125). Scale 0 (<see cref="TripScale"/>);
    /// not kilogram, and the physical-unit semantics give it no kilogram factor. Profile id: UUIDv5 name
    /// "unit-profile:10000000-0000-0000-0000-000000000001:trip:v1".
    /// Uygulama ayrıntısı (geri alınabilir): the profile is opened for GDC, GSP and GIN alike (as the piece profile)
    /// and effective from the answer's date with no end; the decision says "şirket birim profilinde açık" without
    /// naming companies or a date.
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GdcTripV1 = new(
        GdcCompanyId,
        SettingsUnitIdentitiesV1.Trip,
        UnitCode: "sefer",
        DimensionCode: "count",
        IsKilogram: false,
        ProfileId: Guid.Parse("78f03f9e-2b7e-5422-87c8-c52486299a9b"),
        Version: 1,
        Scale: TripScale,
        IsActive: true,
        EffectiveFrom: new DateOnly(2026, 12, 9),
        EffectiveThrough: null,
        Source: "SINAN-CEVAP 2026-12-09 (Issue #1189; KIM-D67, KIM-D108, KIM-D125)");

    /// <summary>GSP sefer, version 1: as <see cref="GdcTripV1"/>. UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000002:trip:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GspTripV1 = GdcTripV1 with
    {
        CompanyId = GspCompanyId,
        ProfileId = Guid.Parse("ced15539-e6b0-5b34-8c1a-0e06338f18ab"),
    };

    /// <summary>GIN sefer, version 1: as <see cref="GdcTripV1"/>; GIN stays invoice-closed (DEC-ORG-005).
    /// UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000003:trip:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GinTripV1 = GdcTripV1 with
    {
        CompanyId = GinCompanyId,
        ProfileId = Guid.Parse("135e7965-ed1b-5aa4-b4c5-7e787f240ce8"),
    };

    /// <summary>SINAN-CEVAP 2026-12-09 (Issue #1189 7564357876): an hour (saat) carries two decimals.</summary>
    public const int HourScale = 2;

    /// <summary>
    /// SINAN-CEVAP 2026-12-09 (Issue #1189 7564357876): a tonne (ton) carries three decimals, i.e. kilogram precision
    /// (0.001 t = 1 kg under the unchanged Master §28.1 factor of 1000 kg per tonne in
    /// <see cref="ApprovedSettingsPhysicalUnitSemanticsV1"/>).
    /// </summary>
    public const int TonneScale = 3;

    /// <summary>
    /// GDC saat (hour), version 1. SINAN-CEVAP 2026-12-09 on Issue #1189 (7564357876, continuing 7560369948; KIM-D67,
    /// KIM-D108, KIM-D125): 'saat' is opened in the unit profiles of all three companies with two decimals
    /// (<see cref="HourScale"/>), the same way as sefer. The identity is the existing standard <c>saat</c>/<c>time</c>
    /// (<see cref="SettingsUnitIdentitiesV1.Hour"/>); not kilogram, no time or billing conversion is implied, and Product
    /// never treats it as physical stock. Profile id: UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000001:hour:v1".
    /// Uygulama ayrıntısı (geri alınabilir): effective from the answer's date with no end.
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GdcHourV1 = new(
        GdcCompanyId,
        SettingsUnitIdentitiesV1.Hour,
        UnitCode: "saat",
        DimensionCode: "time",
        IsKilogram: false,
        ProfileId: Guid.Parse("3ce536a1-f870-568b-a59b-2f468fa80c2f"),
        Version: 1,
        Scale: HourScale,
        IsActive: true,
        EffectiveFrom: new DateOnly(2026, 12, 9),
        EffectiveThrough: null,
        Source: "SINAN-CEVAP 2026-12-09 (Issue #1189 7564357876; KIM-D67, KIM-D108, KIM-D125)");

    /// <summary>GSP saat, version 1: as <see cref="GdcHourV1"/>. UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000002:hour:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GspHourV1 = GdcHourV1 with
    {
        CompanyId = GspCompanyId,
        ProfileId = Guid.Parse("2a799200-f9bc-5b80-9011-c4239e2daa26"),
    };

    /// <summary>GIN saat, version 1: as <see cref="GdcHourV1"/>; GIN stays invoice-closed (DEC-ORG-005).
    /// UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000003:hour:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GinHourV1 = GdcHourV1 with
    {
        CompanyId = GinCompanyId,
        ProfileId = Guid.Parse("2615bf75-fb76-5250-8d09-f839ed21478a"),
    };

    /// <summary>
    /// GDC ton (tonne), version 1. SINAN-CEVAP 2026-12-09 on Issue #1189 (7564357876; KIM-D67, KIM-D108, KIM-D125): 'ton'
    /// is opened in the unit profiles of all three companies with three decimals (<see cref="TonneScale"/>, kilogram
    /// precision). The identity is the existing standard <c>t</c>/<c>weight</c> (<see cref="SettingsUnitIdentitiesV1.Tonne"/>,
    /// Master §28.1); it is not the kilogram unit itself, and its kilogram factor (1000) stays in the physical-unit semantics,
    /// unchanged. Profile id: UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000001:tonne:v1".
    /// Uygulama ayrıntısı (geri alınabilir): effective from the answer's date with no end.
    /// </summary>
    public static readonly ApprovedUnitProfileEntry GdcTonneV1 = new(
        GdcCompanyId,
        SettingsUnitIdentitiesV1.Tonne,
        UnitCode: "t",
        DimensionCode: "weight",
        IsKilogram: false,
        ProfileId: Guid.Parse("1b58f077-e4a8-5140-9198-9f06cc2ddd4e"),
        Version: 1,
        Scale: TonneScale,
        IsActive: true,
        EffectiveFrom: new DateOnly(2026, 12, 9),
        EffectiveThrough: null,
        Source: "SINAN-CEVAP 2026-12-09 (Issue #1189 7564357876; KIM-D67, KIM-D108, KIM-D125); identity Master §28.1");

    /// <summary>GSP ton, version 1: as <see cref="GdcTonneV1"/>. UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000002:tonne:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GspTonneV1 = GdcTonneV1 with
    {
        CompanyId = GspCompanyId,
        ProfileId = Guid.Parse("9383fccf-8395-5cde-bbb2-f1ff49a1da80"),
    };

    /// <summary>GIN ton, version 1: as <see cref="GdcTonneV1"/>; GIN stays invoice-closed (DEC-ORG-005).
    /// UUIDv5 name "unit-profile:10000000-0000-0000-0000-000000000003:tonne:v1".</summary>
    public static readonly ApprovedUnitProfileEntry GinTonneV1 = GdcTonneV1 with
    {
        CompanyId = GinCompanyId,
        ProfileId = Guid.Parse("e108fbff-566a-526a-85bd-f7648135ddba"),
    };

    public static ApprovedUnitProfileCatalog Approved { get; } = new(
        [GdcKilogramV1, GspKilogramV1, GinKilogramV1, GdcPieceV1, GspPieceV1, GinPieceV1, GdcTripV1, GspTripV1, GinTripV1,
            GdcHourV1, GspHourV1, GinHourV1, GdcTonneV1, GspTonneV1, GinTonneV1]);

    private readonly IReadOnlyDictionary<(Guid CompanyId, Guid UnitId), ApprovedUnitProfileEntry[]> _versions;
    private readonly IReadOnlySet<Guid> _companies;

    /// <summary>
    /// Internal on purpose (FİNANS #279 P3-1): the approved data is <see cref="Approved"/>, built
    /// from reviewed source; a catalog of other entries exists only in Settings' own tests.
    /// </summary>
    internal ApprovedUnitProfileCatalog(IEnumerable<ApprovedUnitProfileEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var all = entries.ToArray();
        if (all.Any(entry => entry is null
                || entry.CompanyId == Guid.Empty || entry.UnitId == Guid.Empty || entry.ProfileId == Guid.Empty
                || string.IsNullOrWhiteSpace(entry.UnitCode) || string.IsNullOrWhiteSpace(entry.DimensionCode)
                || string.IsNullOrWhiteSpace(entry.Source)
                || entry.Scale < 0 || entry.Version <= 0
                || entry.EffectiveThrough is DateOnly through && through < entry.EffectiveFrom))
        {
            throw Invalid();
        }

        var versions = new Dictionary<(Guid, Guid), ApprovedUnitProfileEntry[]>();
        foreach (var unit in all.GroupBy(entry => (entry.CompanyId, entry.UnitId)))
        {
            var ordered = unit.OrderBy(entry => entry.EffectiveFrom).ToArray();
            if (ordered.Select(entry => entry.Version).Distinct().Count() != ordered.Length)
            {
                throw Invalid();
            }

            for (var index = 1; index < ordered.Length; index++)
            {
                // The earlier version must close before the later one opens.
                if (ordered[index - 1].EffectiveThrough is not DateOnly previousEnd
                    || previousEnd >= ordered[index].EffectiveFrom)
                {
                    throw Invalid();
                }
            }

            versions[unit.Key] = ordered;
        }

        _versions = versions;
        _companies = all.Select(entry => entry.CompanyId).ToHashSet();
    }

    public IReadOnlyCollection<ApprovedUnitProfileEntry> Entries =>
        _versions.Values.SelectMany(unit => unit).ToArray();

    /// <summary>Whether any profile is approved for the company at all.</summary>
    public bool Serves(Guid companyId) => _companies.Contains(companyId);

    /// <summary>
    /// The version in force on <paramref name="effectiveOn"/>, or — when the date falls outside
    /// every window — the version nearest before it (or the first one), returned with its REAL
    /// window so the consumer's own date check rejects it. Null only when the company has no
    /// profile for the unit.
    /// </summary>
    // Deliberately not named after EF's primary-key lookup: the platform guard forbids that
    // member name in runtime source because the EF call bypasses query filters, and this
    // in-memory lookup must not read like one.
    public ApprovedUnitProfileEntry? VersionFor(Guid companyId, Guid unitId, DateOnly effectiveOn)
    {
        if (!_versions.TryGetValue((companyId, unitId), out var ordered))
        {
            return null;
        }

        return ordered.LastOrDefault(entry => entry.EffectiveFrom <= effectiveOn) ?? ordered[0];
    }

    private static SettingsPrerequisiteException Invalid() => new("settings_profile_invalid");
}

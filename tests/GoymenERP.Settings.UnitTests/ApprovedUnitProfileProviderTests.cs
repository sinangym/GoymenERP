using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Settings.UnitTests;

/// <summary>
/// T02-a: the real unit-profile provider for the one approved profile, GDC kg (Sinan's Ö1/Ö2,
/// #66 5722637822). Every value asserted here is traced to a source in
/// <see cref="ApprovedUnitProfileCatalog.GdcKilogramV1"/>; nothing is a fixture posing as data.
/// </summary>
public sealed class ApprovedUnitProfileProviderTests
{
    private static readonly Guid Gdc = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Gsp = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Kg = Guid.Parse("c5ef643e-a6e8-51f3-89f2-8e68b00cb983");
    private static readonly Guid Piece = Guid.Parse("5e0cbe45-61cc-541a-834a-366355de36e5");
    private static readonly DateOnly Approval = new(2026, 9, 18);

    [Fact]
    public async Task GDC_kilogram_on_the_approval_date_is_the_exact_approved_profile()
    {
        var profile = await Provider(Gdc).GetUnitProfileAsync(Kg, Approval);

        Assert.Equal(Gdc, profile.CompanyId);
        Assert.Equal(Kg, profile.UnitId);
        Assert.Equal("kg", profile.UnitCode);
        Assert.Equal("weight", profile.DimensionCode);
        Assert.True(profile.IsKilogram);
        Assert.Equal(new ProfileVersionV1(Guid.Parse("4a790fdc-2a6b-5126-835f-d3a13d28b71c"), 1), profile.Profile);
        Assert.Equal(3, profile.Scale);
        Assert.True(profile.IsActive);
        Assert.Equal(Approval, profile.EffectiveFrom);
        // Ö2: no end date means explicitly open-ended, not "unknown".
        Assert.Null(profile.EffectiveThrough);
    }

    [Theory]
    [InlineData("2026-09-19")]
    [InlineData("2027-01-01")]
    [InlineData("2099-12-31")]
    public async Task The_open_ended_version_answers_every_later_date(string date)
    {
        var profile = await Provider(Gdc).GetUnitProfileAsync(Kg, DateOnly.Parse(date));

        Assert.Equal(1, profile.Profile.Version);
        Assert.Null(profile.EffectiveThrough);
    }

    [Fact]
    public async Task A_date_before_approval_gets_the_real_window_not_a_backdated_one()
    {
        var dayBefore = Approval.AddDays(-1);

        var profile = await Provider(Gdc).GetUnitProfileAsync(Kg, dayBefore);

        // The version is served with its true start, so a consumer's date check (required by the
        // port) rejects it. The provider never widens a window to fit the question.
        Assert.Equal(Approval, profile.EffectiveFrom);
        Assert.True(dayBefore < profile.EffectiveFrom);
    }

    [Fact]
    public async Task The_identity_is_the_documented_Settings_unit_identity()
    {
        Assert.Equal(Kg, SettingsUnitIdentitiesV1.Kilogram);
        Assert.Equal(Gdc, ApprovedUnitProfileCatalog.GdcCompanyId);
        Assert.Equal(Kg, (await Provider(Gdc).GetUnitProfileAsync(SettingsUnitIdentitiesV1.Kilogram, Approval)).UnitId);
    }

    [Fact]
    public async Task Sefer_is_a_whole_number_profile_of_every_company_with_no_kilogram_conversion()
    {
        // SINAN-CEVAP 2026-12-09 (Issue #1189): tam sayı, kg dönüşümü yok, şirket birim profilinde açık.
        foreach (var company in new[] { Gdc, Gsp, ApprovedUnitProfileCatalog.GinCompanyId })
        {
            var profile = ApprovedUnitProfileCatalog.Approved.VersionFor(company, SettingsUnitIdentitiesV1.Trip, new DateOnly(2026, 12, 10));
            Assert.NotNull(profile);
            Assert.Equal((0, false, true, "count"), (profile!.Scale, profile.IsKilogram, profile.IsActive, profile.DimensionCode));
        }

        var semantics = await new ApprovedSettingsPhysicalUnitSemanticsV1(new ApprovedSettingsUnitIdentityCatalog())
            .ReadAsync(SettingsUnitIdentitiesV1.Trip);
        Assert.Equal(SettingsPhysicalUnitStatusV1.Unavailable, semantics.Status);
        Assert.Null(semantics.KgPerUnit);
    }

    [Theory]
    [InlineData("10000000-0000-0000-0000-000000000001", "3ce536a1-f870-568b-a59b-2f468fa80c2f", "1b58f077-e4a8-5140-9198-9f06cc2ddd4e")] // GDC
    [InlineData("10000000-0000-0000-0000-000000000002", "2a799200-f9bc-5b80-9011-c4239e2daa26", "9383fccf-8395-5cde-bbb2-f1ff49a1da80")] // GSP
    [InlineData("10000000-0000-0000-0000-000000000003", "2615bf75-fb76-5250-8d09-f839ed21478a", "e108fbff-566a-526a-85bd-f7648135ddba")] // GIN
    public async Task Saat_has_two_decimals_and_ton_three_with_the_unchanged_kilogram_factor_in_every_company(
        string company, string hourProfileId, string tonneProfileId)
    {
        // SINAN-CEVAP 2026-12-09 (Issue #1189 7564357876): saat 2 ondalık, ton 3 ondalık (kg hassasiyeti), üç şirkette.
        var companyId = Guid.Parse(company);
        var decision = new DateOnly(2026, 12, 9);
        var hour = await Provider(companyId).GetUnitProfileAsync(SettingsUnitIdentitiesV1.Hour, decision);
        var tonne = await Provider(companyId).GetUnitProfileAsync(SettingsUnitIdentitiesV1.Tonne, decision);
        Assert.Equal((Guid.Parse(hourProfileId), 2, false, "saat", "time"),
            (hour.Profile.ProfileId, hour.Scale, hour.IsKilogram, hour.UnitCode, hour.DimensionCode));
        Assert.Equal((Guid.Parse(tonneProfileId), 3, false, "t", "weight"),
            (tonne.Profile.ProfileId, tonne.Scale, tonne.IsKilogram, tonne.UnitCode, tonne.DimensionCode));
        Assert.Equal((decision, (DateOnly?)null, true), (hour.EffectiveFrom, hour.EffectiveThrough, hour.IsActive));
        Assert.Equal((decision, (DateOnly?)null, true), (tonne.EffectiveFrom, tonne.EffectiveThrough, tonne.IsActive));
        foreach (var unit in new[] { SettingsUnitIdentitiesV1.Hour, SettingsUnitIdentitiesV1.Tonne })
        {
            // Before the decision the real window comes back, so a consumer's date check refuses it.
            var before = await Provider(companyId).GetUnitProfileAsync(unit, decision.AddDays(-1));
            Assert.Equal(decision, before.EffectiveFrom);
        }

        var semantics = new ApprovedSettingsPhysicalUnitSemanticsV1(new ApprovedSettingsUnitIdentityCatalog());
        var tonneMeaning = await semantics.ReadAsync(SettingsUnitIdentitiesV1.Tonne);
        Assert.Equal((SettingsPhysicalUnitStatusV1.Found, SettingsPhysicalUnitKindV1.Tonne, 1000m),
            (tonneMeaning.Status, tonneMeaning.Kind, tonneMeaning.KgPerUnit));
        // Three decimals of a tonne are exactly one kilogram: the profile scale and the kilogram factor agree.
        Assert.Equal(1m, 1000m / (decimal)Math.Pow(10, ApprovedUnitProfileCatalog.TonneScale));
        var hourMeaning = await semantics.ReadAsync(SettingsUnitIdentitiesV1.Hour);
        Assert.Equal((SettingsPhysicalUnitStatusV1.Unavailable, (decimal?)null), (hourMeaning.Status, hourMeaning.KgPerUnit));
    }

    [Fact]
    public void The_approved_catalog_holds_exactly_the_approved_profiles()
    {
        // No fixture or example rides along with the approved data: GDC kg (Ö1/Ö2), GSP/GIN kg (SAT-D18) and the piece
        // profile of every company (SAT-D434/KLN-D119, AK-1), one per company and unit; sefer, saat and ton of every company
        // (SINAN-CEVAP 2026-12-09, #1189). Metre has no profile.
        var entries = ApprovedUnitProfileCatalog.Approved.Entries;
        Assert.Equal(15, entries.Count);
        Assert.Contains(ApprovedUnitProfileCatalog.GdcKilogramV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GspKilogramV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GinKilogramV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GdcPieceV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GspPieceV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GinPieceV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GdcTripV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GspTripV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GinTripV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GdcHourV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GspHourV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GinHourV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GdcTonneV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GspTonneV1, entries);
        Assert.Contains(ApprovedUnitProfileCatalog.GinTonneV1, entries);
        Assert.All(entries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Source)));
        Assert.Equal(3, entries.Count(entry => entry.UnitId == Kg));
        Assert.Equal(3, entries.Count(entry => entry.UnitId == Piece));
        Assert.All(entries.Where(entry => entry.UnitId == SettingsUnitIdentitiesV1.Trip),
            entry => Assert.Equal((0, false, "sefer"), (entry.Scale, entry.IsKilogram, entry.UnitCode)));
        Assert.All(entries.Where(entry => entry.UnitId == SettingsUnitIdentitiesV1.Hour),
            entry => Assert.Equal((2, false, "saat", "time"), (entry.Scale, entry.IsKilogram, entry.UnitCode, entry.DimensionCode)));
        Assert.All(entries.Where(entry => entry.UnitId == SettingsUnitIdentitiesV1.Tonne),
            entry => Assert.Equal((3, false, "t", "weight"), (entry.Scale, entry.IsKilogram, entry.UnitCode, entry.DimensionCode)));
        Assert.DoesNotContain(entries, entry => entry.UnitId == SettingsUnitIdentitiesV1.Metre);
    }

    [Theory]
    [InlineData("10000000-0000-0000-0000-000000000001", "a2d30cad-e3ac-5484-adbc-d56daa5304f6")] // GDC
    [InlineData("10000000-0000-0000-0000-000000000002", "0e1c5ef9-2882-5f3e-af45-21ce4f1e5fad")] // GSP
    [InlineData("10000000-0000-0000-0000-000000000003", "5ba81ac9-9bea-587b-afbd-d407f541fdc1")] // GIN
    public async Task Every_company_gets_a_whole_number_piece_profile_from_KLN_D119(string company, string profileId)
    {
        var companyId = Guid.Parse(company);
        var decision = new DateOnly(2026, 11, 21);

        var profile = await Provider(companyId).GetUnitProfileAsync(Piece, decision);
        var before = await Provider(companyId).GetUnitProfileAsync(Piece, decision.AddDays(-1));

        Assert.Equal(companyId, profile.CompanyId);
        // The standard identity (ALS-D43/D51): code "adet", dimension "count", not a kilogram.
        Assert.Equal((Piece, "adet", "count", false), (profile.UnitId, profile.UnitCode, profile.DimensionCode, profile.IsKilogram));
        // UUIDv5 name "unit-profile:<company>:piece:v1" in the unit-profiles namespace.
        Assert.Equal(new ProfileVersionV1(Guid.Parse(profileId), 1), profile.Profile);
        Assert.Equal(0, profile.Scale);
        Assert.Equal(ApprovedUnitProfileCatalog.PieceScale, profile.Scale);
        Assert.True(profile.IsActive);
        Assert.Equal(decision, profile.EffectiveFrom);
        Assert.Null(profile.EffectiveThrough);
        // Before the decision the real window comes back, so a consumer's date check refuses it.
        Assert.Equal(decision, before.EffectiveFrom);
    }

    [Fact]
    public async Task Metre_stays_without_a_company_profile()
    {
        var failure = await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => Provider(Gdc).GetUnitProfileAsync(SettingsUnitIdentitiesV1.Metre, new DateOnly(2026, 11, 21)));

        Assert.Equal(SettingsPrerequisiteCodesV1.UnitProfileNotFound, failure.Code);
    }

    // Guid theory rows are not pre-enumerated at discovery; canonical "D" strings keep discovery and execution 1:1
    // (the backend group verifier requires exact multiplicity). The parsed identity is asserted unchanged.
    public static TheoryData<string, string> IdentityOnlyUnitsWithoutCompanyProfiles
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (var company in new[] { Gdc, Gsp, ApprovedUnitProfileCatalog.GinCompanyId })
            foreach (var unit in new[] { SettingsUnitIdentitiesV1.Litre, SettingsUnitIdentitiesV1.Kit, SettingsUnitIdentitiesV1.Set,
                         SettingsUnitIdentitiesV1.Day, SettingsUnitIdentitiesV1.Service })
                cases.Add(company.ToString("D"), unit.ToString("D"));
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(IdentityOnlyUnitsWithoutCompanyProfiles))]
    public async Task A_new_global_identity_never_creates_or_activates_a_company_profile(string companyText, string unitText)
    {
        var (company, unit) = (Guid.ParseExact(companyText, "D"), Guid.ParseExact(unitText, "D"));
        Assert.DoesNotContain(ApprovedUnitProfileCatalog.Approved.Entries, entry => entry.UnitId == unit);
        var failure = await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => Provider(company)
            .GetUnitProfileAsync(unit, new DateOnly(2026, 11, 26)));
        Assert.Equal(SettingsPrerequisiteCodesV1.UnitProfileNotFound, failure.Code);
    }

    [Theory]
    [InlineData("10000000-0000-0000-0000-000000000002", "0002612c-0804-5b12-a3bc-d94d1e84f25a")] // GSP
    [InlineData("10000000-0000-0000-0000-000000000003", "220904ee-a6ff-5cc4-9169-336c66328cd5")] // GIN
    public async Task GSP_and_GIN_get_their_own_kg_profile_with_GDC_s_values_from_SAT_D18(string company, string profileId)
    {
        var companyId = Guid.Parse(company);
        var extraApproval = new DateOnly(2026, 10, 26);

        var profile = await Provider(companyId).GetUnitProfileAsync(Kg, extraApproval);
        var before = await Provider(companyId).GetUnitProfileAsync(Kg, extraApproval.AddDays(-1));

        Assert.Equal(companyId, profile.CompanyId);
        Assert.Equal((Kg, "kg", "weight", true), (profile.UnitId, profile.UnitCode, profile.DimensionCode, profile.IsKilogram));
        // UUIDv5 name "unit-profile:<company>:kg:v1" in the unit-profiles namespace.
        Assert.Equal(new ProfileVersionV1(Guid.Parse(profileId), 1), profile.Profile);
        Assert.Equal(3, profile.Scale);
        Assert.True(profile.IsActive);
        Assert.Equal(extraApproval, profile.EffectiveFrom);
        Assert.Null(profile.EffectiveThrough);
        // Before SAT-D18 the real window comes back, never GDC's earlier one.
        Assert.Equal(extraApproval, before.EffectiveFrom);
    }

    [Theory]
    [InlineData("7d0c7c2e-2b0e-4d8e-9b2a-2f1f0c9a6e11")] // a company the catalog has never heard of
    public async Task A_company_without_an_approved_source_is_unavailable_not_given_GDC_s_profile(string company)
    {
        var companyId = Guid.Parse(company);

        var failure = await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => Provider(companyId).GetUnitProfileAsync(Kg, Approval));

        Assert.Equal("settings_provider_unavailable", failure.Code);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("0f3bd0a1-6e2c-4d77-a3a5-0b1c2d3e4f50")]
    public async Task An_unknown_unit_in_GDC_is_not_found_distinct_from_unavailable_and_invalid(string unit)
    {
        var failure = await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => Provider(Gdc).GetUnitProfileAsync(Guid.Parse(unit), Approval));

        Assert.Equal(ApprovedSettingsPrerequisiteProvider.UnitProfileNotFoundCode, failure.Code);
        Assert.NotEqual("settings_provider_unavailable", failure.Code);
        Assert.NotEqual("settings_profile_invalid", failure.Code);
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task Access_is_checked_before_anything_about_the_source_is_revealed(
        bool authenticated, bool hasActorId, bool resolved, bool member)
    {
        var provider = new ApprovedSettingsPrerequisiteProvider(
            new Context(Gdc, resolved),
            new Actor(authenticated, hasActorId ? "synthetic-settings-actor" : " ", member ? Gdc : Gsp));

        var failure = await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => provider.GetUnitProfileAsync(Kg, Approval));

        Assert.Equal("settings_access_denied", failure.Code);
    }

    [Fact]
    public async Task An_empty_company_is_denied_even_for_an_actor_allowed_that_identifier()
    {
        var provider = new ApprovedSettingsPrerequisiteProvider(
            new Context(Guid.Empty, true), new Actor(true, "synthetic-settings-actor", Guid.Empty));

        Assert.Equal("settings_access_denied", (await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => provider.GetUnitProfileAsync(Kg, Approval))).Code);
    }

    [Fact]
    public async Task A_cancelled_caller_gets_no_profile()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Provider(Gdc).GetUnitProfileAsync(Kg, Approval, new CancellationToken(true)));
    }

    [Fact]
    public async Task An_unapproved_money_operation_and_period_stay_unavailable_behind_the_same_access_check()
    {
        // Since T02-b money has an approved source, but only for the owners' operation keys; an
        // operation no profile answers for is still "nothing approved to ask".
        var provider = Provider(Gdc);

        Assert.Equal("settings_provider_unavailable", (await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => provider.GetMoneyProfileAsync(Guid.NewGuid(), "synthetic-operation", Approval))).Code);
        Assert.Equal("settings_provider_unavailable", (await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => provider.GetPeriodEligibilityAsync("synthetic-operation", Approval, null))).Code);

        var outsider = new ApprovedSettingsPrerequisiteProvider(
            new Context(Gdc, true), new Actor(true, "synthetic-settings-actor", Gsp));
        Assert.Equal("settings_access_denied", (await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => outsider.GetMoneyProfileAsync(Guid.NewGuid(), "synthetic-operation", Approval))).Code);
    }

    [Theory]
    [InlineData("empty company")]
    [InlineData("empty unit")]
    [InlineData("empty profile id")]
    [InlineData("blank unit code")]
    [InlineData("blank dimension")]
    [InlineData("blank source")]
    [InlineData("negative scale")]
    [InlineData("zero version")]
    [InlineData("reversed window")]
    [InlineData("repeated version")]
    [InlineData("overlapping versions")]
    [InlineData("open version followed by another")]
    public void A_malformed_catalog_is_refused_whole_as_invalid(string malformation)
    {
        var v1 = ApprovedUnitProfileCatalog.GdcKilogramV1;
        ApprovedUnitProfileEntry[] entries = malformation switch
        {
            "empty company" => [v1 with { CompanyId = Guid.Empty }],
            "empty unit" => [v1 with { UnitId = Guid.Empty }],
            "empty profile id" => [v1 with { ProfileId = Guid.Empty }],
            "blank unit code" => [v1 with { UnitCode = " " }],
            "blank dimension" => [v1 with { DimensionCode = "" }],
            "blank source" => [v1 with { Source = " " }],
            "negative scale" => [v1 with { Scale = -1 }],
            "zero version" => [v1 with { Version = 0 }],
            "reversed window" => [v1 with { EffectiveThrough = v1.EffectiveFrom.AddDays(-1) }],
            "repeated version" =>
            [
                v1 with { EffectiveThrough = new DateOnly(2027, 1, 1) },
                v1 with { EffectiveFrom = new DateOnly(2027, 1, 2), ProfileId = Guid.NewGuid() },
            ],
            "overlapping versions" =>
            [
                v1 with { EffectiveThrough = new DateOnly(2027, 1, 1) },
                v1 with { Version = 2, EffectiveFrom = new DateOnly(2026, 12, 1), ProfileId = Guid.NewGuid() },
            ],
            _ =>
            [
                v1,
                v1 with { Version = 2, EffectiveFrom = new DateOnly(2027, 1, 1), ProfileId = Guid.NewGuid() },
            ],
        };

        Assert.Equal("settings_profile_invalid",
            Assert.Throws<SettingsPrerequisiteException>(() => new ApprovedUnitProfileCatalog(entries)).Code);
    }

    [Fact]
    public async Task A_later_approved_version_takes_over_from_its_own_start_and_the_old_one_keeps_its_window()
    {
        // Synthetic second version, only to pin version selection; it is not approved data.
        var v1 = ApprovedUnitProfileCatalog.GdcKilogramV1 with { EffectiveThrough = new DateOnly(2027, 1, 1) };
        var v2 = ApprovedUnitProfileCatalog.GdcKilogramV1 with
        {
            Version = 2,
            ProfileId = Guid.Parse("11111111-2222-5333-8444-555555555555"),
            EffectiveFrom = new DateOnly(2027, 1, 2),
        };
        var provider = new ApprovedSettingsPrerequisiteProvider(
            new Context(Gdc, true), new Actor(true, "synthetic-settings-actor", Gdc),
            new ApprovedUnitProfileCatalog([v2, v1]));

        Assert.Equal(1, (await provider.GetUnitProfileAsync(Kg, new DateOnly(2027, 1, 1))).Profile.Version);
        Assert.Equal(2, (await provider.GetUnitProfileAsync(Kg, new DateOnly(2027, 1, 2))).Profile.Version);
        // A historical question keeps its historical answer: the new version does not rewrite it.
        Assert.Equal(new DateOnly(2027, 1, 1), (await provider.GetUnitProfileAsync(Kg, Approval)).EffectiveThrough);
    }

    [Fact]
    public async Task The_not_found_code_is_published_in_the_contract_and_is_what_the_provider_raises()
    {
        // Consumers (Sales maps it to 422 unsupported_unit, #285) must depend on the contract
        // constant; the provider's own constant is only an alias of it.
        Assert.Equal("settings_unit_profile_not_found", SettingsPrerequisiteCodesV1.UnitProfileNotFound);
        Assert.Equal(SettingsPrerequisiteCodesV1.UnitProfileNotFound, ApprovedSettingsPrerequisiteProvider.UnitProfileNotFoundCode);

        var failure = await Assert.ThrowsAsync<SettingsPrerequisiteException>(
            () => Provider(Gdc).GetUnitProfileAsync(Guid.Parse("0f3bd0a1-6e2c-4d77-a3a5-0b1c2d3e4f50"), Approval));
        Assert.Equal(SettingsPrerequisiteCodesV1.UnitProfileNotFound, failure.Code);
    }

    [Fact]
    public void Only_the_reviewed_catalog_is_reachable_from_outside_Settings()
    {
        // FİNANS #279 P3-1: a module that references Settings must not be able to build an
        // "approved" provider or catalog over profiles it made up.
        var providerConstructors = typeof(ApprovedSettingsPrerequisiteProvider).GetConstructors();
        var publicProvider = Assert.Single(providerConstructors);
        Assert.Equal(
            [typeof(ICompanyContext), typeof(ICurrentUser)],
            publicProvider.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.Empty(typeof(ApprovedUnitProfileCatalog).GetConstructors());
    }

    private static ApprovedSettingsPrerequisiteProvider Provider(Guid company) =>
        new(new Context(company, true), new Actor(true, "synthetic-settings-actor", company));

    private sealed class Context(Guid companyId, bool resolved) : ICompanyContext
    {
        public bool IsResolved => resolved;
        public Guid CompanyId => companyId;
        public void Set(Guid id) => throw new NotSupportedException();
    }

    private sealed class Actor(bool authenticated, string userId, Guid allowedCompany) : ICurrentUser
    {
        public bool IsAuthenticated => authenticated;
        public string? UserId => authenticated ? userId : null;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { allowedCompany };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}

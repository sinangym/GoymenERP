using System.Text.Json;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static GoymenERP.Product.UnitTests.ProductSalesEligibilityServiceTests;

namespace GoymenERP.Product.UnitTests;

public sealed class ProductStockDisplayReferenceTests
{
    private static readonly Guid FamilyId = Guid.Parse("c6100000-0000-4000-8000-000000000301");
    private static readonly Guid TemplateId = Guid.Parse("c6200000-0000-4000-8000-000000000301");
    private static readonly Guid FirstId = Guid.Parse("c6300000-0000-4000-8000-000000000301");
    private static readonly Guid SecondId = Guid.Parse("c6300000-0000-4000-8000-000000000302");

    [Fact]
    public async Task Authorized_family_options_come_from_one_released_definition_read_in_code_order()
    {
        var secondFamilyId = Guid.Parse("c6100000-0000-4000-8000-000000000302");
        var secondTemplateId = Guid.Parse("c6200000-0000-4000-8000-000000000302");
        var original = Definition();
        var definition = original with
        {
            Families =
            [
                new(secondFamilyId, "crc-coil", "Soğuk haddelenmiş rulo", "coil", "cold-rolling", "coil",
                    ProductFamilyRuleSetsV2.GdcBandCoil, "#66/stock-family-options"),
                .. original.Families,
            ],
            Templates =
            [
                .. original.Templates,
                original.Templates[0] with
                {
                    Id = secondTemplateId,
                    Code = "crc-coil-v7",
                    Name = "CRC Coil v7",
                    FamilyIds = new HashSet<Guid> { secondFamilyId },
                    SourceRef = "#66/stock-family-options",
                },
            ],
        };
        var world = new World([], definition);

        var result = await world.Service().ReadFamilyOptionsAsync();

        Assert.Collection(result.Items,
            item => Assert.Equal((secondFamilyId, "crc-coil", "Soğuk haddelenmiş rulo"),
                (item.FamilyId, item.Code, item.DisplayName)),
            item => Assert.Equal((FamilyId, "gdc-coil", "GDC Coil"),
                (item.FamilyId, item.Code, item.DisplayName)));
        Assert.Equal(1, world.Definitions.Reads);
        Assert.Equal(0, world.Records.Reads);
        Assert.All(world.Authorization.AskedPermissions,
            permission => Assert.Equal(ProductPermissionManifestV1.OperationalSelectionRead, permission));
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("company")]
    [InlineData("actor")]
    public async Task Awaited_family_definition_is_followed_by_a_fresh_authority_and_scope_fence(string change)
    {
        var world = new World([]);
        world.Definitions.During = () =>
        {
            if (change == "permission") world.Authorization.Granted = false;
            else world.Change(change);
        };

        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            world.Service().ReadFamilyOptionsAsync());

        Assert.Equal((403, ProductSalesEligibilityService.AccessDeniedCode),
            (error.StatusCode, error.Code));
        Assert.Equal(1, world.Definitions.Reads);
    }

    [Fact]
    public async Task Synthetic_family_release_is_not_exposed_as_a_filter_option()
    {
        var world = new World([], Definition(source: "SYNTHETIC-browser"));

        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            world.Service().ReadFamilyOptionsAsync());

        Assert.Equal((503, ProductManufacturingTechnicalSnapshotService.UnavailableCode),
            (error.StatusCode, error.Code));
    }

    [Fact]
    public async Task Synthetic_fixture_family_is_omitted_while_released_real_families_remain_available()
    {
        var syntheticFamilyId = Guid.Parse("c6100000-0000-4000-8000-000000000399");
        var syntheticTemplateId = Guid.Parse("c6200000-0000-4000-8000-000000000399");
        var original = Definition();
        var definition = original with
        {
            Families =
            [
                .. original.Families,
                new(syntheticFamilyId, "fixture-family", "Fixture family", "coil", "rolling", "band",
                    ProductFamilyRuleSetsV2.GdcBandCoil, "SYNTHETIC-browser-suite"),
            ],
            Templates =
            [
                .. original.Templates,
                original.Templates[0] with
                {
                    Id = syntheticTemplateId,
                    Code = "fixture-family-v7",
                    Name = "Fixture family v7",
                    FamilyIds = new HashSet<Guid> { syntheticFamilyId },
                    SourceRef = "SYNTHETIC-browser-suite",
                },
            ],
        };
        var world = new World([], definition);

        var result = await world.Service().ReadFamilyOptionsAsync();

        var option = Assert.Single(result.Items);
        Assert.Equal((FamilyId, "gdc-coil", "GDC Coil"),
            (option.FamilyId, option.Code, option.DisplayName));
        Assert.DoesNotContain(result.Items, item => item.FamilyId == syntheticFamilyId);
    }

    [Fact]
    public async Task One_authorized_batch_returns_exact_identity_and_accepted_nominal_dimensions_without_N_plus_one()
    {
        var world = new World([Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m),
            Record(SecondId, 3, "P-2", "Galvaniz rulo", 2m, 1000m)]);

        var result = await world.Service().ReadAsync(new([
            new(FirstId, "7"), new(SecondId, "3"),
        ]));

        Assert.Equal(2, result.Items.Count);
        Assert.Collection(result.Items,
            first => AssertResult(first, FirstId, "7", "P-1", "Galvaniz bant", 1.25m, 1250m),
            second => AssertResult(second, SecondId, "3", "P-2", "Galvaniz rulo", 2m, 1000m));
        Assert.Equal(1, world.Records.Reads);
        Assert.Equal(1, world.Definitions.Reads);
        Assert.All(world.Authorization.AskedPermissions,
            permission => Assert.Equal(ProductPermissionManifestV1.OperationalSelectionRead, permission));
    }

    [Fact]
    public async Task V2_cut_sheet_publishes_exact_nominal_length_in_one_bounded_product_read()
    {
        var world = new World([
            Record(FirstId, 7, "PL-1", "Boy kesilmiş levha", 1.25m, 1250m, length: 2500.125m),
        ], Definition(includeLength: true));

        var result = await ((IProductStockDisplayReferencesV2)world.Service()).ReadAsync(
            new([new(FirstId, "7")]));

        var item = Assert.Single(result.Items);
        Assert.Empty(item.Errors);
        Assert.Equal((FirstId, "7", "PL-1", "Boy kesilmiş levha"),
            (item.Identity!.ProductId, item.Identity.ProductVersion, item.Identity.Code, item.Identity.Name));
        Assert.Equal((1.25m, 1250m, 2500.125m),
            (item.Technical!.ThicknessMm, item.Technical.WidthMm, item.Technical.LengthMm));
        Assert.Equal(1, world.Records.Reads);
        Assert.Equal(1, world.Definitions.Reads);
    }

    [Fact]
    public async Task V2_legacy_family_publishes_explicit_null_length_without_changing_v1_shape()
    {
        var world = new World([Record(FirstId, 7, "COIL-1", "Eski rulo", 1.25m, 1250m)]);

        var v2 = await ((IProductStockDisplayReferencesV2)world.Service()).ReadAsync(
            new([new(FirstId, "7")]));
        var v2Json = JsonSerializer.Serialize(Assert.Single(v2.Items).Technical,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var v1 = await world.Service().ReadAsync(new([new(FirstId, "7")]));
        var v1Json = JsonSerializer.Serialize(Assert.Single(v1.Items).Technical,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"lengthMm\":null", v2Json, StringComparison.Ordinal);
        Assert.DoesNotContain("lengthMm", v1Json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, world.Records.Reads);
        Assert.Equal(2, world.Definitions.Reads);
    }

    [Fact]
    public async Task V2_cut_sheet_missing_invalid_or_excess_precision_length_fails_closed_with_field_error()
    {
        var cases = new (decimal? Length, string Code)[]
        {
            (null, ProductFamilyPolicyCodesV1.Required),
            (-1m, ProductFamilyPolicyCodesV1.InvalidValue),
            (2500.1234m, ProductFamilyPolicyCodesV1.PrecisionExceeded),
        };

        foreach (var (length, code) in cases)
        {
            var world = new World([
                Record(FirstId, 7, "PL-1", "Geçersiz boylu levha", 1.25m, 1250m, length: length),
            ], Definition(includeLength: true));

            var item = Assert.Single((await ((IProductStockDisplayReferencesV2)world.Service()).ReadAsync(
                new([new(FirstId, "7")]))).Items);

            Assert.NotNull(item.Identity);
            Assert.Null(item.Technical);
            Assert.Contains(new ProductFieldError("references.attributes.lengthMm", code), item.Errors);
        }
    }

    [Fact]
    public async Task V2_stale_version_never_relabels_or_exposes_technical_values()
    {
        var world = new World([
            Record(FirstId, 7, "PL-1", "Current plate", 1.25m, 1250m, length: 2500m),
        ], Definition(includeLength: true));

        var item = Assert.Single((await ((IProductStockDisplayReferencesV2)world.Service()).ReadAsync(
            new([new(FirstId, "6")]))).Items);

        Assert.Null(item.Identity);
        Assert.Null(item.Technical);
        Assert.Equal(new ProductFieldError("expectedProductVersion", ProductApiV1.VersionConflict),
            Assert.Single(item.Errors));
        Assert.Equal(0, world.Definitions.Reads);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("company")]
    [InlineData("actor")]
    public async Task V2_awaited_batch_read_is_followed_by_a_fresh_authority_and_scope_fence(string change)
    {
        var world = new World([
            Record(FirstId, 7, "PL-1", "Boy kesilmiş levha", 1m, 10m, length: 20m),
        ], Definition(includeLength: true));
        world.Records.During = () =>
        {
            if (change == "permission") world.Authorization.Granted = false;
            else world.Change(change);
        };

        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            ((IProductStockDisplayReferencesV2)world.Service()).ReadAsync(new([new(FirstId, "7")])));

        Assert.Equal((403, ProductSalesEligibilityService.AccessDeniedCode),
            (error.StatusCode, error.Code));
        Assert.Equal(0, world.Definitions.Reads);
    }

    [Fact]
    public async Task Technical_match_reads_many_versions_of_one_product_in_one_product_batch()
    {
        var world = new World([Record(FirstId, 100, "P-1", "Galvaniz bant", 1.25m, 1250m)]);
        var selections = Enumerable.Range(1, ProductStockDisplayCodesV1.MaximumBatchSize)
            .Select(version => new ProductStockTechnicalMatchSelectionV1(FirstId, version.ToString()))
            .ToArray();

        var result = await world.Service().MatchAsync(new(
            selections, FamilyId, null, 1m, 2m, 1250m, null, null));

        var match = Assert.Single(result.Matches);
        Assert.Equal((FirstId, "100"), (match.ProductId, match.ExpectedProductVersion));
        Assert.Equal(1, world.Records.Reads);
        Assert.Equal(1, world.Definitions.Reads);
    }

    [Fact]
    public async Task A_long_product_is_refused_alone_where_a_thickness_and_width_are_stated_and_still_answers_a_length_filter()
    {
        const string values = "outer-diameter=60;wall-thickness=3;length=6000;steel-grade=S235JRH;coating=uncoated";
        const string coil = "thickness=3;width=1250;steel-grade=S235JR;coating=uncoated";
        ProductStoredRecord Card(Guid id, string family, string attributes) => Record(id, 7, "P-1", "SENTETIK", 1m, 1m) with
        {
            FamilyId = ProductReleasedTechnicalDefinitionTests.Family(family).Id,
            ReferencesJson = JsonSerializer.Serialize(ProductReleasedTechnicalDefinitionTests.References(family, attributes), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        };
        var service = new World([Card(FirstId, "erw-round-tube", values), Card(SecondId, "hr-coil", coil)], ProductReleasedTechnicalDefinitionV1.Definition()).Service();

        var read = await service.ReadAsync(new([new(FirstId, "7"), new(SecondId, "7")]));
        Assert.Equal((null, "familyId", ProductFamilyPolicyCodesV1.RuleSetUnavailable),
            (read.Items[0].Technical, Assert.Single(read.Items[0].Errors).Field, read.Items[0].Errors[0].Code));
        Assert.Equal((3m, 1250m), (read.Items[1].Technical!.ThicknessMm, read.Items[1].Technical!.WidthMm));

        ProductStockTechnicalMatchSelectionV1[] both = [new(FirstId, "7"), new(SecondId, "7")];
        Assert.Equal(both, (await service.MatchAsync(new(both, null, null, null, null, null, null, null))).Matches);
        Assert.Equal([both[1]], (await service.MatchAsync(new(both, null, null, null, null, null, 1000m, null))).Matches);
        Assert.Equal([both[0]], (await service.MatchAsync(new(both, null, null, null, null, null, null, null, 6000m, null, null))).Matches);
    }

    [Fact]
    public async Task Technical_match_never_treats_a_missing_width_as_zero_or_as_an_unfiltered_match()
    {
        var missingWidth = Record(FirstId, 7, "P-1", "Genişliği eksik bant", 1.25m, null);
        var complete = Record(SecondId, 3, "P-2", "Tam ölçülü bant", 1.25m, 1250m);
        var world = new World([missingWidth, complete]);
        var selections = new ProductStockTechnicalMatchSelectionV1[]
        {
            new(FirstId, "7"),
            new(SecondId, "3"),
        };

        var unfiltered = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null));
        var widthFiltered = await world.Service().MatchAsync(new(
            selections, null, null, null, null, 1250m, null, null));

        Assert.Equal(new ProductStockTechnicalMatchSelectionV1(SecondId, "3"),
            Assert.Single(unfiltered.Matches));
        Assert.Equal(new ProductStockTechnicalMatchSelectionV1(SecondId, "3"),
            Assert.Single(widthFiltered.Matches));
        Assert.Equal(2, world.Records.Reads);
        Assert.Equal(2, world.Definitions.Reads);
    }

    [Fact]
    public async Task Technical_match_filters_cut_sheets_by_their_own_nominal_length_exact_or_inclusive_range()
    {
        var short_ = Record(FirstId, 7, "PL-1", "SENTETIK kısa levha", 1.25m, 1250m, length: 2000m);
        var long_ = Record(SecondId, 3, "PL-2", "SENTETIK uzun levha", 1.25m, 1250m, length: 3000m);
        var world = new World([short_, long_], Definition(includeLength: true));
        var selections = new ProductStockTechnicalMatchSelectionV1[] { new(FirstId, "7"), new(SecondId, "3") };

        var range = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null, LengthMinMm: 2500m, LengthMaxMm: 3000m));
        var exact = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null, LengthMm: 2000m));
        var inclusiveMin = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null, LengthMinMm: 2000m));
        var none = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null, LengthMaxMm: 1999.999m));

        Assert.Equal(new ProductStockTechnicalMatchSelectionV1(SecondId, "3"), Assert.Single(range.Matches));
        Assert.Equal(new ProductStockTechnicalMatchSelectionV1(FirstId, "7"), Assert.Single(exact.Matches));
        Assert.Equal(2, inclusiveMin.Matches.Count);
        Assert.Empty(none.Matches);
    }

    [Fact]
    public async Task Technical_match_never_matches_a_length_filter_on_a_template_without_a_length()
    {
        var world = new World([Record(FirstId, 7, "P-1", "SENTETIK bant", 1.25m, 1250m)]);
        var selections = new ProductStockTechnicalMatchSelectionV1[] { new(FirstId, "7") };

        var unfiltered = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null));
        var lengthFiltered = await world.Service().MatchAsync(new(
            selections, null, null, null, null, null, null, null, LengthMinMm: 1m));

        Assert.Single(unfiltered.Matches);
        Assert.Empty(lengthFiltered.Matches);
    }

    [Fact]
    public async Task Missing_stale_and_invalid_versions_never_relabel_a_stock_row_with_current_identity()
    {
        var invalidId = Guid.NewGuid();
        var world = new World([Record(FirstId, 7, "P-1", "Current name", 1m, 10m),
            Record(invalidId, 4, "P-3", "Other current name", 1m, 10m)]);

        var result = await world.Service().ReadAsync(new([
            new(Guid.NewGuid(), "1"), new(FirstId, "6"), new(invalidId, "not-a-version"),
        ]));

        Assert.Collection(result.Items,
            item => AssertRejected(item, "productId", "invalid_reference"),
            item => AssertRejected(item, "expectedProductVersion", ProductApiV1.VersionConflict),
            item => AssertRejected(item, "expectedProductVersion", "invalid_version"));
        Assert.Equal(1, world.Records.Reads);
        Assert.Equal(0, world.Definitions.Reads);
    }

    [Fact]
    public async Task Candidate_or_missing_technical_data_keeps_exact_identity_but_withholds_dimensions()
    {
        var record = Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m,
            quality: "CANDIDATE");
        var world = new World([record], Definition(candidateQuality: true));

        var result = await world.Service().ReadAsync(new([new(FirstId, "7")]));

        var item = Assert.Single(result.Items);
        Assert.NotNull(item.Identity);
        Assert.Null(item.Technical);
        Assert.Contains(item.Errors, error => error.Code == ProductFamilyPolicyCodesV1.ValueCandidate);
    }

    [Fact]
    public async Task Template_revision_mismatch_keeps_exact_identity_and_does_not_read_measures()
    {
        var record = Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m,
            templateVersion: "6");
        var world = new World([record]);

        var item = Assert.Single((await world.Service().ReadAsync(new([new(FirstId, "7")]))).Items);

        Assert.NotNull(item.Identity);
        Assert.Null(item.Technical);
        Assert.Equal(new ProductFieldError("references.templateId", ProductFamilyPolicyCodesV1.TemplateMismatch),
            Assert.Single(item.Errors));
    }

    [Fact]
    public async Task A_card_without_a_family_or_outside_the_release_is_refused_alone_and_the_rest_of_the_batch_keeps_its_answer()
    {
        var noFamilyId = Guid.Parse("c6300000-0000-4000-8000-000000000303");
        var world = new World([
            Record(noFamilyId, 2, "P-90", "SENTETIK ailesiz kart", 1m, 10m, noFamily: true),
            Record(SecondId, 4, "P-91", "SENTETIK yabanci aile", 1m, 10m,
                family: Guid.Parse("c6100000-0000-4000-8000-0000000003ff")),
            Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m),
        ]);

        var result = await world.Service().ReadAsync(new([
            new(noFamilyId, "2"), new(SecondId, "4"), new(FirstId, "7"),
        ]));
        var v2 = await ((IProductStockDisplayReferencesV2)world.Service()).ReadAsync(new([
            new(noFamilyId, "2"), new(SecondId, "4"), new(FirstId, "7"),
        ]));

        Assert.Collection(result.Items,
            item => AssertFamilyRefused(item.Identity, item.Technical, item.Errors, "P-90",
                ProductFamilyPolicyCodesV1.Required),
            item => AssertFamilyRefused(item.Identity, item.Technical, item.Errors, "P-91",
                ProductFamilyPolicyCodesV1.RuleSetUnavailable),
            item => AssertResult(item, FirstId, "7", "P-1", "Galvaniz bant", 1.25m, 1250m));
        Assert.Collection(v2.Items,
            item => AssertFamilyRefused(item.Identity, item.Technical, item.Errors, "P-90",
                ProductFamilyPolicyCodesV1.Required),
            item => AssertFamilyRefused(item.Identity, item.Technical, item.Errors, "P-91",
                ProductFamilyPolicyCodesV1.RuleSetUnavailable),
            item => Assert.Equal((1.25m, 1250m), (item.Technical!.ThicknessMm, item.Technical.WidthMm)));
        Assert.Equal(2, world.Records.Reads);
        Assert.Equal(2, world.Definitions.Reads);
    }

    [Fact]
    public async Task Technical_match_and_similarity_skip_only_the_family_less_card_and_answer_the_others()
    {
        var world = new World([
            Record(SecondId, 4, "P-90", "SENTETIK ailesiz kart", 1.25m, 1250m, noFamily: true),
            Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m),
        ]);
        var selections = new ProductStockTechnicalMatchSelectionV1[] { new(SecondId, "4"), new(FirstId, "7") };

        var matches = await world.Service().MatchAsync(new(selections, null, null, null, null, null, null, null));
        var similarity = await world.Service().ReadSimilarityAsync(new(selections));

        Assert.Equal(new ProductStockTechnicalMatchSelectionV1(FirstId, "7"), Assert.Single(matches.Matches));
        Assert.Collection(similarity.Items,
            item =>
            {
                Assert.Equal("P-90", item.Identity!.Code);
                Assert.Null(item.SimilarityKey);
                Assert.Equal(((decimal?)null, (decimal?)null), (item.ThicknessMm, item.WidthMm));
            },
            item =>
            {
                Assert.Equal("P-1", item.Identity!.Code);
                Assert.NotNull(item.SimilarityKey);
                Assert.Equal(((decimal?)1.25m, (decimal?)1250m), (item.ThicknessMm, item.WidthMm));
            });
    }

    [Fact]
    public async Task Without_a_released_definition_a_batch_with_a_family_less_card_is_still_503_as_a_whole()
    {
        var world = new World([
            Record(SecondId, 4, "P-90", "SENTETIK ailesiz kart", 1m, 10m, noFamily: true),
            Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m),
        ]);
        var service = new ProductStockDisplayReferenceService(world.Company, world.User, world.Authorization,
            world.Records, new UnavailableProductFamilyDefinitionSourceV2());

        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            service.ReadAsync(new([new(SecondId, "4"), new(FirstId, "7")])));

        Assert.Equal((503, UnacceptedProductFamilyRequirementPolicyV1.UnavailableCode), (error.StatusCode, error.Code));
    }

    private static void AssertFamilyRefused(ProductStockDisplayIdentityV1? identity, object? technical,
        IReadOnlyList<ProductFieldError> errors, string code, string errorCode)
    {
        Assert.Equal(code, identity!.Code);
        Assert.Null(technical);
        Assert.Equal(new ProductFieldError("familyId", errorCode), Assert.Single(errors));
    }

    [Fact]
    public async Task Synthetic_release_is_unavailable_for_the_whole_batch()
    {
        var world = new World([Record(FirstId, 7, "P-1", "Galvaniz bant", 1m, 10m)],
            Definition(source: "SYNTHETIC-browser"));

        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            world.Service().ReadAsync(new([new(FirstId, "7")])));

        Assert.Equal((503, ProductManufacturingTechnicalSnapshotService.UnavailableCode),
            (error.StatusCode, error.Code));
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("company")]
    [InlineData("actor")]
    public async Task Awaited_batch_read_is_followed_by_a_fresh_authority_and_scope_fence(string change)
    {
        var world = new World([Record(FirstId, 7, "P-1", "Galvaniz bant", 1m, 10m)]);
        world.Records.During = () =>
        {
            if (change == "permission") world.Authorization.Granted = false;
            else world.Change(change);
        };

        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            world.Service().ReadAsync(new([new(FirstId, "7")])));

        Assert.Equal((403, ProductSalesEligibilityService.AccessDeniedCode),
            (error.StatusCode, error.Code));
        Assert.Equal(0, world.Definitions.Reads);
    }

    [Fact]
    public async Task Invalid_or_duplicate_batch_is_rejected_before_owner_reads()
    {
        var world = new World([]);
        foreach (var query in new[]
        {
            new ProductStockDisplayBatchQueryV1([]),
            new ProductStockDisplayBatchQueryV1([new(FirstId, "1"), new(FirstId, "1")]),
            new ProductStockDisplayBatchQueryV1(Enumerable.Range(0,
                ProductStockDisplayCodesV1.MaximumBatchSize + 1)
                .Select(_ => new ProductStockDisplaySelectionV1(Guid.NewGuid(), "1")).ToArray()),
        })
        {
            var error = await Assert.ThrowsAsync<ProductOperationException>(() => world.Service().ReadAsync(query));
            Assert.Equal((400, ProductStockDisplayCodesV1.InvalidRequest), (error.StatusCode, error.Code));
        }
        Assert.Equal(0, world.Records.Reads);
    }

    [Fact]
    public async Task Disabled_runtime_resolves_only_the_fail_closed_port()
    {
        var services = new ServiceCollection();
        services.AddProductStockDisplayReferences(_ => false);
        await using var provider = services.BuildServiceProvider();

        var port = provider.GetRequiredService<IProductStockDisplayReferencesV1>();
        var error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            port.ReadAsync(new([new(FirstId, "7")])));

        Assert.Equal((503, "product_runtime_unconfigured"), (error.StatusCode, error.Code));
        Assert.Single(provider.GetServices<IProductStockDisplayReferencesV1>());

        var v2 = provider.GetRequiredService<IProductStockDisplayReferencesV2>();
        var v2Error = await Assert.ThrowsAsync<ProductOperationException>(() =>
            v2.ReadAsync(new([new(FirstId, "7")])));
        Assert.Equal((503, "product_runtime_unconfigured"), (v2Error.StatusCode, v2Error.Code));
        Assert.Single(provider.GetServices<IProductStockDisplayReferencesV2>());

        var matcher = provider.GetRequiredService<IProductStockTechnicalMatcherV1>();
        var matchError = await Assert.ThrowsAsync<ProductOperationException>(() =>
            matcher.MatchAsync(new([new(FirstId, "7")], FamilyId, null, null, null, null, null, null)));
        Assert.Equal((503, "product_runtime_unconfigured"), (matchError.StatusCode, matchError.Code));
        Assert.Single(provider.GetServices<IProductStockTechnicalMatcherV1>());

        var similarity = provider.GetRequiredService<IProductStockSimilarityFactsV1>();
        var similarityError = await Assert.ThrowsAsync<ProductOperationException>(() =>
            similarity.ReadSimilarityAsync(new([new(FirstId, "7")])));
        Assert.Equal((503, "product_runtime_unconfigured"), (similarityError.StatusCode, similarityError.Code));
        Assert.Single(provider.GetServices<IProductStockSimilarityFactsV1>());

        var families = provider.GetRequiredService<IProductStockFamilyOptionsV1>();
        var familyError = await Assert.ThrowsAsync<ProductOperationException>(() =>
            families.ReadFamilyOptionsAsync());
        Assert.Equal((503, "product_runtime_unconfigured"), (familyError.StatusCode, familyError.Code));
        Assert.Single(provider.GetServices<IProductStockFamilyOptionsV1>());
    }

    [Fact]
    public async Task Similarity_facts_answer_one_item_per_exact_pair_with_a_shared_key_for_the_same_material_and_quality()
    {
        var thirdId = Guid.Parse("c6300000-0000-4000-8000-000000000303");
        var world = new World([Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m),
            Record(SecondId, 3, "P-2", "Galvaniz bant geniş", 1.3m, 1300m),
            Record(thirdId, 2, "P-3", "Başka kalite", 1.25m, 1250m, quality: "CANDIDATE")]);

        var result = await world.Service().ReadSimilarityAsync(new([
            new(FirstId, "7"), new(SecondId, "3"), new(thirdId, "2"), new(Guid.NewGuid(), "1"), new(FirstId, "6"),
        ]));

        Assert.Equal(5, result.Items.Count);
        var (first, second, third, unknown, stale) =
            (result.Items[0], result.Items[1], result.Items[2], result.Items[3], result.Items[4]);
        Assert.Equal((FirstId, "7", "P-1", 1.25m, 1250m, (decimal?)null),
            (first.ProductId, first.ExpectedProductVersion, first.Identity!.Code, first.ThicknessMm, first.WidthMm,
                first.LengthMm));
        Assert.NotNull(first.SimilarityKey);
        Assert.Equal(first.SimilarityKey, second.SimilarityKey);
        Assert.Equal(("none", "none"), (first.CoatingCode, second.CoatingCode));
        Assert.Equal((1.3m, 1300m), (second.ThicknessMm, second.WidthMm));
        Assert.NotNull(third.SimilarityKey);
        Assert.NotEqual(first.SimilarityKey, third.SimilarityKey);
        Assert.All([unknown, stale], item =>
        {
            Assert.Null(item.Identity);
            Assert.Null(item.SimilarityKey);
            Assert.Null(item.CoatingCode);
            Assert.Equal(((decimal?)null, (decimal?)null, (decimal?)null), (item.ThicknessMm, item.WidthMm, item.LengthMm));
        });
        Assert.Equal((FirstId, "6"), (stale.ProductId, stale.ExpectedProductVersion));
        Assert.Equal(1, world.Records.Reads);
        Assert.Equal(1, world.Definitions.Reads);
    }

    [Fact]
    public async Task Similarity_facts_withhold_the_key_and_measures_of_an_unaccepted_card_but_keep_its_identity()
    {
        var world = new World([Record(FirstId, 7, "P-1", "Galvaniz bant", 1.25m, 1250m, quality: "CANDIDATE")],
            Definition(candidateQuality: true));

        var item = Assert.Single((await world.Service().ReadSimilarityAsync(new([new(FirstId, "7")]))).Items);

        Assert.Equal("P-1", item.Identity!.Code);
        Assert.Null(item.SimilarityKey);
        Assert.Null(item.CoatingCode);
        Assert.Equal(((decimal?)null, (decimal?)null), (item.ThicknessMm, item.WidthMm));
    }

    [Fact]
    public async Task Similarity_facts_of_a_cut_sheet_carry_the_nominal_length()
    {
        var world = new World([Record(FirstId, 7, "PL-1", "Boy kesilmiş levha", 1.25m, 1250m, length: 2500m)],
            Definition(includeLength: true));

        var item = Assert.Single((await world.Service().ReadSimilarityAsync(new([new(FirstId, "7")]))).Items);

        Assert.Equal((1.25m, 1250m, 2500m), (item.ThicknessMm, item.WidthMm, item.LengthMm));
    }

    [Fact]
    public async Task Similarity_facts_reject_an_invalid_batch_and_refuse_after_a_revoked_authority()
    {
        var world = new World([Record(FirstId, 7, "P-1", "Galvaniz bant", 1m, 10m)]);
        var invalid = await Assert.ThrowsAsync<ProductOperationException>(() =>
            world.Service().ReadSimilarityAsync(new([new(FirstId, "7"), new(FirstId, "7")])));
        Assert.Equal((400, ProductStockDisplayCodesV1.InvalidRequest), (invalid.StatusCode, invalid.Code));
        Assert.Equal(0, world.Records.Reads);

        world.Records.During = () => world.Authorization.Granted = false;
        var revoked = await Assert.ThrowsAsync<ProductOperationException>(() =>
            world.Service().ReadSimilarityAsync(new([new(FirstId, "7")])));
        Assert.Equal((403, ProductSalesEligibilityService.AccessDeniedCode), (revoked.StatusCode, revoked.Code));
        Assert.Equal(0, world.Definitions.Reads);
    }

    [Fact]
    public void The_similarity_key_is_length_prefixed_and_changes_with_any_controlled_value()
    {
        var definition = Definition();
        var family = Assert.Single(definition.Families);
        var template = Assert.Single(definition.Templates);
        ProductReferences References(string quality, string coating) => new(TemplateId, "7",
            new Dictionary<string, JsonElement>
            {
                ["quality"] = JsonSerializer.SerializeToElement(quality),
                ["coating"] = JsonSerializer.SerializeToElement(coating),
            });

        var key = ProductStockDisplayReferenceService.SimilarityKey(family, template, References("DX51D", "none"));

        Assert.Equal(key, ProductStockDisplayReferenceService.SimilarityKey(family, template, References("DX51D", "none")));
        Assert.NotEqual(key, ProductStockDisplayReferenceService.SimilarityKey(family, template, References("DX52D", "none")));
        Assert.NotEqual(key, ProductStockDisplayReferenceService.SimilarityKey(family, template, References("DX51D", "z")));
        Assert.EndsWith("7:coating4:none7:quality5:DX51D", key, StringComparison.Ordinal);
    }

    [Fact]
    public void The_coating_code_is_read_from_the_template_coating_field_and_is_null_when_not_stated()
    {
        var template = Assert.Single(Definition().Templates);
        ProductReferences References(JsonElement? coating)
        {
            var attributes = new Dictionary<string, JsonElement>
            {
                ["quality"] = JsonSerializer.SerializeToElement("DX51D"),
            };
            if (coating.HasValue) attributes["coating"] = coating.Value;
            return new(TemplateId, "7", attributes);
        }

        Assert.Equal("z", ProductStockDisplayReferenceService.CoatingCode(
            template, References(JsonSerializer.SerializeToElement("z"))));
        Assert.Equal("none", ProductStockDisplayReferenceService.CoatingCode(
            template, References(JsonSerializer.SerializeToElement("none"))));
        Assert.Null(ProductStockDisplayReferenceService.CoatingCode(template, References(null)));
        Assert.Null(ProductStockDisplayReferenceService.CoatingCode(
            template, References(JsonSerializer.SerializeToElement(" "))));
        Assert.Null(ProductStockDisplayReferenceService.CoatingCode(
            template, References(JsonSerializer.SerializeToElement(7))));
        Assert.Null(ProductStockDisplayReferenceService.CoatingCode(template, new ProductReferences(TemplateId, "7")));
    }

    private static void AssertResult(ProductStockDisplayResultV1 item, Guid id, string version,
        string code, string name, decimal thickness, decimal width)
    {
        Assert.Empty(item.Errors);
        Assert.Equal((id, version, code, name),
            (item.Identity!.ProductId, item.Identity.ProductVersion, item.Identity.Code, item.Identity.Name));
        Assert.Equal((FamilyId, TemplateId, thickness, width),
            (item.Technical!.Family.FamilyId, item.Technical.Template.TemplateId,
                item.Technical.ThicknessMm, item.Technical.WidthMm));
    }

    private static void AssertRejected(ProductStockDisplayResultV1 item, string field, string code)
    {
        Assert.Null(item.Identity);
        Assert.Null(item.Technical);
        Assert.Equal(new ProductFieldError(field, code), Assert.Single(item.Errors));
    }

    private static ProductStoredRecord Record(Guid id, long version, string code, string name,
        decimal thickness, decimal? width, string quality = "DX51D", string templateVersion = "7",
        decimal? length = null, bool noFamily = false, Guid? family = null)
    {
        var attributes = new Dictionary<string, JsonElement>
        {
            ["thicknessMm"] = JsonSerializer.SerializeToElement(thickness),
            ["quality"] = JsonSerializer.SerializeToElement(quality),
            ["coating"] = JsonSerializer.SerializeToElement("none"),
        };
        if (width.HasValue) attributes["widthMm"] = JsonSerializer.SerializeToElement(width.Value);
        if (length.HasValue) attributes["lengthMm"] = JsonSerializer.SerializeToElement(length.Value);
        var references = new ProductReferences(TemplateId, templateVersion, attributes);
        return new(id, code, name, Guid.NewGuid(), null, noFamily ? null : family ?? FamilyId,
            new(null, 0), new(true, 1), new(null, 0), new(null, 0), 1, version,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            JsonSerializer.Serialize(references, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    private static ProductFamilyDefinitionV2 Definition(
        bool candidateQuality = false,
        string source = "#66/stock-display",
        bool includeLength = false) => new(
        [new(FamilyId, includeLength ? "gdc-cut-sheet" : "gdc-coil",
            includeLength ? "GDC Cut Sheet" : "GDC Coil",
            includeLength ? "sheet" : "coil", "rolling", includeLength ? "plate" : "band",
            includeLength ? ProductFamilyRuleSetsV2.GdcCutSheetPlate : ProductFamilyRuleSetsV2.GdcBandCoil, source)],
        [new(TemplateId, "7", "gdc-coil-v7", "GDC Coil v7", new HashSet<Guid> { FamilyId },
            [new("thicknessMm", ProductTemplateFieldKindV2.MeasureMillimetre,
                    ProductTemplateFieldRolesV2.Thickness, true, null, false, null, null, null),
                new("widthMm", ProductTemplateFieldKindV2.MeasureMillimetre,
                    ProductTemplateFieldRolesV2.Width, true, null, false, null, null, null),
                ..(includeLength
                    ? new ProductTemplateFieldV2[]
                    {
                        new("lengthMm", ProductTemplateFieldKindV2.MeasureMillimetre,
                            ProductTemplateFieldRolesV2.Length, true, null, false, null, null, null),
                    }
                    : []),
                new("quality", ProductTemplateFieldKindV2.DictionaryReference,
                    ProductTemplateFieldRolesV2.Quality, true, "qualities", false, null, null, null),
                new("coating", ProductTemplateFieldKindV2.DictionaryReference,
                    ProductTemplateFieldRolesV2.Coating, true, "coatings", false, null, null, null)], source)],
        [new("qualities", "DX51D", "DX51D", ProductDefinitionEntryStatusV2.Approved, source,
                null, null, false),
            new("qualities", "CANDIDATE", "Candidate", candidateQuality
                ? ProductDefinitionEntryStatusV2.Candidate : ProductDefinitionEntryStatusV2.Approved,
                source, null, null, false),
            new("coatings", "none", "Uncoated", ProductDefinitionEntryStatusV2.Approved, source,
                null, null, true)]);

    private sealed class World(IReadOnlyList<ProductStoredRecord> records,
        ProductFamilyDefinitionV2? definition = null)
    {
        public Context Company { get; } = new();
        public User User { get; } = new();
        public Authorization Authorization { get; } = new();
        public Records Records { get; } = new(records);
        public Definitions Definitions { get; } = new(definition ?? ProductStockDisplayReferenceTests.Definition());

        public ProductStockDisplayReferenceService Service() =>
            new(Company, User, Authorization, Records, Definitions);

        public void Change(string change)
        {
            if (change == "company")
            {
                var other = Guid.NewGuid();
                User.Allowed.Add(other);
                Company.Set(other);
            }
            else
            {
                User.UserId = "another-actor";
            }
        }
    }

    private sealed class Records(IReadOnlyList<ProductStoredRecord> rows) : IProductStockDisplayRecordReader
    {
        public int Reads { get; private set; }
        public Action? During { get; set; }

        public Task<IReadOnlyList<ProductStoredRecord>> ReadForStockDisplayAsync(
            ProductStockDisplayReadScope scope,
            IReadOnlySet<Guid> productIds,
            CancellationToken cancellationToken)
        {
            Reads++;
            During?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<ProductStoredRecord>>(
                rows.Where(row => productIds.Contains(row.Id)).ToArray());
        }
    }

    private sealed class Definitions(ProductFamilyDefinitionV2 definition) : IProductFamilyDefinitionSourceV2
    {
        public int Reads { get; private set; }
        public Action? During { get; set; }
        public Task<ProductFamilyDefinitionV2> GetAsync(CancellationToken cancellationToken)
        {
            Reads++;
            During?.Invoke();
            return Task.FromResult(definition);
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Domain.Products;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

public sealed record ProductStockDisplayReadScope(Guid CompanyId, string ActorId);

public interface IProductStockDisplayRecordReader
{
    Task<IReadOnlyList<ProductStoredRecord>> ReadForStockDisplayAsync(
        ProductStockDisplayReadScope scope,
        IReadOnlySet<Guid> productIds,
        CancellationToken cancellationToken);
}

public sealed class ProductStockDisplayReferenceService(
    ICompanyContext company,
    ICurrentUser user,
    IErpAuthorityRevalidationService authority,
    IProductStockDisplayRecordReader records,
    IProductFamilyDefinitionSourceV2 definitions)
    : IProductStockDisplayReferencesV1, IProductStockDisplayReferencesV2, IProductStockTechnicalMatcherV1, IProductStockFamilyOptionsV1,
        IProductStockSimilarityFactsV1
{
    public async Task<ProductStockFamilyOptionsV1> ReadFamilyOptionsAsync(
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireScopeAsync(null, cancellationToken);
        var definition = await FencedAsync(scope, () => definitions.GetAsync(cancellationToken), cancellationToken);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);

        var items = definition.Families
            .Select(family => (Family: family,
                Template: ProductFamilyDefinitionRulesV2.TemplateOf(definition, family.Id)!))
            .Where(item => !ProductManufacturingTechnicalSnapshotService.IsSynthetic(item.Family.SourceRef)
                && !ProductManufacturingTechnicalSnapshotService.IsSynthetic(item.Template.SourceRef))
            .OrderBy(item => item.Family.Code, StringComparer.Ordinal)
            .Select(item => new ProductStockFamilyOptionV1(
                item.Family.Id, item.Family.Code, item.Family.Name))
            .ToArray();
        if (items.Length == 0)
        {
            throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
        }
        await RequireScopeAsync(scope, cancellationToken);
        return new(items);
    }

    public async Task<ProductStockDisplayBatchV1> ReadAsync(
        ProductStockDisplayBatchQueryV1 query,
        CancellationToken cancellationToken = default)
    {
        var results = await ReadCoreAsync(query, cancellationToken);
        return new(results.Select(result => new ProductStockDisplayResultV1(
            result.ProductId,
            result.ExpectedProductVersion,
            result.Identity,
            result.Errors.Count == 0
                ? new ProductStockNominalTechnicalV1(
                    result.Family!, result.Template!, result.ThicknessMm!.Value, result.WidthMm!.Value)
                : null,
            result.Errors)).ToArray());
    }

    async Task<ProductStockDisplayBatchV2> IProductStockDisplayReferencesV2.ReadAsync(
        ProductStockDisplayBatchQueryV1 query,
        CancellationToken cancellationToken)
    {
        var results = await ReadCoreAsync(query, cancellationToken);
        return new(results.Select(result => new ProductStockDisplayResultV2(
            result.ProductId,
            result.ExpectedProductVersion,
            result.Identity,
            result.Errors.Count == 0
                ? new ProductStockNominalTechnicalV2(
                    result.Family!, result.Template!, result.ThicknessMm!.Value,
                    result.WidthMm!.Value, result.LengthMm)
                : null,
            result.Errors)).ToArray());
    }

    private async Task<IReadOnlyList<ProductStockDisplayReadResult>> ReadCoreAsync(
        ProductStockDisplayBatchQueryV1 query,
        CancellationToken cancellationToken)
    {
        var scope = await RequireScopeAsync(null, cancellationToken);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Selections);
        if (query.Selections.Count is < 1 or > ProductStockDisplayCodesV1.MaximumBatchSize
            || query.Selections.Any(selection => selection is null || selection.ProductId == Guid.Empty)
            || query.Selections.Select(selection => selection.ProductId).Distinct().Count() != query.Selections.Count)
        {
            throw new ProductOperationException(ProductStockDisplayCodesV1.InvalidRequest, 400);
        }

        var ids = query.Selections.Select(selection => selection.ProductId).ToHashSet();
        var stored = await FencedAsync(scope,
            () => records.ReadForStockDisplayAsync(scope, ids, cancellationToken), cancellationToken);
        if (stored.Count > ids.Count || stored.Select(record => record.Id).Distinct().Count() != stored.Count
            || stored.Any(record => !ids.Contains(record.Id)))
        {
            throw new InvalidOperationException("Product stock-display reader returned an inconsistent batch.");
        }

        var byId = stored.ToDictionary(record => record.Id);
        var exact = new Dictionary<Guid, (ProductCardView Card, ProductStockDisplayIdentityV1 Identity)>();
        foreach (var selection in query.Selections)
        {
            if (!byId.TryGetValue(selection.ProductId, out var record)) continue;
            try
            {
                var expected = ProductVersion.Parse(selection.ExpectedProductVersion);
                if (expected != record.Version) continue;
            }
            catch (ArgumentException)
            {
                continue;
            }

            var card = ProductManufacturingTechnicalSnapshotService.Restore(record);
            exact.Add(selection.ProductId, (card, new(
                card.Product.Id,
                card.Product.Version,
                card.Product.Code,
                card.Product.Name)));
        }

        ProductFamilyDefinitionV2? definition = null;
        if (exact.Count > 0)
        {
            definition = await FencedAsync(scope, () => definitions.GetAsync(cancellationToken), cancellationToken);
            ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        }

        var items = new List<ProductStockDisplayReadResult>(query.Selections.Count);
        foreach (var selection in query.Selections)
        {
            if (!byId.TryGetValue(selection.ProductId, out var record))
            {
                items.Add(RejectedCore(selection, "productId", "invalid_reference"));
                continue;
            }

            long expected;
            try
            {
                expected = ProductVersion.Parse(selection.ExpectedProductVersion);
            }
            catch (ArgumentException)
            {
                items.Add(RejectedCore(selection, "expectedProductVersion", "invalid_version"));
                continue;
            }
            if (expected != record.Version)
            {
                items.Add(RejectedCore(selection, "expectedProductVersion", ProductApiV1.VersionConflict));
                continue;
            }

            var (card, identity) = exact[selection.ProductId];
            // A card with no family, or of a family outside the release, is refused for THIS selection only.
            var family = ProductFamilyDefinitionRulesV2.FamilyOf(definition!, card.Product.FamilyId, out var familyError);
            if (familyError is not null)
            {
                items.Add(new(selection.ProductId, selection.ExpectedProductVersion, identity,
                    null, null, null, null, null, [familyError]));
                continue;
            }
            var template = ProductFamilyDefinitionRulesV2.TemplateOf(definition!, family!.Id)
                ?? throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
            if (ProductManufacturingTechnicalSnapshotService.IsSynthetic(family.SourceRef)
                || ProductManufacturingTechnicalSnapshotService.IsSynthetic(template.SourceRef))
            {
                throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
            }

            var errors = ProductManufacturingTechnicalSnapshotService.ValidateTechnicalReferences(
                card.References, definition!, template);
            if (errors.Count == 0 && ProductManufacturingTechnicalSnapshotService.NominalFlatError(definition!, template) is { } notFlat)
                errors.Add(notFlat);
            if (errors.Count > 0)
            {
                items.Add(new(selection.ProductId, selection.ExpectedProductVersion, identity,
                    null, null, null, null, null, errors));
                continue;
            }
            if (ProductManufacturingTechnicalSnapshotService.UsesSyntheticDictionaryValue(
                    card.References, definition!, template))
            {
                throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
            }
            var thickness = ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                card.References, template, ProductTemplateFieldRolesV2.Thickness);
            var width = ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                card.References, template, ProductTemplateFieldRolesV2.Width);
            var length = template.Fields.Any(field => string.Equals(
                    field.Role, ProductTemplateFieldRolesV2.Length, StringComparison.Ordinal))
                ? ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                    card.References, template, ProductTemplateFieldRolesV2.Length)
                : new ProductManufacturingMeasureReadV1(null, null);
            errors.AddRange(new[] { thickness.Error, width.Error, length.Error }.OfType<ProductFieldError>());
            items.Add(new(selection.ProductId, selection.ExpectedProductVersion, identity,
                errors.Count == 0 ? new(family.Id, family.Code, family.SourceRef) : null,
                errors.Count == 0 ? new(template.Id, template.Version, template.Code, template.SourceRef) : null,
                errors.Count == 0 ? thickness.Millimetres : null,
                errors.Count == 0 ? width.Millimetres : null,
                errors.Count == 0 ? length.Millimetres : null,
                errors));
        }

        await RequireScopeAsync(scope, cancellationToken);
        return items;
    }

    public async Task<ProductStockTechnicalMatchBatchV1> MatchAsync(
        ProductStockTechnicalMatchQueryV1 query,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireScopeAsync(null, cancellationToken);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Selections);
        if (query.Selections.Count is < 1 or > ProductStockDisplayCodesV1.MaximumBatchSize
            || query.Selections.Any(selection => selection is null || selection.ProductId == Guid.Empty
                || string.IsNullOrWhiteSpace(selection.ExpectedProductVersion))
            || query.Selections.DistinctBy(selection =>
                    (selection.ProductId, selection.ExpectedProductVersion), ProductVersionKeyComparer.Instance)
                .Count() != query.Selections.Count)
        {
            throw new ProductOperationException(ProductStockDisplayCodesV1.InvalidRequest, 400);
        }

        var ids = query.Selections.Select(selection => selection.ProductId).ToHashSet();
        var stored = await FencedAsync(scope,
            () => records.ReadForStockDisplayAsync(scope, ids, cancellationToken), cancellationToken);
        if (stored.Count > ids.Count || stored.Select(record => record.Id).Distinct().Count() != stored.Count
            || stored.Any(record => !ids.Contains(record.Id)))
        {
            throw new InvalidOperationException("Product stock-display reader returned an inconsistent batch.");
        }

        var byId = stored.ToDictionary(record => record.Id);
        var exact = new List<(ProductStockTechnicalMatchSelectionV1 Selection, ProductCardView Card)>();
        foreach (var selection in query.Selections)
        {
            if (!byId.TryGetValue(selection.ProductId, out var record)) continue;
            try
            {
                if (ProductVersion.Parse(selection.ExpectedProductVersion) != record.Version) continue;
            }
            catch (ArgumentException)
            {
                continue;
            }

            exact.Add((selection, ProductManufacturingTechnicalSnapshotService.Restore(record)));
        }

        if (exact.Count == 0)
        {
            await RequireScopeAsync(scope, cancellationToken);
            return new([]);
        }

        var definition = await FencedAsync(scope, () => definitions.GetAsync(cancellationToken), cancellationToken);
        ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        var matches = new List<ProductStockTechnicalMatchSelectionV1>();
        foreach (var (selection, card) in exact)
        {
            // A card with no family, or of a family outside the release, is simply not a match.
            var family = ProductFamilyDefinitionRulesV2.FamilyOf(definition, card.Product.FamilyId, out var familyError);
            if (familyError is not null) continue;
            var template = ProductFamilyDefinitionRulesV2.TemplateOf(definition, family!.Id)
                ?? throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
            if (ProductManufacturingTechnicalSnapshotService.IsSynthetic(family.SourceRef)
                || ProductManufacturingTechnicalSnapshotService.IsSynthetic(template.SourceRef))
            {
                throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
            }

            var errors = ProductManufacturingTechnicalSnapshotService.ValidateTechnicalReferences(
                card.References, definition, template);
            if (errors.Count > 0) continue;
            // A card without a thickness-and-width pair answers a family or length question; a question about the pair is no match.
            if (ProductManufacturingTechnicalSnapshotService.NominalFlatError(definition, template) is not null
                && (query.ThicknessMm ?? query.ThicknessMinMm ?? query.ThicknessMaxMm ?? query.WidthMm ?? query.WidthMinMm ?? query.WidthMaxMm) is not null)
                continue;
            if (ProductManufacturingTechnicalSnapshotService.UsesSyntheticDictionaryValue(
                    card.References, definition, template))
            {
                throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
            }
            var flat = ProductManufacturingTechnicalSnapshotService.NominalFlatError(definition, template) is null;
            var thickness = flat ? ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                card.References, template, ProductTemplateFieldRolesV2.Thickness) : new(null, null);
            var width = flat ? ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                card.References, template, ProductTemplateFieldRolesV2.Width) : new(null, null);
            if (thickness.Error is not null || width.Error is not null) continue;
            // H-10: a length predicate needs the card's own nominal length; a template without a length role
            // (coil, strip) or a card without a readable length is not a match. No length is inferred.
            decimal? length = null;
            if (query.HasLengthFilter)
            {
                if (!template.Fields.Any(field => string.Equals(
                        field.Role, ProductTemplateFieldRolesV2.Length, StringComparison.Ordinal)))
                {
                    continue;
                }
                var read = ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                    card.References, template, ProductTemplateFieldRolesV2.Length);
                if (read.Error is not null || read.Millimetres is null) continue;
                length = read.Millimetres;
            }
            if (Matches(new(family.Id, family.Code, family.SourceRef),
                    thickness.Millimetres, width.Millimetres, length, query))
            {
                matches.Add(selection);
            }
        }

        await RequireScopeAsync(scope, cancellationToken);
        return new(matches);
    }

    /// <summary>
    /// KLN-D39/D70 (STK-S30): the similarity facts of exact product versions, one item per requested pair, in the
    /// same authority fences as the matcher. A pair that is unknown, not the stored version, of a card with no
    /// family or a family outside the release, or not technically complete answers with null facts; a synthetic
    /// or unreleased definition is 503 as everywhere else.
    /// </summary>
    public async Task<ProductStockSimilarityBatchV1> ReadSimilarityAsync(
        ProductStockSimilarityQueryV1 query,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireScopeAsync(null, cancellationToken);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Selections);
        if (query.Selections.Count is < 1 or > ProductStockDisplayCodesV1.MaximumBatchSize
            || query.Selections.Any(selection => selection is null || selection.ProductId == Guid.Empty
                || string.IsNullOrWhiteSpace(selection.ExpectedProductVersion))
            || query.Selections.DistinctBy(selection =>
                    (selection.ProductId, selection.ExpectedProductVersion), ProductVersionKeyComparer.Instance)
                .Count() != query.Selections.Count)
        {
            throw new ProductOperationException(ProductStockDisplayCodesV1.InvalidRequest, 400);
        }

        var ids = query.Selections.Select(selection => selection.ProductId).ToHashSet();
        var stored = await FencedAsync(scope,
            () => records.ReadForStockDisplayAsync(scope, ids, cancellationToken), cancellationToken);
        if (stored.Count > ids.Count || stored.Select(record => record.Id).Distinct().Count() != stored.Count
            || stored.Any(record => !ids.Contains(record.Id)))
        {
            throw new InvalidOperationException("Product stock-display reader returned an inconsistent batch.");
        }

        var byId = stored.ToDictionary(record => record.Id);
        var exact = new Dictionary<ProductStockTechnicalMatchSelectionV1, ProductCardView>();
        foreach (var selection in query.Selections)
        {
            if (!byId.TryGetValue(selection.ProductId, out var record)) continue;
            try
            {
                if (ProductVersion.Parse(selection.ExpectedProductVersion) != record.Version) continue;
            }
            catch (ArgumentException)
            {
                continue;
            }

            exact.Add(selection, ProductManufacturingTechnicalSnapshotService.Restore(record));
        }

        ProductFamilyDefinitionV2? definition = null;
        if (exact.Count > 0)
        {
            definition = await FencedAsync(scope, () => definitions.GetAsync(cancellationToken), cancellationToken);
            ProductFamilyDefinitionRulesV2.RequireWellFormed(definition);
        }

        var items = new List<ProductStockSimilarityResultV1>(query.Selections.Count);
        foreach (var selection in query.Selections)
        {
            if (!exact.TryGetValue(selection, out var card))
            {
                items.Add(new(selection.ProductId, selection.ExpectedProductVersion, null, null, null, null, null, null));
                continue;
            }

            var identity = new ProductStockDisplayIdentityV1(
                card.Product.Id, card.Product.Version, card.Product.Code, card.Product.Name);
            // A card with no family, or of a family outside the release, answers with null facts for THIS pair.
            var family = ProductFamilyDefinitionRulesV2.FamilyOf(definition!, card.Product.FamilyId, out var familyError);
            if (familyError is not null)
            {
                items.Add(new(selection.ProductId, selection.ExpectedProductVersion, identity, null, null, null, null, null));
                continue;
            }
            var template = ProductFamilyDefinitionRulesV2.TemplateOf(definition!, family!.Id)
                ?? throw new ProductOperationException(ProductFamilyDefinitionRulesV2.InvalidDefinitionCode, 503);
            if (ProductManufacturingTechnicalSnapshotService.IsSynthetic(family.SourceRef)
                || ProductManufacturingTechnicalSnapshotService.IsSynthetic(template.SourceRef))
            {
                throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
            }

            var errors = ProductManufacturingTechnicalSnapshotService.ValidateTechnicalReferences(
                card.References, definition!, template);
            if (errors.Count > 0 || ProductManufacturingTechnicalSnapshotService.NominalFlatError(definition!, template) is not null)
            {
                items.Add(new(selection.ProductId, selection.ExpectedProductVersion, identity, null, null, null, null, null));
                continue;
            }
            if (ProductManufacturingTechnicalSnapshotService.UsesSyntheticDictionaryValue(
                    card.References, definition!, template))
            {
                throw new ProductOperationException(ProductManufacturingTechnicalSnapshotService.UnavailableCode, 503);
            }

            var thickness = ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                card.References, template, ProductTemplateFieldRolesV2.Thickness);
            var width = ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                card.References, template, ProductTemplateFieldRolesV2.Width);
            var length = template.Fields.Any(field => string.Equals(
                    field.Role, ProductTemplateFieldRolesV2.Length, StringComparison.Ordinal))
                ? ProductManufacturingTechnicalSnapshotService.ReadMeasure(
                    card.References, template, ProductTemplateFieldRolesV2.Length)
                : new ProductManufacturingMeasureReadV1(null, null);
            var complete = thickness.Error is null && width.Error is null && length.Error is null;
            items.Add(new(selection.ProductId, selection.ExpectedProductVersion, identity,
                complete ? SimilarityKey(family, template, card.References) : null,
                complete ? thickness.Millimetres : null,
                complete ? width.Millimetres : null,
                complete ? length.Millimetres : null,
                complete ? CoatingCode(template, card.References) : null));
        }

        await RequireScopeAsync(scope, cancellationToken);
        return new(items);
    }

    /// <summary>
    /// The opaque similarity key: family id, template id and release, then every dictionary-reference field of the
    /// template in ordinal key order with its stored code (an absent optional field is an empty value). Each part is
    /// length-prefixed so no code can collide with a separator.
    /// </summary>
    internal static string SimilarityKey(ProductFamilyV2 family, ProductTemplateV2 template, ProductReferences references)
    {
        var key = new StringBuilder();
        Append(key, family.Id.ToString("N", CultureInfo.InvariantCulture));
        Append(key, template.Id.ToString("N", CultureInfo.InvariantCulture));
        Append(key, template.Version);
        foreach (var field in template.Fields
                     .Where(field => field.Kind == ProductTemplateFieldKindV2.DictionaryReference)
                     .OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            var code = references.Attributes is not null
                && references.Attributes.TryGetValue(field.Key, out var value)
                && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? string.Empty
                    : string.Empty;
            Append(key, field.Key);
            Append(key, code);
        }

        return key.ToString();

        static void Append(StringBuilder builder, string part) => builder
            .Append(part.Length.ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(part);
    }

    /// <summary>
    /// KLN-D95: the stored code of the template's single coating field (the explicit "none" entry is a code like any
    /// other); null when the template has no coating field or the value is absent or blank, so the consumer fails closed.
    /// </summary>
    internal static string? CoatingCode(ProductTemplateV2 template, ProductReferences references)
    {
        var fields = template.Fields
            .Where(field => field.Kind == ProductTemplateFieldKindV2.DictionaryReference
                && string.Equals(field.Role, ProductTemplateFieldRolesV2.Coating, StringComparison.Ordinal))
            .ToArray();
        if (fields.Length != 1 || references.Attributes is null
            || !references.Attributes.TryGetValue(fields[0].Key, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var code = value.GetString();
        return string.IsNullOrWhiteSpace(code) ? null : code;
    }

    private static bool Matches(
        ProductManufacturingFamilyRevisionV1 family,
        decimal? thickness,
        decimal? width,
        decimal? length,
        ProductStockTechnicalMatchQueryV1 query) =>
        (!query.ProductFamilyId.HasValue || family.FamilyId == query.ProductFamilyId)
        && (!query.ThicknessMm.HasValue || thickness == query.ThicknessMm)
        && (!query.ThicknessMinMm.HasValue || thickness >= query.ThicknessMinMm)
        && (!query.ThicknessMaxMm.HasValue || thickness <= query.ThicknessMaxMm)
        && (!query.WidthMm.HasValue || width == query.WidthMm)
        && (!query.WidthMinMm.HasValue || width >= query.WidthMinMm)
        && (!query.WidthMaxMm.HasValue || width <= query.WidthMaxMm)
        && (!query.LengthMm.HasValue || length == query.LengthMm)
        && (!query.LengthMinMm.HasValue || length >= query.LengthMinMm)
        && (!query.LengthMaxMm.HasValue || length <= query.LengthMaxMm);

    private sealed record ProductStockDisplayReadResult(
        Guid ProductId,
        string ExpectedProductVersion,
        ProductStockDisplayIdentityV1? Identity,
        ProductManufacturingFamilyRevisionV1? Family,
        ProductManufacturingTemplateRevisionV1? Template,
        decimal? ThicknessMm,
        decimal? WidthMm,
        decimal? LengthMm,
        IReadOnlyList<ProductFieldError> Errors);

    private static ProductStockDisplayReadResult RejectedCore(
        ProductStockDisplaySelectionV1 selection,
        string field,
        string code) => new(selection.ProductId, selection.ExpectedProductVersion,
            null, null, null, null, null, null, [new ProductFieldError(field, code)]);

    private async Task<T> FencedAsync<T>(ProductStockDisplayReadScope scope, Func<Task<T>> read,
        CancellationToken cancellationToken)
    {
        T value;
        try
        {
            value = await read();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            await RequireScopeAsync(scope, cancellationToken);
            throw;
        }

        await RequireScopeAsync(scope, cancellationToken);
        return value;
    }

    private async Task<ProductStockDisplayReadScope> RequireScopeAsync(
        ProductStockDisplayReadScope? expected,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)
            || !company.IsResolved || company.CompanyId == Guid.Empty
            || !user.CanAccessCompany(company.CompanyId))
        {
            throw Denied();
        }

        var scope = new ProductStockDisplayReadScope(company.CompanyId, user.UserId);
        if (expected is not null && scope != expected) throw Denied();
        var grant = await authority.RevalidatePermissionScopeAsync(
            ProductPermissionManifestV1.OperationalSelectionRead, scope.CompanyId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!grant.IsGranted || !user.IsAuthenticated || !company.IsResolved
            || company.CompanyId != scope.CompanyId || user.UserId != scope.ActorId
            || !user.CanAccessCompany(scope.CompanyId))
        {
            throw Denied();
        }
        return scope;
    }

    private static ProductOperationException Denied() =>
        new(ProductSalesEligibilityService.AccessDeniedCode, 403);

    private sealed class ProductVersionKeyComparer : IEqualityComparer<(Guid ProductId, string ExpectedVersion)>
    {
        public static ProductVersionKeyComparer Instance { get; } = new();

        public bool Equals((Guid ProductId, string ExpectedVersion) x,
            (Guid ProductId, string ExpectedVersion) y) =>
            x.ProductId == y.ProductId
            && string.Equals(x.ExpectedVersion, y.ExpectedVersion, StringComparison.Ordinal);

        public int GetHashCode((Guid ProductId, string ExpectedVersion) value) =>
            HashCode.Combine(value.ProductId, StringComparer.Ordinal.GetHashCode(value.ExpectedVersion));
    }
}

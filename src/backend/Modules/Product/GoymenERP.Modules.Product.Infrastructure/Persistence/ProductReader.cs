using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>The read side for the eventual host service; it grants no command capability.</summary>
public sealed class ProductReader(ProductReadStore store, ProductCursorCodec cursors,
    IGroupSharedMasterAuthorizationService authority, ISettingsUnitIdentityCatalogV1? units = null)
{
    public Task<ProductPage> GetPageAsync(ProductListQuery query, CancellationToken cancellationToken) =>
        ReadAsync(async context =>
        {
            query = ProductQueryRules.Normalize(query);
            var position = query.Cursor is null ? null : cursors.Unprotect(context, query, query.Cursor);
            var page = await store.ReadPageAsync(context, query, position, cancellationToken);
            var groups = await store.ReadCodeGroupsAsync(context, cancellationToken);
            var names = groups.ToDictionary(group => group.Id, group => group.Name);
            var codes = await ReadUnitCodesAsync(cancellationToken);
            var views = page.Items.Select(row => ProductDraftView.FromProduct(row.RestoreProduct(), ProductCardPresentation.WithUnitLabels(
                new(names.GetValueOrDefault(row.GroupId), null, null, null), row.RestoreReferences().Units, codes, SettingsUnitIdentitiesV1.Piece))).ToArray();
            return new ProductPage(views, page.Next is null ? null : cursors.Protect(context, query, page.Next));
        }, cancellationToken);

    public Task<ProductCardView?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        ReadAsync<ProductCardView?>(async context =>
        {
            var row = await store.ReadByIdAsync(context, id, cancellationToken);
            if (row is null) return null;
            var groups = await store.ReadCodeGroupsAsync(context, cancellationToken);
            var label = groups.SingleOrDefault(group => group.Id == row.GroupId)?.Name;
            var product = row.RestoreProduct();
            var references = row.RestoreReferences();
            // PRD-CARD-1: the names a reopened card shows come from the released registry, resolved here. With no
            // release (Q6) they stay null and the screen shows "unavailable"; nothing is guessed from an id.
            var definition = await store.ReadFamilyDefinitionAsync(context, cancellationToken);
            var labels = ProductCardPresentation.Labels(label, definition, product.FamilyId, references);
            labels = ProductCardPresentation.WithUnitLabels(labels, references.Units, await ReadUnitCodesAsync(cancellationToken),
                SettingsUnitIdentitiesV1.Piece);
            return new(ProductDraftView.FromProduct(product, labels), references);
        }, cancellationToken);

    /// <summary>
    /// §10.2 / §15: the exact-name duplicate candidates, a WARNING read. Authority first (a caller without the
    /// global Read learns nothing, not even that the name is malformed), then the write path's name rule, then
    /// the store; the final authority check guards the answer like every other Product read.
    /// </summary>
    public Task<ProductDuplicateCandidates> GetDuplicateCandidatesAsync(ProductDuplicateQuery query,
        CancellationToken cancellationToken) =>
        ReadAsync(async context =>
        {
            query = ProductDuplicateRules.Normalize(query);
            var rows = await store.ReadExactNameAsync(context, query.Name!, query.ExcludeProductId,
                ProductDuplicateRules.MaximumCandidates, cancellationToken);
            var hasMore = rows.Count > ProductDuplicateRules.MaximumCandidates;
            var groups = await store.ReadCodeGroupsAsync(context, cancellationToken);
            var names = groups.ToDictionary(group => group.Id, group => group.Name);
            ProductDraftView View(ProductStoredRecord row) => ProductDraftView.FromProduct(
                row.RestoreProduct(), new(names.GetValueOrDefault(row.GroupId), null, null, null));
            var views = rows.Take(ProductDuplicateRules.MaximumCandidates).Select(View).ToArray();

            // URN-D25: only a saved card has technical values to compare; an unsaved name check has none.
            var technical = new List<ProductStoredRecord>();
            if (query.ExcludeProductId is Guid cardId
                && await store.ReadByIdAsync(context, cardId, cancellationToken) is { FamilyId: Guid familyId } card)
            {
                var definition = await store.ReadFamilyDefinitionAsync(context, cancellationToken);
                if (ProductTechnicalDuplicateKeyV1.Of(familyId, card.RestoreReferences(), definition) is { } key)
                {
                    await foreach (var member in store.ReadActiveFamilyMembersAsync(context, familyId, cardId, cancellationToken))
                    {
                        if (ProductTechnicalDuplicateKeyV1.Of(member.FamilyId, member.RestoreReferences(), definition) == key)
                            technical.Add(member);
                        if (technical.Count > ProductDuplicateRules.MaximumCandidates) break;
                    }
                }
            }

            return new ProductDuplicateCandidates(ProductDuplicateRules.ExactName, query.Name!, views, hasMore,
                technical.Take(ProductDuplicateRules.MaximumCandidates).Select(View).ToArray(),
                technical.Count > ProductDuplicateRules.MaximumCandidates);
        }, cancellationToken);

    public Task<IReadOnlyList<ProductCodeGroup>> GetCodeGroupsAsync(CancellationToken cancellationToken) =>
        ReadAsync(context => store.ReadCodeGroupsAsync(context, cancellationToken), cancellationToken);

    public Task<ProductReferenceOptions> GetReferenceOptionsAsync(ProductReferenceQuery query, CancellationToken cancellationToken) =>
        ReadAsync(async context =>
        {
            if (query.GroupId == Guid.Empty || query.ClassId == Guid.Empty)
                throw new ProductValidationException([new("query", "invalid_metadata")]);
            var groups = await store.ReadCodeGroupsAsync(context, cancellationToken);
            if (!groups.Any(group => group.Id == query.GroupId))
                throw new ProductValidationException([new("groupId", "invalid_reference")]);
            // ClassId is echoed only as the requested filter, never as a verified
            // catalogue entry. Families and templates come from a well-formed released
            // registry (PRD-FAM-1); units are Settings' company-independent identities
            // (PRD-UNIT-1; the source has no display name, so the code is shown). What
            // is not available stays listed as such, as do classes and tracking policies.
            var definition = await store.ReadFamilyDefinitionAsync(context, cancellationToken);
            IReadOnlyList<UnitIdentityV1> identities = units is null ? [] : await units.ListAsync(cancellationToken);
            var unavailable = new List<string> { "classes" };
            if (definition is null) unavailable.Add("families");
            if (identities.Count == 0) unavailable.Add("units");
            unavailable.Add("trackingPolicies");
            if (definition is null) unavailable.Add("templates");

            return new ProductReferenceOptions(query.GroupId, query.ClassId, [],
                [.. (definition?.Families ?? []).Select(family => new ProductReferenceOption(family.Id, family.Name))],
                [.. identities.Select(identity => new ProductUnitOption(identity.UnitId, identity.Code, identity.Code, identity.IsKilogram))],
                [],
                [.. ProductCardPresentation.Templates(definition)],
                unavailable,
                [.. ProductCardPresentation.FamilyFacts(definition)],
                [.. ProductCardPresentation.Dictionaries(definition)]);
        }, cancellationToken);

    private async Task<IReadOnlyDictionary<Guid, string>> ReadUnitCodesAsync(CancellationToken cancellationToken) =>
        (units is null ? [] : await units.ListAsync(cancellationToken)).ToDictionary(identity => identity.UnitId, identity => identity.Code);

    private async Task<T> ReadAsync<T>(Func<GroupSharedMasterReadContext, Task<T>> read, CancellationToken cancellationToken)
    {
        var initial = await AuthorizeAsync(cancellationToken);
        T result;
        try { result = await read(initial); }
        catch (OperationCanceledException) { throw; }
        catch
        {
            // A missing reference or projection failure can reveal what the query
            // observed just as a successful result can. Recheck before releasing
            // either outcome; keep the original error only if authority is stable.
            await EnsureUnchangedAuthorityAsync(initial, cancellationToken);
            throw;
        }
        await EnsureUnchangedAuthorityAsync(initial, cancellationToken);
        return result;
    }

    private async Task EnsureUnchangedAuthorityAsync(GroupSharedMasterReadContext initial, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = await AuthorizeAsync(cancellationToken);
        if (initial.LocalActorId != current.LocalActorId || initial.OriginCompanyId != current.OriginCompanyId
            || initial.AuthorityRevision != current.AuthorityRevision)
            throw new UnauthorizedAccessException("Product read authority changed during the request.");
    }

    private async Task<GroupSharedMasterReadContext> AuthorizeAsync(CancellationToken cancellationToken)
    {
        var snapshot = await authority.GetSnapshotAsync(GroupSharedMasterKind.Product, GroupSharedMasterOperation.Read, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return GroupSharedMasterReadContext.FromServerDecision(snapshot);
    }
}

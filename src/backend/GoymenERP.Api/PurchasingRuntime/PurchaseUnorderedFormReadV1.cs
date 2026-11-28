using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.PurchasingRuntime;

public sealed record PurchaseUnorderedFormPageV1<T>(IReadOnlyList<T> Items, bool SearchWindowFull);
public sealed record PurchaseUnorderedServiceOptionV1(Guid ServiceTypeId, string Code, string Name, string ServiceTypeVersion);
public sealed record PurchaseUnorderedUnitOptionV1(Guid UnitId, string Code, string DimensionCode, bool IsKilogram,
    Guid ProfileId, string ProfileVersion, int Scale);

/// <summary>ALS-D131: identity/version-only form selections. Existing native Settings and Cari owners remain
/// authoritative; no prices, balances, tax/account mappings, new catalogue or grant is projected.</summary>
public sealed class PurchaseUnorderedFormReadV1(ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, ICounterpartyUnorderedSupplierSelectionV1 suppliers,
    ISettingsReferenceListReaderV1 references, ISettingsUnitIdentityCatalogV1 units, ISettingsPrerequisiteProvider profiles)
{
    public async Task RequireAsync(CancellationToken token) { await Fresh(null, token); }
    public Task<PurchaseUnorderedFormPageV1<CounterpartyUnorderedSupplierV1>> SuppliersAsync(string? query, CancellationToken token)
        => Read(async scope =>
        {
            var value = await suppliers.SearchAsync(Query(query), 25, token);
            if (value.Items.Any(item => item.CompanyId != scope.CompanyId)) throw Invalid();
            return new PurchaseUnorderedFormPageV1<CounterpartyUnorderedSupplierV1>(value.Items.ToArray(), value.SearchWindowFull);
        }, token);
    public Task<PurchaseUnorderedFormPageV1<PurchaseUnorderedServiceOptionV1>> ServicesAsync(string? query, CancellationToken token)
        => Read(async scope =>
        {
            var search = Query(query);
            var list = await references.ListAsync(scope.CompanyId, SettingsReferenceListKindV1.ServiceType, token);
            if (list is null || list.CompanyId != scope.CompanyId || list.Kind != SettingsReferenceListKindV1.ServiceType
                || !list.Enabled || list.Entries is null) throw Invalid();
            var entries = list.Entries.Where(entry => entry.Active).ToArray();
            if (entries.Any(entry => entry.Id == Guid.Empty || entry.Version <= 0 || string.IsNullOrWhiteSpace(entry.Code)
                || string.IsNullOrWhiteSpace(entry.Name)) || entries.Select(entry => entry.Id).Distinct().Count() != entries.Length) throw Invalid();
            var selected = entries.Where(entry => Matches(search, entry.Code, entry.Name))
                .OrderBy(entry => entry.Code, StringComparer.Ordinal).ThenBy(entry => entry.Id).Take(26).ToArray();
            return new PurchaseUnorderedFormPageV1<PurchaseUnorderedServiceOptionV1>(selected.Take(25)
                .Select(entry => new PurchaseUnorderedServiceOptionV1(entry.Id, entry.Code, entry.Name, Text(entry.Version))).ToArray(), selected.Length > 25);
        }, token);
    public Task<PurchaseUnorderedFormPageV1<PurchaseUnorderedUnitOptionV1>> UnitsAsync(DateOnly day, string? query, CancellationToken token)
        => Read(async scope =>
        {
            var search = Query(query);
            var identities = await units.ListAsync(token);
            if (identities is null || identities.Any(identity => identity.UnitId == Guid.Empty || string.IsNullOrWhiteSpace(identity.Code)
                || string.IsNullOrWhiteSpace(identity.DimensionCode))
                || identities.Select(identity => identity.UnitId).Distinct().Count() != identities.Count) throw Invalid();
            var found = new List<PurchaseUnorderedUnitOptionV1>();
            foreach (var identity in identities.Where(identity => Matches(search, identity.Code, identity.DimensionCode))
                .OrderBy(identity => identity.Code, StringComparer.Ordinal).ThenBy(identity => identity.UnitId))
            {
                await Fresh(scope, token);
                UnitProfileV1 value;
                try { value = await profiles.GetUnitProfileAsync(identity.UnitId, day, token); }
                catch (SettingsPrerequisiteException error) when (error.Code == SettingsPrerequisiteCodesV1.UnitProfileNotFound) { continue; }
                await Fresh(scope, token);
                if (value is null || value.CompanyId != scope.CompanyId || value.UnitId != identity.UnitId
                    || value.UnitCode != identity.Code || value.DimensionCode != identity.DimensionCode || value.IsKilogram != identity.IsKilogram
                    || value.Profile is not { ProfileId: var id, Version: > 0 } || id == Guid.Empty
                    || value.Scale is < 0 or > 6 || value.IsKilogram && value.Scale > 3) throw Invalid();
                if (!value.IsActive || value.EffectiveFrom > day || value.EffectiveThrough is { } through && through < day) continue;
                found.Add(new(value.UnitId, value.UnitCode, value.DimensionCode, value.IsKilogram,
                    value.Profile.ProfileId, Text(value.Profile.Version), value.Scale));
                if (found.Count > 25) break;
            }
            return new PurchaseUnorderedFormPageV1<PurchaseUnorderedUnitOptionV1>(found.Take(25).ToArray(), found.Count > 25);
        }, token);
    private async Task<T> Read<T>(Func<Scope, Task<T>> read, CancellationToken token)
    {
        var scope = await Fresh(null, token);
        try { var value = await read(scope); await Fresh(scope, token); return value; }
        catch (OperationCanceledException) { throw; }
        catch (UnauthorizedAccessException) { throw new PurchasingServiceException(403, "forbidden"); }
        catch (SettingsPrerequisiteException error)
        { await Fresh(scope, token); throw new PurchasingServiceException(error.Code == "settings_access_denied" ? 403 : 503, error.Code == "settings_access_denied" ? "forbidden" : "service_unavailable"); }
        catch (PurchasingServiceException) { await Fresh(scope, token); throw; }
        catch { await Fresh(scope, token); throw Invalid(); }
    }
    private async Task<Scope> Fresh(Scope? expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.IsAuthenticated
            || string.IsNullOrWhiteSpace(user.UserId) || !user.CanAccessCompany(company.CompanyId)) throw new PurchasingServiceException(403, "forbidden");
        var scope = new Scope(company.CompanyId, user.UserId);
        if (expected is not null && expected != scope) throw new PurchasingServiceException(403, "forbidden");
        var grant = await authority.RevalidatePermissionScopeAsync(ErpPermissions.PurchasingGoodsReceiptsRecord, scope.CompanyId, token);
        token.ThrowIfCancellationRequested();
        if (grant is null || !grant.IsGranted || !grant.IsCompanyWide || !company.IsResolved || company.CompanyId != scope.CompanyId
            || !user.IsAuthenticated || user.UserId != scope.ActorId || !user.CanAccessCompany(scope.CompanyId)) throw new PurchasingServiceException(403, "forbidden");
        return scope;
    }
    private static string? Query(string? value)
    {
        value = value?.Trim();
        if (value is { Length: > 100 } || value?.Any(char.IsControl) == true) throw new PurchasingServiceException(400, "validation_failed");
        return string.IsNullOrEmpty(value) ? null : value;
    }
    private static bool Matches(string? query, string code, string name) => query is null
        || code.Contains(query, StringComparison.OrdinalIgnoreCase) || name.Contains(query, StringComparison.OrdinalIgnoreCase);
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static PurchasingServiceException Invalid() => new(503, "service_unavailable");
    private sealed record Scope(Guid CompanyId, string ActorId);
}

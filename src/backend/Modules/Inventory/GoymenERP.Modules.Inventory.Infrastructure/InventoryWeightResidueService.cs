using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// SAT-D532: the open weight residues and their approval by whoever approves stock counts. The percent and the weighers are read before
/// the store is called; the store compares them with the shipment it finds under the stock lock.
/// </summary>
internal sealed class InventoryWeightResidueService(ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority,
    IInventoryWeightResidueStoreV1 store, ISettingsWeighingToleranceProviderV1? tolerances = null,
    IInventoryShipmentWeigherReadPortV1? weighers = null) : IInventoryWeightResidueServiceV1
{
    private const string Permission = ErpPermissions.InventoryStockCountApprove;

    public async Task<InventoryWeightResiduesV1> ReadOpenAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        var percent = await PercentAsync(scope.CompanyId, cancellationToken);
        var facts = await store.ReadWeightResiduesAsync(InventoryWeightResidueApiV1.Window + 1, cancellationToken: cancellationToken);
        var shown = facts.Take(InventoryWeightResidueApiV1.Window).ToArray();
        var entered = await WeighersAsync(scope.CompanyId, shown, cancellationToken);
        await RequireAsync(scope, cancellationToken);
        return new(Text(percent), [.. shown.Select(fact =>
        {
            var known = entered[fact.ShipmentMovementId];
            return new InventoryWeightResidueV1(fact.LabelId, fact.LabelCode, fact.LabelVersion.ToString(CultureInfo.InvariantCulture),
                fact.ProductId, fact.LocationId, Kilograms.Of(fact.QuantityKg).ToString(), Kilograms.Of(fact.BookedKg).ToString(),
                Text(decimal.Round(fact.QuantityKg * 100m / fact.BookedKg, 3, MidpointRounding.AwayFromZero)), fact.ShippedAtUtc,
                known is not null && fact.IsBelow(percent), !IsSamePerson(fact, known, scope.ActorId), known is not null);
        })], facts.Count > InventoryWeightResidueApiV1.Window);
    }

    public async Task<InventoryWeightResiduesApprovedResultV1> ApproveAsync(ApproveInventoryWeightResiduesV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(null, cancellationToken);
        if (request.Labels is not { Count: > 0 and <= InventoryWeightResidueApiV1.Window } labels
            || labels.Any(label => label is null || label.LabelId == Guid.Empty))
            throw new InventoryStockCountException(400, InventoryStockCountCodesV1.ValidationFailed);
        var percent = await PercentAsync(scope.CompanyId, cancellationToken);
        var facts = await store.ReadWeightResiduesAsync(InventoryWeightResidueApiV1.Window, [.. labels.Select(label => label.LabelId).Distinct()],
            cancellationToken);
        var entered = await WeighersAsync(scope.CompanyId, facts, cancellationToken);
        return await store.ApproveWeightResiduesAsync(request, new(percent, entered),
            transport with { ActorId = scope.ActorId, PermissionCode = Permission, RoleCodes = scope.RoleCodes },
            token => RequireAsync(scope, token), cancellationToken);
    }

    internal static bool IsSamePerson(InventoryWeightResidueFactV1 fact, IReadOnlyList<string>? weighers, string actorId) =>
        new[] { fact.ShippedBy }.Concat(weighers ?? []).Any(person => string.Equals(person.Trim(), actorId.Trim(), StringComparison.OrdinalIgnoreCase));

    private async Task<decimal> PercentAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (tolerances is null) throw Unavailable();
        try
        {
            var read = await tolerances.GetWeighingTolerancesAsync(companyId, cancellationToken);
            return read.CompanyId == companyId ? read.ResidueApprovalPercent : throw Unavailable();
        }
        catch (SettingsPrerequisiteException exception)
        {
            throw Unavailable(exception);
        }
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>?>> WeighersAsync(Guid companyId,
        IEnumerable<InventoryWeightResidueFactV1> facts, CancellationToken cancellationToken)
    {
        var byLine = new Dictionary<(Guid, Guid), IReadOnlyList<string>?>();
        var result = new Dictionary<Guid, IReadOnlyList<string>?>();
        foreach (var fact in facts)
        {
            if (weighers is null || fact.LoadingInstructionId is not { } instruction || fact.LoadingInstructionLineId is not { } line)
            {
                result[fact.ShipmentMovementId] = null;
                continue;
            }

            if (!byLine.TryGetValue((instruction, line), out var people))
            {
                try
                {
                    byLine[(instruction, line)] = people = await weighers.ReadWeighersAsync(companyId, instruction, line, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // Not reading who weighed is not the same as nobody being named.
                    throw Unavailable(exception);
                }
            }

            // A shipment has a weight, so an empty answer names nobody: that is unknown, not "no one".
            result[fact.ShipmentMovementId] = people is { Count: > 0 } ? people : null;
        }

        return result;
    }

    private async Task<Scope> RequireAsync(Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
            throw new InventoryStockCountException(401, InventoryStockCountCodesV1.Unauthenticated);
        var scope = expected ?? new Scope(company.IsResolved ? company.CompanyId : Guid.Empty, user.UserId, []);
        if (scope.CompanyId == Guid.Empty || !Matches(scope)) throw Forbidden();
        var measured = await authority.RevalidatePermissionScopeAsync(Permission, scope.CompanyId, cancellationToken);
        return measured.IsGranted && measured.IsCompanyWide && Matches(scope)
            ? scope with { RoleCodes = [.. measured.RoleCodes.Order(StringComparer.Ordinal)] } : throw Forbidden();
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static string Text(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static InventoryStockCountException Forbidden() => new(403, InventoryStockCountCodesV1.Forbidden);

    private static InventoryStockCountException Unavailable(Exception? inner = null) => new(503, InventoryStockCountCodesV1.Unavailable, inner);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}

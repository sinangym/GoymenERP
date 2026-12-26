using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Codes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// URT-D127: who may do what with goods a subcontractor processed. Whoever may receive transfers records and takes back; a loss above the
/// tolerance is decided by the holder of production's closing exception (URT-D17); linking an invoiced service also needs the sight of costs.
/// </summary>
internal sealed class InventorySubcontractProcessingService(ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority,
    IInventorySubcontractProcessingStoreV1 store, TimeProvider clock, IInventoryLocationStatusPort? locations = null,
    IInventoryProductStockPort? products = null, ISettingsManufacturingToleranceProviderV1? tolerances = null,
    IInventorySubcontractCostCalculatorV1? calculator = null) : IInventorySubcontractProcessingServiceV1
{
    private const string Write = ErpPermissions.InventoryStockTransferWrite;
    private const string Approve = ErpPermissions.ManufacturingOrdersCloseExceptionApprove;
    private const string Cost = ErpPermissions.InventoryAverageCostRead;

    public async Task<InventorySubcontractProcessingsV1> ReadAsync(Guid subcontractOrderId, CancellationToken cancellationToken = default)
    {
        var scope = await MeasureAsync(Write, null, cancellationToken) ?? await RequireAsync(Approve, null, cancellationToken);
        var withCost = await MeasureAsync(Cost, scope, cancellationToken) is not null;
        var read = await store.ReadSubcontractProcessingsAsync(subcontractOrderId, scope.ActorId, withCost, cancellationToken);
        await RequireAsync(scope.Permission, scope, cancellationToken);
        if (withCost) await RequireAsync(Cost, scope, cancellationToken);
        return read;
    }

    public async Task<InventorySubcontractProcessingsWaitingV1> ReadWaitingAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(Approve, null, cancellationToken);
        var withCost = await MeasureAsync(Cost, scope, cancellationToken) is not null;
        var read = await store.ReadWaitingSubcontractProcessingsAsync(scope.ActorId, withCost, cancellationToken);
        await RequireAsync(Approve, scope, cancellationToken);
        if (withCost) await RequireAsync(Cost, scope, cancellationToken);
        return read;
    }

    public async Task<InventorySubcontractProcessingResultV1> RecordAsync(RecordInventorySubcontractProcessingV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(Write, null, cancellationToken);
        if (!InventorySubcontractProcessingRequestV1.IsWellFormed(request, InventoryBusinessDays.DayOf(clock.GetUtcNow())))
            throw Error(400, InventoryTransferCodesV1.ValidationFailed);
        await RequireLocationAsync(scope, request.LocationId, cancellationToken);
        var facts = new InventorySubcontractProcessingFactsV1(await RequireProductsAsync(request, cancellationToken), 0m, string.Empty);
        var (percent, source) = await ToleranceAsync(scope, request, cancellationToken);
        var withCost = await MeasureAsync(Cost, scope, cancellationToken) is not null;
        return await store.RecordSubcontractProcessingAsync(request, facts with { TolerancePercent = percent, ToleranceSource = source }, Calculate(scope),
            withCost, By(transport, scope), token => RequireAsync(Write, scope, token), cancellationToken);
    }

    public async Task<InventorySubcontractProcessingResultV1> DecideAsync(Guid processingId, DecideInventorySubcontractProcessingV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(Approve, null, cancellationToken);
        if (request.Approve && await store.ReadWaitingSubcontractLocationAsync(processingId, cancellationToken) is { } location)
            await RequireLocationAsync(scope, location, cancellationToken);
        var withCost = await MeasureAsync(Cost, scope, cancellationToken) is not null;
        return await store.DecideSubcontractProcessingAsync(processingId, request, Calculate(scope), withCost, By(transport, scope),
            token => RequireAsync(Approve, scope, token), cancellationToken);
    }

    public async Task<InventorySubcontractProcessingResultV1> ReverseAsync(Guid processingId, ReverseInventorySubcontractProcessingV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(Write, null, cancellationToken);
        var withCost = await MeasureAsync(Cost, scope, cancellationToken) is not null;
        return await store.ReverseSubcontractProcessingAsync(processingId, request, withCost, By(transport, scope),
            token => RequireAsync(Write, scope, token), cancellationToken);
    }

    public async Task<InventorySubcontractServiceCostResultV1> LinkServiceCostAsync(LinkInventorySubcontractServiceCostV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(transport);
        var scope = await RequireAsync(Write, null, cancellationToken);
        await RequireAsync(Cost, scope, cancellationToken);
        return await store.LinkSubcontractServiceCostAsync(request, Calculate(scope), By(transport, scope), async token =>
        {
            await RequireAsync(Write, scope, token);
            await RequireAsync(Cost, scope, token);
        }, cancellationToken);
    }

    /// <summary>A calculator that is missing or fails has no answer; the goods are recorded all the same, and their cost waits.</summary>
    private Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> Calculate(Scope scope) => async (input, token) =>
    {
        try
        {
            return calculator is null ? new(InventorySubcontractCostOutcomeV1.Unavailable) : await calculator.CalculateAsync(scope.CompanyId, input, token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(InventorySubcontractCostOutcomeV1.Unavailable);
        }
    };

    private async Task RequireLocationAsync(Scope scope, Guid locationId, CancellationToken cancellationToken)
    {
        var status = await AskAsync(() => locations?.ReadAsync(scope.CompanyId, locationId, cancellationToken));
        if (status is InventoryLocationStatus.NotFound or InventoryLocationStatus.Inactive or InventoryLocationStatus.External)
            throw Error(409, Codes.LocationNotUsable);
        if (status != InventoryLocationStatus.Active) throw Error(503, InventoryTransferCodesV1.Unavailable);
    }

    private async Task<IReadOnlyDictionary<Guid, InventorySubcontractProcessingProductV1>> RequireProductsAsync(
        RecordInventorySubcontractProcessingV1 request, CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, InventorySubcontractProcessingProductV1>();
        foreach (var group in request.Outputs.GroupBy(output => (output.ProductId, output.ProductVersion)))
        {
            var answer = await AskAsync(() => products?.EvaluateAsync(group.Key.ProductId, group.Key.ProductVersion, request.ReceivedOn, cancellationToken));
            // One card cannot be read at two versions in one return.
            if (!answer.IsEligible || found.ContainsKey(group.Key.ProductId)) throw Error(409, Codes.ProductNotUsable);
            if (string.IsNullOrWhiteSpace(answer.ProductCode) || string.IsNullOrWhiteSpace(answer.ProductName))
                throw Error(503, InventoryTransferCodesV1.Unavailable);
            // AG-020: the count is never derived from the kilograms.
            if (answer.TracksPieces && group.Any(output => output.PieceCount is null)) throw Error(409, Codes.PieceCountRequired);
            if (!answer.TracksPieces && group.Any(output => output.PieceCount is not null)) throw Error(400, InventoryTransferCodesV1.ValidationFailed);
            found.Add(group.Key.ProductId, new(answer.ProductCode, answer.ProductName));
        }

        return found;
    }

    /// <summary>ASSUMPTION-URTD17-1: the difference a production order of the same process may close with (URT-D6), without a line.</summary>
    private async Task<(decimal Percent, string Source)> ToleranceAsync(Scope scope, RecordInventorySubcontractProcessingV1 request, CancellationToken cancellationToken)
    {
        var profile = await AskAsync(() => tolerances?.GetScopedManufacturingToleranceAsync(request.Process, null, request.ReceivedOn, cancellationToken));
        return profile.CompanyId == scope.CompanyId && profile.Process == request.Process && profile.IsActive
            && profile.MassBalanceDifferenceTolerancePercent is >= 0m and var percent
                ? (percent, FormattableString.Invariant($"{profile.Profile.ProfileId:D}/v{profile.Profile.Version}"))
                : throw Error(503, InventoryTransferCodesV1.Unavailable);
    }

    /// <summary>An owner that is missing or fails is 503, never a guess.</summary>
    private static async Task<T> AskAsync<T>(Func<Task<T>?> ask)
    {
        try
        {
            return await (ask() ?? throw Error(503, InventoryTransferCodesV1.Unavailable)) ?? throw Error(503, InventoryTransferCodesV1.Unavailable);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or InventoryTransferException))
        {
            throw Error(503, InventoryTransferCodesV1.Unavailable, exception);
        }
    }

    private static InventoryCommandMetadata By(InventoryCommandMetadata transport, Scope scope) =>
        transport with { ActorId = scope.ActorId, PermissionCode = scope.Permission, RoleCodes = scope.RoleCodes };

    private async Task<Scope> RequireAsync(string permission, Scope? expected, CancellationToken cancellationToken) =>
        await MeasureAsync(permission, expected, cancellationToken) ?? throw Error(403, InventoryTransferCodesV1.Forbidden);

    /// <summary>Null when the permission is not held; somebody else, or another company, is refused.</summary>
    private async Task<Scope?> MeasureAsync(string permission, Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw Error(401, InventoryTransferCodesV1.Unauthenticated);
        var scope = expected ?? new Scope(company.IsResolved ? company.CompanyId : Guid.Empty, user.UserId, permission, []);
        if (scope.CompanyId == Guid.Empty || !Matches(scope)) throw Error(403, InventoryTransferCodesV1.Forbidden);
        var measured = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
        if (!Matches(scope)) throw Error(403, InventoryTransferCodesV1.Forbidden);
        return measured.IsGranted && measured.IsCompanyWide
            ? scope with { Permission = permission, RoleCodes = [.. measured.RoleCodes.Order(StringComparer.Ordinal)] } : null;
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static InventoryTransferException Error(int status, string code, Exception? inner = null) => new(status, code, inner);

    private sealed record Scope(Guid CompanyId, string ActorId, string Permission, IReadOnlyCollection<string> RoleCodes);
}

using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One native version-fenced current label read, not a stock calculator or immutable historical snapshot.</summary>
public sealed class InventoryLabelSummaryAiToolV1(IInventoryLabelDetailsV1? labels, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string ToolId = "inventory.label-summary.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "inventory.label.summary";
    public const string LabelIdField = "labelId";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Permissions = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Inventory", AiToolRiskClassV1.Read,
        AiDataClassV1.Internal, Permissions, [LabelIdField], null,
        new("inventory.label-summary.v1/input@1", "inventory.label-summary.v1/output@1",
            "inventory.label-summary.v1/no-price-no-people-no-free-text@1", "inventory.label-summary.v1/one-label@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+inventory.labels.read+inventory.balances.read@1",
            "IInventoryLabelDetailsV1.GetAsync@v1", "inventory.label-summary.v1/native-current-balances@1"),
        "Reads one current physical label by labelId through the existing version-fenced owner. Returns identity GUIDs, label version, native classification/document status, recorded physical/free/blocked kilograms, optional piece counts and positions exactly as answered. No names, codes, heat/coil numbers, print reasons, prices, costs, movement history, genealogy, totals recalculation or derived availability claims.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, [LabelIdField], out var args, out var invalid))
            return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(LabelIdField, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [LabelIdField]);
        if (labels is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } first) return new(first);
        InventoryLabelDetailV1 detail;
        try { detail = await labels.GetAsync(id.Value, cancellationToken); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(error is InventoryLabelDetailException native ? native.StatusCode switch
            { 401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound, 409 => AiToolOutcomeV1.Conflict, _ => AiToolOutcomeV1.Unavailable }
                : AiToolOutcomeV1.Unavailable);
        }
        cancellationToken.ThrowIfCancellationRequested();
        // All released collections are detached before the next external permission callback.
        var identity = detail?.Identity;
        var balances = detail?.Balances;
        var positions = balances?.Positions?.ToArray();
        var versionText = detail?.LabelVersion;
        if (await Fence() is { } after) return new(after);
        if (identity is null || identity.LabelId != id || identity.CompanyId != context.CompanyId
            || identity.ProductId == Guid.Empty || identity.LotId == Guid.Empty || identity.Lot?.Id != identity.LotId
            || !long.TryParse(versionText, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0
            || version.ToString(CultureInfo.InvariantCulture) != versionText
            || identity.Classification is not (null or "Standard" or "SecondQuality" or "Scrap")
            || identity.DocumentStatus is not ("Complete" or "PendingDocuments")
            || balances is null || balances.LabelId != id || positions is null
            || !Kg(balances.PhysicalKg) || !Kg(balances.FreeKg) || !Kg(balances.BlockedKg)
            || balances.PhysicalPieces is < 0 || balances.FreePieces is < 0 || balances.BlockedPieces is < 0
            || positions.Any(position => position is null || position.ProductId != identity.ProductId
                || position.LocationId == Guid.Empty || position.OwnerId == Guid.Empty || position.CustodianId == Guid.Empty
                || position.OwnerKind is not ("Company" or "Counterparty") || position.CustodianKind is not ("Company" or "Counterparty")
                || position.Block is not ("Free" or "Blocked") || !Kg(position.QuantityKg) || position.PieceCount is < 0)
            || positions.Select(position => (position.OwnerKind, position.OwnerId, position.CustodianKind,
                position.CustodianId, position.LocationId, position.ProductId, position.Block)).Distinct().Count() != positions.Length)
            return new(AiToolOutcomeV1.Unavailable);
        var content = new InventoryLabelSummaryAiContentV1(identity.LabelId, identity.CompanyId, versionText!, identity.ProductId,
            identity.LotId, identity.Classification, identity.DocumentStatus,
            new(balances.PhysicalKg, balances.FreeKg, balances.BlockedKg, balances.PhysicalPieces, balances.FreePieces,
                balances.BlockedPieces, positions.Select(position => new InventoryLabelSummaryAiPositionV1(position.OwnerKind,
                    position.OwnerId, position.CustodianKind, position.CustodianId, position.LocationId, position.ProductId,
                    position.Block, position.QuantityKg, position.PieceCount)).ToArray()));
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, identity.LabelId, "Stok etiketi özeti",
            AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            AuthorityRevalidationBatch? measured;
            try { measured = await authority.RevalidatePermissionScopesAsync(Permissions, context.CompanyId, cancellationToken); }
            catch (Exception error) when (error is not OperationCanceledException)
            { return Current() ? AiToolOutcomeV1.Unavailable : AiToolOutcomeV1.Denied; }
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            if (measured is { IsDenied: true } && measured.CompanyId == context.CompanyId) return AiToolOutcomeV1.Denied;
            // A pair of sequential measurements is not a coherent image. Unsupported or mismatched proofs stay closed.
            if (measured is null || measured.IsDenied || measured.CompanyId != context.CompanyId || measured.ActorId != context.ActorId
                || measured.Snapshot is null || measured.Snapshot.PermissionScopes.Count != Permissions.Length
                || Permissions.Any(permission => !measured.Snapshot.PermissionScopes.ContainsKey(permission))) return AiToolOutcomeV1.Unavailable;
            if (!measured.Snapshot.AllowedCompanyIds.Contains(context.CompanyId)
                || Permissions.Any(permission => measured.Snapshot.PermissionScopes[permission] is not { IsGranted: true, IsCompanyWide: true }))
                return AiToolOutcomeV1.Denied;
            return null;
        }
    }
    private static bool Kg(string? text)
    {
        if (!AiExactDecimalV1.TryParse(text, out var value)) return false;
        try { _ = Kilograms.Of(value); return true; }
        catch (InventoryRuleException) { return false; }
    }
}

public sealed record InventoryLabelSummaryAiContentV1(Guid LabelId, Guid CompanyId, string LabelVersion, Guid ProductId,
    Guid LotId, string? Classification, string DocumentStatus, InventoryLabelSummaryAiBalancesV1 Balances);
public sealed record InventoryLabelSummaryAiBalancesV1(string PhysicalKg, string FreeKg, string BlockedKg,
    int? PhysicalPieces, int? FreePieces, int? BlockedPieces, IReadOnlyList<InventoryLabelSummaryAiPositionV1> Positions);
public sealed record InventoryLabelSummaryAiPositionV1(string OwnerKind, Guid OwnerId, string CustodianKind, Guid CustodianId,
    Guid LocationId, Guid ProductId, string Block, string QuantityKg, int? PieceCount);

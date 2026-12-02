using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;

namespace GoymenERP.Api.Ai.Tools;

public sealed class SalesCustomerReturnSummaryAiToolV1(ISalesCustomerReturnService? returns, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string ToolId = "sales.customer-return-summary.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "sales.customer-return.summary";
    public const string ReturnIdField = "returnId";
    private static readonly string[] Fields = [ReturnIdField];
    private static readonly string[] Permissions = [SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Sales", AiToolRiskClassV1.Read, AiDataClassV1.Internal,
        Permissions, Fields, null, new(ToolId + "/input@1", ToolId + "/output@1", ToolId + "/native-identity-state-only@1", ToolId + "/exact-record@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+sales.returns.read+sales.orders.price.read@1",
            "ISalesCustomerReturnService.GetCustomerReturnAsync@v1", ToolId + "/no-amount-people-or-free-text@1"),
        "Reads one customer return INVOICE record by returnId through the native company-scoped owner. Releases only its identity, exact version text and closed native lifecycle state. No amounts, prices, names, notes, customer document numbers, dates, actor or decision reasons. Finalized is the return-invoice lifecycle, never physical goods return, stock receipt, payment, allocation completion or bank reconciliation. Does not infer a blocker, responsible person or deadline.");
    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var args, out var invalid)) return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(ReturnIdField, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [ReturnIdField]);
        if (returns is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } before) return new(before);
        SalesCustomerReturnView source;
        try { source = await returns.GetCustomerReturnAsync(id.Value, token); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(error is SalesDraftServiceException native ? native.Status switch
            { 401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound, 409 => AiToolOutcomeV1.Conflict, _ => AiToolOutcomeV1.Unavailable }
                : AiToolOutcomeV1.Unavailable);
        }
        if (await Fence() is { } after) return new(after);
        // This native DTO has no CompanyId. Tenant proof belongs to the native current-company read, not a fabricated field.
        if (source is null || source.Id != id || !long.TryParse(source.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            || version < 1 || source.Version != version.ToString(CultureInfo.InvariantCulture)
            || source.State is null || !Enum.GetNames<SalesCustomerReturnState>().Contains(source.State, StringComparer.Ordinal)) return new(AiToolOutcomeV1.Unavailable);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(new SalesCustomerReturnSummaryAiContentV1(source.Id, source.Version, source.State), Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, source.Id, "Müşteri iade faturası kayıtlı durum kanıtı",
            AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));
        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            token.ThrowIfCancellationRequested(); if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, context.ActorId, token);
            token.ThrowIfCancellationRequested(); return Current() ? refusal : AiToolOutcomeV1.Denied;
        }
    }
}
public sealed record SalesCustomerReturnSummaryAiContentV1(Guid ReturnId, string Version, string State);

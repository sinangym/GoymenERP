using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Requests;
using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>Two exact native Purchasing owners, one metadata-only projection and current authority fence.</summary>
public sealed class PurchasingNeedAndServiceSummaryAiToolV1(bool serviceOrder, IPurchasingService? requests,
    IPurchaseServiceOrderServiceV1? services, ICompanyContext? company, ICurrentUser? user,
    IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string RequestToolId = "purchasing.request-summary.v1";
    public const string ServiceToolId = "purchasing.service-order-summary.v1";
    public const string RequestTargetKind = "purchasing.request.summary";
    public const string ServiceTargetKind = "purchasing.service-order.summary";
    public const string RequestIdField = "requestId";
    public const string ServiceIdField = "serviceOrderId";
    public const string ToolVersion = "1";
    private static readonly string[] Permissions = [PurchasingPermissionManifestV1.OrdersRead];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private string Field => serviceOrder ? ServiceIdField : RequestIdField;
    private string TargetKind => serviceOrder ? ServiceTargetKind : RequestTargetKind;
    public AiToolDescriptorV1 Descriptor { get; } = DescriptorFor(serviceOrder);
    public static AiToolDescriptorV1 DescriptorFor(bool serviceOrder)
    {
        var tool = serviceOrder ? ServiceToolId : RequestToolId;
        return new(tool, ToolVersion, "Purchasing", AiToolRiskClassV1.Read, AiDataClassV1.Internal, Permissions,
            [serviceOrder ? ServiceIdField : RequestIdField], null,
            new(tool + "/input@1", tool + "/output@1", tool + "/native-identity-state-only@1", tool + "/exact-record@1",
                "contracts/ai/tool-catalog-v1.json", "ai.panel.use+purchasing.orders.read@1",
                serviceOrder ? "IPurchaseServiceOrderServiceV1.ReadAsync@v1" : "IPurchasingService.GetRequestDetailAsync@v1",
                tool + "/no-amount-people-or-free-text@1"),
            "Reads exactly one native " + (serviceOrder ? "service purchase/subcontract order by serviceOrderId" : "purchase request by requestId")
            + ". Releases only native record identity, exact version text, closed lifecycle status and, for a service order, its closed native kind. No amounts, quantities, prices, names, notes, actors, decision reasons or inferred blockers/deadlines. A request approval is not an order, a service-order approval is not physical receipt, and no status proves invoice, payment or completion of another module.");
    }
    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, [Field], out var args, out var invalid)) return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(Field, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [Field]);
        if ((serviceOrder ? services is null : requests is null) || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } before) return new(before);
        Guid returnedId; Guid returnedCompany; string? version; string? status; string? kind = null;
        try
        {
            if (serviceOrder)
            {
                var source = await services!.ReadAsync(id.Value, token);
                if (await Fence() is { } after) return new(after);
                if (source is null) return new(AiToolOutcomeV1.Unavailable);
                returnedId = source.OrderId; returnedCompany = source.CompanyId; version = source.Version; status = source.Status; kind = source.Kind;
            }
            else
            {
                var source = await requests!.GetRequestDetailAsync(id.Value, token);
                if (await Fence() is { } after) return new(after);
                if (source?.Request is not { } header) return new(AiToolOutcomeV1.Unavailable);
                returnedId = header.Id; returnedCompany = header.CompanyId; version = header.Version; status = header.Status;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(error is PurchasingServiceException native ? native.Status switch
            { 401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound, 409 => AiToolOutcomeV1.Conflict, _ => AiToolOutcomeV1.Unavailable }
                : AiToolOutcomeV1.Unavailable);
        }
        if (returnedId != id || returnedCompany != context.CompanyId || !long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 1 || version != parsed.ToString(CultureInfo.InvariantCulture) || status is null
            || !(serviceOrder ? Enum.GetNames<PurchaseServiceOrderStatus>().Contains(status, StringComparer.Ordinal)
                : Enum.GetNames<PurchaseRequestStatus>().Contains(status, StringComparer.Ordinal))
            || serviceOrder && (kind is null || !Enum.GetNames<PurchaseServiceOrderKind>().Contains(kind, StringComparer.Ordinal))) return new(AiToolOutcomeV1.Unavailable);
        var content = new PurchasingRecordLifecycleAiContentV1(returnedId, version, status, kind);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(Descriptor.ToolId, ToolVersion, TargetKind, returnedId,
            serviceOrder ? "Hizmet alış siparişi kayıtlı durum kanıtı" : "Satın alma talebi kayıtlı durum kanıtı",
            AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            token.ThrowIfCancellationRequested(); if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, token);
            token.ThrowIfCancellationRequested(); return Current() ? refusal : AiToolOutcomeV1.Denied;
        }
    }
}
public sealed record PurchasingRecordLifecycleAiContentV1(Guid RecordId, string Version, string Status, string? Kind);

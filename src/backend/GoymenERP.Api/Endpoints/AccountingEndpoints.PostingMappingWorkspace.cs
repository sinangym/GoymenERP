using System.Text.Json;
using GoymenERP.Api.OpenApi;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class AccountingEndpoints
{
    public static IEndpointRouteBuilder MapAccountingPostingMappingWorkspaceV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/accounting/posting-account-mappings/workspace", async (
            AccountingPostingAccountMappingServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.WorkspaceAsync(token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("GetAccountingPostingAccountMappingWorkspaceV1")
            .Produces<AccountingPostingAccountMappingWorkspaceV1>().WithReadProblems(notFound: false);
        endpoints.MapPost("/api/v1/accounting/posting-account-mappings/classification-preview", async (
            AccountingFiscalClassificationPreviewRequestV1 request, AccountingPostingAccountMappingServiceV1 service,
            HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.PreviewClassificationAsync(request, token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("PreviewAccountingFiscalClassificationV1")
            .Produces<AccountingFiscalClassificationPreviewV1>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        endpoints.MapPost("/api/v1/accounting/fiscal-classifications/shares", async (
            AccountingFiscalClassificationServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            if (http.Request.Query.Count != 0) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            RecordAccountingFiscalClassificationSharesV1? request;
            try
            {
                using var document = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: token);
                RejectFiscalShareDuplicateMembers(document.RootElement);
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("shares", out var quantities) || quantities.ValueKind != JsonValueKind.Array
                    || quantities.GetArrayLength() is < 1 or > 2
                    || quantities.EnumerateArray().Any(share => share.ValueKind != JsonValueKind.Object
                        || !share.TryGetProperty("quantity", out var quantity) || quantity.ValueKind != JsonValueKind.Number
                        || !AccountingSourceDocumentAmountsV1.TryParse(quantity.GetRawText(), out var exact) || exact <= 0
                        || decimal.Round(exact, 6) != exact)) throw new JsonException();
                request = document.RootElement.Deserialize<RecordAccountingFiscalClassificationSharesV1>(new JsonSerializerOptions(JsonSerializerDefaults.Web)
                    { PropertyNameCaseInsensitive = false });
            }
            catch (JsonException) { return Problem(400, AccountingApiCodes.RequestInvalid, "request"); }
            if (request is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.RecordAsync(request, key, token));
        })
            .RequireCompanyContext().RequireAuthorization(AccountingFiscalClassificationPermissionNamesV1.Manage)
            .WithName("RecordAccountingFiscalClassificationSharesV1")
            .Accepts<RecordAccountingFiscalClassificationSharesV1>("application/json")
            .Produces<AccountingFiscalClassificationWriteV1>().WithIdempotencyContract(200, 409)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return endpoints;
    }
    private static void RejectFiscalShareDuplicateMembers(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException();
                RejectFiscalShareDuplicateMembers(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RejectFiscalShareDuplicateMembers(item);
    }
}

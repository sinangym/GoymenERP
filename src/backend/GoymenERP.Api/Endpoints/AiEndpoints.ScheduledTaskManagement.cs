using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Endpoints;

public static partial class AiEndpoints
{
    private static void MapScheduledTaskManagementEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/ai/scheduled-task-management").WithTags("Ai")
            .RequireAuthorization(SettingsAiGatewayPermissionsV1.Manage).RequireCompanyContext();
        group.MapGet("", async (HttpContext http, IAiScheduledTaskServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, IOptions<AiRuntimeOptions> runtime,
            IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token) =>
        {
            NoStore(http);
            if (http.Request.Query.Keys.Any(key => key is not ("offset" or "take"))) return ScheduledProblem(400);
            static int? Number(HttpContext context, string key, int fallback) => !context.Request.Query.TryGetValue(key, out var values)
                ? fallback : values.Count == 1 && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                    && values[0] == value.ToString(CultureInfo.InvariantCulture) ? value : null;
            var offset = Number(http, "offset", 0); var take = Number(http, "take", 20);
            if (offset is null or < 0 || take is null or < 1 or > 100 || offset > int.MaxValue - take) return ScheduledProblem(400);
            var captured = ScheduledCapture(company, user, correlation);
            if (captured is null) return ScheduledProblem(403);
            try
            {
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                var page = await service.ReadManagementPageAsync(offset.Value, take.Value,
                    new("management-read", captured.Correlation, captured.Causation), token);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                if (page?.Items is null || page.Items.Count > take || page.Items.Select(x => x.Task.TaskId).Distinct().Count() != page.Items.Count
                    || page.Items.Any(x => !ValidManagedScheduledTask(x.Task, x.Task.TaskId, captured.Company)
                        || x.LastRunSlotUtc is { Offset: var offsetUtc } && offsetUtc != TimeSpan.Zero
                        || x.LastRunAtUtc is { Offset: var actualOffset } && actualOffset != TimeSpan.Zero
                        || x.StopReason is not (null or "stopped-authority"))) return ScheduledProblem(503);
                return Results.Json(new AiScheduledTaskManagementApiPageV1(page.Items.Select(x =>
                    new AiScheduledTaskManagementApiItemV1(AiScheduledTaskApiViewV1.FromNative(x.Task), x.LastRunSlotUtc, x.StopReason, x.LastRunAtUtc)).ToArray(), page.HasMore));
            }
            catch (AiScheduledTaskException error) { return ScheduledProblem(error.Status, error.Code); }
        }).WithName("GetCompanyAiScheduledTaskMetadataV1").Produces<AiScheduledTaskManagementApiPageV1>()
            .ProducesErpBadRequest(ScheduledTaskInvalid).AllowsEmptyErpBadRequestBody().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();

        group.MapPost("/{taskId:guid}/close", async (Guid taskId, HttpContext http, IAiScheduledTaskServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, IOptions<AiRuntimeOptions> runtime,
            IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token) =>
        {
            NoStore(http);
            if (taskId == Guid.Empty || http.Request.Query.Count != 0 || !http.Request.Headers.TryGetValue("Idempotency-Key", out var keys)
                || keys.Count != 1 || !ScheduledToken(keys[0], 128) || keys[0]!.Contains(',')) return ScheduledProblem(400);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            AiScheduledTaskManagementCloseRequestV1? request;
            try
            {
                using var body = await JsonDocument.ParseAsync(http.Request.Body, new JsonDocumentOptions { MaxDepth = 16 }, token);
                if (body.RootElement.ValueKind != JsonValueKind.Object) return ScheduledProblem(400);
                var fields = body.RootElement.EnumerateObject().ToArray();
                if (fields.Length != 2 || fields.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != 2
                    || fields.Any(x => x.Name is not ("ownerActorId" or "expectedVersion") || x.Value.ValueKind != JsonValueKind.String)) return ScheduledProblem(400);
                request = body.RootElement.Deserialize<AiScheduledTaskManagementCloseRequestV1>(ScheduledTaskJson);
            }
            catch (JsonException) { return ScheduledProblem(400); }
            if (request is null || !ScheduledToken(request.OwnerActorId, 128)) return ScheduledProblem(400);
            var captured = ScheduledCapture(company, user, correlation);
            if (captured is null) return ScheduledProblem(403);
            try
            {
                var expected = ScheduledVersion(request.ExpectedVersion);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                var result = await service.CloseForManagerAsync(taskId, request.OwnerActorId, expected,
                    new(keys[0]!, captured.Correlation, captured.Causation), token);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                if (result.Status == 409 && result.Code is { } conflict && ScheduledConflicts.Contains(conflict, StringComparer.Ordinal))
                { ScheduledReplay(http, result); return ScheduledProblem(409, conflict); }
                if (result.Status != 200 || result.Code is not null || result.Run is not null || result.Task is not { } task
                    || !ValidManagedScheduledTask(task, taskId, captured.Company) || task.OwnerActorId != request.OwnerActorId
                    || task.Version != checked(expected + 1) || task.State != AiScheduledTaskStateV1.Closed
                    || !ScheduledToken(result.OriginalCorrelationId, 128)
                    || !result.IsReplay && result.OriginalCorrelationId != captured.Correlation) return ScheduledProblem(503);
                ScheduledReplay(http, result);
                return Results.Json(new AiScheduledTaskApiResponseV1(AiScheduledTaskApiViewV1.FromNative(task), result.IsReplay, result.OriginalCorrelationId));
            }
            catch (AiScheduledTaskException error) { return ScheduledProblem(error.Status, error.Code); }
        }).WithName("CloseCompanyAiScheduledTaskV1").Accepts<AiScheduledTaskManagementCloseRequestV1>("application/json")
            .WithIdempotencyContract(200, 409).Produces<AiScheduledTaskApiResponseV1>()
            .ProducesErpBadRequest(ScheduledTaskInvalid).AllowsEmptyErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(ScheduledConflicts).ProducesErpCodeLessNotFound().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
    }

    private static bool ValidManagedScheduledTask(AiScheduledTaskViewV1 task, Guid id, Guid company) =>
        id != Guid.Empty && task.TaskId == id && task.CompanyId == company && ScheduledToken(task.OwnerActorId, 128)
        && task.Version > 0 && task.Version < long.MaxValue && task.Purpose == AiScheduledTaskPurposesV1.MorningSummary
        && task.Effect is (AiScheduledTaskEffectV1.Read or AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification)
        && Enum.IsDefined(task.State) && ScheduledToken(task.ScheduleVersion, 256);
}

public sealed record AiScheduledTaskManagementCloseRequestV1(string OwnerActorId, string ExpectedVersion);
public sealed record AiScheduledTaskManagementApiItemV1(AiScheduledTaskApiViewV1 Task, DateTimeOffset? LastRunSlotUtc, string? StopReason,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? LastRunAtUtc = null);
public sealed record AiScheduledTaskManagementApiPageV1(IReadOnlyList<AiScheduledTaskManagementApiItemV1> Items, bool HasMore);

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace GoymenERP.Api.Endpoints;

public static partial class AiEndpoints
{
    private const string ScheduledTaskInvalid = "ai_scheduled_task_invalid";
    private static readonly JsonSerializerOptions ScheduledTaskJson = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true };
    private static readonly string[] ScheduledConflicts = ["ai_scheduled_task_exists", "ai_scheduled_task_active_limit",
        "ai_scheduled_task_schedule_changed", "ai_scheduled_task_idempotency_conflict", "ai_scheduled_task_version_conflict", "ai_scheduled_task_closed", "ai_scheduled_task_purpose_changed", "ai_scheduled_task_slot_already_recorded", "ai_scheduled_task_not_active"];

    // Root composes this once. Execution is explicit/current-owner and read-only; no manager, timer or model dispatch.
    private static void MapScheduledTaskEndpoints(IEndpointRouteBuilder endpoints)
    {
        MapScheduledTaskManagementEndpoints(endpoints);
        endpoints.MapGet("/api/v1/ai/scheduled-tasks", async (HttpContext http, [FromServices] IAiScheduledTaskServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token) =>
        {
            NoStore(http);
            if (http.Request.Query.Keys.Any(key => key is not ("offset" or "take"))) return ScheduledProblem(400);
            static int? Number(HttpContext context, string key, int fallback)
            {
                if (!context.Request.Query.TryGetValue(key, out var values)) return fallback;
                return values.Count == 1 && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                    && values[0] == value.ToString(CultureInfo.InvariantCulture) ? value : null;
            }
            var offset = Number(http, "offset", 0); var take = Number(http, "take", 20);
            if (offset is null or < 0 || take is null or < 1 or > 100 || offset > int.MaxValue - take) return ScheduledProblem(400);
            var captured = ScheduledCapture(company, user, correlation);
            if (captured is null) return ScheduledProblem(403);
            try
            {
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                var page = await service.ReadOwnPageAsync(offset.Value, take.Value, token);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                if (page is null || page.Items is null || page.Items.Count > take.Value
                    || page.Items.Any(item => item is null || !ValidScheduledView(item, item.TaskId, captured))
                    || page.Items.Select(item => item.TaskId).Distinct().Count() != page.Items.Count) return ScheduledProblem(503);
                return Results.Json(new AiScheduledTaskApiPageV1(page.Items.Select(AiScheduledTaskApiViewV1.FromNative).ToArray(), page.HasMore));
            }
            catch (AiScheduledTaskException error) { return ScheduledProblem(error.Status, error.Code); }
        }).WithName("GetOwnAiScheduledTasksV1").WithTags("Ai").RequireAuthorization().RequireCompanyContext()
            .Produces<AiScheduledTaskApiPageV1>().ProducesErpBadRequest(ScheduledTaskInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();

        var group = endpoints.MapGroup("/api/v1/ai/scheduled-tasks/{taskId:guid}")
            .WithTags("Ai").RequireAuthorization().RequireCompanyContext();
        group.MapGet("/summary", async (Guid taskId, HttpContext http, [FromServices] IAiScheduledTaskServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token) =>
        {
            NoStore(http);
            if (taskId == Guid.Empty || http.Request.Query.Count != 0) return ScheduledProblem(400);
            var captured = ScheduledCapture(company, user, correlation);
            if (captured is null) return ScheduledProblem(403);
            try
            {
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                var run = await service.ReadOwnLatestSummaryAsync(taskId, token);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                if (run is null) return Results.NoContent();
                if (run.CompanyId != captured.Company || run.TaskId != taskId || run.OwnerActorId != captured.Actor
                    || run.TaskVersion <= 0 || run.Summary is not { } summary || !summary.IsBoundTo(run)) return ScheduledProblem(503);
                return Results.Json(AiScheduledTaskRunApiReceiptV1.FromNative(run));
            }
            catch (AiScheduledTaskException error) { return ScheduledProblem(error.Status, error.Code); }
        }).WithName("GetOwnAiScheduledTaskSummaryV1").Produces<AiScheduledTaskRunApiReceiptV1>().Produces(204)
            .ProducesErpBadRequest(ScheduledTaskInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        group.MapGet("", async (Guid taskId, HttpContext http, [FromServices] IAiScheduledTaskServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token) =>
        {
            NoStore(http);
            if (taskId == Guid.Empty || http.Request.Query.Count != 0) return ScheduledProblem(400);
            var captured = ScheduledCapture(company, user, correlation);
            if (captured is null) return ScheduledProblem(403);
            try
            {
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                var current = await service.ReadOwnAsync(taskId, token);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                return current is null ? ScheduledProblem(404) : ValidScheduledView(current, taskId, captured)
                    ? Results.Json(AiScheduledTaskApiViewV1.FromNative(current)) : ScheduledProblem(503);
            }
            catch (AiScheduledTaskException error) { return ScheduledProblem(error.Status, error.Code); }
        }).WithName("GetOwnAiScheduledTaskV1").Produces<AiScheduledTaskApiViewV1>()
            .ProducesErpBadRequest(ScheduledTaskInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpCodeLessNotFound().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();

        MapScheduledCommand<AiScheduledTaskCreateRequestV1>(group, "", "CreateOwnAiScheduledTaskV1", 201,
            ["purpose", "effect", "scheduleVersion"], (request, service, id, metadata, token) =>
                service.CreateAsync(id, new(request.Purpose, request.Effect, request.ScheduleVersion), metadata, token),
            request => (1, AiScheduledTaskStateV1.Active, request.Purpose, request.Effect, request.ScheduleVersion));
        MapScheduledCommand<AiScheduledTaskUpdateRequestV1>(group, "/update", "UpdateOwnAiScheduledTaskV1", 200,
            ["expectedVersion", "purpose", "effect", "scheduleVersion", "active"], (request, service, id, metadata, token) =>
                service.UpdateAsync(id, ScheduledVersion(request.ExpectedVersion), new(request.Purpose, request.Effect, request.ScheduleVersion), request.Active, metadata, token),
            request => (checked(ScheduledVersion(request.ExpectedVersion) + 1), request.Active ? AiScheduledTaskStateV1.Active : AiScheduledTaskStateV1.Paused,
                request.Purpose, request.Effect, request.ScheduleVersion));
        MapScheduledCommand<AiScheduledTaskVersionRequestV1>(group, "/pause", "PauseOwnAiScheduledTaskV1", 200,
            ["expectedVersion"], (request, service, id, metadata, token) => service.PauseAsync(id, ScheduledVersion(request.ExpectedVersion), metadata, token),
            request => (checked(ScheduledVersion(request.ExpectedVersion) + 1), AiScheduledTaskStateV1.Paused, null, null, null));
        MapScheduledCommand<AiScheduledTaskVersionRequestV1>(group, "/close", "CloseOwnAiScheduledTaskV1", 200,
            ["expectedVersion"], (request, service, id, metadata, token) => service.CloseAsync(id, ScheduledVersion(request.ExpectedVersion), metadata, token),
            request => (checked(ScheduledVersion(request.ExpectedVersion) + 1), AiScheduledTaskStateV1.Closed, null, null, null));
        MapScheduledCommand<AiScheduledTaskRunApiRequestV1>(group, "/run-current", "RunOwnAiScheduledTaskV1", 200,
            ["expectedVersion", "slotUtc", "scheduleVersion"], (request, service, id, metadata, token) =>
                service.RunCurrentAsync(id, new(ScheduledVersion(request.ExpectedVersion), ScheduledSlot(request.SlotUtc), request.ScheduleVersion), metadata, token),
            request => (ScheduledVersion(request.ExpectedVersion), AiScheduledTaskStateV1.Active,
                AiScheduledTaskPurposesV1.MorningSummary, null, request.ScheduleVersion),
            request => ScheduledSlot(request.SlotUtc));
    }

    private static void MapScheduledCommand<T>(RouteGroupBuilder group, string path, string name, int success,
        string[] fields, Func<T, IAiScheduledTaskServiceV1, Guid, AiScheduledTaskMetadataV1, CancellationToken, Task<AiScheduledTaskResponseV1>> command,
        Func<T, (long Version, AiScheduledTaskStateV1 State, string? Purpose, AiScheduledTaskEffectV1? Effect, string? Schedule)> expected, Func<T, DateTimeOffset>? runSlot = null) where T : class
    {
        group.MapPost(path, async (Guid taskId, HttpContext http, [FromServices] IAiScheduledTaskServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token) =>
        {
            NoStore(http);
            if (taskId == Guid.Empty || http.Request.Query.Count != 0 || !correlation.IsResolved
                || !http.Request.Headers.TryGetValue("Idempotency-Key", out var keys) || keys.Count != 1
                || keys[0] is not { Length: > 0 and <= 128 } key || !ScheduledToken(key, 128) || key.Contains(',')) return ScheduledProblem(400);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            T? request;
            try
            {
                using var json = await JsonDocument.ParseAsync(http.Request.Body, new JsonDocumentOptions { MaxDepth = 16 }, token);
                if (json.RootElement.ValueKind != JsonValueKind.Object) return ScheduledProblem(400);
                var members = json.RootElement.EnumerateObject().Select(member => member.Name).ToArray();
                if (members.Length != fields.Length || members.Distinct(StringComparer.Ordinal).Count() != fields.Length
                    || !members.All(member => fields.Contains(member, StringComparer.Ordinal))) return ScheduledProblem(400);
                if (json.RootElement.EnumerateObject().Any(member => member.Name == "active"
                    ? member.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    : member.Name == "effect" ? member.Value.ValueKind != JsonValueKind.Number || !member.Value.TryGetInt32(out _)
                    : member.Value.ValueKind != JsonValueKind.String)) return ScheduledProblem(400);
                request = json.RootElement.Deserialize<T>(ScheduledTaskJson);
            }
            catch (JsonException) { return ScheduledProblem(400); }
            if (request is null) return ScheduledProblem(400);
            var captured = ScheduledCapture(company, user, correlation);
            if (captured is null) return ScheduledProblem(403);
            try
            {
                var target = expected(request); // Validates canonical native Int64 before any owner call.
                var slot = runSlot?.Invoke(request);
                if (target.Purpose is not null && !ScheduledToken(target.Purpose, 256)
                    || target.Schedule is not null && !ScheduledToken(target.Schedule, 256)) return ScheduledProblem(400);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                var result = await command(request, service, taskId, new(key, captured.Correlation, captured.Causation), token);
                RequireScheduledCurrent(captured, company, user, correlation, runtime, feature, token);
                if (result is null || slot is null && result.Run is not null || !ScheduledToken(result.OriginalCorrelationId, 128)
                    || !result.IsReplay && result.OriginalCorrelationId != captured.Correlation
                    || result.Task is { } returned && !ValidScheduledView(returned, taskId, captured)) return ScheduledProblem(503);
                if (slot is not null && result.Status == 403 && result.Code == "ai_scheduled_task_owner_authority_revoked"
                    && result.Run is null && (result.Task is null || result.Task is { State: AiScheduledTaskStateV1.StoppedForAuthority } stopped
                        && stopped.Version == checked(target.Version + 1))) return ScheduledProblem(403);
                if (result.Status == 409 && result.Code is { } conflict && ScheduledConflicts.Contains(conflict, StringComparer.Ordinal))
                {
                    ScheduledReplay(http, result);
                    return ScheduledProblem(409, conflict);
                }
                if (result.Status != success || result.Code is not null || result.Task is not { } view
                    || !ValidScheduledView(view, taskId, captured) || view.Version != target.Version || view.State != target.State
                    || target.Purpose is not null && view.Purpose != target.Purpose || target.Effect is not null && view.Effect != target.Effect
                    || target.Schedule is not null && view.ScheduleVersion != target.Schedule) return ScheduledProblem(503);
                if (slot is not null)
                {
                    if (result.Run is not { } run || run.CompanyId != captured.Company || run.TaskId != taskId
                        || run.OwnerActorId != captured.Actor || run.TaskVersion != target.Version || run.SlotUtc.Offset != TimeSpan.Zero || run.SlotUtc != slot
                        || run.ScheduleVersion != target.Schedule || run.RecordedAtUtc.Offset != TimeSpan.Zero
                        || !(view.Effect == AiScheduledTaskEffectV1.Read && run.Summary is null
                                && (run.Outcome == "read" && run.SourceReceiptId is not null && run.SourceReceiptId != Guid.Empty
                                    || run.Outcome == "no-content" && run.SourceReceiptId is null)
                            || view.Effect == AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification
                                && run.Summary is { } summary && summary.IsBoundTo(run)))
                        return ScheduledProblem(503);
                    ScheduledReplay(http, result);
                    return Results.Json(new AiScheduledTaskRunApiResponseV1(AiScheduledTaskApiViewV1.FromNative(view),
                        AiScheduledTaskRunApiReceiptV1.FromNative(run),
                        result.IsReplay, result.OriginalCorrelationId));
                }
                ScheduledReplay(http, result);
                return Results.Json(new AiScheduledTaskApiResponseV1(AiScheduledTaskApiViewV1.FromNative(view), result.IsReplay,
                    result.OriginalCorrelationId), statusCode: success);
            }
            catch (AiScheduledTaskException error) { return ScheduledProblem(error.Status, error.Code); }
        }).WithName(name).Accepts<T>("application/json").WithIdempotencyContract(success, 409).Produces(success, runSlot is null ? typeof(AiScheduledTaskApiResponseV1) : typeof(AiScheduledTaskRunApiResponseV1))
            .ProducesErpBadRequest(ScheduledTaskInvalid).AllowsEmptyErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(ScheduledConflicts).ProducesErpCodeLessNotFound().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
    }

    private static DateTimeOffset ScheduledSlot(string text) => DateTimeOffset.TryParseExact(text, "O", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var slot) && slot.Offset == TimeSpan.Zero && text == slot.ToString("O", CultureInfo.InvariantCulture)
            ? slot : throw new AiScheduledTaskException(400, ScheduledTaskInvalid);
    private static long ScheduledVersion(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && value > 0 && value < long.MaxValue && text == value.ToString(CultureInfo.InvariantCulture)
            ? value : throw new AiScheduledTaskException(400, ScheduledTaskInvalid);
    private static bool ScheduledToken(string? value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit
        && value == value.Trim() && !value.Any(char.IsControl);
    private static ScheduledScope? ScheduledCapture(ICompanyContext company, ICurrentUser user, ICorrelationContext correlation) =>
        company.IsResolved && company.CompanyId != Guid.Empty && user.IsAuthenticated && Guid.TryParse(user.UserId, out var actor) && actor != Guid.Empty
        && user.CanAccessCompany(company.CompanyId) && correlation.IsResolved
            ? new(company.CompanyId, user.UserId!, correlation.CorrelationId, correlation.CausationId) : null;
    private static void RequireScheduledCurrent(ScheduledScope scope, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
        IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!company.IsResolved || company.CompanyId != scope.Company || !user.IsAuthenticated || user.UserId != scope.Actor
            || !user.CanAccessCompany(scope.Company) || !correlation.IsResolved || correlation.CorrelationId != scope.Correlation
            || correlation.CausationId != scope.Causation) throw new AiScheduledTaskException(403, "forbidden");
        if (!AiRuntimeOptionsReader.TryRead(runtime, out var options) || !options!.Enabled || !AiScheduledTaskApiOptions.IsEnabled(feature))
            throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
    }
    private static bool ValidScheduledView(AiScheduledTaskViewV1 view, Guid id, ScheduledScope scope) =>
        id != Guid.Empty && view.CompanyId == scope.Company && view.TaskId == id && view.OwnerActorId == scope.Actor && view.Version > 0
        && view.Purpose == AiScheduledTaskPurposesV1.MorningSummary
        && view.Effect is (AiScheduledTaskEffectV1.Read or AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification)
        && Enum.IsDefined(view.State) && ScheduledToken(view.ScheduleVersion, 256);
    private static void ScheduledReplay(HttpContext http, AiScheduledTaskResponseV1 result)
    {
        if (!result.IsReplay) return;
        http.Response.Headers["Idempotency-Replayed"] = "true";
        http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
    }
    private static IResult ScheduledProblem(int status, string? code = null) => status switch
    {
        400 => Results.Problem(statusCode: 400, extensions: new Dictionary<string, object?> { ["code"] = ScheduledTaskInvalid }),
        409 when code is not null && ScheduledConflicts.Contains(code, StringComparer.Ordinal) =>
            Results.Problem(statusCode: 409, extensions: new Dictionary<string, object?> { ["code"] = code }),
        401 or 403 or 404 => Results.Problem(statusCode: status),
        _ => Results.Problem(statusCode: 503),
    };
    private sealed record ScheduledScope(Guid Company, string Actor, string Correlation, string? Causation);
}

public sealed record AiScheduledTaskCreateRequestV1(string Purpose, AiScheduledTaskEffectV1 Effect, string ScheduleVersion);
public sealed record AiScheduledTaskUpdateRequestV1(string ExpectedVersion, string Purpose, AiScheduledTaskEffectV1 Effect, string ScheduleVersion, bool Active);
public sealed record AiScheduledTaskApiPageV1(IReadOnlyList<AiScheduledTaskApiViewV1> Items, bool HasMore);
public sealed record AiScheduledTaskRunApiRequestV1(string ExpectedVersion, string SlotUtc, string ScheduleVersion);
public sealed record AiScheduledTaskRunApiReceiptV1(Guid CompanyId, Guid TaskId, string OwnerActorId, string TaskVersion,
    DateTimeOffset SlotUtc, string ScheduleVersion, string Outcome, Guid? SourceReceiptId, DateTimeOffset RecordedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AiScheduledTaskSummaryV1? Summary = null)
{
    public static AiScheduledTaskRunApiReceiptV1 FromNative(AiScheduledTaskRunReceiptV1 run) =>
        new(run.CompanyId, run.TaskId, run.OwnerActorId, run.TaskVersion.ToString(CultureInfo.InvariantCulture),
            run.SlotUtc, run.ScheduleVersion, run.Outcome, run.SourceReceiptId, run.RecordedAtUtc, run.Summary);
}
public sealed record AiScheduledTaskRunApiResponseV1(AiScheduledTaskApiViewV1 Task, AiScheduledTaskRunApiReceiptV1 Run,
    bool IsReplay, string OriginalCorrelationId);
public sealed record AiScheduledTaskVersionRequestV1(string ExpectedVersion);
public sealed record AiScheduledTaskApiResponseV1(AiScheduledTaskApiViewV1 Task, bool IsReplay, string OriginalCorrelationId);
public sealed record AiScheduledTaskApiViewV1(Guid CompanyId, Guid TaskId, string OwnerActorId, string Purpose, AiScheduledTaskEffectV1 Effect,
    AiScheduledTaskStateV1 State, string Version, string ScheduleVersion, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc)
{
    public static AiScheduledTaskApiViewV1 FromNative(AiScheduledTaskViewV1 value) => new(value.CompanyId, value.TaskId, value.OwnerActorId,
        value.Purpose, value.Effect, value.State, value.Version.ToString(CultureInfo.InvariantCulture), value.ScheduleVersion, value.CreatedAtUtc, value.UpdatedAtUtc);
}

/// <summary>Keep self-service command refusals private when JSON media matching runs before the endpoint handler.
/// This changes headers only; native routing, authentication, feature gates and owner dispatch are unchanged.</summary>
public sealed class AiScheduledTaskTransportMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // C9 manual JSON transport can be rejected by media matching before its handler runs.
        if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsPost(context.Request.Method))
            && context.Request.Path.StartsWithSegments("/api/v1/ai/answers", StringComparison.OrdinalIgnoreCase, out var feedbackRemaining))
        {
            var feedbackTail = feedbackRemaining.Value ?? "";
            if (feedbackTail.EndsWith('/')) feedbackTail = feedbackTail[..^1];
            var feedbackSegments = feedbackTail.Split('/');
            if (feedbackSegments.Length == 3 && feedbackSegments[0].Length == 0
                && Guid.TryParse(feedbackSegments[1], out _)
                && feedbackSegments[2].Equals("feedback", StringComparison.OrdinalIgnoreCase))
                ProtectTransport(context);
        }

        var management = context.Request.Path.StartsWithSegments("/api/v1/ai/scheduled-task-management", StringComparison.OrdinalIgnoreCase, out var managedRemaining);
        // Authorization can refuse the metadata list before its owner handler sets no-store.
        if (management && HttpMethods.IsGet(context.Request.Method) && managedRemaining.Value is null or "" or "/")
            ProtectTransport(context);
        if (HttpMethods.IsPost(context.Request.Method)
            && (context.Request.Path.StartsWithSegments("/api/v1/ai/scheduled-tasks", StringComparison.OrdinalIgnoreCase, out var remaining) || management))
        {
            var tail = (management ? managedRemaining : remaining).Value ?? "";
            if (tail.EndsWith('/')) tail = tail[..^1]; // Native route accepts one optional trailing slash.
            var segments = tail.Split('/');
            if (segments.Length is 2 or 3 && segments[0].Length == 0 && Guid.TryParse(segments[1], out _)
                && (!management || segments.Length == 3 && segments[2].Equals("close", StringComparison.OrdinalIgnoreCase))
                && (segments.Length == 2 || segments[2].Equals("update", StringComparison.OrdinalIgnoreCase)
                    || segments[2].Equals("pause", StringComparison.OrdinalIgnoreCase)
                    || segments[2].Equals("close", StringComparison.OrdinalIgnoreCase)
                    || segments[2].Equals("run-current", StringComparison.OrdinalIgnoreCase)))
            {
                ProtectTransport(context);
            }
        }

        await next(context);
    }

    private static void ProtectTransport(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpContext)state).Response.Headers;
            headers[HeaderNames.CacheControl] = "private, no-store";
            headers[HeaderNames.Pragma] = "no-cache";
            headers.Remove(HeaderNames.ETag);
            headers.Remove(HeaderNames.LastModified);
            headers.Remove(HeaderNames.Expires);
            return Task.CompletedTask;
        }, context);
    }
}

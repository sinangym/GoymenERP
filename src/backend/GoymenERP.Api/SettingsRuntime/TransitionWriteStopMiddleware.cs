using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-08 / M3 (#1189 7884088731): the single write guard. It runs after authentication, the company context and endpoint
/// authorization and before the handler; its only table is <see cref="TransitionGroupWriteMapV1"/>.
/// <list type="bullet">
/// <item>A read, a write with no group (not listed, or a decision kind that writes no reconciled balance), or no company
/// context: continues unchanged.</item>
/// <item>An "Onaylarım" decision whose reject is refused by fewer groups than its approve
/// (<see cref="TransitionGroupWriteMapV1.RejectDiffers"/>): the direction is read from the JSON body's <c>approve</c>
/// (buffered, at most <see cref="DecisionBodyLimitBytes"/> bytes read here, then rewound for the endpoint; the server's own
/// request size limit stays in force). Exactly one <c>approve</c> property (case-insensitive, as the endpoint binds it) with
/// the literal <c>false</c> is a reject; anything else — no JSON content type, a larger, unreadable or malformed body, a
/// duplicate or non-boolean <c>approve</c> — takes the approve groups (fail closed).</item>
/// <item>None of the write's groups stopped (not recorded or recorded open): continues unchanged.</item>
/// <item>One of its groups stopped: first the caller must hold at least one permission of the owning module in this company
/// (many owner endpoints measure their exact name only in the service); otherwise the platform's generic 403 (the host's
/// problem writer adds only its own <c>code</c> <c>forbidden</c>; no group is named), so a caller without any right there does
/// not learn that a group is stopped. The owning module is read from the lower-case route prefix
/// (<c>/api/v1/finance/…</c>); a path spelled in another case is still routed but finds no module, so it is refused with that
/// 403 instead of the 423 (still refused, nothing reaches the module). Then 423 <c>transition_group_stopped</c> with the stopped group(s) in
/// <c>groups</c>. Nothing reaches the module, so nothing is recorded and the Idempotency-Key is not consumed: a key whose
/// command already succeeded is refused too (its replay answers again after the group is restarted).</item>
/// <item>Switches or authority unreadable, or the Settings read refused (Settings unavailable, a stored row of the wrong
/// shape, access denied): the platform's generic 503 (<c>code</c> <c>service_unavailable</c> from the host's problem writer,
/// no group named) for a grouped write only (fail closed: a stop cannot be ruled out).</item>
/// </list>
/// The guard covers HTTP writes only; outbox/inbox consumers and background jobs are not refused (README).
/// </summary>
public sealed class TransitionWriteStopMiddleware(RequestDelegate next, ILogger<TransitionWriteStopMiddleware> logger)
{
    /// <summary>The most a decision body is read for its direction (a decision body is a few hundred bytes).</summary>
    public const int DecisionBodyLimitBytes = 64 * 1024;

    public async Task InvokeAsync(HttpContext httpContext, ICompanyContext companyContext)
    {
        var endpoint = httpContext.GetEndpoint();
        var operation = endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
        var kind = httpContext.Request.RouteValues.TryGetValue("kind", out var value) ? value as string : null;
        IReadOnlyList<string> groups = [];
        if (endpoint is not null && IsWrite(httpContext.Request.Method))
        {
            var direction = TransitionGroupWriteMapV1.RejectDiffers(operation, kind)
                ? await ReadDecisionDirectionAsync(httpContext.Request, httpContext.RequestAborted)
                : TransitionDecisionDirectionV1.Unknown;
            groups = TransitionGroupWriteMapV1.GroupsOf(operation, kind, direction);
        }

        if (groups.Count == 0 || !companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            await next(httpContext);
            return;
        }

        var companyId = companyContext.CompanyId;
        var provider = httpContext.RequestServices.GetService<ISettingsTransitionGroupProviderV1>();
        SettingsTransitionGroupsV1 state;
        try
        {
            state = provider is null
                ? throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable)
                : await provider.GetGroupsAsync(companyId, httpContext.RequestAborted);
        }
        catch (SettingsPrerequisiteException exception)
        {
            logger.LogWarning(
                "Reconciliation group switches unreadable; grouped write refused with 503. CompanyId={CompanyId} Path={Path} Code={Code}",
                companyId, httpContext.Request.Path.Value, exception.Code);
            await PlatformProblemAsync(httpContext, StatusCodes.Status503ServiceUnavailable);
            return;
        }

        var stopped = state.StoppedAmong(groups);
        if (stopped.Count == 0)
        {
            await next(httpContext);
            return;
        }

        bool mayUseModule;
        try
        {
            mayUseModule = await HoldsAnyOwnerPermissionAsync(httpContext, companyId,
                TransitionGroupWriteMapV1.OwnerPermissionPrefix(operation, kind, httpContext.Request.Path.Value));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Authority unreadable for a stopped group's write; refused with 503. CompanyId={CompanyId}", companyId);
            await PlatformProblemAsync(httpContext, StatusCodes.Status503ServiceUnavailable);
            return;
        }

        if (!mayUseModule)
        {
            await PlatformProblemAsync(httpContext, StatusCodes.Status403Forbidden);
            return;
        }

        logger.LogInformation(
            "Guarded write refused: reconciliation group stopped. CompanyId={CompanyId} Groups={Groups} Path={Path} Method={Method}",
            companyId, string.Join(',', stopped), httpContext.Request.Path.Value, httpContext.Request.Method);
        httpContext.Response.Headers.CacheControl = "private, no-store";
        await Results.Problem(
                title: "Mutabakat grubu durduruldu.",
                detail: $"Bu şirkette {string.Join(", ", stopped.Select(Label))} grubunda ERP'de kayıt girişi durduruldu; bu kayıt Mikro'da sürer. "
                    + "Diğer gruplar ve okuma ekranları açıktır. Grup yeniden başlatılınca aynı istek tekrar gönderilebilir.",
                statusCode: StatusCodes.Status423Locked,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = TransitionProblemCodesV1.GroupStopped,
                    ["groups"] = stopped,
                })
            .ExecuteAsync(httpContext);
    }

    /// <summary>
    /// Reads the direction of an "Onaylarım" decision without consuming the body: buffered, at most
    /// <see cref="DecisionBodyLimitBytes"/> + 1 bytes read, rewound to the start in every case.
    /// </summary>
    private static async Task<TransitionDecisionDirectionV1> ReadDecisionDirectionAsync(HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType() || request.ContentLength is > DecisionBodyLimitBytes)
            return TransitionDecisionDirectionV1.Unknown;
        request.EnableBuffering();
        var buffer = new byte[DecisionBodyLimitBytes + 1];
        var total = 0;
        try
        {
            int read;
            while (total < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(total), cancellationToken)) > 0)
                total += read;
        }
        catch (Exception exception) when (exception is IOException or BadHttpRequestException or InvalidDataException)
        {
            return TransitionDecisionDirectionV1.Unknown;
        }
        finally
        {
            request.Body.Position = 0;
        }

        return total > DecisionBodyLimitBytes
            ? TransitionDecisionDirectionV1.Unknown
            : DecisionDirectionOf(buffer.AsMemory(0, total));
    }

    /// <summary>
    /// The direction in a decision body: <see cref="TransitionDecisionDirectionV1.Reject"/> only for a JSON object with exactly
    /// one <c>approve</c> property (case-insensitive, the endpoint's web binding) whose value is <c>false</c>;
    /// <see cref="TransitionDecisionDirectionV1.Approve"/> for exactly one <c>true</c>; otherwise
    /// <see cref="TransitionDecisionDirectionV1.Unknown"/>.
    /// </summary>
    public static TransitionDecisionDirectionV1 DecisionDirectionOf(ReadOnlyMemory<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return TransitionDecisionDirectionV1.Unknown;
            var matches = document.RootElement.EnumerateObject()
                .Where(property => string.Equals(property.Name, "approve", StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();
            return matches is [{ Value.ValueKind: JsonValueKind.False }] ? TransitionDecisionDirectionV1.Reject
                : matches is [{ Value.ValueKind: JsonValueKind.True }] ? TransitionDecisionDirectionV1.Approve
                : TransitionDecisionDirectionV1.Unknown;
        }
        catch (JsonException)
        {
            return TransitionDecisionDirectionV1.Unknown;
        }
    }

    /// <summary>Any granted permission (any scope) of the owning module's name family in this company.</summary>
    private static async Task<bool> HoldsAnyOwnerPermissionAsync(HttpContext httpContext, Guid companyId, string? prefix)
    {
        if (prefix is null) return false;
        var authorization = httpContext.RequestServices.GetRequiredService<IErpAuthorizationService>();
        var names = ErpPermissions.All.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (names.Length == 0) return false;
        var snapshot = await authorization.GetAuthorizationSnapshotAsync(companyId, names, httpContext.RequestAborted);
        return snapshot.AllowedCompanyIds.Contains(companyId)
            && snapshot.PermissionScopes.Values.Any(scope => scope.IsGranted);
    }

    /// <summary>A problem with no group and no guard code; the host's problem writer completes it as its platform 403/503.</summary>
    private static Task PlatformProblemAsync(HttpContext httpContext, int status)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        return Results.Problem(statusCode: status).ExecuteAsync(httpContext);
    }

    private static bool IsWrite(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    private static string Label(string group) => group switch
    {
        TransitionGroupsV1.Party => "cari",
        TransitionGroupsV1.Bank => "banka",
        TransitionGroupsV1.Cash => "kasa",
        TransitionGroupsV1.Stock => "stok",
        _ => group,
    };
}

using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Agents;

/// <summary>
/// AI-D81 flags (section <c>Ai:Agents</c>). Two flags decide whether an agent works: "AI açık" is the existing runtime
/// switch (<c>Ai:Enabled</c> with a ready provider) and each agent has its own entry here. An agent is open only when its
/// entry is enabled AND carries the reference of the AI-D74/AI-D75 security test run it passed; an enabled entry without
/// that reference stays closed even if its code is ready (AI-D81 (2)). Nothing is enabled by default; turning a flag on
/// in production is a human gate (Sinan).
/// </summary>
public sealed class AiAgentOptions
{
    public const string SectionName = "Ai:Agents";

    public List<AiAgentFlagOptions> Items { get; set; } = [];
}

public sealed class AiAgentFlagOptions
{
    public string? AgentId { get; set; }

    public bool Enabled { get; set; }

    /// <summary>Recorded reference of the passed security test run for this agent's current card version.</summary>
    public string? SecurityTestsPassedRef { get; set; }

    /// <summary>The card version the security tests ran against; a newer card needs a new run.</summary>
    public string? CardVersion { get; set; }
}

public static class AiAgentStatusValuesV1
{
    /// <summary>The agent works; its drafts and suggestions appear.</summary>
    public const string Open = "open";

    /// <summary>"AI açık" is off or the runtime is not ready: every screen uses its normal form.</summary>
    public const string AiOff = "ai_off";

    /// <summary>The agent's own flag is off or it has no entry.</summary>
    public const string AgentOff = "agent_off";

    /// <summary>The flag is on but no passed security test run is recorded for the current card version.</summary>
    public const string SecurityTestsMissing = "security_tests_missing";
}

/// <summary>
/// One agent as the "Dijital Ekip" screen and the assistant box see it. <see cref="UseNormalForm"/> is true whenever
/// the agent does not work: the screen then shows the ordinary ERP form with no AI step (AI-D81 (3), DEC-AI-001).
/// </summary>
public sealed record AiAgentViewV1(
    string AgentId,
    string DisplayName,
    string CardVersion,
    string ResponsiblePermission,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<string> AllowedToolIds,
    IReadOnlyList<string> Autonomy,
    string Status,
    bool UseNormalForm,
    bool HeldByCurrentUser);

public sealed record AiAgentsResponseV1(string ContractVersion, bool AiOn, IReadOnlyList<AiAgentViewV1> Agents);

/// <summary>Pure flag rules (AI-D81). No I/O; closed when in doubt.</summary>
public static class AiAgentFlagRulesV1
{
    public static string Evaluate(AiAgentRoleCardV1 card, bool aiOn, IEnumerable<AiAgentFlagOptions>? flags)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (!aiOn) return AiAgentStatusValuesV1.AiOff;
        var entries = (flags ?? []).Where(flag => flag is not null
            && string.Equals(flag.AgentId, card.AgentId, StringComparison.Ordinal)).ToArray();
        if (entries.Length != 1 || !entries[0].Enabled) return AiAgentStatusValuesV1.AgentOff;
        var entry = entries[0];
        return string.IsNullOrWhiteSpace(entry.SecurityTestsPassedRef)
            || !string.Equals(entry.CardVersion?.Trim(), card.CardVersion, StringComparison.Ordinal)
            ? AiAgentStatusValuesV1.SecurityTestsMissing
            : AiAgentStatusValuesV1.Open;
    }

    public static bool IsOpen(string status) => string.Equals(status, AiAgentStatusValuesV1.Open, StringComparison.Ordinal);
}

/// <summary>
/// Answers the agent flags for the current user (UI snapshot), listing only the agents whose unit permission the user
/// holds (AI-D87). Every AI step re-checks its own authority when it runs;
/// this service calls no model and no tool. A failure to evaluate means "use the normal form", never an error page.
/// </summary>
public sealed class AiAgentAvailabilityService(
    IOptions<AiRuntimeOptions> runtimeOptions,
    IOptionsMonitor<AiAgentOptions> agentOptions,
    IHostEnvironment environment,
    IAiModelProviderV1 provider,
    ICurrentUser currentUser,
    ICompanyContext companyContext,
    IErpAuthorizationService authorization,
    ILogger<AiAgentAvailabilityService>? logger = null)
{
    /// <summary>
    /// The snapshot, or — when the flags cannot be read or an authority read fails — the closed answer (AI off, no
    /// agent), which every screen reads as "use the normal form". Only the caller's own cancellation propagates.
    /// </summary>
    public async Task<AiAgentsResponseV1> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await EvaluateAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            (logger ?? NullLogger<AiAgentAvailabilityService>.Instance).LogWarning(
                "AI agent flags could not be evaluated ({FailureKind}); every agent is reported closed.",
                AiNormalFormFallbackV1.FailureKindOf(exception));
            return new AiAgentsResponseV1(AiAgentCatalogV1.ContractVersion, AiOn: false, []);
        }
    }

    private async Task<AiAgentsResponseV1> EvaluateAsync(CancellationToken cancellationToken)
    {
        var aiOn = AiRuntimeStateEvaluator.Evaluate(runtimeOptions, environment, provider).IsReady;
        var companyReady = currentUser.IsAuthenticated && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
            && currentUser.CanAccessCompany(companyContext.CompanyId);
        var flags = agentOptions.CurrentValue?.Items;
        var views = new List<AiAgentViewV1>();
        foreach (var card in AiAgentCatalogV1.FirstWave)
        {
            var held = companyReady && await HoldsAsync(card.ResponsiblePermission, companyContext.CompanyId, cancellationToken);
            // AI-D87 / S14: each person sees only the agents that do their own work (the unit's permission, held
            // company-wide). The card list is not sensitive, but the rule is enforced here, not only in the screen.
            if (!held) continue;
            var status = AiAgentFlagRulesV1.Evaluate(card, aiOn, flags);
            views.Add(new AiAgentViewV1(card.AgentId, card.DisplayName, card.CardVersion, card.ResponsiblePermission,
                [.. card.Triggers.Select(trigger => trigger.ToString())], card.AllowedToolIds,
                [.. card.Autonomy.Select(level => level.ToString())], status,
                UseNormalForm: !AiAgentFlagRulesV1.IsOpen(status), HeldByCurrentUser: held));
        }

        return new AiAgentsResponseV1(AiAgentCatalogV1.ContractVersion, aiOn, views);
    }

    private async Task<bool> HoldsAsync(string permission, Guid companyId, CancellationToken cancellationToken)
    {
        var panel = await authorization.GetPermissionScopeAsync(ErpPermissions.AiPanelUse, companyId, cancellationToken);
        if (panel is not { IsGranted: true, IsCompanyWide: true }) return false;
        var scope = await authorization.GetPermissionScopeAsync(permission, companyId, cancellationToken);
        return scope is { IsGranted: true, IsCompanyWide: true };
    }
}

/// <summary>
/// AI-D81 (3) / DEC-AI-001: an AI step that fails never blocks the ERP. Callers wrap the AI part of a flow with
/// <see cref="RunAsync{T}"/>; any failure other than the caller's own cancellation returns <c>null</c>, which means
/// "continue with the normal form". The failure is not rethrown and no partial AI result is shown.
/// </summary>
public static class AiNormalFormFallbackV1
{
    public static async Task<T?> RunAsync<T>(Func<CancellationToken, Task<T?>> aiStep, CancellationToken cancellationToken,
        ILogger? logger = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(aiStep);
        try
        {
            return await aiStep(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Only the failure kind is recorded; no content, value or provider body (AI-D75, AI-D78).
            logger?.LogWarning("AI step failed ({FailureKind}); continuing with the normal form.", FailureKindOf(exception));
            return null;
        }
    }

    /// <summary>
    /// A fixed failure class for the log (no reflection, no message, no content): the log tells a timeout or a transport
    /// failure from a malformed payload or any other error.
    /// </summary>
    public static string FailureKindOf(Exception exception) => exception switch
    {
        TimeoutException => "timeout",
        // An HttpClient timeout arrives as a cancellation that wraps a TimeoutException.
        OperationCanceledException { InnerException: TimeoutException } => "timeout",
        OperationCanceledException => "cancelled",
        HttpRequestException => "transport",
        System.Text.Json.JsonException => "payload",
        InvalidOperationException => "state",
        _ => "other",
    };
}

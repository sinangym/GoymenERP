using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Pilot;

public sealed class AiExternalReadPilotOptionsV1
{
    public const string SectionName = "Ai:ExternalReadPilot";
    public bool Enabled { get; set; }
    public List<AiExternalReadPilotPolicyV1> Policies { get; set; } = [];
}

/// <summary>Explicit per-user/per-company approved metadata only. Defaults remain disabled and empty;
/// this reader creates no approval, identity, provider, grant or external connection.</summary>
public sealed class ConfiguredAiExternalReadPilotPolicyV1(IOptionsMonitor<AiExternalReadPilotOptionsV1> options)
    : IAiExternalReadPilotPolicyV1
{
    public Task<AiExternalReadPilotPolicyV1?> ReadApprovedAsync(Guid companyId, string actorId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = options.CurrentValue;
        if (!current.Enabled || companyId == Guid.Empty || string.IsNullOrWhiteSpace(actorId)) return Closed();
        var matches = current.Policies.Where(x => x is not null && x.CompanyId == companyId && x.ActorId == actorId).Take(2).ToArray();
        if (matches.Length != 1 || matches[0] is not { Approved: true, Version: > 0, Tools.Count: 3 } policy
            || string.IsNullOrWhiteSpace(policy.PolicyId)
            || policy.Tools.Any(x => x is null || x.OutputFields is not { Count: > 0 }
                || x.OutputFields.Any(field => field is null || !AiExternalReadPilotApprovedScopeV1.Allows(x.ToolId, field.FieldName)))
            || policy.Tools.Select(x => x.ToolId).Distinct(StringComparer.Ordinal).Count() != 3) return Closed();
        return Task.FromResult<AiExternalReadPilotPolicyV1?>(policy with
        { Tools = policy.Tools.Select(x => x with { OutputFields = x.OutputFields.ToArray() }).ToArray() });

        static Task<AiExternalReadPilotPolicyV1?> Closed() => Task.FromResult<AiExternalReadPilotPolicyV1?>(null);
    }
}

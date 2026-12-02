using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>The same gateway and Settings ledger, explicitly bound to the current scheduled owner.</summary>
public sealed class AiScheduledTaskBackgroundGatewayV1(IOptions<AiRuntimeOptions> options,
    IHostEnvironment environment, IAiModelProviderV1 provider, IEnumerable<IAiAnswerComposerV1> composers,
    ISettingsAiScheduledAutomationV1 automation)
{
    public async Task<AiGatewayResultV1> ComposeAsync(AiGatewayRequestV1 request, Guid owner,
        Func<CancellationToken, Task> freshOwnerFence, CancellationToken token)
    {
        if (owner == Guid.Empty || freshOwnerFence is null || request.Feature != AiFeatureV1.Scheduled
            || request.TaskKind != AiTaskKindV1.Summarize
            || request.Caller.ActorId != GoymenERP.Modules.AiKnowledge.Domain.AiScheduledTaskSystemExecutionV1.ActorId)
            return AiGatewayResultV1.Of(AiGatewayStatusV1.Invalid);
        var execution = automation.Bind(request.Caller.CompanyId, owner, async (company, expectedOwner, ct) =>
        {
            if (company != request.Caller.CompanyId || expectedOwner != owner) throw new InvalidOperationException();
            await freshOwnerFence(ct);
        });
        // The model dispatch itself must also observe the current owner after reservation I/O.
        var guarded = composers.Select(composer => new OwnerComposer(composer, freshOwnerFence));
        return await new AiGateway(options, environment, provider, guarded, execution, execution).ComposeAsync(request, token);
    }

    private sealed class OwnerComposer(IAiAnswerComposerV1 inner, Func<CancellationToken, Task> fence) : IAiAnswerComposerV1
    {
        public string ProviderKind => inner.ProviderKind;
        public AiModelPlacementV1 Placement => inner.Placement;
        public bool SupportsGeneralChat => inner.SupportsGeneralChat;
        public bool UsesWeb => inner.UsesWeb;
        public async Task<AiComposedTextV1> ComposeAsync(AiComposeRequestV1 request, CancellationToken token)
        {
            await fence(token);
            var result = await inner.ComposeAsync(request, token);
            await fence(token);
            return result;
        }
    }
}

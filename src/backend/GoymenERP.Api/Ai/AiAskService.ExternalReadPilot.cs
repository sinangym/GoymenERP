using System.Text.Json;
using GoymenERP.Api.Ai.Pilot;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Ai;

public sealed partial class AiAskService
{
    /// <summary>C8 exact READ seam. Reuses the native runtime/tool runner and its security audit. No planner,
    /// model composition, token reservation or external provider call is made for deterministic owner facts.</summary>
    public async Task<AiExternalReadPilotResultV1> ReadExternalPilotAsync(AiExternalReadPilotRequestV1 request,
        AiExternalReadPilotAdmissionV1? admission, CancellationToken token = default)
    {
        static AiExternalReadPilotResultV1 Closed(AiExternalReadPilotStatusV1 status) => new(status);
        token.ThrowIfCancellationRequested();
        if (admission is null || !correlationContext.IsResolved) return Closed(AiExternalReadPilotStatusV1.Unavailable);
        try
        {
            var state = AiRuntimeStateEvaluator.Evaluate(options, environment, provider);
            if (!state.IsReady) return Closed(state.Availability == AiRuntimeAvailability.Disabled
                ? AiExternalReadPilotStatusV1.Disabled : AiExternalReadPilotStatusV1.Unavailable);
            var actor = ResolveActorId();
            var company = ResolvedCompanyOrNull(actor);
            if (actor is null || company is null) return Closed(AiExternalReadPilotStatusV1.Refused);
            var tool = catalog.Find(request.ToolId, request.ToolVersion);
            if (tool is null) return Closed(AiExternalReadPilotStatusV1.Refused);
            var descriptor = tool.Descriptor;
            if (descriptor.Risk != AiToolRiskClassV1.Read || descriptor.OwnerCommandName is not null
                || descriptor.DataClass > state.Limits!.MaxDataClass) return Closed(AiExternalReadPilotStatusV1.Refused);
            var scope = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AiPanelUse, company.Value, token);
            if (!IsCompanyWideGrant(scope) || !await RemainsCurrentAsync(actor, company.Value, [descriptor], token))
                return Closed(AiExternalReadPilotStatusV1.Refused);
            var session = await sessionBindingResolver.ResolveAsync(token);
            if (string.IsNullOrWhiteSpace(session) || !await RemainsCurrentAsync(actor, company.Value, [descriptor], token))
                return Closed(AiExternalReadPilotStatusV1.Refused);
            var roles = new SortedSet<string>(scope.RoleCodes, StringComparer.Ordinal);
            var context = new AiServerContextV1(company.Value, actor, session, $"company:{company.Value:D}",
                AuthorityRevisionOf(roles), correlationContext.CorrelationId, correlationContext.CausationId, null, null);
            var approved = await admission.ReadApprovalAsync(context, descriptor.ToolId, descriptor.Version, token);
            if (approved is null) return Closed(AiExternalReadPilotStatusV1.Refused);
            async Task<bool> Fresh(CancellationToken ct) =>
                AiRuntimeStateEvaluator.Evaluate(options, environment, provider).IsReady
                && await RemainsCurrentAsync(actor, company.Value, [descriptor], ct)
                && await admission.RevalidateBoundAsync(context, descriptor.ToolId, descriptor.Version, approved.PolicyDigest, ct);
            if (request.Arguments.ValueKind != JsonValueKind.Object) return Closed(AiExternalReadPilotStatusV1.Invalid);
            var run = await RunToolAsync(new(descriptor.ToolId, descriptor.Version, request.Arguments.GetRawText()),
                company.Value, actor, state.Limits!, roles, token, freshExternalAdmission: Fresh);
            if (!await Fresh(token)) return Closed(AiExternalReadPilotStatusV1.Refused);
            if (run.Failure is { } failure) return Closed(failure.Status == AiAskStatusV1.Invalid
                ? AiExternalReadPilotStatusV1.Invalid : failure.Status == AiAskStatusV1.Refused
                    ? AiExternalReadPilotStatusV1.Refused : AiExternalReadPilotStatusV1.Unavailable);
            if (run.Result is not { Outcome: AiToolResultOutcomesV1.Succeeded, ContentJson: { } content,
                    Source: { } source }) return Closed(AiExternalReadPilotStatusV1.NotFound);
            if (!Enum.TryParse<AiDataClassV1>(source.DataClass, out var dataClass) || !Enum.IsDefined(dataClass)
                || dataClass > descriptor.DataClass || dataClass > AiDataClassV1.Internal
                || source.AsOfUtc == default || source.AsOfUtc.Offset != TimeSpan.Zero
                || string.IsNullOrWhiteSpace(source.SourceVersion)) return Closed(AiExternalReadPilotStatusV1.Refused);
            if (!AiExternalReadPilotProjectionV1.TryProjectApproved(descriptor.ToolId, content, approved.Tool.OutputFields, out var projected))
                return Closed(AiExternalReadPilotStatusV1.Refused);
            // No callback/model/owner can widen the exact captured approval between read and release.
            if (!await Fresh(token) || !await admission.CheckBoundAsync(context, descriptor.ToolId, descriptor.Version,
                    true, approved.PolicyDigest, token) || !await Fresh(token))
                return Closed(AiExternalReadPilotStatusV1.Refused);
            token.ThrowIfCancellationRequested();
            return new(AiExternalReadPilotStatusV1.Read, new(company.Value, descriptor.ToolId, descriptor.Version,
                approved.PolicyId, approved.PolicyVersion, approved.PolicyDigest, projected!, source.SourceVersion, source.AsOfUtc));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return Closed(AiExternalReadPilotStatusV1.Unavailable); }
    }
}

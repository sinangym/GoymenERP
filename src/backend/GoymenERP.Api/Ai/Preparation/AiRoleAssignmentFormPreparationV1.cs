namespace GoymenERP.Api.Ai.Preparation;

/// <summary>Read-only preparation for the existing non-Critical human assignment form.
/// This is not a durable access request and never invokes the native assignment service.</summary>
public sealed class AiRoleAssignmentFormPreparationServiceV1(AiCriticalRoleRequestPreparationServiceV1 preparation)
{
    public Task<AiCriticalRoleRequestAnswerV1> FromTextAsync(AiCriticalRoleRequestNaturalV1? request, CancellationToken token = default) =>
        preparation.FromTextCoreAsync(request, false, token);
    public Task<AiCriticalRoleRequestAnswerV1> PreviewAsync(AiCriticalRoleRequestPreviewV1? request, CancellationToken token = default) =>
        preparation.PreviewCoreAsync(request, false, token);
}

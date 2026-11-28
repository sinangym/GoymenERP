namespace GoymenERP.Api.Ai.Pilot;

/// <summary>Current native user's exact read bridge. No policy implementation is supplied or inferred; without it
/// this adapter remains closed. No external identity registration, protocol server, model or parallel tool runner.</summary>
public sealed class AiExternalReadPilotServiceV1(AiAskService native,
    AiExternalReadPilotAdmissionV1? admission = null)
{
    public Task<AiExternalReadPilotResultV1> ReadAsync(AiExternalReadPilotRequestV1 request, CancellationToken token = default) =>
        native.ReadExternalPilotAsync(request, admission, token);
}

using System.Security.Cryptography;
using System.Text;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Email;

/// <summary>Actual current human identity. Never resolves a different user or grants broad record access.</summary>
public sealed class AiEmailNativeAuthorityV1(ICurrentUser user, ICompanyContext company,
    IActorSessionBindingResolver sessions, IErpAuthorityRevalidationService authority,
    ICorrelationContext correlation, IOptions<AiRuntimeOptions> runtime, IOptions<AiCommandOptions> commands)
    : IAiEmailAuthorityV1
{
    public async Task<AiServerContextV1?> CaptureAsync(CancellationToken token = default)
    {
        if (!Ready() || !Guid.TryParse(user.UserId, out var actor) || actor == Guid.Empty) return null;
        var companyId = company.CompanyId;
        var session = await sessions.ResolveAsync(token);
        if (string.IsNullOrWhiteSpace(session) || !Ready()) return null;
        var scope = new AiEmailScopeV1(companyId, actor, session);
        if (!await IsCurrentAsync(scope, token)) return null;
        var grant = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AiEmailSend, companyId, token);
        if (grant is not { IsGranted: true, IsCompanyWide: true } || !await IsCurrentAsync(scope, token)) return null;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\n', grant.RoleCodes.OrderBy(x => x, StringComparer.Ordinal)))));
        return new(companyId, actor.ToString("D"), session, $"company:{companyId:D}", $"roles:{hash}",
            correlation.CorrelationId, correlation.CausationId, null, null);
    }

    public async Task<bool> IsCurrentAsync(AiEmailScopeV1 scope, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool Bound() => Ready() && scope.CompanyId != Guid.Empty && scope.CompanyId == company.CompanyId
            && Guid.TryParse(user.UserId, out var actor) && actor == scope.ActorId && actor != Guid.Empty;
        if (!Bound()) return false;
        var session = await sessions.ResolveAsync(token);
        if (!Bound() || string.IsNullOrWhiteSpace(session) || session != scope.SessionId) return false;
        var grant = await authority.RevalidatePermissionScopeAsync(ErpPermissions.AiEmailSend, scope.CompanyId, token);
        if (!Bound() || grant is not { IsGranted: true, IsCompanyWide: true }) return false;
        var after = await sessions.ResolveAsync(token);
        token.ThrowIfCancellationRequested();
        return Bound() && after == session;
    }

    private bool Ready()
    {
        try
        {
            return user.IsAuthenticated && company.IsResolved && user.CanAccessCompany(company.CompanyId)
                && AiRuntimeOptionsReader.TryRead(runtime, out var configured) && configured!.Enabled
                && commands.Value.Enabled;
        }
        catch (InvalidOperationException) { return false; }
    }
}

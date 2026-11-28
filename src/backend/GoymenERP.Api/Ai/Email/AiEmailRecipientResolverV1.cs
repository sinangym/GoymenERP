using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.Ai.Email;

/// <summary>Only the company-scoped contact owner may establish registered recipients. No model/address lookup.</summary>
public sealed class AiEmailRecipientResolverV1(ICounterpartyContactInformationService contacts, IAiEmailAuthorityV1 authority)
{
    public async Task<AiEmailRecipientV1[]?> ResolveAsync(AiEmailScopeV1 scope,
        IReadOnlyList<AiEmailRecipientSelectionV1> selections, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var frozen = selections.ToArray();
        if (frozen.Length == 0 || frozen.Select(x => (x.PartyId, x.AccountId)).Distinct().Count() != frozen.Length) return null;
        var result = new List<AiEmailRecipientV1>();
        foreach (var selection in frozen)
        {
            var actual = await ReadAsync(scope, selection, token);
            if (actual is null) return null;
            result.Add(actual);
        }
        return result.ToArray();
    }

    public async Task<AiEmailRecipientV1?> ReadPartyAsync(AiEmailScopeV1 scope, Guid partyId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (partyId == Guid.Empty || !await authority.IsCurrentAsync(scope, token)) return null;
        var view = await contacts.GetContactInformationAsync(partyId, token);
        if (!await authority.IsCurrentAsync(scope, token)) return null;
        token.ThrowIfCancellationRequested();
        return view is not null && view.IsActive && view.CompanyId == scope.CompanyId && view.PartyId == partyId
            && view.AccountId != Guid.Empty && !string.IsNullOrWhiteSpace(view.Version) && !string.IsNullOrWhiteSpace(view.Information.Email)
            ? new(view.PartyId, view.AccountId, view.Version, view.Information.Email) : null;
    }

    public async Task<bool> MatchesAsync(AiEmailScopeV1 scope, IReadOnlyList<AiEmailRecipientV1> recipients,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var frozen = recipients.ToArray();
        if (frozen.Length == 0 || frozen.Distinct().Count() != frozen.Length) return false;
        foreach (var recipient in frozen)
        {
            var actual = await ReadAsync(scope, new(recipient.PartyId, recipient.AccountId, recipient.AccountVersion), cancellationToken);
            if (actual is null || actual.Address != recipient.Address) return false;
        }
        return true;
    }

    private async Task<AiEmailRecipientV1?> ReadAsync(AiEmailScopeV1 scope, AiEmailRecipientSelectionV1 selection,
        CancellationToken token)
    {
        if (selection.PartyId == Guid.Empty || selection.AccountId == Guid.Empty || string.IsNullOrWhiteSpace(selection.AccountVersion)) return null;
        var actual = await ReadPartyAsync(scope, selection.PartyId, token);
        return actual is not null && actual.AccountId == selection.AccountId && actual.AccountVersion == selection.AccountVersion ? actual : null;
    }
}

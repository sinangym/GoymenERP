using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>One received Finance rejection and where it stands (S9a, FNS-D235/D236/D237).</summary>
public sealed record AccountingFinanceRejectionViewV1(Guid EventId, Guid CompanyId, string SourceKind, Guid SourceId,
    Guid RejectedBy, Guid RecordedBy, DateTimeOffset RejectedAtUtc, DateOnly ReversalOn, string Reason, string Status,
    Guid? ProposalId, DateTimeOffset ReceivedAtUtc);

public sealed record AccountingFinanceRejectionListV1(Guid CompanyId, IReadOnlyList<AccountingFinanceRejectionViewV1> Items);

/// <summary>
/// FNS-D235: the accountant chooses an existing open period and a date in it for a rejection whose own day's period is
/// closed or missing. The proposer then may not approve (general rule), nor may the rejecter or the recorder (FNS-D237).
/// </summary>
public sealed record ProposeAccountingFinanceRejectionReversalV1(Guid ProposalId, Guid PeriodId, DateOnly TransactionDate,
    DateOnly AccountingDate, DateOnly? ValueDate, string Reason);

public static class AccountingFinanceRejectionCodesV1
{
    public const string NotFound = "finance_rejection_not_found";
    public const string NotWaitingForPeriod = "finance_rejection_not_waiting_for_period";
    public const string PeriodNotOpen = "finance_rejection_period_not_open";
    public const string OriginalUnavailable = "finance_rejection_original_unavailable";
}

public interface IAccountingFinanceRejectionStoreV1
{
    Task<IReadOnlyList<AccountingFinanceRejectionViewV1>> ListFinanceRejectionsAsync(CancellationToken cancellationToken = default);

    Task<AccountingFinanceRejectionViewV1> ProposeFinanceRejectionReversalAsync(Guid eventId,
        ProposeAccountingFinanceRejectionReversalV1 request, Guid actorId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public sealed class AccountingFinanceRejectionServiceV1(IAccountingFinanceRejectionStoreV1 store, IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation)
{
    private const string ProposeCommand = "accounting.finance-rejection.reversal.propose.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed class DeniedException : Exception;

    public async Task<AccountingApiResult<AccountingFinanceRejectionListV1>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!Capture(out var companyId, out var actor, out var actorText)) return Denied<AccountingFinanceRejectionListV1>();
        var permission = ErpPermissions.AccountingJournalsRead;
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionListV1>();
        IReadOnlyList<AccountingFinanceRejectionViewV1> items;
        try { items = await store.ListFinanceRejectionsAsync(cancellationToken); }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionListV1>();
        if (items.Any(x => x.CompanyId != companyId)) return Denied<AccountingFinanceRejectionListV1>();
        return new(AccountingApiStatus.Ok, new(companyId, items), false, null);
    }

    public async Task<AccountingApiResult<AccountingFinanceRejectionViewV1>> ProposeAsync(Guid eventId,
        ProposeAccountingFinanceRejectionReversalV1? request, string key, CancellationToken cancellationToken = default)
    {
        if (eventId == Guid.Empty || request is null || request.ProposalId == Guid.Empty || request.PeriodId == Guid.Empty
            || request.TransactionDate == default || request.AccountingDate == default
            || request.ValueDate is { } valueDate && valueDate == default || string.IsNullOrWhiteSpace(request.Reason)
            || request.Reason.Trim().Length > AccountingJournalReversalPolicyV1.ReasonMaximumLength
            || string.IsNullOrWhiteSpace(key) || key.Length > 128)
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        if (!Capture(out var companyId, out var actor, out var actorText)) return Denied<AccountingFinanceRejectionViewV1>();
        var permission = AccountingJournalReversalPermissionNamesV1.Propose;
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
        var keyHash = AccountingApiService.Sha256(key.Trim());
        var requestHash = AccountingApiService.Sha256(ProposeCommand + "|" + JsonSerializer.Serialize(new { eventId, request }, Json));
        var prior = await commands.FindCommandAsync(ProposeCommand, keyHash, cancellationToken);
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
        if (prior is not null) return Replay(prior, actorText, requestHash);
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide || !Current(companyId, actor, actorText)) return Denied<AccountingFinanceRejectionViewV1>();
        AccountingCommandRecord Complete(object value) => new(ProposeCommand, keyHash, actorText, requestHash,
            JsonSerializer.Serialize(new AccountingApiResult<AccountingFinanceRejectionViewV1>(AccountingApiStatus.Created,
                (AccountingFinanceRejectionViewV1)value, false, null), Json), correlation.CorrelationId);
        var metadata = new AccountingCommandMetadata(actorText, permission, [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            correlation.CorrelationId, correlation.CausationId, key.Trim(), correlation.SourceChannel, correlation.ClientIpAddress,
            correlation.UserAgent, Complete);
        async Task Fence(CancellationToken token)
        {
            if (!await Allowed(permission, companyId, actor, actorText, token)) throw new DeniedException();
        }
        async Task<AccountingApiResult<AccountingFinanceRejectionViewV1>> Terminal(AccountingApiResult<AccountingFinanceRejectionViewV1> result)
        {
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            try
            {
                await commands.RecordCommandAsync(new AccountingCommandRecord(ProposeCommand, keyHash, actorText, requestHash,
                    JsonSerializer.Serialize(result, Json), correlation.CorrelationId), cancellationToken);
                return result;
            }
            catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
            {
                var winner = await commands.FindCommandAsync(ProposeCommand, keyHash, cancellationToken);
                return winner is null ? result : Replay(winner, actorText, requestHash);
            }
        }

        try
        {
            var view = await store.ProposeFinanceRejectionReversalAsync(eventId, request with { Reason = request.Reason.Trim() },
                actor, Fence, metadata, cancellationToken);
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            return new(AccountingApiStatus.Created, view, false, null);
        }
        catch (DeniedException) { return Denied<AccountingFinanceRejectionViewV1>(); }
        catch (AccountingStoreException exception)
        {
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            switch (exception.Code)
            {
                case AccountingStoreCodes.ConcurrentChange:
                    var winner = await commands.FindCommandAsync(ProposeCommand, keyHash, cancellationToken);
                    return winner is null ? new(AccountingApiStatus.Conflict, null, false, exception.Code) : Replay(winner, actorText, requestHash);
                case AccountingFinanceRejectionCodesV1.NotFound:
                    return await Terminal(new(AccountingApiStatus.NotFound, null, false, null));
                case AccountingFinanceRejectionCodesV1.NotWaitingForPeriod:
                case AccountingFinanceRejectionCodesV1.OriginalUnavailable:
                case AccountingJournalReversalStoreCodesV1.ContentConflict:
                    return await Terminal(new(AccountingApiStatus.Conflict, null, false, exception.Code));
                case AccountingStoreCodes.CompanyContextMismatch:
                    return Denied<AccountingFinanceRejectionViewV1>();
                default:
                    // Period not open/unknown: the accountant may choose another period with the same key's new request.
                    return new(AccountingApiStatus.Unprocessable, null, false, exception.Code);
            }
        }
        catch (AccountingJournalReversalPolicyExceptionV1 exception)
        {
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, exception.Field);
        }
    }

    private async Task<bool> Allowed(string permission, Guid companyId, Guid actor, string actorText, CancellationToken cancellationToken)
    {
        if (!Current(companyId, actor, actorText)) return false;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        return scope.IsGranted && scope.IsCompanyWide && Current(companyId, actor, actorText);
    }

    private bool Capture(out Guid companyId, out Guid actor, out string actorText)
    {
        companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        actorText = user.UserId ?? "";
        return Guid.TryParse(actorText, out actor) && Current(companyId, actor, actorText);
    }

    private bool Current(Guid companyId, Guid actor, string actorText) => company.IsResolved && company.CompanyId == companyId
        && companyId != Guid.Empty && actor != Guid.Empty && user.IsAuthenticated && user.UserId == actorText
        && user.CanAccessCompany(companyId) && correlation.IsResolved;

    private static AccountingApiResult<T> Denied<T>() where T : class => new(AccountingApiStatus.Denied, null, false, null);

    private static AccountingApiResult<AccountingFinanceRejectionViewV1> Replay(AccountingCommandRecord previous, string actor, string hash) =>
        previous.ActorId != actor || previous.RequestHash != hash
            ? new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict)
            : (JsonSerializer.Deserialize<AccountingApiResult<AccountingFinanceRejectionViewV1>>(previous.ResultJson, Json)
                ?? throw new InvalidOperationException("Finans ret komut sonucu okunamadı."))
                with { IsReplay = true, OriginalCorrelationId = previous.OriginalCorrelationId };
}

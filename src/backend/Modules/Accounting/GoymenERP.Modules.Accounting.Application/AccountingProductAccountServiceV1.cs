using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingProductAccountCodesV1;
using Permissions = GoymenERP.Modules.Accounting.Application.AccountingPostingAccountMappingPermissionNamesV1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// KIM-D152: product account rules and account posting marks, on the mapping catalog's own permissions (read, prepare,
/// activate) and its command skeleton: fresh authority around every read and inside the save, one recorded attempt per key,
/// replay with the same answer, refusals recorded. The proposer never decides their own row.
/// </summary>
public sealed class AccountingProductAccountServiceV1(IAccountingProductAccountStoreV1 store, IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority, ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
    TimeProvider timeProvider)
{
    private const string ProposeRules = "accounting.product-account.propose.v1";
    private const string DecideRules = "accounting.product-account.decide.v1";
    private const string ProposeMarks = "accounting.account-posting-mark.propose.v1";
    private const string DecideMarks = "accounting.account-posting-mark.decide.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<AccountingApiResult<AccountingProductAccountsViewV1>> ReadProductAsync(Guid productId, DateOnly? day, Guid? familyId,
        Guid? locationId, Guid? branchId, CancellationToken token = default) =>
        productId == Guid.Empty ? Task.FromResult(Invalid<AccountingProductAccountsViewV1>("productId"))
            : GuardedReadAsync(inner => store.ReadProductAsync(new(productId, AccountingProductAccountRolesV1.RawMaterial,
                day ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime), familyId, locationId, branchId), inner), token);

    public Task<AccountingApiResult<AccountingProductAccountRulesResultV1>> ListPendingRulesAsync(CancellationToken token = default) =>
        GuardedReadAsync(async inner => new AccountingProductAccountRulesResultV1(await store.ListPendingRulesAsync(inner)), token);

    public Task<AccountingApiResult<AccountingAccountPostingMarksResultV1>> ListMarksAsync(CancellationToken token = default) =>
        GuardedReadAsync(async inner => new AccountingAccountPostingMarksResultV1(await store.ListMarksAsync(inner)), token);

    public Task<AccountingApiResult<AccountingProductAccountRulesResultV1>> ProposeRulesAsync(ProposeAccountingProductAccountsRequestV1? request,
        string key, CancellationToken token = default)
    {
        if (Lines(request?.Lines, request?.Reason) is { } field) return Task.FromResult(Invalid<AccountingProductAccountRulesResultV1>(field));
        for (var index = 0; index < request!.Lines.Count; index++)
        {
            var line = request.Lines[index];
            var wrong = line is null || line.ProductId == Guid.Empty ? "productId"
                : !AccountingProductAccountRolesV1.IsKnown(line.Role) ? "role"
                : !Enum.TryParse<AccountingProductAccountEffectV1>(line.Effect, out var effect) || !Enum.IsDefined(effect) || line.Effect != effect.ToString() ? "effect"
                : (effect == AccountingProductAccountEffectV1.Account) != line.AccountId is not null || line.AccountId == Guid.Empty ? "accountId"
                : line.ValidFrom == default ? "validFrom"
                : line.LocationId == Guid.Empty || line.BranchId == Guid.Empty || line.LocationId is not null && line.BranchId is not null ? "locationId"
                : null;
            if (wrong is not null) return Task.FromResult(Invalid<AccountingProductAccountRulesResultV1>($"lines[{index}].{wrong}"));
        }

        return RunAsync(Permissions.Prepare, ProposeRules, key, request, AccountingApiStatus.Created,
            (metadata, actor, fence, inner) => store.ProposeRulesAsync(request.Lines, request.Reason.Trim(), actor, timeProvider.GetUtcNow(), fence, metadata, inner), token);
    }

    public Task<AccountingApiResult<AccountingProductAccountRulesResultV1>> DecideRulesAsync(DecideAccountingRulesRequestV1? request, string key,
        CancellationToken token = default) =>
        Decision(request) is { } field ? Task.FromResult(Invalid<AccountingProductAccountRulesResultV1>(field))
            : RunAsync(Permissions.Activate, DecideRules, key, request!, AccountingApiStatus.Ok,
                (metadata, actor, fence, inner) => store.DecideRulesAsync(request!, actor, timeProvider.GetUtcNow(), fence, metadata, inner), token);

    public Task<AccountingApiResult<AccountingAccountPostingMarksResultV1>> ProposeMarksAsync(ProposeAccountingAccountPostingMarksRequestV1? request,
        string key, CancellationToken token = default)
    {
        var field = Lines(request?.Lines, request?.Reason)
            ?? (request!.Lines.Any(line => line is null || line.AccountId == Guid.Empty) ? "lines.accountId" : null);
        return field is not null ? Task.FromResult(Invalid<AccountingAccountPostingMarksResultV1>(field))
            : RunAsync(Permissions.Prepare, ProposeMarks, key, request!, AccountingApiStatus.Created,
                (metadata, actor, fence, inner) => store.ProposeMarksAsync(request!.Lines, request.Reason.Trim(), actor, timeProvider.GetUtcNow(), fence, metadata, inner), token);
    }

    public Task<AccountingApiResult<AccountingAccountPostingMarksResultV1>> DecideMarksAsync(DecideAccountingRulesRequestV1? request, string key,
        CancellationToken token = default) =>
        Decision(request) is { } field ? Task.FromResult(Invalid<AccountingAccountPostingMarksResultV1>(field))
            : RunAsync(Permissions.Activate, DecideMarks, key, request!, AccountingApiStatus.Ok,
                (metadata, actor, fence, inner) => store.DecideMarksAsync(request!, actor, timeProvider.GetUtcNow(), fence, metadata, inner), token);

    private static string? Lines<T>(IReadOnlyList<T>? lines, string? reason) =>
        lines is null || lines.Count is 0 or > AccountingProductAccountRulesV1.MaximumLines ? "lines"
        : string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > AccountingProductAccountRulesV1.MaximumReasonLength ? "reason" : null;

    private static string? Decision(DecideAccountingRulesRequestV1? request) =>
        Lines(request?.Lines, "-") ?? (request!.Lines.Any(line => line is null || line.Id == Guid.Empty || line.ExpectedVersion < 1)
            || request.Lines.Select(line => line.Id).Distinct().Count() != request.Lines.Count ? "lines"
            : request.Note is { Length: > AccountingProductAccountRulesV1.MaximumReasonLength } ? "note" : null);

    private async Task<AccountingApiResult<T>> GuardedReadAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken token) where T : class
    {
        if (!TryContext(out var company, out var actor) || !await AuthorizeAsync(Permissions.Read, company, actor, token)) return Denied<T>();
        var value = await read(token);
        return await AuthorizeAsync(Permissions.Read, company, actor, token) ? new(AccountingApiStatus.Ok, value, false, null) : Denied<T>();
    }

    private async Task<AccountingApiResult<T>> RunAsync<T>(string permission, string command, string key, object request, AccountingApiStatus success,
        Func<AccountingCommandMetadata, Guid, Func<CancellationToken, Task>, CancellationToken, Task<T>> write, CancellationToken token) where T : class
    {
        if (string.IsNullOrWhiteSpace(key)) return Invalid<T>("idempotencyKey");
        if (!TryContext(out var company, out var actor)) return Denied<T>();
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, token);
        if (!scope.IsGranted || !scope.IsCompanyWide || !SameContext(company, actor)) return Denied<T>();
        var actorId = actor.ToString("D");
        var keyHash = AccountingApiService.Sha256(key.Trim());
        var requestHash = AccountingApiService.Sha256(command + "|" + JsonSerializer.Serialize(request, Json));
        var prior = await commands.FindCommandAsync(command, keyHash, token);
        if (!await AuthorizeAsync(permission, company, actor, token)) return Denied<T>();
        if (prior is not null) return Answer(prior);

        AccountingApiResult<T>? completed = null;
        AccountingCommandRecord Record(AccountingApiResult<T> result) => new(command, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result, Json), correlation.CorrelationId);
        var metadata = new AccountingCommandMetadata(actorId, permission, [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            correlation.CorrelationId, correlation.CausationId, key, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            stored => Record(completed = new(success, (T)stored, false, null)));
        AccountingApiResult<T> refusal;
        try
        {
            await write(metadata, actor, async inner =>
            {
                if (!await AuthorizeAsync(permission, company, actor, inner)) throw new AccountingPostingAccountMappingAuthorityDeniedException();
            }, token);
            return !await AuthorizeAsync(permission, company, actor, token) ? Denied<T>()
                : completed ?? throw new InvalidOperationException("A product account command ended without its answer.");
        }
        catch (AccountingPostingAccountMappingAuthorityDeniedException) { return Denied<T>(); }
        catch (AccountingVersionConflictException exception)
        {
            refusal = new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingPostingAccountMappingRefusalException exception)
        {
            refusal = new(exception.Code switch
            {
                AccountingPostingAccountMappingCodesV1.NotFound => AccountingApiStatus.NotFound,
                Codes.SelfDecision => AccountingApiStatus.Denied,
                Codes.NotPending or Codes.PlanUnavailable => AccountingApiStatus.Conflict,
                _ => AccountingApiStatus.Unprocessable,
            }, null, false, exception.Code == AccountingPostingAccountMappingCodesV1.NotFound ? null : exception.Code, exception.Field);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            var winner = await commands.FindCommandAsync(command, keyHash, token);
            return !await AuthorizeAsync(permission, company, actor, token) ? Denied<T>()
                : winner is not null ? Answer(winner) : new(AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }

        if (!await AuthorizeAsync(permission, company, actor, token)) return Denied<T>();
        try { await commands.RecordCommandAsync(Record(refusal), token); }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            if (await commands.FindCommandAsync(command, keyHash, token) is { } winner)
                return await AuthorizeAsync(permission, company, actor, token) ? Answer(winner) : Denied<T>();
        }

        return refusal;

        AccountingApiResult<T> Answer(AccountingCommandRecord stored) =>
            stored.ActorId != actorId || stored.RequestHash != requestHash
                ? new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict)
                : (JsonSerializer.Deserialize<AccountingApiResult<T>>(stored.ResultJson, Json)
                    ?? throw new InvalidOperationException("A stored product account answer could not be read."))
                    with { IsReplay = true, OriginalCorrelationId = stored.OriginalCorrelationId };
    }

    private async Task<bool> AuthorizeAsync(string permission, Guid company, Guid actor, CancellationToken token)
    {
        if (!SameContext(company, actor)) return false;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, token);
        return scope.IsGranted && scope.IsCompanyWide && SameContext(company, actor);
    }

    private bool SameContext(Guid company, Guid actor) => TryContext(out var nowCompany, out var nowActor) && nowCompany == company && nowActor == actor;

    private bool TryContext(out Guid company, out Guid actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = Guid.Empty;
        return company != Guid.Empty && currentUser.IsAuthenticated && Guid.TryParse(currentUser.UserId, out actor) && actor != Guid.Empty
            && currentUser.CanAccessCompany(company) && correlation.IsResolved;
    }

    private static AccountingApiResult<T> Invalid<T>(string field) where T : class => new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);
    private static AccountingApiResult<T> Denied<T>() where T : class => new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
}

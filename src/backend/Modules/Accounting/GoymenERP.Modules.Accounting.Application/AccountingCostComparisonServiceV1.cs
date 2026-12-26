using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonCodesV1;
using View = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonViewV1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// YOL-D258: the accountant types Mikro's month end figures, a second person controls them against the ERP's. On permissions that exist:
/// journals read to look, the voucher preparer's to enter, the voucher approver's to control. Neither command writes a voucher.
/// </summary>
public sealed class AccountingCostComparisonServiceV1(IAccountingCostComparisonStoreV1 store, IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority, ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
    TimeProvider timeProvider)
{
    public const string Read = ErpPermissions.AccountingJournalsRead;
    public const string Enter = ErpPermissions.AccountingNormalJournalDraftCreate;
    public const string Control = ErpPermissions.AccountingNormalJournalDraftApprove;
    private const string EnterCommand = "accounting.cost-comparison.enter.v1";
    private const string ControlCommand = "accounting.cost-comparison.control.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<AccountingApiResult<View>> ReadAsync(DateOnly from, DateOnly to, CancellationToken token = default) =>
        AccountingCostComparisonRulesV1.RangeIssue(from, to) is { } field ? Task.FromResult(Invalid(field))
            : GuardedReadAsync(inner => store.ReadAsync(from, to, inner), token);

    public Task<AccountingApiResult<View>> EnterAsync(EnterAccountingCostComparisonRequestV1? request, string key, CancellationToken token = default) =>
        (Issue(request?.FromMonth, request?.ToMonth, request?.ExpectedSequence, request?.Note) ?? AccountingCostComparisonRulesV1.LinesIssue(request!.Lines)) is { } field
            ? Task.FromResult(Invalid(field))
            : RunAsync(Enter, EnterCommand, key, request!, (metadata, actor, fence, inner) =>
                store.EnterAsync(request!, actor, timeProvider.GetUtcNow(), fence, metadata, inner), token);

    public Task<AccountingApiResult<View>> ControlAsync(ControlAccountingCostComparisonRequestV1? request, string key, CancellationToken token = default) =>
        (Issue(request?.FromMonth, request?.ToMonth, request?.ExpectedSequence, request?.Note) ?? (request!.ErpFingerprint is { Length: 64 } ? null : "erpFingerprint")) is { } field
            ? Task.FromResult(Invalid(field))
            : RunAsync(Control, ControlCommand, key, request!, (metadata, actor, fence, inner) =>
                store.ControlAsync(request!, actor, timeProvider.GetUtcNow(), fence, metadata, inner), token);

    private string? Issue(DateOnly? from, DateOnly? to, long? sequence, string? note) =>
        AccountingCostComparisonRulesV1.RangeIssue(from ?? default, to ?? default)
        ?? (!AccountingCostComparisonRulesV1.IsOver(to!.Value, timeProvider.GetUtcNow()) ? "toMonth" : sequence is null or < 0 ? "expectedSequence"
            : note is { Length: > AccountingCostComparisonRulesV1.MaximumTextLength } ? "note" : null);

    private async Task<AccountingApiResult<View>> GuardedReadAsync(Func<CancellationToken, Task<View>> read, CancellationToken token)
    {
        if (!TryContext(out var company, out var actor) || !await AuthorizeAsync(Read, company, actor, token)) return Denied();
        var value = await read(token);
        return await AuthorizeAsync(Read, company, actor, token) ? new(AccountingApiStatus.Ok, value, false, null) : Denied();
    }

    private async Task<AccountingApiResult<View>> RunAsync(string permission, string command, string key, object request,
        Func<AccountingCommandMetadata, Guid, Func<CancellationToken, Task>, CancellationToken, Task<View>> write, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(key)) return Invalid("idempotencyKey");
        if (!TryContext(out var company, out var actor)) return Denied();
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, token);
        if (!scope.IsGranted || !scope.IsCompanyWide || !SameContext(company, actor)) return Denied();
        var actorId = actor.ToString("D");
        var keyHash = AccountingApiService.Sha256(key.Trim());
        var requestHash = AccountingApiService.Sha256(command + "|" + JsonSerializer.Serialize(request, Json));
        var prior = await commands.FindCommandAsync(command, keyHash, token);
        if (!await AuthorizeAsync(permission, company, actor, token)) return Denied();
        if (prior is not null) return Answer(prior);

        AccountingApiResult<View>? completed = null;
        AccountingCommandRecord Record(AccountingApiResult<View> result) => new(command, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result, Json), correlation.CorrelationId);
        var metadata = new AccountingCommandMetadata(actorId, permission, [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            correlation.CorrelationId, correlation.CausationId, key, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            stored => Record(completed = new(AccountingApiStatus.Ok, (View)stored, false, null)));
        AccountingApiResult<View> refusal;
        try
        {
            await write(metadata, actor, async inner =>
            {
                if (!await AuthorizeAsync(permission, company, actor, inner)) throw new AccountingPostingAccountMappingAuthorityDeniedException();
            }, token);
            return !await AuthorizeAsync(permission, company, actor, token) ? Denied()
                : completed ?? throw new InvalidOperationException("A cost comparison command ended without its answer.");
        }
        catch (AccountingPostingAccountMappingAuthorityDeniedException) { return Denied(); }
        catch (AccountingVersionConflictException exception)
        {
            refusal = new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingPostingAccountMappingRefusalException exception)
        {
            refusal = new(exception.Code == Codes.SelfControl ? AccountingApiStatus.Denied : AccountingApiStatus.Conflict, null, false, exception.Code, exception.Field);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            var winner = await commands.FindCommandAsync(command, keyHash, token);
            return !await AuthorizeAsync(permission, company, actor, token) ? Denied()
                : winner is not null ? Answer(winner) : new(AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }

        if (!await AuthorizeAsync(permission, company, actor, token)) return Denied();
        try { await commands.RecordCommandAsync(Record(refusal), token); }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            if (await commands.FindCommandAsync(command, keyHash, token) is { } winner)
                return await AuthorizeAsync(permission, company, actor, token) ? Answer(winner) : Denied();
        }

        return refusal;

        AccountingApiResult<View> Answer(AccountingCommandRecord stored) =>
            stored.ActorId != actorId || stored.RequestHash != requestHash
                ? new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict)
                : (JsonSerializer.Deserialize<AccountingApiResult<View>>(stored.ResultJson, Json)
                    ?? throw new InvalidOperationException("A stored cost comparison answer could not be read."))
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

    private static AccountingApiResult<View> Invalid(string field) => new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);
    private static AccountingApiResult<View> Denied() => new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
}

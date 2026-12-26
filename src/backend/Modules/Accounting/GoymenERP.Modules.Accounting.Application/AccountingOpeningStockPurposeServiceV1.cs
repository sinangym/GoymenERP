using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>One stored purpose as the screen and the command answer show it.</summary>
public sealed record AccountingOpeningStockPurposeViewV1(string MikroCode, string Purpose, string Version, Guid ChosenByUserId,
    DateTimeOffset ChosenAtUtc);

public sealed record AccountingOpeningStockPurposeSetResultV1(IReadOnlyList<AccountingOpeningStockPurposeViewV1> Items);

public static class AccountingOpeningStockPurposeItemStatusesV1
{
    /// <summary>The code has a purpose and the active mapping names exactly one account for it.</summary>
    public const string Assigned = AccountingOpeningStockCodeStatusesV1.Assigned;

    /// <summary>The code holds opening stock and has no purpose: the opening stops on it.</summary>
    public const string PurposeMissing = AccountingOpeningStockCodeStatusesV1.PurposeMissing;

    /// <summary>The active mapping does not name exactly one account for the purpose.</summary>
    public const string AccountUnresolved = AccountingOpeningStockCodeStatusesV1.AccountUnresolved;

    /// <summary>A stored purpose of a code that holds no opening stock now (kept; it compares nothing).</summary>
    public const string NoStock = "NoStock";
}

/// <summary>
/// One Mikro stock code on the purpose screen: Inventory's opening value (exact text; null without the reconciliation read),
/// the chosen purpose with its version (<c>"0"</c>: none yet), who chose it and when, and the account the active posting
/// account mapping names for it today. Nobody picks an account here (FNS-D149).
/// </summary>
public sealed record AccountingOpeningStockPurposeItemV1(string MikroCode, string? Amount, string? Purpose, string Version,
    Guid? ChosenByUserId, DateTimeOffset? ChosenAtUtc, Guid? AccountId, string? AccountCode, string Status);

public sealed record AccountingOpeningStockPurposeListV1(IReadOnlyList<string> Purposes,
    IReadOnlyList<AccountingOpeningStockPurposeItemV1> Items, IReadOnlyList<AccountingOpeningStockUnattributedV1> Unattributed);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetAccountingOpeningStockPurposeItemV1(string MikroCode, string Purpose, string ExpectedVersion);

/// <summary>Every code's purpose at once; <c>expectedVersion</c> per row is the version the caller saw (<c>"0"</c> new).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetAccountingOpeningStockPurposesRequestV1(IReadOnlyList<SetAccountingOpeningStockPurposeItemV1> Items);

public sealed class AccountingOpeningStockPurposeAuthorityDeniedException()
    : Exception("The opening stock purpose authority is no longer valid.");

/// <summary>
/// YOL-D151: the purpose screen's read and its one bulk command (K3 skeleton). The command needs the opening draft's
/// preparing name (<see cref="NormalJournalPermissionBindingV1.CreatePermission"/>; no new permission name), measured
/// before and after every read and inside the store transaction; an <c>Idempotency-Key</c> replays the first answer; each
/// row carries the version its caller saw; one save stores rows, history, audit and the attempt. Whoever chooses or
/// changes a purpose can no longer approve the opening (the gate's rule), and a change after a draft makes it stale.
/// </summary>
public sealed class AccountingOpeningStockPurposeServiceV1(
    IAccountingOpeningStockPurposeStoreV1 store,
    NormalJournalPermissionBindingV1 permissions,
    IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IAccountingOpeningStockByMikroCodeReadPortV1? stockByCode = null,
    IAccountingPostingAccountMappingResolverV1? mapping = null,
    IActiveAccountPlanReaderV1? plans = null)
{
    /// <summary>The most rows one command carries (a request-size limit, not a business rule).</summary>
    public const int MaximumItems = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AccountingApiResult<AccountingOpeningStockPurposeListV1>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryContext(out var company, out var actor)
            || !await AnyAsync(company, actor, cancellationToken, permissions.CreatePermission, permissions.ApprovePermission))
        {
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        }

        if (stockByCode is null)
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        AccountingOpeningStockByMikroCodeAnswerV1 split;
        IReadOnlyList<AccountingOpeningStockPurposeRecordV1> chosen;
        try
        {
            split = await stockByCode.ReadAsync(company, cancellationToken);
            chosen = await store.ListAsync(company, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        if (split is not { Status: AccountingOpeningStockByMikroCodeStatusesV1.Found })
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        var figures = ErpPermissions.IsKnown(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            && await AnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var plan = plans is null ? null : await ReadPlanAsync(cancellationToken);
        var accounts = new Dictionary<string, (Guid? Id, string? Code)>(StringComparer.Ordinal);
        foreach (var purpose in AccountingOpeningStockPurposesV1.All)
        {
            accounts[purpose] = await ResolveAsync(company, purpose, today, plan, cancellationToken);
        }

        var byCode = chosen.ToDictionary(row => row.MikroCode, StringComparer.Ordinal);
        var values = split.Codes.ToDictionary(code => code.MikroCode, code => code.Amount, StringComparer.Ordinal);
        var items = values.Keys.Concat(byCode.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(code =>
            {
                byCode.TryGetValue(code, out var row);
                var held = values.TryGetValue(code, out var amount);
                var account = row is null ? (null, null) : accounts[row.Purpose];
                var status = !held ? AccountingOpeningStockPurposeItemStatusesV1.NoStock
                    : row is null ? AccountingOpeningStockPurposeItemStatusesV1.PurposeMissing
                    : account.Id is null ? AccountingOpeningStockPurposeItemStatusesV1.AccountUnresolved
                    : AccountingOpeningStockPurposeItemStatusesV1.Assigned;
                return new AccountingOpeningStockPurposeItemV1(code,
                    held && figures ? AccountingSubledgerReconciliationServiceV1.AmountText(amount) : null,
                    row?.Purpose, (row?.Version ?? 0).ToString(CultureInfo.InvariantCulture), row?.ChosenByUserId,
                    row?.ChosenAtUtc, account.Id, account.Code, status);
            }).ToArray();
        if (!await AnyAsync(company, actor, cancellationToken, permissions.CreatePermission, permissions.ApprovePermission))
        {
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        }

        return new(AccountingApiStatus.Ok, new AccountingOpeningStockPurposeListV1(AccountingOpeningStockPurposesV1.All, items,
            figures ? split.Unattributed : []), false, null);
    }

    public Task<AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>> SetAsync(
        SetAccountingOpeningStockPurposesRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request?.Items is null || request.Items.Count == 0 || request.Items.Count > MaximumItems)
        {
            return Task.FromResult(Invalid("items"));
        }

        var choices = new List<AccountingOpeningStockPurposeChoiceV1>();
        foreach (var item in request.Items)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.MikroCode)
                || !string.Equals(item.MikroCode, item.MikroCode.Trim(), StringComparison.Ordinal)
                || item.MikroCode.Length > AccountingOpeningStockPurposesV1.MaximumMikroCodeLength)
            {
                return Task.FromResult(Invalid("mikroCode"));
            }

            if (!AccountingOpeningStockPurposesV1.IsKnown(item.Purpose))
            {
                return Task.FromResult(Invalid("purpose"));
            }

            if (item.ExpectedVersion is null || item.ExpectedVersion.Length == 0 || item.ExpectedVersion.Any(c => c is < '0' or > '9')
                || !long.TryParse(item.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                || version.ToString(CultureInfo.InvariantCulture) != item.ExpectedVersion)
            {
                return Task.FromResult(Invalid("expectedVersion"));
            }

            choices.Add(new(item.MikroCode, item.Purpose, version));
        }

        if (choices.Select(choice => choice.MikroCode).Distinct(StringComparer.Ordinal).Count() != choices.Count)
        {
            return Task.FromResult(Invalid("mikroCode"));
        }

        var canonical = choices.OrderBy(choice => choice.MikroCode, StringComparer.Ordinal)
            .Select(choice => new { choice.MikroCode, choice.Purpose, expectedVersion = choice.ExpectedVersion })
            .ToArray();
        return RunAsync(
            AccountingOpeningStockPurposeCommandNamesV1.Set,
            permissions.CreatePermission,
            idempotencyKey,
            canonical,
            AccountingApiStatus.Ok,
            async (metadata, company, actor, now, token) =>
            {
                var records = await store.SetAsync(choices, actor, now,
                    fence => FenceAsync(permissions.CreatePermission, company, actor, fence), metadata, token);
                return Success(AccountingApiStatus.Ok, records);
            },
            cancellationToken);
    }

    public static AccountingOpeningStockPurposeViewV1 View(AccountingOpeningStockPurposeRecordV1 record) =>
        new(record.MikroCode, record.Purpose, record.Version.ToString(CultureInfo.InvariantCulture), record.ChosenByUserId,
            record.ChosenAtUtc);

    private async Task<AccountPlanMirrorV1?> ReadPlanAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await plans!.ReadActiveAsync(cancellationToken))?.Package.Mirror;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<(Guid? Id, string? Code)> ResolveAsync(Guid company, string purpose, DateOnly date,
        AccountPlanMirrorV1? plan, CancellationToken cancellationToken)
    {
        if (mapping is null)
        {
            return (null, null);
        }

        try
        {
            var answer = await mapping.ResolveAsync(company, AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, date,
                AccountingPostingAccountMappingKeysV1.Inventory, linePurpose: purpose, cancellationToken: cancellationToken);
            return answer is { Kind: AccountingPostingAccountMappingResolutionKindV1.Mapped, AccountId: { } account }
                   && account != Guid.Empty
                ? (account, plan?.Lookup(new GoymenERP.Modules.Accounting.Domain.Journals.AccountRef(company, account))?.Code)
                : (null, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, null);
        }
    }

    private async Task<bool> AnyAsync(Guid company, Guid actor, CancellationToken cancellationToken, params string[] names)
    {
        foreach (var name in names)
        {
            if (await AuthorizeCapturedAsync(name, company, actor, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>> RunAsync(
        string commandName,
        string permission,
        string idempotencyKey,
        object canonicalRequest,
        AccountingApiStatus successStatus,
        Func<AccountingCommandMetadata, Guid, Guid, DateTimeOffset, CancellationToken,
            Task<AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>>> write,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Invalid("idempotencyKey");
        }

        if (!ErpPermissions.IsKnown(permission))
        {
            // A setup gap, never a grant: the endpoint answers it with the module's code-less 503.
            return Unavailable();
        }

        if (!TryContext(out var company, out var actor)
            || !await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
        {
            return Denied();
        }

        var actorId = actor.ToString("D");
        var keyHash = AccountingApiService.Sha256(idempotencyKey.Trim());
        var requestHash = AccountingApiService.Sha256(commandName + "|" + JsonSerializer.Serialize(canonicalRequest, Json));
        var prior = await commands.FindCommandAsync(commandName, keyHash, cancellationToken);
        if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
        {
            return Denied();
        }

        if (prior is not null)
        {
            // Replay comes before every validation and not-found answer.
            return Answer(prior, actorId, requestHash);
        }

        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, cancellationToken);
        if (!Granted(scope) || !ContextMatches(company, actor))
        {
            return Denied();
        }

        AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>? completed = null;
        AccountingCommandRecord Complete(object stored)
        {
            completed = stored switch
            {
                IReadOnlyList<AccountingOpeningStockPurposeRecordV1> records => Success(successStatus, records),
                _ => throw new InvalidOperationException("Unsupported opening stock purpose command result."),
            };
            return Record(commandName, keyHash, actorId, requestHash, completed);
        }

        var metadata = new AccountingCommandMetadata(
            actorId,
            permission,
            [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            correlation.CorrelationId,
            correlation.CausationId,
            idempotencyKey,
            correlation.SourceChannel,
            correlation.ClientIpAddress,
            correlation.UserAgent,
            Complete);

        AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> result;
        try
        {
            result = await write(metadata, company, actor, timeProvider.GetUtcNow(), cancellationToken);
            if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
            {
                return Denied();
            }

            if (completed is not null)
            {
                return completed;
            }

            if (result.Status == AccountingApiStatus.Unprocessable)
            {
                // A rule refusal the caller fixes with new input is not recorded under the key.
                return result;
            }
        }
        catch (AccountingOpeningStockPurposeAuthorityDeniedException)
        {
            return Denied();
        }
        catch (AccountingVersionConflictException exception)
        {
            result = new AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingOpeningStockPurposeRefusalException exception)
        {
            result = new AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>(
                AccountingApiStatus.Conflict, null, false, exception.Code, exception.Field);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            var winner = await commands.FindCommandAsync(commandName, keyHash, cancellationToken);
            if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
            {
                return Denied();
            }

            return winner is not null
                ? Answer(winner, actorId, requestHash)
                : new AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>(
                    AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied();
        }
        catch (AccountingStoreException)
        {
            // An unknown store answer is not a business refusal: nothing is recorded and the caller may retry.
            return Unavailable();
        }

        if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
        {
            return Denied();
        }

        if (result.Status == AccountingApiStatus.Unprocessable)
        {
            return result;
        }

        try
        {
            await commands.RecordCommandAsync(Record(commandName, keyHash, actorId, requestHash, result), cancellationToken);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            var winner = await commands.FindCommandAsync(commandName, keyHash, cancellationToken);
            if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
            {
                return Denied();
            }

            return winner is not null ? Answer(winner, actorId, requestHash) : result;
        }

        return await AuthorizeCapturedAsync(permission, company, actor, cancellationToken) ? result : Denied();
    }

    private async Task FenceAsync(string permission, Guid company, Guid actor, CancellationToken cancellationToken)
    {
        if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
        {
            throw new AccountingOpeningStockPurposeAuthorityDeniedException();
        }
    }

    private async Task<bool> AuthorizeCapturedAsync(string permission, Guid company, Guid actor,
        CancellationToken cancellationToken)
    {
        if (!ContextMatches(company, actor))
        {
            return false;
        }

        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return Granted(scope) && ContextMatches(company, actor);
    }

    private static bool Granted(PermissionScope? scope) => scope is { IsGranted: true, IsCompanyWide: true };

    private bool TryContext(out Guid company, out Guid actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = Guid.Empty;
        return companyContext.IsResolved && company != Guid.Empty && currentUser.IsAuthenticated
               && Guid.TryParse(currentUser.UserId, out actor) && actor != Guid.Empty
               && currentUser.CanAccessCompany(company) && correlation.IsResolved;
    }

    private bool ContextMatches(Guid company, Guid actor) =>
        TryContext(out var currentCompany, out var currentActor) && currentCompany == company && currentActor == actor;

    private static AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> Success(
        AccountingApiStatus status, IReadOnlyList<AccountingOpeningStockPurposeRecordV1> records) =>
        new(status, new AccountingOpeningStockPurposeSetResultV1([.. records.Select(View)]), false, null);

    private static AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> Invalid(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> Unavailable() =>
        new(AccountingApiStatus.Unavailable, null, false, null);

    private AccountingCommandRecord Record(
        string commandName,
        string keyHash,
        string actorId,
        string requestHash,
        AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> result) =>
        new(commandName, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    private static AccountingApiResult<AccountingOpeningStockPurposeSetResultV1> Answer(
        AccountingCommandRecord prior, string actorId, string requestHash)
    {
        if (!string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<AccountingApiResult<AccountingOpeningStockPurposeSetResultV1>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored opening stock purpose result could not be read.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }
}

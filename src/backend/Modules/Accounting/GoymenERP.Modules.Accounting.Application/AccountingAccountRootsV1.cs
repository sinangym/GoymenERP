using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// YOL-D151 / kural: the company's ONE account-root table. A root code (the head of a group of accounts in the approved
/// account plan) names the class of every account under it: <see cref="Stock"/>, <see cref="Customer"/> or
/// <see cref="Supplier"/>. The opening gate classifies each trial-balance account by its LONGEST root on a separator
/// boundary (<see cref="AccountingAccountRootClassifierV1"/>); a stock-class account with a balance that is not an active
/// stock control account stops the opening. Customer and Supplier only name the class here (their comparison is M-12).
/// Nothing is seeded: the rows are the company's accounting decision, prepared and approved by two people (FNS-D140).
/// </summary>
public static class AccountingAccountRootClassesV1
{
    public const string Stock = "Stock";
    public const string Customer = "Customer";
    public const string Supplier = "Supplier";

    public static IReadOnlyList<string> All { get; } = [Stock, Customer, Supplier];

    public static bool IsKnown(string? rootClass) => rootClass is Stock or Customer or Supplier;

    /// <summary>Longest root code kept.</summary>
    public const int MaximumRootCodeLength = 32;

    /// <summary>A root code is printable text without surrounding or inner white space.</summary>
    public static bool IsValidRootCode(string? code) => !string.IsNullOrEmpty(code) && code.Length <= MaximumRootCodeLength
        && code.All(character => !char.IsWhiteSpace(character) && !char.IsControl(character));
}

public static class AccountingAccountRootCommandNamesV1
{
    public const string Create = "accounting.account-root.create.v1";
    public const string SetState = "accounting.account-root.set-state.v1";
    public const string Approve = "accounting.account-root.approve.v1";
}

public static class AccountingAccountRootCodesV1
{
    /// <summary>The root code already has an active row or one waiting to become active.</summary>
    public const string AlreadyDefined = "accounting_account_root_already_defined";

    /// <summary>The row is already in the requested state, or that change is already waiting for approval.</summary>
    public const string StateUnchanged = "accounting_account_root_state_unchanged";

    /// <summary>The row has no prepared change to approve.</summary>
    public const string NoPendingChange = "accounting_account_root_no_pending_change";

    /// <summary>The approver prepared the change (FNS-D140). Answered 403, never recorded.</summary>
    public const string SelfApproval = "accounting_account_root_self_approval";

    public const string NotFound = "accounting_account_root_not_found";

    public static IReadOnlyList<string> CreateConflict { get; } =
        [AccountingApiCodes.IdempotencyConflict, AccountingStoreCodes.ConcurrentChange, AlreadyDefined];

    public static IReadOnlyList<string> SetStateConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        AlreadyDefined, StateUnchanged,
    ];

    public static IReadOnlyList<string> ApproveConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        AlreadyDefined, NoPendingChange,
    ];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateAccountingAccountRootRequestV1(string RootCode, string RootClass);

/// <summary>Requests the row active or passive; asking for the approved state again withdraws a waiting change.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetAccountingAccountRootStateRequestV1(long ExpectedVersion, bool IsActive);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveAccountingAccountRootRequestV1(long ExpectedVersion);

/// <summary>One stored root row; <see cref="IsActive"/> is the APPROVED state the gate uses.</summary>
public sealed record AccountingAccountRootRecordV1(
    Guid Id,
    Guid CompanyId,
    string RootCode,
    string RootClass,
    bool IsActive,
    long Version,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    Guid UpdatedByUserId,
    DateTimeOffset UpdatedAtUtc,
    bool? PendingIsActive = null,
    Guid? RequestedByUserId = null,
    DateTimeOffset? RequestedAtUtc = null,
    Guid? ApprovedByUserId = null,
    DateTimeOffset? ApprovedAtUtc = null,
    Guid? ApprovedRequestedByUserId = null);

public sealed record AccountingAccountRootViewV1(
    Guid Id,
    string RootCode,
    string RootClass,
    bool IsActive,
    string Version,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    Guid UpdatedByUserId,
    DateTimeOffset UpdatedAtUtc,
    bool? PendingIsActive,
    Guid? RequestedByUserId,
    DateTimeOffset? RequestedAtUtc,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    Guid? ApprovedRequestedByUserId);

public sealed record AccountingAccountRootListV1(IReadOnlyList<AccountingAccountRootViewV1> Items);

public sealed class AccountingAccountRootRefusalException(string code, string? field = null)
    : Exception($"The account root command was refused: {code}.")
{
    public string Code { get; } = code;
    public string? Field { get; } = field;
}

public sealed class AccountingAccountRootAuthorityDeniedException()
    : Exception("The account root authority is no longer valid.");

/// <summary>
/// The root rows of the server-resolved company. Each write is one transaction and one save: the row, the ADR-011
/// command attempt and the audit event.
/// </summary>
public interface IAccountingAccountRootStoreV1
{
    /// <summary>Every row of the company (active and passive), ordered by root code then id.</summary>
    Task<IReadOnlyList<AccountingAccountRootRecordV1>> ListAsync(CancellationToken cancellationToken = default);

    Task<AccountingAccountRootRecordV1> CreateAsync(Guid id, string rootCode, string rootClass, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<AccountingAccountRootRecordV1> SetStateAsync(Guid id, long expectedVersion, bool isActive, Guid actor,
        DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<AccountingAccountRootRecordV1> ApproveAsync(Guid id, long expectedVersion, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Classification of an account code under the root table. The separator is READ from the approved account plan, never
/// assumed: it is the one non-alphanumeric character the plan's codes use between their levels. A plan whose codes use no
/// such character has none (a root then matches only its exact code); a plan using more than one cannot be classified and
/// the gate stops (open point, named). A code is under a root when it equals the root or starts with root + separator,
/// and the LONGEST such root wins (15 never takes 150, 152 never takes 1520).
/// </summary>
public static class AccountingAccountRootClassifierV1
{
    /// <summary>The plan's separator: (true, null) none, (true, c) exactly one, (false, null) more than one.</summary>
    public static (bool Found, char? Separator) Separator(IEnumerable<string> planCodes)
    {
        ArgumentNullException.ThrowIfNull(planCodes);
        var separators = planCodes.SelectMany(code => code ?? string.Empty)
            .Where(character => !char.IsLetterOrDigit(character)).Distinct().Take(2).ToArray();
        return separators.Length switch
        {
            0 => (true, null),
            1 => (true, separators[0]),
            _ => (false, null),
        };
    }

    /// <summary>The longest root (ordinal) the code is under, or null.</summary>
    public static AccountingAccountRootRecordV1? Classify(string accountCode, IEnumerable<AccountingAccountRootRecordV1> roots,
        char? separator)
    {
        ArgumentNullException.ThrowIfNull(accountCode);
        ArgumentNullException.ThrowIfNull(roots);
        return roots.Where(root => Under(accountCode, root.RootCode, separator))
            .OrderByDescending(root => root.RootCode.Length).ThenBy(root => root.RootCode, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    public static bool Under(string accountCode, string rootCode, char? separator) =>
        string.Equals(accountCode, rootCode, StringComparison.Ordinal)
        || separator is { } boundary && accountCode.Length > rootCode.Length + 1
            && accountCode.StartsWith(rootCode, StringComparison.Ordinal) && accountCode[rootCode.Length] == boundary;
}

/// <summary>
/// The K3 command skeleton of the root table, the control-account table's (<see cref="AccountingSubledgerControlAccountServiceV1"/>):
/// the same three company-wide names (read, prepare, approve; no new permission name), measured before and after every read
/// and inside the store transaction; one ADR-011 attempt per (command, key) replayed with the original correlation; every
/// terminal refusal recorded. Maker-checker (FNS-D140): a new row and every active/passive request wait; only another
/// person approves it, and only approved active rows enter the gate.
/// </summary>
public sealed class AccountingAccountRootServiceV1(
    IAccountingAccountRootStoreV1 store,
    IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AccountingApiResult<AccountingAccountRootListV1>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        const string permission = AccountingSubledgerReconciliationPermissionNamesV1.Read;
        if (!ErpPermissions.IsKnown(permission))
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        if (!TryContext(out var company, out var actor)
            || !await AuthorizeCapturedAsync(permission, company, actor, cancellationToken))
        {
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        }

        IReadOnlyList<AccountingAccountRootRecordV1> rows;
        try
        {
            rows = await store.ListAsync(cancellationToken);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        }

        if (!await AuthorizeCapturedAsync(permission, company, actor, cancellationToken)
            || rows.Any(row => row.CompanyId != company))
        {
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        }

        return new(AccountingApiStatus.Ok, new AccountingAccountRootListV1([.. rows.Select(View)]), false, null);
    }

    public Task<AccountingApiResult<AccountingAccountRootViewV1>> CreateAsync(
        CreateAccountingAccountRootRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromResult(Invalid("request"));
        }

        if (!AccountingAccountRootClassesV1.IsValidRootCode(request.RootCode))
        {
            return Task.FromResult(Invalid("rootCode"));
        }

        if (!AccountingAccountRootClassesV1.IsKnown(request.RootClass))
        {
            return Task.FromResult(Invalid("rootClass"));
        }

        var canonical = new { request.RootCode, request.RootClass };
        return RunAsync(
            AccountingAccountRootCommandNamesV1.Create,
            AccountingSubledgerReconciliationPermissionNamesV1.Manage,
            idempotencyKey,
            canonical,
            AccountingApiStatus.Created,
            async (metadata, company, actor, now, token) =>
            {
                var record = await store.CreateAsync(Guid.NewGuid(), request.RootCode, request.RootClass, actor, now,
                    fence => FenceAsync(AccountingSubledgerReconciliationPermissionNamesV1.Manage, company, actor, fence), metadata,
                    token);
                return Success(AccountingApiStatus.Created, record);
            },
            cancellationToken);
    }

    public Task<AccountingApiResult<AccountingAccountRootViewV1>> SetStateAsync(
        Guid id,
        SetAccountingAccountRootStateRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromResult(Invalid("request"));
        }

        if (request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid("expectedVersion"));
        }

        return RunAsync(
            AccountingAccountRootCommandNamesV1.SetState,
            AccountingSubledgerReconciliationPermissionNamesV1.Manage,
            idempotencyKey,
            new { id = id.ToString("D"), request.ExpectedVersion, request.IsActive },
            AccountingApiStatus.Ok,
            async (metadata, company, actor, now, token) =>
            {
                if (id == Guid.Empty)
                {
                    return new AccountingApiResult<AccountingAccountRootViewV1>(
                        AccountingApiStatus.NotFound, null, false, null);
                }

                var record = await store.SetStateAsync(id, request.ExpectedVersion, request.IsActive, actor, now,
                    fence => FenceAsync(AccountingSubledgerReconciliationPermissionNamesV1.Manage, company, actor, fence),
                    metadata, token);
                return Success(AccountingApiStatus.Ok, record);
            },
            cancellationToken);
    }

    public Task<AccountingApiResult<AccountingAccountRootViewV1>> ApproveAsync(
        Guid id,
        ApproveAccountingAccountRootRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromResult(Invalid("request"));
        }

        if (request.ExpectedVersion <= 0)
        {
            return Task.FromResult(Invalid("expectedVersion"));
        }

        return RunAsync(
            AccountingAccountRootCommandNamesV1.Approve,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve,
            idempotencyKey,
            new { id = id.ToString("D"), request.ExpectedVersion },
            AccountingApiStatus.Ok,
            async (metadata, company, actor, now, token) =>
            {
                if (id == Guid.Empty)
                {
                    return new AccountingApiResult<AccountingAccountRootViewV1>(
                        AccountingApiStatus.NotFound, null, false, null);
                }

                var record = await store.ApproveAsync(id, request.ExpectedVersion, actor, now,
                    fence => FenceAsync(AccountingSubledgerReconciliationPermissionNamesV1.Approve, company, actor, fence),
                    metadata, token);
                return Success(AccountingApiStatus.Ok, record);
            },
            cancellationToken);
    }

    public static AccountingAccountRootViewV1 View(AccountingAccountRootRecordV1 record) =>
        new(record.Id, record.RootCode, record.RootClass, record.IsActive, record.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            record.CreatedByUserId, record.CreatedAtUtc, record.UpdatedByUserId, record.UpdatedAtUtc,
            record.PendingIsActive, record.RequestedByUserId, record.RequestedAtUtc, record.ApprovedByUserId,
            record.ApprovedAtUtc, record.ApprovedRequestedByUserId);

    private async Task<AccountingApiResult<AccountingAccountRootViewV1>> RunAsync(
        string commandName,
        string permission,
        string idempotencyKey,
        object canonicalRequest,
        AccountingApiStatus successStatus,
        Func<AccountingCommandMetadata, Guid, Guid, DateTimeOffset, CancellationToken,
            Task<AccountingApiResult<AccountingAccountRootViewV1>>> write,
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

        AccountingApiResult<AccountingAccountRootViewV1>? completed = null;
        AccountingCommandRecord Complete(object stored)
        {
            completed = stored switch
            {
                AccountingAccountRootRecordV1 record => Success(successStatus, record),
                _ => throw new InvalidOperationException("Unsupported account root command result."),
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

        AccountingApiResult<AccountingAccountRootViewV1> result;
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
        catch (AccountingAccountRootAuthorityDeniedException)
        {
            return Denied();
        }
        catch (AccountingAccountRootRefusalException exception)
            when (exception.Code == AccountingAccountRootCodesV1.SelfApproval)
        {
            // FNS-D140: the preparer is not the checker whatever grants they hold; a 403 stores nothing under the key.
            return Denied();
        }
        catch (AccountingVersionConflictException exception)
        {
            result = new AccountingApiResult<AccountingAccountRootViewV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingAccountRootRefusalException exception)
        {
            result = exception.Code switch
            {
                AccountingAccountRootCodesV1.NotFound =>
                    new AccountingApiResult<AccountingAccountRootViewV1>(AccountingApiStatus.NotFound, null, false, null),
                _ => new AccountingApiResult<AccountingAccountRootViewV1>(
                    AccountingApiStatus.Conflict, null, false, exception.Code, exception.Field),
            };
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
                : new AccountingApiResult<AccountingAccountRootViewV1>(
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
            throw new AccountingAccountRootAuthorityDeniedException();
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

    private static AccountingApiResult<AccountingAccountRootViewV1> Success(
        AccountingApiStatus status, AccountingAccountRootRecordV1 record) =>
        new(status, View(record), false, null);

    private static AccountingApiResult<AccountingAccountRootViewV1> Invalid(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<AccountingAccountRootViewV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static AccountingApiResult<AccountingAccountRootViewV1> Unavailable() =>
        new(AccountingApiStatus.Unavailable, null, false, null);

    private AccountingCommandRecord Record(
        string commandName,
        string keyHash,
        string actorId,
        string requestHash,
        AccountingApiResult<AccountingAccountRootViewV1> result) =>
        new(commandName, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    private static AccountingApiResult<AccountingAccountRootViewV1> Answer(
        AccountingCommandRecord prior, string actorId, string requestHash)
    {
        if (!string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new AccountingApiResult<AccountingAccountRootViewV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<AccountingApiResult<AccountingAccountRootViewV1>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored account root result could not be read.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// İP-08 / M1 (P33-10, P20-10; YOL-D64, FNS-D139/D140): which sub-ledger a control account of the company's approved
/// account plan is reconciled against. The kinds name the existing owner reads only; nothing is classified from an
/// account code, and no row is seeded (the values are the company's accounting decision, NEEDS-SINAN).
/// <list type="bullet">
/// <item><see cref="Party"/>: every party control account (receivables, payables, given and received advances, …) is
/// ONE group compared with Finance's party balance through the date (SINAN-CEVAP #1189 7873792060 item 1, option (c));
/// a difference is investigated per account by the people reading it.</item>
/// <item><see cref="Bank"/> / <see cref="Cash"/>: Finance's treasury ledger balance of ONE treasury account
/// (the scope).</item>
/// <item><see cref="Stock"/>: Inventory's CURRENT stock value (İP-08 / M1b, <see cref="IAccountingStockValueReadPortV1"/>);
/// prova-2 uses the current value and the dated value is January (#1189 7871442056).</item>
/// </list>
/// </summary>
public static class AccountingSubledgerKindsV1
{
    public const string Party = "Party";
    public const string Bank = "Bank";
    public const string Cash = "Cash";
    public const string Stock = "Stock";

    public static IReadOnlyList<string> All { get; } = [Party, Bank, Cash, Stock];

    public static bool IsKnown(string? kind) => kind is Party or Bank or Cash or Stock;

    /// <summary>A treasury kind names exactly one treasury account; every other kind names none.</summary>
    public static bool RequiresScope(string kind) => kind is Bank or Cash;
}

/// <summary>Technical names only. Central registration grants none of them: who reads or edits is a human grant.</summary>
public static class AccountingSubledgerReconciliationPermissionNamesV1
{
    /// <summary>
    /// The reconciliation report and the control-account list. The report shows the ledger balance of every mapped
    /// control account (a part of the trial balance) without <c>accounting.journals.read</c>: a grant of this name opens
    /// those amounts too (#1476 review P3; the grant itself is a human decision, ROL-D30).
    /// </summary>
    public const string Read = "accounting.subledger-reconciliation.read";

    /// <summary>Preparing a control-account row and requesting it active/passive (maker; FNS-D140).</summary>
    public const string Manage = "accounting.subledger-reconciliation.manage";

    /// <summary>
    /// Approving a prepared change (checker; FNS-D140, SINAN-CEVAP #1189 7873792060 item 2): never the person who
    /// prepared it.
    /// </summary>
    public const string Approve = "accounting.subledger-reconciliation.approve";

    public static IReadOnlyList<string> All { get; } = [Read, Manage, Approve];
}

public static class AccountingSubledgerControlAccountCommandNamesV1
{
    public const string Create = "accounting.subledger-control-account.create.v1";
    public const string SetState = "accounting.subledger-control-account.set-state.v1";
    public const string Approve = "accounting.subledger-control-account.approve.v1";
}

public static class AccountingSubledgerControlAccountCodesV1
{
    /// <summary>A treasury kind without its treasury account, or another kind with one.</summary>
    public const string ScopeInvalid = "accounting_subledger_control_account_scope_invalid";

    /// <summary>The account is not in the company's ACTIVE approved account plan.</summary>
    public const string AccountUnknown = "accounting_subledger_control_account_account_unknown";

    /// <summary>The company has no active approved account plan.</summary>
    public const string AccountPlanUnavailable = "accounting_subledger_control_account_account_plan_unavailable";

    /// <summary>The account already has an active control-account row, or one waiting to be approved active.</summary>
    public const string AccountAlreadyMapped = "accounting_subledger_control_account_already_mapped";

    /// <summary>The row is already in the requested state, or that change is already waiting for approval.</summary>
    public const string StateUnchanged = "accounting_subledger_control_account_state_unchanged";

    /// <summary>The row has no prepared change to approve.</summary>
    public const string NoPendingChange = "accounting_subledger_control_account_no_pending_change";

    /// <summary>The approver prepared the change (FNS-D140: hazırlayan ≠ onaylayan). Answered 403, never recorded.</summary>
    public const string SelfApproval = "accounting_subledger_control_account_self_approval";

    public const string NotFound = "accounting_subledger_control_account_not_found";

    public static IReadOnlyList<string> CreateConflict { get; } =
        [AccountingApiCodes.IdempotencyConflict, AccountingStoreCodes.ConcurrentChange, AccountPlanUnavailable, AccountAlreadyMapped];

    public static IReadOnlyList<string> CreateUnprocessable { get; } = [ScopeInvalid, AccountUnknown];

    public static IReadOnlyList<string> SetStateConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        AccountPlanUnavailable, AccountAlreadyMapped, StateUnchanged,
    ];

    public static IReadOnlyList<string> SetStateUnprocessable { get; } = [AccountUnknown];

    public static IReadOnlyList<string> ApproveConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        AccountPlanUnavailable, AccountAlreadyMapped, NoPendingChange,
    ];

    public static IReadOnlyList<string> ApproveUnprocessable { get; } = [AccountUnknown];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateAccountingSubledgerControlAccountRequestV1(
    Guid AccountId,
    string SubledgerKind,
    Guid? ScopeId = null,
    Guid? CurrencyId = null);

/// <summary>
/// Requests the row active or passive. The change waits for another person's approval; asking for the state the row
/// already has withdraws a waiting change.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetAccountingSubledgerControlAccountStateRequestV1(long ExpectedVersion, bool IsActive);

/// <summary>Approves the row's waiting change at the given version.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveAccountingSubledgerControlAccountRequestV1(long ExpectedVersion);

/// <summary>
/// One stored control-account row; <see cref="AccountCode"/> is the code the active plan had at creation.
/// <see cref="IsActive"/> is the APPROVED state the report uses (it is true only after an approval);
/// <see cref="PendingIsActive"/> is a prepared change waiting for approval by someone other than
/// <see cref="RequestedByUserId"/>. <see cref="ApprovedByUserId"/> approved the last change, which
/// <see cref="ApprovedRequestedByUserId"/> had prepared.
/// </summary>
public sealed record AccountingSubledgerControlAccountRecordV1(
    Guid Id,
    Guid CompanyId,
    Guid AccountId,
    string AccountCode,
    string SubledgerKind,
    Guid? ScopeId,
    Guid? CurrencyId,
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

public sealed record AccountingSubledgerControlAccountViewV1(
    Guid Id,
    Guid AccountId,
    string AccountCode,
    string SubledgerKind,
    Guid? ScopeId,
    Guid? CurrencyId,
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

public sealed record AccountingSubledgerControlAccountListV1(IReadOnlyList<AccountingSubledgerControlAccountViewV1> Items);

public sealed class AccountingSubledgerControlAccountRefusalException(string code, string? field = null)
    : Exception($"The sub-ledger control account command was refused: {code}.")
{
    public string Code { get; } = code;
    public string? Field { get; } = field;
}

public sealed class AccountingSubledgerControlAccountAuthorityDeniedException()
    : Exception("The sub-ledger control account authority is no longer valid.");

/// <summary>
/// The control-account rows of the server-resolved company. Each write is one transaction and one save: the row, the
/// ADR-011 command attempt (through <see cref="AccountingCommandMetadata.Completion"/>) and the audit event.
/// </summary>
public interface IAccountingSubledgerControlAccountStoreV1
{
    /// <summary>Every row of the company (active and passive), ordered by account code then id.</summary>
    Task<IReadOnlyList<AccountingSubledgerControlAccountRecordV1>> ListAsync(CancellationToken cancellationToken = default);

    Task<AccountingSubledgerControlAccountRecordV1> CreateAsync(
        Guid id,
        Guid accountId,
        string subledgerKind,
        Guid? scopeId,
        Guid? currencyId,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<AccountingSubledgerControlAccountRecordV1> SetStateAsync(
        Guid id,
        long expectedVersion,
        bool isActive,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>Applies the row's waiting change; refuses its preparer (<see cref="AccountingSubledgerControlAccountCodesV1.SelfApproval"/>).</summary>
    Task<AccountingSubledgerControlAccountRecordV1> ApproveAsync(
        Guid id,
        long expectedVersion,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The K3 command skeleton for the control-account table: narrow company-wide permission measured before and after
/// every read and inside the store transaction; one ADR-011 attempt per (command, key) replayed with the original
/// correlation; another request or actor under the key refused; every terminal refusal recorded so the same key
/// answers it again. Maker-checker (FNS-D140, SINAN-CEVAP #1189 7873792060 item 2): a new row and every active/passive
/// request wait as a prepared change; only another holder of <see cref="AccountingSubledgerReconciliationPermissionNamesV1.Approve"/>
/// applies it, and only approved active rows enter the report. ASSUMPTION-IP08-M1-APPROVE-ALL: passivation and
/// reactivation are approved too (FNS-D140 says the table is approved; the safer reading is that every change is).
/// </summary>
public sealed class AccountingSubledgerControlAccountServiceV1(
    IAccountingSubledgerControlAccountStoreV1 store,
    IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AccountingApiResult<AccountingSubledgerControlAccountListV1>> ListAsync(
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

        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> rows;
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

        return new(AccountingApiStatus.Ok, new AccountingSubledgerControlAccountListV1([.. rows.Select(View)]), false, null);
    }

    public Task<AccountingApiResult<AccountingSubledgerControlAccountViewV1>> CreateAsync(
        CreateAccountingSubledgerControlAccountRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromResult(Invalid("request"));
        }

        if (request.AccountId == Guid.Empty)
        {
            return Task.FromResult(Invalid("accountId"));
        }

        if (!AccountingSubledgerKindsV1.IsKnown(request.SubledgerKind))
        {
            return Task.FromResult(Invalid("subledgerKind"));
        }

        if (request.ScopeId == Guid.Empty)
        {
            return Task.FromResult(Invalid("scopeId"));
        }

        if (request.CurrencyId == Guid.Empty)
        {
            return Task.FromResult(Invalid("currencyId"));
        }

        var canonical = new
        {
            accountId = request.AccountId.ToString("D"),
            request.SubledgerKind,
            scopeId = request.ScopeId?.ToString("D"),
            currencyId = request.CurrencyId?.ToString("D"),
        };
        return RunAsync(
            AccountingSubledgerControlAccountCommandNamesV1.Create,
            AccountingSubledgerReconciliationPermissionNamesV1.Manage,
            idempotencyKey,
            canonical,
            AccountingApiStatus.Created,
            async (metadata, company, actor, now, token) =>
            {
                if (AccountingSubledgerKindsV1.RequiresScope(request.SubledgerKind) != request.ScopeId.HasValue)
                {
                    // A rule the caller fixes with new input: 422 and not recorded.
                    return new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
                        AccountingApiStatus.Unprocessable, null, false, AccountingSubledgerControlAccountCodesV1.ScopeInvalid,
                        "scopeId");
                }

                var record = await store.CreateAsync(Guid.NewGuid(), request.AccountId, request.SubledgerKind, request.ScopeId,
                    request.CurrencyId, actor, now,
                    fence => FenceAsync(AccountingSubledgerReconciliationPermissionNamesV1.Manage, company, actor, fence), metadata,
                    token);
                return Success(AccountingApiStatus.Created, record);
            },
            cancellationToken);
    }

    public Task<AccountingApiResult<AccountingSubledgerControlAccountViewV1>> SetStateAsync(
        Guid id,
        SetAccountingSubledgerControlAccountStateRequestV1? request,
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
            AccountingSubledgerControlAccountCommandNamesV1.SetState,
            AccountingSubledgerReconciliationPermissionNamesV1.Manage,
            idempotencyKey,
            new { id = id.ToString("D"), request.ExpectedVersion, request.IsActive },
            AccountingApiStatus.Ok,
            async (metadata, company, actor, now, token) =>
            {
                if (id == Guid.Empty)
                {
                    return new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
                        AccountingApiStatus.NotFound, null, false, null);
                }

                var record = await store.SetStateAsync(id, request.ExpectedVersion, request.IsActive, actor, now,
                    fence => FenceAsync(AccountingSubledgerReconciliationPermissionNamesV1.Manage, company, actor, fence),
                    metadata, token);
                return Success(AccountingApiStatus.Ok, record);
            },
            cancellationToken);
    }

    public Task<AccountingApiResult<AccountingSubledgerControlAccountViewV1>> ApproveAsync(
        Guid id,
        ApproveAccountingSubledgerControlAccountRequestV1? request,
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
            AccountingSubledgerControlAccountCommandNamesV1.Approve,
            AccountingSubledgerReconciliationPermissionNamesV1.Approve,
            idempotencyKey,
            new { id = id.ToString("D"), request.ExpectedVersion },
            AccountingApiStatus.Ok,
            async (metadata, company, actor, now, token) =>
            {
                if (id == Guid.Empty)
                {
                    return new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
                        AccountingApiStatus.NotFound, null, false, null);
                }

                var record = await store.ApproveAsync(id, request.ExpectedVersion, actor, now,
                    fence => FenceAsync(AccountingSubledgerReconciliationPermissionNamesV1.Approve, company, actor, fence),
                    metadata, token);
                return Success(AccountingApiStatus.Ok, record);
            },
            cancellationToken);
    }

    public static AccountingSubledgerControlAccountViewV1 View(AccountingSubledgerControlAccountRecordV1 record) =>
        new(record.Id, record.AccountId, record.AccountCode, record.SubledgerKind, record.ScopeId, record.CurrencyId,
            record.IsActive, record.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            record.CreatedByUserId, record.CreatedAtUtc, record.UpdatedByUserId, record.UpdatedAtUtc,
            record.PendingIsActive, record.RequestedByUserId, record.RequestedAtUtc, record.ApprovedByUserId,
            record.ApprovedAtUtc, record.ApprovedRequestedByUserId);

    private async Task<AccountingApiResult<AccountingSubledgerControlAccountViewV1>> RunAsync(
        string commandName,
        string permission,
        string idempotencyKey,
        object canonicalRequest,
        AccountingApiStatus successStatus,
        Func<AccountingCommandMetadata, Guid, Guid, DateTimeOffset, CancellationToken,
            Task<AccountingApiResult<AccountingSubledgerControlAccountViewV1>>> write,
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

        AccountingApiResult<AccountingSubledgerControlAccountViewV1>? completed = null;
        AccountingCommandRecord Complete(object stored)
        {
            completed = stored switch
            {
                AccountingSubledgerControlAccountRecordV1 record => Success(successStatus, record),
                _ => throw new InvalidOperationException("Unsupported sub-ledger control account command result."),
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

        AccountingApiResult<AccountingSubledgerControlAccountViewV1> result;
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
        catch (AccountingSubledgerControlAccountAuthorityDeniedException)
        {
            return Denied();
        }
        catch (AccountingSubledgerControlAccountRefusalException exception)
            when (exception.Code == AccountingSubledgerControlAccountCodesV1.SelfApproval)
        {
            // FNS-D140: the preparer is not the checker whatever grants they hold; a 403 stores nothing under the key.
            return Denied();
        }
        catch (AccountingVersionConflictException exception)
        {
            result = new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingSubledgerControlAccountRefusalException exception)
        {
            result = exception.Code switch
            {
                AccountingSubledgerControlAccountCodesV1.NotFound =>
                    new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(AccountingApiStatus.NotFound, null, false, null),
                AccountingSubledgerControlAccountCodesV1.AccountUnknown =>
                    new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
                        AccountingApiStatus.Unprocessable, null, false, exception.Code, exception.Field),
                _ => new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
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
                : new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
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
            throw new AccountingSubledgerControlAccountAuthorityDeniedException();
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

    private static AccountingApiResult<AccountingSubledgerControlAccountViewV1> Success(
        AccountingApiStatus status, AccountingSubledgerControlAccountRecordV1 record) =>
        new(status, View(record), false, null);

    private static AccountingApiResult<AccountingSubledgerControlAccountViewV1> Invalid(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<AccountingSubledgerControlAccountViewV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static AccountingApiResult<AccountingSubledgerControlAccountViewV1> Unavailable() =>
        new(AccountingApiStatus.Unavailable, null, false, null);

    private AccountingCommandRecord Record(
        string commandName,
        string keyHash,
        string actorId,
        string requestHash,
        AccountingApiResult<AccountingSubledgerControlAccountViewV1> result) =>
        new(commandName, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    private static AccountingApiResult<AccountingSubledgerControlAccountViewV1> Answer(
        AccountingCommandRecord prior, string actorId, string requestHash)
    {
        if (!string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new AccountingApiResult<AccountingSubledgerControlAccountViewV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<AccountingApiResult<AccountingSubledgerControlAccountViewV1>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored sub-ledger control account result could not be read.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }
}

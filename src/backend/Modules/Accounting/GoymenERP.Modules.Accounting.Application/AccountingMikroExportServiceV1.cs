using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// İP-17 / K1: the Mikro export commands and reads in the house K3 skeleton. Narrow company-wide permission measured
/// fresh before the work, inside the store transaction (fence) and after it; the captured company and actor must stay
/// the same; canonical request hash; one ADR-011 command record per (command, key) replayed with the first correlation;
/// another actor or payload under a key is 409 <see cref="AccountingApiCodes.IdempotencyConflict"/>; a business refusal is
/// recorded under the key (the same key answers it again). No grant, owner, account or limit is chosen here.
/// </summary>
public sealed class AccountingMikroExportServiceV1(
    IAccountingMikroExportStoreV1 store,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation)
{
    private const int MaximumKeyLength = 128;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class DeniedException : Exception;

    // ---- reads ---------------------------------------------------------------------------------------------------------

    public Task<AccountingApiResult<AccountingMikroExportOwnerListV1>> ListOwnersAsync(CancellationToken token = default) =>
        Read(AccountingMikroExportPermissionNamesV1.Read, async fence => (AccountingMikroExportOwnerListV1?)await store.ListOwnersAsync(fence, token), token);

    public Task<AccountingApiResult<AccountingMikroExportRowPageV1>> ListRowsAsync(string? status, int offset,
        CancellationToken token = default)
    {
        AccountingMikroExportRowStatusV1? parsed = null;
        if (status is not null)
        {
            if (!Enum.TryParse<AccountingMikroExportRowStatusV1>(status, ignoreCase: false, out var value)
                || !Enum.IsDefined(value) || value.ToString() != status)
            {
                return Task.FromResult(Invalid<AccountingMikroExportRowPageV1>("status"));
            }

            parsed = value;
        }

        if (offset is < 0 or > 100_000) return Task.FromResult(Invalid<AccountingMikroExportRowPageV1>("offset"));
        return Read(AccountingMikroExportPermissionNamesV1.Read, async fence => (AccountingMikroExportRowPageV1?)await store.ListRowsAsync(parsed, offset, fence, token), token);
    }

    public Task<AccountingApiResult<AccountingMikroExportBatchViewV1>> ReadBatchAsync(Guid batchId, CancellationToken token = default) =>
        batchId == Guid.Empty
            ? Task.FromResult(new AccountingApiResult<AccountingMikroExportBatchViewV1>(AccountingApiStatus.NotFound, null, false, null))
            : Read(AccountingMikroExportPermissionNamesV1.Read, async fence => await store.ReadBatchAsync(batchId, fence, token), token);

    /// <summary>
    /// İP-17 K1c: a page of rows of one status (or all) with what is missing and who completes it. The Cari is shown only
    /// with <c>counterparty.parties.read</c>, the accounts only with <c>accounting.account-plan.read</c> (each measured
    /// company-wide for this read); without them the details are left out and the flags say so.
    /// </summary>
    public Task<AccountingApiResult<AccountingMikroExportRowDetailPageV1>> ListRowDetailsAsync(string? status, int offset,
        CancellationToken token = default)
    {
        AccountingMikroExportRowStatusV1? parsed = null;
        if (status is not null)
        {
            if (!Enum.TryParse<AccountingMikroExportRowStatusV1>(status, ignoreCase: false, out var value)
                || !Enum.IsDefined(value) || value.ToString() != status)
            {
                return Task.FromResult(Invalid<AccountingMikroExportRowDetailPageV1>("status"));
            }

            parsed = value;
        }

        if (offset is < 0 or > 100_000) return Task.FromResult(Invalid<AccountingMikroExportRowDetailPageV1>("offset"));
        return Details(parsed, null, offset, token);
    }

    /// <summary>İP-17 K1c: one row by its journal (any position in the list) with its details; another company's is a 404.</summary>
    public async Task<AccountingApiResult<AccountingMikroExportRowDetailV1>> ReadRowDetailAsync(Guid journalId,
        CancellationToken token = default)
    {
        if (journalId == Guid.Empty) return NotFound<AccountingMikroExportRowDetailV1>();
        var page = await Details(null, journalId, 0, token);
        return page.Status != AccountingApiStatus.Ok
            ? new(page.Status, null, false, page.Code, page.Field)
            : page.Resource!.Items is [var only] ? new(AccountingApiStatus.Ok, only, false, null) : NotFound<AccountingMikroExportRowDetailV1>();
    }

    private async Task<AccountingApiResult<AccountingMikroExportRowDetailPageV1>> Details(AccountingMikroExportRowStatusV1? status,
        Guid? journalId, int offset, CancellationToken token)
    {
        if (!TryContext(out var company, out _)) return Denied<AccountingMikroExportRowDetailPageV1>();
        bool includeParty, includeAccounts;
        try
        {
            includeParty = await HoldsAsync(ErpPermissions.CounterpartyPartiesRead, company, token);
            includeAccounts = await HoldsAsync(AccountPlanPermissionNamesV1.Read, company, token);
        }
        catch (DeniedException)
        {
            return Denied<AccountingMikroExportRowDetailPageV1>();
        }

        return await Read(AccountingMikroExportPermissionNamesV1.Read, async fence =>
            (AccountingMikroExportRowDetailPageV1?)await store.ListRowDetailsAsync(status, journalId, offset, includeParty, includeAccounts,
                fence, token), token);
    }

    // A detail permission held company-wide by the same actor in the same company; an unknown name shows nothing.
    private async Task<bool> HoldsAsync(string permission, Guid company, CancellationToken token)
    {
        if (!ErpPermissions.IsKnown(permission)) return false;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, token);
        if (!TryContext(out var current, out _) || current != company) throw new DeniedException();
        return Granted(scope);
    }

    // ---- commands ------------------------------------------------------------------------------------------------------

    public Task<AccountingApiResult<AccountingMikroExportOwnerViewV1>> SetOwnerAsync(SetAccountingMikroExportOwnerRequestV1? request,
        string idempotencyKey, CancellationToken token = default)
    {
        if (request is null) return Task.FromResult(Invalid<AccountingMikroExportOwnerViewV1>("request"));
        if (!AccountingMikroExportSourceKindsV1.IsWellFormed(request.SourceKind))
            return Task.FromResult(Invalid<AccountingMikroExportOwnerViewV1>("sourceKind"));
        if (!Enum.TryParse<AccountingMikroExportOwnerKindV1>(request.Owner, false, out var owner) || !Enum.IsDefined(owner)
            || owner.ToString() != request.Owner)
            return Task.FromResult(Invalid<AccountingMikroExportOwnerViewV1>("owner"));
        if (request.EffectiveFrom == default) return Task.FromResult(Invalid<AccountingMikroExportOwnerViewV1>("effectiveFrom"));
        if (!AccountingMikroExportRulesV1.TryParseVersion(request.ExpectedVersion, allowZero: true, out _))
            return Task.FromResult(Invalid<AccountingMikroExportOwnerViewV1>("expectedVersion"));
        if (!AccountingMikroExportRulesV1.IsValidReason(request.Reason))
            return Task.FromResult(Invalid<AccountingMikroExportOwnerViewV1>("reason"));
        return Write(AccountingMikroExportPermissionNamesV1.OwnersManage, AccountingMikroExportCommandNamesV1.SetOwner, idempotencyKey,
            new { request.SourceKind, request.Owner, effectiveFrom = request.EffectiveFrom.ToString("yyyy-MM-dd"),
                request.ExpectedVersion, reason = request.Reason.Trim() },
            (metadata, payload, fence) => store.SetOwnerAsync(request, payload, metadata, fence, token), token);
    }

    /// <summary>
    /// One preparation step: new journals get their row and the open rows after <paramref name="afterJournalId"/> (the
    /// previous step's <c>nextAfterJournalId</c>; null starts the sweep) are re-evaluated. The cursor is in the payload hash.
    /// </summary>
    public Task<AccountingApiResult<AccountingMikroExportPrepareResultV1>> PrepareAsync(Guid? afterJournalId, string idempotencyKey,
        CancellationToken token = default)
    {
        if (afterJournalId == Guid.Empty) return Task.FromResult(Invalid<AccountingMikroExportPrepareResultV1>("afterJournalId"));
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.Prepare, idempotencyKey,
            new { afterJournalId },
            (metadata, payload, fence) => store.PrepareAsync(afterJournalId, payload, metadata, fence, token), token);
    }

    public Task<AccountingApiResult<AccountingMikroExportBatchViewV1>> CreateBatchAsync(
        CreateAccountingMikroExportBatchRequestV1? request, string idempotencyKey, CancellationToken token = default)
    {
        if (request is null || request.BatchId == Guid.Empty)
            return Task.FromResult(Invalid<AccountingMikroExportBatchViewV1>(request is null ? "request" : "batchId"));
        if (request.Rows is null || request.Rows.Count is 0 or > AccountingMikroExportRulesV1.MaximumBatchRows)
            return Task.FromResult(Invalid<AccountingMikroExportBatchViewV1>("rows"));
        for (var index = 0; index < request.Rows.Count; index++)
        {
            var row = request.Rows[index];
            if (row is null || row.JournalId == Guid.Empty)
                return Task.FromResult(Invalid<AccountingMikroExportBatchViewV1>($"rows[{index}].journalId"));
            if (!AccountingMikroExportRulesV1.TryParseVersion(row.ExpectedVersion, false, out _))
                return Task.FromResult(Invalid<AccountingMikroExportBatchViewV1>($"rows[{index}].expectedVersion"));
        }

        if (request.Rows.Select(row => row.JournalId).Distinct().Count() != request.Rows.Count)
            return Task.FromResult(Invalid<AccountingMikroExportBatchViewV1>("rows"));
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.CreateBatch, idempotencyKey,
            new { request.BatchId, rows = request.Rows.OrderBy(row => row.JournalId).Select(row => new { row.JournalId, row.ExpectedVersion }) },
            (metadata, payload, fence) => store.CreateBatchAsync(request, payload, metadata, fence, token), token);
    }

    public Task<AccountingApiResult<AccountingMikroExportRowListV1>> RecordNumbersAsync(
        RecordAccountingMikroExportNumbersRequestV1? request, string idempotencyKey, CancellationToken token = default)
    {
        if (request?.Items is null || request.Items.Count is 0 or > AccountingMikroExportRulesV1.MaximumBatchRows)
            return Task.FromResult(Invalid<AccountingMikroExportRowListV1>(request is null ? "request" : "items"));
        for (var index = 0; index < request.Items.Count; index++)
        {
            var item = request.Items[index];
            if (item is null || item.JournalId == Guid.Empty)
                return Task.FromResult(Invalid<AccountingMikroExportRowListV1>($"items[{index}].journalId"));
            if (!AccountingMikroExportRulesV1.TryParseVersion(item.ExpectedVersion, false, out _))
                return Task.FromResult(Invalid<AccountingMikroExportRowListV1>($"items[{index}].expectedVersion"));
            if (!AccountingMikroExportRulesV1.IsValidMikroVoucherNo(item.MikroVoucherNo))
                return Task.FromResult(Invalid<AccountingMikroExportRowListV1>($"items[{index}].mikroVoucherNo"));
        }

        if (request.Items.Select(item => item.JournalId).Distinct().Count() != request.Items.Count)
            return Task.FromResult(Invalid<AccountingMikroExportRowListV1>("items"));
        // İP-17 K1b (item 4): one number may be written to journals of different years in one request; a same-year repeat is
        // refused by the store as mikro_export_number_taken.
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.RecordNumbers, idempotencyKey,
            new { items = request.Items.OrderBy(item => item.JournalId).Select(item => new { item.JournalId, item.ExpectedVersion, item.MikroVoucherNo }) },
            (metadata, payload, fence) => store.RecordNumbersAsync(request, payload, metadata, fence, token), token);
    }

    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> CorrectNumberAsync(Guid journalId,
        CorrectAccountingMikroExportNumberRequestV1? request, string idempotencyKey, CancellationToken token = default)
    {
        if (journalId == Guid.Empty) return Task.FromResult(NotFound<AccountingMikroExportRowViewV1>());
        if (request is null) return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("request"));
        if (!AccountingMikroExportRulesV1.TryParseVersion(request.ExpectedVersion, false, out _))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("expectedVersion"));
        if (!AccountingMikroExportRulesV1.IsValidMikroVoucherNo(request.MikroVoucherNo))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("mikroVoucherNo"));
        if (!AccountingMikroExportRulesV1.IsValidReason(request.Reason))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("reason"));
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.CorrectNumber, idempotencyKey,
            new { journalId, request.ExpectedVersion, request.MikroVoucherNo, reason = request.Reason.Trim() },
            (metadata, payload, fence) => store.CorrectNumberAsync(journalId, request, payload, metadata, fence, token), token);
    }

    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> RejectAsync(Guid journalId,
        RejectAccountingMikroExportRowRequestV1? request, string idempotencyKey, CancellationToken token = default)
    {
        if (journalId == Guid.Empty) return Task.FromResult(NotFound<AccountingMikroExportRowViewV1>());
        if (request is null) return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("request"));
        if (!AccountingMikroExportRulesV1.TryParseVersion(request.ExpectedVersion, false, out _))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("expectedVersion"));
        if (!AccountingMikroExportRulesV1.IsValidReason(request.Reason))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("reason"));
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.Reject, idempotencyKey,
            new { journalId, request.ExpectedVersion, reason = request.Reason.Trim() },
            (metadata, payload, fence) => store.RejectAsync(journalId, request, payload, metadata, fence, token), token);
    }

    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> ReprepareAsync(Guid journalId,
        ReprepareAccountingMikroExportRowRequestV1? request, string idempotencyKey, CancellationToken token = default)
    {
        if (journalId == Guid.Empty) return Task.FromResult(NotFound<AccountingMikroExportRowViewV1>());
        if (request is null) return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("request"));
        if (!AccountingMikroExportRulesV1.TryParseVersion(request.ExpectedVersion, false, out _))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("expectedVersion"));
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.Reprepare, idempotencyKey,
            new { journalId, request.ExpectedVersion },
            (metadata, payload, fence) => store.ReprepareAsync(journalId, request, payload, metadata, fence, token), token);
    }

    /// <summary>
    /// İP-17 K1c: the return from the source (Sinan karar 7). One open (Ready/Queued) row is evaluated again with its current
    /// facts; a row whose missing data is still missing keeps its reason and an unchanged row steps no version. Rejected rows
    /// go back only by re-prepare; InFile/InMikro rows are a recorded <c>mikro_export_state_conflict</c>.
    /// </summary>
    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> ReevaluateAsync(Guid journalId,
        ReevaluateAccountingMikroExportRowRequestV1? request, string idempotencyKey, CancellationToken token = default)
    {
        if (journalId == Guid.Empty) return Task.FromResult(NotFound<AccountingMikroExportRowViewV1>());
        if (request is null) return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("request"));
        if (!AccountingMikroExportRulesV1.TryParseVersion(request.ExpectedVersion, false, out _))
            return Task.FromResult(Invalid<AccountingMikroExportRowViewV1>("expectedVersion"));
        return Write(AccountingMikroExportPermissionNamesV1.Manage, AccountingMikroExportCommandNamesV1.Reevaluate, idempotencyKey,
            new { journalId, request.ExpectedVersion },
            (metadata, payload, fence) => store.ReevaluateAsync(journalId, request, payload, metadata, fence, token), token);
    }

    // ---- skeleton ------------------------------------------------------------------------------------------------------

    private async Task<AccountingApiResult<T>> Read<T>(string permission, Func<Func<CancellationToken, Task>, Task<T?>> run,
        CancellationToken token) where T : class
    {
        if (!ErpPermissions.IsKnown(permission)) return Unavailable<T>();
        if (!TryContext(out var company, out var actor)) return Denied<T>();
        var fence = Fence(permission, company, actor);
        try
        {
            await fence(token);
            var result = await run(fence);
            await fence(token);
            return result is null ? NotFound<T>() : new(AccountingApiStatus.Ok, result, false, null);
        }
        catch (DeniedException)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException error) when (error.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException)
        {
            return Unavailable<T>();
        }
    }

    private async Task<AccountingApiResult<T>> Write<T>(string permission, string commandName, string idempotencyKey, object payload,
        Func<AccountingCommandMetadata, string, Func<CancellationToken, Task>, Task<AccountingApiResult<T>>> run,
        CancellationToken token) where T : class
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaximumKeyLength
            || idempotencyKey != idempotencyKey.Trim() || idempotencyKey.Any(char.IsControl))
            return Invalid<T>("idempotencyKey");
        if (!ErpPermissions.IsKnown(permission)) return Unavailable<T>();
        if (!TryContext(out var company, out var actor) || !correlation.IsResolved
            || string.IsNullOrWhiteSpace(correlation.CorrelationId)) return Denied<T>();
        var fence = Fence(permission, company, actor);
        AccountingCommandMetadata metadata;
        var payloadJson = JsonSerializer.Serialize(new { command = commandName, payload }, Json);
        try
        {
            await fence(token);
            var scope = await authority.RevalidatePermissionScopeAsync(permission, company, token);
            if (!Granted(scope) || !ContextMatches(company, actor)) return Denied<T>();
            metadata = new AccountingCommandMetadata(actor.ToString("D"), permission,
                [.. (scope.RoleCodes ?? new HashSet<string>()).Order(StringComparer.Ordinal)], correlation.CorrelationId, correlation.CausationId,
                idempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);
        }
        catch (DeniedException)
        {
            return Denied<T>();
        }

        AccountingApiResult<T> refusal;
        try
        {
            var result = await run(metadata, payloadJson, fence);
            await fence(token);
            return result;
        }
        catch (DeniedException)
        {
            return Denied<T>();
        }
        catch (AccountingVersionConflictException error)
        {
            refusal = new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                error.ExpectedVersion, error.CurrentVersion);
        }
        catch (AccountingMikroExportRefusalException error) when (error.Code == AccountingMikroExportStoreCodesV1.NotFound)
        {
            // Another company's or a missing row is a code-less 404 and discloses nothing; it is not a recorded answer.
            return NotFound<T>();
        }
        catch (AccountingMikroExportRefusalException error)
        {
            refusal = new(AccountingApiStatus.Conflict, null, false, error.Code, error.Field);
        }
        catch (AccountingStoreException error) when (error.Code == AccountingStoreCodes.ConcurrentChange)
        {
            return await WinnerOrConflictAsync<T>(commandName, metadata, payloadJson, fence, token);
        }
        catch (AccountingStoreException error) when (error.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException)
        {
            // Not a business answer (e.g. the Cari code source is unavailable): nothing is recorded, retry is safe.
            return Unavailable<T>();
        }

        try
        {
            var stored = await store.RecordRefusalAsync(commandName, payloadJson,
                JsonSerializer.Serialize(refusal, Json), metadata, fence, token);
            await fence(token);
            return stored is null ? refusal : Answer<T>(stored, metadata.ActorId, payloadJson);
        }
        catch (DeniedException)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException error) when (error.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException)
        {
            return Unavailable<T>();
        }
    }

    // A lost race: when the same key's winner is recorded, its answer is this request's answer (a replay, or an
    // idempotency conflict for another actor/payload); otherwise the change was concurrent (409, nothing recorded).
    private async Task<AccountingApiResult<T>> WinnerOrConflictAsync<T>(string commandName, AccountingCommandMetadata metadata,
        string payloadJson, Func<CancellationToken, Task> fence, CancellationToken token) where T : class
    {
        try
        {
            await fence(token);
            var stored = await store.FindStoredAsync(commandName, metadata, token);
            await fence(token);
            return stored is null
                ? new(AccountingApiStatus.Conflict, null, false, AccountingStoreCodes.ConcurrentChange)
                : Answer<T>(stored, metadata.ActorId, payloadJson);
        }
        catch (DeniedException)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException error) when (error.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied<T>();
        }
        catch (AccountingStoreException)
        {
            return Unavailable<T>();
        }
    }

    /// <summary>Answers a stored attempt: the same actor and payload replay it with the first correlation.</summary>
    public static AccountingApiResult<T> Answer<T>(AccountingMikroExportStoredAnswerV1 stored, string actorId, string payloadJson)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (!string.Equals(stored.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(stored.PayloadHash, AccountingMikroExportRulesV1.Sha256(payloadJson), StringComparison.Ordinal))
            return new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict);
        var result = JsonSerializer.Deserialize<AccountingApiResult<T>>(stored.ResultJson, Json)
            ?? throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "Stored Mikro export answer is unreadable.");
        return result with { IsReplay = true, OriginalCorrelationId = stored.CorrelationId };
    }

    private Func<CancellationToken, Task> Fence(string permission, Guid company, Guid actor) => async token =>
    {
        token.ThrowIfCancellationRequested();
        if (!ContextMatches(company, actor)) throw new DeniedException();
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, token);
        if (!Granted(scope) || !ContextMatches(company, actor)) throw new DeniedException();
    };

    private static bool Granted(PermissionScope? scope) => scope is { IsGranted: true, IsCompanyWide: true };

    private bool TryContext(out Guid company, out Guid actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = Guid.Empty;
        return companyContext.IsResolved && company != Guid.Empty && currentUser.IsAuthenticated
            && Guid.TryParse(currentUser.UserId, out actor) && actor != Guid.Empty && currentUser.CanAccessCompany(company);
    }

    private bool ContextMatches(Guid company, Guid actor) =>
        TryContext(out var currentCompany, out var currentActor) && currentCompany == company && currentActor == actor;

    private static AccountingApiResult<T> Invalid<T>(string field) where T : class =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<T> Denied<T>() where T : class =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static AccountingApiResult<T> NotFound<T>() where T : class => new(AccountingApiStatus.NotFound, null, false, null);

    private static AccountingApiResult<T> Unavailable<T>() where T : class => new(AccountingApiStatus.Unavailable, null, false, null);
}

/// <summary>Store-side sentinel codes the service maps (never put on the wire as-is).</summary>
public static class AccountingMikroExportStoreCodesV1
{
    /// <summary>The row or batch does not exist in the server-resolved company: a code-less 404 (not recorded).</summary>
    public const string NotFound = "mikro_export_not_found";
}

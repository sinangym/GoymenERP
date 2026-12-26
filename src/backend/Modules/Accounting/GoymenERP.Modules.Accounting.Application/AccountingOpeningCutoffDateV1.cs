using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// Q-19 küçük paket (a), proje kuralı approved: the company's opening cutoff date ("açılış kesim tarihi"). One definition
/// per company. A date is proposed by one person and becomes effective only when ANOTHER person approves it (maker ≠
/// checker; a check constraint holds it too). Changing an approved date is a new proposal and a new approval; the approval
/// of such a change is refused while an opening journal is posted (<see cref="AccountingOpeningCutoffCodesV1.OpeningJournalPosted"/>)
/// or while Finance holds accepted invoices that depend on the current date
/// (<see cref="AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend"/>; unknown → 503). The first approval and every change
/// are also refused while other dated Finance records lie on or before the new day, or openings were approved as of the
/// current one (YOL-D259). No date is seeded or assumed.
/// </summary>
public static class AccountingOpeningCutoffStatusesV1
{
    /// <summary>A proposal waits for another person's approval (an earlier approved date, if any, stays effective).</summary>
    public const string Proposed = "Proposed";

    /// <summary>The date is approved and effective; nothing waits.</summary>
    public const string Approved = "Approved";

    public static bool IsKnown(string? status) => status is Proposed or Approved;
}

public static class AccountingOpeningCutoffCommandNamesV1
{
    public const string Propose = "accounting.opening-cutoff.propose.v1";
    public const string Approve = "accounting.opening-cutoff.approve.v1";
}

public static class AccountingOpeningCutoffCodesV1
{
    /// <summary>The approver proposed the date (maker ≠ checker). Answered 403, never recorded.</summary>
    public const string SelfApproval = "accounting_opening_cutoff_self_approval";

    /// <summary>Nothing waits for approval.</summary>
    public const string NoPendingProposal = "accounting_opening_cutoff_no_pending_proposal";

    /// <summary>The proposed date is the approved one, or the one already waiting.</summary>
    public const string Unchanged = "accounting_opening_cutoff_unchanged";

    /// <summary>An approved opening journal exists: the approved cutoff date is no longer changed.</summary>
    public const string OpeningJournalPosted = "accounting_opening_cutoff_opening_journal_posted";

    /// <summary>
    /// Finance holds accepted invoices whose treatment depends on the approved cutoff date; the 409 carries their count and
    /// document date range.
    /// </summary>
    public const string FinanceAcceptancesDepend = "accounting_opening_cutoff_finance_acceptances_depend";

    /// <summary>Finance's own code: other dated records lie on or before the new day; the 409 carries their count and range.</summary>
    public const string FinanceDatedRecords = "finance_opening_cutoff_change_dated_records";

    /// <summary>Finance's own code: openings were approved as of the date in force; the 409 carries their count.</summary>
    public const string FinanceApprovedOpenings = "finance_opening_cutoff_change_approved_openings";

    public static IReadOnlyList<string> ProposeConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        FinanceAcceptancesDepend, OpeningJournalPosted, Unchanged, FinanceApprovedOpenings, FinanceDatedRecords,
    ];

    public static IReadOnlyList<string> ApproveConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        FinanceAcceptancesDepend, NoPendingProposal, OpeningJournalPosted, FinanceApprovedOpenings, FinanceDatedRecords,
    ];
}

/// <summary>
/// Proposes <paramref name="CutoffDate"/>. <paramref name="ExpectedVersion"/> is the definition's version, 0 when the company
/// has none yet.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProposeAccountingOpeningCutoffRequestV1(
    [property: JsonRequired] DateOnly CutoffDate,
    [property: JsonRequired] long ExpectedVersion);

/// <summary>Approves the waiting proposal at the given version.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveAccountingOpeningCutoffRequestV1([property: JsonRequired] long ExpectedVersion);

/// <summary>
/// The stored definition. <see cref="CutoffDate"/> is the APPROVED, effective date (null until a first approval).
/// <see cref="ProposedCutoffDate"/> / <see cref="ProposedByUserId"/> are the latest proposal: waiting when
/// <see cref="Status"/> is Proposed, the approved one's trace otherwise. <see cref="ApprovedProposedByUserId"/> proposed the
/// approved date and is never <see cref="ApprovedByUserId"/>.
/// </summary>
public sealed record AccountingOpeningCutoffRecordV1(
    Guid CompanyId,
    DateOnly? CutoffDate,
    string Status,
    DateOnly ProposedCutoffDate,
    Guid ProposedByUserId,
    DateTimeOffset ProposedAtUtc,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    Guid? ApprovedProposedByUserId,
    long Version,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    Guid UpdatedByUserId,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// The definition as the API shows it. <see cref="Configured"/> false: the company has no definition (every other member is
/// null, version "0"). <see cref="PendingCutoffDate"/> is set only while a proposal waits.
/// </summary>
public sealed record AccountingOpeningCutoffViewV1(
    bool Configured,
    DateOnly? CutoffDate,
    string? Status,
    DateOnly? PendingCutoffDate,
    Guid? ProposedByUserId,
    DateTimeOffset? ProposedAtUtc,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    Guid? ApprovedProposedByUserId,
    string Version);

/// <summary>
/// What a new date would disturb in Finance: <see cref="Count"/> accepted invoices (or, by the answer's code, other dated
/// records or approved openings) whose dates lie between <see cref="EarliestDocumentDate"/> and <see cref="LatestDocumentDate"/> (both null when none of them has a
/// stored document date; Finance counts such an invoice but leaves it out of the range). Sent on the 409 only; never recorded.
/// </summary>
public sealed record AccountingOpeningCutoffDependenceV1(int Count, DateOnly? EarliestDocumentDate, DateOnly? LatestDocumentDate);

/// <summary>
/// Accounting's consumer answer of what stands in the way of a new cutoff date in Finance. <see cref="Known"/> false:
/// Finance could not tell (nothing else is meaningful). <see cref="Code"/> null with a positive count: accepted invoices
/// (<see cref="AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend"/>); otherwise Finance's own code of the refusal.
/// </summary>
public sealed record AccountingOpeningCutoffDependenceAnswerV1(bool Known, int Count, DateOnly? EarliestDocumentDate,
    DateOnly? LatestDocumentDate, string? Code = null)
{
    public static AccountingOpeningCutoffDependenceAnswerV1 Unknown { get; } = new(false, 0, null, null);

    /// <summary>
    /// A Known answer whose count and dates agree: Count 0 has no dates; a positive count has both dates (earliest ≤ latest)
    /// or neither (YOL-D259: an invoice without a stored document date is counted but not in the range).
    /// </summary>
    public bool IsConsistent => Known && Count >= 0
        && (Code is null or AccountingOpeningCutoffCodesV1.FinanceDatedRecords or AccountingOpeningCutoffCodesV1.FinanceApprovedOpenings)
        && (Count == 0
            ? Code is null && EarliestDocumentDate is null && LatestDocumentDate is null
            : EarliestDocumentDate is { } earliest && LatestDocumentDate is { } latest
                ? earliest <= latest
                : EarliestDocumentDate is null && LatestDocumentDate is null);
}

/// <summary>
/// Consumer port: what stands in the way in Finance when <c>newCutoff</c> takes the place of <c>inForce</c> (null: the first
/// approval). Implemented by a host adapter over Finance's <c>IFinanceOpeningCutoffDependentAcceptanceReadPortV1</c> and its
/// change rules; Accounting reads no Finance table and repeats no rule. A host without it approves no date (503).
/// </summary>
public interface IAccountingOpeningCutoffDependencePortV1
{
    Task<AccountingOpeningCutoffDependenceAnswerV1> ReadAsync(Guid companyId, DateOnly? inForce, DateOnly newCutoff,
        CancellationToken cancellationToken = default);
}

public sealed class AccountingOpeningCutoffRefusalException(string code, string? field = null)
    : Exception($"The opening cutoff command was refused: {code}.")
{
    public string Code { get; } = code;
    public string? Field { get; } = field;
}

public sealed class AccountingOpeningCutoffAuthorityDeniedException()
    : Exception("The opening cutoff authority is no longer valid.");

/// <summary>
/// The definition of the server-resolved company. Each write is one transaction and one save: the row, the ADR-011 command
/// attempt (through <see cref="AccountingCommandMetadata.Completion"/>) and the audit event.
/// </summary>
public interface IAccountingOpeningCutoffStoreV1
{
    /// <summary>The company's definition, or null.</summary>
    Task<AccountingOpeningCutoffRecordV1?> ReadAsync(CancellationToken cancellationToken = default);

    Task<AccountingOpeningCutoffRecordV1> ProposeAsync(
        DateOnly cutoffDate,
        long expectedVersion,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies the waiting proposal; refuses its proposer (<see cref="AccountingOpeningCutoffCodesV1.SelfApproval"/>) and,
    /// for a change of an approved date, a company with a posted opening journal
    /// (<see cref="AccountingOpeningCutoffCodesV1.OpeningJournalPosted"/>), read inside the same serializable transaction.
    /// <paramref name="freshAuthorityFence"/> first runs inside that transaction after the activation lock is held and after
    /// the posted-journal check; the service re-reads Finance's dependence there and a refusal it throws rolls back.
    /// </summary>
    Task<AccountingOpeningCutoffRecordV1> ApproveAsync(
        long expectedVersion,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>Pure rules of the definition (unit-tested without a store).</summary>
public static class AccountingOpeningCutoffRulesV1
{
    /// <summary>A proposal that changes nothing: the date already approved with nothing waiting, or the date already waiting.</summary>
    public static bool IsUnchanged(AccountingOpeningCutoffRecordV1? current, DateOnly proposed) =>
        current is not null
        && (current.Status == AccountingOpeningCutoffStatusesV1.Proposed
            ? current.ProposedCutoffDate == proposed
            : current.CutoffDate == proposed);

    /// <summary>The proposal (or its approval) changes an already approved date.</summary>
    public static bool ChangesApprovedDate(AccountingOpeningCutoffRecordV1? current, DateOnly proposed) =>
        current?.CutoffDate is { } approved && approved != proposed;

    /// <summary>
    /// Finance's answer for a new date: null = no refusal; <see cref="AccountingApiStatus.Unavailable"/>
    /// when Finance could not tell (or answered inconsistently); a 409 with the count and range when records stand in the way.
    /// </summary>
    public static (AccountingApiStatus Status, AccountingOpeningCutoffDependenceV1? Dependence)? Dependence(
        AccountingOpeningCutoffDependenceAnswerV1? answer)
    {
        if (answer is null || !answer.IsConsistent)
        {
            return (AccountingApiStatus.Unavailable, null);
        }

        return answer.Count == 0
            ? null
            : (AccountingApiStatus.Conflict, new AccountingOpeningCutoffDependenceV1(answer.Count,
                answer.EarliestDocumentDate, answer.LatestDocumentDate));
    }

    /// <summary>The approved, effective date, or null (none, or never approved).</summary>
    public static DateOnly? Effective(AccountingOpeningCutoffRecordV1? record) =>
        record is { CutoffDate: { } approved, ApprovedByUserId: not null } ? approved : null;
}

/// <summary>
/// The K3 command skeleton for the opening cutoff definition. No new permission name (no grant): proposing needs the normal
/// journal draft create name, approving its approve name, reading either (the names the opening journal itself uses).
/// Permission is measured before and after every read and inside the store transaction; one ADR-011 attempt per (command,
/// key) replayed with the original correlation; another request or actor under the key refused. The proposal of a change and
/// every approval ask Finance (unknown → 503; records in the way → 409 with count and range); those two answers and the
/// posted-journal refusal depend on other records' state, so like the opening gate they are not recorded under the key
/// (the same key is judged again).
/// </summary>
public sealed class AccountingOpeningCutoffServiceV1(
    IAccountingOpeningCutoffStoreV1 store,
    IAccountingCommandLog commands,
    NormalJournalPermissionBindingV1 permissions,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IAccountingOpeningCutoffDependencePortV1? dependence = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AccountingApiResult<AccountingOpeningCutoffViewV1>> ReadAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryContext(out var company, out var actor)
            || !await AuthorizeAnyAsync(company, actor, cancellationToken))
        {
            return Denied();
        }

        AccountingOpeningCutoffRecordV1? record;
        try
        {
            record = await store.ReadAsync(cancellationToken);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied();
        }

        if (!await AuthorizeAnyAsync(company, actor, cancellationToken) || record is not null && record.CompanyId != company)
        {
            return Denied();
        }

        return new(AccountingApiStatus.Ok, View(record), false, null);
    }

    public Task<AccountingApiResult<AccountingOpeningCutoffViewV1>> ProposeAsync(
        ProposeAccountingOpeningCutoffRequestV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromResult(Invalid("request"));
        }

        if (request.ExpectedVersion < 0)
        {
            return Task.FromResult(Invalid("expectedVersion"));
        }

        if (request.CutoffDate == default)
        {
            return Task.FromResult(Invalid("cutoffDate"));
        }

        return RunAsync(
            AccountingOpeningCutoffCommandNamesV1.Propose,
            permissions.CreatePermission,
            idempotencyKey,
            new { cutoffDate = request.CutoffDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), request.ExpectedVersion },
            async (metadata, company, actor, now, token) =>
            {
                var current = await store.ReadAsync(token);
                await FenceAsync(permissions.CreatePermission, company, actor, token);
                if (current is not null && current.Version != request.ExpectedVersion
                    || current is null && request.ExpectedVersion != 0)
                {
                    return new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Conflict, null, false,
                        AccountingApiCodes.VersionConflict, "expectedVersion", request.ExpectedVersion, current?.Version ?? 0);
                }

                if (AccountingOpeningCutoffRulesV1.IsUnchanged(current, request.CutoffDate))
                {
                    return new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Conflict, null, false,
                        AccountingOpeningCutoffCodesV1.Unchanged, "cutoffDate");
                }

                if (AccountingOpeningCutoffRulesV1.ChangesApprovedDate(current, request.CutoffDate)
                    && await ChangeRefusalAsync(company, actor, permissions.CreatePermission, current!.CutoffDate,
                        request.CutoffDate, token) is { } refused)
                {
                    return refused;
                }

                var record = await store.ProposeAsync(request.CutoffDate, request.ExpectedVersion, actor, now,
                    fence => FenceAsync(permissions.CreatePermission, company, actor, fence), metadata, token);
                return new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Ok, View(record), false, null);
            },
            cancellationToken);
    }

    public Task<AccountingApiResult<AccountingOpeningCutoffViewV1>> ApproveAsync(
        ApproveAccountingOpeningCutoffRequestV1? request,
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
            AccountingOpeningCutoffCommandNamesV1.Approve,
            permissions.ApprovePermission,
            idempotencyKey,
            new { request.ExpectedVersion },
            async (metadata, company, actor, now, token) =>
            {
                var current = await store.ReadAsync(token);
                await FenceAsync(permissions.ApprovePermission, company, actor, token);
                if (current is not null && current.Status == AccountingOpeningCutoffStatusesV1.Proposed
                    && current.ProposedByUserId == actor)
                {
                    // Maker ≠ checker before Finance is asked; the store and the check constraint hold it too.
                    throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.SelfApproval);
                }

                // YOL-D259: the first approval puts a date in force as a change does, so both ask Finance. A row the store is
                // going to refuse (another version, nothing waiting) asks nothing.
                var waiting = current is { Status: AccountingOpeningCutoffStatusesV1.Proposed }
                    && current.Version == request.ExpectedVersion && current.CutoffDate != current.ProposedCutoffDate
                        ? current
                        : null;
                if (waiting is not null && await ChangeRefusalAsync(company, actor, permissions.ApprovePermission,
                        waiting.CutoffDate, waiting.ProposedCutoffDate, token) is { } refused)
                {
                    return refused;
                }

                // P2-1: the answer above was read before the activation lock. A Finance dated write
                // that held the lock Shared may have committed a dependent invoice or record since; the store's first in-transaction
                // fence runs after it holds the lock Exclusive (and after its posted-journal check), so Finance is asked
                // again there and the approval is decided on that answer. The store's version check makes the pre-lock
                // `waiting` the same dates the store sees on the locked row.
                var dependenceReread = waiting is null;
                async Task GuardAsync(CancellationToken fence)
                {
                    await FenceAsync(permissions.ApprovePermission, company, actor, fence);
                    if (dependenceReread)
                    {
                        return;
                    }

                    dependenceReread = true;
                    if (await ChangeRefusalAsync(company, actor, permissions.ApprovePermission, waiting!.CutoffDate,
                            waiting.ProposedCutoffDate, fence) is { } late)
                    {
                        throw new LateDependenceRefusalException(late);
                    }
                }

                try
                {
                    var record = await store.ApproveAsync(request.ExpectedVersion, actor, now, GuardAsync, metadata, token);
                    return new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Ok, View(record), false, null);
                }
                catch (LateDependenceRefusalException late)
                {
                    // The store rolled the approval back; like the pre-lock answer it is not recorded under the key.
                    return late.Result;
                }
            },
            cancellationToken);
    }

    public static AccountingOpeningCutoffViewV1 View(AccountingOpeningCutoffRecordV1? record) =>
        record is null
            ? new AccountingOpeningCutoffViewV1(false, null, null, null, null, null, null, null, null, "0")
            : new AccountingOpeningCutoffViewV1(true, record.CutoffDate, record.Status,
                record.Status == AccountingOpeningCutoffStatusesV1.Proposed ? record.ProposedCutoffDate : null,
                record.ProposedByUserId, record.ProposedAtUtc, record.ApprovedByUserId, record.ApprovedAtUtc,
                record.ApprovedProposedByUserId, record.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// A new date: Finance must tell what stands in its way. Unknown or a host without the port → 503; a positive count → 409
    /// with Finance's code (accepted invoices: this module's own), the count and the date range.
    /// </summary>
    private async Task<AccountingApiResult<AccountingOpeningCutoffViewV1>?> ChangeRefusalAsync(Guid company, Guid actor,
        string permission, DateOnly? inForce, DateOnly newCutoff, CancellationToken cancellationToken)
    {
        AccountingOpeningCutoffDependenceAnswerV1? answer = null;
        if (dependence is not null)
        {
            try
            {
                answer = await dependence.ReadAsync(company, inForce, newCutoff, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                answer = null;
            }
        }

        await FenceAsync(permission, company, actor, cancellationToken);
        if (AccountingOpeningCutoffRulesV1.Dependence(answer) is not { } refusal)
        {
            return null;
        }

        return refusal.Status == AccountingApiStatus.Unavailable
            ? new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Unavailable, null, false, null)
            : new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Conflict, null, false,
                answer!.Code ?? AccountingOpeningCutoffCodesV1.FinanceAcceptancesDepend) { OpeningCutoffDependence = refusal.Dependence };
    }

    /// <summary>Finance's answer re-read under the activation lock refused the change; carries the 409/503 out of the store.</summary>
    private sealed class LateDependenceRefusalException(AccountingApiResult<AccountingOpeningCutoffViewV1> result)
        : Exception("Finance's cutoff dependence re-read under the activation lock refused the change.")
    {
        public AccountingApiResult<AccountingOpeningCutoffViewV1> Result { get; } = result;
    }

    private async Task<AccountingApiResult<AccountingOpeningCutoffViewV1>> RunAsync(
        string commandName,
        string permission,
        string idempotencyKey,
        object canonicalRequest,
        Func<AccountingCommandMetadata, Guid, Guid, DateTimeOffset, CancellationToken,
            Task<AccountingApiResult<AccountingOpeningCutoffViewV1>>> write,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Invalid("idempotencyKey");
        }

        if (!ErpPermissions.IsKnown(permission))
        {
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

        AccountingApiResult<AccountingOpeningCutoffViewV1>? completed = null;
        AccountingCommandRecord Complete(object stored)
        {
            completed = stored switch
            {
                AccountingOpeningCutoffRecordV1 record =>
                    new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Ok, View(record), false, null),
                _ => throw new InvalidOperationException("Unsupported opening cutoff command result."),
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

        AccountingApiResult<AccountingOpeningCutoffViewV1> result;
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

            if (result.Status == AccountingApiStatus.Unavailable || result.OpeningCutoffDependence is not null)
            {
                // Finance's answer depends on its own records: not recorded, the same key is judged again.
                return result;
            }
        }
        catch (AccountingOpeningCutoffAuthorityDeniedException)
        {
            return Denied();
        }
        catch (AccountingOpeningCutoffRefusalException exception)
            when (exception.Code == AccountingOpeningCutoffCodesV1.SelfApproval)
        {
            // Maker ≠ checker whatever grants they hold; a 403 stores nothing under the key.
            return Denied();
        }
        catch (AccountingOpeningCutoffRefusalException exception)
            when (exception.Code == AccountingOpeningCutoffCodesV1.OpeningJournalPosted)
        {
            // Read inside the approval's serializable transaction; like the opening gate it is not recorded.
            return new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Conflict, null, false,
                exception.Code, exception.Field);
        }
        catch (AccountingVersionConflictException exception)
        {
            result = new AccountingApiResult<AccountingOpeningCutoffViewV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.VersionConflict, "expectedVersion",
                exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingOpeningCutoffRefusalException exception)
        {
            result = new AccountingApiResult<AccountingOpeningCutoffViewV1>(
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
                : new AccountingApiResult<AccountingOpeningCutoffViewV1>(AccountingApiStatus.Conflict, null, false, exception.Code);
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
            throw new AccountingOpeningCutoffAuthorityDeniedException();
        }
    }

    private async Task<bool> AuthorizeAnyAsync(Guid company, Guid actor, CancellationToken cancellationToken) =>
        await AuthorizeCapturedAsync(permissions.CreatePermission, company, actor, cancellationToken)
        || await AuthorizeCapturedAsync(permissions.ApprovePermission, company, actor, cancellationToken);

    private async Task<bool> AuthorizeCapturedAsync(string permission, Guid company, Guid actor,
        CancellationToken cancellationToken)
    {
        if (!ContextMatches(company, actor) || !ErpPermissions.IsKnown(permission))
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

    private static AccountingApiResult<AccountingOpeningCutoffViewV1> Invalid(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<AccountingOpeningCutoffViewV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static AccountingApiResult<AccountingOpeningCutoffViewV1> Unavailable() =>
        new(AccountingApiStatus.Unavailable, null, false, null);

    private AccountingCommandRecord Record(
        string commandName,
        string keyHash,
        string actorId,
        string requestHash,
        AccountingApiResult<AccountingOpeningCutoffViewV1> result) =>
        new(commandName, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    private static AccountingApiResult<AccountingOpeningCutoffViewV1> Answer(
        AccountingCommandRecord prior, string actorId, string requestHash)
    {
        if (!string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new AccountingApiResult<AccountingOpeningCutoffViewV1>(
                AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<AccountingApiResult<AccountingOpeningCutoffViewV1>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored opening cutoff result could not be read.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }
}

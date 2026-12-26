using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259 (ASSUMPTION-YOLD259-2): the ONE place that keeps Finance's books after the
/// opening cut-off. Every relational save of <see cref="FinanceDbContext"/> that adds a dated money fact, or moves the date
/// of one, is judged against the company's approved cut-off date inside its own transaction:
/// <list type="bullet">
/// <item>Each row type is in exactly one class of <see cref="FinanceOpeningCutoffCatalog"/>: dated (judged by its own date
/// fields), no balance (drafts, commands, settings…; never judged) or opening (the two-person opening records).</item>
/// <item>A dated row on or before the cut-off is refused 422 <see cref="FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff"/>
/// with the date's field; nothing of the save is written. The cut-off
/// not configured, unavailable, a failing port or a dated row with no date is 503 <see cref="FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable"/>.</item>
/// <item>An opening row (<see cref="FinanceOpeningCutoffOpenings"/>: recognised by its stored link to an approved,
/// two-person opening record) passes before the opening journal of its currency is released (Accounting's gate); after the
/// release only a line with its own approved late-day decision passes (FNS-D310: another person approved it; the last day for
/// late documents is not read here). An opening balance or any opening reversal
/// after the release is refused; a gate that cannot be read is 503.</item>
/// </list>
/// Serialization with the approval that puts a cut-off in force: the transaction's FIRST step takes the SQL application
/// lock <see cref="FinanceOpeningCutoffLockV1"/> Shared (transaction owner, 15 s like the passive-party lock), so the
/// cut-off read later in the same transaction cannot change before it commits; every other Finance lock comes after it.
/// <see cref="FinanceDbContext"/> gives an asynchronous save of dated rows its own transaction when its caller has none; one
/// that still reaches the guard outside a transaction is 503 (no lock could come first). InMemory (synthetic service
/// fixtures) is not judged.
/// </summary>
internal sealed class FinanceOpeningCutoffGuard(IServiceProvider services) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    internal const int LockTimeoutMilliseconds = 15000;

    private const string LockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Shared', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    private sealed class TransactionState
    {
        internal readonly HashSet<Guid> LockedCompanies = [];
        internal readonly HashSet<Guid> RefusedCompanies = [];
        internal readonly Dictionary<Guid, FinanceOpeningCutoffDateAnswerV1?> Cutoffs = [];
        internal readonly Dictionary<(Guid Company, Guid Currency), FinanceOpeningReleaseStateV1> Gates = [];
    }

    private static readonly ConditionalWeakTable<DbTransaction, TransactionState> States = new();

    // ---- transaction start: the lock is the first step --------------------------------------------------------------

    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        LockFirst(eventData.Context, result);
        return result;
    }

    public async ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData,
        DbTransaction result, CancellationToken cancellationToken = default)
    {
        await LockFirstAsync(eventData.Context, result, cancellationToken);
        return result;
    }

    // A context that joins a transaction someone else began (a borrowed host transaction) takes the lock when it joins.
    public DbTransaction TransactionUsed(DbConnection connection, TransactionEventData eventData, DbTransaction result)
    {
        LockFirst(eventData.Context, result);
        return result;
    }

    public async ValueTask<DbTransaction> TransactionUsedAsync(DbConnection connection, TransactionEventData eventData,
        DbTransaction result, CancellationToken cancellationToken = default)
    {
        await LockFirstAsync(eventData.Context, result, cancellationToken);
        return result;
    }

    private void LockFirst(DbContext? context, DbTransaction transaction)
    {
        if (CurrentCompany(context) is { } company) Lock(transaction, company, async: false, CancellationToken.None).GetAwaiter().GetResult();
    }

    private async Task LockFirstAsync(DbContext? context, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (CurrentCompany(context) is { } company) await Lock(transaction, company, async: true, cancellationToken);
    }

    private Guid? CurrentCompany(DbContext? context)
    {
        if (context is not FinanceDbContext) return null;
        var company = services.GetService<ICompanyContext>();
        return company is { IsResolved: true } && company.CompanyId != Guid.Empty ? company.CompanyId : null;
    }

    /// <summary>
    /// Takes the cut-off lock for <paramref name="companyId"/> once per transaction. A lock not granted is remembered as not
    /// held: a save with dated rows then answers 503, a save without any is not affected.
    /// </summary>
    private static async Task<bool> Lock(DbTransaction transaction, Guid companyId, bool async, CancellationToken cancellationToken)
    {
        var state = States.GetValue(transaction, static _ => new TransactionState());
        if (state.LockedCompanies.Contains(companyId)) return true;
        // A lock refused once in this transaction is not waited for again (one 15 s wait per transaction at most).
        if (state.RefusedCompanies.Contains(companyId)) return false;
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = LockStatement;
        command.CommandTimeout = LockTimeoutMilliseconds / 1000 + 5;
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.DbType = DbType.String;
        resource.Value = FinanceOpeningCutoffLockV1.Resource(companyId);
        command.Parameters.Add(resource);
        var timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout";
        timeout.DbType = DbType.Int32;
        timeout.Value = LockTimeoutMilliseconds;
        command.Parameters.Add(timeout);
        object? result;
        try
        {
            result = async ? await command.ExecuteScalarAsync(cancellationToken) : command.ExecuteScalar();
        }
        catch (DbException)
        {
            state.RefusedCompanies.Add(companyId);
            return false;
        }

        if (result is not int code || code < 0)
        {
            state.RefusedCompanies.Add(companyId);
            return false;
        }

        state.LockedCompanies.Add(companyId);
        return true;
    }

    // ---- save: judge the rows ---------------------------------------------------------------------------------------

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        JudgeAsync(eventData.Context, async: false, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await JudgeAsync(eventData.Context, async: true, cancellationToken);
        return result;
    }

    private async Task JudgeAsync(DbContext? context, bool async, CancellationToken cancellationToken)
    {
        if (context is not FinanceDbContext database || !database.Database.IsRelational()) return;
        var judged = new List<(EntityEntry Entry, FinanceOpeningCutoffCatalog.Rule Rule)>();
        foreach (var entry in database.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var rule = FinanceOpeningCutoffCatalog.RuleFor(entry.Metadata.ClrType)
                ?? throw FinanceOpeningCutoffViolationException.Unavailable(
                    $"{entry.Metadata.ClrType.Name} is not classified for the opening cut-off.", entry.Metadata.ClrType.Name);
            if (rule.Class == FinanceOpeningCutoffCatalog.RowClass.NoBalance) continue;
            judged.Add((entry, rule));
        }

        if (judged.Count == 0) return;

        // A dated fact is written only inside the command's own transaction, whose first step took the cut-off lock.
        if (database.Database.CurrentTransaction is not { } transaction)
            throw FinanceOpeningCutoffViolationException.Unavailable(
                "A dated Finance row was saved outside a transaction.", judged[0].Entry.Metadata.ClrType.Name);
        await JudgeRowsAsync(database, transaction.GetDbTransaction(), judged, async, cancellationToken);
    }

    private async Task JudgeRowsAsync(FinanceDbContext database, DbTransaction transaction,
        List<(EntityEntry Entry, FinanceOpeningCutoffCatalog.Rule Rule)> judged, bool async, CancellationToken cancellationToken)
    {
        var state = States.GetValue(transaction, static _ => new TransactionState());
        var timeProvider = services.GetService<TimeProvider>() ?? TimeProvider.System;
        foreach (var (entry, rule) in judged)
        {
            var row = entry.Metadata.ClrType.Name;
            if (entry.Property("CompanyId").CurrentValue is not Guid companyId || companyId == Guid.Empty)
                throw FinanceOpeningCutoffViolationException.Unavailable($"{row} has no company.", row);
            if (!await Lock(transaction, companyId, async, cancellationToken))
                throw FinanceOpeningCutoffViolationException.Unavailable("The opening cut-off lock was not granted.", row);
            var answer = await CutoffAsync(state, companyId, cancellationToken);
            // K-117: fail-closed; a company without a cut-off saves no dated Finance row.
            if (answer is { Status: FinanceOpeningCutoffDateStatusV1.NotConfigured })
                throw FinanceOpeningCutoffViolationException.NotConfigured(row);

            if (answer is not { Status: FinanceOpeningCutoffDateStatusV1.Found, CutoffDate: { } cutoff })
                throw FinanceOpeningCutoffViolationException.Unavailable("The opening cut-off could not be read.", row);

            // A row dated after the cut-off passes as it is (an opening row too). Only a row on or before it needs the
            // opening exception: an approved two-person opening, judged against the release gate and the late-day decision.
            FinanceOpeningCutoffViolationException refusal;
            try
            {
                JudgeDates(entry, rule, cutoff, timeProvider);
                continue;
            }
            catch (FinanceOpeningCutoffViolationException before) when (!before.IsUnavailable)
            {
                refusal = before;
            }

            var opening = await FinanceOpeningCutoffOpenings.ResolveAsync(database, entry, cancellationToken);
            if (opening is null) throw refusal;
            await JudgeOpeningAsync(database, entry, rule, opening, companyId, transaction, state, cancellationToken);
        }
    }

    /// <summary>The dated row's own dates: an added row by every one it carries, a changed row by the dates it changes.</summary>
    private static void JudgeDates(EntityEntry entry, FinanceOpeningCutoffCatalog.Rule rule, DateOnly cutoff, TimeProvider timeProvider)
    {
        var row = entry.Metadata.ClrType.Name;
        if (rule.Today)
        {
            if (entry.State != EntityState.Added) return;
            if (!FinanceBusinessDay.TryToday(timeProvider, out var today))
                throw FinanceOpeningCutoffViolationException.Unavailable("The business day could not be resolved.", row);
            if (today <= cutoff) throw FinanceOpeningCutoffViolationException.Before(row, FieldOf(null));
            return;
        }

        var any = false;
        foreach (var date in rule.Dates)
        {
            var property = entry.Property(date);
            if (entry.State == EntityState.Modified && !property.IsModified) continue;
            if (!FinanceOpeningCutoffCatalog.TryDateOf(property.CurrentValue, out var value))
                throw FinanceOpeningCutoffViolationException.Unavailable($"{row}.{date} is not a date.", row);
            if (value is not { } day) continue;
            any = true;
            if (day <= cutoff) throw FinanceOpeningCutoffViolationException.Before(row, FieldOf(date));
        }

        if (!any && entry.State == EntityState.Added && rule.DateRequired)
            throw FinanceOpeningCutoffViolationException.Unavailable($"{row} carries no date to judge.", row);
    }

    /// <summary>The wire field of a date property (camelCase), or <c>businessDate</c> for a row dated on its save day.</summary>
    private static string FieldOf(string? property) =>
        string.IsNullOrEmpty(property) ? "businessDate" : char.ToLowerInvariant(property[0]) + property[1..];

    private async Task JudgeOpeningAsync(FinanceDbContext database, EntityEntry entry, FinanceOpeningCutoffCatalog.Rule rule,
        FinanceOpeningCutoffOpenings.Link link, Guid companyId, DbTransaction transaction, TransactionState state,
        CancellationToken cancellationToken)
    {
        var row = entry.Metadata.ClrType.Name;
        var field = FieldOf(rule.Dates.FirstOrDefault());
        // Only an approved record decided by a second person produces opening rows.
        if (!link.Approved) throw FinanceOpeningCutoffViolationException.Before(row, field);
        var gate = await GateAsync(state, transaction, companyId, link.CurrencyId, cancellationToken);
        switch (gate)
        {
            case FinanceOpeningReleaseStateV1.NotReleased:
                return;
            case FinanceOpeningReleaseStateV1.Released when link.Kind == FinanceOpeningCutoffOpenings.Kind.LateEligibleBatch:
                // FNS-D310: a line left after the release stands on its own approved late-day decision.
                if (await FinanceOpeningCutoffOpenings.HasApprovedLateDayAsync(database, link, cancellationToken)) return;
                throw FinanceOpeningCutoffViolationException.Before(row, field);
            case FinanceOpeningReleaseStateV1.Released:
                // An opening balance or a reversal after the release: corrected by a normal record after the cut-off.
                throw FinanceOpeningCutoffViolationException.Before(row, field);
            default:
                throw FinanceOpeningCutoffViolationException.Unavailable("The opening release gate could not be read.", row);
        }
    }

    private async Task<FinanceOpeningCutoffDateAnswerV1?> CutoffAsync(TransactionState state, Guid companyId,
        CancellationToken cancellationToken)
    {
        if (state.Cutoffs.TryGetValue(companyId, out var known)) return known;
        FinanceOpeningCutoffDateAnswerV1? answer;
        try
        {
            answer = services.GetService<IFinanceOpeningCutoffDateReadPortV1>() is { } port
                ? await port.ReadAsync(companyId, cancellationToken)
                : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            answer = null;
        }

        state.Cutoffs[companyId] = answer;
        return answer;
    }

    private async Task<FinanceOpeningReleaseStateV1> GateAsync(TransactionState state, DbTransaction transaction, Guid companyId,
        Guid currencyId, CancellationToken cancellationToken)
    {
        if (state.Gates.TryGetValue((companyId, currencyId), out var known)) return known;
        FinanceOpeningReleaseStateV1 answer;
        try
        {
            answer = services.GetService<IFinanceOpeningReleaseReadPortV1>() is { } port
                ? await port.ReadAsync(transaction.Connection!, transaction, companyId, currencyId, cancellationToken)
                : FinanceOpeningReleaseStateV1.Unavailable;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            answer = FinanceOpeningReleaseStateV1.Unavailable;
        }

        if (!Enum.IsDefined(answer)) answer = FinanceOpeningReleaseStateV1.Unavailable;
        // Released never turns back; NotReleased is held by the gate's shared lock until this transaction ends.
        state.Gates[(companyId, currencyId)] = answer;
        return answer;
    }

    private ILogger Logger() =>
        (ILogger?)services.GetService<ILoggerFactory>()?.CreateLogger<FinanceOpeningCutoffGuard>() ?? NullLogger.Instance;
}

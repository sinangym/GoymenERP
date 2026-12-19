using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>What a sub-ledger owner answered for one (kind, scope) on the asked date.</summary>
public enum AccountingSubledgerReadOutcomeV1
{
    Found = 1,
    Denied = 2,
    Unavailable = 3,
}

/// <summary>
/// One currency's sub-ledger total in the owner's natural direction: the outstanding open-item amount of a
/// receivable or a payable (never negative), or a treasury ledger balance (incoming minus outgoing). The
/// reconciliation service alone turns it into the trial balance's debit-minus-credit sign.
/// </summary>
public sealed record AccountingSubledgerBalanceV1(Guid CurrencyId, decimal Amount);

/// <summary>
/// The owner answer. <see cref="Balances"/> is empty unless <see cref="Outcome"/> is Found; an unreadable owner is
/// Denied or Unavailable with a <see cref="Reason"/>, never a zero. <see cref="ReadAtUtc"/> is the owner's read moment of a
/// CURRENT figure (stock, İP-08 / M1b); a dated owner leaves it null.
/// </summary>
public sealed record AccountingSubledgerReadAnswerV1(
    AccountingSubledgerReadOutcomeV1 Outcome,
    IReadOnlyList<AccountingSubledgerBalanceV1> Balances,
    string? Reason,
    DateTimeOffset? ReadAtUtc = null)
{
    public static AccountingSubledgerReadAnswerV1 Found(IReadOnlyList<AccountingSubledgerBalanceV1> balances,
        DateTimeOffset? readAtUtc = null) =>
        new(AccountingSubledgerReadOutcomeV1.Found, balances, null, readAtUtc);

    public static AccountingSubledgerReadAnswerV1 Denied() =>
        new(AccountingSubledgerReadOutcomeV1.Denied, [], AccountingSubledgerUnavailableReasonsV1.Denied);

    public static AccountingSubledgerReadAnswerV1 Unavailable(string reason) =>
        new(AccountingSubledgerReadOutcomeV1.Unavailable, [], reason);
}

public static class AccountingSubledgerUnavailableReasonsV1
{
    /// <summary>No owner read is connected in this host.</summary>
    public const string NotConnected = "subledger_read_not_connected";

    /// <summary>The owner refused the actor (its own read or amount permission).</summary>
    public const string Denied = "subledger_read_denied";

    /// <summary>The owner could not tell the dated figure (missing date proof, foreign data, malformed amount).</summary>
    public const string OwnerUnavailable = "subledger_read_unavailable";

    /// <summary>The control-account row names a treasury account the owner does not know for this company.</summary>
    public const string ScopeNotFound = "subledger_scope_not_found";

    /// <summary>
    /// No stock value read is connected in this host (<see cref="IAccountingStockValueReadPortV1"/> is not registered).
    /// Prova-2 uses the current value and the dated value is January (#1189 7871442056); no valuation formula is written
    /// in Accounting.
    /// </summary>
    public const string StockValueReadMissing = "stock_value_read_unavailable";
}

/// <summary>
/// On which basis the sub-ledger figure of a line was read. <see cref="AsOf"/>: the owner's dated figure through the
/// report's <c>asOf</c> (Finance). <see cref="Current"/>: the owner's value at the read moment, whatever <c>asOf</c> was
/// asked (stock in prova-2, #1189 7871442056; the dated stock value is January).
/// </summary>
public static class AccountingSubledgerValuationBasesV1
{
    public const string AsOf = "AsOf";
    public const string Current = "Current";

    public static string Of(string subledgerKind) =>
        subledgerKind == AccountingSubledgerKindsV1.Stock ? Current : AsOf;
}

/// <summary>
/// İP-08 / M1b: consumer-declared (Accounting) read of the CURRENT value of the company's own stock, answered by the host
/// over Inventory's owner contract. Inventory measures its own cost-disclosure permission for the server's actor; the
/// answer is Found with <see cref="AccountingSubledgerReadAnswerV1.ReadAtUtc"/>, Denied or Unavailable, never a guessed zero.
/// </summary>
public interface IAccountingStockValueReadPortV1
{
    Task<AccountingSubledgerReadAnswerV1> ReadCurrentAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Consumer-declared read port (Accounting) answered by the sub-ledger owners. It carries no authority of its own:
/// each owner measures its own read permissions for the server's actor; it reads only the server-resolved company
/// and writes nothing.
/// </summary>
public interface IAccountingSubledgerBalanceReadPortV1
{
    Task<AccountingSubledgerReadAnswerV1> ReadAsync(
        Guid companyId,
        string subledgerKind,
        Guid? scopeId,
        DateOnly asOf,
        CancellationToken cancellationToken = default);
}

/// <summary>The default when no owner is connected: every figure Unavailable, never a zero.</summary>
public sealed class UnavailableAccountingSubledgerBalanceReadPortV1 : IAccountingSubledgerBalanceReadPortV1
{
    public Task<AccountingSubledgerReadAnswerV1> ReadAsync(Guid companyId, string subledgerKind, Guid? scopeId,
        DateOnly asOf, CancellationToken cancellationToken = default) =>
        Task.FromResult(AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected));
}

public static class AccountingSubledgerReconciliationStatusesV1
{
    public const string Equal = "Equal";
    public const string Difference = "Difference";
    public const string Unavailable = "Unavailable";
}

/// <summary>
/// One compared figure: the control accounts of one (kind, scope) in one currency. Amounts are exact decimal text in
/// the trial balance's sign (debit minus credit); <see cref="Difference"/> = <see cref="TrialBalance"/> −
/// <see cref="Subledger"/>. An Unavailable line carries no sub-ledger figure and no difference; its currency is null
/// only when neither the ledger nor the row names one. <see cref="ValuationBasis"/> says how the sub-ledger side was read
/// (<see cref="AccountingSubledgerValuationBasesV1"/>); a <c>Current</c> line compares the ledger through <c>asOf</c>
/// with the owner's value at <see cref="SubledgerReadAtUtc"/> (null when the owner gave no figure).
/// </summary>
public sealed record AccountingSubledgerReconciliationLineV1(
    string SubledgerKind,
    Guid? ScopeId,
    Guid? CurrencyId,
    IReadOnlyList<Guid> AccountIds,
    IReadOnlyList<string> AccountCodes,
    string? TrialBalance,
    string? Subledger,
    string? Difference,
    string Status,
    string? UnavailableReason,
    string ValuationBasis,
    DateTimeOffset? SubledgerReadAtUtc);

public sealed record AccountingSubledgerReconciliationSummaryV1(int EqualCount, int DifferenceCount, int UnavailableCount);

/// <summary>
/// Owner-issued evidence for exactly this answer (the trial-balance receipt pattern): <see cref="SourceVersion"/> is the
/// SHA-256 of the canonical inputs (control-account rows, ledger aggregates, owner answers) and lines.
/// </summary>
public sealed record AccountingSubledgerReconciliationReceiptV1(
    string SourceId,
    string SourceVersion,
    Guid CompanyId,
    string ActorId,
    DateTimeOffset ServerAsOfUtc);

public sealed record AccountingSubledgerReconciliationReportV1(
    DateOnly AsOf,
    IReadOnlyList<AccountingSubledgerReconciliationLineV1> Lines,
    AccountingSubledgerReconciliationSummaryV1 Summary,
    AccountingSubledgerReconciliationReceiptV1 Receipt);

/// <summary>
/// İP-08 / M1: compares, for every ACTIVE control-account row of the company, the posted ledger through
/// <c>asOf</c> (the existing trial-balance aggregate, all accounting dates up to and including it) with the sub-ledger
/// owner's dated figure (stock: the owner's CURRENT value, M1b, line basis <c>Current</c>). A figure is Equal only when
/// the difference is exactly zero (YOL-D64, YOL-D92: tolerance 0; no tolerance value exists here). Currencies are never converted or netted. An unmapped account is not reported. An
/// owner that cannot answer makes its lines Unavailable; nothing is guessed. It writes nothing and stops nothing
/// (an automatic stop is M3's scope).
/// </summary>
public sealed class AccountingSubledgerReconciliationServiceV1(
    IAccountingSubledgerControlAccountStoreV1 controlAccounts,
    IAccountingTrialBalanceReadStore trialBalance,
    IAccountingSubledgerBalanceReadPortV1 subledgers,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public const string SourceId = "accounting.subledger-reconciliation.v1";

    public async Task<AccountingApiResult<AccountingSubledgerReconciliationReportV1>> ReadAsync(
        DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        const string permission = AccountingSubledgerReconciliationPermissionNamesV1.Read;
        cancellationToken.ThrowIfCancellationRequested();
        if (asOf == default)
        {
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, "asOf");
        }

        if (!ErpPermissions.IsKnown(permission))
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        if (!TryContext(out var company, out var actor) || !await FenceAsync(company, actor, cancellationToken))
        {
            return Denied();
        }

        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> rows;
        IReadOnlyList<TrialBalanceReadRowV1> ledger;
        try
        {
            rows = await controlAccounts.ListAsync(cancellationToken);
            ledger = await trialBalance.ReadAsync(DateOnly.MinValue, asOf, null, cancellationToken);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.CompanyContextMismatch)
        {
            return Denied();
        }

        if (!await FenceAsync(company, actor, cancellationToken))
        {
            return Denied();
        }

        if (rows.Any(row => row.CompanyId != company)
            || ledger.Any(row => row.AccountId == Guid.Empty || row.CurrencyId == Guid.Empty || row.Debit < 0m || row.Credit < 0m))
        {
            throw new InvalidOperationException("The stored control-account rows or ledger aggregate are invalid.");
        }

        var active = rows.Where(row => row.IsActive).OrderBy(row => row.Id).ToArray();
        var groups = active
            .GroupBy(row => (row.SubledgerKind, row.ScopeId))
            .OrderBy(group => KindOrder(group.Key.SubledgerKind))
            .ThenBy(group => group.Key.ScopeId)
            .ToArray();

        var answers = new List<(string Kind, Guid? Scope, AccountingSubledgerReadAnswerV1 Answer)>(groups.Length);
        foreach (var group in groups)
        {
            var answer = await subledgers.ReadAsync(company, group.Key.SubledgerKind, group.Key.ScopeId, asOf, cancellationToken);
            if (answer is null || answer.Outcome == AccountingSubledgerReadOutcomeV1.Found
                && (answer.Balances.Any(balance => balance.CurrencyId == Guid.Empty)
                    || (group.Key.SubledgerKind == AccountingSubledgerKindsV1.Stock) != answer.ReadAtUtc.HasValue))
            {
                answer = AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            answers.Add((group.Key.SubledgerKind, group.Key.ScopeId, answer));
        }

        if (!await FenceAsync(company, actor, cancellationToken))
        {
            return Denied();
        }

        var lines = new List<AccountingSubledgerReconciliationLineV1>();
        for (var index = 0; index < groups.Length; index++)
        {
            lines.AddRange(Compare(groups[index].Key.SubledgerKind, groups[index].Key.ScopeId, [.. groups[index]], ledger,
                answers[index].Answer));
        }

        var summary = new AccountingSubledgerReconciliationSummaryV1(
            lines.Count(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Equal),
            lines.Count(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Difference),
            lines.Count(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Unavailable));
        var receipt = new AccountingSubledgerReconciliationReceiptV1(
            SourceId,
            Hash(company, asOf, active, ledger, answers, lines),
            company,
            actor,
            timeProvider.GetUtcNow());
        return new(AccountingApiStatus.Ok, new AccountingSubledgerReconciliationReportV1(asOf, lines, summary, receipt), false,
            null);
    }

    /// <summary>The comparison of one (kind, scope): pure, deterministic, exact.</summary>
    public static IReadOnlyList<AccountingSubledgerReconciliationLineV1> Compare(
        string kind,
        Guid? scopeId,
        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> accounts,
        IReadOnlyList<TrialBalanceReadRowV1> ledger,
        AccountingSubledgerReadAnswerV1 answer)
    {
        var byAccount = accounts.ToDictionary(account => account.AccountId);
        var basis = AccountingSubledgerValuationBasesV1.Of(kind);
        var mizan = new SortedDictionary<Guid, decimal>();
        foreach (var row in ledger)
        {
            if (byAccount.TryGetValue(row.AccountId, out var account)
                && (account.CurrencyId is null || account.CurrencyId == row.CurrencyId))
            {
                mizan[row.CurrencyId] = mizan.GetValueOrDefault(row.CurrencyId) + (row.Debit - row.Credit);
            }
        }

        if (answer.Outcome != AccountingSubledgerReadOutcomeV1.Found)
        {
            var reason = answer.Reason ?? (answer.Outcome == AccountingSubledgerReadOutcomeV1.Denied
                ? AccountingSubledgerUnavailableReasonsV1.Denied
                : AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            if (mizan.Count == 0)
            {
                var filters = accounts.Select(account => account.CurrencyId).Distinct().ToArray();
                Guid? currency = filters.Length == 1 ? filters[0] : null;
                return [Unavailable(kind, scopeId, currency, Applying(accounts, currency), null, reason, basis)];
            }

            return [.. mizan.Select(pair => Unavailable(kind, scopeId, pair.Key, Applying(accounts, pair.Key), Text(pair.Value), reason,
                basis))];
        }

        var sign = kind == AccountingSubledgerKindsV1.Payable ? -1m : 1m;
        var subledger = new SortedDictionary<Guid, decimal>();
        foreach (var balance in answer.Balances)
        {
            subledger[balance.CurrencyId] = subledger.GetValueOrDefault(balance.CurrencyId) + sign * balance.Amount;
        }

        var lines = new List<AccountingSubledgerReconciliationLineV1>();
        if (mizan.Count == 0 && subledger.Count == 0)
        {
            // Both sides are empty: the mapped row is still shown, compared at zero, never dropped.
            var filters = accounts.Select(account => account.CurrencyId).Distinct().ToArray();
            Guid? currency = filters.Length == 1 ? filters[0] : null;
            var applying = Applying(accounts, currency);
            return [new AccountingSubledgerReconciliationLineV1(kind, scopeId, currency,
                [.. applying.Select(account => account.AccountId)], [.. applying.Select(account => account.AccountCode)],
                Text(0m), Text(0m), Text(0m), AccountingSubledgerReconciliationStatusesV1.Equal, null, basis, answer.ReadAtUtc)];
        }

        foreach (var currency in mizan.Keys.Union(subledger.Keys).Order())
        {
            var ledgerAmount = mizan.GetValueOrDefault(currency);
            var subledgerAmount = subledger.GetValueOrDefault(currency);
            var difference = ledgerAmount - subledgerAmount;
            var applying = Applying(accounts, currency);
            lines.Add(new AccountingSubledgerReconciliationLineV1(kind, scopeId, currency,
                [.. applying.Select(account => account.AccountId)], [.. applying.Select(account => account.AccountCode)],
                Text(ledgerAmount), Text(subledgerAmount), Text(difference),
                difference == 0m ? AccountingSubledgerReconciliationStatusesV1.Equal : AccountingSubledgerReconciliationStatusesV1.Difference,
                null, basis, answer.ReadAtUtc));
        }

        return lines;
    }

    private static AccountingSubledgerReconciliationLineV1 Unavailable(string kind, Guid? scopeId, Guid? currency,
        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> applying, string? trialBalanceText, string reason,
        string basis) =>
        new(kind, scopeId, currency, [.. applying.Select(account => account.AccountId)],
            [.. applying.Select(account => account.AccountCode)], trialBalanceText, null, null,
            AccountingSubledgerReconciliationStatusesV1.Unavailable, reason, basis, null);

    private static AccountingSubledgerControlAccountRecordV1[] Applying(
        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> accounts, Guid? currency) =>
        [.. accounts.Where(account => account.CurrencyId is null || currency is null || account.CurrencyId == currency)
            .OrderBy(account => account.AccountCode, StringComparer.Ordinal).ThenBy(account => account.AccountId)];

    private static int KindOrder(string kind)
    {
        for (var index = 0; index < AccountingSubledgerKindsV1.All.Count; index++)
        {
            if (AccountingSubledgerKindsV1.All[index] == kind)
            {
                return index;
            }
        }

        return int.MaxValue;
    }

    private static string Hash(
        Guid company,
        DateOnly asOf,
        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> active,
        IReadOnlyList<TrialBalanceReadRowV1> ledger,
        IReadOnlyList<(string Kind, Guid? Scope, AccountingSubledgerReadAnswerV1 Answer)> answers,
        IReadOnlyList<AccountingSubledgerReconciliationLineV1> lines)
    {
        var mapped = active.Select(row => row.AccountId).ToHashSet();
        var canonical = new StringBuilder()
            .Append(SourceId).Append('\n')
            .Append(company.ToString("D")).Append('\n')
            .Append(asOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('\n');
        foreach (var row in active)
        {
            canonical.Append("map|").Append(row.Id.ToString("D")).Append('|').Append(row.Version.ToString(CultureInfo.InvariantCulture))
                .Append('|').Append(row.AccountId.ToString("D")).Append('|').Append(row.SubledgerKind)
                .Append('|').Append(row.ScopeId?.ToString("D") ?? "*").Append('|').Append(row.CurrencyId?.ToString("D") ?? "*")
                .Append('\n');
        }

        foreach (var row in ledger.Where(row => mapped.Contains(row.AccountId)).OrderBy(row => row.CurrencyId).ThenBy(row => row.AccountId))
        {
            canonical.Append("tb|").Append(row.AccountId.ToString("D")).Append('|').Append(row.CurrencyId.ToString("D"))
                .Append('|').Append(Text(row.Debit)).Append('|').Append(Text(row.Credit)).Append('\n');
        }

        foreach (var (kind, scope, answer) in answers)
        {
            canonical.Append("sl|").Append(kind).Append('|').Append(scope?.ToString("D") ?? "*").Append('|')
                .Append(answer.Outcome.ToString()).Append('|').Append(answer.Reason ?? "-").Append('|')
                .Append(answer.ReadAtUtc?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? "-");
            foreach (var balance in answer.Balances.OrderBy(balance => balance.CurrencyId))
            {
                canonical.Append('|').Append(balance.CurrencyId.ToString("D")).Append(':').Append(Text(balance.Amount));
            }

            canonical.Append('\n');
        }

        foreach (var line in lines)
        {
            canonical.Append("line|").Append(line.SubledgerKind).Append('|').Append(line.ScopeId?.ToString("D") ?? "*")
                .Append('|').Append(line.CurrencyId?.ToString("D") ?? "*").Append('|')
                .Append(string.Join(',', line.AccountIds.Select(id => id.ToString("D")))).Append('|')
                .Append(line.TrialBalance ?? "-").Append('|').Append(line.Subledger ?? "-").Append('|')
                .Append(line.Difference ?? "-").Append('|').Append(line.Status).Append('|').Append(line.UnavailableReason ?? "-")
                .Append('|').Append(line.ValuationBasis).Append('|')
                .Append(line.SubledgerReadAtUtc?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? "-")
                .Append('\n');
        }

        return "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }

    private async Task<bool> FenceAsync(Guid company, string actor, CancellationToken cancellationToken)
    {
        if (!Still(company, actor))
        {
            return false;
        }

        var scope = await authority.RevalidatePermissionScopeAsync(
            AccountingSubledgerReconciliationPermissionNamesV1.Read, company, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return scope is { IsGranted: true, IsCompanyWide: true } && Still(company, actor);
    }

    private bool TryContext(out Guid company, out string actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = currentUser.UserId ?? string.Empty;
        return companyContext.IsResolved && company != Guid.Empty && currentUser.IsAuthenticated && actor.Length > 0
               && currentUser.CanAccessCompany(company);
    }

    private bool Still(Guid company, string actor) =>
        companyContext.IsResolved && companyContext.CompanyId == company && currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, actor, StringComparison.Ordinal) && currentUser.CanAccessCompany(company);

    private static string Text(decimal value) => AccountingApiService.Text(value);

    private static AccountingApiResult<AccountingSubledgerReconciliationReportV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
}

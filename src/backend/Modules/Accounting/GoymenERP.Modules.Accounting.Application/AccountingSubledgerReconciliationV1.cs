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
/// One currency's sub-ledger total in the trial balance's debit-minus-credit sign: the party balance (debit: the parties
/// owe the company) or a treasury ledger balance (incoming minus outgoing). The owner figures are taken as stated.
/// </summary>
public sealed record AccountingSubledgerBalanceV1(Guid CurrencyId, decimal Amount);

/// <summary>
/// İP-08 / M1c (kural 5, option (a)): what the party owner told about one currency's invoice
/// open items accepted AFTER the report date with a document date on or before it: how many and the net of their
/// recorded original amounts in the trial balance's sign (receivable +, payable −). Information only; never compared.
/// </summary>
public sealed record AccountingSubledgerLateAcceptanceV1(Guid CurrencyId, int ItemCount, decimal Amount);

/// <summary>The codes of a line's explanatory note.</summary>
public static class AccountingSubledgerNoteCodesV1
{
    /// <summary>
    /// The party ledger counts an invoice open item on the day Finance accepted it, the trial balance on the invoice's
    /// document (accounting) date: invoices accepted after <c>asOf</c> but dated on or before it are in the trial balance
    /// and not yet in the party ledger (decision item 5 (a)).
    /// </summary>
    public const string PartyLateAcceptance = "party_late_acceptance";
}

/// <summary>
/// A party line's late-acceptance note (<see cref="AccountingSubledgerNoteCodesV1.PartyLateAcceptance"/>): the number of
/// such invoice open items in the line's currency and their net amount (exact decimal text, the trial balance's sign).
/// It explains a difference and never changes it: the line's figures, difference and status stay as compared
/// (tolerance 0).
/// </summary>
public sealed record AccountingSubledgerLateAcceptanceNoteV1(string Code, int ItemCount, string Amount);

/// <summary>
/// The owner answer. <see cref="Balances"/> is empty unless <see cref="Outcome"/> is Found; an unreadable owner is
/// Denied or Unavailable with a <see cref="Reason"/>, never a zero. <see cref="ReadAtUtc"/> is the owner's read moment of a
/// CURRENT figure (stock, İP-08 / M1b); a dated owner leaves it null.
/// </summary>
public sealed record AccountingSubledgerReadAnswerV1(
    AccountingSubledgerReadOutcomeV1 Outcome,
    IReadOnlyList<AccountingSubledgerBalanceV1> Balances,
    string? Reason,
    DateTimeOffset? ReadAtUtc = null,
    AccountingStockValueDetailV1? StockDetail = null,
    IReadOnlyList<AccountingSubledgerLateAcceptanceV1>? LateAcceptances = null)
{
    public static AccountingSubledgerReadAnswerV1 Found(IReadOnlyList<AccountingSubledgerBalanceV1> balances,
        DateTimeOffset? readAtUtc = null, AccountingStockValueDetailV1? stockDetail = null,
        IReadOnlyList<AccountingSubledgerLateAcceptanceV1>? lateAcceptances = null) =>
        new(AccountingSubledgerReadOutcomeV1.Found, balances, null, readAtUtc, stockDetail, lateAcceptances);

    /// <summary>An unreadable stock value that still shows the owner's parts it could tell (information only).</summary>
    public static AccountingSubledgerReadAnswerV1 UnavailableStock(string reason, DateTimeOffset readAtUtc,
        AccountingStockValueDetailV1? stockDetail) =>
        new(AccountingSubledgerReadOutcomeV1.Unavailable, [], reason, readAtUtc, stockDetail);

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
    /// Prova-2 uses the current value and the dated value is January; no valuation formula is written
    /// in Accounting.
    /// </summary>
    public const string StockValueReadMissing = "stock_value_read_unavailable";

    /// <summary>
    /// The stock value could not be rounded for the comparison: the Settings money profile of the ledger currency
    /// (<see cref="AccountingMoneyOperations.JournalAmountV1"/>) was not readable on the read date. Nothing is rounded to a
    /// guessed scale.
    /// </summary>
    public const string StockValueScaleUnavailable = "stock_value_scale_unavailable";

    /// <summary>
    /// Inventory's stock or cost state moved while the stock value was being read (twice): no figure is given, never a
    /// total mixed from two moments. Reading the report again answers.
    /// </summary>
    public const string StockValueConcurrentChange = "stock_value_concurrent_change";
}

/// <summary>The parts of the stock value: total = on hand + held elsewhere + in transit.</summary>
public static class AccountingStockValuePartsV1
{
    /// <summary>"Elde": own goods the company holds.</summary>
    public const string OnHand = "OnHand";

    /// <summary>"Dışarıda": own goods a subcontractor or consignee holds, at their recorded cost.</summary>
    public const string HeldElsewhere = "HeldElsewhere";

    /// <summary>"Yolda": own goods of a dispatched transfer, at the dispatch cost.</summary>
    public const string InTransit = "InTransit";
}

/// <summary>
/// One part's exact value as the owner told it (<c>Value</c>), or <c>Unavailable</c> with the owner's code and the first
/// location and product where the owner found it.
/// </summary>
public sealed record AccountingStockValuePartV1(
    string Part,
    string Status,
    string? Amount,
    string? UnavailableCode,
    Guid? UnavailableLocationId,
    Guid? UnavailableProductId);

/// <summary>One cost currency's exact stock value (never rounded) and its parts, as the owner told them.</summary>
public sealed record AccountingStockValuationV1(
    Guid CurrencyId,
    string Status,
    string? ExactTotal,
    string? UnavailableCode,
    Guid? UnavailableLocationId,
    Guid? UnavailableProductId,
    IReadOnlyList<AccountingStockValuePartV1> Parts);

/// <summary>
/// İP-08 / M1b: what the stock line compares and shows. <see cref="Compared"/> is the company base
/// currency (TL) valuation; its exact total is rounded ONCE to the ledger currency's Settings journal-amount scale
/// (<see cref="Scale"/>, the shared money rounding) into <see cref="RoundedTotal"/>, the figure compared with tolerance 0.
/// <see cref="ParallelValuations"/> (USD) are shown for information and never compared, added or converted.
/// </summary>
public sealed record AccountingStockValueDetailV1(
    AccountingStockValuationV1 Compared,
    string? RoundedTotal,
    int? Scale,
    IReadOnlyList<AccountingStockValuationV1> ParallelValuations);

/// <summary>
/// On which basis the sub-ledger figure of a line was read. <see cref="AsOf"/>: the owner's dated figure through the
/// report's <c>asOf</c> (Finance). <see cref="Current"/>: the owner's value at the read moment, whatever <c>asOf</c> was
/// asked.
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
/// <see cref="LateAcceptance"/> is the party line's explanatory note (M1c), null when there is nothing to explain.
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
    DateTimeOffset? SubledgerReadAtUtc,
    AccountingStockValueDetailV1? StockDetail,
    AccountingSubledgerLateAcceptanceNoteV1? LateAcceptance);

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
            ledger = await trialBalance.ReadInLineCurrencyAsync(DateOnly.MinValue, asOf, cancellationToken);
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

        // FNS-D140: only an approved, active row is compared; a prepared change waits for its approval.
        var active = rows.Where(row => row.IsActive && row.ApprovedByUserId is not null).OrderBy(row => row.Id).ToArray();
        var groups = active
            .GroupBy(row => (row.SubledgerKind, row.ScopeId))
            .OrderBy(group => KindOrder(group.Key.SubledgerKind))
            .ThenBy(group => group.Key.ScopeId)
            .ToArray();

        var answers = new List<(string Kind, Guid? Scope, AccountingSubledgerReadAnswerV1 Answer)>(groups.Length);
        foreach (var group in groups)
        {
            var answer = Validated(group.Key.SubledgerKind,
                await subledgers.ReadAsync(company, group.Key.SubledgerKind, group.Key.ScopeId, asOf, cancellationToken));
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

    /// <summary>
    /// An owner answer that breaks the port's shape (a nameless currency, a stock answer without its read moment or a
    /// non-stock one with it, a foreign note) is Unavailable, never compared. Shared with the opening gate (Q-19).
    /// </summary>
    internal static AccountingSubledgerReadAnswerV1 Validated(string kind, AccountingSubledgerReadAnswerV1? answer) =>
        answer is null || answer.Outcome == AccountingSubledgerReadOutcomeV1.Found
            && (answer.Balances.Any(balance => balance.CurrencyId == Guid.Empty)
                || (kind == AccountingSubledgerKindsV1.Stock) != answer.ReadAtUtc.HasValue)
            || answer.StockDetail is not null && kind != AccountingSubledgerKindsV1.Stock
            || answer.LateAcceptances is { } late && !ValidLateAcceptances(kind, answer.Outcome, late)
            ? AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable)
            : answer;

    /// <summary>A note only on a Found party answer: one entry per known currency, each naming at least one item.</summary>
    private static bool ValidLateAcceptances(string kind, AccountingSubledgerReadOutcomeV1 outcome,
        IReadOnlyList<AccountingSubledgerLateAcceptanceV1> late) =>
        kind == AccountingSubledgerKindsV1.Party && outcome == AccountingSubledgerReadOutcomeV1.Found
        && late.All(note => note is not null && note.CurrencyId != Guid.Empty && note.ItemCount > 0)
        && late.Select(note => note.CurrencyId).Distinct().Count() == late.Count;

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
        var posted = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var row in ledger)
        {
            if (byAccount.ContainsKey(row.AccountId))
            {
                // #1476 B P2-3: a currency filter never drops a balance. A posting outside the account's own currency is
                // still a balance of this control account: it joins that currency's figure and the account is listed.
                mizan[row.CurrencyId] = mizan.GetValueOrDefault(row.CurrencyId) + (row.Debit - row.Credit);
                if (!posted.TryGetValue(row.CurrencyId, out var postedAccounts))
                {
                    posted[row.CurrencyId] = postedAccounts = [];
                }

                postedAccounts.Add(row.AccountId);
            }
        }

        AccountingSubledgerControlAccountRecordV1[] Applying(Guid? currency) =>
            [.. accounts.Where(account => account.CurrencyId is null || currency is null || account.CurrencyId == currency
                    || currency is { } posting && posted.TryGetValue(posting, out var inCurrency)
                    && inCurrency.Contains(account.AccountId))
                .OrderBy(account => account.AccountCode, StringComparer.Ordinal).ThenBy(account => account.AccountId)];

        if (answer.Outcome != AccountingSubledgerReadOutcomeV1.Found)
        {
            var reason = answer.Reason ?? (answer.Outcome == AccountingSubledgerReadOutcomeV1.Denied
                ? AccountingSubledgerUnavailableReasonsV1.Denied
                : AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            if (mizan.Count == 0)
            {
                var filters = accounts.Select(account => account.CurrencyId).Distinct().ToArray();
                Guid? currency = filters.Length == 1 ? filters[0] : null;
                return [Unavailable(kind, scopeId, currency, Applying(currency), null, reason, basis, answer)];
            }

            return [.. mizan.Select(pair => Unavailable(kind, scopeId, pair.Key, Applying(pair.Key), Text(pair.Value), reason,
                basis, answer))];
        }

        var subledger = new SortedDictionary<Guid, decimal>();
        foreach (var balance in answer.Balances)
        {
            subledger[balance.CurrencyId] = subledger.GetValueOrDefault(balance.CurrencyId) + balance.Amount;
        }

        var lines = new List<AccountingSubledgerReconciliationLineV1>();
        if (mizan.Count == 0 && subledger.Count == 0)
        {
            // Both sides are empty: the mapped row is still shown, compared at zero, never dropped.
            var filters = accounts.Select(account => account.CurrencyId).Distinct().ToArray();
            Guid? currency = filters.Length == 1 ? filters[0] : null;
            var applying = Applying(currency);
            return [new AccountingSubledgerReconciliationLineV1(kind, scopeId, currency,
                [.. applying.Select(account => account.AccountId)], [.. applying.Select(account => account.AccountCode)],
                Text(0m), Text(0m), Text(0m), AccountingSubledgerReconciliationStatusesV1.Equal, null, basis, answer.ReadAtUtc,
                answer.StockDetail, Note(answer, currency))];
        }

        foreach (var currency in mizan.Keys.Union(subledger.Keys).Order())
        {
            var ledgerAmount = mizan.GetValueOrDefault(currency);
            var subledgerAmount = subledger.GetValueOrDefault(currency);
            var difference = ledgerAmount - subledgerAmount;
            var applying = Applying(currency);
            lines.Add(new AccountingSubledgerReconciliationLineV1(kind, scopeId, currency,
                [.. applying.Select(account => account.AccountId)], [.. applying.Select(account => account.AccountCode)],
                Text(ledgerAmount), Text(subledgerAmount), Text(difference),
                difference == 0m ? AccountingSubledgerReconciliationStatusesV1.Equal : AccountingSubledgerReconciliationStatusesV1.Difference,
                null, basis, answer.ReadAtUtc, answer.StockDetail, Note(answer, currency)));
        }

        return lines;
    }

    /// <summary>
    /// The late-acceptance note of a Found party line's currency (M1c): the owner's recorded count and net amount, shown as
    /// told; null when the owner noted nothing in that currency. Never added to a figure.
    /// </summary>
    private static AccountingSubledgerLateAcceptanceNoteV1? Note(AccountingSubledgerReadAnswerV1 answer, Guid? currency) =>
        currency is { } id && answer.LateAcceptances?.FirstOrDefault(note => note.CurrencyId == id) is { } late
            ? new AccountingSubledgerLateAcceptanceNoteV1(AccountingSubledgerNoteCodesV1.PartyLateAcceptance, late.ItemCount,
                Text(late.Amount))
            : null;

    private static AccountingSubledgerReconciliationLineV1 Unavailable(string kind, Guid? scopeId, Guid? currency,
        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> applying, string? trialBalanceText, string reason,
        string basis, AccountingSubledgerReadAnswerV1 answer) =>
        new(kind, scopeId, currency, [.. applying.Select(account => account.AccountId)],
            [.. applying.Select(account => account.AccountCode)], trialBalanceText, null, null,
            AccountingSubledgerReconciliationStatusesV1.Unavailable, reason, basis,
            answer.StockDetail is null ? null : answer.ReadAtUtc, answer.StockDetail, null);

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
                .Append(answer.ReadAtUtc?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? "-").Append('|')
                .Append(Detail(answer.StockDetail)).Append('|').Append(Late(answer.LateAcceptances));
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
                .Append(line.SubledgerReadAtUtc?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? "-").Append('|')
                .Append(Detail(line.StockDetail)).Append('|')
                .Append(line.LateAcceptance is { } note ? $"{note.Code}:{note.ItemCount.ToString(CultureInfo.InvariantCulture)}:{note.Amount}" : "-")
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

    /// <summary>The reconciliation's exact decimal text (the trial balance's), for an owner adapter's detail figures.</summary>
    public static string AmountText(decimal value) => Text(value);

    private static string Late(IReadOnlyList<AccountingSubledgerLateAcceptanceV1>? late) =>
        late is null || late.Count == 0
            ? "-"
            : "late{" + string.Join(',', late.OrderBy(note => note.CurrencyId).Select(note =>
                note.CurrencyId.ToString("D") + ":" + note.ItemCount.ToString(CultureInfo.InvariantCulture) + ":" + Text(note.Amount))) + "}";

    private static string Detail(AccountingStockValueDetailV1? detail)
    {
        if (detail is null)
        {
            return "-";
        }

        static string Valuation(AccountingStockValuationV1 valuation) =>
            valuation.CurrencyId.ToString("D") + ":" + valuation.Status + ":" + (valuation.ExactTotal ?? "-") + ":"
            + (valuation.UnavailableCode ?? "-") + ":" + Where(valuation.UnavailableLocationId, valuation.UnavailableProductId) + "["
            + string.Join(';', valuation.Parts.Select(part => part.Part + "=" + part.Status + "/" + (part.Amount ?? "-") + "/"
                + (part.UnavailableCode ?? "-") + "/" + Where(part.UnavailableLocationId, part.UnavailableProductId))) + "]";

        static string Where(Guid? location, Guid? product) =>
            (location?.ToString("D") ?? "-") + "@" + (product?.ToString("D") ?? "-");

        return "stock{" + Valuation(detail.Compared) + "|rounded:" + (detail.RoundedTotal ?? "-") + "|scale:"
               + (detail.Scale?.ToString(CultureInfo.InvariantCulture) ?? "-") + "|parallel:"
               + string.Join(',', detail.ParallelValuations.Select(Valuation)) + "}";
    }

    private static AccountingApiResult<AccountingSubledgerReconciliationReportV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
}

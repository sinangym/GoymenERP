using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// YOL-D151 with the proje three rules
/// (23 Aralık, 13.55 TSİ): (1) a person chooses a PURPOSE, never an account: "üretim girdisi" or "aynen satış", the two
/// purchase purposes of FNS-D149; the account comes from the active posting account mapping (Inventory key + line
/// purpose), the müşavir-approved table stays the one source; (2) the choice is made once per Mikro stock code (KIM-D100,
/// YOL-D92 level) and applies to every ERP card under the code; (3) a stock control account whose trial balance is not
/// matched by the codes mapped to it (151/152/157 or any account no purpose maps to) stops the approval. The difference
/// stops from 0,01 TL on (|difference| ≥ 0,01). The total comparison (S84) stays as it is.
/// </summary>
public static class AccountingOpeningStockPurposesV1
{
    public const string ProductionInput = AccountingPurchaseLinePurposesV1.ProductionInput;
    public const string Resale = AccountingPurchaseLinePurposesV1.Resale;

    /// <summary>
    /// FNS-D271: FNS-D149 extended to 152 (finished goods). Its account is the active mapping's Inventory
    /// key with line purpose <c>finished-goods</c> (the mapping's selector already accepts any explicit line purpose); the
    /// opening value is the same per-Mikro-code split (quantity × cost). It is NOT a purchase line purpose.
    /// </summary>
    public const string FinishedGoods = "finished-goods";

    /// <summary>
    /// FNS-D271: the one gate of the finished-goods purpose. DISABLED: it opens only with the accountant's written mapping
    /// and reconciliation (a code change, reviewed; the purpose tables' CHECK then needs a forward migration). While false it
    /// can be neither chosen nor counted, and it never maps to an account.
    /// </summary>
    public static bool FinishedGoodsEnabled => false;

    /// <summary>Every defined purpose, enabled or not (the list is not a fixed pair).</summary>
    public static IReadOnlyList<string> Defined { get; } = [ProductionInput, Resale, FinishedGoods];

    /// <summary>The purposes a person may choose and the gate counts now.</summary>
    public static IReadOnlyList<string> All => [.. Defined.Where(IsEnabled)];

    public static bool IsKnown(string? purpose) => purpose is not null && IsEnabled(purpose);

    private static bool IsEnabled(string purpose) =>
        purpose is ProductionInput or Resale || (purpose == FinishedGoods && FinishedGoodsEnabled);

    /// <summary>Longest Mikro stock code kept (the opening batch line's own column).</summary>
    public const int MaximumMikroCodeLength = 64;

    /// <summary>
    /// The one threshold of the per-account comparison, kept in one place: a difference whose absolute value reaches it
    /// stops. It is the TL minor unit of the decision ("0,01 TL farkta dursun"), not a tolerance chosen here.
    /// </summary>
    public const decimal StoppingDifference = 0.01m;
}

/// <summary>A Mikro stock code's chosen purpose (company scoped, versioned).</summary>
public sealed record AccountingOpeningStockPurposeRecordV1(string MikroCode, string Purpose, long Version,
    Guid ChosenByUserId, DateTimeOffset ChosenAtUtc);

/// <summary>One choice or change of a code's purpose.</summary>
public sealed record AccountingOpeningStockPurposeChangeRecordV1(Guid Id, string MikroCode, string Purpose,
    string? PreviousPurpose, long Version, Guid ChosenByUserId, DateTimeOffset ChosenAtUtc);

/// <summary>One requested choice: the code, the purpose and the version the caller saw (0 = no purpose yet).</summary>
public sealed record AccountingOpeningStockPurposeChoiceV1(string MikroCode, string Purpose, long ExpectedVersion);

public interface IAccountingOpeningStockPurposeStoreV1
{
    Task<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>> ListAsync(Guid companyId, CancellationToken cancellationToken = default);

    /// <summary>Every recorded choice and change of the company, oldest first.</summary>
    Task<IReadOnlyList<AccountingOpeningStockPurposeChangeRecordV1>> ListHistoryAsync(Guid companyId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores every choice at once (one transaction, one save: rows, history, ADR-011 attempt, one audit event per code) or
    /// none: a version the caller did not see is <see cref="AccountingVersionConflictException"/>, the same purpose again is
    /// <see cref="AccountingOpeningStockPurposeCodesV1.Unchanged"/>.
    /// </summary>
    Task<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>> SetAsync(IReadOnlyList<AccountingOpeningStockPurposeChoiceV1> choices,
        Guid actor, DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public static class AccountingOpeningStockPurposeCommandNamesV1
{
    public const string Set = "accounting.opening-stock-purpose.set.v1";
}

public static class AccountingOpeningStockPurposeCodesV1
{
    /// <summary>A code is asked for the purpose it already has (a no-op would only make the opening drafts stale).</summary>
    public const string Unchanged = "accounting_opening_stock_purpose_unchanged";

    public static IReadOnlyList<string> SetConflict { get; } =
    [
        AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict, AccountingStoreCodes.ConcurrentChange,
        Unchanged,
    ];
}

public sealed class AccountingOpeningStockPurposeRefusalException(string code, string? field = null)
    : Exception($"The opening stock purpose command was refused: {code}.")
{
    public string Code { get; } = code;
    public string? Field { get; } = field;
}

public static class AccountingOpeningStockByMikroCodeStatusesV1
{
    public const string Found = "Found";
    public const string Unavailable = "Unavailable";
}

/// <summary>
/// One Mikro stock code's opening on-hand value in TL as Inventory tells it (exact), with its kilograms, the number of
/// positions kept in another unit and the positions that hold a quantity at no value.
/// </summary>
public sealed record AccountingOpeningStockCodeValueV1(string MikroCode, decimal Amount, decimal? QuantityKg = null,
    int OtherUnitPositions = 0, IReadOnlyList<AccountingOpeningStockUnvaluedV1>? Unvalued = null);

/// <summary>A position that holds a quantity at a value of zero: it stops the opening, named.</summary>
public sealed record AccountingOpeningStockUnvaluedV1(Guid LocationId, Guid ProductId, decimal Quantity, bool IsKilogram);

/// <summary>The same position on the screen; the quantity is exact text, in kilograms or in the product's own unit.</summary>
public sealed record AccountingOpeningJournalUnvaluedStockV1(Guid LocationId, Guid ProductId, string Quantity, bool IsKilogram);

/// <summary>An own on-hand position Inventory could not place under a Mikro stock code.</summary>
public sealed record AccountingOpeningStockUnattributedV1(Guid LocationId, Guid ProductId);

public sealed record AccountingOpeningStockByMikroCodeAnswerV1(
    string Status,
    IReadOnlyList<AccountingOpeningStockCodeValueV1> Codes,
    IReadOnlyList<AccountingOpeningStockUnattributedV1> Unattributed,
    string? Reason,
    Guid? UnavailableLocationId,
    Guid? UnavailableProductId)
{
    public static AccountingOpeningStockByMikroCodeAnswerV1 Unavailable(string reason, Guid? location = null, Guid? product = null) =>
        new(AccountingOpeningStockByMikroCodeStatusesV1.Unavailable, [], [], reason, location, product);
}

/// <summary>Accounting's own port for the opening value per Mikro code; the host answers it through Inventory's contract.</summary>
public interface IAccountingOpeningStockByMikroCodeReadPortV1
{
    Task<AccountingOpeningStockByMikroCodeAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

public static class AccountingOpeningStockCodeStatusesV1
{
    /// <summary>The code has a purpose and the active mapping names exactly one account for it.</summary>
    public const string Assigned = "Assigned";

    /// <summary>No purpose was chosen for the code: it stops, named.</summary>
    public const string PurposeMissing = "PurposeMissing";

    /// <summary>The active mapping does not name exactly one account for the purpose (unmapped, ambiguous, unavailable).</summary>
    public const string AccountUnresolved = "AccountUnresolved";
}

public static class AccountingOpeningStockAccountStatusesV1
{
    public const string Equal = "Equal";
    public const string Difference = "Difference";

    /// <summary>The per-account comparison could not be made (the code split is unavailable): only the total was compared.</summary>
    public const string NotCompared = "NotCompared";

    /// <summary>An active stock control account with NO trial-balance row at all (not even a zero): it stops.</summary>
    public const string NotInTrialBalance = "NotInTrialBalance";

    /// <summary>
    /// An account under a stock-class root with a balance that is not an active stock control account (kural): it stops,
    /// named. Taking it into the list (two people) or clearing its balance is the people's decision.
    /// </summary>
    public const string Unlisted = "Unlisted";

    /// <summary>A stock control row taken out of the list (approved passive) without balance or purpose: shown, stops nothing.</summary>
    public const string Removed = "Removed";

    /// <summary>A removed stock control row whose account still has a balance or a purpose mapped to it: it stops.</summary>
    public const string RemovedInUse = "RemovedInUse";
}

/// <summary>
/// One Mikro stock code in the opening split: its value (exact text), the chosen purpose, the account the active mapping
/// names for it and the code's status (<see cref="AccountingOpeningStockCodeStatusesV1"/>).
/// </summary>
public sealed record AccountingOpeningJournalStockCodeV1(string MikroCode, string Amount, string? Purpose, Guid? AccountId,
    string? AccountCode, string Status, string? Reason, string? QuantityKg, int OtherUnitPositions,
    IReadOnlyList<AccountingOpeningJournalUnvaluedStockV1> Unvalued);

/// <summary>What the purpose of a code resolves to: the account (id and code) or why it does not resolve.</summary>
public sealed record AccountingOpeningStockAccountResolutionV1(Guid? AccountId, string? AccountCode, string? Reason);

/// <summary>A stock control row taken out of the list: who asked, who approved and when (the screen shows them).</summary>
public sealed record AccountingOpeningStockRemovedAccountV1(Guid AccountId, string AccountCode, Guid? RemovedByUserId,
    Guid? RemovalApprovedByUserId, DateTimeOffset? RemovedAtUtc);

/// <summary>The pure per-account comparison (no storage, clock or company): every figure comes from its owner.</summary>
public static class AccountingOpeningStockGroupComparisonV1
{
    public sealed record Result(
        IReadOnlyList<AccountingOpeningJournalStockAccountV1> Accounts,
        IReadOnlyList<AccountingOpeningJournalStockCodeV1> Codes,
        bool PurposeMissing,
        bool AccountUnresolved,
        bool Difference,
        bool NotInTrialBalance = false,
        bool RemovedInUse = false,
        bool Unlisted = false,
        bool Unvalued = false);

    /// <param name="stockAccounts">Every ACTIVE stock control account (id, code).</param>
    /// <param name="ledger">Every account's trial balance (through the date + draft, draft currency), exact; an account
    /// absent here has no trial-balance row at all.</param>
    /// <param name="codes">Inventory's value per Mikro code.</param>
    /// <param name="purposes">The chosen purpose per Mikro code (ordinal).</param>
    /// <param name="resolve">Purpose → account (resolved once per purpose by the caller from the active mapping).</param>
    /// <param name="removed">Stock control rows taken out of the list (approved passive, no active row of the account).</param>
    /// <param name="stockClass">Accounts under a stock-class root (id, code), from the root table.</param>
    public static Result Compare(
        IReadOnlyList<(Guid AccountId, string AccountCode)> stockAccounts,
        IReadOnlyDictionary<Guid, decimal> ledger,
        IReadOnlyList<AccountingOpeningStockCodeValueV1> codes,
        IReadOnlyDictionary<string, string> purposes,
        IReadOnlyDictionary<string, AccountingOpeningStockAccountResolutionV1> resolve,
        IReadOnlyList<AccountingOpeningStockRemovedAccountV1>? removed = null,
        IReadOnlyList<(Guid AccountId, string AccountCode)>? stockClass = null)
    {
        ArgumentNullException.ThrowIfNull(stockAccounts);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(codes);
        ArgumentNullException.ThrowIfNull(purposes);
        ArgumentNullException.ThrowIfNull(resolve);
        removed ??= [];
        stockClass ??= [];
        var expected = new Dictionary<Guid, decimal>();
        var quantities = new Dictionary<Guid, (decimal? Kilograms, int Others)>();
        var codeOf = new Dictionary<Guid, string>();
        var codeRows = new List<AccountingOpeningJournalStockCodeV1>();
        foreach (var code in codes.OrderBy(code => code.MikroCode, StringComparer.Ordinal))
        {
            var amount = AccountingSubledgerReconciliationServiceV1.AmountText(code.Amount);
            if (!purposes.TryGetValue(code.MikroCode, out var purpose) || !AccountingOpeningStockPurposesV1.IsKnown(purpose))
            {
                codeRows.Add(new(code.MikroCode, amount, null, null, null, AccountingOpeningStockCodeStatusesV1.PurposeMissing, null,
                    Kilograms(code.QuantityKg), code.OtherUnitPositions, UnvaluedRows(code)));
                continue;
            }

            if (!resolve.TryGetValue(purpose, out var account) || account.AccountId is not { } accountId || account.AccountId == Guid.Empty
                || account.AccountCode is null)
            {
                codeRows.Add(new(code.MikroCode, amount, purpose, null, null, AccountingOpeningStockCodeStatusesV1.AccountUnresolved,
                    resolve.TryGetValue(purpose, out var failed) ? failed.Reason : null, Kilograms(code.QuantityKg),
                    code.OtherUnitPositions, UnvaluedRows(code)));
                continue;
            }

            expected[accountId] = expected.GetValueOrDefault(accountId) + code.Amount;
            // A code whose kilograms are not told leaves the account's quantity untold too, never a smaller sum.
            quantities[accountId] = quantities.TryGetValue(accountId, out var held)
                ? (held.Kilograms + code.QuantityKg, held.Others + code.OtherUnitPositions)
                : (code.QuantityKg, code.OtherUnitPositions);
            codeOf[accountId] = account.AccountCode;
            codeRows.Add(new(code.MikroCode, amount, purpose, accountId, account.AccountCode,
                AccountingOpeningStockCodeStatusesV1.Assigned, null, Kilograms(code.QuantityKg), code.OtherUnitPositions, UnvaluedRows(code)));
        }

        var purposeMissing = codeRows.Any(row => row.Status == AccountingOpeningStockCodeStatusesV1.PurposeMissing);
        var unresolved = codeRows.Any(row => row.Status == AccountingOpeningStockCodeStatusesV1.AccountUnresolved);
        var accounts = new List<AccountingOpeningJournalStockAccountV1>();
        bool difference = false, notInTrialBalance = false, removedInUse = false, unlisted = false;
        var active = stockAccounts.GroupBy(row => row.AccountId).Select(group => group.First()).ToList();
        var activeIds = active.Select(row => row.AccountId).ToHashSet();
        var removedRows = removed.Where(row => !activeIds.Contains(row.AccountId))
            .GroupBy(row => row.AccountId).Select(group => group.OrderByDescending(row => row.RemovedAtUtc).First()).ToList();
        var removedIds = removedRows.Select(row => row.AccountId).ToHashSet();
        // Every active stock control account, and every account a purpose names that is neither active nor removed: its
        // balance is not a stock control balance, so it is compared and stops — never silently left out.
        var compared = active.Select(row => (row.AccountId, row.AccountCode, Listed: true)).ToList();
        compared.AddRange(expected.Keys.Where(id => !activeIds.Contains(id) && !removedIds.Contains(id)).Order()
            .Select(id => (id, codeOf[id], Listed: false)));
        foreach (var row in compared)
        {
            var inLedger = ledger.TryGetValue(row.AccountId, out var balance);
            var value = expected.GetValueOrDefault(row.AccountId);
            var gap = balance - value;
            var stops = Math.Abs(gap) >= AccountingOpeningStockPurposesV1.StoppingDifference || !row.Listed;
            var status = row.Listed && !inLedger ? AccountingOpeningStockAccountStatusesV1.NotInTrialBalance
                : stops ? AccountingOpeningStockAccountStatusesV1.Difference : AccountingOpeningStockAccountStatusesV1.Equal;
            difference |= stops;
            notInTrialBalance |= status == AccountingOpeningStockAccountStatusesV1.NotInTrialBalance;
            accounts.Add(new AccountingOpeningJournalStockAccountV1(row.AccountId, row.AccountCode,
                AccountingSubledgerReconciliationServiceV1.AmountText(balance),
                AccountingSubledgerReconciliationServiceV1.AmountText(value),
                AccountingSubledgerReconciliationServiceV1.AmountText(gap), status,
                QuantityKg: KilogramsOf(row.AccountId), OtherUnitPositions: OthersOf(row.AccountId)));
        }

        foreach (var row in removedRows)
        {
            var balance = ledger.GetValueOrDefault(row.AccountId);
            var inUse = balance != 0m || expected.ContainsKey(row.AccountId);
            removedInUse |= inUse;
            var value = expected.GetValueOrDefault(row.AccountId);
            accounts.Add(new AccountingOpeningJournalStockAccountV1(row.AccountId, row.AccountCode,
                AccountingSubledgerReconciliationServiceV1.AmountText(balance),
                AccountingSubledgerReconciliationServiceV1.AmountText(value),
                AccountingSubledgerReconciliationServiceV1.AmountText(balance - value),
                inUse ? AccountingOpeningStockAccountStatusesV1.RemovedInUse : AccountingOpeningStockAccountStatusesV1.Removed,
                row.RemovedByUserId, row.RemovalApprovedByUserId, row.RemovedAtUtc, KilogramsOf(row.AccountId), OthersOf(row.AccountId)));
        }

        var shown = accounts.Select(row => row.AccountId).ToHashSet();
        foreach (var row in stockClass.GroupBy(row => row.AccountId).Select(group => group.First())
                     .Where(row => !shown.Contains(row.AccountId)))
        {
            var balance = ledger.GetValueOrDefault(row.AccountId);
            if (balance == 0m)
            {
                continue;
            }

            unlisted = true;
            accounts.Add(new AccountingOpeningJournalStockAccountV1(row.AccountId, row.AccountCode,
                AccountingSubledgerReconciliationServiceV1.AmountText(balance), null, null,
                AccountingOpeningStockAccountStatusesV1.Unlisted));
        }

        return new Result([.. accounts.OrderBy(row => row.AccountCode, StringComparer.Ordinal).ThenBy(row => row.AccountId)],
            codeRows, purposeMissing, unresolved, difference, notInTrialBalance, removedInUse, unlisted,
            codeRows.Any(row => row.Unvalued.Count > 0));

        string? KilogramsOf(Guid accountId) => quantities.TryGetValue(accountId, out var held) ? Kilograms(held.Kilograms) : null;
        int? OthersOf(Guid accountId) => quantities.TryGetValue(accountId, out var held) ? held.Others : null;
    }

    private static string? Kilograms(decimal? quantity) =>
        quantity is { } known ? AccountingSubledgerReconciliationServiceV1.AmountText(known) : null;

    private static IReadOnlyList<AccountingOpeningJournalUnvaluedStockV1> UnvaluedRows(AccountingOpeningStockCodeValueV1 code) =>
        [.. (code.Unvalued ?? []).Select(position => new AccountingOpeningJournalUnvaluedStockV1(position.LocationId,
            position.ProductId, AccountingSubledgerReconciliationServiceV1.AmountText(position.Quantity), position.IsKilogram))];
}

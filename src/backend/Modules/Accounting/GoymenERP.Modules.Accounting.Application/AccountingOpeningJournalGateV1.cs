using System.Globalization;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// Q-19 Şekil B: the opening journal's approval gate and its difference report. For one stored draft
/// it tells, in this order, every reason the approval stops (nothing recorded; <see cref="AccountingOpeningJournalCodesV1.Refusals"/>):
/// <list type="number">
/// <item>the purpose and the source kind belong together (<see cref="AccountingOpeningJournalCodesV1.PurposeMismatch"/>);</item>
/// <item>the ACTIVE approved package still has the draft's <c>accounting.opening-balance</c> row in the draft currency, else
/// the flow is closed (<see cref="AccountingOpeningJournalCodesV1.MappingMissing"/>), and that row's posting rule version is
/// the draft's (<see cref="AccountingOpeningJournalCodesV1.RuleVersionMismatch"/>);</item>
/// <item>the company has an APPROVED opening cutoff date (<see cref="AccountingOpeningJournalCodesV1.CutoffMissing"/>) and the
/// draft's accounting date is that date (<see cref="AccountingOpeningJournalCodesV1.CutoffMismatch"/>);</item>
/// <item>no opening journal exists yet in that currency (<see cref="AccountingOpeningJournalCodesV1.AlreadyPosted"/>; the
/// database holds it too, <c>UX_Journals_Opening</c>);</item>
/// <item>Inventory holds no stock movement other than the opening count (unknown is a refusal too, answered 503 by the
/// approval);</item>
/// <item>every control-account scope of the draft currency is Equal under the M1 comparison
/// (<see cref="AccountingSubledgerReconciliationServiceV1.Compare"/>): the trial balance through the draft's accounting date
/// PLUS the draft lines ↔ the sub-ledger owner's figure on that date. Tolerance 0: 0,01 TL stops; an unreadable owner stops;</item>
/// <item>no sub-ledger kind/scope holds a non-zero balance in the draft currency without a control account
/// (<see cref="AccountingOpeningJournalCodesV1.ControlAccountMissing"/>; bank and cash accounts are listed by their owner,
/// an owner that cannot list or read them stops);</item>
/// <item>stock is ONE total (S84, YOL-D92, KIM-D100): Inventory's value ↔ the sum of every mapped stock control account,
/// tolerance 0;</item>
/// <item>YOL-D151: and PER stock control account: Inventory's value per Mikro stock code, each code under the account the
/// active posting account mapping names for its chosen purpose (FNS-D149: Inventory key + line purpose), ↔ that account's
/// trial balance; |difference| ≥ 0,01 TL stops, a code without a purpose or without exactly one account stops (named),
/// stock no opening line places under a code stops (named), and an unreadable split stops (503 like an owner read).</item>
/// <item>the opening is ONE TL journal, so every currency binds it: a line with a foreign amount is compared in that
/// currency; per currency, rate and side the foreign lines equal Finance's open items in both amounts; an open item without
/// its own rate, or a foreign bank/cash balance (its rate is the accountant's open answer), makes the opening wait.</item>
/// </list>
/// No account, counter account, scope or rate is in code.
/// </summary>
public sealed class AccountingOpeningJournalGateV1(
    IAccountingOpeningJournalSourceCatalogV1 catalog,
    IApprovedNormalJournalSourceKindCatalogV1 kinds,
    IAccountingOpeningJournalLedgerReadV1 openings,
    IAccountingSubledgerControlAccountStoreV1 controlAccounts,
    IAccountingTrialBalanceReadStore trialBalance,
    IAccountingSubledgerBalanceReadPortV1 subledgers,
    TimeProvider timeProvider,
    IAccountingOpeningStockMovementReadPortV1? stockMovements = null,
    IAccountingSubledgerScopeListPortV1? scopes = null,
    IAccountingOpeningStockByMikroCodeReadPortV1? stockByCode = null,
    IAccountingOpeningStockPurposeStoreV1? purposes = null,
    IAccountingPostingAccountMappingResolverV1? mapping = null,
    IAccountingAccountRootStoreV1? roots = null,
    IActiveAccountPlanReaderV1? plans = null,
    IAccountingOpeningCutoffReadV1? cutoff = null,
    IAccountingOpeningForeignItemsReadPortV1? foreignItems = null,
    IAccountingOpeningPendingLinesReadPortV1? pendingLines = null) : IAccountingOpeningJournalGateV1
{
    public async Task<AccountingOpeningJournalCheckV1> CheckAsync(Guid companyId, NormalJournalDraftRecordV1 draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || draft.CompanyId != companyId)
        {
            throw new ArgumentException("The draft belongs to the server-resolved company.", nameof(draft));
        }

        var currency = draft.Request.CurrencyId;
        var sourceId = draft.Request.Source.SourceId;
        var accountingDate = draft.Request.Dates.AccountingDate;
        var refusals = new List<string>();
        var kind = await kinds.ResolveKindAsync(companyId, sourceId, cancellationToken);
        if (!AccountingOpeningJournalV1.IsOpeningPurpose(draft.Request.Source.PostingPurpose)
            || kind is not null && kind != AccountingOpeningJournalV1.SourceKind)
        {
            // A non-opening draft or a source of another kind is not judged further: it is not an opening.
            return Check(draft, [AccountingOpeningJournalCodesV1.PurposeMismatch], null,
                AccountingOpeningStockMovementAnswerV1.Unavailable(), [], [], [], [], [], [], []);
        }

        if (currency != SettingsCurrencyIdentitiesV1.TurkishLira)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.TlEquivalentMissing);
        }

        var bindings = (await catalog.ListOpeningBindingsAsync(companyId, cancellationToken))
            .Where(binding => binding.CompanyId == companyId && binding.SourceId == sourceId
                && AccountingOpeningJournalCurrencyPolicyV1.JournalCurrencyOf(binding) == currency
                && AccountingOpeningJournalV1.IsOpeningPurpose(binding.Rule.PostingPurpose))
            .ToArray();
        if (bindings.Length == 0)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.MappingMissing);
        }
        else if (!bindings.Any(binding =>
                     string.Equals(binding.Rule.Version, draft.Request.PostingRuleVersion, StringComparison.Ordinal)))
        {
            refusals.Add(AccountingOpeningJournalCodesV1.RuleVersionMismatch);
        }

        // Q-19 küçük paket (a) / K-114: the journal is dated by the APPROVED opening cutoff date only, and the company's own
        // definition is the single source of that date. It is read through the same scoped context, so inside the approval's
        // serializable transaction the row stays locked until it ends: a change of the approved date and this approval
        // cannot both commit. Without an approved date Finance would also accept a back-dated record after the last read.
        if (await CutoffRefusalAsync(companyId, accountingDate, cancellationToken) is { } closed)
        {
            refusals.Add(closed);
        }

        var posted = (await openings.ListPostedAsync(cancellationToken))
            .Where(row => row.CurrencyId == currency).OrderBy(row => row.JournalId).FirstOrDefault();
        if (posted is not null)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.AlreadyPosted);
        }

        var stock = await ReadStockAsync(companyId, cancellationToken);
        if (stock.Status == AccountingOpeningStockMovementStatusesV1.Exists)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockMovementExists);
        }
        else if (stock.Status != AccountingOpeningStockMovementStatusesV1.None)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockMovementUnavailable);
        }

        var unfinished = await PendingLinesAsync(companyId, refusals, cancellationToken);
        var rows = await controlAccounts.ListAsync(cancellationToken);
        var active = rows.Where(row => row.CompanyId == companyId && row.IsActive && row.ApprovedByUserId is not null)
            .OrderBy(row => row.Id).ToArray();
        var lines = new List<AccountingSubledgerReconciliationLineV1>();
        var gaps = new List<AccountingOpeningJournalGapV1>();
        var notCompared = new List<AccountingOpeningJournalGapV1>();
        IReadOnlyList<AccountingOpeningJournalStockAccountV1> stockAccounts = [];
        IReadOnlyList<AccountingOpeningJournalStockCodeV1> stockCodes = [];
        IReadOnlyList<AccountingOpeningStockUnattributedV1> unattributed = [];
        IReadOnlyList<Guid> choosers = [];
        IReadOnlyList<AccountingOpeningForeignItemCheckV1>? foreign = null;
        AccountingOpeningPartySideWarningV1? partySides = null;
        if (active.Length == 0)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.ControlAccountsMissing);
        }
        else
        {
            // Trial balance through the accounting date + this draft (not yet posted) ↔ the owner's figure on that date.
            var ledger = (await trialBalance.ReadInLineCurrencyAsync(DateOnly.MinValue, accountingDate, cancellationToken)).ToList();
            ledger.AddRange(AccountingOpeningForeignLinesV1.InLineCurrency(draft));
            foreach (var group in active.GroupBy(row => (row.SubledgerKind, row.ScopeId))
                         .OrderBy(group => KindOrder(group.Key.SubledgerKind)).ThenBy(group => group.Key.ScopeId))
            {
                var answer = await ReadSubledgerAsync(companyId, group.Key.SubledgerKind, group.Key.ScopeId, accountingDate,
                    cancellationToken);
                foreach (var line in AccountingSubledgerReconciliationServiceV1.Compare(group.Key.SubledgerKind,
                             group.Key.ScopeId, [.. group], ledger, answer))
                {
                    if (AccountingOpeningJournalCurrencyPolicyV1.Binds(line.CurrencyId, currency))
                    {
                        lines.Add(line);
                    }
                    else
                    {
                        // The draft itself is refused; another currency's figure is only shown.
                        notCompared.Add(new AccountingOpeningJournalGapV1(line.SubledgerKind, line.ScopeId, null, line.CurrencyId,
                            line.Subledger, AccountingOpeningJournalGapStatusesV1.NotCompared, null, null, null));
                    }
                }
            }

            (stockAccounts, stockCodes, unattributed, choosers) = await StockGroupsAsync(companyId, draft,
                [.. rows.Where(row => row.CompanyId == companyId)], active, ledger, currency, accountingDate,
                lines.Any(line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock
                    && line.Status == AccountingSubledgerReconciliationStatusesV1.Unavailable), refusals, cancellationToken);
            await UnmappedScopesAsync(companyId, active, accountingDate, currency, gaps, notCompared, cancellationToken);
            (foreign, partySides) = await ForeignItemsAsync(companyId, draft, active, accountingDate, lines, gaps, refusals, cancellationToken);
            if (lines.Any(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Unavailable)
                || gaps.Any(gap => gap.Status == AccountingOpeningJournalGapStatusesV1.Unavailable))
            {
                refusals.Add(AccountingOpeningJournalCodesV1.SubledgerUnavailable);
            }

            if (gaps.Any(gap => gap.Status == AccountingOpeningJournalGapStatusesV1.ControlAccountMissing))
            {
                refusals.Add(AccountingOpeningJournalCodesV1.ControlAccountMissing);
            }

            if (lines.Any(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Difference))
            {
                refusals.Add(AccountingOpeningJournalCodesV1.SubledgerDifference);
            }
        }

        var ordered = AccountingOpeningJournalCodesV1.Refusals.Where(refusals.Contains).ToArray();
        return Check(draft, ordered, posted?.JournalId, stock, lines, gaps, stockAccounts, notCompared, stockCodes, unattributed,
            choosers) with { ForeignItems = foreign, PartySides = partySides, PendingBatchLines = unfinished };
    }

    /// <summary>S7: no opening is approved over a half applied batch, whatever the comparison says.</summary>
    private async Task<IReadOnlyList<AccountingOpeningPendingLineV1>?> PendingLinesAsync(Guid companyId, List<string> refusals,
        CancellationToken cancellationToken)
    {
        AccountingOpeningPendingLinesAnswerV1 answer;
        try
        {
            answer = (pendingLines is null ? null : await pendingLines.ReadAsync(companyId, cancellationToken))
                ?? AccountingOpeningPendingLinesAnswerV1.Unavailable();
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            and not AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange })
        {
            answer = AccountingOpeningPendingLinesAnswerV1.Unavailable();
        }

        if (answer.Status != AccountingOpeningPendingLinesStatusV1.Read)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.BatchLinesUnavailable);
            return null;
        }

        if (answer.Lines.Count == 0)
        {
            return null;
        }

        refusals.Add(AccountingOpeningJournalCodesV1.BatchLinesPending);
        return answer.Lines;
    }

    /// <summary>
    /// The foreign side of the one TL opening. Finance is always asked: a party balance is the net of every party, so 1,000 USD receivable and
    /// 1,000 USD payable read as 0 and say nothing about the items behind it, nor does a draft without a foreign line. An empty answer means
    /// there is none; no answer is never "none". Finance states each open item with its own rate and TL; nothing is converted here.
    /// </summary>
    private async Task<(IReadOnlyList<AccountingOpeningForeignItemCheckV1>?, AccountingOpeningPartySideWarningV1?)> ForeignItemsAsync(Guid companyId,
        NormalJournalDraftRecordV1 draft, IReadOnlyList<AccountingSubledgerControlAccountRecordV1> active, DateOnly accountingDate,
        IReadOnlyList<AccountingSubledgerReconciliationLineV1> lines, IReadOnlyList<AccountingOpeningJournalGapV1> gaps, List<string> refusals,
        CancellationToken cancellationToken)
    {
        if (draft.Request.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)
        {
            return (null, null);
        }

        static bool Foreign(Guid? currency) => currency is { } known && known != SettingsCurrencyIdentitiesV1.TurkishLira;
        var treasury = active.Where(row => AccountingSubledgerKindsV1.RequiresScope(row.SubledgerKind)).Select(row => row.AccountId).ToHashSet();
        if (lines.Any(line => AccountingSubledgerKindsV1.RequiresScope(line.SubledgerKind) && Foreign(line.CurrencyId)
                && (NotZero(line.Subledger) || NotZero(line.TrialBalance)))
            || gaps.Any(gap => AccountingSubledgerKindsV1.RequiresScope(gap.SubledgerKind) && Foreign(gap.CurrencyId))
            || draft.Foreign is not null && draft.Request.Lines.Where((line, index) => draft.Foreign[index] is not null
                && treasury.Contains(line.Account!.Value.AccountId)).Any())
        {
            refusals.Add(AccountingOpeningJournalCodesV1.ForeignCashRatePending);
        }

        AccountingOpeningForeignItemsAnswerV1 answer;
        try
        {
            answer = (foreignItems is null ? null : await foreignItems.ReadAsync(companyId, accountingDate, cancellationToken))
                ?? AccountingOpeningForeignItemsAnswerV1.Unavailable();
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            and not AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange })
        {
            answer = AccountingOpeningForeignItemsAnswerV1.Unavailable();
        }

        if (answer.Status != AccountingOpeningForeignItemsStatusV1.Read || answer.ItemsWithoutRate < 0 || answer.InstrumentsWithoutRule < 0
            || answer.Items.Any(item => !Foreign(item.CurrencyId) || item.Rate <= 0m || item.Amount <= 0m || item.LocalAmount <= 0m
                || item.Count < 1 || !new AccountingForeignAmountV1(item.CurrencyId, item.Amount, item.Rate, accountingDate,
                    AccountingOpeningForeignLinesV1.RateType, Contracts.AccountingFinanceRateV1.SourceDocument).Gives(item.LocalAmount, item.Count)))
        {
            refusals.Add(AccountingOpeningJournalCodesV1.ForeignItemsUnavailable);
            return (null, null);
        }

        if (answer.ItemsWithoutRate > 0)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.ForeignRateMissing);
        }

        if (answer.InstrumentsWithoutRule > 0)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.ForeignInstrumentPending);
        }

        var compared = AccountingOpeningForeignItemComparisonV1.Compare(draft, answer.Items);
        if (compared.Any(row => !row.Equal))
        {
            refusals.Add(AccountingOpeningJournalCodesV1.ForeignItemsDifference);
        }

        var parties = active.Where(row => row.SubledgerKind == AccountingSubledgerKindsV1.Party).Select(row => row.AccountId).ToHashSet();
        return (compared.Count == 0 ? null : compared, AccountingOpeningPartySideWarningV1.Of(answer.PartySides, draft, parties));
    }

    private static bool NotZero(string? amount) =>
        decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value != 0m;

    /// <summary>
    /// YOL-D151: the per-account stock comparison. Each stock control account's trial balance (through the accounting date +
    /// draft, draft currency) ↔ the sum of the Mikro codes whose chosen purpose the active mapping sends to it. Nothing is
    /// guessed: no purpose, no account, an unplaced position or an unreadable split each stops with its own code. kural:
    /// every trial-balance account is classified under the approved root table (longest root, separator boundary); a
    /// stock-class account with a balance outside the active list stops, named; a removed row with a balance or a purpose
    /// stops; an active row with no trial-balance row stops. proje kuralı rules: everyone who chose or changed a purpose is
    /// returned (none of them approves) and a change after the draft was prepared makes it stale.
    /// </summary>
    private async Task<(IReadOnlyList<AccountingOpeningJournalStockAccountV1>, IReadOnlyList<AccountingOpeningJournalStockCodeV1>,
        IReadOnlyList<AccountingOpeningStockUnattributedV1>, IReadOnlyList<Guid>)> StockGroupsAsync(Guid companyId,
        NormalJournalDraftRecordV1 draft, IReadOnlyList<AccountingSubledgerControlAccountRecordV1> rows,
        IReadOnlyList<AccountingSubledgerControlAccountRecordV1> active, IReadOnlyList<TrialBalanceReadRowV1> ledger, Guid currency,
        DateOnly accountingDate, bool stockTotalUnavailable, List<string> refusals, CancellationToken cancellationToken)
    {
        var balances = ledger.Where(entry => entry.CurrencyId == currency).GroupBy(entry => entry.AccountId)
            .ToDictionary(group => group.Key, group => group.Sum(entry => entry.Debit - entry.Credit));
        var stockAccounts = active.Where(row => row.SubledgerKind == AccountingSubledgerKindsV1.Stock)
            .GroupBy(row => row.AccountId).Select(account => (account.Key, account.First().AccountCode)).ToArray();
        var activeIds = active.Select(row => row.AccountId).ToHashSet();
        var removed = rows.Where(row => row.SubledgerKind == AccountingSubledgerKindsV1.Stock && !row.IsActive
                && row.ApprovedByUserId is not null && !activeIds.Contains(row.AccountId))
            .Select(row => new AccountingOpeningStockRemovedAccountV1(row.AccountId, row.AccountCode, row.ApprovedRequestedByUserId,
                row.ApprovedByUserId, row.ApprovedAtUtc))
            .ToArray();
        var plan = await ReadPlanAsync(companyId, cancellationToken);
        var stockClass = await StockClassAsync(companyId, balances, plan, refusals, cancellationToken);

        IReadOnlyList<AccountingOpeningStockPurposeRecordV1> chosen;
        IReadOnlyList<AccountingOpeningStockPurposeChangeRecordV1> history;
        try
        {
            chosen = purposes is null ? [] : await purposes.ListAsync(companyId, cancellationToken);
            history = purposes is null ? [] : await purposes.ListHistoryAsync(companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            chosen = [];
            history = [];
            refusals.Add(AccountingOpeningJournalCodesV1.StockGroupUnavailable);
        }

        IReadOnlyList<Guid> choosers = [.. history.Select(row => row.ChosenByUserId).Distinct().Order()];
        if (history.Any(row => row.ChosenAtUtc > draft.PreparedAtUtc))
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockPurposesStale);
        }

        var split = purposes is null
            ? AccountingOpeningStockByMikroCodeAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected)
            : await ReadStockSplitAsync(companyId, cancellationToken);
        if (split.Status != AccountingOpeningStockByMikroCodeStatusesV1.Found
            || refusals.Contains(AccountingOpeningJournalCodesV1.StockGroupUnavailable))
        {
            // The split is valued with the total's own rule: when the compared stock total is itself unavailable (an
            // uncosted position, named in its 409), that refusal already stops the approval and names the cause; only a
            // split that fails on its own is the 503-class unavailability.
            if (!stockTotalUnavailable || refusals.Contains(AccountingOpeningJournalCodesV1.StockGroupUnavailable))
            {
                refusals.Add(AccountingOpeningJournalCodesV1.StockGroupUnavailable);
            }

            // The listed rows are not compared; the root, removed and trial-balance rules still name what they see.
            var partial = AccountingOpeningStockGroupComparisonV1.Compare(stockAccounts, balances, [],
                new Dictionary<string, string>(), new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(), removed,
                stockClass);
            Flag(refusals, partial with { Difference = false });
            return ([.. partial.Accounts.Select(row => row.Status is AccountingOpeningStockAccountStatusesV1.Equal
                        or AccountingOpeningStockAccountStatusesV1.Difference
                    ? row with { Expected = null, Difference = null, Status = AccountingOpeningStockAccountStatusesV1.NotCompared }
                    : row)],
                [], split.Unattributed, choosers);
        }

        if (split.Unattributed.Count > 0)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockUnattributed);
        }

        var purposeOf = chosen.Where(row => AccountingOpeningStockPurposesV1.IsKnown(row.Purpose))
            .GroupBy(row => row.MikroCode, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(row => row.Version).First().Purpose,
                StringComparer.Ordinal);
        var codeOf = active.GroupBy(row => row.AccountId).ToDictionary(group => group.Key, group => group.First().AccountCode);
        var resolved = new Dictionary<string, AccountingOpeningStockAccountResolutionV1>(StringComparer.Ordinal);
        foreach (var purpose in purposeOf.Values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            resolved[purpose] = await ResolvePurposeAsync(companyId, purpose, accountingDate, codeOf, plan, cancellationToken);
        }

        var result = AccountingOpeningStockGroupComparisonV1.Compare(stockAccounts, balances, split.Codes, purposeOf, resolved,
            removed, stockClass);
        Flag(refusals, result);
        return (result.Accounts, result.Codes, split.Unattributed, choosers);
    }

    private static void Flag(List<string> refusals, AccountingOpeningStockGroupComparisonV1.Result result)
    {
        if (result.PurposeMissing)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockPurposeMissing);
        }

        if (result.AccountUnresolved)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockPurposeAccountUnresolved);
        }

        if (result.Unvalued)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockValueMissing);
        }

        if (result.Difference)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockAccountDifference);
        }

        if (result.Unlisted)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockAccountUnlisted);
        }

        if (result.NotInTrialBalance)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockAccountNotInTrialBalance);
        }

        if (result.RemovedInUse)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.StockRemovedAccountInUse);
        }
    }

    private async Task<AccountPlanMirrorV1?> ReadPlanAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (plans is null)
        {
            return null;
        }

        try
        {
            var mirror = (await plans.ReadActiveAsync(cancellationToken))?.Package.Mirror;
            return mirror?.CompanyId == companyId ? mirror : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// kural: the accounts under a stock-class root (approved active roots only) that hold a balance in the draft currency.
    /// The separator is read from the active plan's codes. No approved root (or no stock-class root) stops with its own code;
    /// an unreadable plan, more than one separator or a balance account outside the plan stops as unclassifiable.
    /// </summary>
    private async Task<IReadOnlyList<(Guid AccountId, string AccountCode)>> StockClassAsync(Guid companyId,
        IReadOnlyDictionary<Guid, decimal> balances, AccountPlanMirrorV1? plan, List<string> refusals,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<AccountingAccountRootRecordV1> list;
        try
        {
            list = roots is null ? [] : await roots.ListAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.AccountRootsUnclassifiable);
            return [];
        }

        var approved = list.Where(row => row.CompanyId == companyId && row.IsActive && row.ApprovedByUserId is not null
            && AccountingAccountRootClassesV1.IsKnown(row.RootClass)).ToArray();
        if (!approved.Any(row => row.RootClass == AccountingAccountRootClassesV1.Stock))
        {
            refusals.Add(AccountingOpeningJournalCodesV1.AccountRootsMissing);
            return [];
        }

        var (found, separator) = plan is null ? (false, null) : AccountingAccountRootClassifierV1.Separator(plan.Rows.Select(row => row.Code));
        if (!found)
        {
            refusals.Add(AccountingOpeningJournalCodesV1.AccountRootsUnclassifiable);
            return [];
        }

        var stock = new List<(Guid, string)>();
        foreach (var (accountId, balance) in balances.Where(entry => entry.Value != 0m).OrderBy(entry => entry.Key))
        {
            var account = plan!.Lookup(new GoymenERP.Modules.Accounting.Domain.Journals.AccountRef(companyId, accountId));
            if (account is null)
            {
                refusals.Add(AccountingOpeningJournalCodesV1.AccountRootsUnclassifiable);
                continue;
            }

            if (AccountingAccountRootClassifierV1.Classify(account.Code, approved, separator)?.RootClass
                == AccountingAccountRootClassesV1.Stock)
            {
                stock.Add((accountId, account.Code));
            }
        }

        return stock;
    }

    private async Task<AccountingOpeningStockAccountResolutionV1> ResolvePurposeAsync(Guid companyId, string purpose,
        DateOnly accountingDate, IReadOnlyDictionary<Guid, string> codeOf, AccountPlanMirrorV1? plan,
        CancellationToken cancellationToken)
    {
        if (mapping is null)
        {
            return new(null, null, AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        AccountingPostingAccountMappingResolutionV1 answer;
        try
        {
            answer = await mapping.ResolveAsync(companyId, AccountingPostingAccountMappingPurposesV1.PurchaseInvoice,
                accountingDate, AccountingPostingAccountMappingKeysV1.Inventory, linePurpose: purpose,
                cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(null, null, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        return answer is { Kind: AccountingPostingAccountMappingResolutionKindV1.Mapped, AccountId: { } account }
            && account != Guid.Empty
            // An account that is not a stock control account is still compared and stops; its plan code is shown.
            ? new(account, codeOf.TryGetValue(account, out var code) ? code
                : plan?.Lookup(new GoymenERP.Modules.Accounting.Domain.Journals.AccountRef(companyId, account))?.Code ?? string.Empty,
                null)
            : new(null, null, answer.Kind == AccountingPostingAccountMappingResolutionKindV1.Unavailable
                ? answer.UnavailableReason
                : answer.Kind.ToString());
    }

    private async Task<AccountingOpeningStockByMikroCodeAnswerV1> ReadStockSplitAsync(Guid companyId,
        CancellationToken cancellationToken)
    {
        if (stockByCode is null)
        {
            return AccountingOpeningStockByMikroCodeAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        try
        {
            var answer = await stockByCode.ReadAsync(companyId, cancellationToken);
            return answer is { Status: AccountingOpeningStockByMikroCodeStatusesV1.Found } found
                && found.Codes.All(code => code is not null && !string.IsNullOrWhiteSpace(code.MikroCode))
                && found.Codes.Select(code => code.MikroCode).Distinct(StringComparer.Ordinal).Count() == found.Codes.Count
                ? found
                : answer ?? AccountingOpeningStockByMikroCodeAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return AccountingOpeningStockByMikroCodeAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }
    }

    /// <summary>
    /// Every kind/scope WITHOUT an approved, active control-account row: party and stock (one scope each) and every bank and
    /// cash account the owner lists. A balance there that is not zero in the draft currency would escape the comparison, so it
    /// stops; an owner that cannot list or read it stops too (never read as zero).
    /// </summary>
    private async Task UnmappedScopesAsync(Guid companyId, IReadOnlyList<AccountingSubledgerControlAccountRecordV1> active,
        DateOnly accountingDate, Guid currency, List<AccountingOpeningJournalGapV1> gaps,
        List<AccountingOpeningJournalGapV1> notCompared, CancellationToken cancellationToken)
    {
        foreach (var kind in AccountingSubledgerKindsV1.All)
        {
            var mapped = active.Where(row => row.SubledgerKind == kind).Select(row => row.ScopeId).ToHashSet();
            IReadOnlyList<(Guid? Id, string? Name)> candidates;
            if (AccountingSubledgerKindsV1.RequiresScope(kind))
            {
                var list = await ListScopesAsync(companyId, kind, cancellationToken);
                if (list.Outcome != AccountingSubledgerReadOutcomeV1.Found
                    || list.Scopes.Any(scope => scope is null || scope.ScopeId == Guid.Empty))
                {
                    gaps.Add(new AccountingOpeningJournalGapV1(kind, null, null, null, null,
                        AccountingOpeningJournalGapStatusesV1.Unavailable,
                        list.Outcome == AccountingSubledgerReadOutcomeV1.Found
                            ? AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable
                            : list.Reason ?? AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable, null, null));
                    continue;
                }

                candidates = [.. list.Scopes.GroupBy(scope => scope.ScopeId).OrderBy(scope => scope.Key)
                    .Select(scope => ((Guid?)scope.Key, scope.First().DisplayName))];
            }
            else
            {
                candidates = [(null, null)];
            }

            foreach (var (scopeId, name) in candidates.Where(candidate => !mapped.Contains(candidate.Id)))
            {
                var answer = await ReadSubledgerAsync(companyId, kind, scopeId, accountingDate, cancellationToken);
                if (answer.Outcome != AccountingSubledgerReadOutcomeV1.Found)
                {
                    var (product, location) = AccountingOpeningJournalStockDetailV1.Unvalued(answer.StockDetail);
                    gaps.Add(new AccountingOpeningJournalGapV1(kind, scopeId, name, null, null,
                        AccountingOpeningJournalGapStatusesV1.Unavailable,
                        answer.Reason ?? AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable, product, location));
                    continue;
                }

                var balance = answer.Balances.Where(row => row.CurrencyId == currency).Sum(row => row.Amount);
                if (balance != 0m)
                {
                    gaps.Add(new AccountingOpeningJournalGapV1(kind, scopeId, name, currency,
                        AccountingSubledgerReconciliationServiceV1.AmountText(balance),
                        AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, null, null, null));
                }

                // The one TL opening is stopped by any currency's unmapped balance; a draft that cannot be posted only shows it.
                foreach (var other in answer.Balances.Where(row => row.CurrencyId != currency).GroupBy(row => row.CurrencyId)
                             .OrderBy(group => group.Key))
                {
                    var amount = other.Sum(row => row.Amount);
                    if (amount != 0m)
                    {
                        var binds = AccountingOpeningJournalCurrencyPolicyV1.Binds(other.Key, currency);
                        (binds ? gaps : notCompared).Add(new AccountingOpeningJournalGapV1(kind, scopeId, name, other.Key,
                            AccountingSubledgerReconciliationServiceV1.AmountText(amount),
                            binds ? AccountingOpeningJournalGapStatusesV1.ControlAccountMissing
                                : AccountingOpeningJournalGapStatusesV1.NotCompared, null, null, null));
                    }
                }
            }
        }
    }

    /// <summary>An owner read that fails (schema missing, connection lost) is Unavailable, never a 500 and never a zero.</summary>
    public async Task<IReadOnlyList<AccountingSubledgerReconciliationLineV1>> CompareAfterPostingAsync(Guid companyId,
        AccountingOpeningJournalPostedRowV1 posted, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(posted);
        // Stock is left out: Inventory answers its current value, which moves with the first issue after the opening.
        var active = (await controlAccounts.ListAsync(cancellationToken)).Where(row => row.CompanyId == companyId && row.IsActive
            && row.ApprovedByUserId is not null && row.SubledgerKind != AccountingSubledgerKindsV1.Stock).OrderBy(row => row.Id).ToArray();
        var ledger = await trialBalance.ReadInLineCurrencyAsync(DateOnly.MinValue, posted.AccountingDate, cancellationToken);
        var lines = new List<AccountingSubledgerReconciliationLineV1>();
        foreach (var group in active.GroupBy(row => (row.SubledgerKind, row.ScopeId))
                     .OrderBy(group => KindOrder(group.Key.SubledgerKind)).ThenBy(group => group.Key.ScopeId))
        {
            var answer = await ReadSubledgerAsync(companyId, group.Key.SubledgerKind, group.Key.ScopeId, posted.AccountingDate, cancellationToken);
            lines.AddRange(AccountingSubledgerReconciliationServiceV1.Compare(group.Key.SubledgerKind, group.Key.ScopeId, [.. group], ledger, answer)
                .Where(line => AccountingOpeningJournalCurrencyPolicyV1.Binds(line.CurrencyId, posted.CurrencyId)
                    && line.Status != AccountingSubledgerReconciliationStatusesV1.Equal));
        }

        return lines;
    }

    private async Task<string?> CutoffRefusalAsync(Guid companyId, DateOnly accountingDate, CancellationToken cancellationToken)
    {
        try
        {
            return (cutoff is null ? null : await cutoff.ReadAsync(companyId, cancellationToken)) switch
            {
                { Status: AccountingOpeningCutoffReadStatusV1.Approved, CutoffDate: { } approved } =>
                    accountingDate == approved ? null : AccountingOpeningJournalCodesV1.CutoffMismatch,
                { Status: AccountingOpeningCutoffReadStatusV1.Missing, CutoffDate: null } =>
                    AccountingOpeningJournalCodesV1.CutoffMissing,
                _ => AccountingOpeningJournalCodesV1.CutoffUnavailable,
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            and not AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange })
        {
            // The loser of a race with a change of the approved date keeps its own answer (409), it is not "unreadable".
            return AccountingOpeningJournalCodesV1.CutoffUnavailable;
        }
    }

    private async Task<AccountingSubledgerReadAnswerV1> ReadSubledgerAsync(Guid companyId, string kind, Guid? scopeId,
        DateOnly asOf, CancellationToken cancellationToken)
    {
        try
        {
            return AccountingSubledgerReconciliationServiceV1.Validated(kind,
                await subledgers.ReadAsync(companyId, kind, scopeId, asOf, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }
    }

    private async Task<AccountingSubledgerScopeListAnswerV1> ListScopesAsync(Guid companyId, string kind,
        CancellationToken cancellationToken)
    {
        if (scopes is null)
        {
            return AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        try
        {
            return await scopes.ListAsync(companyId, kind, cancellationToken)
                   ?? AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }
    }

    private async Task<AccountingOpeningStockMovementAnswerV1> ReadStockAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (stockMovements is null)
        {
            return AccountingOpeningStockMovementAnswerV1.Unavailable();
        }

        AccountingOpeningStockMovementAnswerV1? answer;
        try
        {
            answer = await stockMovements.ReadAsync(companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Q-19 v2: Inventory not migrated, its schema missing or its read failing is "cannot tell" (the approval answers
            // 503, the report shows Unavailable), never a 500 and never "none".
            return AccountingOpeningStockMovementAnswerV1.Unavailable();
        }

        return answer is { Status: AccountingOpeningStockMovementStatusesV1.None or AccountingOpeningStockMovementStatusesV1.Exists }
            && answer.MovementCount >= 0
            && (answer.Status == AccountingOpeningStockMovementStatusesV1.None) == (answer.MovementCount == 0)
            ? answer
            : AccountingOpeningStockMovementAnswerV1.Unavailable();
    }

    private AccountingOpeningJournalCheckV1 Check(NormalJournalDraftRecordV1 draft, IReadOnlyList<string> refusals,
        Guid? posted, AccountingOpeningStockMovementAnswerV1 stock, IReadOnlyList<AccountingSubledgerReconciliationLineV1> lines,
        IReadOnlyList<AccountingOpeningJournalGapV1> gaps, IReadOnlyList<AccountingOpeningJournalStockAccountV1> stockAccounts,
        IReadOnlyList<AccountingOpeningJournalGapV1> notCompared, IReadOnlyList<AccountingOpeningJournalStockCodeV1> stockCodes,
        IReadOnlyList<AccountingOpeningStockUnattributedV1> unattributed, IReadOnlyList<Guid> choosers) =>
        new(draft.Id, draft.Version, draft.Request.Source.SourceId, draft.Request.CurrencyId, draft.Request.Dates.AccountingDate,
            refusals.Count == 0, refusals, posted, stock, lines, gaps, stockAccounts, notCompared, timeProvider.GetUtcNow(),
            stockCodes, unattributed, choosers);

    private static int KindOrder(string kind)
    {
        var index = AccountingSubledgerKindsV1.All.ToList().IndexOf(kind);
        return index < 0 ? int.MaxValue : index;
    }
}

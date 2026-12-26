using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Accounting.Application;

public static class AccountingOpeningJournalStatesV1
{
    /// <summary>The flow is open: an approved opening row exists and no opening journal is posted in the currency.</summary>
    public const string Open = "Open";

    /// <summary>The currency's opening journal is posted; a second one is refused.</summary>
    public const string Posted = "Posted";

    /// <summary>The flow is closed; <c>closedReason</c> says why (no approved opening row).</summary>
    public const string Closed = "Closed";
}

public sealed record AccountingOpeningJournalSourceViewV1(Guid SourceId, string SourceVersion, string PostingRuleVersion);

public sealed record AccountingOpeningJournalPostedViewV1(Guid JournalId, Guid SourceId, DateOnly AccountingDate);

public sealed record AccountingOpeningJournalPendingDraftViewV1(
    Guid DraftId, Guid SourceId, long Version, DateOnly AccountingDate, Guid PreparedByUserId);

/// <summary>
/// Q-19 P2-2 (OPEN-ACL3, müşavir bekliyor): a sub-ledger balance in this currency that a pending opening draft of another
/// currency (<see cref="DraftCurrencyId"/>) does not carry: "{para birimi} para biriminde {tutar} bu fişe girmedi". It is a
/// warning; it stops nothing. <see cref="Amount"/> is the owner's figure as the draft's difference report shows it.
/// </summary>
public sealed record AccountingOpeningJournalNotEnteredV1(
    Guid DraftId,
    Guid DraftCurrencyId,
    string SubledgerKind,
    Guid? ScopeId,
    string? ScopeName,
    string? Amount)
{
    /// <summary>
    /// The not-compared balances of the given checks, keyed by the balance's currency (never the draft's own), in draft id,
    /// kind and scope order. A pure projection of the gate's answer: no figure is computed here.
    /// </summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<AccountingOpeningJournalNotEnteredV1>> ByCurrency(
        IEnumerable<AccountingOpeningJournalCheckV1> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        return checks
            .SelectMany(check => check.NotCompared
                .Where(other => other.CurrencyId is { } balanceCurrency && balanceCurrency != check.CurrencyId
                    // Q-19 inceleme: a zero balance left out of a draft is nothing to warn about.
                    && !IsZero(other.Subledger))
                .Select(other => (Currency: other.CurrencyId!.Value, Entry: new AccountingOpeningJournalNotEnteredV1(check.DraftId,
                    check.CurrencyId, other.SubledgerKind, other.ScopeId, other.ScopeName, other.Subledger))))
            .GroupBy(entry => entry.Currency)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<AccountingOpeningJournalNotEnteredV1>)[.. group
                .Select(entry => entry.Entry)
                .OrderBy(entry => entry.DraftId)
                .ThenBy(entry => entry.SubledgerKind, StringComparer.Ordinal)
                .ThenBy(entry => entry.ScopeId)]);
    }

    private static bool IsZero(string? amount) =>
        decimal.TryParse(amount, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && value == 0m;
}

/// <summary>
/// One currency's opening journal state; the opening itself is one TL journal that carries every currency. <see cref="NotEntered"/> (P2-2) lists
/// this currency's balances that a pending draft of another currency leaves out; such a currency is listed even without an
/// opening row of its own.
/// </summary>
public sealed record AccountingOpeningJournalCurrencyViewV1(
    Guid CurrencyId,
    string State,
    string? ClosedReason,
    IReadOnlyList<AccountingOpeningJournalSourceViewV1> Sources,
    AccountingOpeningJournalPostedViewV1? Posted,
    IReadOnlyList<AccountingOpeningJournalPendingDraftViewV1> PendingDrafts,
    IReadOnlyList<AccountingOpeningJournalNotEnteredV1> NotEntered)
{
    /// <summary>
    /// The posted opening read again on its own date: every party, cash, bank or cheque scope that no longer equals the ledger. Empty: all
    /// equal; null: nothing posted, or the caller may not see the figures. It is a warning for a person; nothing is reversed by itself.
    /// </summary>
    public IReadOnlyList<AccountingSubledgerReconciliationLineV1>? AfterPosting { get; init; }
}

/// <summary>
/// The company's opening journal state. <see cref="State"/> is <c>Closed</c> with <see cref="ClosedReason"/> when the active
/// approved package has no <c>accounting.opening-balance</c> row; otherwise <c>Open</c>. <see cref="OpeningCutoff"/> (Q-19
/// küçük paket (a)) is the approved opening cutoff date and every compared date that differs from it (read model only).
/// </summary>
public sealed record AccountingOpeningJournalStatusV1(
    Guid CompanyId,
    string State,
    string? ClosedReason,
    IReadOnlyList<AccountingOpeningJournalCurrencyViewV1> Currencies,
    AccountingOpeningCutoffPanelV1 OpeningCutoff);

/// <summary>
/// Q-19 reads over HTTP. Neither writes anything. The state needs the company-wide normal draft create or approve name; the
/// draft's difference report additionally needs <c>accounting.subledger-reconciliation.read</c> (it shows control-account
/// figures) and the right to see the draft (its preparer with create, or an approver). No new permission name exists. The
/// state's not-entered balances (P2-2) are the difference reports' figures, so they are read under the same two conditions,
/// per pending draft; a caller without them sees the state without that list.
/// </summary>
public sealed class AccountingOpeningJournalServiceV1(
    IAccountingOpeningJournalGateV1 gate,
    IAccountingOpeningJournalSourceCatalogV1 catalog,
    IAccountingOpeningJournalLedgerReadV1 openings,
    IAccountingNormalJournalDraftStore drafts,
    NormalJournalPermissionBindingV1 permissions,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IAccountingOpeningCutoffStoreV1? cutoffs = null,
    IAccountingOpeningCountDatesPortV1? countDates = null)
{
    public async Task<AccountingApiResult<AccountingOpeningJournalStatusV1>> ReadStatusAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryContext(out var company, out var actor)
            || !await HasAnyAsync(company, actor, cancellationToken, permissions.CreatePermission, permissions.ApprovePermission))
        {
            return Denied<AccountingOpeningJournalStatusV1>();
        }

        var bindings = (await catalog.ListOpeningBindingsAsync(company, cancellationToken))
            .Where(binding => binding.CompanyId == company
                && AccountingOpeningJournalV1.IsOpeningPurpose(binding.Rule.PostingPurpose))
            .ToArray();
        var posted = await openings.ListPostedAsync(cancellationToken);
        var pending = await openings.ListPendingDraftsAsync(cancellationToken);
        var notEntered = AccountingOpeningJournalNotEnteredV1.ByCurrency(
            await PendingChecksAsync(company, actor, pending, cancellationToken));
        var after = await AfterPostingAsync(company, actor, posted, cancellationToken);
        // Q-19 küçük paket (a): the approved cutoff date against the drafts', journals' and Inventory's dates; an owner that
        // cannot tell is listed as Unavailable, never as "no difference".
        var cutoff = cutoffs is null ? null : await cutoffs.ReadAsync(cancellationToken);
        AccountingOpeningCountDatesAnswerV1? counted = null;
        if (cutoff is not null && countDates is not null)
        {
            try
            {
                counted = await countDates.ReadAsync(company, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                counted = null;
            }
        }

        var cutoffPanel = AccountingOpeningCutoffPanelV1.Build(cutoff is not null && cutoff.CompanyId == company ? cutoff : null,
            posted, pending, counted);
        if (!await HasAnyAsync(company, actor, cancellationToken, permissions.CreatePermission, permissions.ApprovePermission))
        {
            return Denied<AccountingOpeningJournalStatusV1>();
        }

        // P2-2: a currency whose balance a pending draft leaves out is listed too (it has no opening row: Closed).
        var currencies = bindings.Select(AccountingOpeningJournalCurrencyPolicyV1.JournalCurrencyOf)
            .Concat(posted.Select(row => row.CurrencyId)).Concat(pending.Select(row => row.CurrencyId))
            .Concat(notEntered.Keys)
            .Distinct().Order().Select(currency =>
            {
                var sources = bindings.Where(binding => AccountingOpeningJournalCurrencyPolicyV1.JournalCurrencyOf(binding) == currency)
                    .OrderBy(binding => binding.SourceId)
                    .Select(binding => new AccountingOpeningJournalSourceViewV1(binding.SourceId, binding.SourceVersion,
                        binding.Rule.Version))
                    .ToArray();
                var journal = posted.Where(row => row.CurrencyId == currency).OrderBy(row => row.JournalId).FirstOrDefault();
                var state = journal is not null ? AccountingOpeningJournalStatesV1.Posted
                    : sources.Length == 0 ? AccountingOpeningJournalStatesV1.Closed : AccountingOpeningJournalStatesV1.Open;
                return new AccountingOpeningJournalCurrencyViewV1(currency, state,
                    state == AccountingOpeningJournalStatesV1.Closed ? AccountingOpeningJournalCodesV1.MappingMissing : null,
                    sources,
                    journal is null ? null : new AccountingOpeningJournalPostedViewV1(journal.JournalId, journal.SourceId,
                        journal.AccountingDate),
                    [.. pending.Where(row => row.CurrencyId == currency).OrderBy(row => row.DraftId)
                        .Select(row => new AccountingOpeningJournalPendingDraftViewV1(row.DraftId, row.SourceId, row.Version,
                            row.AccountingDate, row.PreparedByUserId))],
                    notEntered.TryGetValue(currency, out var left) ? left : [])
                {
                    AfterPosting = journal is not null && after.TryGetValue(journal.JournalId, out var changed) ? changed : null,
                };
            }).ToArray();
        var open = bindings.Length > 0;
        return new(AccountingApiStatus.Ok, new AccountingOpeningJournalStatusV1(company,
            open ? AccountingOpeningJournalStatesV1.Open : AccountingOpeningJournalStatesV1.Closed,
            open ? null : AccountingOpeningJournalCodesV1.MappingMissing, currencies, cutoffPanel), false, null);
    }

    public async Task<AccountingApiResult<AccountingOpeningJournalCheckV1>> CheckAsync(
        Guid draftId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (draftId == Guid.Empty)
        {
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, "draftId");
        }

        if (!ErpPermissions.IsKnown(AccountingSubledgerReconciliationPermissionNamesV1.Read))
        {
            return new(AccountingApiStatus.Unavailable, null, false, null);
        }

        if (!TryContext(out var company, out var actor)
            || !await HasAnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read))
        {
            return Denied<AccountingOpeningJournalCheckV1>();
        }

        var draft = await drafts.FindNormalDraftAsync(draftId, cancellationToken);
        if (draft is null || draft.CompanyId != company)
        {
            return new(AccountingApiStatus.NotFound, null, false, null);
        }

        if (!await MaySeeAsync(company, actor, draft, cancellationToken))
        {
            return Denied<AccountingOpeningJournalCheckV1>();
        }

        var check = await gate.CheckAsync(company, draft, cancellationToken);
        return await HasAnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read)
               && await MaySeeAsync(company, actor, draft, cancellationToken)
            ? new(AccountingApiStatus.Ok, check, false, null)
            : Denied<AccountingOpeningJournalCheckV1>();
    }

    /// <summary>
    /// The difference report of every pending opening draft the caller may see, only while the caller holds the reconciliation
    /// read (the figures are the report's). The status itself never depends on it.
    /// </summary>
    private async Task<IReadOnlyList<AccountingOpeningJournalCheckV1>> PendingChecksAsync(Guid company, Guid actor,
        IEnumerable<AccountingOpeningJournalPendingRowV1> pending, CancellationToken cancellationToken)
    {
        var checks = new List<AccountingOpeningJournalCheckV1>();
        if (!ErpPermissions.IsKnown(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            || !await HasAnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read))
        {
            return checks;
        }

        foreach (var row in pending.OrderBy(row => row.DraftId))
        {
            var draft = await drafts.FindNormalDraftAsync(row.DraftId, cancellationToken);
            if (draft is null || draft.CompanyId != company || !await MaySeeAsync(company, actor, draft, cancellationToken))
            {
                continue;
            }

            checks.Add(await gate.CheckAsync(company, draft, cancellationToken));
        }

        return await HasAnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read)
            ? checks : [];
    }

    /// <summary>The same two conditions as the difference report's figures: the reconciliation read, held before and after.</summary>
    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountingSubledgerReconciliationLineV1>>> AfterPostingAsync(Guid company, Guid actor,
        IReadOnlyList<AccountingOpeningJournalPostedRowV1> posted, CancellationToken cancellationToken)
    {
        var lines = new Dictionary<Guid, IReadOnlyList<AccountingSubledgerReconciliationLineV1>>();
        if (posted.Count == 0 || !ErpPermissions.IsKnown(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            || !await HasAnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read))
        {
            return lines;
        }

        foreach (var journal in posted)
        {
            lines[journal.JournalId] = await gate.CompareAfterPostingAsync(company, journal, cancellationToken);
        }

        return await HasAnyAsync(company, actor, cancellationToken, AccountingSubledgerReconciliationPermissionNamesV1.Read)
            ? lines : new Dictionary<Guid, IReadOnlyList<AccountingSubledgerReconciliationLineV1>>();
    }

    private async Task<bool> MaySeeAsync(Guid company, Guid actor, NormalJournalDraftRecordV1 draft,
        CancellationToken cancellationToken) =>
        draft.PreparedByUserId == actor && await HasAnyAsync(company, actor, cancellationToken, permissions.CreatePermission)
        || await HasAnyAsync(company, actor, cancellationToken, permissions.ApprovePermission);

    private async Task<bool> HasAnyAsync(Guid company, Guid actor, CancellationToken cancellationToken, params string[] names)
    {
        foreach (var name in names)
        {
            var scope = await authority.RevalidatePermissionScopeAsync(name, company, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (scope is { IsGranted: true, IsCompanyWide: true } && TryContext(out var current, out var currentActor)
                && current == company && currentActor == actor)
            {
                return true;
            }
        }

        return false;
    }

    private bool TryContext(out Guid company, out Guid actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = Guid.Empty;
        return company != Guid.Empty && currentUser.IsAuthenticated && currentUser.CanAccessCompany(company)
            && Guid.TryParse(currentUser.UserId, out actor) && actor != Guid.Empty;
    }

    private static AccountingApiResult<T> Denied<T>() where T : class =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
}

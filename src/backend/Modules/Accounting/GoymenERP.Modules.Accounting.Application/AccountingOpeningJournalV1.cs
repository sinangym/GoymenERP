using System.Text.Json.Serialization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// Q-19: açılışa özel muhasebe fişi, <b>Şekil B</b>. Fiş satırlarını
/// kişi girer; sunucu onayda, taslağın para birimindeki her kontrol hesabı kapsamını M1 alt defter rakamıyla 0,00 farkla
/// karşılaştırır (<see cref="AccountingSubledgerReconciliationServiceV1.Compare"/>). Serbest fiş yoktur: fiş yalnız onaylı
/// eşleme paketindeki <see cref="SourceKind"/> satırına (açılış partisi kimliği + mizan kaynağı sürümü) bağlı mevcut normal
/// fiş taslağı akışıyla açılır ve <see cref="PostingPurpose"/> amacını yalnız bu kaynak türü taşır.
/// Hesap numarası, varsayılan karşı hesap, kapsam ya da kur burada YOKTUR (ACL-1/ACL-2 ve hesap eşlemesi müşavir
/// bekliyor; değerleri onaylı pakette muhasebe girer).
/// </summary>
public static class AccountingOpeningJournalV1
{
    /// <summary>The approved-package source kind of an opening journal (a row of <c>posting-mappings.csv</c>).</summary>
    public const string SourceKind = "accounting.opening-journal.v1";

    /// <summary>The posting purpose only an <see cref="SourceKind"/> source carries (one opening journal per currency).</summary>
    public const string PostingPurpose = "accounting.opening-balance";

    public static bool IsOpeningPurpose(string? purpose) => string.Equals(purpose, PostingPurpose, StringComparison.Ordinal);
}

/// <summary>Why an opening journal is closed or its approval stops. Every refusal is a 409 and records nothing.</summary>
public static class AccountingOpeningJournalCodesV1
{
    /// <summary>The active approved package has no <c>accounting.opening-balance</c> row for this source and currency.</summary>
    public const string MappingMissing = "accounting_opening_journal_mapping_missing";

    /// <summary>The purpose and the source kind do not belong together (an opening purpose needs the opening kind).</summary>
    public const string PurposeMismatch = "accounting_opening_journal_purpose_mismatch";

    /// <summary>The company already has an opening journal in this currency (UX_Journals_Opening).</summary>
    public const string AlreadyPosted = "accounting_opening_journal_already_posted";

    /// <summary>A control-account scope of the draft currency differs from its sub-ledger (tolerance 0).</summary>
    public const string SubledgerDifference = "accounting_opening_journal_subledger_difference";

    /// <summary>A control-account scope of the draft currency could not be read (owner denied or unavailable).</summary>
    public const string SubledgerUnavailable = "accounting_opening_journal_subledger_unavailable";

    /// <summary>No approved, active control-account row exists: nothing could be compared, so nothing is approved.</summary>
    public const string ControlAccountsMissing = "accounting_opening_journal_control_accounts_missing";

    /// <summary>Inventory already holds a stock movement that is not an opening count.</summary>
    public const string StockMovementExists = "accounting_opening_journal_stock_movement_exists";

    /// <summary>Inventory could not tell whether a non-opening stock movement exists.</summary>
    public const string StockMovementUnavailable = "accounting_opening_journal_stock_movement_unavailable";

    /// <summary>
    /// The draft was prepared under a posting rule version that is not the one of the ACTIVE approved package's opening row
    /// for its source and currency (a newer package replaced the rule): the draft is not approved under a rule it was not
    /// prepared with.
    /// </summary>
    public const string RuleVersionMismatch = "accounting_opening_journal_rule_version_mismatch";

    /// <summary>
    /// A sub-ledger kind/scope holds a non-zero balance in the draft currency (or could not be told) but has no approved,
    /// active control-account row: that balance would be left out of the comparison, so nothing is approved. The check
    /// names the kind and scope (<see cref="AccountingOpeningJournalCheckV1.Gaps"/>).
    /// </summary>
    public const string ControlAccountMissing = "accounting_opening_journal_control_account_missing";

    /// <summary>YOL-D151: Inventory could not split the opening stock value by Mikro stock code (answered 503 like an owner read).</summary>
    public const string StockGroupUnavailable = "accounting_opening_journal_stock_group_unavailable";

    /// <summary>YOL-D151: own on-hand stock that no live opening line places under a Mikro stock code (named).</summary>
    public const string StockUnattributed = "accounting_opening_journal_stock_unattributed";

    /// <summary>YOL-D151: a Mikro stock code holding opening stock has no chosen purpose (named).</summary>
    public const string StockPurposeMissing = "accounting_opening_journal_stock_purpose_missing";

    /// <summary>YOL-D151: the active posting account mapping does not name exactly one account for a chosen purpose.</summary>
    public const string StockPurposeAccountUnresolved = "accounting_opening_journal_stock_purpose_account_unresolved";

    /// <summary>A stock position holds a quantity at a value of zero: its cost was never given (named per Mikro code).</summary>
    public const string StockValueMissing = "accounting_opening_journal_stock_value_missing";

    /// <summary>YOL-D151: a stock control account's trial balance differs from the codes mapped to it by 0,01 TL or more.</summary>
    public const string StockAccountDifference = "accounting_opening_journal_stock_account_difference";

    /// <summary>
    /// YOL-D151 / kural: the account-root table has no approved active row (or no stock-class root): the gate cannot tell
    /// which accounts are stock, so it stops.
    /// </summary>
    public const string AccountRootsMissing = "accounting_opening_journal_account_roots_missing";

    /// <summary>
    /// YOL-D151: the trial balance cannot be classified under the roots: the active account plan is unreadable, its codes use
    /// more than one separator character (open point: the separator is read from the plan, never assumed), or an account
    /// with a balance is not in it.
    /// </summary>
    public const string AccountRootsUnclassifiable = "accounting_opening_journal_account_roots_unclassifiable";

    /// <summary>kural: an account under a stock-class root holds a balance and is not an active stock control account.</summary>
    public const string StockAccountUnlisted = "accounting_opening_journal_stock_account_unlisted";

    /// <summary>An active stock control account has no trial-balance row at all ("mizanda yok"); taking it out is two people's.</summary>
    public const string StockAccountNotInTrialBalance = "accounting_opening_journal_stock_account_not_in_trial_balance";

    /// <summary>A stock control row taken out of the list still has a balance or a purpose mapped to its account.</summary>
    public const string StockRemovedAccountInUse = "accounting_opening_journal_stock_removed_account_in_use";

    /// <summary>proje kuralı rule (2): a purpose was chosen or changed after the draft was prepared; prepare it again.</summary>
    public const string StockPurposesStale = "accounting_opening_journal_stock_purposes_stale";

    /// <summary>
    /// Q-19 küçük paket (a): the company has no APPROVED opening cutoff date (none, or only a waiting proposal): the opening
    /// journal is not dated by guess.
    /// </summary>
    public const string CutoffMissing = "accounting_opening_journal_cutoff_missing";

    /// <summary>Q-19 küçük paket (a): the draft's accounting date is not the approved opening cutoff date.</summary>
    public const string CutoffMismatch = "accounting_opening_journal_cutoff_mismatch";

    /// <summary>
    /// YOL-D259 / K-114: the approved cutoff date could not be read, or the host has no read of it: 503, never "missing".
    /// </summary>
    public const string CutoffUnavailable = "accounting_opening_journal_cutoff_unavailable";

    /// <summary>kural: the draft is not in TL. The opening is ONE TL journal; such a draft could never be posted.</summary>
    public const string TlEquivalentMissing = "accounting_opening_journal_tl_equivalent_missing";

    /// <summary>
    /// A bank or cash account holds a foreign balance (or a line states one): with which rate it enters the opening is the accountant's
    /// open answer (D6), so the opening waits.
    /// </summary>
    public const string ForeignCashRatePending = "accounting_opening_journal_foreign_cash_rate_pending";

    /// <summary>At least one foreign open item has no rate of its own; no rate is looked up or averaged.</summary>
    public const string ForeignRateMissing = "accounting_opening_journal_foreign_rate_missing";

    /// <summary>
    /// A foreign cheque or note was endorsed, bounced or protested before the opening: which account it enters the opening on is not decided
    /// (<c>ASSUMPTION-ACL3-2</c>), so the opening waits.
    /// </summary>
    public const string ForeignInstrumentPending = "accounting_opening_journal_foreign_instrument_pending";

    /// <summary>The foreign lines differ from the open items per currency, rate and side, in the currency or in TL (tolerance 0).</summary>
    public const string ForeignItemsDifference = "accounting_opening_journal_foreign_items_difference";

    /// <summary>Finance could not state the foreign open items: 503, never read as "none".</summary>
    public const string ForeignItemsUnavailable = "accounting_opening_journal_foreign_items_unavailable";

    /// <summary>An opening batch of Finance is half applied: at least one of its lines is neither in the ledger nor excluded.</summary>
    public const string BatchLinesPending = "accounting_opening_journal_batch_lines_pending";

    /// <summary>Finance could not state its unfinished opening lines, or the host has no read of them: 503, never read as "none".</summary>
    public const string BatchLinesUnavailable = "accounting_opening_journal_batch_lines_unavailable";

    /// <summary>Every refusal the gate can name, in its order.</summary>
    public static IReadOnlyList<string> Refusals { get; } =
    [
        PurposeMismatch, TlEquivalentMissing, MappingMissing, RuleVersionMismatch, CutoffMissing, CutoffMismatch, CutoffUnavailable, AlreadyPosted,
        StockMovementExists, StockMovementUnavailable, BatchLinesPending, BatchLinesUnavailable,
        ControlAccountsMissing, ForeignCashRatePending, ForeignRateMissing, ForeignInstrumentPending, ForeignItemsUnavailable, ForeignItemsDifference,
        ControlAccountMissing, SubledgerUnavailable, SubledgerDifference,
        StockGroupUnavailable, StockUnattributed, StockPurposeMissing, StockPurposeAccountUnresolved, StockValueMissing,
        StockAccountDifference,
        AccountRootsMissing, AccountRootsUnclassifiable, StockAccountUnlisted, StockAccountNotInTrialBalance,
        StockRemovedAccountInUse, StockPurposesStale,
    ];

    /// <summary>
    /// The refusals an opening approval answers with 409 (nothing recorded). <see cref="StockMovementUnavailable"/> is not
    /// one: Inventory could not be read, so the approval answers 503 (retry later), never 500 or a guessed "none".
    /// </summary>
    public static IReadOnlyList<string> ApprovalConflicts { get; } =
        [.. Refusals.Where(code => code != StockMovementUnavailable && code != StockGroupUnavailable && code != CutoffUnavailable
            && code != ForeignItemsUnavailable && code != BatchLinesUnavailable)];
}

/// <summary>Why a sub-ledger kind/scope outside the compared lines stops the opening approval.</summary>
public static class AccountingOpeningJournalGapStatusesV1
{
    /// <summary>The kind/scope holds a non-zero balance in the draft currency and has no control-account row.</summary>
    public const string ControlAccountMissing = "ControlAccountMissing";

    /// <summary>The owner could not tell the kind's scopes or the scope's balance: never read as zero.</summary>
    public const string Unavailable = "Unavailable";

    /// <summary>
    /// A balance the draft cannot hold because the draft is not in TL. The one TL opening compares every currency, so this appears only
    /// beside <see cref="AccountingOpeningJournalCodes.TlEquivalentMissing"/>, which stops such a draft.
    /// </summary>
    public const string NotCompared = "NotCompared";
}

/// <summary>
/// S84 / YOL-D92 / KIM-D100: stock is compared as ONE total (Inventory's value ↔ the sum of every mapped stock control
/// account). YOL-D151 adds the per-account comparison: <see cref="Expected"/> is the sum of the Mikro codes whose purpose
/// the active mapping sends to this account, <see cref="Difference"/> = trial balance − expected, and
/// <see cref="Status"/> (<see cref="AccountingOpeningStockAccountStatusesV1"/>) is Difference from |0,01 TL| on. When the
/// code split cannot be told the account is NotCompared and Expected/Difference are null (the approval stops on that).
/// A row taken out of the list carries who asked (<see cref="RemovedByUserId"/>), who approved and when.
/// <see cref="QuantityKg"/> and <see cref="OtherUnitPositions"/> are the quantity behind the expected value: shown beside it,
/// compared with nothing (the trial balance holds no quantity); null when no code maps to the account.
/// </summary>
public sealed record AccountingOpeningJournalStockAccountV1(Guid AccountId, string AccountCode, string TrialBalance,
    string? Expected, string? Difference, string Status, Guid? RemovedByUserId = null, Guid? RemovalApprovedByUserId = null,
    DateTimeOffset? RemovedAtUtc = null, string? QuantityKg = null, int? OtherUnitPositions = null);

/// <summary>
/// A sub-ledger kind/scope the gate found outside its Equal comparison: <see cref="SubledgerKind"/> and
/// <see cref="ScopeId"/> (a treasury account, null for party and stock) with the owner's <see cref="ScopeName"/> when it told
/// one, the currency and the owner's balance there (exact decimal text, the trial balance's sign; null when unknown). An
/// unreadable stock value names the first product and location the owner could not value
/// (<see cref="UnavailableProductId"/>, <see cref="UnavailableLocationId"/>; null when it named none).
/// </summary>
public sealed record AccountingOpeningJournalGapV1(
    string SubledgerKind,
    Guid? ScopeId,
    string? ScopeName,
    Guid? CurrencyId,
    string? Subledger,
    string Status,
    string? UnavailableReason,
    Guid? UnavailableProductId,
    Guid? UnavailableLocationId);

/// <summary>Where an unreadable stock value stopped: the owner's first product and location without a value.</summary>
public static class AccountingOpeningJournalStockDetailV1
{
    public static (Guid? ProductId, Guid? LocationId) Unvalued(AccountingStockValueDetailV1? detail)
    {
        if (detail?.Compared is not { } compared)
        {
            return (null, null);
        }

        if (compared.UnavailableProductId is not null || compared.UnavailableLocationId is not null)
        {
            return (compared.UnavailableProductId, compared.UnavailableLocationId);
        }

        var part = compared.Parts.FirstOrDefault(part => part.UnavailableProductId is not null || part.UnavailableLocationId is not null);
        return (part?.UnavailableProductId, part?.UnavailableLocationId);
    }
}

/// <summary>
/// What stops an opening approval, carried on its 409 answer (never stored, never replayed). <see cref="Refusals"/> are the
/// gate's codes. <see cref="Items"/> are the lines and gaps that are not Equal. Without
/// <c>accounting.subledger-reconciliation.read</c> (<see cref="FiguresVisible"/> false) an item tells only its kind and
/// status: no scope, currency or amount.
/// </summary>
public sealed record AccountingOpeningJournalRefusalV1(
    IReadOnlyList<string> Refusals,
    bool FiguresVisible,
    IReadOnlyList<AccountingOpeningJournalRefusalItemV1> Items)
{
    public static AccountingOpeningJournalRefusalV1 Of(AccountingOpeningJournalCheckV1 check, bool figuresVisible)
    {
        ArgumentNullException.ThrowIfNull(check);
        var lines = check.Lines.Where(line => line.Status != AccountingSubledgerReconciliationStatusesV1.Equal)
            .Select(line =>
            {
                if (!figuresVisible)
                {
                    return AccountingOpeningJournalRefusalItemV1.KindAndStatus(line.SubledgerKind, line.Status);
                }

                var (product, location) = line.Status == AccountingSubledgerReconciliationStatusesV1.Unavailable
                    ? AccountingOpeningJournalStockDetailV1.Unvalued(line.StockDetail)
                    : (null, null);
                return new AccountingOpeningJournalRefusalItemV1(line.SubledgerKind, line.Status, line.ScopeId, null,
                    line.CurrencyId, line.TrialBalance, line.Subledger, line.Difference, product, location);
            });
        var gaps = check.Gaps.Select(gap => figuresVisible
            ? new AccountingOpeningJournalRefusalItemV1(gap.SubledgerKind, gap.Status, gap.ScopeId, gap.ScopeName, gap.CurrencyId,
                null, gap.Subledger, null, gap.UnavailableProductId, gap.UnavailableLocationId)
            : AccountingOpeningJournalRefusalItemV1.KindAndStatus(gap.SubledgerKind, gap.Status));
        return new([.. check.Refusals], figuresVisible, [.. lines.Concat(gaps)]);
    }
}

/// <summary>One item of <see cref="AccountingOpeningJournalRefusalV1"/>; every member but the kind and status is null without the figures.</summary>
public sealed record AccountingOpeningJournalRefusalItemV1(
    string SubledgerKind,
    string Status,
    Guid? ScopeId,
    string? ScopeName,
    Guid? CurrencyId,
    string? TrialBalance,
    string? Subledger,
    string? Difference,
    Guid? UnavailableProductId,
    Guid? UnavailableLocationId)
{
    public static AccountingOpeningJournalRefusalItemV1 KindAndStatus(string kind, string status) =>
        new(kind, status, null, null, null, null, null, null, null, null);
}

/// <summary>One scope (a treasury account) of a sub-ledger kind, as its owner listed it.</summary>
public sealed record AccountingSubledgerScopeV1(Guid ScopeId, string? DisplayName);

/// <summary>The owner's list of a kind's scopes: Found with every scope, or Denied/Unavailable with a reason (never empty-as-none).</summary>
public sealed record AccountingSubledgerScopeListAnswerV1(
    AccountingSubledgerReadOutcomeV1 Outcome,
    IReadOnlyList<AccountingSubledgerScopeV1> Scopes,
    string? Reason)
{
    public static AccountingSubledgerScopeListAnswerV1 Found(IReadOnlyList<AccountingSubledgerScopeV1> scopes) =>
        new(AccountingSubledgerReadOutcomeV1.Found, scopes, null);

    public static AccountingSubledgerScopeListAnswerV1 Unavailable(string reason) =>
        new(AccountingSubledgerReadOutcomeV1.Unavailable, [], reason);

    public static AccountingSubledgerScopeListAnswerV1 Denied() =>
        new(AccountingSubledgerReadOutcomeV1.Denied, [], AccountingSubledgerUnavailableReasonsV1.Denied);
}

/// <summary>
/// Consumer-declared (Accounting) read answered by the sub-ledger owners: every scope of a scoped kind
/// (<see cref="AccountingSubledgerKindsV1.RequiresScope"/>: bank and cash accounts) of the server-resolved company, so the
/// opening gate can find a scope that holds a balance but has no control account. It carries no authority (each owner
/// measures its own read permission) and writes nothing.
/// </summary>
public interface IAccountingSubledgerScopeListPortV1
{
    Task<AccountingSubledgerScopeListAnswerV1> ListAsync(Guid companyId, string subledgerKind,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Tek TL açılış fişi: açılış fişi TL'dir ve şirketin bütün bakiyelerini taşır. Dövizli cari
/// satırı kendi döviz tutarını ve faturanın kendi kurunu da yazar. Kur kodda yoktur ve hesaplanmaz; kasa/banka dövizinin kuru
/// müşavir D6 cevabını bekler (<see cref="AccountingOpeningJournalCodesV1.ForeignCashRatePending"/>).
/// </summary>
public static class AccountingOpeningJournalCurrencyPolicyV1
{
    /// <summary>The opening journal's currency is the approved row's currency, never a converted one.</summary>
    public static Guid JournalCurrencyOf(ApprovedNormalJournalSourceBindingV1 binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return binding.CurrencyId;
    }

    /// <summary>
    /// Which balances bind a draft. The TL opening is the only one, so a balance of ANY currency it leaves out would never be
    /// opened: all bind. A draft of another currency cannot be posted; for its report only its own currency is compared.
    /// </summary>
    public static bool Binds(Guid? balanceCurrency, Guid draftCurrency) =>
        balanceCurrency is null || balanceCurrency == draftCurrency || draftCurrency == SettingsCurrencyIdentitiesV1.TurkishLira;
}

/// <summary>The posted opening journal of one currency.</summary>
public sealed record AccountingOpeningJournalPostedRowV1(Guid JournalId, Guid SourceId, Guid CurrencyId, DateOnly AccountingDate)
{
    /// <summary>kural: when the server stored the journal (the gate's release instant Finance's late-transfer rule compares with).</summary>
    public DateTimeOffset? StoredAtUtc { get; init; }
}

/// <summary>An opening draft waiting for the manager's approval or, after it, for the General Manager's.</summary>
public sealed record AccountingOpeningJournalPendingRowV1(
    Guid DraftId, Guid SourceId, Guid CurrencyId, long Version, DateOnly AccountingDate, Guid PreparedByUserId);

/// <summary>Accounting's own read of posted opening journals and pending opening drafts (server-resolved company).</summary>
public interface IAccountingOpeningJournalLedgerReadV1
{
    Task<IReadOnlyList<AccountingOpeningJournalPostedRowV1>> ListPostedAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccountingOpeningJournalPendingRowV1>> ListPendingDraftsAsync(CancellationToken cancellationToken = default);
}

/// <summary>The opening rows (<see cref="AccountingOpeningJournalV1.SourceKind"/>) of the ACTIVE approved package.</summary>
public interface IAccountingOpeningJournalSourceCatalogV1
{
    Task<IReadOnlyList<ApprovedNormalJournalSourceBindingV1>> ListOpeningBindingsAsync(Guid companyId,
        CancellationToken cancellationToken = default);
}

public static class AccountingOpeningStockMovementStatusesV1
{
    /// <summary>Inventory holds only opening-count movements (or none).</summary>
    public const string None = "None";

    /// <summary>Inventory holds at least one movement that is not an opening count.</summary>
    public const string Exists = "Exists";

    /// <summary>Inventory could not tell (not connected, denied or unreadable); never read as "none".</summary>
    public const string Unavailable = "Unavailable";
}

/// <summary>What Inventory told about movements other than the opening count.</summary>
public sealed record AccountingOpeningStockMovementAnswerV1(
    string Status, int MovementCount, DateTimeOffset? FirstOccurredAtUtc, string? FirstSourceKind)
{
    public static AccountingOpeningStockMovementAnswerV1 Unavailable() =>
        new(AccountingOpeningStockMovementStatusesV1.Unavailable, 0, null, null);
}

/// <summary>
/// Consumer-declared (Accounting) read answered by the host over Inventory's owner contract: does the server-resolved company
/// hold any stock movement that is not an opening count? It carries no authority (the approval fences before and after),
/// writes nothing and never answers "none" when it cannot tell.
/// </summary>
public interface IAccountingOpeningStockMovementReadPortV1
{
    Task<AccountingOpeningStockMovementAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The opening gate's answer for one draft: <see cref="CanApprove"/> only without <see cref="Refusals"/>. <see cref="Lines"/>
/// are the reconciliation lines of the draft currency with the draft added to the trial balance through its accounting date
/// (trial balance + draft ↔ sub-ledger). <see cref="Gaps"/> are the kinds/scopes outside those lines that stop it (a balance
/// without a control account, an owner that could not list or read). <see cref="StockAccounts"/> is the per-account stock
/// comparison (YOL-D151; with unlisted, not-in-trial-balance and removed rows), <see cref="StockCodes"/> the Mikro codes
/// behind it and <see cref="StockPurposeChooserIds"/> everyone who chose or changed a purpose (none of them may approve).
/// <see cref="NotCompared"/> are balances in another currency than a draft that is not in TL: only shown (that draft is refused
/// anyway). The one TL opening compares every currency, so it has none. It writes nothing.
/// </summary>
public sealed record AccountingOpeningJournalCheckV1(
    Guid DraftId,
    long DraftVersion,
    Guid SourceId,
    Guid CurrencyId,
    DateOnly AccountingDate,
    bool CanApprove,
    IReadOnlyList<string> Refusals,
    Guid? PostedOpeningJournalId,
    AccountingOpeningStockMovementAnswerV1 StockMovement,
    IReadOnlyList<AccountingSubledgerReconciliationLineV1> Lines,
    IReadOnlyList<AccountingOpeningJournalGapV1> Gaps,
    IReadOnlyList<AccountingOpeningJournalStockAccountV1> StockAccounts,
    IReadOnlyList<AccountingOpeningJournalGapV1> NotCompared,
    DateTimeOffset CheckedAtUtc,
    IReadOnlyList<AccountingOpeningJournalStockCodeV1> StockCodes,
    IReadOnlyList<AccountingOpeningStockUnattributedV1> StockUnattributed,
    IReadOnlyList<Guid> StockPurposeChooserIds)
{
    /// <summary>The foreign open items against the draft's foreign lines per currency, rate and side; null when the company has none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AccountingOpeningForeignItemCheckV1>? ForeignItems { get; init; }

    /// <summary>A warning, never a refusal: the party accounts' two sides differ from Finance's; null when both are equal or not known.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountingOpeningPartySideWarningV1? PartySides { get; init; }

    /// <summary>The unfinished lines of the opening batches; null when there is none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AccountingOpeningPendingLineV1>? PendingBatchLines { get; init; }
}

public interface IAccountingOpeningJournalGateV1
{
    /// <summary>Evaluates one stored draft of <paramref name="companyId"/>; the caller fences authority around it.</summary>
    Task<AccountingOpeningJournalCheckV1> CheckAsync(Guid companyId, NormalJournalDraftRecordV1 draft,
        CancellationToken cancellationToken = default);

    /// <summary>The non-stock control-account scopes that no longer equal the ledger on the posted opening's own date; empty when all do.</summary>
    Task<IReadOnlyList<AccountingSubledgerReconciliationLineV1>> CompareAfterPostingAsync(Guid companyId,
        AccountingOpeningJournalPostedRowV1 posted, CancellationToken cancellationToken = default);
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Accounting.Application;

// İP-17 / K1 (FNS-D138, FNS-D200, FNS-D140, KIM-D92, YOL-D3, DEC-INT-001): the Mikro export core, independent of any
// file format. Every posted (approved) journal gets one export row; a row is Ready, InFile (in an export batch),
// InMikro (the Mikro voucher number is written back), Rejected (with a reason) or Queued (a typed reason). The single
// owner table says, per source kind, whether the ERP journal goes to Mikro (Erp) or the event is kept in Mikro (Mikro).
// Nothing here chooses an owner, an account, a limit or a Mikro voucher type: every value is company data.

/// <summary>The Accounting owner's names for the Mikro export. Registered centrally, granted to nobody.</summary>
public static class AccountingMikroExportPermissionNamesV1
{
    /// <summary>Read export rows, batches and the owner table.</summary>
    public const string Read = "accounting.mikro-export.read";

    /// <summary>Prepare rows, create a batch, write back / correct the Mikro voucher number, reject and re-prepare.</summary>
    public const string Manage = "accounting.mikro-export.manage";

    /// <summary>Set the single owner of a source kind (the configuration table).</summary>
    public const string OwnersManage = "accounting.mikro-export.owners.manage";

    public static IReadOnlyList<string> All { get; } = [Manage, OwnersManage, Read];
}

public static class AccountingMikroExportCommandNamesV1
{
    public const string SetOwner = "accounting.mikro-export.owner.set.v1";
    public const string Prepare = "accounting.mikro-export.rows.prepare.v1";
    public const string CreateBatch = "accounting.mikro-export.batch.create.v1";
    public const string RecordNumbers = "accounting.mikro-export.rows.record-number.v1";
    public const string CorrectNumber = "accounting.mikro-export.rows.correct-number.v1";
    public const string Reject = "accounting.mikro-export.rows.reject.v1";
    public const string Reprepare = "accounting.mikro-export.rows.reprepare.v1";

    /// <summary>İP-17 K1c: one open (Ready/Queued) row evaluated again after its missing data was completed at the source.</summary>
    public const string Reevaluate = "accounting.mikro-export.rows.reevaluate.v1";
}

/// <summary>The 409 codes of the Mikro export commands (recorded under the key, the same key answers them again).</summary>
public static class AccountingMikroExportCodesV1
{
    /// <summary>The row is not in the state the command needs (e.g. a number for a row that is not InFile).</summary>
    public const string StateConflict = "mikro_export_state_conflict";

    /// <summary>The Mikro voucher number is already held by another journal of this company.</summary>
    public const string NumberTaken = "mikro_export_number_taken";

    /// <summary>A selected row is no longer Ready when it is evaluated again for the batch (it is queued instead).</summary>
    public const string RowNotReady = "mikro_export_row_not_ready";

    /// <summary>The batch id is already used.</summary>
    public const string BatchExists = "mikro_export_batch_exists";
}

public enum AccountingMikroExportRowStatusV1
{
    Ready = 1,
    InFile = 2,
    InMikro = 3,
    Rejected = 4,
    Queued = 5,
}

/// <summary>Who keeps the record of a source kind in Mikro: the ERP journal (exported) or Mikro itself (not exported).</summary>
public enum AccountingMikroExportOwnerKindV1
{
    Erp = 1,
    Mikro = 2,
}

/// <summary>Typed queue reasons. A queued row is never exported; preparing again re-evaluates it.</summary>
public static class AccountingMikroExportQueueReasonsV1
{
    /// <summary>The journal's source cannot be named (e.g. an invoice journal without its frozen voucher).</summary>
    public const string SourceKindUnclassified = "source_kind_unclassified";

    /// <summary>The owner table has no row for the source kind (P20-8: an undefined owner is never guessed).</summary>
    public const string OwnerUndefined = "owner_undefined";

    /// <summary>The owner table says the event is kept in Mikro: exporting the ERP journal would record it twice.</summary>
    public const string OwnerIsMikro = "owner_is_mikro";

    /// <summary>The ERP owns the kind, but only from a later accounting date than this journal's.</summary>
    public const string OwnerNotEffective = "owner_not_effective";

    /// <summary>There is no active approved (Mikro mirror) account plan.</summary>
    public const string AccountPlanMissing = "account_plan_missing";

    /// <summary>A journal line's account has no code in the active Mikro account plan (FNS-D140).</summary>
    public const string AccountUnmapped = "account_unmapped";

    /// <summary>The Cari's Mikro sales/purchase code is empty for this company (KIM-D92, Sınırlar soru 61).</summary>
    public const string CounterpartyCodeMissing = "counterparty_code_missing";

    /// <summary>
    /// İP-17 K1b (#1189 7884027915 item 3): the journal has a Cari (receivable/payable) line, but its source document's Cari
    /// cannot be read through an owner contract (a source kind without a party contract, a source that is not found, or a
    /// line whose account is both a receivable and a payable account), or the source has a Cari but no line carries the Cari
    /// role. It is never guessed.
    /// </summary>
    public const string CounterpartyUnresolved = "counterparty_unresolved";

    /// <summary>
    /// İP-17 K1b (#1189 7884027915 item 2): a reversal or correction waits until the journal it is linked to is InMikro, so
    /// Mikro never receives a reversal before its original.
    /// </summary>
    public const string OriginalNotInMikro = "original_not_in_mikro";

    /// <summary>
    /// İP-17 K1c (Sinan karar 2, seçenek kartı 20 Aralık 2026, NEEDS-SINAN #1189 7885362903): "Cari rolü belirsiz". A non-invoice
    /// journal posted from a source whose kind the active approved package cannot name, and on which no line carries the Cari
    /// role (neither its recorded rule nor the approved mapping in force when it was recorded): it never goes out without a
    /// Cari code. The only way out is the active approved package naming its kind; a re-evaluation then makes it Ready. The rule
    /// is the journal's recorded draft and the mapping is the version in force at recording, so a later rule or mapping does
    /// not change it (#K1c review A P3-1).
    /// </summary>
    public const string CounterpartyRoleUndetermined = "counterparty_role_undetermined";

    public static IReadOnlyList<string> All { get; } =
        [SourceKindUnclassified, OwnerUndefined, OwnerIsMikro, OwnerNotEffective, AccountPlanMissing, AccountUnmapped,
            CounterpartyCodeMissing, CounterpartyUnresolved, OriginalNotInMikro, CounterpartyRoleUndetermined];
}

/// <summary>
/// The source kind of a journal: the key of the owner table. Invoice journals are told apart by their frozen voucher's
/// document kind; a line-bound purpose (<c>purpose:line:version</c>) is its purpose; any other purpose is itself.
/// This is a fact of where the journal came from, not a policy: which kinds go to Mikro is the owner table's data.
/// </summary>
public static class AccountingMikroExportSourceKindsV1
{
    public const string SalesInvoice = "sales-invoice";
    public const string PurchaseInvoice = "purchase-invoice";
    public const int MaximumLength = 128;

    public static string? Classify(string postingPurpose, string? invoiceDocumentKind)
    {
        if (string.IsNullOrWhiteSpace(postingPurpose)) return null;
        if (postingPurpose == Contracts.AccountingSourceDocumentPostingPurposesV1.InvoiceSource)
        {
            return invoiceDocumentKind switch
            {
                Contracts.AccountingSourceDocumentKindsV1.SalesInvoice => SalesInvoice,
                Contracts.AccountingSourceDocumentKindsV1.PurchaseInvoice => PurchaseInvoice,
                _ => null,
            };
        }

        var colon = postingPurpose.IndexOf(':', StringComparison.Ordinal);
        var kind = colon < 0 ? postingPurpose : postingPurpose[..colon];
        return IsWellFormed(kind) ? kind : null;
    }

    public static bool IsWellFormed(string? kind) => kind is { Length: > 0 and <= MaximumLength }
        && kind == kind.Trim() && !kind.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == ':');
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetAccountingMikroExportOwnerRequestV1(
    [property: JsonRequired] string SourceKind,
    [property: JsonRequired] string Owner,
    [property: JsonRequired] DateOnly EffectiveFrom,
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingMikroExportRowRefV1(
    [property: JsonRequired] Guid JournalId,
    [property: JsonRequired] string ExpectedVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateAccountingMikroExportBatchRequestV1(
    [property: JsonRequired] Guid BatchId,
    [property: JsonRequired] IReadOnlyList<AccountingMikroExportRowRefV1> Rows);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingMikroExportNumberItemV1(
    [property: JsonRequired] Guid JournalId,
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string MikroVoucherNo);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordAccountingMikroExportNumbersRequestV1(
    [property: JsonRequired] IReadOnlyList<AccountingMikroExportNumberItemV1> Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CorrectAccountingMikroExportNumberRequestV1(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string MikroVoucherNo,
    [property: JsonRequired] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RejectAccountingMikroExportRowRequestV1(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReprepareAccountingMikroExportRowRequestV1(
    [property: JsonRequired] string ExpectedVersion);

/// <summary>İP-17 K1c: evaluate one open (Ready/Queued) row again with its current facts (expected row version).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReevaluateAccountingMikroExportRowRequestV1(
    [property: JsonRequired] string ExpectedVersion);

/// <summary>
/// İP-17 K1c (Sinan karar 7, orkestrasyon R18): who / which path completes a queued row's missing data. A fixed fact of the
/// typed queue reason, not a policy: the screen shows a link only where the shell publishes the path for the viewer.
/// </summary>
public static class AccountingMikroExportResolutionsV1
{
    /// <summary>The Cari's Mikro sales/purchase code is completed on the Cari card (Counterparty, company account).</summary>
    public const string CounterpartyCode = "counterparty-code";

    /// <summary>
    /// The accounting package process (no screen): a new approved package gives the account its Mikro plan code, or names the
    /// source kind of the journal's rule (<c>counterparty_role_undetermined</c>); prepared and activated by two people.
    /// </summary>
    public const string AccountPlan = "account-plan";

    /// <summary>The single owner of the source kind is set in the owner table (<c>accounting.mikro-export.owners.manage</c>).</summary>
    public const string OwnerTable = "owner-table";

    /// <summary>The event is kept in Mikro by decision: nothing to complete.</summary>
    public const string KeptInMikro = "kept-in-mikro";

    /// <summary>A reversal/correction waits for its linked journal to be InMikro.</summary>
    public const string WaitOriginal = "wait-original";

    /// <summary>
    /// No authorized path completes it today (an unnamed source kind, or a Cari that the journal's own recorded rule / the
    /// approved mapping in force when it was recorded cannot name). A later mapping is never applied to the past: the row waits
    /// with its reason.
    /// </summary>
    public const string None = "none";

    public static string? Of(string? queueReason) => queueReason switch
    {
        null => null,
        AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing => CounterpartyCode,
        AccountingMikroExportQueueReasonsV1.AccountUnmapped or AccountingMikroExportQueueReasonsV1.AccountPlanMissing
            or AccountingMikroExportQueueReasonsV1.CounterpartyRoleUndetermined => AccountPlan,
        AccountingMikroExportQueueReasonsV1.OwnerUndefined or AccountingMikroExportQueueReasonsV1.OwnerNotEffective => OwnerTable,
        AccountingMikroExportQueueReasonsV1.OwnerIsMikro => KeptInMikro,
        AccountingMikroExportQueueReasonsV1.OriginalNotInMikro => WaitOriginal,
        _ => None,
    };
}

/// <summary>
/// The source of the journal: its posting purpose, its source id and, for an invoice, the document. İP-17 K1d (Sinan S7,
/// KARARLAR.md "Ek ~17.47 UTC"): <see cref="SourceKind"/> is the kind the active approved package names for a non-invoice
/// journal's source (e.g. <c>finance.manual-receipt.recorded.v1</c>); null when the package names none, and always null for an
/// invoice journal (its document is <see cref="DocumentKind"/>).
/// </summary>
public sealed record AccountingMikroExportSourceRefV1(string PostingPurpose, Guid SourceId, string? DocumentKind, string? DocumentNo,
    string? SourceKind);

/// <summary>The Cari of the journal and the code role (sales / purchase) it goes out with.</summary>
public sealed record AccountingMikroExportPartyRefV1(Guid PartyId, string? Role);

/// <summary>
/// An account the reason is about: the lines without a Mikro plan code (<c>account_unmapped</c>) or the Cari lines. Code and
/// name come from the active approved Mikro plan; both are null when the plan has no row for the account (the missing data).
/// </summary>
public sealed record AccountingMikroExportAccountRefV1(Guid AccountId, string? Code, string? Name);

/// <summary>
/// İP-17 K1c: one export row with what is missing and who completes it. <see cref="PartyVisible"/> / <see cref="AccountsVisible"/>
/// are false when the viewer lacks <c>counterparty.parties.read</c> / <c>accounting.account-plan.read</c> (the details are then
/// left out, never guessed). Read only; nothing is evaluated or written.
/// </summary>
public sealed record AccountingMikroExportRowDetailV1(AccountingMikroExportRowViewV1 Row, string? Resolution,
    AccountingMikroExportSourceRefV1 Source, bool PartyVisible, AccountingMikroExportPartyRefV1? Party, bool AccountsVisible,
    IReadOnlyList<AccountingMikroExportAccountRefV1> Accounts);

public sealed record AccountingMikroExportRowDetailPageV1(IReadOnlyList<AccountingMikroExportRowDetailV1> Items, int? NextOffset);

public sealed record AccountingMikroExportOwnerViewV1(string SourceKind, string Owner, DateOnly EffectiveFrom, string Version,
    string UpdatedBy, DateTimeOffset UpdatedAtUtc, string Reason);

/// <summary>
/// The owner table and the source kinds already seen on export rows (ordinal order), so a mistyped kind in the owner table
/// is visible next to the kinds the journals really carry. <see cref="History"/> is every owner version (source kind, then
/// version order): a journal is owned by the highest version whose <c>effectiveFrom</c> is on or before its accounting
/// date (İP-17 K1b, #1189 7884027915 item 1). It lists facts, it chooses no owner.
/// </summary>
public sealed record AccountingMikroExportOwnerListV1(IReadOnlyList<AccountingMikroExportOwnerViewV1> Items,
    IReadOnlyList<string> ObservedSourceKinds, IReadOnlyList<AccountingMikroExportOwnerViewV1> History);

public sealed record AccountingMikroExportRowViewV1(Guid JournalId, string SourceKind, string JournalKind, Guid? LinkedJournalId,
    DateOnly AccountingDate, string Status, string? QueueReason, Guid? BatchId, string? MikroVoucherNo, string? RejectionReason,
    string Version, DateTimeOffset UpdatedAtUtc);

public sealed record AccountingMikroExportRowPageV1(IReadOnlyList<AccountingMikroExportRowViewV1> Items, int? NextOffset);

public sealed record AccountingMikroExportRowListV1(IReadOnlyList<AccountingMikroExportRowViewV1> Items);

/// <summary>
/// One preparation step. Open (Ready/Queued) rows are re-evaluated in journal id order after the request's
/// <c>afterJournalId</c> cursor; <see cref="NextAfterJournalId"/> is the cursor of the next step while the window was
/// full, null when the sweep reached the end. <see cref="HasMore"/> is true while new journals remain or the cursor is
/// set; a client repeats with <c>afterJournalId = NextAfterJournalId</c> until it is false (the new journals shrink by up
/// to <see cref="AccountingMikroExportRulesV1.PrepareBatchSize"/> per step and the cursor only moves forward).
/// </summary>
public sealed record AccountingMikroExportPrepareResultV1(int Created, int Ready, int Queued, int Reevaluated, bool HasMore,
    Guid? NextAfterJournalId);

/// <summary>One canonical voucher line. Amounts are functional-currency invariant decimal text; one side is "0".</summary>
public sealed record AccountingMikroExportCanonicalLineV1(int LineNumber, string AccountCode, string Debit, string Credit,
    string? CounterpartyMikroCode, string Description);

/// <summary>
/// One canonical voucher (header + lines). <see cref="VoucherKind"/> is the ERP journal kind (Original/Reversal/Correction);
/// the Mikro voucher type and the file layout belong to the format writer, not here.
/// </summary>
public sealed record AccountingMikroExportCanonicalEntryV1(Guid JournalId, string VoucherKind, Guid? LinkedJournalId,
    string SourceKind, DateOnly TransactionDate, DateOnly AccountingDate, string Description, string? SourceDocumentNo,
    Guid FunctionalCurrencyId, Guid? DocumentCurrencyId, string? ExchangeRate,
    IReadOnlyList<AccountingMikroExportCanonicalLineV1> Lines);

public sealed record AccountingMikroExportCanonicalDocumentV1(string ContractVersion, Guid CompanyId, Guid BatchId,
    IReadOnlyList<AccountingMikroExportCanonicalEntryV1> Entries);

public sealed record AccountingMikroExportBatchViewV1(Guid BatchId, string ContractVersion, string CanonicalSha256,
    int EntryCount, string CreatedBy, DateTimeOffset CreatedAtUtc, AccountingMikroExportCanonicalDocumentV1 Document);

/// <summary>A refusal of a Mikro export command (recorded under the key; 409 unless the code says otherwise).</summary>
public sealed class AccountingMikroExportRefusalException(string code, string? field = null) : Exception(code)
{
    public string Code { get; } = code;
    public string? Field { get; } = field;
}

/// <summary>One journal line as the export reads it: an account, one positive side, and whether it is the Cari line.</summary>
public sealed record AccountingMikroExportJournalLineV1(int LineNumber, Guid AccountId, decimal Debit, decimal Credit,
    bool IsCounterpartyLine);

/// <summary>
/// Everything the export needs about one posted journal and its source, read by the store. <see cref="LinkedInMikro"/> says
/// whether the journal a reversal/correction is linked to is InMikro (true for an original journal).
/// </summary>
public sealed record AccountingMikroExportJournalFactsV1(Guid CompanyId, Guid JournalId, int JournalKind, Guid? LinkedJournalId,
    string? SourceKind, DateOnly TransactionDate, DateOnly AccountingDate, Guid FunctionalCurrencyId, Guid? DocumentCurrencyId,
    string? ExchangeRate, string? SourceDocumentNo, Guid? PartyId, string? PartyRole,
    IReadOnlyList<AccountingMikroExportJournalLineV1> Lines, bool LinkedInMikro = true, bool SourceKindNamed = true);

/// <summary>The owner row as the evaluation reads it.</summary>
public sealed record AccountingMikroExportOwnerFactV1(AccountingMikroExportOwnerKindV1 Owner, DateOnly EffectiveFrom);

/// <summary>One owner version of a source kind (append-only history, İP-17 K1b).</summary>
public sealed record AccountingMikroExportOwnerVersionFactV1(long Version, AccountingMikroExportOwnerKindV1 Owner, DateOnly EffectiveFrom);

/// <summary>What one evaluation answered: Ready, or Queued with exactly one typed reason.</summary>
public sealed record AccountingMikroExportEvaluationV1(AccountingMikroExportRowStatusV1 Status, string? QueueReason);

/// <summary>
/// The pure rules of the Mikro export: evaluation (Ready or Queued with a typed reason), text checks, version text and the
/// canonical, format-independent document with its SHA-256. Deterministic: the same facts give the same bytes.
/// </summary>
public static class AccountingMikroExportRulesV1
{
    public const string ContractVersion = "accounting-mikro-export-canonical.v1";
    public const int MaximumReasonLength = 500;
    public const int MaximumMikroVoucherNoLength = 64;
    public const int MaximumBatchRows = 500;
    public const int PrepareBatchSize = 200;

    /// <summary>Open rows re-evaluated in one preparation step (keyset window; the cursor moves past them).</summary>
    public const int ReevaluationWindow = 1000;

    /// <summary>Parties one Cari code read carries; a larger set is read in parts of this size, never refused.</summary>
    public const int MaximumPartyCodeRead = 500;

    /// <summary>A technical bound on the reversal/correction chain walked back to its original journal.</summary>
    public const int MaximumLinkDepth = 64;

    /// <summary>The Cari role the counterparty code is taken from: sales documents use the sales code, purchase the purchase code.</summary>
    public const string SalesPartyRole = "sales";
    public const string PurchasePartyRole = "purchase";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static AccountingMikroExportEvaluationV1 Evaluate(AccountingMikroExportJournalFactsV1 facts,
        AccountingMikroExportOwnerFactV1? owner, Func<Guid, string?>? accountCode, string? counterpartyCode)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.SourceKind is null) return Queued(AccountingMikroExportQueueReasonsV1.SourceKindUnclassified);
        if (owner is null) return Queued(AccountingMikroExportQueueReasonsV1.OwnerUndefined);
        // The owner's effectiveFrom applies to both owners: before it no owner is in force for this journal.
        if (facts.AccountingDate < owner.EffectiveFrom) return Queued(AccountingMikroExportQueueReasonsV1.OwnerNotEffective);
        if (owner.Owner == AccountingMikroExportOwnerKindV1.Mikro) return Queued(AccountingMikroExportQueueReasonsV1.OwnerIsMikro);
        if (accountCode is null) return Queued(AccountingMikroExportQueueReasonsV1.AccountPlanMissing);
        if (facts.Lines.Count == 0 || facts.Lines.Any(line => string.IsNullOrWhiteSpace(accountCode(line.AccountId))))
            return Queued(AccountingMikroExportQueueReasonsV1.AccountUnmapped);
        if (facts.Lines.Any(line => line.IsCounterpartyLine))
        {
            if (facts.PartyId is null || facts.PartyRole is null) return Queued(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved);
            if (string.IsNullOrWhiteSpace(counterpartyCode)) return Queued(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing);
        }
        else if (facts.PartyId is not null)
        {
            // The source has a Cari but no line carries the Cari role (its rule names none): it never goes out codeless.
            return Queued(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved);
        }
        else if (!facts.SourceKindNamed)
        {
            // İP-17 K1c (Sinan karar 2): an unnamed source kind and no Cari-role line: the Cari role is undetermined.
            return Queued(AccountingMikroExportQueueReasonsV1.CounterpartyRoleUndetermined);
        }

        if (facts.LinkedJournalId is not null && !facts.LinkedInMikro) return Queued(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro);
        return new(AccountingMikroExportRowStatusV1.Ready, null);
    }

    /// <summary>
    /// The owner of a source kind on one accounting date (İP-17 K1b, #1189 7884027915 item 1): the highest owner version
    /// whose effectiveFrom is on or before the date. Setting an owner from a date therefore changes only the journals from
    /// that date on; earlier, not yet exported journals keep the owner that was in force for them (an Erp → Mikro change
    /// leaves the earlier journals going from the ERP). With no version in force on that date the earliest version is
    /// answered, so the evaluation says <c>owner_not_effective</c>; with no version at all, null (<c>owner_undefined</c>).
    /// </summary>
    public static AccountingMikroExportOwnerFactV1? OwnerOn(IEnumerable<AccountingMikroExportOwnerVersionFactV1> versions,
        DateOnly accountingDate)
    {
        ArgumentNullException.ThrowIfNull(versions);
        var all = versions.ToArray();
        if (all.Length == 0) return null;
        var inForce = all.Where(x => x.EffectiveFrom <= accountingDate).OrderByDescending(x => x.Version).FirstOrDefault()
            ?? all.OrderBy(x => x.EffectiveFrom).ThenByDescending(x => x.Version).First();
        return new(inForce.Owner, inForce.EffectiveFrom);
    }

    /// <summary>
    /// The year a Mikro voucher number is unique in (İP-17 K1b, #1189 7884027915 item 4): the calendar year of the journal's
    /// accounting date. The code base has no separate fiscal-year concept (periods are date ranges of any length), and a
    /// Mikro voucher series restarts with the calendar year, so the accounting date's year is the scope.
    /// </summary>
    public static int MikroVoucherYear(DateOnly accountingDate) => accountingDate.Year;

    private static AccountingMikroExportEvaluationV1 Queued(string reason) => new(AccountingMikroExportRowStatusV1.Queued, reason);

    /// <summary>A reason / note: trimmed, 1..500 characters, no control characters.</summary>
    public static bool IsValidReason(string? text) => text is not null && text.Trim() is { Length: > 0 and <= MaximumReasonLength } trimmed
        && !trimmed.Any(char.IsControl);

    /// <summary>A Mikro voucher number as typed: trimmed, 1..64 characters, no control characters. Stored exactly.</summary>
    public static bool IsValidMikroVoucherNo(string? number) => number is { Length: > 0 and <= MaximumMikroVoucherNoLength }
        && number == number.Trim() && !number.Any(char.IsControl);

    /// <summary>Canonical positive int64 text ("0" only where <paramref name="allowZero"/>).</summary>
    public static bool TryParseVersion(string? text, bool allowZero, out long version)
    {
        version = 0;
        return text is { Length: > 0 and <= 19 }
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version)
            && version.ToString(CultureInfo.InvariantCulture) == text
            && (version > 0 || allowZero && version == 0);
    }

    public static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);

    public static string Amount(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    public static string JournalKindName(int kind) => kind switch
    {
        1 => "Original",
        2 => "Reversal",
        3 => "Correction",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// The canonical entry of one Ready journal. Every account must have a Mikro plan code and a Cari line a Cari code
    /// (the evaluation already said Ready); otherwise it throws <see cref="AccountingMikroExportRefusalException"/>.
    /// </summary>
    public static AccountingMikroExportCanonicalEntryV1 Entry(AccountingMikroExportJournalFactsV1 facts,
        Func<Guid, string?> accountCode, string? counterpartyCode)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(accountCode);
        if (facts.SourceKind is null) throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.RowNotReady);
        var kind = JournalKindName(facts.JournalKind);
        var description = Description(facts.SourceKind, kind, facts.SourceDocumentNo, facts.JournalId);
        var lines = facts.Lines.OrderBy(line => line.LineNumber).Select(line =>
        {
            var code = accountCode(line.AccountId);
            if (string.IsNullOrWhiteSpace(code)) throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.RowNotReady);
            string? party = null;
            if (line.IsCounterpartyLine)
            {
                party = facts.PartyId is null || facts.PartyRole is null || string.IsNullOrWhiteSpace(counterpartyCode)
                    ? throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.RowNotReady)
                    : counterpartyCode;
            }

            return new AccountingMikroExportCanonicalLineV1(line.LineNumber, code, Amount(line.Debit), Amount(line.Credit), party,
                description);
        }).ToArray();
        return new AccountingMikroExportCanonicalEntryV1(facts.JournalId, kind, facts.LinkedJournalId, facts.SourceKind,
            facts.TransactionDate, facts.AccountingDate, description, facts.SourceDocumentNo, facts.FunctionalCurrencyId,
            facts.DocumentCurrencyId, facts.ExchangeRate, lines);
    }

    /// <summary>A technical, deterministic description; the Turkish text and its layout are the format writer's (NEEDS-SINAN).</summary>
    public static string Description(string sourceKind, string voucherKind, string? sourceDocumentNo, Guid journalId) =>
        string.Join(' ', new[] { "ERP", sourceKind, sourceDocumentNo ?? journalId.ToString("D") }
            .Concat(voucherKind == "Original" ? [] : [voucherKind]));

    /// <summary>The canonical document: entries ordered by accounting date then journal id; serialized deterministically.</summary>
    public static AccountingMikroExportCanonicalDocumentV1 Document(Guid companyId, Guid batchId,
        IEnumerable<AccountingMikroExportCanonicalEntryV1> entries) =>
        new(ContractVersion, companyId, batchId, [.. entries.OrderBy(entry => entry.AccountingDate).ThenBy(entry => entry.JournalId)]);

    public static string CanonicalJson(AccountingMikroExportCanonicalDocumentV1 document) => JsonSerializer.Serialize(document, Json);

    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// The flat column ids a tabular writer (the Reporting CSV/XLSX writers' shape: column ids + string rows) receives; the
    /// header is repeated on every line. The Mikro layout itself comes with the format slice.
    /// </summary>
    public static IReadOnlyList<string> FlatColumns { get; } =
    [
        "journalId", "voucherKind", "linkedJournalId", "sourceKind", "transactionDate", "accountingDate", "sourceDocumentNo",
        "functionalCurrencyId", "documentCurrencyId", "exchangeRate", "lineNumber", "accountCode", "debit", "credit",
        "counterpartyMikroCode", "description",
    ];

    public static IReadOnlyList<IReadOnlyList<string?>> FlatRows(AccountingMikroExportCanonicalDocumentV1 document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. document.Entries.SelectMany(entry => entry.Lines.Select(line => (IReadOnlyList<string?>)
        [
            entry.JournalId.ToString("D"), entry.VoucherKind, entry.LinkedJournalId?.ToString("D"), entry.SourceKind,
            entry.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            entry.AccountingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), entry.SourceDocumentNo,
            entry.FunctionalCurrencyId.ToString("D"), entry.DocumentCurrencyId?.ToString("D"), entry.ExchangeRate,
            line.LineNumber.ToString(CultureInfo.InvariantCulture), line.AccountCode, line.Debit, line.Credit,
            line.CounterpartyMikroCode, line.Description,
        ]))];
    }

    /// <summary>The allowed state steps. Ready↔Queued come only from an evaluation; Rejected goes back only by re-prepare.</summary>
    public static bool CanMove(AccountingMikroExportRowStatusV1 from, AccountingMikroExportRowStatusV1 to) => (from, to) switch
    {
        (AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRowStatusV1.Queued) => true,
        (AccountingMikroExportRowStatusV1.Queued, AccountingMikroExportRowStatusV1.Ready) => true,
        (AccountingMikroExportRowStatusV1.Queued, AccountingMikroExportRowStatusV1.Queued) => true,
        (AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRowStatusV1.InFile) => true,
        (AccountingMikroExportRowStatusV1.InFile, AccountingMikroExportRowStatusV1.InMikro) => true,
        (AccountingMikroExportRowStatusV1.InMikro, AccountingMikroExportRowStatusV1.InMikro) => true,
        (AccountingMikroExportRowStatusV1.InFile, AccountingMikroExportRowStatusV1.Rejected) => true,
        (AccountingMikroExportRowStatusV1.Rejected, AccountingMikroExportRowStatusV1.Ready) => true,
        (AccountingMikroExportRowStatusV1.Rejected, AccountingMikroExportRowStatusV1.Queued) => true,
        _ => false,
    };
}

/// <summary>
/// The Cari's Mikro codes for the export (KIM-D92): sales documents go out with the account's Mikro sales code, purchase
/// documents with its Mikro purchase code. Declared by Accounting, implemented by the host over the Counterparty owner.
/// It carries no authority of its own and answers <c>Unavailable</c> (fail-closed) rather than a guessed empty code. A
/// caller sends at most <see cref="AccountingMikroExportRulesV1.MaximumPartyCodeRead"/> parties per read; a larger set is
/// a capacity answer (<c>Unavailable</c>), never <c>Denied</c>.
/// </summary>
public interface IAccountingMikroPartyCodeSourceV1
{
    Task<AccountingMikroPartyCodeAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds,
        CancellationToken cancellationToken = default);
}

public enum AccountingMikroPartyCodeOutcomeV1
{
    Unavailable = 0,
    Denied = 1,
    Found = 2,
}

/// <summary>Per party: its codes in this company (null when empty or when the party has no account here).</summary>
public sealed record AccountingMikroPartyCodeV1(Guid PartyId, string? SalesCode, string? PurchaseCode);

public sealed record AccountingMikroPartyCodeAnswerV1(AccountingMikroPartyCodeOutcomeV1 Outcome,
    IReadOnlyList<AccountingMikroPartyCodeV1> Items);

/// <summary>
/// İP-17 K1b (#1189 7884027915 item 3): the Cari of a non-invoice journal's source document, read through the source owner's
/// authorized contract (never its tables). Per source id: the party, or null when the source kind has no party contract or
/// the source is not found (the row is queued <c>counterparty_unresolved</c>, never guessed). Denied / Unavailable refuse the
/// whole command (fail-closed), as the Cari code read does.
/// </summary>
public interface IAccountingMikroSourcePartyReaderV1
{
    Task<AccountingMikroSourcePartyAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> sourceIds,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// One source document's party (null: not recognized through a contract). <paramref name="KindNamed"/> is false when the active
/// approved package cannot name the source's kind (İP-17 K1c, Sinan karar 2: such a journal without a Cari-role line waits as
/// <c>counterparty_role_undetermined</c>).
/// </summary>
public sealed record AccountingMikroSourcePartyV1(Guid SourceId, Guid? PartyId, bool KindNamed = true, string? Kind = null);

public sealed record AccountingMikroSourcePartyAnswerV1(AccountingMikroPartyCodeOutcomeV1 Outcome,
    IReadOnlyList<AccountingMikroSourcePartyV1> Items);

/// <summary>
/// A reader that recognizes no source: every Cari line of a non-invoice journal is queued unresolved, and a rule-posted journal
/// without a Cari line is queued <c>counterparty_role_undetermined</c> (no kind is named).
/// </summary>
public sealed class UnrecognizedAccountingMikroSourcePartyReaderV1 : IAccountingMikroSourcePartyReaderV1
{
    public Task<AccountingMikroSourcePartyAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> sourceIds,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AccountingMikroSourcePartyAnswerV1(AccountingMikroPartyCodeOutcomeV1.Found,
            [.. sourceIds.Distinct().Select(id => new AccountingMikroSourcePartyV1(id, null, KindNamed: false))]));
}

/// <summary>The default until a host registers the real source: every read is unavailable (fail-closed).</summary>
public sealed class UnavailableAccountingMikroPartyCodeSourceV1 : IAccountingMikroPartyCodeSourceV1
{
    public Task<AccountingMikroPartyCodeAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AccountingMikroPartyCodeAnswerV1(AccountingMikroPartyCodeOutcomeV1.Unavailable, []));
}

/// <summary>
/// The Accounting-owned store of the Mikro export. Every write is one serializable transaction with its command record
/// (ADR-011) and audit events; a replay answers the stored result. Refusals are thrown as
/// <see cref="AccountingMikroExportRefusalException"/> or <see cref="AccountingVersionConflictException"/>.
/// </summary>
public interface IAccountingMikroExportStoreV1
{
    Task<AccountingMikroExportOwnerListV1> ListOwnersAsync(Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingMikroExportRowPageV1> ListRowsAsync(AccountingMikroExportRowStatusV1? status, int offset,
        Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingMikroExportBatchViewV1?> ReadBatchAsync(Guid batchId, Func<CancellationToken, Task> fence,
        CancellationToken token = default);

    /// <summary>İP-17 K1c: a page of rows (one status, or one journal) with their missing-data details.</summary>
    Task<AccountingMikroExportRowDetailPageV1> ListRowDetailsAsync(AccountingMikroExportRowStatusV1? status, Guid? journalId, int offset,
        bool includeParty, bool includeAccounts, Func<CancellationToken, Task> fence, CancellationToken token = default);

    /// <summary>İP-17 K1c: evaluates one open (Ready/Queued) row again; an unchanged evaluation steps no version.</summary>
    Task<AccountingApiResult<AccountingMikroExportRowViewV1>> ReevaluateAsync(Guid journalId,
        ReevaluateAccountingMikroExportRowRequestV1 request, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default);

    Task<AccountingApiResult<AccountingMikroExportOwnerViewV1>> SetOwnerAsync(SetAccountingMikroExportOwnerRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingApiResult<AccountingMikroExportPrepareResultV1>> PrepareAsync(Guid? afterJournalId, string payloadJson,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingApiResult<AccountingMikroExportBatchViewV1>> CreateBatchAsync(CreateAccountingMikroExportBatchRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingApiResult<AccountingMikroExportRowListV1>> RecordNumbersAsync(RecordAccountingMikroExportNumbersRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingApiResult<AccountingMikroExportRowViewV1>> CorrectNumberAsync(Guid journalId,
        CorrectAccountingMikroExportNumberRequestV1 request, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingApiResult<AccountingMikroExportRowViewV1>> RejectAsync(Guid journalId, RejectAccountingMikroExportRowRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<AccountingApiResult<AccountingMikroExportRowViewV1>> ReprepareAsync(Guid journalId,
        ReprepareAccountingMikroExportRowRequestV1 request, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default);

    /// <summary>
    /// Records a terminal refusal under (command, key) in its own transaction. When the key is already recorded (a racing
    /// attempt), the stored answer is returned instead and nothing new is written; null means this refusal was recorded.
    /// </summary>
    /// <summary>The stored answer under (command, key), if any: a racing attempt's loser answers the winner's result.</summary>
    Task<AccountingMikroExportStoredAnswerV1?> FindStoredAsync(string commandName, AccountingCommandMetadata metadata,
        CancellationToken token = default);

    Task<AccountingMikroExportStoredAnswerV1?> RecordRefusalAsync(string commandName, string payloadJson, string resultJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default);
}

/// <summary>A stored command answer: who sent it, its canonical payload hash, the result JSON and the first correlation.</summary>
public sealed record AccountingMikroExportStoredAnswerV1(string ActorId, string PayloadHash, string ResultJson, string CorrelationId);

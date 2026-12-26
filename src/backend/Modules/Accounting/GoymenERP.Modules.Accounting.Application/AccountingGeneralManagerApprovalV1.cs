using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>Where a General Manager step stands (FNS-D238). Stored as its integer.</summary>
public enum AccountingGeneralManagerStepStatusV1
{
    Awaiting = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// The facts one General Manager requirement was decided from, kept with the step so the decision can be re-read later:
/// the company's TL limit and its Settings version (null / 0 = none recorded), whether the journal is in TRY, the journal's
/// total debit in its own currency and the answer of <see cref="SettingsAccountingJournalGmApprovalRuleV1"/>.
/// <see cref="AlwaysReason"/> names why the General Manager is required whatever the amount (FNS-D260/FNS-D264), or null
/// when only the amount and currency rule answered.
/// </summary>
public sealed record AccountingGeneralManagerRequirementV1(
    decimal? LimitTl,
    long LimitVersion,
    bool JournalIsTurkishLira,
    decimal TotalDebit,
    bool Required,
    AccountingAlwaysGeneralManagerReasonV1? AlwaysReason = null)
{
    /// <summary>FNS-D260: required because the journal's posting purpose is in the always-General-Manager set.</summary>
    public bool RequiredByPostingPurpose => AlwaysReason == AccountingAlwaysGeneralManagerReasonV1.PostingPurpose;
}

/// <summary>
/// FNS-D264: why a journal needs the General Manager whatever its amount. Stored nowhere (it is re-derived from the journal's
/// facts at each approval); it names the reason in audits and tests.
/// </summary>
public enum AccountingAlwaysGeneralManagerReasonV1
{
    /// <summary>FNS-D260: the posting purpose is in <see cref="AccountingAlwaysGeneralManagerPurposesV1.Purposes"/>.</summary>
    PostingPurpose = 1,

    /// <summary>FNS-D264 A1: a reversal a person proposed without its source document being cancelled.</summary>
    ManualReversal = 2,

    /// <summary>FNS-D264 A4: a free (manual) journal with no supporting document.</summary>
    ManualJournalWithoutSupportingDocument = 3,

    /// <summary>FNS-D264 A2: the journal goes into a period that was closed and then reopened.</summary>
    ReopenedPeriod = 4,
}

/// <summary>
/// FNS-D264: what kind of journal the General Manager rule is asked about. <see cref="Other"/> keeps the amount and currency
/// rule (plus the posting-purpose set); the other kinds are the FNS-D264 "always General Manager" journals. The caller
/// derives the kind from stored facts, never from the request.
/// </summary>
public enum AccountingGeneralManagerJournalKindV1
{
    /// <summary>Every other journal, among them the FNS-D264 B kinds: the automatic reversal of an invoice cancellation or of
    /// a Finance rejection and the virman journal (only the amount limit and their own approvals apply).</summary>
    Other = 0,

    /// <summary>A reversal proposal no Finance rejection names and whose source journal's document is not cancelled.</summary>
    ManualReversal = 1,

    /// <summary>A manual normal draft (no Finance source behind it) that carries no supporting document.</summary>
    ManualJournalWithoutSupportingDocument = 2,
}

/// <summary>
/// FNS-D260 extension point: the journal posting purposes that ALWAYS need the General Manager, whatever the amount or currency.
/// To add one, add a line inside <see cref="Purposes"/>.
/// The purpose is the journal's <c>PostingPurpose</c>; the draft must also be in the General Manager scope of its path (for a
/// normal draft: <c>AccountingStore.NormalDraftRequiresGeneralManagerScope</c>).
/// </summary>
public static class AccountingAlwaysGeneralManagerPurposesV1
{
    public static readonly IReadOnlySet<string> Purposes = new HashSet<string>(StringComparer.Ordinal)
    {
        // K-114: the opening journal, with or without a supporting document and below the amount limit too.
        AccountingOpeningJournalV1.PostingPurpose,
    };

    /// <summary>
    /// FNS-D260/FNS-D264: the ONE place that decides whether a journal always needs the General Manager, and why: a posting
    /// purpose in <paramref name="alwaysPurposes"/> (normally <see cref="Purposes"/>) or a journal kind that FNS-D264 names.
    /// Null = no such reason; the amount and currency rule alone decides.
    /// </summary>
    public static AccountingAlwaysGeneralManagerReasonV1? Reason(string? postingPurpose, AccountingGeneralManagerJournalKindV1 kind,
        IReadOnlySet<string> alwaysPurposes)
    {
        ArgumentNullException.ThrowIfNull(alwaysPurposes);
        if (postingPurpose is not null && alwaysPurposes.Contains(postingPurpose)) return AccountingAlwaysGeneralManagerReasonV1.PostingPurpose;
        return kind switch
        {
            AccountingGeneralManagerJournalKindV1.Other => null,
            AccountingGeneralManagerJournalKindV1.ManualReversal => AccountingAlwaysGeneralManagerReasonV1.ManualReversal,
            AccountingGeneralManagerJournalKindV1.ManualJournalWithoutSupportingDocument =>
                AccountingAlwaysGeneralManagerReasonV1.ManualJournalWithoutSupportingDocument,
            _ => throw new AccountingGeneralManagerRuleUnavailableException("Fiş türü tanınmıyor."),
        };
    }
}

/// <summary>
/// FNS-D136/FNS-D238: the one reusable place where Accounting asks whether a journal needs the General Manager and who may
/// give that approval. It never compares amounts itself: the comparison is
/// <see cref="SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager"/> (S26.1 no limit → required, S26.2
/// strictly greater → required, S26.3 not TRY → required, no exchange rate read). Used by the Finance-rejection reversal
/// approval (S26b); the manual normal draft, the general reversal and the virman journal paths (S26c; no other normal draft)
/// call the same methods (and the Infrastructure <c>AccountingGeneralManagerRequirementReaderV1</c> that feeds them).
/// </summary>
public static class AccountingGeneralManagerApprovalPolicyV1
{
    /// <summary>The Settings currency code that marks Turkish lira (resolved per company from the currency candidates).</summary>
    public const string TurkishLiraCode = "TRY";

    /// <summary>Builds the requirement for one journal from the Settings limit read for <paramref name="companyId"/>.</summary>
    public static AccountingGeneralManagerRequirementV1 Evaluate(Guid companyId, SettingsAccountingJournalGmApprovalLimitV1 limit,
        bool journalIsTurkishLira, decimal totalDebit) =>
        Evaluate(companyId, limit, journalIsTurkishLira, totalDebit, null, AccountingAlwaysGeneralManagerPurposesV1.Purposes);

    /// <summary>
    /// The same requirement for a journal of <paramref name="postingPurpose"/>: a purpose in <paramref name="alwaysPurposes"/>
    /// (normally <see cref="AccountingAlwaysGeneralManagerPurposesV1.Purposes"/>) always needs the General Manager
    /// (<see cref="AccountingGeneralManagerRequirementV1.RequiredByPostingPurpose"/>); any other keeps the amount and currency rule.
    /// The limit is still read and validated, so an unreadable rule stays fail-closed.
    /// </summary>
    public static AccountingGeneralManagerRequirementV1 Evaluate(Guid companyId, SettingsAccountingJournalGmApprovalLimitV1 limit,
        bool journalIsTurkishLira, decimal totalDebit, string? postingPurpose, IReadOnlySet<string> alwaysPurposes) =>
        Evaluate(companyId, limit, journalIsTurkishLira, totalDebit, postingPurpose, AccountingGeneralManagerJournalKindV1.Other,
            alwaysPurposes);

    /// <summary>
    /// FNS-D264: the same requirement for a journal of <paramref name="kind"/>: a kind or purpose that
    /// <see cref="AccountingAlwaysGeneralManagerPurposesV1.Reason"/> names always needs the General Manager (the reason is
    /// kept in <see cref="AccountingGeneralManagerRequirementV1.AlwaysReason"/>); any other keeps the amount and currency rule.
    /// </summary>
    public static AccountingGeneralManagerRequirementV1 Evaluate(Guid companyId, SettingsAccountingJournalGmApprovalLimitV1 limit,
        bool journalIsTurkishLira, decimal totalDebit, string? postingPurpose, AccountingGeneralManagerJournalKindV1 kind,
        IReadOnlySet<string> alwaysPurposes)
    {
        ArgumentNullException.ThrowIfNull(alwaysPurposes);
        if (companyId == Guid.Empty || limit is null || limit.CompanyId != companyId || limit.Version < 0
            || (limit.LimitTl is null) != (limit.Version == 0)
            || (limit.LimitTl is { } recorded && !SettingsAccountingJournalGmApprovalRuleV1.IsValidLimit(recorded))
            || totalDebit < 0m)
        {
            throw new AccountingGeneralManagerRuleUnavailableException("Genel Müdür onay limiti okunamadı veya geçersiz.");
        }

        var always = AccountingAlwaysGeneralManagerPurposesV1.Reason(postingPurpose, kind, alwaysPurposes);
        return new AccountingGeneralManagerRequirementV1(limit.LimitTl, limit.Version, journalIsTurkishLira, totalDebit,
            always is not null
            || SettingsAccountingJournalGmApprovalRuleV1.RequiresGeneralManager(limit.LimitTl, journalIsTurkishLira, totalDebit),
            always);
    }

    /// <summary>
    /// Whether <paramref name="currencyId"/> is the company's TRY: the candidate list must be well formed and carry exactly one
    /// TRY candidate, otherwise the rule is unavailable (fail-closed; nothing is guessed).
    /// </summary>
    public static bool IsTurkishLira(IReadOnlyList<MoneyCurrencyCandidateV1>? candidates, Guid currencyId)
    {
        IReadOnlyList<MoneyCurrencyCandidateV1> wellFormed;
        try
        {
            wellFormed = MoneyCurrencyCandidatesV1.EnsureWellFormed(candidates);
        }
        catch (SettingsPrerequisiteException exception)
        {
            throw new AccountingGeneralManagerRuleUnavailableException("Para birimi adayları okunamadı.", exception);
        }

        var lira = wellFormed.Where(candidate => candidate.Code == TurkishLiraCode).ToArray();
        if (lira.Length != 1 || currencyId == Guid.Empty)
        {
            throw new AccountingGeneralManagerRuleUnavailableException("Şirketin tek bir TL para birimi yok.");
        }

        return lira[0].CurrencyId == currencyId;
    }

    /// <summary>The total debit of a journal's lines (each non-negative), in the journal's own currency.</summary>
    public static decimal TotalDebit(IEnumerable<decimal> debits)
    {
        ArgumentNullException.ThrowIfNull(debits);
        var total = 0m;
        foreach (var debit in debits)
        {
            if (debit < 0m) throw new AccountingGeneralManagerRuleUnavailableException("Fiş satırında negatif borç var.");
            total = checked(total + debit);
        }

        return total;
    }

    /// <summary>
    /// The General Manager is a different person from everyone named in <paramref name="excluded"/> (the preparer/proposer,
    /// the first approver and any decision-specific actors such as the Finance rejecter and recorder, FNS-D237/FNS-D238).
    /// </summary>
    public static bool MayDecide(Guid generalManagerId, IEnumerable<Guid> excluded)
    {
        ArgumentNullException.ThrowIfNull(excluded);
        return generalManagerId != Guid.Empty && !excluded.Contains(generalManagerId);
    }
}

/// <summary>The General Manager rule could not be answered (Settings unreadable, no single TRY, malformed facts): fail-closed.</summary>
public sealed class AccountingGeneralManagerRuleUnavailableException(string message, Exception? inner = null)
    : InvalidOperationException(message, inner);

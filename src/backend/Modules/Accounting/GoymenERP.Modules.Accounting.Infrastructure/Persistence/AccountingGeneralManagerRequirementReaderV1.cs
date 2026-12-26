using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D136/FNS-D238: reads the facts the General Manager rule needs for one journal and answers it through
/// <see cref="AccountingGeneralManagerApprovalPolicyV1"/> (which calls the Settings rule). Reusable by every Accounting
/// approval that must ask the same question: <see cref="EvaluateJournalAsync"/> for a posted journal (S26b reversal of a
/// Finance-rejected journal: the reversal mirrors it, so its total debit is the source journal's), and
/// <see cref="EvaluateAsync"/> for a journal not yet posted whose currency and debit lines the caller holds (S26c: manual
/// normal drafts, general reversals, the virman journal). Any unreadable or malformed input is
/// <see cref="AccountingGeneralManagerRuleUnavailableException"/> (fail-closed); a missing port is unavailable, never
/// "no General Manager needed".
/// </summary>
public sealed class AccountingGeneralManagerRequirementReaderV1
{
    private readonly AccountingDbContext dbContext;
    private readonly ISettingsAccountingJournalGmApprovalLimitProviderV1? limits;
    private readonly ISettingsMoneyCandidateReader? currencies;
    private readonly IReadOnlySet<string> alwaysPurposes;

    public AccountingGeneralManagerRequirementReaderV1(AccountingDbContext dbContext,
        ISettingsAccountingJournalGmApprovalLimitProviderV1? limits, ISettingsMoneyCandidateReader? currencies)
        : this(dbContext, limits, currencies, AccountingAlwaysGeneralManagerPurposesV1.Purposes)
    {
    }

    /// <summary>The same reader with another always-General-Manager purpose set (tests only; production uses the shared set).</summary>
    internal AccountingGeneralManagerRequirementReaderV1(AccountingDbContext dbContext,
        ISettingsAccountingJournalGmApprovalLimitProviderV1? limits, ISettingsMoneyCandidateReader? currencies,
        IReadOnlySet<string> alwaysPurposes)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(alwaysPurposes);
        this.dbContext = dbContext;
        this.limits = limits;
        this.currencies = currencies;
        this.alwaysPurposes = alwaysPurposes;
    }

    /// <summary>The requirement for a journal in <paramref name="currencyId"/> whose debits total <paramref name="totalDebit"/>.</summary>
    public Task<AccountingGeneralManagerRequirementV1> EvaluateAsync(Guid companyId, Guid currencyId, decimal totalDebit,
        CancellationToken cancellationToken = default) =>
        EvaluateAsync(companyId, currencyId, totalDebit, null, cancellationToken);

    /// <summary>
    /// The requirement for a journal of <paramref name="postingPurpose"/>: a purpose in the always-General-Manager set needs the
    /// General Manager whatever the amount; any other gets the amount and currency rule.
    /// </summary>
    public Task<AccountingGeneralManagerRequirementV1> EvaluateAsync(Guid companyId, Guid currencyId, decimal totalDebit,
        string? postingPurpose, CancellationToken cancellationToken = default) =>
        EvaluateAsync(companyId, currencyId, totalDebit, postingPurpose, AccountingGeneralManagerJournalKindV1.Other, cancellationToken);

    /// <summary>
    /// FNS-D264: the requirement for a journal of <paramref name="kind"/> (derived by the caller from stored facts): an
    /// always-General-Manager kind or purpose needs the General Manager whatever the amount; any other gets the amount rule.
    /// </summary>
    public async Task<AccountingGeneralManagerRequirementV1> EvaluateAsync(Guid companyId, Guid currencyId, decimal totalDebit,
        string? postingPurpose, AccountingGeneralManagerJournalKindV1 kind, CancellationToken cancellationToken = default)
    {
        if (limits is null || currencies is null)
            throw new AccountingGeneralManagerRuleUnavailableException("Genel Müdür onay kuralının Ayarlar bağlantısı yok.");
        SettingsAccountingJournalGmApprovalLimitV1 limit;
        IReadOnlyList<MoneyCurrencyCandidateV1> candidates;
        try
        {
            limit = await limits.GetJournalGmApprovalLimitAsync(companyId, cancellationToken);
            candidates = await currencies.GetMoneyCurrencyCandidatesAsync(cancellationToken);
        }
        catch (SettingsPrerequisiteException exception)
        {
            throw new AccountingGeneralManagerRuleUnavailableException("Genel Müdür onay limiti veya para birimi okunamadı.", exception);
        }

        var isTurkishLira = AccountingGeneralManagerApprovalPolicyV1.IsTurkishLira(candidates, currencyId);
        return AccountingGeneralManagerApprovalPolicyV1.Evaluate(companyId, limit, isTurkishLira, totalDebit, postingPurpose, kind,
            alwaysPurposes);
    }

    /// <summary>The requirement for the stored journal <paramref name="journalId"/> of the company (its currency, its lines' debits).</summary>
    public Task<AccountingGeneralManagerRequirementV1> EvaluateJournalAsync(Guid companyId, Guid journalId,
        CancellationToken cancellationToken = default) =>
        EvaluateJournalAsync(companyId, journalId, AccountingGeneralManagerJournalKindV1.Other, cancellationToken);

    /// <summary>
    /// FNS-D264: the requirement for the stored journal <paramref name="journalId"/> asked as <paramref name="kind"/> (a
    /// reversal proposal asks about its source journal's facts; the kind says whether the reversal is a manual one).
    /// </summary>
    public async Task<AccountingGeneralManagerRequirementV1> EvaluateJournalAsync(Guid companyId, Guid journalId,
        AccountingGeneralManagerJournalKindV1 kind, CancellationToken cancellationToken = default)
    {
        var journal = await dbContext.Journals.AsNoTracking().Where(row => row.Id == journalId)
            .Select(row => new { row.CompanyId, row.CurrencyId, row.PostingPurpose }).SingleOrDefaultAsync(cancellationToken);
        if (journal is null || journal.CompanyId != companyId)
            throw new AccountingGeneralManagerRuleUnavailableException("Genel Müdür onayı için fiş okunamadı.");
        var debits = await dbContext.JournalLines.AsNoTracking().Where(line => line.JournalId == journalId)
            .Select(line => line.Debit).ToListAsync(cancellationToken);
        if (debits.Count == 0)
            throw new AccountingGeneralManagerRuleUnavailableException("Genel Müdür onayı için fiş satırı yok.");
        return await EvaluateAsync(companyId, journal.CurrencyId,
            AccountingGeneralManagerApprovalPolicyV1.TotalDebit(debits), journal.PostingPurpose, kind, cancellationToken);
    }
}

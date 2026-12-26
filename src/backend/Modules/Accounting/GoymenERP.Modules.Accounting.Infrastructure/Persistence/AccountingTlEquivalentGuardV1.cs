using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// kural, the one shared check for every writer of a journal: a journal that is not in TL is refused unless every line states its rate
/// in the journal's own currency. The rule is the existing FNS-D259/FNS-D267 one (<see cref="AccountingSourceVoucherRulesV1.HasTlEquivalent"/>);
/// it never reads, completes or changes a rate. Call it before the first row is added: a refusal must write nothing.
/// </summary>
internal static class AccountingTlEquivalentGuardV1
{
    /// <param name="currencyId">The currency the journal would be stored in.</param>
    /// <param name="foreign">The foreign part of each line in line order; null when the writer has none.</param>
    /// <exception cref="AccountingStoreException"><see cref="AccountingStoreCodes.TlEquivalentMissing"/>.</exception>
    public static void Require(Guid currencyId, IReadOnlyList<AccountingForeignAmountV1?>? foreign)
    {
        if (!AccountingSourceVoucherRulesV1.HasTlEquivalent(currencyId, SettingsCurrencyIdentitiesV1.TurkishLira, exchangeRate: null, foreign))
            throw new AccountingStoreException(AccountingStoreCodes.TlEquivalentMissing,
                "Dövizli fişin her satırında geçerli kur ve TL karşılığı yok; hiçbir şey kaydedilmedi. "
                + "Fişi hazırlayan, kuru ve TL karşılığını belirterek fişi yeniden hazırlamalıdır.");
    }

    /// <summary>
    /// The TL amount of a line with a foreign part is that part's amount × rate, rounded once to kuruş; tolerance 0, line by line. A
    /// reversal mirrors its original and is never refused for the original's figures. An opening line may sum several items rounded one by
    /// one, which only the opening gate can judge; it has done so in the same transaction (<see cref="AccountingOpeningForeignItemComparisonV1"/>).
    /// </summary>
    /// <exception cref="AccountingStoreException"><see cref="AccountingStoreCodes.TlEquivalentMissing"/>.</exception>
    public static void RequireLineAmounts(Journal journal, IReadOnlyList<AccountingForeignAmountV1?>? foreign)
    {
        if (foreign is null || journal.Kind == JournalKind.Reversal || AccountingOpeningJournalV1.IsOpeningPurpose(journal.Source.PostingPurpose)) return;
        for (var index = 0; index < journal.Lines.Count; index++)
        {
            if (foreign[index] is { } part && !part.Gives(journal.Lines[index].Debit + journal.Lines[index].Credit))
                throw new AccountingStoreException(AccountingStoreCodes.TlEquivalentMissing,
                    $"Fişin {index + 1}. satırında TL tutarı, döviz tutarı × kur ile aynı değil; hiçbir şey kaydedilmedi. "
                    + "Fişi hazırlayan, kuru ve TL karşılığını düzelterek fişi yeniden hazırlamalıdır.");
        }
    }
}

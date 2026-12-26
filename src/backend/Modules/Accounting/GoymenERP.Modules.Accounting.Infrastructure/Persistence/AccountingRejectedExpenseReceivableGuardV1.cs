using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <inheritdoc cref="IAccountingRejectedExpenseReceivableGuardV1"/>
internal sealed class AccountingRejectedExpenseReceivableGuardV1(AccountingDbContext db, ICompanyContext company) : IAccountingRejectedExpenseReceivableGuardV1
{
    public async Task<bool> IsClosedByReceivableAsync(Guid companyId, Guid journalId, CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != companyId)
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Şirket bağlamı değişti.");
        return await IsClosedAsync(db, companyId, journalId, cancellationToken);
    }

    /// <summary>The same question for the reversal commands of <see cref="AccountingStore"/>, which own the transaction.</summary>
    internal static async Task<bool> IsClosedAsync(AccountingDbContext db, Guid companyId, Guid journalId, CancellationToken cancellationToken)
    {
        var payment = await db.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(draft => draft.JournalId == journalId && draft.DocumentKind == AccountingSourceDocumentKindsV1.ExpenseClaimPayment)
            .Select(draft => (Guid?)draft.InvoiceId).SingleOrDefaultAsync(cancellationToken)
            ?? await AccountingPostingAccountMappingStoreV1.ExpensePaymentDrafts(db).Where(draft => draft.PostedJournalId == journalId)
                .Select(draft => (Guid?)draft.SourceId).SingleOrDefaultAsync(cancellationToken);
        if (payment is not { } paymentId) return false; // Another journal never becomes an expense payment's, so this needs no lock.
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("The answer is only good inside the transaction that writes the reversal.");
        await LockAsync(db, companyId, paymentId, cancellationToken);
        return await db.SourceDocumentVoucherDrafts.AsNoTracking().AnyAsync(draft => draft.InvoiceId == paymentId
            && draft.DocumentKind == AccountingSourceDocumentKindsV1.RejectedExpenseReceivable
            && (draft.Status == AccountingSourceVoucherDraftStatusV1.Draft || draft.Status == AccountingSourceVoucherDraftStatusV1.Posted
                && !db.Journals.Any(journal => journal.LinkedJournalId == draft.JournalId && journal.Kind == (int)JournalKind.Reversal)), cancellationToken);
    }

    /// <summary>The one lock both directions take before they read each other's rows. It ends with the current transaction.</summary>
    internal static Task LockAsync(AccountingDbContext db, Guid companyId, Guid paymentId, CancellationToken cancellationToken) =>
        AccountingStore.LockUntilCommitAsync(db, $"goymen:accounting:claim-payment-expense:{companyId:N}:{paymentId:N}",
            "Aynı masraf ödemesinin fişi başka bir işlemde kapatılıyor ya da ters çevriliyor; hiçbir şey kaydedilmedi.", cancellationToken);
}

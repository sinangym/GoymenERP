using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>AG-078: what an admission answer means for its delivery. A held document ends it; an unanswered one is retried.</summary>
internal static class AccountingInboxAdmissionAnswersV1
{
    internal static void Complete(AccountingSourceDocumentAdmissionAnswerV1 answer)
    {
        switch (answer.Outcome)
        {
            case AccountingSourceDocumentAdmissionOutcomeV1.Admitted:
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused when answer.Parked:
                return;
            case AccountingSourceDocumentAdmissionOutcomeV1.Unavailable:
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused
                when answer.Retryable || answer.Reason == AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied:
                throw new AccountingInvoiceJournalRetryException(answer.Reason,
                    "Muhasebe belgeyi henüz kabul edemedi; aynı anahtarla yeniden denenecek.");
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused:
                throw new OutboxPermanentFailureException(
                    OutboxPermanentFailureException.IsValidCode(answer.Reason) ? answer.Reason : "accounting_admission_refused",
                    "Muhasebe bu belgeyi kesin olarak reddetti; aynı anahtar yeniden denenmez.");
            default:
                throw new InvalidOperationException("Muhasebe kabulünün bilinmeyen sonucu.");
        }
    }
}

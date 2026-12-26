using GoymenERP.Modules.Accounting.Application;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>Writes the document id and the error type only; no amount, name or exception text.</summary>
internal sealed class AccountingWaitingSourceDocumentLogV1(ILogger<AccountingWaitingSourceDocumentLogV1> logger)
    : IAccountingWaitingSourceDocumentLogV1
{
    public void OfferFailed(Guid? sourceDocumentId, string errorType)
    {
        if (sourceDocumentId is { } id)
        {
            logger.LogWarning("Waiting source document {SourceDocumentId} could not be offered again after a mapping activation "
                + "({ErrorType}); it stays waiting.", id, errorType);
        }
        else
        {
            logger.LogWarning("The waiting source documents could not be listed after a mapping activation ({ErrorType}); "
                + "they stay waiting.", errorType);
        }
    }
}

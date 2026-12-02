namespace GoymenERP.Modules.Accounting.Application.Contracts;

/// <summary>Actual admission/voucher/journal identity, never a status asserted by the public caller.</summary>
public sealed record AccountingFiscalClassificationPostingStateV1(Guid CompanyId, Guid InvoiceId, long FinalizedVersion,
    Guid SourceDocumentId, long AdmissionVersion, string State, Guid? VoucherId, long? VoucherVersion, Guid? JournalId);

public interface IAccountingFiscalClassificationPostingStateReaderV1
{
    Task<AccountingFiscalClassificationPostingStateV1?> ReadAsync(Guid companyId, Guid invoiceId, long finalizedVersion,
        Guid sourceDocumentId, CancellationToken cancellationToken = default);
}

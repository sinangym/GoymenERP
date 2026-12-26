namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    /// <summary>
    /// FNS-D264 A4: a normal draft's supporting document type, number and date are all present (non-blank texts) or all
    /// absent; the in-app reference is either absent or not the empty id. A free text alone never forms a support.
    /// </summary>
    internal const string NormalJournalDraftSupportingDocumentCheck =
        "(([SupportingDocumentType] IS NULL AND [SupportingDocumentNumber] IS NULL AND [SupportingDocumentDate] IS NULL) OR "
        + "([SupportingDocumentType] IS NOT NULL AND LEN([SupportingDocumentType]) > 0 AND [SupportingDocumentNumber] IS NOT NULL "
        + "AND LEN([SupportingDocumentNumber]) > 0 AND [SupportingDocumentDate] IS NOT NULL)) "
        + "AND ([SupportingAttachmentId] IS NULL OR [SupportingAttachmentId] <> '00000000-0000-0000-0000-000000000000')";
}

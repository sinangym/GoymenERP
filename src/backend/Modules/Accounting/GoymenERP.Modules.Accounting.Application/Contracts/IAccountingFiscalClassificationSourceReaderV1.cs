using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Accounting.Application.Contracts;

/// <summary>Read-only owner proof for one exact source quantity. The host adapts the real source owner and Settings;
/// never echo a public request into this result. This does not prove a posted journal or an unallocated stock balance.</summary>
public sealed record AccountingFiscalClassificationSourceV1(Guid CompanyId, Guid SourceId, Guid SourceLineId,
    string SourceVersion, Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale,
    decimal SourceQuantity, DateOnly BusinessDate, string ItemType, string CurrentPurpose,
    Guid? SourceDocumentId = null, long? FinalizedVersion = null, AccountingFiscalClassificationPostingStateV1? PostingState = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingSourceDocumentQuantityProofV1? QuantityProof = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SourceLineNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceInvoiceNumber = null);

/// <summary>No authority of its own. Caller must fence Accounting read authority before and after this owner read.
/// Null means absent/unreadable. No synthetic product, unit, scale, quantity or source version is allowed.</summary>
public interface IAccountingFiscalClassificationSourceReaderV1
{
    Task<IReadOnlyList<AccountingFiscalClassificationSourceV1>?> ReadLinesAsync(Guid companyId, Guid sourceId,
        CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AccountingFiscalClassificationSourceV1>?>(null);
    Task<AccountingFiscalClassificationSourceV1?> ReadAsync(Guid companyId, Guid sourceId, Guid sourceLineId,
        CancellationToken cancellationToken = default);
}

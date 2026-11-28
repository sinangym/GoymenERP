using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>A read-only classification request: no company, account, price, amount or mutable product facts.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountingFiscalClassificationPreviewRequestV1(Guid SourceId, Guid SourceLineId,
    string ExpectedSourceVersion, decimal Quantity, string TargetPurpose);

/// <summary>Only a preview, never a saved classification, stock effect or journal approval. PreparationVersion binds the
/// exact source quantity/profile and both active mapping answers; any future mutation must re-read all owners.</summary>
public sealed record AccountingFiscalClassificationPreviewV1(Guid CompanyId, Guid SourceId, Guid SourceLineId,
    string SourceVersion, Guid UnitId, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale, decimal SourceQuantity,
    decimal SelectedQuantity, string CurrentPurpose, string TargetPurpose, string State, Guid? CurrentAccountId,
    Guid? TargetAccountId, long? MappingVersion, string PreparationVersion);

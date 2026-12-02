using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application.Contracts;

/// <summary>Frozen producer quantity/profile, never a live stock balance or an allocation of money.</summary>
public sealed record AccountingSourceDocumentQuantityProofV1(Guid SourceLineId, Guid ProductId, Guid UnitId,
    decimal Quantity, Guid UnitProfileId, long UnitProfileVersion, int QuantityScale)
{
    public bool IsValid() => SourceLineId != Guid.Empty && ProductId != Guid.Empty && UnitId != Guid.Empty
        && UnitProfileId != Guid.Empty && UnitProfileVersion > 0 && Quantity > 0 && QuantityScale is >= 0 and <= UnitProfileInputLimitsV1.MaximumScale
        && decimal.Round(Quantity, QuantityScale) == Quantity;
}

public static class AccountingSourceDocumentPostingPurposesV1
{
    public const string InvoiceSource = "invoice-source";
}

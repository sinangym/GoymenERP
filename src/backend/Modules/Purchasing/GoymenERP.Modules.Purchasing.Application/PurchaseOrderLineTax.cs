using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALS-D74/ALS-D78: the one translation of the Settings owner's answer for a product into an order line's tax input, used by the order's
/// totals and by the uninvoiced amount an advance is compared with. An unresolved rate is not computable with its reason, never guessed.
/// </summary>
public static class PurchaseOrderLineTax
{
    public static CommercialLineTaxInput Of(SettingsTaxDefaultResolutionV1 answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (!string.Equals(answer.State, TaxResolutionStatesV1.Resolved, StringComparison.Ordinal))
        {
            return CommercialLineTaxInput.VatNotComputable(
                string.IsNullOrWhiteSpace(answer.Reason) ? PurchaseOrderTaxReasonsV1.TaxSourceInvalid : answer.Reason);
        }

        decimal? percent = answer.VatState switch
        {
            TaxResolutionStatesV1.Resolved => answer.VatPercent is { } value and >= 0m and <= 100m ? value : null,
            TaxResolutionStatesV1.Exempt or TaxResolutionStatesV1.ZeroRated => 0m,
            _ => null,
        };
        if (percent is not { } vat)
        {
            return CommercialLineTaxInput.VatNotComputable(PurchaseOrderTaxReasonsV1.TaxSourceInvalid);
        }

        return answer.WithholdingState switch
        {
            TaxResolutionStatesV1.NotApplied => CommercialLineTaxInput.Vat(vat, null),
            TaxResolutionStatesV1.Resolved when answer.WithholdingPercent is > 0m and <= 100m =>
                CommercialLineTaxInput.Vat(vat, answer.WithholdingPercent.Value / 100m),
            _ => CommercialLineTaxInput.VatWithWithholdingNotComputable(vat, PurchaseOrderTaxReasonsV1.TaxSourceInvalid),
        };
    }
}

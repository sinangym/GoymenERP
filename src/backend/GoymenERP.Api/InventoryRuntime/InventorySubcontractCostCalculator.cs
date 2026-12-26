using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Costing;
using GoymenERP.Modules.Manufacturing.Domain.Orders;

namespace GoymenERP.Api.InventoryRuntime;

/// <summary>
/// URT-D127: goods a subcontractor processed cost what production's own calculator says of their material; the invoiced service stays out. The
/// scrap policy and the scrap price of the month are the same as in our own production.
/// </summary>
internal sealed class InventorySubcontractCostCalculator(IManufacturingScrapCostPolicyReadPortV1 policy, IManufacturingMonthlyScrapPriceReaderV1 prices)
    : IInventorySubcontractCostCalculatorV1
{
    public async Task<InventorySubcontractCostAnswerV1> CalculateAsync(Guid companyId, InventorySubcontractCostInputV1 input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await policy.ReadAsync(companyId, cancellationToken) is not { } selected || selected.CompanyId != companyId)
            return new(InventorySubcontractCostOutcomeV1.Unavailable);
        var scrap = input.Outputs.Where(output => ClassOf(output) == OutputClass.Scrap).ToArray();
        var price = scrap.Length == 0 ? ScrapPriceInput.Missing
            : await prices.ReadScrapPriceAsync(companyId, ScrapPricePeriod.Of(input.ReceivedOn), cancellationToken);
        if (scrap.Length > 0 && price.Status == ScrapPriceReadStatus.Unreadable) return new(InventorySubcontractCostOutcomeV1.Unavailable);
        var result = ProductionCostRoundingCalculatorV1.Round(new ProductionScrapCostDistributionInput(new ProductionReceiptCostInput(OrderClosed: true,
                [.. input.Materials.Select(material => new IssueCostInput(material.IssueMovementId, new Kilograms(material.QuantityKg), IssueCostReadStatus.Value,
                    material.TlPerKg, IssueCostCurrencyInput.FunctionalCurrency))], [], Total(OutputClass.GoodProduct), Total(OutputClass.SecondQuality), Kilograms.Zero,
                [.. scrap.Select(output => new ScrapWeighingInput(output.LabelId, new Kilograms(output.QuantityKg), price))], new Kilograms(input.LossKg),
                selected.IncludeScrapCost ? ScrapCostSettingStatus.On : ScrapCostSettingStatus.Off, NonKgInputUse.None),
            [.. input.Outputs.Where(output => ClassOf(output) != OutputClass.Scrap).Select(output => new ProductionScrapCostLabelInput(output.LabelId,
                output.LabelCode, ClassOf(output), new Kilograms(output.QuantityKg)))]));
        return result.Status switch
        {
            ProductionReceiptCostStatus.Value => new(InventorySubcontractCostOutcomeV1.Calculated, ManufacturingCostGenerationHost.CalculatorVersion, result.InputTotalTl,
                [.. input.Outputs.Select(output => result.Lines.SingleOrDefault(line => line.OutputLabelId == output.LabelId) is { } line
                    ? new InventorySubcontractCostLineV1(output.LabelId, line.RecordedUnitCostPerKg, line.RecordedAmountTl,
                        line.RecordedAmountTl is null ? line.RecordedSeparateScrapExpenseTl : null)
                    : new InventorySubcontractCostLineV1(output.LabelId, null, null, null))]),
            ProductionReceiptCostStatus.Pending when result.PendingCode == ProductionReceiptCostCodesV1.ScrapPriceMissing =>
                new(InventorySubcontractCostOutcomeV1.ScrapPriceMissing),
            _ => new(InventorySubcontractCostOutcomeV1.NotCalculable),
        };

        Kilograms Total(OutputClass wanted) => new Kilograms(input.Outputs.Where(output => ClassOf(output) == wanted).Sum(output => output.QuantityKg));
        static OutputClass ClassOf(InventorySubcontractCostOutputV1 output) => Enum.Parse<OutputClass>(output.OutputClass);
    }
}

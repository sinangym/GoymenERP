using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Domain.Allocations;

/// <summary>
/// SAT-D531: when every reserved piece leaves below its reserved kilograms, a shortfall above the company's percent of those
/// kilograms waits for a second person. Exactly the percent still passes. With 3 % of 500 kg: 495 and 485 pass, 484.999, 480 and
/// 50 wait. Compared exactly, nothing is rounded.
/// </summary>
public static class ShipmentShortfallRule
{
    public static bool NeedsApproval(Kilograms reserved, Kilograms weighed, decimal ratePercent)
    {
        if (reserved.Value <= 0m || ratePercent is < 0m or > 100m)
        {
            throw new ArgumentOutOfRangeException(nameof(ratePercent), "A shortfall is measured against reserved kilograms and a percent of 0 to 100.");
        }

        return (reserved.Value - weighed.Value) * 100m > ratePercent * reserved.Value;
    }
}

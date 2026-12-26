using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// S10 / S41: the payment gate's closed part of a cash use — an invoice's allocated collection plus what
/// a finalized customer return reduced on it, never more than the invoice's own use, nothing for an invoice Finance does not
/// know — and the ledger's held amount (uses less releases).
/// </summary>
public sealed class SalesShipmentCashUseLedgerTests
{
    [Fact]
    public void A_return_frees_its_part_of_the_use_and_allocation_plus_return_never_closes_more_than_the_use()
    {
        var (returned, both, capped, unknown) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        SalesCashUseInvoiceV1[] uses = [new(returned, 6000m), new(both, 6000m), new(capped, 1000m), new(unknown, 500m)];
        SalesCashInvoiceCoverV1[] answers =
        [
            new(returned, 0m, true, 2000m),
            new(both, 4000m, true, 2000m),
            new(capped, 900m, true, 900m),
            new(unknown, 500m, false, 500m),
        ];

        Assert.Equal(2000m + 6000m + 1000m, SalesShipmentCashUseLedger.Closed(uses, answers));
        Assert.Equal(0m, SalesShipmentCashUseLedger.Closed([new(returned, 6000m)], [new(returned, -1m, true, -5m)]));
    }

    [Fact]
    public void The_held_amount_is_uses_covered_and_weighing_debt_less_releases()
    {
        ShipmentCashUseRow[] rows =
        [
            new() { Kind = ShipmentCashUseKinds.Use, CoveredAmount = 6000m, WeighingDebtAmount = 150m },
            new() { Kind = ShipmentCashUseKinds.Use, CoveredAmount = 4000m },
            new() { Kind = ShipmentCashUseKinds.Reversal, ReleasedAmount = 4000m },
        ];

        Assert.Equal(6150m, SalesShipmentCashUseLedger.Held(rows));
    }
}

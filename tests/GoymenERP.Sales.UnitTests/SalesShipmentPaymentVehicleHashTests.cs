using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// inceleme-d: the request fingerprint of a cash shipment use — what makes a later call for the same shipment the same request,
/// and what does not. Synthetic identities only.
/// </summary>
public sealed class SalesShipmentPaymentVehicleHashTests
{
    private static readonly Guid Line = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Other = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private static SalesShipmentPaymentStageRequestV1 Request() => new(Guid.NewGuid(),
        Guid.Parse("33333333-3333-4333-8333-333333333333"), Guid.Parse("44444444-4444-4444-8444-444444444444"),
        Guid.Parse("55555555-5555-4555-8555-555555555555"), Guid.Parse("66666666-6666-4666-8666-666666666666"), Line, "12000", "12000",
        [
            new(Line, Guid.Parse("77777777-7777-4777-8777-777777777777"), Guid.Parse("88888888-8888-4888-8888-888888888888"),
                Guid.Parse("99999999-9999-4999-8999-999999999999"), "12000", "12000", "12000", null, null),
            new(Other, Guid.Parse("77777777-7777-4777-8777-777777777777"), Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
                Guid.Parse("99999999-9999-4999-8999-999999999999"), "5000", null, null, null, null),
        ]);

    [Fact]
    public void The_same_request_hashes_the_same_whatever_the_line_order_decimal_spelling_or_the_other_lines_shipped_figures()
    {
        var request = Request();
        var hash = SalesShipmentPaymentParticipant.VehicleHashOf(request);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, SalesShipmentPaymentParticipant.VehicleHashOf(request with { Lines = [.. request.Lines.Reverse()] }));
        Assert.Equal(hash, SalesShipmentPaymentParticipant.VehicleHashOf(request with
        {
            ShipmentQuantity = "12000.000",
            Lines = [request.Lines[0] with { PlannedQuantity = "12000.0" }, request.Lines[1] with { ShippedQuantity = "5000", ShippedKg = "5000" }],
        }));
    }

    [Fact]
    public void A_changed_definite_quantity_kilograms_weighing_customer_account_instruction_or_line_is_another_request()
    {
        var request = Request();
        var hash = SalesShipmentPaymentParticipant.VehicleHashOf(request);
        foreach (var changed in new[]
                 {
                     request with { ShipmentQuantity = "12500" },
                     request with { ShipmentKg = "12500" },
                     request with { InstructionLineId = Other },
                     request with { PartyId = Guid.NewGuid() },
                     request with { CompanyAccountId = Guid.NewGuid() },
                     request with { LoadingInstructionId = Guid.NewGuid() },
                     request with { Lines = [request.Lines[0] with { LoadedKg = "12150" }, request.Lines[1]] },
                     request with { Lines = [request.Lines[0], request.Lines[1] with { PlannedQuantity = "5001" }] },
                     request with { Lines = [request.Lines[0]] },
                 })
        {
            Assert.NotEqual(hash, SalesShipmentPaymentParticipant.VehicleHashOf(changed));
        }

        // A text the strict parser refuses never equals a parsed value (it can only differ).
        Assert.NotEqual(hash, SalesShipmentPaymentParticipant.VehicleHashOf(request with { ShipmentQuantity = "12,000" }));
        Assert.NotEqual(hash, SalesShipmentPaymentParticipant.VehicleHashOf(request with { ShipmentQuantity = " 12000" }));
    }
}

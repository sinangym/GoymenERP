using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain.Quantities;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>AG-081: a definite shipment is cancelled in full, by a different person, only after the goods are verified back.</summary>
public sealed class ShipmentCancellationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);

    private static string CodeOf(Action action) => Assert.Throws<LogisticsRuleException>(action).Code;

    private static (LoadingInstruction Instruction, LoadingInstructionLine Line, Guid Shipment) Shipped()
    {
        var instruction = LoadingInstruction.Create(Guid.NewGuid(), Company, Guid.NewGuid(), Guid.NewGuid(), T0);
        var line = instruction.AddLine(1, Guid.NewGuid(), new SourceOrderLineRef(Guid.NewGuid(), Guid.NewGuid(), 0), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Kg(1_000m), T0);
        instruction.Issue(2, T0);
        instruction.RecordLoad(3, Guid.NewGuid(), line.Id, Kg(400m), MeasurementKind.Measured, T0);
        var shipment = Guid.NewGuid();
        instruction.MarkShipped(4, shipment, line.Id, Kg(400m), T0);
        return (instruction, line, shipment);
    }

    [Fact]
    public void A_cancelled_shipment_stays_recorded_no_longer_counts_and_the_goods_are_loaded_again()
    {
        var (instruction, line, shipment) = Shipped();
        var cancelled = instruction.CancelShipment(instruction.Version, shipment, T0);
        Assert.Equal((LoadingShareKind.ShipmentCancelled, (int?)2), (cancelled.Kind, cancelled.CancelledSharesBefore));
        Assert.Equal(2, instruction.Shares.Count);
        Assert.Equal((Kg(0m), Kg(400m)), (line.ShippedQuantity, line.LoadedNotShipped));
        Assert.Equal(LogisticsRuleCodes.ShipmentNotFound, CodeOf(() => instruction.CancelShipment(instruction.Version, shipment, T0)));
        instruction.MarkShipped(instruction.Version, Guid.NewGuid(), line.Id, Kg(400m), T0);
        Assert.Equal(Kg(400m), line.ShippedQuantity);
    }

    [Fact]
    public void A_delivered_shipment_is_not_cancelled()
    {
        var (instruction, line, shipment) = Shipped();
        instruction.MarkDelivered(instruction.Version, Guid.NewGuid(), line.Id, shipment, Kg(1m), T0);
        Assert.Equal(LogisticsRuleCodes.ShipmentCancelDelivered, CodeOf(() => instruction.CancelShipment(instruction.Version, shipment, T0)));
    }

    [Fact]
    public void Approval_needs_another_person_verified_returned_goods_and_the_official_document_when_required()
    {
        var cancellation = ShipmentCancellation.Request(Guid.NewGuid(), Company, Guid.NewGuid(), Guid.NewGuid(), "yanlış araç", "user-1", T0);
        var evidence = new ShipmentReturnEvidence(new DateOnly(2026, 12, 22), "DEPO-1");
        Assert.Equal(LogisticsRuleCodes.ShipmentCancelOwnDecision,
            CodeOf(() => cancellation.Approve(1, "user-1", evidence, null, false, Guid.NewGuid(), T0, null, new DateOnly(2026, 12, 22))));
        Assert.Equal(LogisticsRuleCodes.ShipmentCancelReturnNotVerified,
            CodeOf(() => cancellation.Approve(1, "user-2", null, null, false, Guid.NewGuid(), T0, null, new DateOnly(2026, 12, 22))));
        Assert.Equal(LogisticsRuleCodes.ShipmentCancelReturnNotVerified,
            CodeOf(() => cancellation.Approve(1, "user-2", evidence with { VerifiedOn = new DateOnly(2026, 12, 23) }, null, false, Guid.NewGuid(), T0, null, new DateOnly(2026, 12, 22))));
        Assert.Equal(LogisticsRuleCodes.ShipmentCancelOfficialDocumentRequired,
            CodeOf(() => cancellation.Approve(1, "user-2", evidence, null, true, Guid.NewGuid(), T0, null, new DateOnly(2026, 12, 22))));
        cancellation.Approve(1, "user-2", evidence, new("IPT-7", new DateOnly(2026, 12, 22)), true, Guid.NewGuid(), T0, null, new DateOnly(2026, 12, 22));
        Assert.Equal((ShipmentCancellationStatus.Approved, 2L), (cancellation.Status, cancellation.Version));
        Assert.Equal(LogisticsRuleCodes.ShipmentCancelNotPending, CodeOf(() => cancellation.Reject(2, "user-2", T0, null)));
    }
}

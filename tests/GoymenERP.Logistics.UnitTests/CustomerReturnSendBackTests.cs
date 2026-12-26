using GoymenERP.Modules.Logistics.Domain.Quantities;
using GoymenERP.Modules.Logistics.Domain.Returns;
using Xunit;

namespace GoymenERP.Logistics.UnitTests;

public sealed class CustomerReturnSendBackTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Only_refused_goods_leave_again_in_parts_and_never_more_than_was_refused()
    {
        var pending = Return();
        Assert.Equal(CustomerReturnSendBackRuleCodesV1.ReturnNotRejected,
            Assert.Throws<CustomerReturnRuleException>(() => Send(pending, [], 1m)).Code);
        var refused = Return();
        refused.Reject(1, "approver", At, "SENTETIK neden", "SENTETIK raf", "SENTETIK sorumlu");

        var first = Send(refused, [], 600m);
        var second = Send(refused, [first], 400m);

        Assert.Equal(CustomerReturnSendBackRuleCodesV1.ExceedsRejected,
            Assert.Throws<CustomerReturnRuleException>(() => Send(refused, [first, second], 0.001m)).Code);
        second.Cancel(1, "keeper", "SENTETIK arac gelmedi", At);
        Assert.Equal(400m, Send(refused, [first, second], 400m).Quantity.Value);
        Assert.Equal(CustomerReturnSendBackRuleCodesV1.AlreadyCancelled,
            Assert.Throws<CustomerReturnRuleException>(() => second.Cancel(2, "keeper", "SENTETIK", At)).Code);
    }

    [Fact]
    public void A_return_that_entered_stock_names_the_movement_and_a_refused_one_has_none()
    {
        var refused = Return();
        refused.Reject(1, "approver", At, "SENTETIK neden");
        Assert.Throws<ArgumentException>(() => Send(refused, [], 1m, Guid.NewGuid()));
        var entered = Return();
        entered.Approve(1, "approver", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), At);
        Assert.Throws<ArgumentException>(() => Send(entered, [], 1m));
        Assert.NotNull(Send(entered, [], 1m, Guid.NewGuid()).InventoryMovementId);
    }

    private static CustomerReturnSendBack Send(CustomerReturn source, IReadOnlyCollection<CustomerReturnSendBack> earlier,
        decimal kg, Guid? movement = null) =>
        CustomerReturnSendBack.Record(Guid.NewGuid(), source, earlier, Quantity.Positive(kg, QuantityUnit.Kilogram), null,
            "SENTETIK geri gonderme", "keeper", At, At, movement);

    private static CustomerReturn Return() => CustomerReturn.Request(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Quantity.Positive(1000m, QuantityUnit.Kilogram),
        Quantity.Positive(2000m, QuantityUnit.Kilogram), "SENTETIK iade", "requester", At, At);
}

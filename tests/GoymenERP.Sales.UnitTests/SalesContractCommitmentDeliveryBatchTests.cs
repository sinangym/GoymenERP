using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// R9 (5): the bağlantı reads the delivery owner in groups of at most the port's per-call bound (100) and verifies every group —
/// 99, 100, 101, 200 and 201 distinct orders and a multi-line order are all answered; an order with no shipment (an EMPTY list) is
/// valid; a missing answer, an extra answer or another company's answer in ANY group (the last one included) fails the whole read,
/// so no partial approval or release follows. Identities are generated (no historical ids).
/// </summary>
public sealed class SalesContractCommitmentDeliveryBatchTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Theory]
    [InlineData(99, 1)]
    [InlineData(100, 1)]
    [InlineData(101, 2)]
    [InlineData(200, 2)]
    [InlineData(201, 3)]
    public async Task Every_order_is_answered_in_groups_within_the_port_bound(int orders, int expectedCalls)
    {
        var port = new FakePort();
        var ids = Enumerable.Range(0, orders).Select(_ => Guid.NewGuid()).ToArray();

        var answers = await SalesContractCommitmentService.ReadDeliveriesInBatchesAsync(port, ids, Company, CancellationToken.None);

        Assert.Equal(orders, answers.Count);
        Assert.Equal(expectedCalls, port.Calls.Count);
        Assert.All(port.Calls, call => Assert.True(call <= ISalesOrderDeliveryReadPortV1.MaximumBatchSize));
        Assert.Equal(ids.OrderBy(id => id), answers.Select(answer => answer.OrderId).OrderBy(id => id));
    }

    [Fact]
    public async Task A_multi_line_order_and_an_order_without_shipments_are_both_valid()
    {
        var multi = Guid.NewGuid();
        var empty = Guid.NewGuid();
        var port = new FakePort { LinesPerOrder = id => id == multi ? 3 : 0 };

        var answers = await SalesContractCommitmentService.ReadDeliveriesInBatchesAsync(port, [multi, empty, multi], Company,
            CancellationToken.None);

        Assert.Equal(2, answers.Count);
        Assert.Equal(3, answers.Single(answer => answer.OrderId == multi).Lines.Count);
        Assert.Empty(answers.Single(answer => answer.OrderId == empty).Lines);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("foreign")]
    public async Task A_bad_answer_in_the_last_group_fails_the_whole_read(string fault)
    {
        var ids = Enumerable.Range(0, 201).Select(_ => Guid.NewGuid()).ToArray();
        var port = new FakePort { FaultOnCall = 3, Fault = fault };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SalesContractCommitmentService.ReadDeliveriesInBatchesAsync(port, ids, Company, CancellationToken.None));
    }

    private sealed class FakePort : ISalesOrderDeliveryReadPortV1
    {
        public List<int> Calls { get; } = [];

        public Func<Guid, int> LinesPerOrder { get; init; } = _ => 1;

        public int FaultOnCall { get; init; }

        public string? Fault { get; init; }

        public Task<SalesOrderDeliveryReadAnswerV1> ReadOrderDeliveriesAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Answer(orderId, Company));

        public Task<IReadOnlyList<SalesOrderDeliveryReadAnswerV1>> ReadOrdersDeliveriesAsync(IReadOnlyCollection<Guid> orderIds,
            CancellationToken cancellationToken = default)
        {
            if (orderIds.Count > ISalesOrderDeliveryReadPortV1.MaximumBatchSize)
            {
                throw new ArgumentOutOfRangeException(nameof(orderIds));
            }

            Calls.Add(orderIds.Count);
            var answers = orderIds.Select(id => Answer(id, Company)).ToList();
            if (Calls.Count == FaultOnCall)
            {
                switch (Fault)
                {
                    case "missing":
                        answers.RemoveAt(answers.Count - 1);
                        break;
                    case "extra":
                        answers.Add(Answer(Guid.NewGuid(), Company));
                        break;
                    case "foreign":
                        answers[0] = Answer(answers[0].OrderId, Guid.NewGuid());
                        break;
                }
            }

            return Task.FromResult<IReadOnlyList<SalesOrderDeliveryReadAnswerV1>>(answers);
        }

        private SalesOrderDeliveryReadAnswerV1 Answer(Guid orderId, Guid companyId) => new(companyId, orderId,
            [.. Enumerable.Range(0, LinesPerOrder(orderId)).Select(_ =>
                new SalesOrderLineDeliveryV1(Guid.NewGuid(), Guid.NewGuid(), 1m, 0m))]);
    }
}

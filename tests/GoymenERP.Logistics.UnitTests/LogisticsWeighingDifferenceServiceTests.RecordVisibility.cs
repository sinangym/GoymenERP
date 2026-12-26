using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Logistics.UnitTests;

public sealed partial class LogisticsWeighingDifferenceServiceTests
{
    [Fact]
    public async Task A_weighing_difference_of_a_hidden_dispatch_note_answers_a_missing_one_and_reads_nothing()
    {
        var store = new FakeStore(Source()) { Existing = Pending() };
        var visibility = new LogisticsVisibilityTestGate { Actor = "actor" };
        visibility.InstructionOf[Note] = visibility.InstructionOf[Record] = Instruction;
        visibility.Instructions[Instruction] = new("SENTETIK-other", [Product]);
        var service = Create(new FakeScope(), store, Readable(), new FakeStock(Stock(0m)), visibility: visibility.Gate());

        foreach (var (act, code) in new (Func<Task>, string)[]
                 {
                     (() => service.RecordAsync(Request(1000m), Metadata("vis-record")), LogisticsWeighingDifferenceCodesV1.DispatchNoteNotFound),
                     (() => service.ApproveAsync(Record, new ApproveWeighingDifferenceV1(99), Metadata("vis-approve")), LogisticsWeighingDifferenceCodesV1.NotFound),
                     (() => service.GetByDispatchNoteAsync(Note), LogisticsWeighingDifferenceCodesV1.NotFound),
                 })
        {
            var refused = await Assert.ThrowsAsync<LogisticsWeighingDifferenceServiceException>(act);
            Assert.Equal((404, code), (refused.Status, refused.Code));
        }

        Assert.Equal((0, false), (store.SourceReads, store.Stored));
        visibility.Orders.Add(("actor", Product));
        Assert.Equal(Note, (await service.GetByDispatchNoteAsync(Note)).DispatchNoteId);
    }
}

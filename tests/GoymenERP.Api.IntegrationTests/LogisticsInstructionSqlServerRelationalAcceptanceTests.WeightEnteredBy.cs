using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    /// <summary>SAT-D542: loaders and the scale operator are named; one unknown actor makes the whole list unknown.</summary>
    [SqlServerFact]
    public async Task The_weight_entered_by_list_names_loaders_and_weighers_and_is_unknown_when_one_is_missing()
    {
        await using var run = await Run.StartAsync();
        var (instruction, first, _, _) = await ShippedInstructionAsync(run, Owners.For(CompanyA));
        await using var scope = run.Store(CompanyA);
        var actors = (ILogisticsWeightEntryActorReadStoreV1)scope.Store;

        var loaders = await actors.ReadWeightEnteredByAsync(instruction, first);
        Assert.Equal([run.Actor], loaders);

        await scope.Store.MutateInstructionAsync(run.Envelope("who-weigh") with { ActorId = "SENTETIK-weigher" }, Hash("who-weigh"), LogisticsCommands.RecordWeighingV1,
            instruction, (item, now) => item.RecordWeighing(9, Guid.NewGuid(), WeighingDirection.TareFirst, Kg(10m), Kg(20m),
                "SENTETIK-weigher", now), Drafted);
        var both = await actors.ReadWeightEnteredByAsync(instruction, first);
        Assert.Equal(new[] { run.Actor, "SENTETIK-weigher" }.Order(StringComparer.Ordinal), both);

        await run.ExecuteAsync("UPDATE logistics.LoadingShares SET RecordedBy = NULL WHERE Kind = 1");
        Assert.Null(await actors.ReadWeightEnteredByAsync(instruction, first));
    }
}

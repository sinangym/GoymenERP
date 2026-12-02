using GoymenERP.Api.Ai.Pilot;
using GoymenERP.BuildingBlocks.Ai;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiExternalReadPilotPolicyTests
{
    [Fact]
    public async Task Defaults_and_duplicate_or_wrong_user_company_never_create_approval()
    {
        var company = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
        var options = new AiExternalReadPilotOptionsV1();
        using var provider = new ServiceCollection().AddOptions().Configure<AiExternalReadPilotOptionsV1>(_ => { }).BuildServiceProvider();
        var reader = new ConfiguredAiExternalReadPilotPolicyV1(provider.GetRequiredService<IOptionsMonitor<AiExternalReadPilotOptionsV1>>());
        Assert.Null(await reader.ReadApprovedAsync(company, "synthetic-user", default));
        var policy = new AiExternalReadPilotPolicyV1(company, "synthetic-user", "synthetic-policy", 1, true,
            new[] { "counterparty.role-counts.v1", "work.my-tasks.v1", "work.inbox-awaiting-me.v1" }
                .Select(id => new AiExternalReadPilotToolV1(id, "1", new string('a', 64), "1", true,
                    [new AiFieldTagV1("complete", AiDataClassV1.Internal, AiSensitiveDataTypeV1.None)])).ToArray());
        options.Enabled = true; options.Policies.Add(policy);
        using var configured = new ServiceCollection().AddSingleton<IOptionsMonitor<AiExternalReadPilotOptionsV1>>(new Monitor(options)).BuildServiceProvider();
        reader = new(configured.GetRequiredService<IOptionsMonitor<AiExternalReadPilotOptionsV1>>());
        Assert.NotNull(await reader.ReadApprovedAsync(company, "synthetic-user", default));
        Assert.Null(await reader.ReadApprovedAsync(Guid.NewGuid(), "synthetic-user", default));
        Assert.Null(await reader.ReadApprovedAsync(company, "other-user", default));
        options.Policies.Add(policy);
        Assert.Null(await reader.ReadApprovedAsync(company, "synthetic-user", default));
        options.Policies.RemoveAt(1);
        options.Policies[0] = policy with { Tools = policy.Tools.Select(x => x with
            { OutputFields = [new("name", AiDataClassV1.Internal, AiSensitiveDataTypeV1.None)] }).ToArray() };
        Assert.Null(await reader.ReadApprovedAsync(company, "synthetic-user", default));
    }

    private sealed class Monitor(AiExternalReadPilotOptionsV1 value) : IOptionsMonitor<AiExternalReadPilotOptionsV1>
    {
        public AiExternalReadPilotOptionsV1 CurrentValue => value;
        public AiExternalReadPilotOptionsV1 Get(string? name) => value;
        public IDisposable? OnChange(Action<AiExternalReadPilotOptionsV1, string?> listener) => null;
    }
}

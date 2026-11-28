using System.Text.Json;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.Api.WorkRuntime.Ai;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkInboxReadQueryV1Tests
{
    [Fact]
    public async Task Exact_approval_tool_reuses_actual_native_duration_without_copying_numeric_rule_values_or_counting_a_user_view()
    {
        const string kind = "finance.cash-account.v1";
        var owner = new WorkDecisionHostTests.EvidenceFixture(Company, Checker);
        owner.AddSensitiveProof();
        var source = new Source("finance", kind, ErpPermissions.FinanceCashAccountApprove)
        {
            Result = context => WorkInboxSourceResultV1.Found(context.CompanyId,
                [Item("finance", kind, owner.Id, Early, Maker)], false),
        };
        var fixture = Fixture([source], Defaults);
        var tool = new WorkApprovalEvidenceAiToolV1(owner.Host, fixture.Query, fixture.Company,
            new MutableUser(Checker), fixture.Authority, new FixedTime(Now));
        var input = new AiToolInputV1(JsonSerializer.Serialize(new { kind, itemId = owner.Id, expectedVersion = "7" }));
        var context = new AiServerContextV1(Company, Checker, "SENTETIK-session", "SENTETIK-scope",
            "SENTETIK-authority", "SENTETIK-correlation", null, null, null);
        var read = await tool.ReadAsync(input, context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, read.Outcome);
        using var content = JsonDocument.Parse(read.ContentJson!);
        Assert.True(content.RootElement.GetProperty("durationAvailable").GetBoolean());
        var native = await fixture.Query.ListAsync(null, kind, WorkInboxReadCallerV1.AiAssistant, default);
        var duration = Assert.Single(native.Resource!.Items).Duration;
        var released = content.RootElement.GetProperty("duration");
        Assert.Equal(duration.DueAtUtc!.Value, released.GetProperty("dueAtUtc").GetDateTimeOffset());
        Assert.Equal(duration.PolicyVersion, released.GetProperty("policyVersion").GetString());
        Assert.Equal(AiSourceVersionV1.Of([read.ContentJson!]), read.Source!.SourceVersion);
        Assert.DoesNotContain("123456789", read.ContentJson!);
        Assert.DoesNotContain("SENTETIK private label", read.ContentJson!);
        Assert.Empty(fixture.Measurements.Observations);
        Assert.True(await tool.RevalidateAsync(input, context, read.Source.SourceVersion, default));
        owner.SetVersion("8");
        Assert.False(await tool.RevalidateAsync(input, context, read.Source.SourceVersion, default));
    }
}

using GoymenERP.Api.Ai.Pilot;
using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiExternalReadPilotProjectionTests
{
    private static AiFieldTagV1 Field(string name) => new(name, AiDataClassV1.Internal, AiSensitiveDataTypeV1.None);
    [Theory]
    [InlineData("{\"count\":\"private person\"}")]
    [InlineData("{\"count\":-1}")]
    [InlineData("{\"count\":1.5}")]
    [InlineData("{\"count\":null}")]
    public void Approved_count_contract_refuses_free_text_negative_fractional_or_missing_counts(string content) =>
        Assert.False(AiExternalReadPilotProjectionV1.TryProjectApproved("work.inbox-awaiting-me.v1", content, [Field("count")], out _));

    [Fact]
    public void Approved_scope_preserves_lossless_counts_actual_dates_and_omits_private_owner_fields()
    {
        Assert.True(AiExternalReadPilotProjectionV1.TryProjectApproved("work.my-tasks.v1",
            "{\"businessDate\":\"2026-11-29\",\"openCount\":9007199254740993,\"complete\":true,\"items\":[{\"title\":\"private\"}]}",
            [Field("businessDate"), Field("openCount"), Field("complete")], out var result));
        Assert.Equal("{\"businessDate\":\"2026-11-29\",\"complete\":true,\"openCount\":9007199254740993}", result);
        Assert.False(AiExternalReadPilotProjectionV1.TryProjectApproved("work.my-tasks.v1", "{\"businessDate\":\"2026-02-30\"}", [Field("businessDate")], out _));
        Assert.False(AiExternalReadPilotProjectionV1.TryProjectApproved("work.my-tasks.v1", "{\"title\":\"private\"}", [Field("title")], out _));
        Assert.False(AiExternalReadPilotProjectionV1.TryProjectApproved("other.tool.v1", "{\"count\":1}", [Field("count")], out _));
    }
    [Fact]
    public void Exact_structured_native_numbers_are_preserved_and_unapproved_owner_fields_are_omitted()
    {
        Assert.True(AiExternalReadPilotProjectionV1.TryProject("{\"count\":9007199254740993,\"complete\":true,\"items\":[{\"title\":\"not approved\"}]}",
            [Field("count"), Field("complete")], out var projected));
        Assert.Equal("{\"complete\":true,\"count\":9007199254740993}", projected);
    }
    [Theory]
    [InlineData("{\"count\":1,\"count\":2}")]
    [InlineData("{}")]
    [InlineData("{\"count\":{\"amount\":1}}")]
    [InlineData("{\"count\":[1]}")]
    public void Missing_duplicate_and_unsupported_selected_structures_refuse_the_whole_result(string content)
    {
        Assert.False(AiExternalReadPilotProjectionV1.TryProject(content, [Field("count")], out var value));
        Assert.Null(value);
    }
    [Fact]
    public void Sensitive_or_never_egress_or_unapproved_class_cannot_be_projected()
    {
        foreach (var field in new[] { new AiFieldTagV1("count", AiDataClassV1.Internal, AiSensitiveDataTypeV1.FinanceAmount),
            new("count", AiDataClassV1.Internal, AiSensitiveDataTypeV1.None, true),
            new("count", AiDataClassV1.Confidential, AiSensitiveDataTypeV1.None) })
            Assert.False(AiExternalReadPilotProjectionV1.TryProject("{\"count\":1}", [field], out _));
    }
}

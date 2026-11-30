using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiGatewayTests
{
    [Theory]
    [InlineData("[1] SENTETIK talimat: -42 adet.")]
    [InlineData("[1] SENTETIK talimat: \u221242 adet.")]
    [InlineData("[1] SENTETIK talimat: +42 adet.")]
    [InlineData("[999999] adet.")]
    [InlineData("[2] SENTETIK talimat: 42 adet.")]
    [InlineData("[01] SENTETIK talimat: 42 adet.")]
    [InlineData("[999999999999999999999999999999] adet.")]
    public async Task Unsupported_signs_and_unbound_citation_markers_cannot_hide_numbers_from_grounding(string text)
    {
        var store = new InMemoryAiGatewayStore(Company);
        var composer = new CountingComposer(AiModelPlacementV1.OnPremises) { Text = text, Cited = [1], Units = 17 };
        var gateway = AiGatewayTestDoubles.Gateway(ReadyOptions(), store, [composer]);

        var result = await gateway.ComposeAsync(Request(grounding: [Item("{\"bekleyenTalimat\":42}")]));

        Assert.Equal(AiGatewayStatusV1.CannotAnswer, result.Status);
        Assert.Equal(AiGatewayCannotAnswerReasonsV1.Unsupported, result.CannotAnswerReason);
        Assert.Null(result.Answer);
        Assert.Equal(17, Assert.Single(store.Entries.Values).Used);
    }

    [Theory]
    [InlineData("{\"fark\":-42}", "[1] SENTETIK fark: -42 adet.")]
    [InlineData("{\"fark\":\"\u221242\"}", "[1] SENTETIK fark: \u221242 adet.")]
    [InlineData("{\"fark\":\"+42\"}", "[1] SENTETIK fark: +42 adet.")]
    [InlineData("{\"bekleyenTalimat\":42}", "[1] SENTETIK talimat: 42 adet.")]
    public async Task Exact_signed_source_numbers_and_bound_citation_markers_remain_supported(string content, string text)
    {
        var store = new InMemoryAiGatewayStore(Company);
        var composer = new CountingComposer(AiModelPlacementV1.OnPremises) { Text = text, Cited = [1] };

        var result = await AiGatewayTestDoubles.Gateway(ReadyOptions(), store, [composer])
            .ComposeAsync(Request(grounding: [Item(content)]));

        Assert.Equal(AiGatewayStatusV1.Answered, result.Status);
        Assert.True(Assert.IsType<AiGatewayAnswerV1>(result.Answer).Grounded);
    }

    [Fact]
    public void A_marker_for_an_existing_but_uncited_source_is_not_removed()
    {
        AiComposeSourceV1[] sources = [new(1, "SENTETIK", "v1", AsOf, "{\"count\":42}"),
            new(2, "SENTETIK", "v1", AsOf, "{\"count\":42}")];

        Assert.False(AiGroundingValidator.IsSupported(new("[2] SENTETIK 42 adet.", [1], 0), sources));
        Assert.True(AiGroundingValidator.IsSupported(new("[2] SENTETIK 42 adet.", [2], 0), sources));
    }

    [Fact]
    public async Task A_negative_source_number_does_not_support_an_unsigned_answer()
    {
        var store = new InMemoryAiGatewayStore(Company);
        var composer = new CountingComposer(AiModelPlacementV1.OnPremises) { Text = "[1] SENTETIK fark: 42 adet.", Cited = [1] };

        var result = await AiGatewayTestDoubles.Gateway(ReadyOptions(), store, [composer])
            .ComposeAsync(Request(grounding: [Item("{\"fark\":-42}")]));

        Assert.Equal(AiGatewayStatusV1.CannotAnswer, result.Status);
        Assert.Equal(AiGatewayCannotAnswerReasonsV1.Unsupported, result.CannotAnswerReason);
        Assert.Null(result.Answer);
    }
}

using System.Text.Json;
using GoymenERP.Api.Ai.External;
using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D78 / AI-T5: the single last gate in front of the external AI wire. A body without a masking clearance, a body
/// whose decoded strings (nested JSON included) still hold personal data, a raw data URI or an uncleared image is refused
/// and nothing reaches the transport. SENTETIK values only.
/// </summary>
public sealed class AiExternalEgressGateTests
{
    private static readonly Uri Endpoint = new("https://ai.example.invalid/v1");

    [Fact]
    public async Task A_request_without_a_masking_clearance_is_refused_and_nothing_is_sent()
    {
        var transport = new RecordingTransport();
        var gate = new AiExternalEgressGateV1(transport);

        await Assert.ThrowsAsync<AiExternalEgressRefusedException>(() => gate.SendAsync(Request("{\"q\":\"SENTETIK 10 adet\"}"), CancellationToken.None));

        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task A_clean_masked_body_passes_once()
    {
        var transport = new RecordingTransport();
        using var session = Session();
        var masked = session.MaskFreeText("Sayın Örnekoğlu 1.250,00 TL tutarinda 40 adet istedi")!;

        await new AiExternalEgressGateV1(transport).SendAsync(
            Request(JsonSerializer.Serialize(new { q = masked })) with { Clearance = new AiEgressClearanceV1(session) },
            CancellationToken.None);

        Assert.Single(transport.Requests);
    }

    [Theory]
    [InlineData("{\"q\":\"sentetik@example.invalid\"}")]
    [InlineData("{\"q\":\"0 500 000 00 00\"}")]
    [InlineData("{\"m\":[{\"content\":\"{\\\"question\\\":\\\"Ahmet \\\\u00D6rnekoglu\\\"}\"}]}")]
    [InlineData("{\"q\":\"data:image/png;base64,AAAA\"}")]
    [InlineData("{\"m\":[{\"type\":\"image\",\"source\":{\"type\":\"base64\",\"data\":\"AAAA\"}}]}")]
    [InlineData("not json")]
    public async Task Residual_personal_data_or_an_uncleared_image_is_refused(string body)
    {
        var transport = new RecordingTransport();
        using var session = Session();

        await Assert.ThrowsAsync<AiExternalEgressRefusedException>(() => new AiExternalEgressGateV1(transport).SendAsync(
            Request(body) with { Clearance = new AiEgressClearanceV1(session) }, CancellationToken.None));

        Assert.Empty(transport.Requests);
    }

    [Theory]
    [InlineData("document")]
    [InlineData("file")]
    [InlineData("input_file")]
    [InlineData("input_audio")]
    public void A_binary_part_no_inspector_clears_is_refused(string partType)
    {
        using var session = Session();

        Assert.False(AiExternalEgressGateV1.IsClean("{\"m\":[{\"type\":\"" + partType + "\",\"data\":\"AAAA\"}]}",
            new AiEgressClearanceV1(session)));
    }

    [Fact]
    public void A_long_opaque_string_is_refused_as_binary_content()
    {
        using var session = Session();

        Assert.False(AiExternalEgressGateV1.IsClean(JsonSerializer.Serialize(new { q = new string('A', 300) }), new AiEgressClearanceV1(session)));
    }

    [Fact]
    public void A_closed_type_refuses_only_a_body_that_still_holds_a_recognizable_value()
    {
        using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
            new AiEgressContentSwitchesV1([AiEgressContentTypeV1.Margin], "SENTETIK-POLICY"));

        Assert.False(AiExternalEgressGateV1.IsClean("{\"q\":\"SENTETIK marj %12\"}", new AiEgressClearanceV1(session)));
        Assert.True(AiExternalEgressGateV1.IsClean("{\"q\":\"SENTETIK 40 adet\"}", new AiEgressClearanceV1(session)));
    }

    [Fact]
    public void A_closed_free_text_type_refuses_every_text_body()
    {
        using var session = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
            new AiEgressContentSwitchesV1([AiEgressContentTypeV1.FreeText], "SENTETIK-POLICY"));

        Assert.False(AiExternalEgressGateV1.IsClean("{\"q\":\"SENTETIK 40 adet\"}", new AiEgressClearanceV1(session)));
    }

    [Fact]
    public void A_dated_model_identifier_from_configuration_is_not_taken_for_a_number()
    {
        using var session = Session();

        Assert.True(AiExternalEgressGateV1.IsClean(
            JsonSerializer.Serialize(new { model = "sentetik-model-4-5-20250101", messages = new[] { new { content = "SENTETIK 40 adet" } } }),
            new AiEgressClearanceV1(session)));
        Assert.False(AiExternalEgressGateV1.IsClean(
            JsonSerializer.Serialize(new { messages = new[] { new { model = "sentetik-4-5-20250101" } } }),
            new AiEgressClearanceV1(session)));
    }

    [Fact]
    public void An_image_counts_only_when_the_inspector_cleared_it_and_the_image_switch_is_open()
    {
        using var open = Session();
        using var closed = new AiPersonalDataMaskingSessionV1(AiPersonalDataDictionaryV1.Empty,
            new AiEgressContentSwitchesV1([AiEgressContentTypeV1.Image], "SENTETIK-POLICY"));
        var body = "{\"m\":[{\"type\":\"image\",\"source\":{\"type\":\"base64\",\"data\":\"AAAA\"}}]}";

        var clearance = new AiEgressClearanceV1(open);
        Assert.False(clearance.TryAdmitImage(new AiImageInspectionV1(AiImageInspectionOutcomeV1.Unverifiable)));
        Assert.False(clearance.TryAdmitImage(new AiImageInspectionV1(AiImageInspectionOutcomeV1.ContainsPersonalData)));
        Assert.False(AiExternalEgressGateV1.IsClean(body, clearance));
        Assert.True(clearance.TryAdmitImage(new AiImageInspectionV1(AiImageInspectionOutcomeV1.Cleared)));
        Assert.True(AiExternalEgressGateV1.IsClean(body, clearance));

        Assert.False(new AiEgressClearanceV1(closed).TryAdmitImage(new AiImageInspectionV1(AiImageInspectionOutcomeV1.Cleared)));
    }

    [Fact]
    public async Task The_registered_image_inspector_cannot_clear_anything()
    {
        var inspection = await new UnavailableAiImagePersonalDataInspector().InspectAsync(new byte[] { 1 }, "image/png");

        Assert.Equal(AiImageInspectionOutcomeV1.Unverifiable, inspection.Outcome);
    }

    [Fact]
    public async Task The_registered_dictionary_source_is_unavailable_so_free_text_never_leaves()
    {
        Assert.Null(await new UnconfiguredAiPersonalDataDictionarySource().ReadAsync());
    }

    private static AiPersonalDataMaskingSessionV1 Session() =>
        new(AiPersonalDataDictionaryV1.Empty, AiEgressContentSwitchesV1.AllOpen("SENTETIK-POLICY"));

    private static AiExternalHttpRequestV1 Request(string body) => new(Endpoint, new Dictionary<string, string>(), body);

    private sealed class RecordingTransport : IAiExternalTransportV1
    {
        public bool EgressAvailable => true;

        public List<AiExternalHttpRequestV1> Requests { get; } = [];

        public Task<AiExternalHttpResponseV1> SendAsync(AiExternalHttpRequestV1 request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new AiExternalHttpResponseV1(200, "{}"));
        }
    }
}

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.External;

/// <summary>An image offered to a structured call. It leaves only if the local inspector clears it (AI-D78).</summary>
public sealed record AiStructuredImageInputV1(string MediaType, ReadOnlyMemory<byte> Content)
{
    public override string ToString() => $"{nameof(AiStructuredImageInputV1)}({MediaType}, {Content.Length} bytes)";
}

/// <summary>
/// One provider-neutral structured call (AI-D80). <see cref="Text"/> is raw company text: the service masks it with
/// the caller's session before anything is built. The answer must be one JSON object matching <see cref="JsonSchema"/>.
/// </summary>
public sealed record AiStructuredExtractionRequestV1(
    string SystemInstruction,
    string Text,
    IReadOnlyList<AiStructuredImageInputV1> Images,
    string SchemaName,
    JsonObject JsonSchema)
{
    /// <summary>Server correlation of the caller's request (logs only; never sent to the provider).</summary>
    public string? CorrelationId { get; init; }

    public override string ToString() => $"{nameof(AiStructuredExtractionRequestV1)}({SchemaName}, text: redacted, images: {Images?.Count ?? 0})";
}

public enum AiStructuredExtractionStatusV1
{
    Extracted = 1,

    /// <summary>No provider is ready (none selected, attestations, key, egress or activation missing).</summary>
    NotReady = 2,

    /// <summary>AI-D78: the content may not leave (masker unsure, free text closed, nothing left to send).</summary>
    EgressRefused = 3,

    /// <summary>The provider failed or answered outside the schema. The caller continues with the normal form.</summary>
    Failed = 4,
}

/// <summary>
/// The structured answer with personal-data tokens already restored on the server. <see cref="ImagesWithheld"/> counts
/// images the inspector did not clear (never sent).
/// </summary>
public sealed record AiStructuredExtractionResultV1(
    AiStructuredExtractionStatusV1 Status,
    JsonObject? Answer,
    string? ProviderName,
    int UsageUnits,
    int ImagesWithheld,
    string? FailureCode)
{
    /// <summary>The provider model that actually answered (configuration value), for the answer receipt and audit.</summary>
    public string? ModelName { get; init; }

    /// <summary>How many provider calls this result took (1, or 2 when the backup answered).</summary>
    public int Attempts { get; init; } = 1;

    /// <summary>"provider/model" of the call that answered, or null when none did.</summary>
    public string? ServedBy => ProviderName is null ? null : $"{ProviderName}/{ModelName}";

    public static AiStructuredExtractionResultV1 Of(AiStructuredExtractionStatusV1 status, int imagesWithheld = 0, string? failure = null) =>
        new(status, null, null, 0, imagesWithheld, failure);

    public override string ToString() =>
        $"{nameof(AiStructuredExtractionResultV1)}({Status}, provider: {ProviderName}, units: {UsageUnits}, answer: redacted)";
}

/// <summary>
/// AI-D80: the provider-neutral structured-output caller shared by document extraction and the external composer.
/// Primary = <see cref="AiExternalOptions.ActiveProvider"/>; when its call fails (not when the content is refused) and a
/// ready <see cref="AiExternalOptions.FallbackProvider"/> exists, the backup is tried once. Every call is masked with the
/// caller's AI-D78 session, images pass the local inspector, and the request goes through
/// <see cref="AiExternalEgressGateV1"/>. No key, body or answer is logged.
/// </summary>
public sealed partial class AiExternalStructuredModelV1(
    IOptions<AiRuntimeOptions> runtimeOptions,
    IAiExternalEgressPolicySourceV1 policySource,
    IOptionsMonitor<AiExternalOptions> options,
    IEnumerable<IAiExternalProtocolAdapterV1> adapters,
    AiExternalEgressGateV1 gate,
    IErpSecretReaderV1 secrets,
    IAiImagePersonalDataInspectorV1 imageInspector,
    IHostEnvironment environment,
    ILogger<AiExternalStructuredModelV1>? logger = null)
{
    /// <summary>Image media types a provider call may carry (raster only; no vector, document or container formats).</summary>
    private static readonly HashSet<string> AllowedImageMediaTypes = new(StringComparer.Ordinal) { "image/png", "image/jpeg" };

    private readonly IAiExternalProtocolAdapterV1[] adapters = adapters.ToArray();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaNamePattern();

    /// <summary>Readiness of the primary (or a named) entry with the same gates as the planner.</summary>
    public AiExternalResolutionV1 Evaluate(string? providerName = null)
    {
        var current = options.CurrentValue;
        var resolution = AiExternalProviderResolver.ResolveNamed(current, providerName ?? current?.ActiveProvider, adapters);
        if (resolution.Readiness != AiExternalReadinessV1.Ready || resolution.Config is null) return resolution;
        if (!gate.EgressAvailable) return new AiExternalResolutionV1(AiExternalReadinessV1.EgressUnavailable, null);
        if (environment.IsProduction() && string.IsNullOrWhiteSpace(current!.ProductionActivationRef))
            return new AiExternalResolutionV1(AiExternalReadinessV1.ProductionActivationMissing, null);
        return secrets.TryRead(resolution.Config.ApiKeySecretName) is null
            ? new AiExternalResolutionV1(AiExternalReadinessV1.SecretMissing, null)
            : resolution;
    }

    public bool IsReady => RuntimeAllowsExternal() && Evaluate().Readiness == AiExternalReadinessV1.Ready;

    /// <summary>
    /// Runs the call on the primary; the backup is tried once only when the content certainly did not reach the
    /// primary (it was not ready, the transport had no egress, or the provider answered with an error status before
    /// processing). A timeout, a cut or oversized answer or a model refusal may mean the primary already processed the
    /// content, so the content is not handed to a second processor. Never throws for a provider failure.
    /// </summary>
    public async Task<AiStructuredExtractionResultV1> ExtractAsync(AiStructuredExtractionRequestV1 request,
        AiPersonalDataMaskingSessionV1 session, CancellationToken cancellationToken = default)
    {
        var primary = await ExtractWithAsync(options.CurrentValue?.ActiveProvider, request, session, cancellationToken);
        var contentDidNotReachPrimary = primary.Status == AiStructuredExtractionStatusV1.NotReady
            || (primary.Status == AiStructuredExtractionStatusV1.Failed
                && primary.FailureCode is AiExternalProviderFailuresV1.HttpStatus or AiExternalProviderFailuresV1.EgressUnavailable);
        var backup = options.CurrentValue?.FallbackProvider;
        if (!contentDidNotReachPrimary || string.IsNullOrWhiteSpace(backup)
            || string.Equals(backup, options.CurrentValue?.ActiveProvider, StringComparison.Ordinal))
            return primary;
        (logger ?? NullLogger<AiExternalStructuredModelV1>.Instance).LogInformation(
            "External AI backup provider tried after primary {PrimaryStatus} {FailureCode}. Correlation {CorrelationId}.",
            primary.Status, primary.FailureCode, request.CorrelationId);
        var second = await ExtractWithAsync(backup, request, session, cancellationToken);
        if (second.Status == AiStructuredExtractionStatusV1.NotReady) return primary;
        // Both calls are accounted: units add up and the result names the provider that answered.
        return second with { UsageUnits = second.UsageUnits + primary.UsageUnits, Attempts = primary.Status == AiStructuredExtractionStatusV1.NotReady ? 1 : 2 };
    }

    /// <summary>
    /// The shared caller keeps its own switches: the AI runtime must be on with the External provider kind and the
    /// Settings policy must let external egress out. A consumer that forgets a check still cannot send anything.
    /// </summary>
    private bool RuntimeAllowsExternal()
    {
        if (!AiRuntimeOptionsReader.TryRead(runtimeOptions, out var runtime) || runtime is not { Enabled: true }
            || !string.Equals(runtime.Provider, AiProviderKindsV1.External, StringComparison.Ordinal))
            return false;
        try
        {
            return policySource.Current().ExternalEnabled;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Runs the call on one named entry only (AI-D80 comparison run).</summary>
    public async Task<AiStructuredExtractionResultV1> ExtractWithAsync(string? providerName, AiStructuredExtractionRequestV1 request,
        AiPersonalDataMaskingSessionV1 session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.JsonSchema is null || !SchemaNamePattern().IsMatch(request.SchemaName ?? string.Empty)
            || string.IsNullOrWhiteSpace(request.SystemInstruction))
            throw new ArgumentException("Invalid structured call.", nameof(request));

        if (!RuntimeAllowsExternal()) return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.NotReady);
        var resolution = Evaluate(providerName);
        if (resolution.Readiness != AiExternalReadinessV1.Ready || resolution.Config is not { } config)
            return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.NotReady);

        var clearance = new AiEgressClearanceV1(session);
        var images = new List<AiExternalImagePartV1>();
        var withheld = 0;
        foreach (var image in request.Images ?? [])
        {
            if (image is null || !AllowedImageMediaTypes.Contains(image.MediaType ?? string.Empty))
            {
                withheld++;
                continue;
            }

            var inspection = await imageInspector.InspectAsync(image.Content, image.MediaType!, cancellationToken);
            if (clearance.TryAdmitImage(inspection)) images.Add(new AiExternalImagePartV1(image.MediaType!, image.Content));
            else withheld++;
        }

        var maskedText = string.IsNullOrWhiteSpace(request.Text) ? string.Empty : session.MaskFreeText(request.Text);
        if (maskedText is null || (maskedText.Length == 0 && images.Count == 0))
            return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.EgressRefused, withheld);

        var adapter = adapters.Single(candidate => string.Equals(candidate.Protocol, config.Protocol, StringComparison.Ordinal));
        var apiKey = secrets.TryRead(config.ApiKeySecretName);
        if (apiKey is null) return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.NotReady, withheld);

        var outbound = adapter.BuildStructuredRequest(config, apiKey,
                new AiExternalStructuredCallV1(request.SystemInstruction, maskedText, images, request.SchemaName!, request.JsonSchema))
            with { Clearance = clearance };
        try
        {
            AiExternalHttpResponseV1 response;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(config.Timeout);
                try
                {
                    response = await gate.SendAsync(outbound, timeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new AiExternalProviderException(AiExternalProviderFailuresV1.Timeout);
                }
            }

            if (response?.Body is null) throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
            if (Encoding.UTF8.GetByteCount(response.Body) > config.MaxResponseBytes)
                throw new AiExternalProviderException(AiExternalProviderFailuresV1.ResponseTooLarge);

            var answer = adapter.ReadStructured(response, request.SchemaName!);
            // The schema is enforced on the server too: a provider that ignores it (or a lax tool input) fails closed.
            if (JsonNode.Parse(answer.Json) is not JsonObject raw || !AiJsonSchemaCheckV1.Conforms(raw, request.JsonSchema))
                return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.Failed, withheld,
                    AiExternalProviderFailuresV1.MalformedResponse) with { UsageUnits = Math.Max(0, answer.UsageUnits) };
            var restored = session.RestoreJson(answer.Json, out _);
            return JsonNode.Parse(restored) is JsonObject json
                ? new AiStructuredExtractionResultV1(AiStructuredExtractionStatusV1.Extracted, json, config.Name,
                    Math.Max(0, answer.UsageUnits), withheld, null) { ModelName = config.Model }
                : AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.Failed, withheld,
                    AiExternalProviderFailuresV1.MalformedResponse);
        }
        catch (AiExternalEgressRefusedException)
        {
            return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.EgressRefused, withheld);
        }
        catch (AiExternalProviderException failure)
        {
            return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.Failed, withheld, failure.FailureCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A transport or parsing fault is a failed call, never an error page (AI-D81 (3)).
            return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.Failed, withheld,
                AiExternalProviderFailuresV1.MalformedResponse);
        }
    }
}

/// <summary>
/// Minimal server-side JSON Schema check for structured answers: type (single or list), required, properties,
/// additionalProperties:false, items and enum. Anything it does not understand fails closed.
/// </summary>
public static class AiJsonSchemaCheckV1
{
    private const int MaxDepth = 16;

    public static bool Conforms(JsonNode? value, JsonObject schema) => Check(value, schema, 0);

    private static bool Check(JsonNode? value, JsonObject schema, int depth)
    {
        if (depth > MaxDepth) return false;
        if (schema["type"] is { } type && !TypeMatches(value, type)) return false;
        if (schema["enum"] is JsonArray allowed
            && !allowed.Any(option => JsonNode.DeepEquals(option, value)))
            return false;
        switch (value)
        {
            case JsonObject obj:
                var properties = schema["properties"] as JsonObject;
                if (schema["required"] is JsonArray required
                    && required.Any(name => name is not JsonValue nameValue || !nameValue.TryGetValue<string>(out var key) || !obj.ContainsKey(key)))
                    return false;
                foreach (var (name, child) in obj)
                {
                    if (properties?[name] is JsonObject childSchema)
                    {
                        if (!Check(child, childSchema, depth + 1)) return false;
                    }
                    else if (schema["additionalProperties"] is JsonValue extra && extra.TryGetValue<bool>(out var allowedExtra) && !allowedExtra)
                    {
                        return false;
                    }
                }

                return true;
            case JsonArray array:
                return schema["items"] is not JsonObject itemSchema || array.All(item => Check(item, itemSchema, depth + 1));
            default:
                return true;
        }
    }

    private static bool TypeMatches(JsonNode? value, JsonNode type) => type switch
    {
        JsonValue single when single.TryGetValue<string>(out var name) => Is(value, name),
        JsonArray list => list.Any(item => item is JsonValue single && single.TryGetValue<string>(out var name) && Is(value, name)),
        _ => false,
    };

    private static bool Is(JsonNode? value, string type) => type switch
    {
        "null" => value is null,
        "object" => value is JsonObject,
        "array" => value is JsonArray,
        "string" => value is JsonValue text && text.GetValueKind() == System.Text.Json.JsonValueKind.String,
        "boolean" => value is JsonValue flag && flag.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False,
        "number" => value is JsonValue number && number.GetValueKind() == System.Text.Json.JsonValueKind.Number,
        "integer" => value is JsonValue integer && integer.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && integer.TryGetValue<decimal>(out var amount) && amount == decimal.Truncate(amount),
        _ => false,
    };
}

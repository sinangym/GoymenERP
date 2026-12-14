using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using Microsoft.Extensions.Hosting;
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
    IOptionsMonitor<AiExternalOptions> options,
    IEnumerable<IAiExternalProtocolAdapterV1> adapters,
    IAiExternalTransportV1 transport,
    IErpSecretReaderV1 secrets,
    IAiImagePersonalDataInspectorV1 imageInspector,
    IHostEnvironment environment)
{
    private readonly IAiExternalProtocolAdapterV1[] adapters = adapters.ToArray();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaNamePattern();

    /// <summary>Readiness of the primary (or a named) entry with the same gates as the planner.</summary>
    public AiExternalResolutionV1 Evaluate(string? providerName = null)
    {
        var current = options.CurrentValue;
        var resolution = AiExternalProviderResolver.ResolveNamed(current, providerName ?? current?.ActiveProvider, adapters);
        if (resolution.Readiness != AiExternalReadinessV1.Ready || resolution.Config is null) return resolution;
        if (!transport.EgressAvailable) return new AiExternalResolutionV1(AiExternalReadinessV1.EgressUnavailable, null);
        if (environment.IsProduction() && string.IsNullOrWhiteSpace(current!.ProductionActivationRef))
            return new AiExternalResolutionV1(AiExternalReadinessV1.ProductionActivationMissing, null);
        return secrets.TryRead(resolution.Config.ApiKeySecretName) is null
            ? new AiExternalResolutionV1(AiExternalReadinessV1.SecretMissing, null)
            : resolution;
    }

    public bool IsReady => Evaluate().Readiness == AiExternalReadinessV1.Ready;

    /// <summary>Runs the call on the primary, then once on the backup if the primary failed. Never throws for a provider failure.</summary>
    public async Task<AiStructuredExtractionResultV1> ExtractAsync(AiStructuredExtractionRequestV1 request,
        AiPersonalDataMaskingSessionV1 session, CancellationToken cancellationToken = default)
    {
        var primary = await ExtractWithAsync(options.CurrentValue?.ActiveProvider, request, session, cancellationToken);
        if (primary.Status != AiStructuredExtractionStatusV1.Failed) return primary;
        var backup = options.CurrentValue?.FallbackProvider;
        if (string.IsNullOrWhiteSpace(backup) || string.Equals(backup, options.CurrentValue?.ActiveProvider, StringComparison.Ordinal))
            return primary;
        var second = await ExtractWithAsync(backup, request, session, cancellationToken);
        return second.Status == AiStructuredExtractionStatusV1.NotReady ? primary : second;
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

        var resolution = Evaluate(providerName);
        if (resolution.Readiness != AiExternalReadinessV1.Ready || resolution.Config is not { } config)
            return AiStructuredExtractionResultV1.Of(AiStructuredExtractionStatusV1.NotReady);

        var clearance = new AiEgressClearanceV1(session);
        var images = new List<AiExternalImagePartV1>();
        var withheld = 0;
        foreach (var image in request.Images ?? [])
        {
            var inspection = await imageInspector.InspectAsync(image.Content, image.MediaType, cancellationToken);
            if (clearance.TryAdmitImage(inspection)) images.Add(new AiExternalImagePartV1(image.MediaType, image.Content));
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
                    response = await new AiExternalEgressGateV1(transport).SendAsync(outbound, timeout.Token);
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
            var restored = session.RestoreJson(answer.Json, out _);
            return JsonNode.Parse(restored) is JsonObject json
                ? new AiStructuredExtractionResultV1(AiStructuredExtractionStatusV1.Extracted, json, config.Name,
                    Math.Max(0, answer.UsageUnits), withheld, null)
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

using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Api.Ai.External;

/// <summary>
/// Proof that an outbound body was built from AI-D78-masked content: the masking session of the request and the images
/// that passed the personal-data inspection. Held in memory only; never serialized, logged or audited.
/// </summary>
public sealed class AiEgressClearanceV1
{
    private int clearedImages;

    public AiEgressClearanceV1(AiPersonalDataMaskingSessionV1 session)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public AiPersonalDataMaskingSessionV1 Session { get; }

    public int ClearedImageCount => clearedImages;

    /// <summary>Counts an image only when the inspector cleared it and the administrator left images open (S10).</summary>
    public bool TryAdmitImage(AiImageInspectionV1 inspection)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        if (inspection.Outcome != AiImageInspectionOutcomeV1.Cleared || !Session.Switches.IsOpen(AiEgressContentTypeV1.Image))
            return false;
        clearedImages++;
        return true;
    }

    public override string ToString() => $"{nameof(AiEgressClearanceV1)}(images: {clearedImages})";
}

public enum AiImageInspectionOutcomeV1
{
    /// <summary>The inspector saw no personal data in the image.</summary>
    Cleared = 1,

    /// <summary>The image shows personal data (a face, a name, a phone number, an identity card...).</summary>
    ContainsPersonalData = 2,

    /// <summary>No inspector, or the inspector could not decide. AI-D78: an image that cannot be checked is not sent.</summary>
    Unverifiable = 3,
}

public sealed record AiImageInspectionV1(AiImageInspectionOutcomeV1 Outcome);

/// <summary>
/// AI-D78 implementation note: an image or photo passes the same personal-data check before it may leave, and an image
/// that cannot be checked is not sent. The inspection runs inside the company. No inspector is installed yet: the
/// registered <see cref="UnavailableAiImagePersonalDataInspector"/> answers unverifiable, so no image leaves.
/// </summary>
public interface IAiImagePersonalDataInspectorV1
{
    Task<AiImageInspectionV1> InspectAsync(ReadOnlyMemory<byte> content, string mediaType, CancellationToken cancellationToken = default);
}

public sealed class UnavailableAiImagePersonalDataInspector : IAiImagePersonalDataInspectorV1
{
    public Task<AiImageInspectionV1> InspectAsync(ReadOnlyMemory<byte> content, string mediaType, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AiImageInspectionV1(AiImageInspectionOutcomeV1.Unverifiable));
}

/// <summary>
/// The company's person names and counterparties for the AI-D78 masker, read inside the company for the current
/// request. <c>null</c> means the lists could not be read: free text is then not sent (fail-closed).
/// </summary>
public interface IAiPersonalDataDictionarySourceV1
{
    Task<AiPersonalDataDictionaryV1?> ReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Registered default until the owner read ports exist (Identity users, Counterparty titles and contacts, personnel):
/// unavailable, so no free text leaves.
/// </summary>
public sealed class UnconfiguredAiPersonalDataDictionarySource : IAiPersonalDataDictionarySourceV1
{
    public Task<AiPersonalDataDictionaryV1?> ReadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<AiPersonalDataDictionaryV1?>(null);
}

/// <summary>
/// AI-D78 / AI-T5: the single last gate in front of the wire. Every external model call (planner, composer, document
/// extraction, evaluation) goes through <see cref="SendAsync"/>; nothing else may call
/// <see cref="IAiExternalTransportV1.SendAsync"/> (architecture test). The gate refuses a request that carries no
/// masking clearance, decodes every string of the JSON body (nested JSON included) and runs the residual personal-data
/// check of the request's own masking session on it, and refuses when the body holds more images than were cleared.
/// A refusal sends nothing and names no value.
/// </summary>
public sealed partial class AiExternalEgressGateV1(IAiExternalTransportV1 transport)
{
    private const int MaxNestedJsonDepth = 4;

    /// <summary>A string this long made only of base64 characters is binary content, not text the masker could check.</summary>
    private const int OpaqueStringMinimumLength = 256;

    /// <summary>
    /// Protocol metadata the adapter writes from reviewed configuration, never from content (the model identifier). Its
    /// value is not text a person typed, and a dated model identifier would otherwise look like a number.
    /// </summary>
    private static readonly HashSet<string> ConfigurationOnlyKeys = new(StringComparer.Ordinal) { "model" };

    private static readonly HashSet<string> ImagePartTypes = new(StringComparer.Ordinal) { "image_url", "image", "input_image" };

    /// <summary>Binary parts no inspector clears today (files, documents, audio): refused outright.</summary>
    private static readonly HashSet<string> UnclearedBinaryPartTypes = new(StringComparer.Ordinal)
    {
        "document", "file", "input_file", "input_audio", "audio",
    };

    [GeneratedRegex(@"\A[A-Za-z0-9+/=_\-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex OpaquePattern();

    public bool EgressAvailable => transport.EgressAvailable;

    public Task<AiExternalHttpResponseV1> SendAsync(AiExternalHttpRequestV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Clearance is not { } clearance || !IsClean(request.JsonBody, clearance))
            throw new AiExternalEgressRefusedException();
        return transport.SendAsync(request, cancellationToken);
    }

    /// <summary>The gate's decision without sending, for tests and the evaluation runner.</summary>
    public static bool IsClean(string jsonBody, AiEgressClearanceV1 clearance)
    {
        ArgumentNullException.ThrowIfNull(clearance);
        if (string.IsNullOrEmpty(jsonBody)) return false;
        var images = 0;
        try
        {
            using var document = JsonDocument.Parse(jsonBody);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in root.EnumerateObject())
                {
                    if (!clearance.Session.Inspect(property.Name).IsClean) return false;
                    // Only the request's own top-level configuration keys are exempt, never a key nested in content.
                    if (ConfigurationOnlyKeys.Contains(property.Name) && property.Value.ValueKind == JsonValueKind.String) continue;
                    if (!Walk(property.Value, clearance, ref images, 0)) return false;
                }
            }
            else if (!Walk(root, clearance, ref images, 0))
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return images <= clearance.ClearedImageCount;
    }

    private static bool Walk(JsonElement element, AiEgressClearanceV1 clearance, ref int images, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (element.TryGetProperty("type", out var partType) && partType.ValueKind == JsonValueKind.String
                    && UnclearedBinaryPartTypes.Contains(partType.GetString()!))
                    return false;
                if (element.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                    && ImagePartTypes.Contains(type.GetString()!))
                {
                    // The image bytes are not text; the clearance count decides. Every other field of the part is still read.
                    images++;
                    foreach (var property in element.EnumerateObject())
                    {
                        if (property.NameEquals("type") || property.NameEquals("image_url") || property.NameEquals("source")) continue;
                        if (!Walk(property.Value, clearance, ref images, depth)) return false;
                    }

                    return true;
                }

                foreach (var property in element.EnumerateObject())
                {
                    if (!clearance.Session.Inspect(property.Name).IsClean) return false;
                    if (!Walk(property.Value, clearance, ref images, depth)) return false;
                }

                return true;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    if (!Walk(item, clearance, ref images, depth)) return false;
                return true;
            case JsonValueKind.String:
                var text = element.GetString()!;
                if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
                if (text.Length >= OpaqueStringMinimumLength && OpaquePattern().IsMatch(text)) return false;
                if (!clearance.Session.Inspect(text).IsClean) return false;
                if (depth < MaxNestedJsonDepth && LooksLikeJson(text))
                {
                    try
                    {
                        using var nested = JsonDocument.Parse(text);
                        return Walk(nested.RootElement, clearance, ref images, depth + 1);
                    }
                    catch (JsonException)
                    {
                        return true;
                    }
                }

                return true;
            default:
                return true;
        }
    }

    private static bool LooksLikeJson(string text)
    {
        var trimmed = text.AsSpan().Trim();
        return trimmed.Length >= 2 && ((trimmed[0] == '{' && trimmed[^1] == '}') || (trimmed[0] == '[' && trimmed[^1] == ']'));
    }
}

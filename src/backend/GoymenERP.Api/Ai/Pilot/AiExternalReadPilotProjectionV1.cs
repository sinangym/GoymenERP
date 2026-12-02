using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;

namespace GoymenERP.Api.Ai.Pilot;

/// <summary>Initial C8 contract: exact reviewed top-level scalar fields only. Unselected owner fields are omitted;
/// a missing selected field, duplicate key or unsupported selected structure refuses the complete result.</summary>
public static class AiExternalReadPilotProjectionV1
{
    public static bool TryProjectApproved(string toolId, string json, IReadOnlyList<AiFieldTagV1> approved, out string? projected)
    {
        projected = null;
        if (approved.Any(field => field is null || !AiExternalReadPilotApprovedScopeV1.Allows(toolId, field.FieldName))
            || !TryProject(json, approved, out var candidate)) return false;
        using var document = JsonDocument.Parse(candidate!);
        if (document.RootElement.EnumerateObject().Any(field => !AiExternalReadPilotApprovedScopeV1.ValidValue(field.Name, field.Value))) return false;
        projected = candidate;
        return true;
    }

    public static bool TryProject(string json, IReadOnlyList<AiFieldTagV1> approved, out string? projected)
    {
        projected = null;
        if (approved.Count == 0 || approved.Any(x => x is null) || approved.Select(x => x.FieldName).Distinct(StringComparer.Ordinal).Count() != approved.Count
            || approved.Any(x => x.NeverEgress || x.SensitiveType != AiSensitiveDataTypeV1.None
                || x.DataClass is not (AiDataClassV1.Public or AiDataClassV1.Internal))) return false;
        try
        {
            var canonical = AiCanonicalJson.Canonicalize(json);
            using var document = JsonDocument.Parse(canonical);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                foreach (var field in approved.OrderBy(x => x.FieldName, StringComparer.Ordinal))
                {
                    if (!document.RootElement.TryGetProperty(field.FieldName, out var value)
                        || value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
                            or JsonValueKind.False or JsonValueKind.Null)) return false;
                    writer.WritePropertyName(field.FieldName);
                    value.WriteTo(writer); // Preserve native decimal tokens; never calculate, parse to double or round.
                }
                writer.WriteEndObject();
            }
            var result = Encoding.UTF8.GetString(buffer.ToArray());
            // These are reviewed structured owner fields, not untagged questions/model text. The native
            // field tags above must attest non-sensitive data; do not misclassify exact counts as phone numbers.
            projected = AiCanonicalJson.Canonicalize(result);
            return true;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException) { return false; }
    }
}

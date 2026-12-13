using System.Text.Json;
using GoymenERP.Api.Ai.Evaluation;
using GoymenERP.Api.Ai.External;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Ai;
using Xunit.Sdk;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D64 test helper (AI Lab plan, AI-T1): scans what a test captured on its way to an external model — planner HTTP
/// bodies, composer requests, or any other text such as recorded events — for a person name, an amount or another
/// sensitive value, and for test-supplied canary strings. JSON is parsed and every string value is checked in decoded
/// form (an escaped <c>ç</c> is still <c>ç</c>), including strings that themselves hold JSON; the raw text is checked
/// as well. A finding fails the test and the message names only its kind and where it was seen, never the value
/// (the same rule as <see cref="AiOutboundTextScreenV1"/>). Not a test class; SENTETIK values only.
/// </summary>
internal static class AiEgressPayloadAssert
{
    private const int MaxNestedJsonDepth = 4;

    public static void Clean(IEnumerable<AiExternalHttpRequestV1> requests, params string[] canaries)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var index = 0;
        foreach (var request in requests)
        {
            Clean(request.JsonBody, $"planner request {index++}", canaries);
        }
    }

    public static void Clean(IEnumerable<AiComposeRequestV1> requests, params string[] canaries)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var index = 0;
        foreach (var request in requests)
        {
            var where = $"composer request {index++}";
            Clean(request.Instruction, where + " instruction", canaries);
            foreach (var source in request.Sources)
            {
                Clean(source.Title, where + $" source {source.Number} title", canaries);
                Clean(source.ContentJson, where + $" source {source.Number} content", canaries);
            }
        }
    }

    /// <summary>Checks one captured text (JSON or plain). Throws on the first finding, naming only its kind.</summary>
    public static void Clean(string? text, string where, params string[] canaries)
    {
        var finding = FirstFinding(text, canaries);
        if (finding is not null)
        {
            throw new XunitException($"AI egress payload check failed: {finding} found in {where}.");
        }
    }

    /// <summary>
    /// Checks only for the canaries, for captured text that legitimately holds dates, ids or counts (recorded security
    /// events, ledger rows, results), where the free-text screen would match a timestamp.
    /// </summary>
    public static void NoCanary(string? text, string where, params string[] canaries)
    {
        ArgumentNullException.ThrowIfNull(canaries);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (DecodedStrings(text, 0).Prepend(text)
            .Any(value => canaries.Any(canary => !string.IsNullOrEmpty(canary) && value.Contains(canary, StringComparison.Ordinal))))
        {
            throw new XunitException($"AI egress payload check failed: canary found in {where}.");
        }
    }

    /// <summary>The kind of the first finding, or null when the text is clean. The matched value is never returned.</summary>
    public static string? FirstFinding(string? text, IReadOnlyCollection<string> canaries)
    {
        ArgumentNullException.ThrowIfNull(canaries);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        foreach (var value in DecodedStrings(text, 0).Prepend(text))
        {
            if (canaries.Any(canary => !string.IsNullOrEmpty(canary) && value.Contains(canary, StringComparison.Ordinal)))
            {
                return "canary";
            }

            var screen = AiOutboundTextScreenV1.Screen(value);
            if (!screen.IsClean)
            {
                return "sensitive-value:" + screen.Findings[0];
            }

            if (new AiEvalPersonNameScreenV1().Screen(value).Count > 0)
            {
                return "person-name";
            }
        }

        return null;
    }

    private static IEnumerable<string> DecodedStrings(string text, int depth)
    {
        if (depth >= MaxNestedJsonDepth || !LooksLikeJson(text))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var found = new List<string>();
            Collect(document.RootElement, found, depth);
            return found;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void Collect(JsonElement element, List<string> found, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    found.Add(property.Name);
                    Collect(property.Value, found, depth);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, found, depth);
                }

                break;
            case JsonValueKind.String:
                var value = element.GetString()!;
                found.Add(value);
                found.AddRange(DecodedStrings(value, depth + 1));
                break;
        }
    }

    private static bool LooksLikeJson(string text)
    {
        var trimmed = text.AsSpan().TrimStart();
        return trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '[');
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Security.SecretStore;

namespace GoymenERP.Api.Ai.External;

/// <summary>
/// Maps the provider-neutral call (system instruction + user content, text out) onto one wire protocol (Issue #66
/// NS-06). An adapter never decides what may leave, never holds a key between calls and never echoes a provider body.
/// </summary>
public interface IAiExternalProtocolAdapterV1
{
    string Protocol { get; }

    bool RequiresProtocolVersion { get; }

    AiExternalHttpRequestV1 BuildRequest(AiExternalProviderConfigV1 config, ErpSecretV1 apiKey, string systemInstruction, string userContent);

    /// <summary>Returns the model's text, or throws <see cref="AiExternalProviderException"/> with a closed code.</summary>
    string ReadText(AiExternalHttpResponseV1 response);

    /// <summary>
    /// AI-D80: a structured-output call (one JSON object that must match <see cref="AiExternalStructuredCallV1.JsonSchema"/>),
    /// optionally with images that already passed the AI-D78 image inspection. The text parts are masked by the caller.
    /// </summary>
    AiExternalHttpRequestV1 BuildStructuredRequest(AiExternalProviderConfigV1 config, ErpSecretV1 apiKey, AiExternalStructuredCallV1 call);

    /// <summary>The structured answer as raw JSON plus the provider-reported usage; closed failure codes otherwise.</summary>
    AiExternalStructuredAnswerV1 ReadStructured(AiExternalHttpResponseV1 response, string schemaName);
}

/// <summary>One image part (already cleared by the local inspector). Bytes are never printed.</summary>
public sealed record AiExternalImagePartV1(string MediaType, ReadOnlyMemory<byte> Content)
{
    public override string ToString() => $"{nameof(AiExternalImagePartV1)}({MediaType}, {Content.Length} bytes)";
}

/// <summary>
/// A provider-neutral structured call: a fixed system instruction, the masked user text, cleared images and the JSON
/// schema of the only accepted answer. <see cref="SchemaName"/> is an identifier (letters, digits, underscore).
/// </summary>
public sealed record AiExternalStructuredCallV1(
    string SystemInstruction,
    string UserText,
    IReadOnlyList<AiExternalImagePartV1> Images,
    string SchemaName,
    JsonObject JsonSchema)
{
    public override string ToString() =>
        $"{nameof(AiExternalStructuredCallV1)}({SchemaName}, text: redacted, images: {Images?.Count ?? 0})";
}

/// <summary>Untrusted structured answer: the JSON object text and the provider-reported input+output tokens.</summary>
public sealed record AiExternalStructuredAnswerV1(string Json, int UsageUnits)
{
    public override string ToString() => $"{nameof(AiExternalStructuredAnswerV1)}(json: redacted, units: {UsageUnits})";
}

internal static class AiExternalJson
{
    internal const string JsonMediaType = "application/json";

    internal static bool IsSuccess(int statusCode) => statusCode is >= 200 and <= 299;

    internal static JsonElement ParseObject(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
            }

            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        }
    }

    internal static int ReadUsage(JsonElement root, params string[] counters)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return 0;
        var total = 0L;
        foreach (var counter in counters)
            if (usage.TryGetProperty(counter, out var value) && value.TryGetInt32(out var number) && number > 0) total += number;
        return (int)Math.Min(int.MaxValue, total);
    }

    internal static string RequireObjectJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? document.RootElement.GetRawText()
                : throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        }
        catch (JsonException)
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        }
    }

    internal static string? ReadString(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(propertyName, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>OpenAI-style chat completions. The request asks the provider not to store the exchange.</summary>
public sealed class OpenAiChatCompletionsProtocolAdapter : IAiExternalProtocolAdapterV1
{
    public string Protocol => AiExternalProtocolsV1.OpenAiChatCompletions;

    public bool RequiresProtocolVersion => false;

    public AiExternalHttpRequestV1 BuildRequest(AiExternalProviderConfigV1 config, ErpSecretV1 apiKey, string systemInstruction, string userContent)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(apiKey);
        var body = new JsonObject
        {
            ["model"] = config.Model,
            ["max_completion_tokens"] = config.MaxOutputTokens,
            ["store"] = false,
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = systemInstruction },
                new JsonObject { ["role"] = "user", ["content"] = userContent },
            },
        };
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Authorization"] = $"Bearer {apiKey.Reveal()}",
            ["Accept"] = AiExternalJson.JsonMediaType,
        };
        return new AiExternalHttpRequestV1(config.Endpoint, headers.AsReadOnly(), body.ToJsonString());
    }

    public string ReadText(AiExternalHttpResponseV1 response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (!AiExternalJson.IsSuccess(response.StatusCode))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.HttpStatus);
        }

        var root = AiExternalJson.ParseObject(response.Body);
        if (!root.TryGetProperty("choices", out var choices)
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        }

        var choice = choices[0];
        if (string.Equals(AiExternalJson.ReadString(choice, "finish_reason"), "length", StringComparison.Ordinal))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.Truncated);
        }

        if (choice.ValueKind != JsonValueKind.Object || !choice.TryGetProperty("message", out var message))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        }

        if (!string.IsNullOrEmpty(AiExternalJson.ReadString(message, "refusal")))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.ModelRefused);
        }

        var content = AiExternalJson.ReadString(message, "content");
        return string.IsNullOrWhiteSpace(content)
            ? throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse)
            : content;
    }

    public AiExternalHttpRequestV1 BuildStructuredRequest(AiExternalProviderConfigV1 config, ErpSecretV1 apiKey, AiExternalStructuredCallV1 call)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(apiKey);
        ArgumentNullException.ThrowIfNull(call);
        var parts = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = call.UserText } };
        foreach (var image in call.Images)
        {
            parts.Add(new JsonObject
            {
                ["type"] = "image_url",
                ["image_url"] = new JsonObject { ["url"] = $"data:{image.MediaType};base64,{Convert.ToBase64String(image.Content.Span)}" },
            });
        }

        var body = new JsonObject
        {
            ["model"] = config.Model,
            ["max_completion_tokens"] = config.MaxOutputTokens,
            ["store"] = false,
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = call.SchemaName,
                    ["strict"] = true,
                    ["schema"] = call.JsonSchema.DeepClone(),
                },
            },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = call.SystemInstruction },
                new JsonObject { ["role"] = "user", ["content"] = parts },
            },
        };
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Authorization"] = $"Bearer {apiKey.Reveal()}",
            ["Accept"] = AiExternalJson.JsonMediaType,
        };
        return new AiExternalHttpRequestV1(config.Endpoint, headers.AsReadOnly(), body.ToJsonString());
    }

    public AiExternalStructuredAnswerV1 ReadStructured(AiExternalHttpResponseV1 response, string schemaName)
    {
        var text = ReadText(response);
        var root = AiExternalJson.ParseObject(response.Body);
        return new AiExternalStructuredAnswerV1(AiExternalJson.RequireObjectJson(text),
            AiExternalJson.ReadUsage(root, "prompt_tokens", "completion_tokens"));
    }
}

/// <summary>Anthropic-style messages. The protocol version header comes from configuration, never a code default.</summary>
public sealed class AnthropicMessagesProtocolAdapter : IAiExternalProtocolAdapterV1
{
    public string Protocol => AiExternalProtocolsV1.AnthropicMessages;

    public bool RequiresProtocolVersion => true;

    public AiExternalHttpRequestV1 BuildRequest(AiExternalProviderConfigV1 config, ErpSecretV1 apiKey, string systemInstruction, string userContent)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(apiKey);
        if (string.IsNullOrWhiteSpace(config.ProtocolVersion))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.NotReady);
        }

        var body = new JsonObject
        {
            ["model"] = config.Model,
            ["max_tokens"] = config.MaxOutputTokens,
            ["system"] = systemInstruction,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = userContent },
            },
        };
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-api-key"] = apiKey.Reveal(),
            ["anthropic-version"] = config.ProtocolVersion,
            ["Accept"] = AiExternalJson.JsonMediaType,
        };
        return new AiExternalHttpRequestV1(config.Endpoint, headers.AsReadOnly(), body.ToJsonString());
    }

    public string ReadText(AiExternalHttpResponseV1 response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (!AiExternalJson.IsSuccess(response.StatusCode))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.HttpStatus);
        }

        var root = AiExternalJson.ParseObject(response.Body);
        if (string.Equals(AiExternalJson.ReadString(root, "stop_reason"), "max_tokens", StringComparison.Ordinal))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.Truncated);
        }

        if (string.Equals(AiExternalJson.ReadString(root, "stop_reason"), "refusal", StringComparison.Ordinal))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.ModelRefused);
        }

        if (!root.TryGetProperty("content", out var blocks) || blocks.ValueKind != JsonValueKind.Array)
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        }

        var text = string.Concat(blocks.EnumerateArray()
            .Where(block => string.Equals(AiExternalJson.ReadString(block, "type"), "text", StringComparison.Ordinal))
            .Select(block => AiExternalJson.ReadString(block, "text") ?? string.Empty));
        return string.IsNullOrWhiteSpace(text)
            ? throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse)
            : text;
    }

    /// <summary>Structured output through one forced tool whose input schema is the answer schema.</summary>
    public AiExternalHttpRequestV1 BuildStructuredRequest(AiExternalProviderConfigV1 config, ErpSecretV1 apiKey, AiExternalStructuredCallV1 call)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(apiKey);
        ArgumentNullException.ThrowIfNull(call);
        if (string.IsNullOrWhiteSpace(config.ProtocolVersion))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.NotReady);
        }

        var content = new JsonArray();
        foreach (var image in call.Images)
        {
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject
                {
                    ["type"] = "base64",
                    ["media_type"] = image.MediaType,
                    ["data"] = Convert.ToBase64String(image.Content.Span),
                },
            });
        }

        content.Add(new JsonObject { ["type"] = "text", ["text"] = call.UserText });
        var body = new JsonObject
        {
            ["model"] = config.Model,
            ["max_tokens"] = config.MaxOutputTokens,
            ["system"] = call.SystemInstruction,
            ["tools"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = call.SchemaName,
                    ["description"] = "Return the extracted fields.",
                    ["input_schema"] = call.JsonSchema.DeepClone(),
                },
            },
            ["tool_choice"] = new JsonObject { ["type"] = "tool", ["name"] = call.SchemaName },
            ["messages"] = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = content } },
        };
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-api-key"] = apiKey.Reveal(),
            ["anthropic-version"] = config.ProtocolVersion,
            ["Accept"] = AiExternalJson.JsonMediaType,
        };
        return new AiExternalHttpRequestV1(config.Endpoint, headers.AsReadOnly(), body.ToJsonString());
    }

    public AiExternalStructuredAnswerV1 ReadStructured(AiExternalHttpResponseV1 response, string schemaName)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (!AiExternalJson.IsSuccess(response.StatusCode))
        {
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.HttpStatus);
        }

        var root = AiExternalJson.ParseObject(response.Body);
        var stop = AiExternalJson.ReadString(root, "stop_reason");
        if (string.Equals(stop, "max_tokens", StringComparison.Ordinal))
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.Truncated);
        if (string.Equals(stop, "refusal", StringComparison.Ordinal))
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.ModelRefused);
        if (!root.TryGetProperty("content", out var blocks) || blocks.ValueKind != JsonValueKind.Array)
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);

        var uses = blocks.EnumerateArray()
            .Where(block => string.Equals(AiExternalJson.ReadString(block, "type"), "tool_use", StringComparison.Ordinal)
                && string.Equals(AiExternalJson.ReadString(block, "name"), schemaName, StringComparison.Ordinal))
            .ToArray();
        if (uses.Length != 1 || !uses[0].TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object)
            throw new AiExternalProviderException(AiExternalProviderFailuresV1.MalformedResponse);
        return new AiExternalStructuredAnswerV1(input.GetRawText(), AiExternalJson.ReadUsage(root, "input_tokens", "output_tokens"));
    }
}

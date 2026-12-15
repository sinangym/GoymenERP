using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.DocumentDrafts;

/// <summary>
/// WP-B3 configuration (section <c>Ai:DocumentDrafts</c>). Off by default; it also needs <c>Ai:Enabled</c>. The bounds
/// are technical parser limits (ASSUMPTION-AI-DRAFT-LIMITS-1: aligned with the Purchasing invoice reader's technical
/// bounds), changeable from configuration; while enabled, a missing or non-positive bound keeps the feature
/// unavailable instead of falling back to an invented value. The local model (tier 4) has its own switch and stays
/// off until the hardware decision (OPEN-014).
/// </summary>
public sealed class AiDocumentDraftOptions
{
    public const string SectionName = "Ai:DocumentDrafts";

    public bool Enabled { get; set; }

    public bool LocalModelEnabled { get; set; }

    /// <summary>
    /// AI-D78/AI-D83: the external model tier (after the deterministic tiers; also reads a photo when no local OCR exists).
    /// Off by default; also needs a ready external provider. Every value it gives stays "doğrulanmadı".
    /// </summary>
    public bool ExternalModelEnabled { get; set; }

    /// <summary>AI-D83: at most this many short questions per draft. Required (positive) while the external tier is on.</summary>
    public int? MaxClarifyingQuestions { get; set; }

    /// <summary>At most this many options per question. Required (positive) while the external tier is on.</summary>
    public int? MaxQuestionOptions { get; set; }

    public int? MaxDocumentBytes { get; set; }

    public long? MaxExpandedBytes { get; set; }

    public int? MaxLines { get; set; }

    public int? MaxCellCharacters { get; set; }

    public int? MaxTextLength { get; set; }

    /// <summary>
    /// AI-D40: how long an unlinked draft source stays active before it becomes passive (decided: 90 days). Required while
    /// enabled; the shipped value is the decided one.
    /// </summary>
    public TimeSpan? UnlinkedSourcePassivateAfter { get; set; }
}

public sealed record AiDocumentDraftLimits(
    int MaxDocumentBytes,
    long MaxExpandedBytes,
    int MaxLines,
    int MaxCellCharacters,
    int MaxTextLength,
    bool LocalModelEnabled,
    TimeSpan UnlinkedSourcePassivateAfter)
{
    /// <summary>The external tier with its question bounds; null keeps the tier off (fail-closed when bounds are missing).</summary>
    public AiDocumentExternalTierLimits? ExternalTier { get; init; }
}

public sealed record AiDocumentExternalTierLimits(int MaxClarifyingQuestions, int MaxQuestionOptions);

public static class AiDocumentDraftOptionsReader
{
    /// <summary>Null while disabled, unreadable or incomplete (fail-closed); the caller reports which.</summary>
    public static AiDocumentDraftLimits? TryResolve(IOptions<AiDocumentDraftOptions> options, out bool enabled)
    {
        ArgumentNullException.ThrowIfNull(options);
        AiDocumentDraftOptions? value;
        try
        {
            value = options.Value;
        }
        catch (InvalidOperationException)
        {
            enabled = true; // an unreadable section is misconfigured, never silently "off"
            return null;
        }

        enabled = value?.Enabled == true;
        if (value is not { Enabled: true }
            || value.MaxDocumentBytes is not > 0
            || value.MaxExpandedBytes is not > 0
            || value.MaxLines is not > 0
            || value.MaxCellCharacters is not > 0
            || value.MaxTextLength is not > 0
            || value.UnlinkedSourcePassivateAfter is not { } passivateAfter
            || passivateAfter <= TimeSpan.Zero)
        {
            return null;
        }

        return new AiDocumentDraftLimits(value.MaxDocumentBytes.Value, value.MaxExpandedBytes.Value, value.MaxLines.Value,
            value.MaxCellCharacters.Value, value.MaxTextLength.Value, value.LocalModelEnabled, passivateAfter)
        {
            ExternalTier = value.ExternalModelEnabled && value.MaxClarifyingQuestions is > 0 && value.MaxQuestionOptions is > 0
                ? new AiDocumentExternalTierLimits(value.MaxClarifyingQuestions.Value, value.MaxQuestionOptions.Value)
                : null,
        };
    }
}

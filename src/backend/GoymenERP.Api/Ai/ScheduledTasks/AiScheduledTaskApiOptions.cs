using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Self-service admission only; no schedule, active limit, budget or worker default.</summary>
public sealed class AiScheduledTaskApiOptions
{
    public const string SectionName = "Ai:ScheduledTasks";
    public bool Enabled { get; set; }

    public static bool IsEnabled(IOptions<AiScheduledTaskApiOptions>? options)
    {
        try { return options?.Value?.Enabled == true; }
        catch (InvalidOperationException) { return false; }
    }
}

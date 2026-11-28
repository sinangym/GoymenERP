using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Self-service admission only. AI-D53 supplies the configurable initial limit, never a budget or activation.</summary>
public sealed class AiScheduledTaskApiOptions
{
    public const string SectionName = "Ai:ScheduledTasks";
    public bool Enabled { get; set; }
    public const int DecidedInitialMaximumActiveMorningTasks = 1;
    /// <summary>AI-D53: counted by the native task store per owner and company. Invalid/null closes admission.</summary>
    public int? MaximumActiveMorningTasks { get; set; } = DecidedInitialMaximumActiveMorningTasks;

    public static bool IsEnabled(IOptions<AiScheduledTaskApiOptions>? options)
    {
        try { return options?.Value?.Enabled == true; }
        catch (InvalidOperationException) { return false; }
    }
}

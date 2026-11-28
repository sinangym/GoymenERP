using System.Globalization;
using System.Text.Json;

namespace GoymenERP.Api.Ai.Pilot;

/// <summary>AI-D57 source boundary; configuration cannot widen the first pilot.</summary>
public static class AiExternalReadPilotApprovedScopeV1
{
    public static bool Allows(string toolId, string field) => toolId switch
    {
        "counterparty.role-counts.v1" => field is "complete" or "activePartyCount" or "customerCount" or "supplierCount" or "tollingCount" or "serviceCount",
        "work.my-tasks.v1" => field is "businessDate" or "complete" or "openCount" or "overdueCount" or "dueTodayCount" or "upcomingCount" or "listedCount",
        "work.inbox-awaiting-me.v1" => field is "complete" or "count" or "overdueCount" or "durationUndefinedCount" or "listedCount",
        _ => false
    };

    public static bool ValidValue(string field, JsonElement value) => field switch
    {
        "complete" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "businessDate" => value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        _ => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0
    };
}

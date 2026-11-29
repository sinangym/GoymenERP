using System.Text.Json;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class OpenApiContractGenerationTests
{
    private static IReadOnlyDictionary<string, string> CombinedEndpointProblemResponses =>
        MergeCompletionExpectedMaps(EndpointProblemResponses, CompletionBusinessEndpointProblemResponses);

    // Keep each owner cohort explicit. Duplicate names fail rather than replacing a reviewed expectation.
    private static IReadOnlyDictionary<string, T> MergeCompletionExpectedMaps<T>(
        IReadOnlyDictionary<string, T> baseline, params IReadOnlyDictionary<string, T>[] additions)
    {
        var result = new Dictionary<string, T>(baseline, StringComparer.Ordinal);
        foreach (var addition in additions)
            foreach (var entry in addition)
                result.Add(entry.Key, entry.Value);
        return result;
    }

    [Fact]
    public void Distinct_success_bodies_remain_bound_to_their_exact_status_codes()
    {
        using var presentOrMissing = JsonDocument.Parse("""
            {"responses":{"200":{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/NativeRecord"}}}},"204":{}}}
            """);
        using var swapped = JsonDocument.Parse("""
            {"responses":{"200":{},"204":{"content":{"application/json":{"schema":{"$ref":"#/components/schemas/NativeRecord"}}}}}}
            """);
        var expected = "status:200=ref:NativeRecord;204=none";
        Assert.Equal(expected, SnapshotSuccessSchema(presentOrMissing.RootElement));
        Assert.NotEqual(expected, SnapshotSuccessSchema(swapped.RootElement));
        Assert.Equal(["NativeRecord"], SuccessSchemaReferences(expected));
    }
}

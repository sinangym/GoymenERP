using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.WorkRuntime;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// K-121: one refused Onaylarım decision answers with Work's own code, and beside it the owner's code when an owner refused it.
/// Work's four-eyes refusal (SAT-D553) keeps its own code and is never repeated as an owner code. The body is the one written to
/// the HTTP response; no SQL, no host.
/// </summary>
public sealed class WorkDecisionRefusalCodeTests
{
    [Theory]
    [InlineData(422, WorkDecisionException.SameActor, "work_decision_same_actor", null)]
    [InlineData(422, "SENTETIK_owner_rate_missing", "work_decision_rejected", "SENTETIK_owner_rate_missing")]
    [InlineData(422, null, "work_decision_rejected", null)]
    [InlineData(400, "SENTETIK_owner_code", "work_decision_invalid", null)]
    [InlineData(409, "SENTETIK_owner_code", null, null)]
    public async Task A_refusal_tells_the_four_eyes_rule_and_an_owners_reason_apart(int status, string? raised, string? code,
        string? ownerCode)
    {
        await using var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        http.Response.Body = body;

        await WorkDecisionEndpoints.Problem(http, new WorkDecisionException(status, raised)).ExecuteAsync(http);

        using var answer = JsonDocument.Parse(body.ToArray());
        string? Text(string name) => answer.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
        Assert.Equal((status, code, ownerCode), (http.Response.StatusCode, Text("code"), Text("ownerCode")));
    }
}

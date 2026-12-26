using System.Text.Json;
using GoymenERP.Api.Errors;
using GoymenERP.Api.OpenApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>K-117: a 503 tells the user its reason only when the code is known and the endpoint publishes it.</summary>
public sealed class ErpServiceUnavailableProblemTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    private const string Known = "settings_provider_unavailable";
    private const string Secret = "Server=secret;Password=do-not-leak";

    [Fact]
    public void Every_reason_an_endpoint_publishes_for_503_has_its_text_and_no_text_is_left_over()
    {
        var published = Endpoints()
            .SelectMany(endpoint => ErpOpenApiContract.PublishedProblemCodes(endpoint, StatusCodes.Status503ServiceUnavailable))
            .Where(code => code is not (ErpProblemCodes.ServiceUnavailable or ErpProblemCodes.TransientConflict))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(published);
        var listed = ErpServiceUnavailableProblemCatalog.Texts.Keys.ToHashSet(StringComparer.Ordinal);
        Assert.True(published.SetEquals(listed),
            $"without a text: {Codes(published.Except(listed))}; without an endpoint: {Codes(listed.Except(published))}");

        static string Codes(IEnumerable<string> codes) => string.Join(", ", codes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void No_text_claims_that_nothing_was_recorded()
    {
        Assert.All(ErpServiceUnavailableProblemCatalog.Texts.Values, text =>
        {
            Assert.False(string.IsNullOrWhiteSpace(text.Title));
            Assert.False(string.IsNullOrWhiteSpace(text.Detail));
            Assert.DoesNotContain("kaydedilmedi", text.Title + text.Detail, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task A_published_reason_keeps_its_code_and_reads_the_listed_text_only()
    {
        var problem = await WriteAsync(Publisher(), Known);

        var expected = ErpServiceUnavailableProblemCatalog.Texts[Known];
        Assert.Equal(Known, problem.GetProperty("code").GetString());
        Assert.Equal(expected.Title, problem.GetProperty("title").GetString());
        Assert.Equal(expected.Detail, problem.GetProperty("detail").GetString());
        AssertNothingElse(problem);
    }

    [Fact]
    public async Task A_reason_the_endpoint_does_not_publish_stays_the_generic_503()
    {
        var other = Endpoints().First(endpoint => !ErpOpenApiContract.PublishesProblemCode(
            endpoint, StatusCodes.Status503ServiceUnavailable, Known));

        AssertGeneric(await WriteAsync(other, Known));
        AssertGeneric(await WriteAsync(null, Known));
    }

    [Theory]
    [InlineData("a_reason_nobody_listed")]
    [InlineData(null)]
    [InlineData(17)]
    public async Task An_unknown_missing_or_malformed_reason_stays_the_generic_503(object? code) =>
        AssertGeneric(await WriteAsync(Publisher(), code));

    [Fact]
    public async Task An_exception_never_passes_a_reason_on() =>
        AssertGeneric(await WriteAsync(Publisher(), Known, new InvalidOperationException(Secret)));

    private IReadOnlyList<Endpoint> Endpoints() => factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

    private Endpoint Publisher() => Endpoints().First(endpoint => ErpOpenApiContract.PublishesProblemCode(
        endpoint, StatusCodes.Status503ServiceUnavailable, Known));

    private static void AssertGeneric(JsonElement problem)
    {
        Assert.Equal(ErpProblemCodes.ServiceUnavailable, problem.GetProperty("code").GetString());
        Assert.Equal("Hizmet geçici olarak kullanılamıyor.", problem.GetProperty("title").GetString());
        AssertNothingElse(problem);
    }

    private static void AssertNothingElse(JsonElement problem)
    {
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.GetProperty("status").GetInt32());
        Assert.False(problem.TryGetProperty("connectionString", out _));
        Assert.False(problem.TryGetProperty("instance", out _));
        Assert.DoesNotContain("do-not-leak", problem.GetRawText(), StringComparison.Ordinal);
    }

    private async Task<JsonElement> WriteAsync(Endpoint? endpoint, object? code, Exception? exception = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var httpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        httpContext.SetEndpoint(endpoint);
        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Body = new MemoryStream();
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = Secret,
            Detail = Secret,
            Instance = Secret,
            Extensions = { ["connectionString"] = Secret },
        };
        if (code is not null) problem.Extensions["code"] = code;

        Assert.True(await scope.ServiceProvider.GetRequiredService<IProblemDetailsService>().TryWriteAsync(
            new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = exception }));

        httpContext.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(httpContext.Response.Body);
        return document.RootElement.Clone();
    }
}

using GoymenERP.Api.Ai.External;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D78 / AI-T5, assembly-level complement of the source guard (GoymenERP.ArchitectureTests): in the compiled API, the
/// only type that receives the external wire through its constructor is the egress gate, and no AI type takes an HTTP
/// client of its own. Reflection over constructors, so aliases or renamed variables do not hide a second path.
/// </summary>
public sealed class AiExternalWireOwnershipTests
{
    private static readonly Type[] ApiTypes = typeof(AiExternalEgressGateV1).Assembly.GetTypes();

    [Fact]
    public void Only_the_gate_takes_the_external_wire_in_its_constructor()
    {
        var owners = ApiTypes
            .Where(type => type.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance)
                .Any(constructor => constructor.GetParameters().Any(parameter => typeof(IAiExternalTransportV1).IsAssignableFrom(parameter.ParameterType))))
            .ToArray();

        Assert.Equal([typeof(AiExternalEgressGateV1)], owners);
    }

    [Fact]
    public void No_ai_type_takes_an_http_client()
    {
        var offenders = ApiTypes
            .Where(type => type.Namespace?.StartsWith("GoymenERP.Api.Ai", StringComparison.Ordinal) == true)
            .Where(type => type.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance)
                .Any(constructor => constructor.GetParameters().Any(parameter =>
                    parameter.ParameterType == typeof(HttpClient)
                    || parameter.ParameterType.FullName == "System.Net.Http.IHttpClientFactory")))
            .Select(type => type.FullName)
            .ToArray();

        Assert.Empty(offenders);
    }
}

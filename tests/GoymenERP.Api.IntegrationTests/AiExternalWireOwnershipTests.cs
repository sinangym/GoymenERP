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
                .Any(constructor => constructor.GetParameters().Any(parameter =>
                    Mentions(parameter.ParameterType, candidate => typeof(IAiExternalTransportV1).IsAssignableFrom(candidate)))))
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
                .Any(constructor => constructor.GetParameters().Any(parameter => Mentions(parameter.ParameterType, candidate =>
                    typeof(HttpClient).IsAssignableFrom(candidate)
                    || candidate.FullName == "System.Net.Http.IHttpClientFactory"))))
            .Select(type => type.FullName)
            .ToArray();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// A service locator inside the AI layer could fetch the wire at run time and bypass the constructor checks above.
    /// </summary>
    /// <remarks>
    /// Reviewed exception: the pilot admission audit opens its own scope to write the audit row in a separate transaction;
    /// it resolves audit and company services only, never the wire (the source guard covers its file).
    /// </remarks>
    private static readonly HashSet<string> ReviewedServiceLocatorUsers = new(StringComparer.Ordinal)
    {
        "GoymenERP.Api.Ai.Pilot.AiExternalReadPilotAdmissionAuditV1",
    };

    [Fact]
    public void No_ai_type_takes_a_service_locator()
    {
        var offenders = ApiTypes
            .Where(type => type.Namespace?.StartsWith("GoymenERP.Api.Ai", StringComparison.Ordinal) == true)
            .Where(type => !ReviewedServiceLocatorUsers.Contains(type.FullName ?? string.Empty))
            .Where(type => type.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance)
                .Any(constructor => constructor.GetParameters().Any(parameter => Mentions(parameter.ParameterType, candidate =>
                    candidate == typeof(IServiceProvider)
                    || candidate.FullName == "Microsoft.Extensions.DependencyInjection.IServiceScopeFactory"))))
            .Select(type => type.FullName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void A_wrapped_wire_is_still_seen()
    {
        Assert.True(Mentions(typeof(Lazy<IAiExternalTransportV1>), IsWire));
        Assert.True(Mentions(typeof(Func<IAiExternalTransportV1>), IsWire));
        Assert.True(Mentions(typeof(IEnumerable<IAiExternalTransportV1>), IsWire));
        Assert.True(Mentions(typeof(IAiExternalTransportV1[]), IsWire));
        Assert.False(Mentions(typeof(Lazy<string>), IsWire));

        static bool IsWire(Type candidate) => typeof(IAiExternalTransportV1).IsAssignableFrom(candidate);
    }

    /// <summary>The type itself, an array element or any generic argument (Lazy, Func, IEnumerable, options...).</summary>
    private static bool Mentions(Type type, Func<Type, bool> predicate)
    {
        if (predicate(type)) return true;
        if (type.HasElementType && type.GetElementType() is { } element && Mentions(element, predicate)) return true;
        return type.IsGenericType && type.GetGenericArguments().Any(argument => Mentions(argument, predicate));
    }
}

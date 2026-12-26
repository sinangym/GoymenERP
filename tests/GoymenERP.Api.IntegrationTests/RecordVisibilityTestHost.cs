using System.Linq.Expressions;
using System.Reflection;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006: the synthetic persons of the record visibility acceptance tests over the real host composition. The proposed "all records"
/// names are not catalogued yet, so the services under test are bound to a catalogued one (<see cref="AllRecords"/>) that only the
/// manager holds; every other name is granted to everyone, so what a representative cannot see is the separation's doing. SENTETIK.
/// </summary>
internal static class RecordVisibilityTestHost
{
    public const string AllRecords = ErpPermissions.OrganizationSitesRead;
    public const string FirstRep = "0a1b2c3d-0000-4000-8000-000000000001";
    public const string SecondRep = "0a1b2c3d-0000-4000-8000-000000000002";
    public const string Manager = "0a1b2c3d-0000-4000-8000-000000000003";

    public static void BindPerson(IServiceCollection services)
    {
        services.AddScoped<SyntheticPerson>();
        Replace<ICurrentUser>();
        Replace<IErpAuthorityRevalidationService>();

        // A scope without a synthetic person (a real HTTP request of the data set-up) keeps the host's own service.
        void Replace<T>() where T : class
        {
            var own = services.Last(descriptor => descriptor.ServiceType == typeof(T));
            services.AddScoped<T>(provider => provider.GetRequiredService<SyntheticPerson>() is { UserId: not null } person
                ? (T)(object)person
                : (T)(own.ImplementationFactory?.Invoke(provider)
                    ?? ActivatorUtilities.CreateInstance(provider, own.ImplementationType!)));
        }
    }

    public static AsyncServiceScope Person(IServiceProvider services, Guid company, string actor, string correlation)
    {
        var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
        var person = scope.ServiceProvider.GetRequiredService<SyntheticPerson>();
        (person.UserId, person.Company) = (actor, company);
        scope.ServiceProvider.GetRequiredService<ICorrelationContext>().Set(correlation, null, "Web", "127.0.0.1", "SENTETIK-agent");
        return scope;
    }

    /// <summary>The same person outside a host, for a service built by hand: an <c>ICurrentUser</c> and its authority.</summary>
    public static object StandalonePerson(string actor, Guid company) => new SyntheticPerson { UserId = actor, Company = company };

    /// <summary>Binds a service that holds the proposed name itself to the catalogued one.</summary>
    public static T Bound<T>(T service) where T : notnull
    {
        for (var type = service.GetType(); type is not null; type = type.BaseType)
        {
            type.GetProperty("RecordsAllReadPermission", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                ?.SetValue(service, AllRecords);
        }

        return service;
    }

    /// <summary>
    /// A plain, well-formed value of the type: "1" for texts (a version, a number), one item in a list, null when optional.
    /// <paramref name="known"/> answers first, for the module's own types.
    /// </summary>
    public static object? Sample(Type type, DateOnly day, Func<Type, object?> known, int depth = 0)
    {
        if (known(type) is { } own) return own;
        if (type == typeof(string)) return "1";
        if (type == typeof(Guid)) return Guid.NewGuid();
        if (type == typeof(int)) return 1;
        if (type == typeof(long)) return 1L;
        if (type == typeof(bool)) return false;
        if (type == typeof(DateOnly)) return day;
        if (type == typeof(CancellationToken)) return CancellationToken.None;
        if (Nullable.GetUnderlyingType(type) is not null) return null;
        if (typeof(Delegate).IsAssignableFrom(type))
        {
            var invoke = type.GetMethod("Invoke")!;
            return invoke.ReturnType != typeof(Task) ? null : Expression.Lambda(type, Expression.Constant(Task.CompletedTask, typeof(Task)),
                invoke.GetParameters().Select(x => Expression.Parameter(x.ParameterType))).Compile();
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var element = type.GetGenericArguments()[0];
            var items = Array.CreateInstance(element, 1);
            items.SetValue(Sample(element, day, known, depth + 1), 0);
            return items;
        }

        if (type.IsValueType) return Activator.CreateInstance(type);
        if (depth > 3 || type.IsAbstract) return null;
        var constructor = type.GetConstructors().OrderByDescending(x => x.GetParameters().Length).First();
        return constructor.Invoke([.. constructor.GetParameters().Select(x => Sample(x.ParameterType, day, known, depth + 1))]);
    }

    /// <summary>Every name for everyone, company-wide; the "all records" name only for the manager.</summary>
    private sealed class SyntheticPerson : ICurrentUser, IErpAuthorityRevalidationService
    {
        public Guid Company { get; set; }
        public bool IsAuthenticated => UserId is not null;
        public string? UserId { get; set; }
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid>([Company]);

        public bool CanAccessCompany(Guid companyId) => companyId == Company;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ScopeOf(permission));

        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<AuthorityRevalidationBatch?>(new AuthorityRevalidationBatch(companyId, UserId!, new AuthorizationSnapshot("SENTETIK",
                new HashSet<Guid>([companyId]), permissions.ToDictionary(x => x, ScopeOf))));

        private PermissionScope ScopeOf(string permission) => permission == AllRecords && UserId != Manager
            ? PermissionScope.Denied
            : PermissionScope.Denied with { IsGranted = true, IsCompanyWide = true };
    }
}

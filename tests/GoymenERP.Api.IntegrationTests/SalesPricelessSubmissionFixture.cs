using GoymenERP.Modules.Sales.Application;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Soru 11 FIXTURE EXCEPTION (reviewers: deliberate, test hosts only). The real host requires a unit price on every line before an
/// order is sent for approval. A few pre-Soru-11 real-route facts (header, quantity, line and approval revisions) store synthetic orders
/// with no price; their test hosts — and only theirs — wrap the composed <see cref="SalesDraftService"/> with the internal, test-only
/// switch. The production composition is untouched and pinned by
/// <c>Soru11_a_priceless_order_is_refused_over_http_naming_the_line_and_passes_the_rule_once_priced_on_real_sql</c>.
/// </summary>
internal static class SalesPricelessSubmissionFixture
{
    public static void Apply(IServiceCollection services)
    {
        var composed = services.Last(descriptor => descriptor.ServiceType == typeof(SalesDraftService));
        var factory = composed.ImplementationFactory ?? throw new InvalidOperationException("SalesDraftService is not factory-composed.");
        services.Add(ServiceDescriptor.Describe(typeof(SalesDraftService),
            provider => ((SalesDraftService)factory(provider)).WithPricelessSubmissionForSyntheticTestFixtures(), composed.Lifetime));
    }
}

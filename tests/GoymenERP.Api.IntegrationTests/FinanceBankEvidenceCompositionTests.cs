using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed class FinanceBankEvidenceCompositionTests
{
    [Fact]
    public async Task Explicit_synthetic_host_issuer_is_removable_and_native_services_allow_missing_issuer_composition()
    {
        await using var fixture = new GoymenErpApiFactory();
        using (var synthetic = fixture.Services.CreateScope())
            Assert.IsType<SyntheticFinanceBankEvidence>(synthetic.ServiceProvider.GetRequiredService<IFinanceBankTransactionEvidenceV1>());

        await using var missing = fixture.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.RemoveAll<IFinanceBankTransactionEvidenceV1>()));
        using var scope = missing.Services.CreateScope();
        Assert.Null(scope.ServiceProvider.GetService<IFinanceBankTransactionEvidenceV1>());
        // An absent provider must remain optional in composition. Native finalization, not a fabricated fallback,
        // returns unavailable (covered by the native credit missing-proof/retry/replay behavior test).
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IManualReceiptService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IManualBankPaymentService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IExpensePaymentService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICashTransferService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICustomerInstrumentService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IFinanceCreditMovementServiceV1>());
    }
}

using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

/// <summary>YOL-D259: the opening cut-off read and the e-invoice number shape used to list candidates. SENTETIK only.</summary>
public sealed class FinanceOpeningCutoffTests
{
    [Theory]
    [InlineData("SNT2026000000001", true)]
    [InlineData("A1B2026123456789", true)]
    [InlineData("snt2026000000001", false)]
    [InlineData("SNT202600000001", false)]
    [InlineData("SNT20260000000012", false)]
    [InlineData("SN-2026000000001", false)]
    [InlineData("SNT2026A00000001", false)]
    [InlineData(" SNT2026000000001", false)]
    [InlineData("SENTETIK-17", false)]
    public void The_e_invoice_number_shape_is_three_letters_or_digits_the_year_and_nine_digits(string value, bool official) =>
        Assert.Equal(official, FinanceInvoiceOpenItemAdmissionService.OfficialNumberFormat(value));

    [Fact]
    public async Task Without_the_host_adapter_the_cutoff_is_unavailable_and_never_guessed()
    {
        var port = new UnavailableFinanceOpeningCutoffDateReadPort();
        var answer = await port.ReadAsync(Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6c09"));
        Assert.Equal((FinanceOpeningCutoffDateStatusV1.Unavailable, (DateOnly?)null,
                FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered),
            (answer.Status, answer.CutoffDate, answer.UnavailableCode));
        await Assert.ThrowsAsync<ArgumentException>(() => port.ReadAsync(Guid.Empty));
    }

    [Fact]
    public async Task The_production_registration_answers_the_cutoff_unavailable_not_registered()
    {
        var services = new ServiceCollection();
        services.AddFinanceServices();
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IFinanceOpeningCutoffDateReadPortV1));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var answer = await scope.ServiceProvider.GetRequiredService<IFinanceOpeningCutoffDateReadPortV1>()
            .ReadAsync(Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6c09"));
        Assert.Equal((FinanceOpeningCutoffDateStatusV1.Unavailable, (DateOnly?)null,
                FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered),
            (answer.Status, answer.CutoffDate, answer.UnavailableCode));
    }
}

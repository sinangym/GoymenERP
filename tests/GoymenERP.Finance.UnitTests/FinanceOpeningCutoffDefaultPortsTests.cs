using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// Q-19 küçük paket (a) and kural + YOL-D152: until a host adapter is registered, Finance's opening defaults never assume
/// a date. The count of dependent acceptances is read by Finance's own real port. SENTETIK company.
/// </summary>
public sealed class FinanceOpeningCutoffDefaultPortsTests
{
    private static readonly Guid Company = Guid.Parse("7f000000-0000-0000-0000-000000000001");

    private static T Default<T>() where T : class
    {
        var services = new ServiceCollection();
        services.AddFinanceServices();
        var descriptor = Assert.Single(services, item => item.ServiceType == typeof(T));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        return (T)Activator.CreateInstance(descriptor.ImplementationType!)!;
    }

    [Fact]
    public async Task The_unregistered_late_transfer_deadline_is_unavailable_not_registered_and_needs_a_company()
    {
        var port = Default<IFinanceOpeningLateTransferDeadlineReadPortV1>();
        Assert.Equal(new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable, null,
            FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered), await port.ReadAsync(Company));
        await Assert.ThrowsAsync<ArgumentException>(() => port.ReadAsync(Guid.Empty));
    }

    [Fact]
    public async Task The_unregistered_cutoff_date_default_assumes_nothing()
    {
        Assert.Equal(new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.Unavailable, null,
            FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered),
            await Default<IFinanceOpeningCutoffDateReadPortV1>().ReadAsync(Company));
    }
}

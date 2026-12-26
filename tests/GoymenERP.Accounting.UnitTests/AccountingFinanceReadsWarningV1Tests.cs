using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingFinanceReadsWarningV1Tests
{
    [Fact]
    public void A_host_without_a_Finance_read_names_it_once_and_a_complete_one_stays_silent()
    {
        var missing = new Host(typeof(IManualReceiptService), typeof(ICashTransferService));
        _ = new AccountingFinanceReadsWarningV1(missing, missing);
        var complete = new Host(typeof(IManualReceiptService), typeof(ICashTransferService), typeof(IExpensePaymentService));
        _ = new AccountingFinanceReadsWarningV1(complete, complete);

        var (level, text) = Assert.Single(missing.Lines);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(nameof(IExpensePaymentService), text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(IManualReceiptService), text, StringComparison.Ordinal);
        Assert.Empty(complete.Lines);
    }

    private sealed class Host(params Type[] services) : IServiceProviderIsService, ILogger<AccountingFinanceReadsWarningV1>
    {
        public List<(LogLevel, string)> Lines { get; } = [];

        public bool IsService(Type serviceType) => services.Contains(serviceType);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }
}

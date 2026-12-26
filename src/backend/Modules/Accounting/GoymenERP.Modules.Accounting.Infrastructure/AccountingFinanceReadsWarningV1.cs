using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// AG-078: Accounting runs without Finance's reads, but then no Finance source gets a rule and every one waits. A host composed that way
/// says so once, when the rules are first needed, with the names of the missing services only.
/// </summary>
internal sealed class AccountingFinanceReadsWarningV1
{
    private static readonly Type[] Reads = [typeof(IManualReceiptService), typeof(IExpensePaymentService), typeof(ICashTransferService)];

    /// <summary>A singleton: composing it is the one check of the host's life.</summary>
    public AccountingFinanceReadsWarningV1(IServiceProviderIsService registered, ILogger<AccountingFinanceReadsWarningV1> logger)
    {
        var missing = Reads.Where(read => !registered.IsService(read)).Select(read => read.Name).ToArray();
        if (missing.Length > 0)
        {
            logger.LogWarning("Accounting runs without Finance reads {MissingFinanceReads}: Finance sources stay waiting "
                + "(finance_unavailable) and make no journal.", string.Join(", ", missing));
        }
    }
}

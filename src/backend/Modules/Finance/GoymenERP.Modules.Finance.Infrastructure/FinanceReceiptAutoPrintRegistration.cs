using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-113 registration kept out of the shared <c>FinanceModuleExtensions.cs</c>. NOT CALLED YET; the hand-off lists the
/// two lines: the host calls <see cref="AddFinanceReceiptAutoPrint"/>, and <c>CreateManualBankPaymentService</c> passes
/// <c>receiptAutoPrint: FinanceReceiptAutoPrintRegistration.Resolve(provider)</c>. Defaults: switch off, trigger point
/// <see cref="FinanceReceiptAutoPrintTriggerV1.None"/> (OPEN-PRINT-03 not decided). An unknown trigger value fails start.
/// </summary>
public static class FinanceReceiptAutoPrintRegistration
{
    public static IServiceCollection AddFinanceReceiptAutoPrint(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var enabled = configuration[FinanceReceiptAutoPrintOptionsV1.EnabledKey];
        var trigger = configuration[FinanceReceiptAutoPrintOptionsV1.TriggerKey];
        var isEnabled = enabled is null ? false : bool.TryParse(enabled, out var parsedEnabled) ? parsedEnabled
            : throw new InvalidOperationException($"{FinanceReceiptAutoPrintOptionsV1.EnabledKey} geçersiz.");
        var point = string.IsNullOrWhiteSpace(trigger) ? FinanceReceiptAutoPrintTriggerV1.None
            : Enum.TryParse<FinanceReceiptAutoPrintTriggerV1>(trigger, ignoreCase: false, out var parsed) && Enum.IsDefined(parsed)
                && !int.TryParse(trigger, out _) ? parsed
            : throw new InvalidOperationException($"{FinanceReceiptAutoPrintOptionsV1.TriggerKey} geçersiz.");
        services.TryAddSingleton(new FinanceReceiptAutoPrintOptionsV1(isEnabled, point));
        return services;
    }

    public static FinanceReceiptAutoPrintOptionsV1? Resolve(IServiceProvider provider) =>
        provider.GetService<FinanceReceiptAutoPrintOptionsV1>();
}

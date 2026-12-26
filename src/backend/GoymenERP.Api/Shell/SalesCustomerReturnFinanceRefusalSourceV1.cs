using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.Shell;

/// <summary>
/// KT-16 host composition: answers Sales' refusal read from Finance's own record of the return. Null: Finance knows nothing of
/// it. Anything Sales could not read safely (another company or return, a version that is no number) throws, so Sales answers 503.
/// </summary>
public sealed class SalesCustomerReturnFinanceRefusalSourceV1(IFinanceCustomerReturnStandingReadPortV1 standing)
    : ISalesCustomerReturnFinanceRefusalSourceV1
{
    public async Task<SalesCustomerReturnFinanceRefusalReadV1?> ReadAsync(Guid companyId, Guid salesCustomerReturnId,
        CancellationToken cancellationToken = default)
    {
        var answer = await standing.ReadAsync(companyId, salesCustomerReturnId, cancellationToken);
        if (answer is null) return null;
        if (answer.CompanyId != companyId || answer.CustomerReturnId != salesCustomerReturnId)
            throw new InvalidOperationException("Finance answered for another customer return.");
        return answer switch
        {
            { Standing: FinanceCustomerReturnStandingV1.Accepted, LatestRefusal: null } =>
                new(companyId, salesCustomerReturnId, SalesCustomerReturnFinanceStateV1.Accepted, null),
            { Standing: FinanceCustomerReturnStandingV1.Refused, LatestRefusal: { } refusal } =>
                new(companyId, salesCustomerReturnId, SalesCustomerReturnFinanceStateV1.Refused, Fact(refusal)),
            _ => throw new InvalidOperationException("Finance's answer for the customer return is contradictory."),
        };
    }

    private static SalesCustomerReturnFinanceRefusalFactV1 Fact(FinanceCustomerReturnRefusalV1 refusal)
    {
        if (!long.TryParse(refusal.DocumentVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0)
            throw new InvalidOperationException("Finance's refusal names no readable version of the customer return.");
        var permanence = refusal.Permanence switch
        {
            FinanceCustomerReturnRefusalPermanenceV1.Permanent => SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent,
            FinanceCustomerReturnRefusalPermanenceV1.Temporary => SalesCustomerReturnFinanceRefusalPermanenceV1.Temporary,
            _ => throw new InvalidOperationException("Finance's refusal has an unknown permanence."),
        };
        return new(refusal.RefusalId, refusal.Code, permanence, refusal.RefusedAtUtc, version, null);
    }
}

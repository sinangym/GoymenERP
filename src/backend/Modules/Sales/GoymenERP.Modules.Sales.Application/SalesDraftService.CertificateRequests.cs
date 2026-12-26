using System.Globalization;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// SAT-D556: the wire check of a line's certificate request, before anything is read or recorded: omitted, or exactly one
/// of the four shared codes (<see cref="MaterialCertificateRequestsV1"/>), else 422 on <c>{prefix}[i].certificateRequest</c>. The
/// domain repeats the rule (<c>SalesOrderDraft.RequireCertificateRequest</c>) for every other caller.
/// </summary>
public sealed partial class SalesDraftService
{
    private static void RequireCertificateRequests(IReadOnlyList<string?>? codes, string prefix)
    {
        if (codes is null) return;
        for (var index = 0; index < codes.Count; index++)
        {
            if (codes[index] is { } code && !MaterialCertificateRequestsV1.IsKnown(code))
            {
                throw new SalesDraftServiceException(422, "validation_failed",
                    [new(string.Create(CultureInfo.InvariantCulture, $"{prefix}[{index}].certificateRequest"), SalesRuleCodes.CertificateRequestUnknown)]);
            }
        }
    }
}

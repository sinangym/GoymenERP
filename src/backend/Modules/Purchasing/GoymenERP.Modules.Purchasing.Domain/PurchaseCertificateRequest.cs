using GoymenERP.BuildingBlocks.Certificates;

namespace GoymenERP.Modules.Purchasing.Domain;

/// <summary>
/// ALS-D169: every purchase request and order line names the material certificate it asks for with the shared codes
/// (<see cref="MaterialCertificateRequestsV1"/>). Only the REQUEST: the certificate that arrived is a separate record of the module
/// that owns it, and a request blocks no approval, receipt or invoice.
/// </summary>
internal static class PurchaseCertificateRequest
{
    public static void Require(string code, string parameterName)
    {
        if (!MaterialCertificateRequestsV1.IsKnown(code))
        {
            throw new ArgumentException("İstenen sertifika seçeneği bilinmiyor.", parameterName);
        }
    }
}

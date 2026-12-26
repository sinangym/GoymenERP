using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>D list finding: the Cari presentation of the list page's customers (see <see cref="SalesListPartyDisplays"/>).</summary>
public sealed partial class SalesCustomerReturnService
{
    private ISalesPartyDisplaySourceV1? partyDisplays;

    /// <summary>Composes the customers' name read of the list (null leaves the list naming parties by identity).</summary>
    public SalesCustomerReturnService WithPartyDisplays(ISalesPartyDisplaySourceV1? source)
    {
        partyDisplays = source;
        return this;
    }
}

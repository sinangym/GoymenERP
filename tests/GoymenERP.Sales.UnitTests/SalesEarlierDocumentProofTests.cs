using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>ALS-D99(3): when a sales invoice is offered to Finance as closing an earlier document.</summary>
public sealed class SalesEarlierDocumentProofTests
{
    [Fact]
    public void Only_an_invoice_whose_every_line_continues_an_order_closes_an_earlier_document()
    {
        Assert.True(SalesEarlierDocumentProofV1.Closes([Guid.NewGuid(), Guid.NewGuid()]));
        Assert.False(SalesEarlierDocumentProofV1.Closes([Guid.Empty]));
        Assert.False(SalesEarlierDocumentProofV1.Closes([Guid.NewGuid(), Guid.Empty]));
        Assert.False(SalesEarlierDocumentProofV1.Closes([]));
    }
}

using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// The goods-receipt queue over a SYNTHETIC owner: the order read's fence before the read, the supplier presentation in one batch
/// per page, kilograms and pieces each in their own row, no amount on the wire, and a bad page or cursor is a 400.
/// </summary>
public sealed partial class PurchasingOrderReadServiceV1Tests
{
    [Fact]
    public async Task Awaiting_receipt_rows_carry_their_own_unit_kind_and_the_supplier_names_of_one_batch()
    {
        var displays = new StubDisplaySource
        {
            Answer = new(PurchasingSupplierDisplayBatchOutcomeV1.Success,
                [new(SupplierA, "TED-001", "Tedarikçi A", null), new(SupplierB, "TED-002", "Tedarikçi B", null)]),
        };
        var fixture = new Fixture(new StubOrderSource(), displays);
        fixture.AwaitingReceipts.Rows =
        [
            Row(SupplierA, 1, PurchaseAwaitingReceiptUnitKindsV1.Kilogram, "1000", "600", "400", new DateOnly(2026, 12, 28)),
            Row(SupplierA, 2, PurchaseAwaitingReceiptUnitKindsV1.Piece, "10", "0", "10", null),
            Row(SupplierB, 1, PurchaseAwaitingReceiptUnitKindsV1.Kilogram, "50", "0", "50", null),
        ];
        fixture.AwaitingReceipts.NextCursor = "next";

        var page = await fixture.Service.ListAwaitingReceiptAsync(3, null);

        Assert.Equal(3, page.Items.Count);
        Assert.Equal("next", page.NextCursor);
        Assert.Equal(["TED-001", "TED-001", "TED-002"], page.Items.Select(item => item.Supplier.Code));
        Assert.Equal(["Kilogram", "Piece", "Kilogram"], page.Items.Select(item => item.UnitKind));
        Assert.Equal(("1000", "600", "400", new DateOnly(2026, 12, 28)),
            (page.Items[0].Ordered, page.Items[0].Received, page.Items[0].Remaining, page.Items[0].DeliveryDate));
        Assert.Single(displays.Requests);
        Assert.Equal((3, (string?)null), fixture.AwaitingReceipts.Asked);
        // No amount travels: the view has no price, amount or currency member.
        Assert.DoesNotContain(typeof(PurchaseAwaitingReceiptItemViewV1).GetProperties(),
            property => property.Name.Contains("Price", StringComparison.Ordinal) || property.Name.Contains("Amount", StringComparison.Ordinal)
                || property.Name.Contains("Currency", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Awaiting_receipt_needs_the_order_read_before_any_read_and_refuses_a_bad_page_or_cursor()
    {
        var displays = new StubDisplaySource { Answer = new(PurchasingSupplierDisplayBatchOutcomeV1.Success, []) };
        var fixture = new Fixture(new StubOrderSource(), displays);
        fixture.Authority.Granted = false;
        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => fixture.Service.ListAwaitingReceiptAsync(10, null));
        Assert.Equal(403, denied.Status);
        Assert.Equal(0, fixture.AwaitingReceipts.Calls);

        fixture.Authority.Granted = true;
        foreach (var (size, cursor) in new[] { (0, (string?)null), (101, null), (10, ""), (10, " "), (10, new string('x', 513)) })
        {
            var bad = await Assert.ThrowsAsync<PurchasingServiceException>(() => fixture.Service.ListAwaitingReceiptAsync(size, cursor));
            Assert.Equal((400, "validation_failed"), (bad.Status, bad.Code));
        }

        fixture.AwaitingReceipts.RefuseCursor = true;
        var foreign = await Assert.ThrowsAsync<PurchasingServiceException>(() => fixture.Service.ListAwaitingReceiptAsync(10, "other"));
        Assert.Equal(400, foreign.Status);

        // An empty queue asks Cari nothing.
        fixture.AwaitingReceipts.RefuseCursor = false;
        Assert.Empty((await fixture.Service.ListAwaitingReceiptAsync(10, null)).Items);
        Assert.Empty(displays.Requests);
    }

    [Fact]
    public async Task Awaiting_receipt_fails_closed_on_another_company_row_or_a_missing_supplier_name()
    {
        var displays = new StubDisplaySource
        {
            Answer = new(PurchasingSupplierDisplayBatchOutcomeV1.Success, [new(SupplierA, "TED-001", "Tedarikçi A", null)]),
        };
        var fixture = new Fixture(new StubOrderSource(), displays);
        fixture.AwaitingReceipts.Rows = [Row(SupplierA, 1, "Kilogram", "1", "0", "1", null) with { CompanyId = Guid.NewGuid() }];
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            fixture.Service.ListAwaitingReceiptAsync(10, null))).Status);

        fixture.AwaitingReceipts.Rows = [Row(SupplierB, 1, "Kilogram", "1", "0", "1", null)];
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            fixture.Service.ListAwaitingReceiptAsync(10, null))).Status);
    }

    [Fact]
    public async Task Awaiting_receipt_names_each_product_once_and_an_unreadable_product_keeps_its_row_with_the_reason()
    {
        var displays = new StubDisplaySource
        {
            Answer = new(PurchasingSupplierDisplayBatchOutcomeV1.Success, [new(SupplierA, "TED-001", "Tedarikçi A", null)]),
        };
        var fixture = new Fixture(new StubOrderSource(), displays);
        var named = Row(SupplierA, 1, "Kilogram", "10", "4", "6", null);
        var again = Row(SupplierA, 2, "Piece", "3", "0", "3", null) with { ProductId = named.ProductId };
        var failing = Row(SupplierA, 3, "Kilogram", "5", "0", "5", null);
        var hidden = Row(SupplierA, 4, "Kilogram", "5", "0", "5", null);
        fixture.AwaitingReceipts.Rows = [named, again, failing, hidden];
        fixture.ProductDisplays!.Answers[named.ProductId] = new(PurchasingProductDisplayOutcomeV1.Available, named.ProductId, "3",
            "SAC-2MM", "SENTETIK DKP sac 2 mm");
        fixture.ProductDisplays.Throws.Add(failing.ProductId);
        fixture.ProductDisplays.Answers[hidden.ProductId] = new(PurchasingProductDisplayOutcomeV1.Forbidden, hidden.ProductId, null, null, null);

        var page = await fixture.Service.ListAwaitingReceiptAsync(10, null);

        Assert.Equal(4, page.Items.Count);
        Assert.Equal([("SAC-2MM", "SENTETIK DKP sac 2 mm", (string?)null), ("SAC-2MM", "SENTETIK DKP sac 2 mm", null),
                (null, null, PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable),
                (null, null, PurchaseRequestSourcingProductReasonsV1.DisplayForbidden)],
            page.Items.Select(item => (item.ProductCode, item.ProductName, item.ProductDisplayUnavailableReason)));
        Assert.Equal(3, fixture.ProductDisplays.Calls); // one read per distinct product, never per row

        // Not composed: every row stays, each says the name could not be read.
        fixture.ProductDisplays = null;
        Assert.All((await fixture.Service.ListAwaitingReceiptAsync(10, null)).Items,
            item => Assert.Equal(PurchaseRequestSourcingProductReasonsV1.DisplayUnavailable, item.ProductDisplayUnavailableReason));
    }

    private sealed class StubProductDisplays : IPurchasingProductDisplayPortV1
    {
        public Dictionary<Guid, PurchasingProductDisplayV1> Answers { get; } = [];
        public HashSet<Guid> Throws { get; } = [];
        public int Calls { get; private set; }

        public Task<PurchasingProductDisplayV1> ReadAsync(Guid companyId, Guid productId, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Throws.Contains(productId))
            {
                throw new InvalidOperationException("synthetic product owner failure");
            }

            return Task.FromResult(Answers.TryGetValue(productId, out var answer)
                ? answer
                : new PurchasingProductDisplayV1(PurchasingProductDisplayOutcomeV1.Unavailable, productId, null, null, null));
        }
    }

    private static PurchaseAwaitingReceiptRowV1 Row(Guid supplier, int lineNo, string unitKind, string ordered, string received,
        string remaining, DateOnly? delivery) =>
        new(Company, Guid.NewGuid(), "SAS-2026-000001", supplier, Guid.NewGuid(), lineNo, Guid.NewGuid(), "3", Guid.NewGuid(), unitKind,
            ordered, received, remaining, delivery);

    private sealed class StubAwaitingReceipts : IPurchaseAwaitingReceiptReadPortV1
    {
        public IReadOnlyList<PurchaseAwaitingReceiptRowV1> Rows { get; set; } = [];
        public string? NextCursor { get; set; }
        public bool RefuseCursor { get; set; }
        public int Calls { get; private set; }
        public (int, string?) Asked { get; private set; }

        public Task<PurchaseAwaitingReceiptPageV1> ListAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default)
        {
            Calls++;
            Asked = (pageSize, cursor);
            if (RefuseCursor && cursor is not null)
            {
                throw new ArgumentException("synthetic foreign cursor", nameof(cursor));
            }

            return Task.FromResult(new PurchaseAwaitingReceiptPageV1(Rows, NextCursor));
        }
    }
}

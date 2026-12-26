using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>AG-080 / R6: the payment cap while returned goods await their return invoice (SENTETIK figures, draft §6).</summary>
public sealed partial class FinanceSupplierReturnPaymentCapTests
{
    private static readonly Guid Company = Guid.Parse("c0800000-0000-4000-8000-000000000001");
    private static readonly Guid Currency = Guid.Parse("c0800000-0000-4000-8000-000000000002");

    [Theory]
    [InlineData("480000.00", "96000.00", "384000.00")]
    [InlineData("180000.00", "96000.00", "84000.00")]
    [InlineData("50000.00", "96000.00", "0")]
    [InlineData("0", "96000.00", "0")]
    [InlineData("480000.00", "0", "480000.00")]
    public void The_cap_is_the_outstanding_payable_less_the_pending_return_and_never_below_zero(
        string outstanding, string pending, string cap)
    {
        Assert.True(FinanceExactDecimalText.TryParseNonNegative(pending, out var value));
        var result = FinanceSupplierReturnPaymentCap.Cap([outstanding], value);
        Assert.NotNull(result);
        Assert.True(FinanceExactDecimalText.Equal(cap, result!.Value.Text));
        Assert.Null(FinanceSupplierReturnPaymentCap.Cap(["-1"], value));
    }

    [Fact]
    public async Task Without_a_composed_port_or_for_a_sales_item_nothing_is_capped()
    {
        using var db = Database();
        await FinanceSupplierReturnPaymentCap.RequireAsync(db, null, Company, PurchaseItem(), "480000.00", CancellationToken.None);
        var sales = PurchaseItem();
        sales.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment;
        sales.Direction = FinanceOpenItemDirectionCodes.Receivable;
        await FinanceSupplierReturnPaymentCap.RequireAsync(db, new Port(null), Company, sales, "480000.00", CancellationToken.None);
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("missing")]
    [InlineData("other-currency")]
    [InlineData("throws")]
    public async Task A_composed_port_that_does_not_answer_for_the_invoice_stops_its_payment(string failure)
    {
        using var db = Database();
        var item = PurchaseItem();
        FinanceSupplierReturnPendingResultV1? answer = failure switch
        {
            "unavailable" => new(false, []),
            "missing" => new(true, []),
            "other-currency" => new(true, [new(item.SourceId, Guid.NewGuid(), "0", "1")]),
            _ => null,
        };
        var refused = await Assert.ThrowsAsync<FinanceAllocationPolicyException>(() =>
            FinanceSupplierReturnPaymentCap.RequireAsync(db, new Port(answer), Company, item, "1.00", CancellationToken.None));
        Assert.Equal(FinanceSupplierReturnPaymentCap.UnavailableCode, refused.Code);
    }

    [Theory]
    // Q-06: 100,000.00 invoice, 60,000.00 pending return → 40,000.00 passes, 40,000.01 is refused.
    [InlineData("60000.00", "40000.00", null)]
    [InlineData("60000.00", "40000.01", "finance_payment_exceeds_supplier_return_cap")]
    // No pending return: today's behaviour, even above the open payable (an advance is not refused here).
    [InlineData("0", "150000.00", null)]
    public async Task AG080_a_payment_without_an_invoice_is_checked_against_the_accounts_usable_payable(string pending,
        string amount, string? code)
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var returned = PurchaseItem(party, account, "100000.00");
        var other = PurchaseItem(Guid.NewGuid(), Guid.NewGuid(), "500000.00");
        db.OpenItems.AddRange(returned, other);
        await db.SaveChangesAsync();
        var port = new Recording(returned.SourceId, pending, Currency);

        var refusal = await FinanceSupplierReturnPaymentCap.AccountRefusalAsync(db, port, Company, party, account, Currency, amount,
            CancellationToken.None);

        Assert.Equal(code, refusal?.Issue.Code);
        // Another supplier's invoice is never read.
        Assert.Equal([returned.SourceId], port.Asked);
    }

    private static FinanceOpenItemRow PurchaseItem(Guid party, Guid account, string amount) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
        SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = Guid.NewGuid(),
        SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64), Direction = FinanceOpenItemDirectionCodes.Payable,
        PartyId = party, CompanyAccountId = account, CurrencyId = Currency, OriginalAmountText = amount,
        OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1,
        CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK",
    };

    private sealed class Recording(Guid invoice, string pending, Guid currency) : IFinanceSupplierReturnPendingPortV1
    {
        public List<Guid> Asked { get; } = [];

        public Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken)
        {
            Asked.AddRange(invoiceIds);
            return Task.FromResult(new FinanceSupplierReturnPendingResultV1(true,
                invoiceIds.Select(id => new FinanceSupplierReturnPendingV1(id, currency, id == invoice ? pending : "0", "1")).ToArray()));
        }
    }

    private static FinanceOpenItemRow PurchaseItem() => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
        SourceId = Guid.NewGuid(), Direction = FinanceOpenItemDirectionCodes.Payable, CurrencyId = Currency,
        OriginalAmountText = "480000.00", OutstandingAmountText = "480000.00",
    };

    private sealed class Port(FinanceSupplierReturnPendingResultV1? answer) : IFinanceSupplierReturnPendingPortV1
    {
        public Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken) =>
            answer is null ? throw new InvalidOperationException("SENTETIK read failure") : Task.FromResult(answer);
    }

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}

using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// AG-080 account limit with carried-over payables (SENTETIK / NOT_ENV): while a return is pending, an open opening payable of
/// the same account and currency adds what is still outstanding on it; a cancelled one, another currency or another account
/// adds nothing; an unreadable one makes the whole answer unavailable. The purchase invoice is never counted twice.
/// </summary>
public sealed partial class FinanceSupplierReturnPaymentCapTests
{
    [Theory]
    // kural figures: 480,000.00 − 42,000.00 = 438,000.00 with no opening.
    [InlineData("none", "438000.00", null)]
    [InlineData("none", "438000.01", "finance_payment_exceeds_supplier_return_cap")]
    // + an open 100,000.00 opening payable: 538,000.00.
    [InlineData("open:100000.00", "538000.00", null)]
    [InlineData("open:100000.00", "538000.01", "finance_payment_exceeds_supplier_return_cap")]
    // 30,000.00 of it paid (70,000.00 outstanding): 508,000.00.
    [InlineData("paid:70000.00", "508000.00", null)]
    [InlineData("paid:70000.00", "508000.01", "finance_payment_exceeds_supplier_return_cap")]
    // Never counted: cancelled, another currency, another account.
    [InlineData("cancelled:100000.00", "438000.01", "finance_payment_exceeds_supplier_return_cap")]
    [InlineData("currency:100000.00", "438000.01", "finance_payment_exceeds_supplier_return_cap")]
    [InlineData("account:100000.00", "438000.01", "finance_payment_exceeds_supplier_return_cap")]
    // Unreadable: unavailable, nothing guessed.
    [InlineData("open:unreadable", "0.01", "finance_supplier_return_pending_unavailable")]
    public async Task AG080_opening_payables_raise_the_account_limit_only_by_what_is_open_on_them(string seeded, string amount,
        string? code)
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var item = PurchaseItem(party, account, "480000.00");
        db.OpenItems.Add(item);
        if (seeded != "none")
        {
            var kind = seeded.Split(':')[0];
            var value = seeded.Split(':')[1];
            var opening = PurchaseItem(party, kind == "account" ? Guid.NewGuid() : account, value);
            opening.Id = Guid.NewGuid();
            opening.SourceId = Guid.NewGuid();
            opening.SourceKind = FinanceOpenItemSourceKinds.OpeningPayableInvoice;
            opening.OriginalAmountText = kind == "paid" ? "100000.00" : value;
            opening.Status = kind == "cancelled" ? FinanceOpenItemStatuses.Cancelled : FinanceOpenItemStatuses.Open;
            if (kind == "currency") opening.CurrencyId = Guid.NewGuid();
            db.OpenItems.Add(opening);
        }
        await db.SaveChangesAsync();

        var refusal = await FinanceSupplierReturnPaymentCap.AccountRefusalAsync(db, new Recording(item.SourceId, "42000.00", Currency),
            Company, party, account, Currency, amount, CancellationToken.None, Guid.NewGuid());

        Assert.Equal(code, refusal?.Issue.Code);
    }
}

/// <summary>v7 inceleme: the account lock answers true only on the in-memory store; relational without a transaction is false.</summary>
public sealed class FinanceSupplierReturnCapLockTests
{
    [Fact]
    public async Task The_account_lock_is_true_in_memory_and_false_on_a_relational_store_without_a_transaction()
    {
        var company = new CompanyContext(); company.Set(Guid.Parse("c0800000-0000-4000-8000-000000000011"));
        await using (var memory = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company))
        {
            Assert.True(await FinanceSupplierReturnPaymentCap.LockAccountAsync(memory, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                CancellationToken.None));
        }
        // A relational provider with no transaction answers before it ever opens a connection.
        await using var relational = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
        Assert.False(await FinanceSupplierReturnPaymentCap.LockAccountAsync(relational, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            CancellationToken.None));
    }
}

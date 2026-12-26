using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P1 SENTETIK / NOT_ENV: while a return is pending, the account's usable payable
/// is the open payable less the pending return less the RECORDED supplier payments not yet settled against an invoice. An
/// allocated part is already in the invoice and is not counted twice; a reversed payment, an approved but unrecorded payment and a
/// customer advance refund are not counted; without a pending return nothing changes. The lock and the concurrent case are proven
/// on real SQL.
/// </summary>
public sealed partial class FinanceSupplierReturnPaymentCapTests
{
    [Theory]
    // 480,000.00 payable, 42,000.00 pending return, nothing recorded: 438,000.00 passes, 438,000.01 is refused.
    [InlineData("none", "480000.00", "42000.00", "438000.00", null)]
    [InlineData("none", "480000.00", "42000.00", "438000.01", "finance_payment_exceeds_supplier_return_cap")]
    // A recorded, unallocated 438,000.00 payment: a second 438,000.00 is refused.
    [InlineData("recorded:438000.00", "480000.00", "42000.00", "438000.00", "finance_payment_exceeds_supplier_return_cap")]
    // 200,000.00 recorded: 238,000.00 passes, 238,000.01 is refused.
    [InlineData("recorded:200000.00", "480000.00", "42000.00", "238000.00", null)]
    [InlineData("recorded:200000.00", "480000.00", "42000.00", "238000.01", "finance_payment_exceeds_supplier_return_cap")]
    // The first 200,000.00 allocated to the invoice: the payable is 280,000.00 and the payment counts no more (no double count).
    [InlineData("allocated:200000.00", "280000.00", "42000.00", "238000.00", null)]
    [InlineData("allocated:200000.00", "280000.00", "42000.00", "238000.01", "finance_payment_exceeds_supplier_return_cap")]
    // Half allocated: only the unallocated 100,000.00 counts (payable 380,000.00 − 42,000.00 − 100,000.00 = 238,000.00).
    [InlineData("partly:200000.00", "380000.00", "42000.00", "238000.00", null)]
    [InlineData("partly:200000.00", "380000.00", "42000.00", "238000.01", "finance_payment_exceeds_supplier_return_cap")]
    // A reversed 438,000.00 payment frees its room.
    [InlineData("reversed:438000.00", "480000.00", "42000.00", "438000.00", null)]
    // Approved but not recorded: not counted (the record re-reads under the account lock).
    [InlineData("approved:438000.00", "480000.00", "42000.00", "438000.00", null)]
    // A customer advance refund pays no supplier invoice.
    [InlineData("refund:438000.00", "480000.00", "42000.00", "438000.00", null)]
    // No pending return: behaviour unchanged, even with a recorded payment.
    [InlineData("recorded:438000.00", "480000.00", "0", "480000.00", null)]
    public async Task P1_recorded_unsettled_supplier_payments_use_the_usable_payable_while_a_return_is_pending(string seeded,
        string outstanding, string pending, string amount, string? code)
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var item = PurchaseItem(party, account, "480000.00");
        item.OutstandingAmountText = outstanding;
        db.OpenItems.Add(item);
        if (seeded != "none")
        {
            var kind = seeded.Split(':')[0];
            var value = seeded.Split(':')[1];
            var payment = Guid.NewGuid();
            db.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = payment, CompanyId = Company, PartyId = party, CompanyAccountId = account, TreasuryAccountId = Guid.NewGuid(),
                CurrencyId = Currency, AmountText = value,
                Status = kind == "approved" ? ManualBankPaymentStatuses.Approved : ManualBankPaymentStatuses.Recorded,
                Purpose = kind == "refund" ? (int)ManualBankPaymentPurpose.CustomerAdvanceRefund : (int)ManualBankPaymentPurpose.SupplierPayment,
                Version = 3, ProfileId = "SENTETIK", ProfileVersion = "1", OccurredOn = new(2026, 12, 22), PreparedBy = "SENTETIK",
                PreparedAtUtc = DateTimeOffset.UnixEpoch,
            });
            var unallocated = kind switch
            {
                "allocated" or "reversed" => "0.00",
                "partly" => "100000.00",
                _ => null,
            };
            if (unallocated is not null)
                db.PaymentAllocationStates.Add(new FinancePaymentAllocationStateRow
                {
                    CompanyId = Company, PaymentId = payment, CurrencyId = Currency, OriginalAmountText = value,
                    UnallocatedAmountText = unallocated, Version = 2, UpdatedBy = "SENTETIK", UpdatedAtUtc = DateTimeOffset.UnixEpoch,
                });
        }
        await db.SaveChangesAsync();

        var refusal = await FinanceSupplierReturnPaymentCap.AccountRefusalAsync(db, new Recording(item.SourceId, pending, Currency),
            Company, party, account, Currency, amount, CancellationToken.None, Guid.NewGuid());

        Assert.Equal(code, refusal?.Issue.Code);
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>The employee advance events exactly as Finance's outbox writer stores them; the files are never edited by hand. All data is SENTETIK.</summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private const string AdvancePaid = AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded;
    private const string AdvanceRefunded = AccountingEmployeeAdvanceMovementEventV1.RefundRecorded;

    /// <summary>"key:side:amount" per line (side 1 is debit) for a draft, "?reason" for a visible wait; what closes the receivable of a rejected payment: that payment on a refund, the amount on an offset.</summary>
    [Theory]
    [InlineData("payment-recorded-cash", AdvancePaid, "2597fc55", "employee-advance:1:10000.00 cash:2:10000.00", null)]
    [InlineData("payment-recorded-bank", AdvancePaid, "4ba8697f", "employee-advance:1:10000.00 bank:2:10000.00", null)]
    [InlineData("refund-recorded-advance", AdvanceRefunded, "b1457526", "employee-advance:2:4000.00 cash:1:4000.00", null)]
    [InlineData("refund-recorded-claim-payment", AdvanceRefunded, "25319d68", "rejected-expense-receivable:2:2000.00 cash:1:2000.00", "5e284000-0000-4000-8000-000000000008")]
    [InlineData("refund-recorded-bank", AdvanceRefunded, "d2fd1805", "employee-advance:2:4000.00 bank:1:4000.00", null)]
    [InlineData("claim-offset-advance", AccountingEmployeeExpenseInboxV1.ClaimOffset, "16cb94b0", "?expense_vat_pending", null)]
    [InlineData("claim-offset-claim-payment", AccountingEmployeeExpenseInboxV1.ClaimOffset, "b1a82aae", "?expense_vat_pending", "6000")]
    public async Task Finances_own_employee_advance_payload_is_read_as_it_is_written(string file, string type, string sha256, string expected, string? closed)
    {
        var json = await EmployeeAdvanceGoldenAsync(file, sha256);
        using var parsed = JsonDocument.Parse(json);
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]), companyId: GoldenCompany);
        var company = new CompanyContext();
        company.Set(GoldenCompany);

        await new AccountingEmployeeExpenseInboxConsumerV1(rig.Service, company).HandleAsync(new WorkInboxEventV1(
            AccountingFinancePartyMovementEventV1.SourceName, parsed.RootElement.GetProperty("eventId").GetGuid(), GoldenCompany, type, 1, json,
            DateTimeOffset.UnixEpoch, "SENTETIK-corr", null), CancellationToken.None);

        var write = Assert.Single(rig.Writes);
        Assert.Equal(expected, write.Draft is { } draft
            ? string.Join(' ', draft.Lines.Select(line => FormattableString.Invariant($"{line.MappingKey}:{line.Side}:{line.Amount:0.00}"))) : "?" + write.ReasonCode);
        Assert.Equal(closed, write.Request.Finance!.RefundedReceivableOf?.ToString("D") ?? write.Request.Finance.Expense?.ReceivableAmount);
    }

    /// <summary>The money stayed with the employee: no voucher, whether it left the cash box or the bank.</summary>
    [Theory]
    [InlineData("payment-rejected-money-kept-bank", "fabfde7d", "BankNumberConfirmed")]
    [InlineData("payment-rejected-money-kept-cash", "26cd72bf", "CashPaymentRecorded")]
    public async Task A_payment_rejected_with_the_money_kept_has_a_written_reason_and_no_voucher(string file, string sha256, string basis)
    {
        const string type = "finance.employee-advance.payment-rejected-money-kept.v1";
        using var parsed = JsonDocument.Parse(await EmployeeAdvanceGoldenAsync(file, sha256));

        Assert.Equal(basis, parsed.RootElement.GetProperty("movement").GetProperty("moneyKept").GetProperty("basis").GetString());
        Assert.Equal(AccountingFinanceEventRouteKindV1.NotPosted, AccountingFinanceEventRoutesV1.All[type].Kind);
        Assert.DoesNotContain(AccountingEmployeeExpenseInboxV1.Subscriptions, subscription => subscription.EventType == type);
    }

    [Fact]
    public void Every_employee_advance_golden_payload_is_consumed() => Assert.Equal(9,
        Directory.GetFiles(Path.GetDirectoryName(GoldenPath("GoymenERP.Accounting.UnitTests", "FinanceEmployeeAdvance", "x"))!, "*.json").Length);

    private static async Task<string> EmployeeAdvanceGoldenAsync(string file, string sha256)
    {
        var bytes = await File.ReadAllBytesAsync(GoldenPath("GoymenERP.Accounting.UnitTests", "FinanceEmployeeAdvance", file));
        Assert.StartsWith(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)), StringComparison.Ordinal);
        return Encoding.UTF8.GetString(bytes);
    }
}

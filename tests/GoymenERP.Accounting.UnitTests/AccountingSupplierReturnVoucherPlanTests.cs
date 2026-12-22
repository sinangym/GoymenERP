using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using Keys = GoymenERP.Modules.Accounting.Application.AccountingPostingAccountMappingKeysV1;
using Reasons = GoymenERP.Modules.Accounting.Application.Contracts.AccountingSourceDocumentAdmissionReasonsV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-080: a supplier return takes back the returned net and only the VAT that was not withheld.</summary>
public sealed class AccountingSupplierReturnVoucherPlanTests
{
    private const int Debit = AccountingSourceDocumentSidesV1.Debit;
    private const int Credit = AccountingSourceDocumentSidesV1.Credit;

    /// <summary>10 t at 40 TL/kg, 2 t returned: net 80.000, VAT 16.000, payable 96.000.</summary>
    [Fact]
    public void A_return_without_withholding_debits_the_supplier_and_credits_stock_and_input_vat()
    {
        var plan = AccountingSupplierReturnVoucherPlanV1.Plan(Request(("80000", "16000", "0", "production-input", "20")));

        Assert.Null(plan.RefusalReason);
        Assert.Equal([(Keys.Payable, Debit, 96_000m), (Keys.Inventory, Credit, 80_000m), (Keys.VatInput, Credit, 16_000m)], Lines(plan));
        Assert.Equal("production-input", plan.Lines[1].LinePurpose);
        Assert.Equal("20", plan.Lines[2].VatRateCode);
    }

    /// <summary>Q-06: 100.000, 20 %, 5/10 withheld, a fifth returned. The document waits; the confirmed shape is fixed here.</summary>
    [Fact]
    public void A_withheld_return_waits_and_its_confirmed_shape_corrects_only_the_unwithheld_vat()
    {
        var request = Request(("20000", "4000", "2000", "production-input", "20"));

        var waiting = AccountingSupplierReturnVoucherPlanV1.Plan(request);
        Assert.Equal(Reasons.WithholdingCounterPending, waiting.RefusalReason);
        Assert.Empty(waiting.Lines);
        Assert.Equal([(Keys.Payable, Debit, 22_000m), (Keys.Inventory, Credit, 20_000m), (Keys.VatInput, Credit, 2_000m)],
            Lines(AccountingSupplierReturnVoucherPlanV1.Plan(request, withholdingRuleConfirmed: true)));
    }

    [Fact]
    public void Each_vat_rate_is_corrected_by_its_own_withholding_and_a_fully_withheld_rate_has_no_line()
    {
        var plan = AccountingSupplierReturnVoucherPlanV1.Plan(Request(("1000", "200", "50", "resale", "20"), ("500", "50", "50", "service", "10")), true);

        Assert.Equal([(Keys.Payable, Debit, 1_650m), (Keys.Inventory, Credit, 1_000m), (Keys.Expense, Credit, 500m), (Keys.VatInput, Credit, 150m)], Lines(plan));
        Assert.Equal(plan.Lines.Where(line => line.Side == Debit).Sum(line => line.Amount), plan.Lines.Where(line => line.Side == Credit).Sum(line => line.Amount));
    }

    [Fact]
    public void Another_document_kind_or_disagreeing_totals_are_refused()
    {
        var request = Request(("80000", "16000", "0", "production-input", "20"));

        Assert.Equal(Reasons.DocumentKindUnsupported,
            AccountingSupplierReturnVoucherPlanV1.Plan(request with { DocumentKind = AccountingSourceDocumentKindsV1.PurchaseInvoice }).RefusalReason);
        Assert.Equal(Reasons.TotalsMismatch, AccountingSupplierReturnVoucherPlanV1.Plan(request with
        {
            DocumentTotals = request.DocumentTotals with { Payable = "95999" }, FunctionalTotals = request.FunctionalTotals with { Payable = "95999" },
        }).RefusalReason);
    }

    private static (string, int, decimal)[] Lines(AccountingSourceDocumentPlanV1 plan) =>
        [.. plan.Lines.Select(line => (line.MappingKey, line.Side, line.Amount))];

    private static AccountingSourceDocumentAdmissionRequestV1 Request(params (string Net, string Vat, string Withholding, string Purpose, string Rate)[] rows)
    {
        decimal Sum(Func<(string Net, string Vat, string Withholding, string Purpose, string Rate), string> read) =>
            rows.Sum(row => decimal.Parse(read(row), System.Globalization.CultureInfo.InvariantCulture));
        static string Text(decimal value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (net, vat, withheld) = (Sum(row => row.Net), Sum(row => row.Vat), Sum(row => row.Withholding));
        var totals = new AccountingSourceDocumentTotalsV1(Text(net), Text(vat), Text(withheld), Text(net + vat - withheld));
        var id = Guid.NewGuid();
        return new(Guid.NewGuid(), Guid.NewGuid().ToString("D"), "SENTETIK", null, $"supplier-return-invoice-accounting:{id:D}:1",
            AccountingSupplierReturnVoucherPlanV1.DocumentKind, id, id, 1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, new(2026, 12, 22), null,
            totals, totals, [.. rows.Select((row, index) => new AccountingSourceDocumentLineV1(index + 1, null, row.Purpose, null, row.Rate, row.Net, row.Vat, row.Withholding))]);
    }
}

using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingSourceDocumentAdmissionV1Tests
{
    /// <summary>1,200 net with 200 of transport: the department is unknown, so neither 730, 760 nor 770 is chosen and the steel waits too.</summary>
    [Theory]
    [InlineData("service", "production-input")]
    [InlineData("expense", "production-input")]
    [InlineData("expense", "expense")]
    public async Task A_purchase_invoice_with_a_service_or_expense_line_waits_whole_for_its_department(string purpose, string other)
    {
        var harness = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var source = Purchase();
        source = source with { Lines = [source.Lines[0] with { LinePurpose = other }, source.Lines[1] with { LinePurpose = purpose }] };

        foreach (var answer in new[] { await harness.AdmitAsync(source), await harness.AdmitAsync(source) })
        {
            Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.PurchaseExpenseDepartmentPending, true), (answer.Reason, answer.Retryable));
        }

        Assert.Empty(await harness.DraftsAsync());
    }

    [Fact]
    public async Task Purchase_invoice_keeps_full_input_VAT_and_posts_withholding_payable_separately_without_guessing_accounts()
    {
        var harness = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var request = Purchase();
        var answer = await harness.AdmitAsync(request);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, answer.Outcome);
        var lines = await harness.LinesAsync();
        Assert.Equal(1380m, Assert.Single(lines, x => x.MappingKey == "payable").Amount);
        Assert.Equal(240m, Assert.Single(lines, x => x.MappingKey == "vat-input").Amount);
        Assert.Equal(60m, Assert.Single(lines, x => x.MappingKey == "withholding-payable").Amount);
        Assert.Equal([1000m, 200m], lines.Where(x => x.MappingKey == "inventory").Select(x => x.Amount));
        Assert.Equal(0m, lines.Sum(x => x.Side == AccountingSourceDocumentSidesV1.Debit ? x.Amount : -x.Amount));
        var replay = await harness.AdmitAsync(request);
        Assert.True(replay.IsReplay);
        Assert.Equal(answer.VoucherDraftId, replay.VoucherDraftId);
        Assert.Single(await harness.DraftsAsync());
        Assert.Single(harness.Audit.Events);
    }

    [Fact]
    public async Task Purchase_invoice_without_an_explicit_source_line_purpose_is_refused_and_never_guessed()
    {
        var harness = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var request = Purchase();
        request = request with { Lines = [request.Lines[0] with { LinePurpose = null }, request.Lines[1]] };
        var answer = await harness.AdmitAsync(request);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.LineInvalid, answer.Reason);
        Assert.Empty(await harness.DraftsAsync());
    }

    [Fact]
    public async Task Purchase_mapping_gap_remains_waiting_and_the_same_source_version_is_admitted_after_configuration()
    {
        var harness = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, Missing = "withholding-payable" } };
        var waiting = await harness.AdmitAsync(Purchase());
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, waiting.Reason);
        Assert.True(waiting.Retryable);
        Assert.Empty(await harness.DraftsAsync());
        harness.Mappings.Missing = null;
        var admitted = await harness.AdmitAsync(Purchase());
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, admitted.Outcome);
        Assert.Single(await harness.DraftsAsync());
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Purchase() => Valid(
        lines: [Line(1, "1000", "200", "60", "20") with { LinePurpose = "production-input" },
            Line(2, "200", "40", "0", "20") with { LinePurpose = "resale" }],
        withholding: "60", payable: "1380") with
    {
        DocumentKind = AccountingSourceDocumentKindsV1.PurchaseInvoice,
        IdempotencyKey = AccountingSourceDocumentKindsV1.PurchaseInvoiceKey(Invoice, 1),
    };
}

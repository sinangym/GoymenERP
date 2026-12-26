using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingSourceDocumentAdmissionV1Tests
{
    [Fact]
    public void Quantity_allocation_reuses_exact_money_and_never_leaves_a_negative_last_share()
    {
        var tiny = AccountingFiscalQuantityAllocationV1.Allocate(0.01m, Currency, 2, 100m, Enumerable.Repeat(1m, 100).ToArray());
        Assert.Equal(100, tiny.Count); Assert.Equal(0.01m, tiny.Sum()); Assert.All(tiny, x => Assert.InRange(x, 0m, 0.01m));
        Assert.Equal(0m, tiny[^1]);
        Assert.Equal(new[] { 333.33m, 333.34m, 333.33m }, AccountingFiscalQuantityAllocationV1.Allocate(1000m, Currency, 2, 3m, [1m, 1m, 1m]));
        Assert.Throws<ArgumentException>(() => AccountingFiscalQuantityAllocationV1.Allocate(1m, Currency, 2, 3m, [1m, 1m]));
        Assert.Throws<ArgumentException>(() => AccountingFiscalQuantityAllocationV1.Allocate(0.001m, Currency, 2, 1m, [1m]));
    }
    [Fact]
    public async Task Native_waiting_admission_consumes_quantity_shares_without_changing_source_net_tax_withholding_or_payable()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, Missing = "inventory" } };
        var request = Purchase();
        var proof = new AccountingSourceDocumentQuantityProofV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, Guid.NewGuid(), 7, 3);
        request = request with { Lines = [request.Lines[0] with { QuantityProof = proof }, request.Lines[1]] };
        var original = JsonSerializer.Serialize(request);
        Assert.True((await h.AdmitAsync(request)).Retryable);
        var state = (await h.PostingStateAsync(request))!;
        var source = new AccountingFiscalClassificationSourceV1(Company, request.InvoiceId, proof.SourceLineId, "5", proof.UnitId,
            proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale, proof.Quantity, request.DocumentDate,
            request.Lines[0].ItemType!, request.Lines[0].LinePurpose!, request.SourceDocumentId, request.FinalizedVersion, state, proof);
        var revision = new AccountingFiscalClassificationRevisionV1(source, 1,
            [new("production-input", 3m), new("resale", 1m)], "SENTETIK-classifier", Now, "SENTETIK-classification");
        await h.SeedFiscalClassificationAsync(revision);
        var reads = new FiscalSharesReader(revision);
        h.FiscalClassifications = new(reads, new FiscalMoneyCandidates(), new AccountingAmountScaleVerifier(SyntheticSettings.Scale(Company, 2)));
        h.Mappings.Missing = null;
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await h.AdmitAsync(request)).Outcome);
        var lines = await h.LinesAsync();
        Assert.Equal(new[] { 750m, 250m, 200m }, lines.Where(x => x.MappingKey == "inventory").Select(x => x.Amount));
        Assert.Equal(240m, Assert.Single(lines, x => x.MappingKey == "vat-input").Amount);
        Assert.Equal(60m, Assert.Single(lines, x => x.MappingKey == "withholding-payable").Amount);
        Assert.Equal(1380m, Assert.Single(lines, x => x.MappingKey == "payable").Amount);
        Assert.Equal(original, JsonSerializer.Serialize(request));
        Assert.Contains(proof.SourceLineId.ToString(), Assert.Single(await h.DraftsAsync()).FiscalClassificationVersionsJson!);
        Assert.True((await h.AdmitAsync(request)).IsReplay);
        Assert.Single(await h.DraftsAsync());
    }
    [Fact]
    public async Task Native_tiny_net_keeps_zero_money_quantity_share_without_creating_a_zero_journal_line()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, Missing = "inventory" } };
        var proof = new AccountingSourceDocumentQuantityProofV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100m, Guid.NewGuid(), 7, 3);
        var request = Valid(lines: [Line(1, "0.01", "0", "0", "0") with { LinePurpose = "production-input", QuantityProof = proof }],
            net: "0.01", vat: "0", withholding: "0", payable: "0.01") with
        { DocumentKind = AccountingSourceDocumentKindsV1.PurchaseInvoice, IdempotencyKey = AccountingSourceDocumentKindsV1.PurchaseInvoiceKey(Invoice, 1) };
        Assert.True((await h.AdmitAsync(request)).Retryable);
        var source = new AccountingFiscalClassificationSourceV1(Company, request.InvoiceId, proof.SourceLineId, "5", proof.UnitId,
            proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale, proof.Quantity, request.DocumentDate,
            request.Lines[0].ItemType!, "production-input", request.SourceDocumentId, request.FinalizedVersion, await h.PostingStateAsync(request), proof);
        var revision = new AccountingFiscalClassificationRevisionV1(source, 1,
            [new("production-input", 1m), new("resale", 99m)], "SENTETIK-classifier", Now, "SENTETIK-tiny");
        await h.SeedFiscalClassificationAsync(revision);
        h.FiscalClassifications = new(new FiscalSharesReader(revision), new FiscalMoneyCandidates(), new AccountingAmountScaleVerifier(SyntheticSettings.Scale(Company, 2)));
        h.Mappings.Missing = null;
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await h.AdmitAsync(request)).Outcome);
        var lines = await h.LinesAsync();
        Assert.Equal(2, lines.Count); Assert.All(lines, line => Assert.Equal(0.01m, line.Amount));
        Assert.Equal(0m, lines.Sum(line => line.Side == AccountingSourceDocumentSidesV1.Debit ? line.Amount : -line.Amount));
        Assert.Equal(100m, revision.Shares.Sum(share => share.Quantity)); Assert.Equal(2, revision.Shares.Count);
        Assert.Equal(100m, proof.Quantity); Assert.Equal("0", request.FunctionalTotals.Vat); Assert.Equal("0.01", request.FunctionalTotals.Payable);
    }

    [Fact]
    public async Task Changed_classification_revision_between_resolution_and_native_write_cannot_create_a_stale_voucher()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, Missing = "inventory" } };
        var request = Purchase();
        var proof = new AccountingSourceDocumentQuantityProofV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, Guid.NewGuid(), 7, 3);
        request = request with { Lines = [request.Lines[0] with { QuantityProof = proof }, request.Lines[1]] };
        Assert.True((await h.AdmitAsync(request)).Retryable);
        var source = new AccountingFiscalClassificationSourceV1(Company, request.InvoiceId, proof.SourceLineId, "5", proof.UnitId,
            proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale, proof.Quantity, request.DocumentDate,
            request.Lines[0].ItemType!, request.Lines[0].LinePurpose!, request.SourceDocumentId, request.FinalizedVersion, await h.PostingStateAsync(request), proof);
        var revision = new AccountingFiscalClassificationRevisionV1(source, 1, [new("resale", 4m)], "SENTETIK-classifier", Now, "SENTETIK-classification");
        await h.SeedFiscalClassificationAsync(revision with { Version = 2 });
        h.FiscalClassifications = new(new FiscalSharesReader(revision), new FiscalMoneyCandidates(), new AccountingAmountScaleVerifier(SyntheticSettings.Scale(Company, 2)));
        h.Mappings.Missing = null;
        var refused = await h.AdmitAsync(request);
        Assert.NotEqual(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, refused.Outcome);
        Assert.Empty(await h.DraftsAsync());
    }
    private sealed class FiscalSharesReader(AccountingFiscalClassificationRevisionV1 revision) : IAccountingFiscalClassificationSharesStoreV1
    {
        public Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid sourceDocumentId, Guid sourceLineId, CancellationToken token = default) =>
            Task.FromResult<AccountingFiscalClassificationRevisionV1?>(sourceDocumentId == revision.Source.SourceDocumentId && sourceLineId == revision.Source.SourceLineId ? revision : null);
        public Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
            AccountingCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default) => throw new NotSupportedException();
    }
    private sealed class FiscalMoneyCandidates : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(Currency, "TRY", "SENTETIK TRY")]);
    }
}

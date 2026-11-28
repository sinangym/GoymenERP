using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingSourceDocumentAdmissionV1Tests
{
    [Fact]
    public async Task Optional_quantity_bridge_preserves_the_historical_hash_and_replay_exactly_when_absent()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var request = Purchase();
        var canonical = new
        {
            kind = request.DocumentKind, sourceDocumentId = request.SourceDocumentId.ToString("D"), invoiceId = request.InvoiceId.ToString("D"),
            request.FinalizedVersion, sourceActorId = request.SourceActorId.ToString("D"), partyId = request.PartyId.ToString("D"),
            currencyId = request.CurrencyId.ToString("D"), request.ExchangeRate,
            documentDate = request.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            dueDate = request.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            documentTotals = request.DocumentTotals, functionalTotals = request.FunctionalTotals,
            lines = request.Lines.Select(line => new { line.LineNumber, line.ItemType, line.LinePurpose, line.IsExport,
                line.VatRateCode, line.Net, line.Vat, line.Withholding }).ToArray(),
        };
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var content = JsonSerializer.Serialize(canonical, json) + (request.OfficialInvoiceNo is null ? ""
            : "|official-invoice-no:" + JsonSerializer.Serialize(request.OfficialInvoiceNo, json));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await h.AdmitAsync(request)).Outcome);
        Assert.Equal(hash, Assert.Single(await h.AdmissionsAsync()).RequestHash);
        Assert.True((await h.AdmitAsync(request)).IsReplay);
    }

    [Fact]
    public async Task Present_quantity_proof_is_bound_to_admission_content_and_cannot_be_changed_on_replay()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var request = Purchase();
        var proof = new AccountingSourceDocumentQuantityProofV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, Guid.NewGuid(), 7, 3);
        request = request with { Lines = [request.Lines[0] with { QuantityProof = proof }, request.Lines[1]] };
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await h.AdmitAsync(request)).Outcome);
        Assert.True((await h.AdmitAsync(request)).IsReplay);
        var changed = request with { Lines = [request.Lines[0] with { QuantityProof = proof with { Quantity = 9m } }, request.Lines[1]] };
        var refused = await h.AdmitAsync(changed);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Refused, refused.Outcome);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict, refused.Reason);
        Assert.Single(await h.DraftsAsync());
        Assert.Single(h.Audit.Events);
    }

    [Fact]
    public async Task Malformed_frozen_quantity_is_refused_before_any_voucher_is_created()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var request = Purchase();
        var proof = new AccountingSourceDocumentQuantityProofV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10.123m, Guid.NewGuid(), 7, 2);
        request = request with { Lines = [request.Lines[0] with { QuantityProof = proof }, request.Lines[1]] };
        var answer = await h.AdmitAsync(request);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.LineInvalid, answer.Reason);
        Assert.Empty(await h.DraftsAsync());
    }

    [Fact]
    public async Task Posting_state_uses_the_actual_admission_document_identity_and_company_not_the_invoice_id_as_journal_source()
    {
        var h = new Harness { Mappings = { ExpectedPurpose = AccountingPostingAccountMappingPurposesV1.PurchaseInvoice } };
        var request = Purchase();
        Assert.Null(await h.PostingStateAsync(request));
        var admission = await h.AdmitAsync(request);
        var state = await h.PostingStateAsync(request);
        Assert.NotNull(state);
        Assert.Equal((request.InvoiceId, request.FinalizedVersion, request.SourceDocumentId, "AwaitingPosting", admission.VoucherDraftId),
            (state.InvoiceId, state.FinalizedVersion, state.SourceDocumentId, state.State, state.VoucherId));
        Assert.Null(state.JournalId);
        Assert.Null(await h.PostingStateAsync(request with { SourceDocumentId = Guid.NewGuid() }));
        Assert.Null(await h.PostingStateAsync(request with { FinalizedVersion = request.FinalizedVersion + 1 }));
        Assert.Null(await h.ForCompany(Guid.NewGuid()).PostingStateAsync(request));
        Assert.Single(h.Audit.Events);
    }
}

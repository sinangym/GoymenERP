using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseInvoiceImportAdmissionTests
{
    [Fact]
    public void B3_absent_draft_preserves_the_original_command_hash_and_native_snapshot_bytes()
    {
        var world = new World(); var request = world.Request;
        var legacy = new { request.Source, request.ExpectedInvoiceVersion, request.SupplierPartyId, request.CompanyAccountId,
            request.ExpectedPartyVersion, request.ExpectedAccountVersion, request.CurrencyId, request.Lines, request.Installments };
        Assert.Equal(PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, legacy),
            PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, request with { Draft = null }));
        Assert.DoesNotContain("\"draft\"", JsonSerializer.Serialize(request, PurchasingJson.Options), StringComparison.Ordinal);
        var absentJson = JsonSerializer.Serialize(request, PurchasingJson.Options);
        var explicitNull = JsonSerializer.Deserialize<PurchaseInvoiceImportAdmissionRequestV1>(absentJson[..^1] + ",\"draft\":null}", PurchasingJson.Options)!;
        Assert.Equal(PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, request),
            PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, explicitNull));
        var proof = new PurchaseInvoiceImportProof(world.Id, "native.v1", "{}", "[]", world.Id, 1, world.Id, 1, "[]", null);
        var oldJson = JsonSerializer.Serialize(proof, PurchasingJson.Options);
        Assert.DoesNotContain("draftEvidence", oldJson, StringComparison.Ordinal);
        Assert.Equal(oldJson, JsonSerializer.Serialize(JsonSerializer.Deserialize<PurchaseInvoiceImportProof>(oldJson, PurchasingJson.Options), PurchasingJson.Options));
        var supplied = request with { Draft = new(Guid.NewGuid(), "SENTETIK frozen draft") };
        Assert.NotEqual(PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, request),
            PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, supplied));
        Assert.NotEqual(PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, supplied),
            PurchasingRequestHash.Compute(PurchaseIncomingInvoiceCommandsV1.Record, world.Id, supplied with { Draft = supplied.Draft! with { DraftJson = "tampered" } }));
    }

    [Fact]
    public async Task B3_verified_receipt_is_part_of_the_same_native_snapshot_and_replay_never_reinterprets_the_draft()
    {
        var world = new World(); var proof = new DraftOwner(); world.DraftProof = proof;
        var request = world.Request with { Draft = new(Guid.NewGuid(), "SENTETIK frozen draft") };
        var result = await world.Service.RecordAsync(world.Id, request, World.Metadata);
        var evidence = Assert.IsType<PurchaseInvoiceDraftEvidence>(result.Invoice.Source.ImportProof!.DraftEvidence);
        Assert.Equal(request.Draft!.AnswerId, evidence.AnswerId);
        Assert.Equal(result.Invoice.Source, result.Invoice.Restore().Source);
        Assert.Equal(evidence, world.Saved!.Source.ImportProof!.DraftEvidence);
        var json = JsonSerializer.Serialize(result.Invoice, PurchasingJson.Options);
        Assert.Equal(evidence, JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(json, PurchasingJson.Options)!.Restore().Source.ImportProof!.DraftEvidence);
        proof.Expired = true;
        var replay = await world.Service.RecordAsync(world.Id, request, World.Metadata);
        Assert.True(replay.IsReplay); Assert.Equal(World.Metadata.CorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(evidence, replay.Invoice.Source.ImportProof!.DraftEvidence); Assert.Equal(1, proof.Reads); Assert.Equal(1, world.PreviewReads);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("actor")]
    [InlineData("source")]
    [InlineData("document")]
    [InlineData("version")]
    [InlineData("answer")]
    [InlineData("answerHash")]
    public async Task B3_corrupt_native_draft_evidence_cannot_restore_as_a_valid_record(string defect)
    {
        var world = new World { DraftProof = new DraftOwner() };
        var result = await world.Service.RecordAsync(world.Id, world.Request with { Draft = new(Guid.NewGuid(), "SENTETIK") }, World.Metadata);
        var evidence = result.Invoice.Source.ImportProof!.DraftEvidence!;
        evidence = defect switch
        {
            "company" => evidence with { CompanyId = Guid.NewGuid() }, "actor" => evidence with { ActorId = "other-actor" },
            "source" => evidence with { SourceSha256 = new string('b', 64) }, "document" => evidence with { DocumentId = Guid.NewGuid() },
            "version" => evidence with { DocumentVersion = evidence.DocumentVersion + 1 }, "answer" => evidence with { AnswerId = Guid.Empty },
            _ => evidence with { AnswerSha256 = "bad" },
        };
        var corrupt = result.Invoice with { Source = result.Invoice.Source with { ImportProof = result.Invoice.Source.ImportProof! with { DraftEvidence = evidence } } };
        Assert.Throws<ArgumentException>(() => corrupt.Restore());
    }

    [Fact]
    public async Task B3_missing_proof_port_fails_closed_without_recording_or_silently_dropping_the_draft()
    {
        var world = new World();
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service.RecordAsync(world.Id,
            world.Request with { Draft = new(Guid.NewGuid(), "SENTETIK") }, World.Metadata))).Status);
        Assert.Null(world.Saved); Assert.Equal(0, world.PreviewReads);
    }

    [Fact]
    public async Task B3_precommit_draft_authority_loss_records_neither_invoice_nor_terminal_refusal()
    {
        var proof = new DraftOwner { DenyAfterRead = true }; var world = new World { DraftProof = proof };
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service.RecordAsync(world.Id,
            world.Request with { Draft = new(Guid.NewGuid(), "SENTETIK") }, World.Metadata))).Status);
        Assert.Null(world.Saved); Assert.Equal(0, world.RefusalWrites);
    }

    [Fact]
    public async Task B3_postcommit_authority_loss_withholds_the_response_but_the_same_attempt_recovers_its_original_native_record()
    {
        var proof = new DraftOwner(); var world = new World { DraftProof = proof, AfterSave = () => proof.Denied = true };
        var request = world.Request with { Draft = new(Guid.NewGuid(), "SENTETIK frozen draft") };
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service.RecordAsync(world.Id, request, World.Metadata))).Status);
        var saved = Assert.IsType<PurchaseIncomingInvoiceSnapshot>(world.Saved);
        proof.Denied = false;
        var replay = await world.Service.RecordAsync(world.Id, request, World.Metadata);
        Assert.True(replay.IsReplay); Assert.Same(saved, replay.Invoice); Assert.Equal(1, proof.Reads); Assert.Equal(1, world.PreviewReads);
    }

    private sealed class DraftOwner : IPurchaseInvoiceImportDraftProofV1
    {
        public int Reads; public bool Expired; public bool Denied; public bool DenyAfterRead;
        public async Task RequireStillAuthorizedAsync(Guid companyId, string actorId, Func<CancellationToken, Task> fence, CancellationToken token = default)
        { await fence(token); if (Denied) throw new PurchasingServiceException(403, "forbidden"); }
        public async Task<PurchaseInvoiceDraftEvidence> ReadAsync(Guid companyId, string actorId, PurchaseInvoiceImportPreviewV1 source,
            PurchaseInvoiceImportDraftV1 draft, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            Reads++; await RequireStillAuthorizedAsync(companyId, actorId, fence, token);
            if (Expired) throw new PurchasingServiceException(409, "version_conflict");
            if (DenyAfterRead) Denied = true;
            return new(companyId, actorId, draft.AnswerId, new string('c', 64), source.DocumentId, source.DocumentVersion, source.DocumentSha256);
        }
    }
}

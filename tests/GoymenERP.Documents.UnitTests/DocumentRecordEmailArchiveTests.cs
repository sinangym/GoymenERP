using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Domain;

namespace GoymenERP.Documents.UnitTests;

// Existing vault fixtures and actual native service, not SQL/provider/email-delivery acceptance.
public sealed class DocumentRecordEmailArchiveTests
{
    private static readonly Guid Owner = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static DocumentRecordEmailArchiveRequestV1 Request() => new(Harness.CompanyA, "counterparty.party", Owner,
        Guid.NewGuid(), "outgoing", "SENTETIK konu", "SENTETIK içerik", ["sentetik@example.invalid"], []);
    private static Harness Create(Retention? retention, Harness.SharedWorld world)
    {
        world.Readable.Add((Harness.CompanyA, Owner));
        return new Harness(Harness.CompanyA, new FixedScanner(DocumentScanVerdictV1.Clean), world: world, emailRetention: retention)
            .Grant(ErpPermissions.AiEmailSend, DocumentsPermissionManifestV1.FilesRead, DocumentsPermissionManifestV1.FilesUpload);
    }

    [Fact]
    public async Task Native_archive_uses_existing_vault_immutable_versions_attempts_scan_and_current_owner_policy()
    {
        var world = new Harness.SharedWorld(); var policy = new Retention(); var h = Create(policy, world);
        IDocumentRecordEmailArchiveV1 archive = h.Service; var request = Request();
        var first = await archive.StoreAsync(request, h.Metadata("email-archive"));
        var replay = await archive.StoreAsync(request, h.Metadata("email-archive"));
        Assert.True(replay.IsReplay); Assert.Equal(first.DocumentId, replay.DocumentId);
        Assert.Equal(1, first.VersionNo); Assert.Single(world.Documents); Assert.Single(world.Attempts);
        Assert.Equal(DocumentFileKind.RecordEmail, world.Documents[0].Kind);
        Assert.Equal("Clean", (await h.Service.ListAsync("counterparty.party", Owner)).Items[0].ScanState);
        var read = await archive.ReadAsync(new(Harness.CompanyA, "counterparty.party", Owner, first.DocumentId, first.VersionNo, first.Sha256));
        Assert.Equal(request.Subject, read.Content.Subject); Assert.Equal(request.Body, read.Content.Body);
        Assert.Equal(first.Content.Retention, read.Content.Retention);
        Assert.DoesNotContain(".goymen-email", (await h.Service.ListAsync("counterparty.party", Owner)).Limits.Extensions);
        policy.Version = "2";
        Assert.Equal(409, (await Assert.ThrowsAsync<DocumentServiceException>(() => archive.ReadAsync(
            new(Harness.CompanyA, "counterparty.party", Owner, first.DocumentId, first.VersionNo, first.Sha256)))).Status);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unavailable")]
    [InlineData("foreign")]
    [InlineData("late")]
    public async Task Missing_foreign_or_lost_retention_policy_never_stores_document_metadata_or_attempt(string fault)
    {
        var world = new Harness.SharedWorld(); var policy = fault == "missing" ? null : new Retention { Available = fault != "unavailable", Foreign = fault == "foreign" };
        var h = Create(policy, world);
        if (fault == "late") world.Objects.AfterPut = () => policy!.Available = false;
        Assert.Equal(503, (await Assert.ThrowsAsync<DocumentServiceException>(() =>
            ((IDocumentRecordEmailArchiveV1)h.Service).StoreAsync(Request(), h.Metadata("email-archive")))).Status);
        Assert.Empty(world.Documents); Assert.Empty(world.Attempts); Assert.Empty(world.Envelopes);
    }

    [Fact]
    public async Task Send_permission_does_not_bypass_existing_vault_upload_read_or_record_authority()
    {
        var world = new Harness.SharedWorld(); var h = Create(new Retention(), world);
        h.Authority.Grants.Remove((DocumentsPermissionManifestV1.FilesUpload, Harness.CompanyA));
        Assert.Equal(403, (await Assert.ThrowsAsync<DocumentServiceException>(() =>
            ((IDocumentRecordEmailArchiveV1)h.Service).StoreAsync(Request(), h.Metadata("no-upload")))).Status);
        h.Grant(DocumentsPermissionManifestV1.FilesUpload); world.Readable.Clear();
        Assert.Equal(404, (await Assert.ThrowsAsync<DocumentServiceException>(() =>
            ((IDocumentRecordEmailArchiveV1)h.Service).StoreAsync(Request(), h.Metadata("no-owner")))).Status);
        Assert.Empty(world.Documents); Assert.Empty(world.Attempts);
    }

    private sealed class Retention : IDocumentRecordEmailRetentionReadV1
    {
        internal bool Available = true, Foreign; internal string Version = "1";
        public Task<DocumentRecordEmailRetentionV1?> ReadApprovedAsync(Guid company, string ownerKind, Guid ownerId, CancellationToken token)
        { token.ThrowIfCancellationRequested(); return Task.FromResult<DocumentRecordEmailRetentionV1?>(Available
            ? new(Foreign ? Harness.CompanyB : company, ownerKind, ownerId, "SENTETIK-approved-policy", Version, "SENTETIK-approved-decision") : null); }
    }
}

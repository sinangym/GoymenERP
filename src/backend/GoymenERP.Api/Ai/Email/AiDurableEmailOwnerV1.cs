using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Documents.Application.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Email;

/// <summary>Native human-only C7 admission over the existing C1 CAS/event store. Not a model tool or a sender.</summary>
public sealed class AiDurableEmailOwnerV1(IAiCommandLedgerV1 ledger, IDocumentRecordEmailArchiveV1 archive,
    IAiEmailAuthorityV1 authority, AiEmailRecipientResolverV1 recipients, IOptions<AiCommandOptions> options,
    TimeProvider clock, IAiEmailAccountReadinessV1? account = null) : IAiApprovedEmailOwnerV1
{
    public const string ToolId = "ai.email.native-approval.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "documents.record-email";
    public const string QueuedVersion = "email.queued.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    // A Draft descriptor binds native preview identity, but is never registered as an owner command tool.
    private static readonly AiToolDescriptorV1 Descriptor = new(ToolId, ToolVersion, "Documents",
        AiToolRiskClassV1.Draft, AiDataClassV1.Confidential, [ErpPermissions.AiEmailSend], ["document", "recipients", "contentDigest"],
        null, new("email.v1", "email.v1", "email.v1", "email.v1", "email.native.v1", "AI-D55", "AI-D56", "email.v1"));

    public bool IsAvailable => ledger.IsAvailable && account is not null;

    public async Task<AiEmailNativePreviewV1> PrepareAsync(AiServerContextV1 context, AiEmailNativePrepareV1 request,
        DocumentCommandMetadata metadata, CancellationToken token = default)
    {
        var scope = Scope(context);
        await Fence(scope, token);
        if (request.OperationId == Guid.Empty || request.OwnerId == Guid.Empty || request.Recipients is null
            || request.Attachments is null) throw Failure(400, "email_invalid");
        var selected = request.Recipients.ToArray();
        var attachments = request.Attachments.ToArray();
        var targets = await recipients.ResolveAsync(scope, selected, token);
        await Fence(scope, token);
        if (targets is null) throw Failure(409, "email_recipient_changed");
        var saved = await archive.StoreAsync(new(scope.CompanyId, request.OwnerKind, request.OwnerId, request.OperationId,
            "outgoing", request.Subject, request.Body, targets.Select(x => x.Address).ToArray(), attachments), metadata, token);
        await Fence(scope, token);
        return await PreviewAsync(context, request.OperationId,
            new(scope.CompanyId, request.OwnerKind, request.OwnerId, saved.DocumentId, saved.VersionNo, saved.Sha256),
            selected.Select((x, index) => new AiEmailRecipientReferenceV1(x.PartyId, x.AccountId, x.AccountVersion, index)).ToArray(), token);
    }

    public async Task<AiEmailApprovalV1> ReadApprovedAsync(AiEmailScopeV1 scope, Guid operationId, CancellationToken token = default)
    {
        await Fence(scope, token);
        var record = await ledger.GetAsync(scope.CompanyId, operationId, token) ?? throw Failure(404, "not_found");
        RequireOwn(record, scope);
        if (!Queued(record)) throw Failure(409, "email_approval_required");
        var view = await ViewAsync(record, scope, token);
        var content = view.Document.Content;
        return new(operationId, scope, view.Recipients, new(content.Subject, content.Body), Binding(record).ContentDigest,
            new(view.Document.DocumentId, view.Document.VersionNo, view.Document.Sha256));
    }

    public async Task<AiEmailNativePreviewV1> PreviewAsync(AiServerContextV1 context, Guid operationId,
        DocumentRecordEmailArchiveReadV1 document, IReadOnlyList<AiEmailRecipientReferenceV1> recipientReferences,
        CancellationToken token = default)
    {
        var scope = Scope(context);
        await Fence(scope, token);
        if (!ledger.IsAvailable || operationId == Guid.Empty || document.CompanyId != scope.CompanyId)
            throw Failure(503, "email_unavailable");
        // Copy all caller-owned collections before the first external read.
        var refs = recipientReferences.ToArray();
        var source = await archive.ReadAsync(document, token);
        await Fence(scope, token);
        RequireArchive(document, source);
        var targets = Targets(source, refs, operationId, scope);
        if (!await recipients.MatchesAsync(scope, targets, token)) throw Failure(409, "email_recipient_changed");
        await Fence(scope, token);
        var binding = new AiEmailVaultBindingV1(document, refs, Digest(scope, targets, source));
        var json = Canonical(binding);
        var existing = await ledger.GetAsync(scope.CompanyId, operationId, token);
        if (existing is not null)
        {
            RequireOwn(existing, scope);
            if (existing.CanonicalArgumentsJson != json) throw Failure(409, "email_content_changed");
            return await ViewAsync(existing, scope, token);
        }
        TimeSpan? lifetime;
        try { lifetime = options.Value.PreviewLifetime; }
        catch (InvalidOperationException) { throw Failure(503, "email_unavailable"); }
        if (lifetime is null || lifetime <= TimeSpan.Zero) throw Failure(503, "email_unavailable");
        var now = clock.GetUtcNow();
        var preview = new AiPreviewV1(operationId, TargetKind, document.DocumentId,
            document.VersionNo.ToString(CultureInfo.InvariantCulture), json, "{}", [], now, now + lifetime.Value);
        var record = new AiCommandRecordV1(operationId, context, ToolId, ToolVersion, json, preview,
            AiCanonicalJson.PreviewIdentity(context, Descriptor, preview), AiCanonicalJson.PreviewHash(context, Descriptor, preview),
            preview.ExpiresAtUtc, AiCommandStateV1.Previewed, 1);
        await Fence(scope, token);
        if (!await ledger.TryAddAsync(record, [Event(record, AiCommandEventKindV1.Previewed, now)], token))
        {
            var concurrent = await ledger.GetAsync(scope.CompanyId, operationId, token);
            if (concurrent is null) throw Failure(409, "email_concurrent_change");
            RequireOwn(concurrent, scope);
            if (concurrent.CanonicalArgumentsJson != json) throw Failure(409, "email_content_changed");
            return await ViewAsync(concurrent, scope, token);
        }
        return await ViewAsync(record, scope, token);
    }

    public async Task<AiEmailNativePreviewV1> ReadAsync(AiEmailScopeV1 scope, Guid operationId, CancellationToken token = default)
    {
        await Fence(scope, token);
        var record = await ledger.GetAsync(scope.CompanyId, operationId, token) ?? throw Failure(404, "not_found");
        RequireOwn(record, scope);
        return await ViewAsync(record, scope, token);
    }

    public async Task<AiEmailReceiptV1> ApproveAsync(AiEmailScopeV1 scope, Guid operationId, long expectedVersion,
        string previewHash, CancellationToken token = default)
    {
        await Fence(scope, token);
        if (!IsAvailable || !await account!.IsReadyAsync(scope, token)) throw Failure(503, "email_account_unavailable");
        var record = await ledger.GetAsync(scope.CompanyId, operationId, token) ?? throw Failure(404, "not_found");
        RequireOwn(record, scope);
        if (!Fixed(previewHash, record.PreviewHash)) throw Failure(409, "email_preview_changed");
        _ = await ViewAsync(record, scope, token);
        var binding = Binding(record);
        if (Queued(record)) return new(operationId, scope.CompanyId, binding.ContentDigest, AiEmailStateV1.Queued);
        if (record.Version != expectedVersion || record.State != AiCommandStateV1.Previewed
            || clock.GetUtcNow() >= record.ExpiresAtUtc) throw Failure(409, "email_preview_stale");
        if (!await account.IsReadyAsync(scope, token)) throw Failure(503, "email_account_unavailable");
        // Re-read actual immutable content, policy, attachments and contact versions at the admission boundary.
        _ = await ViewAsync(record, scope, token);
        await Fence(scope, token);
        var now = clock.GetUtcNow();
        if (now >= record.ExpiresAtUtc) throw Failure(409, "email_preview_stale");
        var next = record with { State = AiCommandStateV1.Approved, Version = checked(record.Version + 1),
            ApprovalId = Guid.NewGuid(), ApprovedBy = scope.ActorId.ToString("D"), ApprovedAtUtc = now,
            ResultVersion = QueuedVersion };
        if (!await ledger.TryReplaceAsync(next, record.Version, Event(next, AiCommandEventKindV1.Approved, now), token))
            throw Failure(409, "email_concurrent_change");
        await Fence(scope, token);
        // The marker is durable outbox admission only. No provider call, delivery claim or automatic execution.
        return new(operationId, scope.CompanyId, binding.ContentDigest, AiEmailStateV1.Queued);
    }

    public async Task<AiEmailReceiptV1?> FindAsync(AiEmailScopeV1 scope, Guid operationId, CancellationToken token)
    {
        await Fence(scope, token);
        var record = await ledger.GetAsync(scope.CompanyId, operationId, token);
        if (record is null) return null;
        RequireOwn(record, scope);
        _ = await ViewAsync(record, scope, token);
        return Queued(record) ? new(operationId, scope.CompanyId, Binding(record).ContentDigest, AiEmailStateV1.Queued) : null;
    }

    public async Task<AiEmailReceiptV1> EnqueueApprovedOnceAsync(AiEmailApprovalV1 approval, CancellationToken token)
    {
        // An external DTO cannot create approval. Only the native human CAS above may append the Approved marker.
        if (approval.Vault is null || approval.Digest != AiApprovedEmailServiceV1.Digest(approval.Scope,
                approval.Recipients, approval.Content, approval.Vault))
            return new(approval.OperationId, approval.Scope.CompanyId, approval.Digest, AiEmailStateV1.Refused);
        var saved = await FindAsync(approval.Scope, approval.OperationId, token);
        return saved is not null && saved.Digest == approval.Digest ? saved
            : new(approval.OperationId, approval.Scope.CompanyId, approval.Digest, AiEmailStateV1.Refused);
    }

    private async Task<AiEmailNativePreviewV1> ViewAsync(AiCommandRecordV1 record, AiEmailScopeV1 scope, CancellationToken token)
    {
        RequireOwn(record, scope);
        var binding = Binding(record);
        if (binding.Document.CompanyId != scope.CompanyId) throw Failure(404, "not_found");
        var source = await archive.ReadAsync(binding.Document, token);
        await Fence(scope, token);
        RequireArchive(binding.Document, source);
        var targets = Targets(source, binding.Recipients, record.PreviewId, scope);
        if (!Fixed(binding.ContentDigest, Digest(scope, targets, source))
            || !await recipients.MatchesAsync(scope, targets, token)) throw Failure(409, "email_source_changed");
        await Fence(scope, token);
        return new(record.PreviewId, record.Version.ToString(CultureInfo.InvariantCulture), record.PreviewHash,
            record.ExpiresAtUtc, source, targets, Queued(record));
    }

    private static AiEmailScopeV1 Scope(AiServerContextV1 context) =>
        Guid.TryParse(context.ActorId, out var actor) && actor != Guid.Empty
            && !string.IsNullOrWhiteSpace(context.ScopeRevision) && !string.IsNullOrWhiteSpace(context.AuthorityRevision)
            && !string.IsNullOrWhiteSpace(context.CorrelationId)
            ? new(context.CompanyId, actor, context.SessionId) : throw Failure(403, "forbidden");

    private async Task Fence(AiEmailScopeV1 scope, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!await authority.IsCurrentAsync(scope, token)) throw Failure(403, "forbidden");
        token.ThrowIfCancellationRequested();
    }

    private static void RequireOwn(AiCommandRecordV1 record, AiEmailScopeV1 scope)
    {
        if (record.CompanyId != scope.CompanyId || record.ActorId != scope.ActorId.ToString("D")
            || record.Context.SessionId != scope.SessionId || record.ToolId != ToolId || record.ToolVersion != ToolVersion
            || record.Preview.TargetKind != TargetKind || record.Preview.Id != record.PreviewId
            || record.Preview.CanonicalCommandJson != record.CanonicalArgumentsJson
            || record.PreviewIdentityJson != AiCanonicalJson.PreviewIdentity(record.Context, Descriptor, record.Preview)
            || record.PreviewHash != AiCanonicalJson.PreviewHash(record.Context, Descriptor, record.Preview))
            throw Failure(404, "not_found");
        if (record.State is not (AiCommandStateV1.Previewed or AiCommandStateV1.Approved)
            || record.State == AiCommandStateV1.Approved && !Queued(record)) throw Failure(409, "email_state_invalid");
    }

    private static bool Queued(AiCommandRecordV1 record) => record.State == AiCommandStateV1.Approved
        && record.ResultVersion == QueuedVersion && record.ApprovalId is not null && record.ApprovedAtUtc is not null
        && record.ApprovedBy == record.ActorId;

    private static AiEmailVaultBindingV1 Binding(AiCommandRecordV1 record)
    {
        try
        {
            var value = JsonSerializer.Deserialize<AiEmailVaultBindingV1>(record.CanonicalArgumentsJson, Json);
            if (value is null || value.Document is null || value.Recipients is null
                || Canonical(value) != record.CanonicalArgumentsJson || record.Preview.TargetId != value.Document.DocumentId
                || record.Preview.TargetVersion != value.Document.VersionNo.ToString(CultureInfo.InvariantCulture)) throw new JsonException();
            return value;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NullReferenceException)
        { throw Failure(503, "email_persistence_unavailable"); }
    }

    private static AiEmailRecipientV1[] Targets(DocumentRecordEmailArchiveResultV1 source,
        IReadOnlyList<AiEmailRecipientReferenceV1> refs, Guid operationId, AiEmailScopeV1 scope)
    {
        var content = source.Content;
        if (content.CompanyId != scope.CompanyId || content.OperationId != operationId || content.Direction != "outgoing"
            || refs.Count == 0 || refs.Count != content.Addresses.Count
            || refs.Select(x => x.AddressIndex).Distinct().Count() != refs.Count
            || refs.Select(x => (x.PartyId, x.AccountId)).Distinct().Count() != refs.Count
            || refs.Any(x => x.PartyId == Guid.Empty || x.AccountId == Guid.Empty || string.IsNullOrWhiteSpace(x.AccountVersion)
                || x.AddressIndex < 0 || x.AddressIndex >= content.Addresses.Count)) throw Failure(409, "email_source_changed");
        return refs.Select(x => new AiEmailRecipientV1(x.PartyId, x.AccountId, x.AccountVersion, content.Addresses[x.AddressIndex])).ToArray();
    }

    private static void RequireArchive(DocumentRecordEmailArchiveReadV1 request, DocumentRecordEmailArchiveResultV1 result)
    {
        if (result.DocumentId != request.DocumentId || result.VersionNo != request.VersionNo || result.Sha256 != request.Sha256
            || result.Content.CompanyId != request.CompanyId || result.Content.OwnerKind != request.OwnerKind
            || result.Content.OwnerId != request.OwnerId) throw Failure(503, "email_source_unavailable");
    }

    private static string Digest(AiEmailScopeV1 scope, IReadOnlyList<AiEmailRecipientV1> targets,
        DocumentRecordEmailArchiveResultV1 source) => AiApprovedEmailServiceV1.Digest(scope, targets,
            new(source.Content.Subject, source.Content.Body), new(source.DocumentId, source.VersionNo, source.Sha256));

    private static string Canonical<T>(T value) => AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(value, Json));
    private static bool Fixed(string? left, string right) => left is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
    private static AiEmailNativeException Failure(int status, string code) => new(status, code);
    private static AiCommandLedgerEventV1 Event(AiCommandRecordV1 record, AiCommandEventKindV1 kind, DateTimeOffset now) =>
        new(Guid.NewGuid(), record.CompanyId, record.ActorId, kind, record.PreviewId, ToolId, ToolVersion,
            record.PreviewHash, record.ApprovalId, null, record.ResultVersion, record.Context.CorrelationId,
            record.Context.CausationId, now);
}

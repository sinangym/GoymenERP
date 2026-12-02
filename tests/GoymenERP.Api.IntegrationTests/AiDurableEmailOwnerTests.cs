using System.Security.Cryptography;
using System.Text.Json;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Api.Ai.Email;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Controlled native-port fixtures. Not SQL, account configuration or delivered-email evidence.
public sealed class AiDurableEmailOwnerTests
{
    [Fact]
    public async Task Exact_native_human_preview_CAS_queues_once_without_content_copy_or_delivery_claim()
    {
        var f = new Fixture(); var preview = await f.Preview();
        Assert.DoesNotContain("SENTETIK body", f.Ledger.Record!.CanonicalArgumentsJson);
        Assert.DoesNotContain("registered@example.invalid", f.Ledger.Record.CanonicalArgumentsJson);
        var result = await f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash);
        Assert.Equal(AiEmailStateV1.Queued, result.State);
        Assert.Equal(AiCommandStateV1.Approved, f.Ledger.Record.State);
        Assert.Equal(AiDurableEmailOwnerV1.QueuedVersion, f.Ledger.Record.ResultVersion);
        Assert.Equal(f.Context.ActorId, f.Ledger.Record.ApprovedBy);
        Assert.Equal(result, await f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash));
        Assert.Equal(1, f.Ledger.Replaces);
        Assert.Equal([AiCommandEventKindV1.Previewed, AiCommandEventKindV1.Approved], f.Ledger.Events.Select(x => x.Kind).ToArray());
        var approval = f.Approval(result.Digest);
        var orchestration = new AiApprovedEmailServiceV1(f.Service, f.Authority, f.Resolver);
        Assert.Equal(result, await orchestration.ExecuteApprovedAsync(approval));
        Assert.Equal(result, await orchestration.ReconcileAsync(approval));
        Assert.Equal(1, f.Ledger.Replaces);
    }

    [Fact]
    public async Task External_approval_DTO_without_native_human_CAS_cannot_enqueue()
    {
        var f = new Fixture(); await f.Preview();
        var approval = f.Approval(AiApprovedEmailServiceV1.Digest(f.Scope, f.Targets, f.Content, f.Vault));
        Assert.Equal(AiEmailStateV1.Refused, (await f.Service.EnqueueApprovedOnceAsync(approval, default)).State);
        Assert.Equal(AiCommandStateV1.Previewed, f.Ledger.Record!.State);
        Assert.Equal(0, f.Ledger.Replaces);
    }

    [Fact]
    public async Task Changed_version_hash_contact_content_or_foreign_identity_does_not_approve()
    {
        var f = new Fixture(); var preview = await f.Preview();
        Assert.Equal(409, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 7, preview.PreviewHash))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, new string('b', 64)))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ReadAsync(f.Scope with { ActorId = Guid.NewGuid() }, f.Operation))).StatusCode);
        f.Contacts.Address = "changed@example.invalid";
        Assert.Equal(409, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash))).StatusCode);
        f.Contacts.Address = "registered@example.invalid";
        f.Archive.Source = f.Archive.Source with { Content = f.Archive.Source.Content with { Body = "changed" } };
        Assert.Equal(409, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash))).StatusCode);
        Assert.Equal(0, f.Ledger.Replaces);
    }

    [Fact]
    public async Task Late_permission_loss_and_unconfigured_account_fail_closed()
    {
        var f = new Fixture(); var preview = await f.Preview();
        f.Account.Ready = false;
        Assert.Equal(503, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash))).StatusCode);
        f.Account.Ready = true;
        f.Archive.AfterRead = () => f.Authority.Current = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash))).StatusCode);
        Assert.Equal(0, f.Ledger.Replaces);
    }

    [Fact]
    public async Task Concurrent_CAS_cannot_emit_two_queued_events_and_expired_preview_cannot_approve()
    {
        var f = new Fixture(); var preview = await f.Preview(); f.Ledger.RejectReplace = true;
        Assert.Equal(409, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash))).StatusCode);
        f.Clock.Now += TimeSpan.FromMinutes(16);
        Assert.Equal(409, (await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash))).StatusCode);
        Assert.Single(f.Ledger.Events);
    }

    [Fact]
    public void Legacy_digest_is_unchanged_and_new_digest_binds_the_actual_immutable_vault_version()
    {
        var f = new Fixture();
        var legacy = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        { f.Scope.CompanyId, f.Scope.ActorId, f.Scope.SessionId,
            Recipients = f.Targets.OrderBy(x => x.PartyId).ThenBy(x => x.AccountId)
                .ThenBy(x => x.Address, StringComparer.Ordinal).ToArray(), Content = f.Content })));
        Assert.Equal(legacy, AiApprovedEmailServiceV1.Digest(f.Scope, f.Targets, f.Content));
        Assert.NotEqual(legacy, AiApprovedEmailServiceV1.Digest(f.Scope, f.Targets, f.Content, f.Vault));
        Assert.NotEqual(AiApprovedEmailServiceV1.Digest(f.Scope, f.Targets, f.Content, f.Vault),
            AiApprovedEmailServiceV1.Digest(f.Scope, f.Targets, f.Content, f.Vault with { VersionNo = 2 }));
    }

    [Theory]
    [InlineData("account")]
    [InlineData("archive")]
    [InlineData("authority")]
    public async Task Expiry_during_final_async_validation_cannot_append_an_approval_or_queue_marker(string boundary)
    {
        var f = new Fixture(); var preview = await f.Preview();
        void Expire() => f.Clock.Now = preview.ExpiresAtUtc;
        if (boundary == "account")
        {
            var calls = 0;
            f.Account.AfterRead = () => { if (++calls == 2) Expire(); };
        }
        else if (boundary == "archive")
        {
            var calls = 0;
            f.Archive.AfterRead = () => { if (++calls == 2) Expire(); };
        }
        else
        {
            var initialReads = f.Archive.Reads;
            f.Authority.AfterRead = () =>
            {
                if (f.Archive.Reads == initialReads + 2) Expire();
            };
        }
        var error = await Assert.ThrowsAsync<AiEmailNativeException>(() =>
            f.Service.ApproveAsync(f.Scope, f.Operation, 1, preview.PreviewHash));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(0, f.Ledger.Replaces);
        Assert.Equal(AiCommandStateV1.Previewed, f.Ledger.Record!.State);
        Assert.Equal([AiCommandEventKindV1.Previewed], f.Ledger.Events.Select(item => item.Kind).ToArray());
    }

    private sealed class Fixture
    {
        public Guid Operation { get; } = Guid.NewGuid();
        public AiEmailScopeV1 Scope { get; } = new(Guid.NewGuid(), Guid.NewGuid(), "SENTETIK-session");
        public AiServerContextV1 Context => new(Scope.CompanyId, Scope.ActorId.ToString("D"), Scope.SessionId,
            "SENTETIK-scope", "SENTETIK-grant", "SENTETIK-correlation", null, null, null);
        public Authority Authority { get; } = new();
        public Ledger Ledger { get; } = new();
        public Account Account { get; } = new();
        public Clock Clock { get; } = new();
        public Archive Archive { get; }
        public Contacts Contacts { get; }
        public AiEmailRecipientResolverV1 Resolver { get; }
        public AiDurableEmailOwnerV1 Service { get; }
        public AiEmailVaultReferenceV1 Vault => new(Archive.Source.DocumentId, 1, Archive.Source.Sha256);
        public AiEmailContentV1 Content => new(Archive.Source.Content.Subject, Archive.Source.Content.Body);
        public AiEmailRecipientV1[] Targets => [new(Contacts.Party, Contacts.Account, "1", "registered@example.invalid")];
        public Fixture()
        {
            var ownerId = Guid.NewGuid();
            Archive = new(new(Guid.NewGuid(), 1, new string('a', 64),
                new(DocumentRecordEmailContentV1.Format, Scope.CompanyId, "counterparty.party", ownerId, Operation,
                    "outgoing", "SENTETIK subject", "SENTETIK body", ["registered@example.invalid"], [],
                    new(Scope.CompanyId, "counterparty.party", ownerId, "SENTETIK-policy", "1", "SENTETIK-decision")), false, "SENTETIK-correlation"));
            Contacts = new(Scope.CompanyId); Resolver = new(Contacts, Authority);
            Service = new(Ledger, Archive, Authority, Resolver, Options.Create(new AiCommandOptions
                { PreviewLifetime = TimeSpan.FromMinutes(15) }), Clock, Account);
        }
        public Task<AiEmailNativePreviewV1> Preview() => Service.PreviewAsync(Context, Operation,
            new(Scope.CompanyId, "counterparty.party", Archive.Source.Content.OwnerId, Vault.DocumentId, 1, Vault.Sha256),
            [new(Contacts.Party, Contacts.Account, "1", 0)]);
        public AiEmailApprovalV1 Approval(string digest) => new(Operation, Scope, Targets, Content, digest, Vault);
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Authority : IAiEmailAuthorityV1
    {
        public bool Current { get; set; } = true;
        public Action? AfterRead { get; set; }
        public Task<bool> IsCurrentAsync(AiEmailScopeV1 scope, CancellationToken token)
        { AfterRead?.Invoke(); return Task.FromResult(Current); }
    }
    private sealed class Account : IAiEmailAccountReadinessV1
    {
        public bool Ready { get; set; } = true;
        public Action? AfterRead { get; set; }
        public Task<bool> IsReadyAsync(AiEmailScopeV1 scope, CancellationToken token)
        { AfterRead?.Invoke(); return Task.FromResult(Ready); }
    }
    private sealed class Archive(DocumentRecordEmailArchiveResultV1 source) : IDocumentRecordEmailArchiveV1
    {
        public DocumentRecordEmailArchiveResultV1 Source { get; set; } = source;
        public Action? AfterRead { get; set; }
        public int Reads { get; private set; }
        public Task<DocumentRecordEmailArchiveResultV1> ReadAsync(DocumentRecordEmailArchiveReadV1 request, CancellationToken token = default)
        { Reads++; AfterRead?.Invoke(); return Task.FromResult(Source); }
        public Task<DocumentRecordEmailArchiveResultV1> StoreAsync(DocumentRecordEmailArchiveRequestV1 request,
            DocumentCommandMetadata metadata, CancellationToken token = default) => throw new InvalidOperationException("Read-only preview fixture");
    }
    private sealed class Contacts(Guid company) : ICounterpartyContactInformationService
    {
        public Guid Party { get; } = Guid.NewGuid(); public Guid Account { get; } = Guid.NewGuid();
        public string Address { get; set; } = "registered@example.invalid";
        public Task<CounterpartyContactInformationView?> GetContactInformationAsync(Guid partyId, CancellationToken token) =>
            Task.FromResult<CounterpartyContactInformationView?>(new(Party, Account, company, "1", true,
                new(null, null, Address, null, [], [])));
        public Task<CounterpartyCommandExecution> UpdateContactInformationAsync(Guid partyId, UpdateCounterpartyContactInformation request,
            CounterpartyCommandMetadata metadata, CancellationToken token) => throw new InvalidOperationException("Read-only contacts");
    }
    private sealed class Ledger : IAiCommandLedgerV1
    {
        public bool IsAvailable => true;
        public AiCommandRecordV1? Record { get; set; }
        public List<AiCommandLedgerEventV1> Events { get; } = [];
        public bool RejectReplace { get; set; }
        public int Replaces { get; private set; }
        public Task<AiCommandRecordV1?> GetAsync(Guid companyId, Guid previewId, CancellationToken token = default) =>
            Task.FromResult(Record is { } r && r.CompanyId == companyId && r.PreviewId == previewId ? r : null);
        public Task<bool> TryAddAsync(AiCommandRecordV1 record, IReadOnlyList<AiCommandLedgerEventV1> events, CancellationToken token = default)
        { if (Record is not null) return Task.FromResult(false); Record = record; Events.AddRange(events); return Task.FromResult(true); }
        public Task<bool> TryReplaceAsync(AiCommandRecordV1 next, long expected, AiCommandLedgerEventV1 auditEvent, CancellationToken token = default)
        {
            if (RejectReplace || Record?.Version != expected) return Task.FromResult(false);
            Record = next; Replaces++; Events.Add(auditEvent); return Task.FromResult(true);
        }
        public Task<bool> AppendAsync(AiCommandLedgerEventV1 auditEvent, CancellationToken token = default)
        { Events.Add(auditEvent); return Task.FromResult(true); }
    }
}

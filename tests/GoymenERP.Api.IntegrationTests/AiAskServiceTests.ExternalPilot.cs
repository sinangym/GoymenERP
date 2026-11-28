using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.Pilot;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Security.Events;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiAskServiceTests
{
    [Fact]
    public async Task External_exact_read_reuses_native_owner_and_audit_without_planning_model_or_unselected_tool()
    {
        var f = new ExternalFixture();
        var result = await f.Read();
        Assert.Equal(AiExternalReadPilotStatusV1.Read, result.Status);
        Assert.Equal("{\"complete\":true,\"count\":9007199254740993}", result.Response!.ContentJson);
        Assert.Equal(Company, result.Response.CompanyId);
        Assert.Single(f.Tools[0].Contexts);
        Assert.All(f.Tools.Skip(1), tool => Assert.Empty(tool.Contexts));
        Assert.Equal(Actor.ToString("D"), f.Tools[0].Contexts[0].ActorId);
        Assert.Equal("SENTETIK-session", f.Tools[0].Contexts[0].SessionId);
        Assert.Equal(0, f.Provider.Calls); Assert.Equal(0, f.Gateway.Calls);
        Assert.Equal([false, true], f.Audit.Entries.Select(x => x.ReleaseCheck).ToArray());
        Assert.Equal([SecurityEventPhasesV1.Started, SecurityEventPhasesV1.Completed], f.Writer.Inner.Events.Select(x => x.Phase).ToArray());
        Assert.DoesNotContain("SENTETIK private title", JsonSerializer.Serialize(result.Response), StringComparison.Ordinal);
        Assert.DoesNotContain(Target.ToString("D"), JsonSerializer.Serialize(result.Response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task External_missing_policy_runtime_or_required_native_permission_never_reads_owner()
    {
        var f = new ExternalFixture();
        Assert.Equal(AiExternalReadPilotStatusV1.Unavailable, (await f.Native.ReadExternalPilotAsync(f.Request, null)).Status);
        f.Policy.Value = null;
        Assert.Equal(AiExternalReadPilotStatusV1.Refused, (await f.Read()).Status);
        Assert.Empty(f.Tools[0].Contexts);
        var g = new ExternalFixture(); g.Options.Enabled = false;
        Assert.Equal(AiExternalReadPilotStatusV1.Disabled, (await g.Read()).Status); Assert.Empty(g.Tools[0].Contexts);
        var h = new ExternalFixture(); h.Authority.Revoke(ToolPermission);
        Assert.Equal(AiExternalReadPilotStatusV1.Refused, (await h.Read()).Status); Assert.Empty(h.Tools[0].Contexts);
    }

    [Fact]
    public async Task External_started_audit_and_post_audit_fresh_fence_are_fail_closed()
    {
        var f = new ExternalFixture(); f.Writer.Inner.FailStarted = true;
        Assert.NotEqual(AiExternalReadPilotStatusV1.Read, (await f.Read()).Status); Assert.Empty(f.Tools[0].Contexts);
        var g = new ExternalFixture();
        g.Writer.After = entry => { if (entry.Phase == SecurityEventPhasesV1.Started) g.Authority.Revoke(ToolPermission); };
        Assert.Equal(AiExternalReadPilotStatusV1.Refused, (await g.Read()).Status); Assert.Empty(g.Tools[0].Contexts);
    }

    [Theory]
    [InlineData("policy")] [InlineData("session")] [InlineData("permission")] [InlineData("company")]
    public async Task External_late_evidence_change_never_releases_native_data(string change)
    {
        var f = new ExternalFixture();
        f.Tools[0].OnRead = () =>
        {
            if (change == "policy") f.Policy.Value = f.Policy.Value! with { Version = 2 };
            if (change == "session") f.Session.Value = "changed";
            if (change == "permission") f.Authority.Revoke(ToolPermission);
            if (change == "company") f.Company.Set(OtherCompany);
        };
        var result = await f.Read();
        Assert.NotEqual(AiExternalReadPilotStatusV1.Read, result.Status); Assert.Null(result.Response);
    }

    [Fact]
    public async Task External_release_audit_policy_race_and_invalid_or_company_arguments_are_closed()
    {
        var f = new ExternalFixture();
        f.Audit.After = entry => { if (entry.ReleaseCheck) f.Policy.Value = f.Policy.Value! with { Approved = false }; };
        Assert.Equal(AiExternalReadPilotStatusV1.Refused, (await f.Read()).Status);
        var g = new ExternalFixture();
        using var json = JsonDocument.Parse("{\"companyId\":\"aaaaaaaa-0000-4000-8000-000000000001\"}");
        Assert.Equal(AiExternalReadPilotStatusV1.Invalid,
            (await g.Native.ReadExternalPilotAsync(g.Request with { Arguments = json.RootElement.Clone() }, g.Admission)).Status);
        Assert.Empty(g.Tools[0].Contexts);
    }

    [Fact]
    public async Task External_unapproved_shape_or_missing_source_never_returns_partial_success()
    {
        var f = new ExternalFixture();
        f.Tools[0].NextResult = new(AiToolOutcomeV1.Succeeded, "{\"complete\":true,\"count\":{\"amount\":1}}", f.Source);
        Assert.Equal(AiExternalReadPilotStatusV1.Refused, (await f.Read()).Status);
        var g = new ExternalFixture(); g.Tools[0].NextResult = new(AiToolOutcomeV1.Succeeded, "{\"count\":1}");
        Assert.NotEqual(AiExternalReadPilotStatusV1.Read, (await g.Read()).Status);
    }

    private const string ExternalToolId = "work.inbox-awaiting-me.v1";

    private sealed class ExternalFixture
    {
        public AiRuntimeOptions Options { get; } = Harness.ReadyOptions();
        public FakeReadTool[] Tools { get; }
        public CountingProvider Provider { get; } = new();
        public ExternalGateway Gateway { get; } = new();
        public FakeAuthority Authority { get; } = new(ErpPermissions.AiPanelUse, ToolPermission);
        public ExternalCompany Company { get; } = new();
        public ExternalSession Session { get; } = new();
        public ExternalPolicy Policy { get; } = new();
        public ExternalAudit Audit { get; } = new();
        public ExternalWriter Writer { get; } = new();
        public AiAskService Native { get; }
        public AiExternalReadPilotAdmissionV1 Admission { get; }
        public AiExternalReadPilotRequestV1 Request { get; }
        public AiSourceV1 Source => new(ExternalToolId, ToolVersion, "item", Target, "SENTETIK private title", "native-rv-1",
            new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.Zero), AiDataClassV1.Internal);
        public ExternalFixture()
        {
            Tools = [new(Descriptor(ExternalToolId, AiToolRiskClassV1.Read, ["itemId"])),
                new(Descriptor("work.my-tasks.v1", AiToolRiskClassV1.Read, ["itemId"])),
                new(Descriptor("counterparty.role-counts.v1", AiToolRiskClassV1.Read, ["itemId"]))];
            Options.AllowedTools = Tools.Select(tool => new AiAllowedToolOptions { ToolId = tool.Descriptor.ToolId,
                Version = tool.Descriptor.Version, DescriptionSha256 = AiToolDescriptionPinV1.Compute(tool.Descriptor) }).ToList();
            var catalog = new AiToolCatalog(Tools, Microsoft.Extensions.Options.Options.Create(Options));
            var user = new TestUser(Actor, AiAskServiceTests.Company);
            Policy.Value = new(AiAskServiceTests.Company, Actor.ToString("D"), "SENTETIK-approved", 1, true,
                Tools.Select(tool => new AiExternalReadPilotToolV1(tool.Descriptor.ToolId, tool.Descriptor.Version,
                    AiToolDescriptionPinV1.Compute(tool.Descriptor), tool.Descriptor.Contract.FieldPolicy, true,
                    tool.Descriptor.ToolId == ExternalToolId
                        ? [new("complete", AiDataClassV1.Internal, AiSensitiveDataTypeV1.None), new("count", AiDataClassV1.Internal, AiSensitiveDataTypeV1.None)]
                        : [new("complete", AiDataClassV1.Internal, AiSensitiveDataTypeV1.None)])).ToArray());
            Admission = new(catalog, Policy, Company, user, Session, Authority, Audit);
            var correlation = new CorrelationContext(); correlation.Set("SENTETIK-correlation", null, SourceChannels.Web, null, null);
            Native = new(Microsoft.Extensions.Options.Options.Create(Options), new TestHostEnvironment("Development"), Provider,
                catalog, user, Company, Authority, Session, correlation, Writer, TimeProvider.System, Gateway);
            using var args = JsonDocument.Parse("{\"itemId\":\"cccccccc-0000-4000-8000-000000000003\"}");
            Request = new(ExternalToolId, ToolVersion, args.RootElement.Clone());
            Tools[0].NextResult = new(AiToolOutcomeV1.Succeeded,
                "{\"count\":9007199254740993,\"complete\":true,\"items\":[{\"title\":\"SENTETIK private title\"}]}", Source);
        }
        public Task<AiExternalReadPilotResultV1> Read() => Native.ReadExternalPilotAsync(Request, Admission);
    }
    private sealed class ExternalPolicy : IAiExternalReadPilotPolicyV1
    {
        public AiExternalReadPilotPolicyV1? Value { get; set; }
        public Task<AiExternalReadPilotPolicyV1?> ReadApprovedAsync(Guid companyId, string actorId, CancellationToken token) => Task.FromResult(Value);
    }
    private sealed class ExternalSession : IActorSessionBindingResolver
    {
        public string Value { get; set; } = "SENTETIK-session";
        public Task<string?> ResolveAsync(CancellationToken token = default) => Task.FromResult<string?>(Value);
    }
    private sealed class ExternalCompany : ICompanyContext
    {
        public bool IsResolved => true; public Guid CompanyId { get; private set; } = Company;
        public void Set(Guid value) => CompanyId = value;
    }
    private sealed class ExternalAudit : IAiExternalReadPilotAdmissionAuditV1
    {
        public bool IsAvailable => true;
        public List<AiExternalReadPilotAuditV1> Entries { get; } = [];
        public Action<AiExternalReadPilotAuditV1>? After { get; set; }
        public Task<bool> RecordAdmissionAsync(AiExternalReadPilotAuditV1 metadata, CancellationToken token) => throw new InvalidOperationException();
        public async Task<bool> RecordAdmissionAsync(AiExternalReadPilotAuditV1 metadata, Func<CancellationToken, Task> fence, CancellationToken token)
        { await fence(token); Entries.Add(metadata); After?.Invoke(metadata); await fence(token); return true; }
    }
    private sealed class ExternalWriter : ISecurityEventWriterV1
    {
        public RecordingWriter Inner { get; } = new();
        public Action<SecurityEventV1>? After { get; set; }
        public async Task<SecurityEventWriteResultV1> WriteAsync(SecurityEventV1 entry, CancellationToken token = default)
        { var result = await Inner.WriteAsync(entry, token); After?.Invoke(entry); return result; }
    }
    private sealed class ExternalGateway : IAiGatewayV1
    {
        public int Calls { get; private set; }
        public Task<AiGatewayResultV1> ComposeAsync(AiGatewayRequestV1 request, CancellationToken token = default)
        { Calls++; throw new InvalidOperationException("A deterministic C8 read must not invoke a model or reserve fictitious usage"); }
    }
}

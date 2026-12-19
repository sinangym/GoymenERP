using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Work.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Security.Events;
using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// WP-C1 approved write pipeline over a synthetic test command and the Fake provider (no database, no network, no
/// command family opened). Pins AI-D34 a (approval bound to the seen command; a changed digest, record version or
/// authority invalidates it; permissions and version re-checked at execution), AI-D25 closed list, decision 156
/// (15-minute preview, second approval + step-up), idempotent resend and company isolation.
/// </summary>
public sealed class AiCommandPipelineTests
{
    [Fact]
    public async Task A_ledger_failure_returns_unavailable_without_executing_an_owner_command()
    {
        var harness = new Harness { LedgerOverride = new BrokenLedger() };
        var proposed = await harness.Service().ProposeAsync(Proposal());
        var reviewed = await harness.Service().ReviewAsync(Guid.NewGuid());
        var executed = await harness.Service().ExecuteAsync(Guid.NewGuid(), new string('a', 64), Guid.NewGuid());
        Assert.All(new[] { proposed, reviewed, executed }, answer =>
            Assert.Equal((AiCommandStatusV1.Unavailable, AiCommandReasonCodesV1.PipelineUnavailable),
                (answer.Status, answer.ReasonCode)));
        Assert.Equal(1, harness.Provider.Calls); // Proposal generation precedes durable preview storage; nothing may execute.
        Assert.Empty(harness.Tool.Executions);
    }

    [Fact]
    public async Task Native_email_record_is_never_relabelled_by_generic_command_actions()
    {
        var h = new Harness();
        var preview = (await h.Service().ProposeAsync(Proposal())).Preview!;
        var original = (await h.Ledger.GetAsync(Company, preview.PreviewId))!;
        var native = original with { ToolId = GoymenERP.Api.Ai.Email.AiDurableEmailOwnerV1.ToolId,
            State = AiCommandStateV1.Approved, Version = original.Version + 1,
            ApprovalId = Guid.NewGuid(), ApprovedBy = Actor.ToString("D"), ApprovedAtUtc = Start,
            ResultVersion = GoymenERP.Api.Ai.Email.AiDurableEmailOwnerV1.QueuedVersion };
        Assert.True(await h.Ledger.TryReplaceAsync(native, original.Version,
            new(Guid.NewGuid(), Company, Actor.ToString("D"), AiCommandEventKindV1.Approved,
                native.PreviewId, native.ToolId, native.ToolVersion, native.PreviewHash, native.ApprovalId,
                null, native.ResultVersion, "SENTETIK", null, Start)));
        var actions = new[]
        {
            await h.Service().ReviewAsync(native.PreviewId),
            await h.Service().RejectAsync(native.PreviewId, native.PreviewHash),
            await h.Service().ApproveAsync(native.PreviewId, native.PreviewHash),
            await h.Service().ExecuteAsync(native.PreviewId, native.PreviewHash, native.ApprovalId!.Value),
            await h.SecondApproveAsync(preview, native.ApprovalId.Value)
        };
        Assert.All(actions, action => Assert.Equal(AiCommandStatusV1.NotFound, action.Status));
        Assert.Equal(native, await h.Ledger.GetAsync(Company, native.PreviewId));
        Assert.Empty(h.Tool.Executions);
    }

    private sealed class BrokenLedger : IAiCommandLedgerV1
    {
        public bool IsAvailable => true;
        private static Exception Unavailable() => new AiCommandPersistenceUnavailableException(new IOException("SENTETIK unavailable"));
        public Task<bool> TryAddAsync(AiCommandRecordV1 record, IReadOnlyList<AiCommandLedgerEventV1> events, CancellationToken cancellationToken = default) => throw Unavailable();
        public Task<AiCommandRecordV1?> GetAsync(Guid companyId, Guid previewId, CancellationToken cancellationToken = default) => throw Unavailable();
        public Task<bool> TryReplaceAsync(AiCommandRecordV1 next, long expectedVersion, AiCommandLedgerEventV1 auditEvent, CancellationToken cancellationToken = default) => throw Unavailable();
        public Task<bool> AppendAsync(AiCommandLedgerEventV1 auditEvent, CancellationToken cancellationToken = default) => throw Unavailable();
    }

    private const string ToolId = "test.item-rename.v1";
    private const string ToolVersion = "1";
    private const string ToolPermission = "test.items.write";
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid OtherCompany = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");
    private static readonly Guid Actor = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherActor = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Target = Guid.Parse("cccccccc-0000-4000-8000-000000000003");
    private static readonly DateTimeOffset Start = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Preview_approval_and_execution_run_the_owner_command_once_with_the_frozen_request()
    {
        var harness = new Harness();

        var preview = await harness.Service().ProposeAsync(Proposal());
        Assert.Equal(AiCommandStatusV1.Previewed, preview.Status);
        var view = preview.Preview!;
        Assert.Equal(Target, view.TargetId);
        Assert.Equal("rv-1", view.TargetVersion);
        Assert.Equal("{\"itemId\":\"cccccccc-0000-4000-8000-000000000003\",\"name\":\"SENTETIK yeni ad\"}", view.CanonicalCommandJson);
        Assert.True(view.RequiresSecondApproval);
        Assert.True(view.RequiresStepUp);
        Assert.Equal(64, view.PreviewHash.Length);
        Assert.Empty(harness.Tool.Executions);

        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        Assert.Equal(AiCommandStatusV1.Approved, approval.Status);
        Assert.Empty(harness.Tool.Executions);

        var second = await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        Assert.Equal(AiCommandStatusV1.SecondApproved, second.Status);
        Assert.Empty(harness.Tool.Executions);

        var executed = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.Executed, executed.Status);
        Assert.Equal("rv-2", executed.ResultVersion);
        Assert.False(executed.IsReplay);
        var request = Assert.Single(harness.Tool.Executions);
        Assert.Equal("ai:" + view.PreviewId.ToString("D"), request.CommandContext.IdempotencyKey);
        Assert.Equal(Company, request.ServerContext.CompanyId);
        Assert.Equal(view.PreviewHash, request.CommandContext.Audit.PreviewHash);
        Assert.Equal(approval.ApprovalId, request.CommandContext.Audit.ApprovalId);
        Assert.Equal(
            [AiCommandEventKindV1.Proposed, AiCommandEventKindV1.Previewed, AiCommandEventKindV1.Approved,
                AiCommandEventKindV1.SecondApproved, AiCommandEventKindV1.ExecutionStarted, AiCommandEventKindV1.Executed],
            harness.Ledger.Events.Select(item => item.Kind));
        var secondEvent = Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.SecondApproved);
        Assert.Equal(OtherActor.ToString("D"), secondEvent.ActorId);
        Assert.Equal([OtherActor.ToString("D")], harness.StepUp.VerifiedActors);
        Assert.All(harness.Ledger.Events, item => Assert.Equal(Company, item.CompanyId));
        Assert.Equal(
            [SecurityEventPhasesV1.Started, SecurityEventPhasesV1.Completed],
            harness.Writer.Events.Select(item => item.Phase));
        Assert.All(harness.Writer.Events, item => Assert.Equal(AiToolRiskClassV1.Write, item.AiRiskClass));
        harness.AssertEveryEventIsValid();
    }

    [Fact]
    public async Task The_preview_lasts_at_most_the_decision_156_lifetime()
    {
        var harness = new Harness();
        harness.Tool.OwnerPreviewLifetime = TimeSpan.FromHours(2);

        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        Assert.Equal(Start + TimeSpan.FromMinutes(15), view.ExpiresAtUtc);
    }

    [Fact]
    public async Task A_changed_preview_hash_is_refused_at_approval_and_at_execution()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var tampered = view.PreviewHash[..^1] + (view.PreviewHash[^1] == '0' ? '1' : '0');

        var refusedApproval = await harness.Service().ApproveAsync(view.PreviewId, tampered);
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        var refusedExecution = await harness.Service().ExecuteAsync(view.PreviewId, tampered, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.Refused, refusedApproval.Status);
        Assert.Equal(AiCommandReasonCodesV1.PreviewHashMismatch, refusedApproval.ReasonCode);
        Assert.Equal(AiCommandStatusV1.Refused, refusedExecution.Status);
        Assert.Equal(AiCommandReasonCodesV1.PreviewHashMismatch, refusedExecution.ReasonCode);
        Assert.Empty(harness.Tool.Executions);
        Assert.Contains(harness.Writer.Events, item => item.ReasonCode == SecurityEventReasonCodesV1.AiApprovalMissing);
        harness.AssertEveryEventIsValid();
    }

    [Fact]
    public async Task A_record_version_change_after_approval_invalidates_the_approval_and_the_owner_never_runs()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Tool.TargetVersion = "rv-9";
        var stale = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);
        harness.Tool.TargetVersion = "rv-1";
        var again = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);

        Assert.Equal(AiCommandStatusV1.Invalidated, stale.Status);
        Assert.Equal(AiCommandReasonCodesV1.PreviewStale, stale.ReasonCode);
        Assert.Equal(AiCommandStatusV1.Invalidated, again.Status);
        Assert.Empty(harness.Tool.Executions);
        Assert.Contains(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Invalidated);
    }

    [Fact]
    public async Task A_changed_input_effect_before_approval_invalidates_the_preview()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        harness.Tool.CurrentName = "SENTETIK baska ad";
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        Assert.Equal(AiCommandStatusV1.Invalidated, approval.Status);
        Assert.Equal(AiCommandReasonCodesV1.PreviewStale, approval.ReasonCode);
        Assert.Null(approval.ApprovalId);
    }

    [Fact]
    public async Task The_command_planner_sees_only_the_tools_whose_permissions_the_user_holds()
    {
        var granted = new Harness();
        await granted.Service().ProposeAsync(Proposal());
        Assert.Contains(Assert.Single(granted.Provider.Requests).AvailableTools, tool => tool.ToolId == ToolId);

        // AI-D87: a command the user may not run is not described to the external model either.
        var revoked = new Harness();
        revoked.Authority.Revoke(ToolPermission);
        await revoked.Service().ProposeAsync(Proposal());
        Assert.DoesNotContain(Assert.Single(revoked.Provider.Requests).AvailableTools, tool => tool.ToolId == ToolId);
    }

    [Fact]
    public async Task A_command_permission_held_only_on_one_site_is_not_described_to_the_planner()
    {
        var harness = new Harness();
        harness.Authority.SiteScoped.Add(ToolPermission);

        await harness.Service().ProposeAsync(Proposal());

        Assert.DoesNotContain(Assert.Single(harness.Provider.Requests).AvailableTools, tool => tool.ToolId == ToolId);
    }

    [Fact]
    public async Task An_unreadable_permission_image_sends_nothing_and_is_recorded_as_an_operation_failure()
    {
        var harness = new Harness();
        harness.Authority.FailBatch = true;

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandStatusV1.Unavailable, result.Status);
        Assert.Equal(0, harness.Provider.Calls);
        Assert.Equal(SecurityEventReasonCodesV1.OperationFailed, Assert.Single(harness.Writer.Events).ReasonCode);
    }

    [Fact]
    public async Task A_revoked_tool_permission_refuses_execution_and_the_owner_never_runs()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Authority.Revoke(ToolPermission);
        var result = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.Refused, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, result.ReasonCode);
        Assert.Empty(harness.Tool.Executions);
        var denied = Assert.Single(harness.Writer.Events);
        Assert.Equal(SecurityEventTypesV1.AiAuthorizationDenied, denied.EventType);
        Assert.Equal(ToolPermission, denied.PermissionCode);
        harness.AssertEveryEventIsValid();
    }

    [Fact]
    public async Task A_revoked_panel_capability_refuses_approval()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        harness.Authority.Revoke(ErpPermissions.AiPanelUse);
        var result = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        Assert.Equal(AiCommandStatusV1.Refused, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, result.ReasonCode);
    }

    [Fact]
    public async Task A_changed_authority_revision_invalidates_the_approval()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Authority.RoleCode = "ROLE-SENTETIK-2";
        var result = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.Invalidated, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.AuthorityChanged, result.ReasonCode);
        Assert.Empty(harness.Tool.Executions);
    }

    [Fact]
    public async Task A_resent_execution_reads_the_original_receipt_without_a_second_owner_execution()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        var first = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);
        var second = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);

        Assert.Equal(AiCommandStatusV1.Executed, first.Status);
        Assert.Equal(AiCommandStatusV1.Executed, second.Status);
        Assert.True(second.IsReplay);
        Assert.Equal(first.ResultVersion, second.ResultVersion);
        Assert.Single(harness.Tool.Executions);
        Assert.Equal(harness.Tool.Executions[0].RequestIdentityJson, Assert.Single(harness.Tool.Lookups).RequestIdentityJson);
        Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Executed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Own_HTTP_read_reconciles_the_actual_execution_receipt_after_a_lost_response(bool lostOwnerResponse, bool denyRead)
    {
        // The real endpoint and pipeline share this ledger and synthetic owner, rather than returning
        // an impossible mocked GET receipt. No SQL/production provider or command activation occurs.
        const string workTool = "work.record-note-add.v1";
        var harness = new Harness(toolId: workTool);
        var view = (await harness.Service().ProposeAsync(Proposal(toolId: workTool))).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Tool.ThrowAfterApplying = lostOwnerResponse;
        await using var app = WorkEndpointApp(harness);
        await app.StartAsync();
        using var client = app.GetTestClient();
        var route = $"/api/v1/ai/work-commands/{view.PreviewId:D}";
        using var execution = await client.PostAsJsonAsync(route + "/execute", new { previewHash = view.PreviewHash, approvalId = approval.ApprovalId });
        Assert.Equal(HttpStatusCode.OK, execution.StatusCode);
        var first = (await execution.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
        Assert.Equal(lostOwnerResponse ? "Unknown" : "Executed", first.Status);
        // The browser lost this response. Current source version no longer matches the preview;
        // only the exact original receipt may reconcile it.
        harness.Tool.TargetVersion = "rv-after-native-effect";
        if (denyRead) harness.Authority.Revoke(ToolPermission);
        using var reconciliation = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, reconciliation.StatusCode);
        var recovered = (await reconciliation.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
        if (denyRead)
        {
            // This is the actual endpoint body the Panel must keep unresolved, not a business refusal.
            Assert.Equal("Refused", recovered.Status);
            Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, recovered.ReasonCode);
            Assert.Null(recovered.Preview); Assert.Null(recovered.ApprovalId); Assert.Null(recovered.ResultVersion);
            Assert.False(recovered.IsReplay);
            Assert.Equal(AiCommandStateV1.Unknown, (await harness.Ledger.GetAsync(Company, view.PreviewId))!.State);
            Assert.Single(harness.Tool.Executions); Assert.Empty(harness.Tool.Lookups);
            return;
        }
        Assert.Equal("Executed", recovered.Status);
        Assert.True(recovered.IsReplay);
        Assert.Equal("rv-2", recovered.ResultVersion);
        Assert.Equal(approval.ApprovalId, recovered.ApprovalId);
        Assert.Equal(view.PreviewId, recovered.Preview!.PreviewId);
        Assert.Equal(view.PreviewHash, recovered.Preview.PreviewHash);
        var command = Assert.Single(harness.Tool.Executions);
        var lookup = Assert.Single(harness.Tool.Lookups);
        Assert.Equal(command.RequestIdentityJson, lookup.RequestIdentityJson);
        Assert.Equal(command.CommandContext.IdempotencyKey, lookup.CommandContext.IdempotencyKey);
        Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Executed);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("Previewed")]
    [InlineData("Approved")]
    [InlineData("SecondApproved")]
    public async Task Own_read_restores_each_unexecuted_preview_state_under_the_original_binding(string state)
    {
        var h = new Harness(); var view = (await h.Service().ProposeAsync(Proposal())).Preview!;
        if (state != "Previewed")
        {
            var first = await h.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
            if (state == "SecondApproved") await h.SecondApproveAsync(view, first.ApprovalId!.Value);
        }
        var read = await h.Service().ReadOwnAsync(view.PreviewId);
        Assert.Equal(state, read.Status.ToString()); Assert.Equal(view.PreviewHash, read.Preview!.PreviewHash);
        Assert.Empty(h.Tool.Executions); Assert.Empty(h.Tool.Lookups);
    }

    [Fact]
    public async Task HTTP_second_human_reads_the_native_preview_and_verifies_own_password_before_preparer_execution()
    {
        const string workTool = "work.record-note-add.v1";
        var h = new Harness(toolId: workTool);
        var view = (await h.Service().ProposeAsync(Proposal(toolId: workTool))).Preview!;
        var first = await h.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await using var app = WorkEndpointApp(h); await app.StartAsync(); using var client = app.GetTestClient();
        var route = $"/api/v1/ai/work-commands/{view.PreviewId:D}";
        using var self = await client.PostAsJsonAsync(route + "/second-approve", new { previewHash = view.PreviewHash, approvalId = first.ApprovalId, password = "SENTETIK-dogru" });
        Assert.Equal(AiCommandReasonCodesV1.SamePerson, (await self.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!.ReasonCode);
        h.User = new TestUser(OtherActor, Company, OtherCompany);
        using var own = await client.GetAsync(route); Assert.Equal(HttpStatusCode.NotFound, own.StatusCode);
        using var review = await client.GetAsync(route + "/second-review");
        var seen = (await review.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
        Assert.Equal("Approved", seen.Status); Assert.Equal(view.PreviewHash, seen.Preview!.PreviewHash);
        Assert.Equal(view.CanonicalCommandJson, seen.Preview.CanonicalCommandJson);
        using var wrong = await client.PostAsJsonAsync(route + "/second-approve", new { previewHash = view.PreviewHash, approvalId = first.ApprovalId, password = "SENTETIK-wrong" });
        Assert.Equal(AiCommandReasonCodesV1.StepUpRequired, (await wrong.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!.ReasonCode);
        using var second = await client.PostAsJsonAsync(route + "/second-approve", new { previewHash = view.PreviewHash, approvalId = first.ApprovalId, password = "SENTETIK-dogru" });
        var approved = (await second.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
        Assert.Equal("SecondApproved", approved.Status);
        Assert.True(approved.Preview!.RequiresSecondApproval); Assert.True(approved.Preview.RequiresStepUp);
        Assert.Empty(h.Tool.Executions);
        using var reread = await client.GetAsync(route + "/second-review");
        Assert.Equal("SecondApproved", (await reread.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!.Status);
        h.User = new TestUser(Actor, Company, OtherCompany);
        using var preparer = await client.GetAsync(route);
        Assert.Equal("SecondApproved", (await preparer.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!.Status);
        using var execute = await client.PostAsJsonAsync(route + "/execute", new { previewHash = view.PreviewHash, approvalId = first.ApprovalId });
        Assert.Equal("Executed", (await execute.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!.Status);
        Assert.Single(h.Tool.Executions); Assert.Single(h.StepUp.VerifiedActors);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("permission")]
    [InlineData("record")]
    [InlineData("hash")]
    [InlineData("approval")]
    [InlineData("expiry")]
    public async Task HTTP_second_approval_preserves_existing_company_permission_owner_hash_approval_and_expiry_fences(string loss)
    {
        const string workTool = "work.record-note-add.v1";
        var h = new Harness(toolId: workTool, injectCompanyDrift: loss == "company");
        var view = (await h.Service().ProposeAsync(Proposal(toolId: workTool))).Preview!;
        var first = await h.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        h.User = new TestUser(OtherActor, Company, OtherCompany);
        switch (loss)
        {
            case "company":
                h.CompanyScope.Set(OtherCompany); h.Authority.GrantedCompany = OtherCompany;
                Assert.True(h.User.CanAccessCompany(OtherCompany));
                Assert.True((await h.Authority.RevalidatePermissionScopeAsync(ErpPermissions.AiPanelUse, OtherCompany)).IsGranted);
                break;
            case "permission": h.Authority.Revoke(ToolPermission); break;
            case "record": h.Tool.CanRead = false; break;
            case "expiry": h.Time.Advance(TimeSpan.FromMinutes(15)); break;
        }
        await using var app = WorkEndpointApp(h); await app.StartAsync(); using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Company-Id", h.CompanyScope.CompanyId.ToString("D"));
        var route = $"/api/v1/ai/work-commands/{view.PreviewId:D}";
        using var response = await client.PostAsJsonAsync(route + "/second-approve", new
        {
            previewHash = loss == "hash" ? new string('f', 64) : view.PreviewHash,
            approvalId = loss == "approval" ? Guid.NewGuid() : first.ApprovalId!.Value,
            password = "SENTETIK-dogru",
        });
        if (loss == "company")
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain(view.PreviewHash, await response.Content.ReadAsStringAsync());
            Assert.Equal(AiCommandStateV1.Approved, (await h.Ledger.GetAsync(Company, view.PreviewId))!.State);
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
            Assert.Contains(result.Status, new[] { "Refused", "Invalidated" });
            Assert.Null(result.Preview); Assert.Null(result.ApprovalId);
        }
        Assert.Empty(h.Tool.Executions); Assert.Empty(h.StepUp.VerifiedActors);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("session")]
    [InlineData("company")]
    [InlineData("actor")]
    [InlineData("unavailable")]
    public async Task Own_read_never_relabels_an_unknown_command_without_its_authorized_owner_receipt(string loss)
    {
        var harness = new Harness(injectCompanyDrift: loss == "company");
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Tool.ThrowAfterApplying = true;
        Assert.Equal(AiCommandStatusV1.Unknown,
            (await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value)).Status);
        switch (loss)
        {
            case "permission": harness.Authority.Revoke(ToolPermission); break;
            case "session": harness.Session.SessionId = "v1.other-session-sentetik"; break;
            case "company": harness.CompanyScope.Set(OtherCompany); break;
            case "actor": harness.User = new TestUser(OtherActor, Company, OtherCompany); break;
            case "unavailable": harness.Tool.CanRead = false; break;
        }
        var read = await harness.Service().ReadOwnAsync(view.PreviewId);
        Assert.Null(read.Preview); Assert.Null(read.ResultVersion);
        if (loss == "unavailable") Assert.Equal(AiCommandStatusV1.Unknown, read.Status);
        Assert.Equal(AiCommandStateV1.Unknown, (await harness.Ledger.GetAsync(Company, view.PreviewId))!.State);
        Assert.Single(harness.Tool.Executions);
        Assert.DoesNotContain(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Invalidated);
    }

    [Theory]
    [InlineData("approve", "permission")]
    [InlineData("approve", "session")]
    [InlineData("approve", "record")]
    [InlineData("approve", "ceiling")]
    [InlineData("review", "permission")]
    [InlineData("review", "session")]
    [InlineData("review", "record")]
    [InlineData("review", "ceiling")]
    [InlineData("execute", "permission")]
    [InlineData("execute", "session")]
    [InlineData("execute", "record")]
    [InlineData("execute", "ceiling")]
    [InlineData("unknown", "permission")]
    [InlineData("unknown", "session")]
    [InlineData("unknown", "record")]
    [InlineData("unknown", "ceiling")]
    public async Task Replaying_or_reading_a_preview_rechecks_current_permission_session_and_owner_record_access(
        string operation, string loss)
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        var executed = operation is "execute" or "unknown";
        if (executed)
        {
            await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
            harness.Tool.ThrowAfterApplying = operation == "unknown";
            var first = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);
            Assert.Equal(operation == "unknown" ? AiCommandStatusV1.Unknown : AiCommandStatusV1.Executed, first.Status);
        }

        switch (loss)
        {
            case "permission": harness.Authority.Revoke(ToolPermission); break;
            case "session": harness.Session.SessionId = "v1.other-session-sentetik"; break;
            case "record": harness.Tool.CanRead = false; break;
            case "ceiling": harness.LowerDataCeiling(); break;
        }
        var result = operation switch
        {
            "approve" => await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash),
            "review" => await harness.Service().ReviewAsync(view.PreviewId),
            _ => await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value),
        };

        Assert.Null(result.Preview);
        Assert.Null(result.ApprovalId);
        Assert.Null(result.ResultVersion);
        if (loss == "permission") Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, result.ReasonCode);
        if (loss == "session") Assert.Equal(AiCommandReasonCodesV1.SessionInvalid, result.ReasonCode);
        if (loss == "ceiling") Assert.Equal(AiCommandReasonCodesV1.DataClassNotAllowed, result.ReasonCode);
        Assert.Equal(executed ? 1 : 0, harness.Tool.Executions.Count);
        if (executed)
            Assert.Equal(operation == "unknown" ? AiCommandStateV1.Unknown : AiCommandStateV1.Executed,
                (await harness.Ledger.GetAsync(Company, view.PreviewId))!.State);
    }

    [Fact]
    public async Task Late_permission_loss_during_original_receipt_lookup_releases_no_preview_and_preserves_the_execution()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);
        harness.Tool.BeforeLookupResult = () => harness.Authority.Revoke(ToolPermission);

        var replay = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);

        Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, replay.ReasonCode);
        Assert.Null(replay.Preview);
        Assert.Null(replay.ResultVersion);
        Assert.Single(harness.Tool.Executions);
        Assert.Equal(AiCommandStateV1.Executed, (await harness.Ledger.GetAsync(Company, view.PreviewId))!.State);
    }

    [Fact]
    public async Task A_resent_second_approval_does_not_disclose_the_preview_after_its_permission_is_revoked()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Authority.RevokeFor(OtherActor, ToolPermission);

        var replay = await harness.SecondApproveAsync(view, approval.ApprovalId.Value);

        Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, replay.ReasonCode);
        Assert.Null(replay.Preview);
        Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.SecondApproved);
        Assert.Empty(harness.Tool.Executions);
    }

    [Fact]
    public async Task An_executed_receipt_can_be_read_after_its_effect_changed_the_target_without_repreview_or_reexecution()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        var first = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);
        var previewCount = harness.Tool.Previews.Count;
        harness.Tool.TargetVersion = "rv-2";
        harness.Tool.CurrentName = "SENTETIK yeni ad";
        harness.Time.Advance(TimeSpan.FromHours(1));

        var replay = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);

        Assert.Equal(AiCommandStatusV1.Executed, replay.Status);
        Assert.True(replay.IsReplay);
        Assert.Equal(first.ResultVersion, replay.ResultVersion);
        Assert.Equal(previewCount, harness.Tool.Previews.Count);
        Assert.Single(harness.Tool.Executions);
        Assert.Single(harness.Tool.Lookups);
        Assert.Equal(AiCommandStateV1.Executed, (await harness.Ledger.GetAsync(Company, view.PreviewId))!.State);
    }

    [Fact]
    public async Task A_resent_approval_returns_the_recorded_approval()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        var first = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        var second = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        Assert.Equal(first.ApprovalId, second.ApprovalId);
        Assert.True(second.IsReplay);
        Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Approved);
    }

    [Fact]
    public async Task An_unknown_owner_outcome_is_only_looked_up_on_resend_never_executed_again()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        harness.Tool.ThrowAfterApplying = true;

        var unknown = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);
        harness.Tool.ThrowAfterApplying = false;
        var resolved = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);

        Assert.Equal(AiCommandStatusV1.Unknown, unknown.Status);
        Assert.Equal(AiCommandStatusV1.Executed, resolved.Status);
        Assert.True(resolved.IsReplay);
        Assert.Single(harness.Tool.Executions);
        var lookup = Assert.Single(harness.Tool.Lookups);
        Assert.Equal(harness.Tool.Executions[0].RequestIdentityJson, lookup.RequestIdentityJson);
    }

    [Theory]
    [InlineData(AiCommandEffectV1.Approval)]
    [InlineData(AiCommandEffectV1.Rejection)]
    [InlineData(AiCommandEffectV1.Payment)]
    [InlineData(AiCommandEffectV1.PeriodClose)]
    [InlineData(AiCommandEffectV1.RoleOrPermissionAssignment)]
    [InlineData(AiCommandEffectV1.PolicyPublication)]
    public async Task A_closed_list_effect_is_refused_even_when_allowlisted(AiCommandEffectV1 effect)
    {
        var harness = new Harness(effects: [AiCommandEffectV1.RecordChange, effect]);

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandStatusV1.Refused, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.ClosedCommand, result.ReasonCode);
        Assert.Empty(harness.Tool.Previews);
        Assert.Contains(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Refused
            && item.ReasonCode == AiCommandReasonCodesV1.ClosedCommand);
        Assert.Equal(SecurityEventReasonCodesV1.AiToolNotAllowed, Assert.Single(harness.Writer.Events).ReasonCode);
        harness.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("test.invoice-approve.v1", "RenameItem", ToolPermission)]
    [InlineData("test.item-rename.v1", "RejectRequest", ToolPermission)]
    [InlineData("test.item-rename.v1", "RenameItem", "finance.payments.write")]
    [InlineData("test.period-close.v1", "RenameItem", ToolPermission)]
    [InlineData("test.item-rename.v1", "AssignRole", ToolPermission)]
    [InlineData("test.item-rename.v1", "PublishPolicy", ToolPermission)]
    public async Task A_closed_family_name_is_refused_even_when_the_declared_effect_is_a_record_change(
        string toolId, string commandName, string permission)
    {
        var harness = new Harness(toolId: toolId, commandName: commandName, permission: permission);

        var result = await harness.Service().ProposeAsync(Proposal(toolId));

        Assert.Equal(AiCommandStatusV1.Refused, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.ClosedCommand, result.ReasonCode);
        Assert.Empty(harness.Tool.Previews);
    }

    [Fact]
    public async Task A_command_tool_without_an_effect_declaration_is_refused()
    {
        var harness = new Harness(declareEffects: false);

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandReasonCodesV1.ClosedCommand, result.ReasonCode);
        Assert.Empty(harness.Tool.Previews);
    }

    [Theory]
    [InlineData("sales.order-approve.v1", true)]
    [InlineData("purchasing.requests.reject", true)]
    [InlineData("ApproveOrder", true)]
    [InlineData("finance.payment-create.v1", true)]
    [InlineData("accounting.period-close.v1", true)]
    [InlineData("identity.roles.assign", true)]
    [InlineData("settings.policy-publish.v1", true)]
    [InlineData("work.tasks.create", false)]
    [InlineData("RenameItem", false)]
    [InlineData("test.item-rename.v1", false)]
    public void The_closed_list_reads_words_of_ids_command_names_and_permissions(string name, bool closed) =>
        Assert.Equal(closed, AiCommandClosedListV1.NamesClosedFamily(name));

    [Fact]
    public async Task Another_company_cannot_approve_or_execute_the_preview()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var other = new CompanyContext();
        other.Set(OtherCompany);
        harness.CompanyScope = other;
        harness.Authority.GrantedCompany = OtherCompany;
        var foreignApproval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        var foreignExecution = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.NotFound, foreignApproval.Status);
        Assert.Equal(AiCommandStatusV1.NotFound, foreignExecution.Status);
        Assert.Empty(harness.Tool.Executions);
        Assert.Equal(2, harness.Ledger.Events.Count(item => item.CompanyId == OtherCompany && item.Kind == AiCommandEventKindV1.Refused));
    }

    [Fact]
    public async Task Another_actor_in_the_same_company_cannot_approve_the_preview()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        harness.User = new TestUser(OtherActor, Company);
        var result = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        Assert.Equal(AiCommandStatusV1.NotFound, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.NotActor, result.ReasonCode);
    }

    [Fact]
    public async Task A_wrong_password_refuses_the_second_approval_and_records_a_security_event()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var wrong = await harness.SecondApproveAsync(view, approval.ApprovalId!.Value, "SENTETIK-yanlis");
        var empty = await harness.SecondApproveAsync(view, approval.ApprovalId.Value, null);
        var execution = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId.Value);

        Assert.Equal(AiCommandReasonCodesV1.StepUpRequired, wrong.ReasonCode);
        Assert.Equal(AiCommandReasonCodesV1.StepUpRequired, empty.ReasonCode);
        Assert.Equal(AiCommandReasonCodesV1.SecondApprovalRequired, execution.ReasonCode);
        Assert.Empty(harness.Tool.Executions);
        Assert.DoesNotContain(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.SecondApproved);
        Assert.Equal(2, harness.Writer.Events.Count(item => item.ReasonCode == SecurityEventReasonCodesV1.CredentialsInvalid
            && item.ActorId == OtherActor.ToString("D")));
        harness.AssertEveryEventIsValid();
    }

    [Theory]
    [InlineData("tool")]
    [InlineData("panel")]
    [InlineData("owner-version")]
    [InlineData("expiry")]
    public async Task Second_approval_rechecks_changes_while_the_password_verification_is_pending(string change)
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.StepUp.BeforeResultAsync = async token =>
        {
            ready.TrySetResult();
            await release.Task.WaitAsync(token);
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = harness.AsSecondApprover(() => harness.Service().SecondApproveAsync(view.PreviewId,
            view.PreviewHash, approval.ApprovalId!.Value, "SENTETIK-dogru", timeout.Token));
        try
        {
            await ready.Task.WaitAsync(timeout.Token);
            ChangeSecondApprovalBinding(harness, change);
        }
        finally { release.TrySetResult(); }
        var result = await pending;
        await AssertSecondApprovalBindingRefusalAsync(harness, view, approval.ApprovalId!.Value, result, change);
        Assert.Equal([OtherActor.ToString("D")], harness.StepUp.VerifiedActors);
    }

    [Theory]
    [InlineData("tool")]
    [InlineData("panel")]
    [InlineData("expiry")]
    [InlineData("authority")]
    public async Task Second_approval_rechecks_authority_and_expiry_after_its_final_owner_preview(string change)
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        // Only the preview after successful password verification changes the binding.
        harness.StepUp.BeforeResultAsync = _ =>
        {
            harness.Tool.BeforePreviewResult = () => ChangeSecondApprovalBinding(harness, change);
            return Task.CompletedTask;
        };
        var result = await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        await AssertSecondApprovalBindingRefusalAsync(harness, view, approval.ApprovalId!.Value, result, change);
        Assert.Equal([OtherActor.ToString("D")], harness.StepUp.VerifiedActors);
    }

    private static void ChangeSecondApprovalBinding(Harness harness, string change)
    {
        switch (change)
        {
            case "tool": harness.Authority.RevokeFor(OtherActor, ToolPermission); break;
            case "panel": harness.Authority.RevokeFor(OtherActor, ErpPermissions.AiPanelUse); break;
            case "owner-version": harness.Tool.TargetVersion = "rv-changed-during-step-up"; break;
            case "expiry": harness.Time.Advance(TimeSpan.FromMinutes(15)); break;
            case "authority": harness.Authority.RoleCode = "ROLE-SENTETIK-CHANGED"; break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
    }

    private static async Task AssertSecondApprovalBindingRefusalAsync(Harness harness, AiCommandPreviewViewV1 view,
        Guid approvalId, AiCommandPipelineResultV1 result, string change)
    {
        var expectedReason = change switch
        {
            "tool" or "panel" => AiCommandReasonCodesV1.PermissionMissing,
            "owner-version" => AiCommandReasonCodesV1.PreviewStale,
            "expiry" => AiCommandReasonCodesV1.PreviewExpired,
            "authority" => AiCommandReasonCodesV1.AuthorityChanged,
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };
        Assert.Equal((change is "tool" or "panel" ? AiCommandStatusV1.Refused : AiCommandStatusV1.Invalidated, expectedReason),
            (result.Status, result.ReasonCode));
        Assert.Null(result.Preview);
        Assert.Null(result.ApprovalId);
        Assert.Empty(harness.Tool.Executions);
        Assert.DoesNotContain(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.SecondApproved);
        Assert.Contains(harness.Ledger.Events, item => item.PreviewId == view.PreviewId && item.ReasonCode == expectedReason);
        var stored = (await harness.Ledger.GetAsync(Company, view.PreviewId))!;
        Assert.Null(stored.SecondApprovalId);
        Assert.Null(stored.SecondApprovedBy);
        Assert.Null(stored.SecondApprovedAtUtc);
        var execution = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approvalId);
        Assert.Equal(change is "tool" or "panel" ? AiCommandReasonCodesV1.SecondApprovalRequired : expectedReason, execution.ReasonCode);
        Assert.Null(execution.Preview);
        Assert.Empty(harness.Tool.Executions);
        harness.AssertEveryEventIsValid();
    }

    [Fact]
    public async Task The_preparer_and_first_approver_cannot_give_the_second_approval()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var same = await harness.Service().SecondApproveAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value, "SENTETIK-dogru");

        Assert.Equal(AiCommandStatusV1.Refused, same.Status);
        Assert.Equal(AiCommandReasonCodesV1.SamePerson, same.ReasonCode);
        Assert.Empty(harness.StepUp.VerifiedActors);
        Assert.DoesNotContain(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.SecondApproved);
    }

    [Fact]
    public async Task Execution_without_the_second_approval_is_refused()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var result = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.Refused, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.SecondApprovalRequired, result.ReasonCode);
        Assert.Empty(harness.Tool.Executions);
    }

    [Fact]
    public async Task A_second_approver_without_the_tool_permission_is_refused_before_the_password()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        harness.Authority.RevokeFor(OtherActor, ToolPermission);
        var review = await harness.AsSecondApprover(() => harness.Service().ReviewAsync(view.PreviewId));
        var result = await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, review.ReasonCode);
        Assert.Equal(AiCommandReasonCodesV1.PermissionMissing, result.ReasonCode);
        Assert.Empty(harness.StepUp.VerifiedActors);
    }

    [Fact]
    public async Task An_authorized_second_approver_reviews_the_same_preview_and_a_resent_second_approval_is_idempotent()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var review = await harness.AsSecondApprover(() => harness.Service().ReviewAsync(view.PreviewId));
        var first = await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);
        var again = await harness.SecondApproveAsync(view, approval.ApprovalId.Value);

        Assert.Equal(view, review.Preview);
        Assert.Equal(AiCommandStatusV1.SecondApproved, first.Status);
        Assert.Equal(AiCommandStatusV1.SecondApproved, again.Status);
        Assert.True(again.IsReplay);
        Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.SecondApproved);
    }

    [Fact]
    public async Task A_second_approver_from_another_company_cannot_see_or_approve_the_preview()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var other = new CompanyContext();
        other.Set(OtherCompany);
        harness.CompanyScope = other;
        harness.Authority.GrantedCompany = OtherCompany;
        var review = await harness.AsSecondApprover(() => harness.Service().ReviewAsync(view.PreviewId));
        var result = await harness.SecondApproveAsync(view, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.NotFound, review.Status);
        Assert.Equal(AiCommandStatusV1.NotFound, result.Status);
        Assert.Empty(harness.StepUp.VerifiedActors);
    }

    [Fact]
    public async Task Execution_without_approval_or_with_another_approval_id_is_refused()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        var unapproved = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, Guid.NewGuid());
        await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        var mismatched = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, Guid.NewGuid());

        Assert.Equal(AiCommandReasonCodesV1.ApprovalRequired, unapproved.ReasonCode);
        Assert.Equal(AiCommandReasonCodesV1.ApprovalMismatch, mismatched.ReasonCode);
        Assert.Empty(harness.Tool.Executions);
    }

    [Fact]
    public async Task An_expired_preview_cannot_be_approved()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;

        harness.Time.Advance(TimeSpan.FromMinutes(15));
        var result = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        Assert.Equal(AiCommandStatusV1.Invalidated, result.Status);
        Assert.Equal(AiCommandReasonCodesV1.PreviewExpired, result.ReasonCode);
    }

    [Fact]
    public async Task A_rejected_preview_is_recorded_and_cannot_be_executed()
    {
        var harness = new Harness();
        var view = (await harness.Service().ProposeAsync(Proposal())).Preview!;
        var approval = await harness.Service().ApproveAsync(view.PreviewId, view.PreviewHash);

        var rejected = await harness.Service().RejectAsync(view.PreviewId, view.PreviewHash);
        var execution = await harness.Service().ExecuteAsync(view.PreviewId, view.PreviewHash, approval.ApprovalId!.Value);

        Assert.Equal(AiCommandStatusV1.Rejected, rejected.Status);
        Assert.Equal(AiCommandStatusV1.Rejected, execution.Status);
        Assert.Empty(harness.Tool.Executions);
        Assert.Single(harness.Ledger.Events, item => item.Kind == AiCommandEventKindV1.Rejected);
    }

    [Fact]
    public async Task Proposal_arguments_naming_a_company_or_an_unlisted_field_are_refused()
    {
        var harness = new Harness();

        var company = await harness.Service().ProposeAsync(Proposal(arguments: $"{{\"itemId\":\"{Target:D}\",\"companyId\":\"{OtherCompany:D}\"}}"));
        var unlisted = await harness.Service().ProposeAsync(Proposal(arguments: $"{{\"itemId\":\"{Target:D}\",\"price\":1}}"));

        Assert.Equal(AiCommandStatusV1.Invalid, company.Status);
        Assert.Equal(AiCommandStatusV1.Invalid, unlisted.Status);
        Assert.Empty(harness.Tool.Previews);
    }

    [Fact]
    public async Task A_tool_missing_from_the_command_allowlist_is_refused()
    {
        var harness = new Harness(allowlisted: false);

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandReasonCodesV1.ToolNotAllowed, result.ReasonCode);
        Assert.Empty(harness.Tool.Previews);
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("not-a-pin")]
    public async Task A_command_tool_whose_card_no_longer_matches_its_approved_pin_is_refused(string stalePin)
    {
        // WP-A6: an allowlisted id+version is not enough; the card the model sees must be the approved one.
        var harness = new Harness(configureCommands: commands => commands.AllowedTools.ForEach(entry => entry.DescriptionSha256 = stalePin));

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandReasonCodesV1.ToolNotAllowed, result.ReasonCode);
        Assert.Empty(harness.Tool.Previews);
    }

    [Fact]
    public async Task The_default_unconfigured_ledger_keeps_the_pipeline_unavailable()
    {
        var harness = new Harness();
        harness.LedgerOverride = new UnconfiguredAiCommandLedger();

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandStatusV1.Unavailable, result.Status);
        Assert.Equal(0, harness.Provider.Calls);
        Assert.Empty(harness.Tool.Previews);
    }

    [Fact]
    public async Task A_disabled_pipeline_never_calls_the_provider()
    {
        var harness = new Harness(configureCommands: options => options.Enabled = false);

        var result = await harness.Service().ProposeAsync(Proposal());

        Assert.Equal(AiCommandStatusV1.Disabled, result.Status);
        Assert.Equal(0, harness.Provider.Calls);
    }

    [Fact]
    public void The_shipped_configuration_keeps_the_pipeline_closed_with_a_15_minute_preview()
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "backend", "GoymenERP.Api", "appsettings.json");
        var shipped = new ConfigurationBuilder().AddJsonFile(path, optional: false, reloadOnChange: false).Build()
            .GetSection(AiCommandOptions.SectionName).Get<AiCommandOptions>();

        Assert.NotNull(shipped);
        Assert.False(shipped.Enabled);
        Assert.Equal(TimeSpan.FromMinutes(15), shipped.PreviewLifetime);
        Assert.Empty(shipped.AllowedTools);
    }

    private static AiCommandProposalRequestV1 Proposal(string toolId = ToolId, string? arguments = null) =>
        new("SENTETIK kalemin adini degistir", toolId, ToolVersion,
            arguments ?? $"{{\"itemId\":\"{Target:D}\",\"name\":\"SENTETIK yeni ad\"}}");

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class FixedCommandOptions(AiCommandOptions value) : IOptionsMonitor<AiCommandOptions>
    {
        public AiCommandOptions CurrentValue => value;
        public AiCommandOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiCommandOptions, string?> listener) => null;
    }

    // Synthetic storage behind the real Work adapter. The existing SQL owner test separately pins
    // native CollaborationAttempts 409 persistence; this fixture exposes that same immutable port contract.
    private sealed class StoredWorkRefusal(Harness h, bool loseResponse) : IWorkAiCommandSourceV1
    {
        public WorkAiCommandReceiptV1? Receipt { get; private set; }
        public WorkCommandMetadataV1? Metadata { get; private set; }
        public int Writes { get; private set; }
        public int Lookups { get; private set; }
        public bool Denied { get; set; }
        public Task<WorkAiCommandTargetV1> ReadCommandTargetAsync(WorkAiCommandInputV1 input, CancellationToken token = default)
            => Task.FromResult(new WorkAiCommandTargetV1(Company, Guid.Parse(h.User.UserId!), "work.personal-task", Target, "1"));
        public Task<WorkAiCommandReceiptV1> ExecuteCommandAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default)
        {
            Assert.IsType<WorkAiCompleteTaskV1>(input); Writes++; Metadata = metadata;
            var stored = new WorkAiCommandReceiptV1(Company, Actor, WorkCollaborationCommandsV1.CompleteTask, new string('b', 64), "Refused", Target,
                null, "synthetic_native_version_conflict", "work.collaboration-attempt:synthetic-stored-refusal", metadata.CorrelationId, h.Time.GetUtcNow());
            Receipt = stored;
            if (loseResponse) throw new TimeoutException("Synthetic response lost after native refusal storage.");
            return Task.FromResult(stored);
        }
        public Task<WorkAiCommandReceiptV1?> FindCommandResultAsync(WorkAiCommandInputV1 input, WorkCommandMetadataV1 metadata, CancellationToken token = default)
        {
            Lookups++; Assert.IsType<WorkAiCompleteTaskV1>(input); Assert.Equal(Metadata, metadata);
            if (Denied) throw new UnauthorizedAccessException("Synthetic current native source access denied.");
            return Task.FromResult(Receipt);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Own_HTTP_read_releases_a_refusal_only_from_the_real_Work_adapter_verified_original_receipt(bool lostResponse, bool denyLookup)
    {
        const string toolId = "work.personal-task-complete.v1";
        var h = new Harness(toolId: toolId, permission: WorkPermissionManifestV1.TasksComplete);
        var owner = new StoredWorkRefusal(h, lostResponse); h.UseNativeWorkOwner(owner);
        var input = System.Text.Json.JsonSerializer.Serialize(new { taskId = Target, expectedVersion = "1" });
        var view = (await h.Service().ProposeAsync(Proposal(toolId: toolId, arguments: input))).Preview!;
        var approval = await h.Service().ApproveAsync(view.PreviewId, view.PreviewHash);
        Assert.Equal(AiCommandStatusV1.SecondApproved, (await h.SecondApproveAsync(view, approval.ApprovalId!.Value)).Status);
        await using var app = WorkEndpointApp(h); await app.StartAsync(); using var client = app.GetTestClient();
        var route = $"/api/v1/ai/work-commands/{view.PreviewId:D}";
        using var firstResponse = await client.PostAsJsonAsync(route + "/execute", new { previewHash = view.PreviewHash, approvalId = approval.ApprovalId });
        var first = (await firstResponse.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
        Assert.Equal(lostResponse ? "Unknown" : "Refused", first.Status); Assert.False(first.IsReplay);
        owner.Denied = denyLookup;
        using var response = await client.GetAsync(route);
        var read = (await response.Content.ReadFromJsonAsync<WorkAiCommandApiResultV1>())!;
        Assert.Null(read.Preview); Assert.Null(read.ApprovalId); Assert.Null(read.ResultVersion);
        Assert.Equal(denyLookup ? "Unknown" : "Refused", read.Status);
        Assert.Equal(!denyLookup, read.IsReplay);
        if (!denyLookup) Assert.Equal(owner.Receipt!.RefusalCode, read.ReasonCode);
        Assert.Equal(1, owner.Writes); Assert.Equal(1, owner.Lookups);
        Assert.Equal(denyLookup ? AiCommandStateV1.Unknown : AiCommandStateV1.Refused,
            (await h.Ledger.GetAsync(Company, view.PreviewId))!.State);
    }

    private static WebApplication WorkEndpointApp(Harness harness)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization(options => options.AddPolicy(ErpPermissions.AiPanelUse,
            policy => policy.RequireAuthenticatedUser()));
        builder.Services.AddScoped(_ => harness.Service());
        builder.Services.AddSingleton<IAiCommandLedgerV1>(harness.Ledger);
        builder.Services.AddSingleton<ICompanyContext>(harness.CompanyScope);
        builder.Services.AddScoped<ICurrentUser>(_ => harness.User);
        builder.Services.AddSingleton<IErpAuthorityRevalidationService>(harness.Authority);
        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, harness.User.UserId!)], "Synthetic"));
            await next();
        });
        app.UseAuthorization();
        app.MapAiWorkCommandEndpoints();
        return app;
    }

    private sealed class Harness
    {
        private readonly AiRuntimeOptions runtime;
        private readonly AiCommandOptions commands;

        public Harness(
            IReadOnlyCollection<AiCommandEffectV1>? effects = null,
            string toolId = ToolId,
            string commandName = "RenameItem",
            string permission = ToolPermission,
            bool declareEffects = true,
            bool allowlisted = true,
            Action<AiCommandOptions>? configureCommands = null,
            bool injectCompanyDrift = false)
        {
            runtime = new AiRuntimeOptions
            {
                Enabled = true,
                Provider = AiProviderKindsV1.Fake,
                PolicyRef = "TEST-AI-POLICY",
                PolicyVersion = 3,
                MaxQuestionLength = 200,
                MaxArgumentBytes = 512,
                MaxToolCallsPerRequest = 1,
                MaxDataClass = AiDataClassV1.Internal,
            };
            commands = new AiCommandOptions
            {
                Enabled = true,
                PreviewLifetime = TimeSpan.FromMinutes(15),
                AllowedTools = allowlisted ? [new AiAllowedToolOptions { ToolId = toolId, Version = ToolVersion }] : [],
            };
            configureCommands?.Invoke(commands);
            var descriptor = new AiToolDescriptorV1(toolId, ToolVersion, "Test", AiToolRiskClassV1.Write, AiDataClassV1.Internal,
                [permission], ["itemId", "name"], commandName,
                new AiContractRevisionV1("in-1", "out-1", "field-1", "limit-1", "catalogue-1", "authz-1", "source-1", "redact-1"));
            Tool = declareEffects
                ? new DeclaredCommandTool(descriptor, Time, effects ?? [AiCommandEffectV1.RecordChange])
                : new UndeclaredCommandTool(descriptor, Time);
            // WP-A6: the harness approves the pin of the card it registers, unless a test configured its own pin.
            foreach (var entry in commands.AllowedTools.Where(entry => entry.ToolId == toolId && entry.Version == ToolVersion
                         && entry.DescriptionSha256 is null))
            {
                entry.DescriptionSha256 = AiToolDescriptionPinV1.Compute(descriptor);
            }
            Authority = new FakeAuthority(() => User.UserId, ErpPermissions.AiPanelUse, permission);
            if (injectCompanyDrift) CompanyScope = new FaultInjectedCompanyContext();
            CompanyScope.Set(Company);
            Correlation.Set("corr-ai-komut-sentetik", null, SourceChannels.Web, null, null);
        }

        public ManualTime Time { get; } = new(Start);
        public CountingProvider Provider { get; } = new();
        public TestCommandTool Tool { get; }
        public InMemoryLedger Ledger { get; } = new();
        public IAiCommandLedgerV1? LedgerOverride { get; set; }
        public PasswordStepUp StepUp { get; } = new();
        public RecordingWriter Writer { get; } = new();
        public FakeAuthority Authority { get; }
        public FixedSessionResolver Session { get; } = new();
        public void LowerDataCeiling() => runtime.MaxDataClass = AiDataClassV1.Public;
        public ICurrentUser User { get; set; } = new TestUser(Actor, Company, OtherCompany);
        public ICompanyContext CompanyScope { get; set; } = new CompanyContext();
        public CorrelationContext Correlation { get; } = new();

        private Func<IAiOwnerCommandToolV1>? OwnerFactory { get; set; }
        public void UseNativeWorkOwner(IWorkAiCommandSourceV1 owner)
        {
            runtime.MaxDataClass = AiDataClassV1.Confidential;
            OwnerFactory = () => new WorkCompletePersonalTaskAiToolV1(owner, CompanyScope, User, new FixedCommandOptions(commands), Time);
            commands.AllowedTools.Single().DescriptionSha256 = AiToolDescriptionPinV1.Compute(OwnerFactory().Descriptor);
        }

        public AiCommandPipeline Service() => new(
            Options.Create(runtime),
            Options.Create(commands),
            new TestHostEnvironment("Development"),
            Provider,
            new AiCommandToolCatalog([OwnerFactory?.Invoke() ?? Tool], Options.Create(commands)),
            LedgerOverride ?? Ledger,
            StepUp,
            User,
            CompanyScope,
            Authority,
            Session,
            Correlation,
            Writer,
            Time);

        /// <summary>Runs one call as the second approver (another user of the same company), then restores the preparer.</summary>
        public async Task<AiCommandPipelineResultV1> AsSecondApprover(Func<Task<AiCommandPipelineResultV1>> call)
        {
            var preparer = User;
            User = new TestUser(OtherActor, Company, OtherCompany);
            try
            {
                return await call();
            }
            finally
            {
                User = preparer;
            }
        }

        public Task<AiCommandPipelineResultV1> SecondApproveAsync(AiCommandPreviewViewV1 view, Guid approvalId, string? password = "SENTETIK-dogru") =>
            AsSecondApprover(() => Service().SecondApproveAsync(view.PreviewId, view.PreviewHash, approvalId, password));

        public void AssertEveryEventIsValid()
        {
            foreach (var securityEvent in Writer.Events)
            {
                Assert.Empty(SecurityEventV1Validator.Validate(securityEvent));
                Assert.Equal(SourceChannels.AiAssisted, securityEvent.SourceChannel);
            }
        }
    }

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public void Advance(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class CountingProvider : IAiModelProviderV1
    {
        private readonly FakeAiModelProvider inner = new();

        public int Calls { get; private set; }

        public string ProviderKind => inner.ProviderKind;

        public List<AiModelRequestV1> Requests { get; } = [];

        public Task<AiModelPlanV1> PlanAsync(AiModelRequestV1 request, CancellationToken cancellationToken = default)
        {
            Calls++;
            Requests.Add(request);
            return inner.PlanAsync(request, cancellationToken);
        }
    }

    /// <summary>Synthetic owner command: renames one item; the owner's own expected version and idempotency key are honoured.</summary>
    private class TestCommandTool(AiToolDescriptorV1 descriptor, TimeProvider time) : IAiOwnerCommandToolV1
    {
        private readonly Dictionary<string, AiOwnerRecordedResultV1> applied = new(StringComparer.Ordinal);

        public AiToolDescriptorV1 Descriptor { get; } = descriptor;
        public string TargetVersion { get; set; } = "rv-1";
        public string? CurrentName { get; set; }
        public TimeSpan OwnerPreviewLifetime { get; set; } = TimeSpan.FromMinutes(30);
        public bool ThrowAfterApplying { get; set; }
        public bool CanRead { get; set; } = true;
        public Action? BeforeLookupResult { get; set; }
        public Action? BeforePreviewResult { get; set; }
        public List<AiServerContextV1> Previews { get; } = [];
        public List<AiOwnerCommandRequestV1> Executions { get; } = [];
        public List<AiOwnerCommandRequestV1> Lookups { get; } = [];

        public Task<AiPreviewResultV1> PreviewAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken cancellationToken = default)
        {
            Previews.Add(context);
            if (!CanRead) return Task.FromResult(new AiPreviewResultV1(AiToolOutcomeV1.Denied));
            var now = time.GetUtcNow();
            var difference = $"{{\"name\":{{\"from\":\"{CurrentName ?? "SENTETIK eski ad"}\",\"to\":\"SENTETIK yeni ad\"}}}}";
            var result = new AiPreviewResultV1(AiToolOutcomeV1.Succeeded, new AiPreviewV1(
                Guid.NewGuid(), "item", Target, TargetVersion, input.ArgumentsJson, difference, [], now, now + OwnerPreviewLifetime));
            BeforePreviewResult?.Invoke();
            return Task.FromResult(result);
        }

        public Task<AiOwnerRecordedResultV1> ExecuteAsync(AiOwnerCommandRequestV1 request, CancellationToken cancellationToken = default)
        {
            var key = request.CommandContext.IdempotencyKey;
            if (applied.TryGetValue(key, out var existing))
            {
                return Task.FromResult(existing);
            }

            Executions.Add(request);
            var result = Recorded(request, isReplay: false);
            applied[key] = Recorded(request, isReplay: true);
            if (ThrowAfterApplying)
            {
                throw new TimeoutException("Synthetic lost response after the owner applied the command.");
            }

            return Task.FromResult(result);
        }

        public Task<AiOwnerLookupResultV1> FindResultAsync(AiOwnerCommandRequestV1 request, CancellationToken cancellationToken = default)
        {
            Lookups.Add(request);
            BeforeLookupResult?.Invoke();
            if (!CanRead) throw new UnauthorizedAccessException("Synthetic owner record access was revoked.");
            return Task.FromResult(applied.TryGetValue(request.CommandContext.IdempotencyKey, out var recorded)
                ? new AiOwnerLookupResultV1(request, recordedResult: recorded)
                : new AiOwnerLookupResultV1(request));
        }

        private AiOwnerRecordedResultV1 Recorded(AiOwnerCommandRequestV1 request, bool isReplay) => new(
            request,
            new AiOwnerEvidenceBindingV1(request.RequestIdentityJson, request.CommandContext.IdempotencyKey, Descriptor.OwnerModule,
                Descriptor.OwnerCommandName!, Descriptor.Contract.SourceContract, "owner-evidence-sentetik", time.GetUtcNow()),
            new AiCommandResultV1(AiCommandOutcomeV1.Applied, "rv-2", isReplay: isReplay));
    }

    private sealed class DeclaredCommandTool(AiToolDescriptorV1 descriptor, TimeProvider time, IReadOnlyCollection<AiCommandEffectV1> effects)
        : TestCommandTool(descriptor, time), IAiOwnerCommandEffectsV1
    {
        public IReadOnlyCollection<AiCommandEffectV1> Effects { get; } = effects;
    }

    private sealed class UndeclaredCommandTool(AiToolDescriptorV1 descriptor, TimeProvider time) : TestCommandTool(descriptor, time);

    private sealed class InMemoryLedger : IAiCommandLedgerV1
    {
        private readonly Dictionary<(Guid CompanyId, Guid PreviewId), AiCommandRecordV1> records = [];

        public List<AiCommandLedgerEventV1> Events { get; } = [];

        public bool IsAvailable => true;

        public Task<bool> TryAddAsync(AiCommandRecordV1 record, IReadOnlyList<AiCommandLedgerEventV1> events, CancellationToken cancellationToken = default)
        {
            if (!records.TryAdd((record.CompanyId, record.PreviewId), record))
            {
                return Task.FromResult(false);
            }

            Events.AddRange(events);
            return Task.FromResult(true);
        }

        public Task<AiCommandRecordV1?> GetAsync(Guid companyId, Guid previewId, CancellationToken cancellationToken = default) =>
            Task.FromResult(records.TryGetValue((companyId, previewId), out var record) ? record : null);

        public Task<bool> TryReplaceAsync(AiCommandRecordV1 next, long expectedVersion, AiCommandLedgerEventV1 auditEvent, CancellationToken cancellationToken = default)
        {
            var key = (next.CompanyId, next.PreviewId);
            if (!records.TryGetValue(key, out var current) || current.Version != expectedVersion || next.Version != expectedVersion + 1)
            {
                return Task.FromResult(false);
            }

            records[key] = next;
            Events.Add(auditEvent);
            return Task.FromResult(true);
        }

        public Task<bool> AppendAsync(AiCommandLedgerEventV1 auditEvent, CancellationToken cancellationToken = default)
        {
            Events.Add(auditEvent);
            return Task.FromResult(true);
        }
    }

    /// <summary>Stands in for the LocalAccount password check: one synthetic password per test user.</summary>
    private sealed class PasswordStepUp : IAiStepUpVerifierV1
    {
        public List<string> VerifiedActors { get; } = [];
        public Func<CancellationToken, Task>? BeforeResultAsync { get; set; }

        public async Task<bool> IsVerifiedAsync(AiStepUpChallengeV1 challenge, string? password, CancellationToken cancellationToken = default)
        {
            var verified = password == "SENTETIK-dogru" && challenge.PreviewHash.Length == 64;
            if (verified)
            {
                VerifiedActors.Add(challenge.ActorId);
            }

            if (BeforeResultAsync is { } beforeResult) await beforeResult(cancellationToken);
            return verified;
        }
    }

    private sealed class FakeAuthority(Func<string?> currentUser, params string[] granted) : IErpAuthorityRevalidationService
    {
        private readonly HashSet<string> grants = new(granted, StringComparer.Ordinal);
        private readonly HashSet<(string User, string Permission)> revokedFor = [];

        public void RevokeFor(Guid user, string permission) => revokedFor.Add((user.ToString("D"), permission));

        public string RoleCode { get; set; } = "ROLE-SENTETIK";

        public Guid GrantedCompany { get; set; } = Company;

        public void Revoke(string permission) => grants.Remove(permission);

        /// <summary>Permissions held only on one site: granted, but not company wide.</summary>
        public HashSet<string> SiteScoped { get; } = new(StringComparer.Ordinal);

        /// <summary>The batched permission image cannot be read (the owner store fails).</summary>
        public bool FailBatch { get; set; }

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ScopeOf(permission, companyId));

        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            if (FailBatch) throw new InvalidOperationException("SENTETIK owner store failure");
            return Task.FromResult<AuthorityRevalidationBatch?>(new AuthorityRevalidationBatch(companyId, currentUser() ?? string.Empty,
                new AuthorizationSnapshot("SENTETIK-coherent-authority",
                    companyId == GrantedCompany ? new HashSet<Guid> { companyId } : new HashSet<Guid>(),
                    permissions.ToDictionary(permission => permission, permission => ScopeOf(permission, companyId), StringComparer.Ordinal))));
        }

        private PermissionScope ScopeOf(string permission, Guid companyId) =>
            companyId == GrantedCompany && grants.Contains(permission) && !revokedFor.Contains((currentUser() ?? string.Empty, permission))
                ? new PermissionScope(true, !SiteScoped.Contains(permission), new HashSet<string>(StringComparer.Ordinal) { RoleCode },
                    SiteScoped.Contains(permission) ? new HashSet<Guid> { SiteOnlyScope } : new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied;
    }

    private static readonly Guid SiteOnlyScope = Guid.Parse("eeeeeeee-0000-4000-8000-0000000000e2");

    private sealed class RecordingWriter : ISecurityEventWriterV1
    {
        public List<SecurityEventV1> Events { get; } = [];

        public Task<SecurityEventWriteResultV1> WriteAsync(SecurityEventV1 securityEvent, CancellationToken cancellationToken = default)
        {
            Events.Add(securityEvent);
            return Task.FromResult(SecurityEventWriteResultV1.Written(
                SecurityEventWriteFailureModesV1.Resolve(securityEvent.EventType, securityEvent.Phase)));
        }
    }

    private sealed class TestUser(Guid userId, params Guid[] companies) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = companies.ToHashSet();
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class FixedSessionResolver : IActorSessionBindingResolver
    {
        public string SessionId { get; set; } = "v1.session-sentetik";
        public Task<string?> ResolveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(SessionId);
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

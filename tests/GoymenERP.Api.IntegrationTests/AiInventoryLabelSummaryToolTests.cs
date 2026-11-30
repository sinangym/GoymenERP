using System.Text.Json;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.IntegrationTests;

// Public native owner double only; no stock mutation, independent calculator, SQL or provider acceptance.
public sealed class AiInventoryLabelSummaryToolTests
{
    [Fact]
    public async Task Exact_label_and_native_kg_piece_facts_are_canonical_content_bound_without_private_fields()
    {
        var f = new Fixture(); var answer = await f.Read();
        Assert.Equal(AiToolOutcomeV1.Succeeded, answer.Outcome); Assert.Equal(1, f.Owner.Calls); Assert.Equal(f.Id, f.Owner.LastId);
        Assert.Equal((InventoryLabelSummaryAiToolV1.TargetKind, f.Id), (answer.Source!.TargetKind, answer.Source.TargetId));
        Assert.Equal(AiSourceVersionV1.Of([answer.ContentJson!]), answer.Source.SourceVersion);
        var content = JsonSerializer.Deserialize<InventoryLabelSummaryAiContentV1>(answer.ContentJson!, Json)!;
        Assert.Equal("9007199254740993", content.LabelVersion); Assert.Equal(TestCompanyIds.CompanyA, content.CompanyId);
        Assert.Equal("10.125", content.Balances.PhysicalKg); Assert.Equal("8", content.Balances.FreeKg); Assert.Equal("2.125", content.Balances.BlockedKg);
        Assert.Equal(3, content.Balances.PhysicalPieces); Assert.Equal(2, content.Balances.FreePieces); Assert.Equal(1, content.Balances.BlockedPieces);
        Assert.Equal(2, content.Balances.Positions.Count); Assert.Equal("2.125", content.Balances.Positions[1].QuantityKg);
        Assert.DoesNotContain("PRIVATE", answer.ContentJson); Assert.DoesNotContain("999999", answer.ContentJson);
        Assert.DoesNotContain("genealogy", answer.ContentJson); Assert.DoesNotContain("movement", answer.ContentJson);
        Assert.Equal(new[] { "balances", "classification", "companyId", "documentStatus", "labelId", "labelVersion", "lotId", "productId" },
            JsonDocument.Parse(answer.ContentJson!).RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { ErpPermissions.InventoryBalancesRead, ErpPermissions.InventoryLabelsRead }, f.Tool.Descriptor.RequiredPermissions);
    }

    [Theory]
    [InlineData("{}")] [InlineData("[]")] [InlineData("bad")]
    [InlineData("{\"labelId\":null}")] [InlineData("{\"labelId\":1}")]
    [InlineData("{\"labelId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public async Task Invalid_selection_never_defaults_or_reads(string args)
    { var f = new Fixture(); Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(args)).Outcome); Assert.Equal(0, f.Owner.Calls); Assert.Equal(0, f.Authority.Calls); }

    [Theory]
    [InlineData("companyId")] [InlineData("price")] [InlineData("labelId")]
    public async Task Unknown_and_duplicate_fields_do_not_reach_owner(string field)
    { var f = new Fixture(); Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(f.Arguments.Insert(1, $"\"{field}\":\"{f.Id}\","))).Outcome); Assert.Equal(0, f.Owner.Calls); }

    [Theory]
    [InlineData("missing")] [InlineData("identity")] [InlineData("company")] [InlineData("id")] [InlineData("version")]
    [InlineData("lot")] [InlineData("classification")] [InlineData("document-status")] [InlineData("balances")]
    [InlineData("balance-id")] [InlineData("positions")] [InlineData("product")] [InlineData("owner-kind")]
    [InlineData("custodian-kind")] [InlineData("block")] [InlineData("owner-id")] [InlineData("location")]
    [InlineData("duplicate")] [InlineData("negative-pieces")]
    public async Task Malformed_or_foreign_native_snapshot_never_becomes_grounding(string fault)
    {
        var f = new Fixture(); var d = f.Owner.Answer; var p = d.Balances.Positions[0];
        f.Owner.Answer = fault switch
        {
            "missing" => null!, "identity" => d with { Identity = null! },
            "company" => d with { Identity = d.Identity with { CompanyId = TestCompanyIds.CompanyB } },
            "id" => d with { Identity = d.Identity with { LabelId = Guid.NewGuid() } },
            "version" => d with { LabelVersion = "01" }, "lot" => d with { Identity = d.Identity with { LotId = Guid.NewGuid() } },
            "classification" => d with { Identity = d.Identity with { Classification = "Sellable" } },
            "document-status" => d with { Identity = d.Identity with { DocumentStatus = "Ready" } },
            "balances" => d with { Balances = null! }, "balance-id" => d with { Balances = d.Balances with { LabelId = Guid.NewGuid() } },
            "positions" => d with { Balances = d.Balances with { Positions = null! } },
            "product" => d with { Balances = d.Balances with { Positions = [p with { ProductId = Guid.NewGuid() }] } },
            "owner-kind" => d with { Balances = d.Balances with { Positions = [p with { OwnerKind = "User" }] } },
            "custodian-kind" => d with { Balances = d.Balances with { Positions = [p with { CustodianKind = "User" }] } },
            "block" => d with { Balances = d.Balances with { Positions = [p with { Block = "Available" }] } },
            "owner-id" => d with { Balances = d.Balances with { Positions = [p with { OwnerId = Guid.Empty }] } },
            "location" => d with { Balances = d.Balances with { Positions = [p with { LocationId = Guid.Empty }] } },
            "duplicate" => d with { Balances = d.Balances with { Positions = [p, p] } },
            _ => d with { Balances = d.Balances with { PhysicalPieces = -1 } }
        };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, answer.Outcome); Assert.Null(answer.Source); Assert.Null(answer.ContentJson);
    }

    [Theory]
    [InlineData("physical", "-1")] [InlineData("free", "-1")] [InlineData("blocked", "-1")] [InlineData("position", "-1")]
    [InlineData("physical", "1.0001")] [InlineData("free", "1e2")] [InlineData("position", "1,25")]
    public async Task Kg_native_sign_precision_and_invariant_text_are_validated_without_rounding(string field, string text)
    {
        var f = new Fixture(); var b = f.Owner.Answer.Balances;
        f.Owner.Answer = f.Owner.Answer with { Balances = field switch
        { "physical" => b with { PhysicalKg = text }, "free" => b with { FreeKg = text }, "blocked" => b with { BlockedKg = text },
            _ => b with { Positions = [b.Positions[0] with { QuantityKg = text }] } } };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, answer.Outcome); Assert.Null(answer.ContentJson);
    }

    [Fact]
    public async Task Empty_current_stock_and_unassessed_classification_do_not_get_invented_piece_counts()
    {
        var f = new Fixture(); f.Owner.Answer = f.Owner.Answer with
        { Identity = f.Owner.Answer.Identity with { Classification = null }, Balances = new(f.Id, "0", "0", "0", []) };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, answer.Outcome);
        var content = JsonSerializer.Deserialize<InventoryLabelSummaryAiContentV1>(answer.ContentJson!, Json)!;
        Assert.Null(content.Classification); Assert.Null(content.Balances.PhysicalPieces); Assert.Empty(content.Balances.Positions);
    }

    [Fact]
    public async Task All_released_facts_change_hash_but_omitted_code_heat_and_print_reason_do_not()
    {
        var f = new Fixture(); var first = await f.Read(); var d = f.Owner.Answer;
        f.Owner.Answer = d with { Identity = d.Identity with { Code = "OTHER-PRIVATE", HeatNumber = "OTHER", Prints = [] } };
        Assert.Equal(first.Source!.SourceVersion, (await f.Read()).Source!.SourceVersion);
        f.Owner.Answer = d with { LabelVersion = "9007199254740994" };
        Assert.NotEqual(first.Source.SourceVersion, (await f.Read()).Source!.SourceVersion);
        f.Owner.Answer = d with { Identity = d.Identity with { DocumentStatus = "PendingDocuments" } };
        Assert.NotEqual(first.Source.SourceVersion, (await f.Read()).Source!.SourceVersion);
        f.Owner.Answer = d with { Balances = d.Balances with { FreeKg = "8.000" } };
        Assert.NotEqual(first.Source.SourceVersion, (await f.Read()).Source!.SourceVersion);
    }

    [Theory]
    [InlineData(ErpPermissions.InventoryLabelsRead)] [InlineData(ErpPermissions.InventoryBalancesRead)]
    public async Task Both_native_permissions_are_mandatory_companywide(string denied)
    {
        var f = new Fixture(); f.Authority.DeniedPermission = denied;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
        f = new Fixture(); f.Authority.ScopedPermission = denied;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData(ErpPermissions.InventoryLabelsRead)] [InlineData(ErpPermissions.InventoryBalancesRead)]
    public async Task Native_owner_callback_permission_revocation_releases_no_label(string permission)
    {
        var f = new Fixture(); f.Owner.After = () => f.Authority.DeniedPermission = permission;
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Denied, answer.Outcome);
        Assert.Null(answer.ContentJson); Assert.Null(answer.Source); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData(ErpPermissions.InventoryLabelsRead)] [InlineData(ErpPermissions.InventoryBalancesRead)]
    public async Task Final_coherent_measurement_observes_either_grant_loss_without_releasing_prior_label_evidence(string permission)
    {
        var f = new Fixture(); f.Authority.After = stage => { if (stage == 3) f.Authority.DeniedPermission = permission; };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome);
        Assert.Null(result.ContentJson); Assert.Null(result.Source); Assert.Equal(1, f.Owner.Calls);
        Assert.Equal(3, f.Authority.Calls); Assert.Equal(0, f.Authority.SingleCalls);
    }

    [Theory]
    [InlineData("unsupported")] [InlineData("actor")] [InlineData("company")]
    [InlineData("missing-permission")] [InlineData("extra-permission")] [InlineData("provider")]
    public async Task Unavailable_or_incoherent_batch_never_falls_back_to_sequential_permission_reads(string fault)
    {
        foreach (var stage in new[] { 1, 2, 3 })
        {
            var f = new Fixture(); f.Authority.BatchFault = fault; f.Authority.FaultAt = stage;
            var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome);
            Assert.Null(result.Source); Assert.Null(result.ContentJson);
            Assert.Equal(stage == 1 ? 0 : 1, f.Owner.Calls); Assert.Equal(0, f.Authority.SingleCalls);
        }
    }

    [Theory]
    [InlineData("denied")] [InlineData("membership")]
    public async Task A_coherent_denied_owner_or_missing_company_never_releases_label_facts(string fault)
    {
        var f = new Fixture(); f.Authority.BatchFault = fault; f.Authority.FaultAt = 3;
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome);
        Assert.Null(result.Source); Assert.Null(result.ContentJson); Assert.Equal(0, f.Authority.SingleCalls);
    }

    [Fact]
    public async Task Foreign_server_context_never_reaches_inventory_owner()
    {
        var f = new Fixture(); var answer = await f.Tool.ReadAsync(new(f.Arguments), f.Context with { CompanyId = TestCompanyIds.CompanyB });
        Assert.Equal(AiToolOutcomeV1.Denied, answer.Outcome); Assert.Equal(0, f.Owner.Calls); Assert.Equal(0, f.Authority.Calls);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("logout")] [InlineData("membership")]
    public async Task Owner_read_context_drift_releases_no_label(string fault)
    { var f = new Fixture(); f.Owner.After = () => f.Drift(fault); Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(1, f.Owner.Calls); }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public async Task Every_coherent_authority_callback_is_followed_by_captured_context_and_cancellation_fence(int stage)
    {
        var f = new Fixture(); f.Authority.After = n => { if (n == stage) f.Drift("actor"); };
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome); Assert.Equal(stage, f.Authority.Calls);
        f = new Fixture(); using var cancel = new CancellationTokenSource(); f.Authority.After = n => { if (n == stage) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancel.Token)); Assert.Equal(stage, f.Authority.Calls);
    }

    [Fact]
    public async Task Mutable_native_positions_are_detached_before_post_owner_permission_callback()
    {
        var f = new Fixture(); var positions = f.Owner.Answer.Balances.Positions.ToList();
        f.Owner.Answer = f.Owner.Answer with { Balances = f.Owner.Answer.Balances with { Positions = positions } };
        f.Authority.After = n => { if (n == 2) positions.Clear(); };
        var answer = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, answer.Outcome); Assert.Empty(positions);
        Assert.Equal(2, JsonSerializer.Deserialize<InventoryLabelSummaryAiContentV1>(answer.ContentJson!, Json)!.Balances.Positions.Count);
    }

    [Theory]
    [InlineData(401, AiToolOutcomeV1.Denied)] [InlineData(403, AiToolOutcomeV1.Denied)]
    [InlineData(404, AiToolOutcomeV1.NotFound)] [InlineData(409, AiToolOutcomeV1.Conflict)] [InlineData(503, AiToolOutcomeV1.Unavailable)]
    public async Task Native_outcome_is_preserved_after_fresh_authority(int status, AiToolOutcomeV1 outcome)
    { var f = new Fixture(); f.Owner.Failure = new InventoryLabelDetailException(status, "native"); Assert.Equal(outcome, (await f.Read()).Outcome); Assert.Equal(2, f.Authority.Calls); }

    [Fact]
    public async Task Missing_owner_authority_failure_and_owner_exception_stay_closed()
    {
        var f = new Fixture(); var tool = new InventoryLabelSummaryAiToolV1(null, f.Company, f.User, f.Authority, TimeProvider.System);
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await tool.ReadAsync(new(f.Arguments), f.Context)).Outcome);
        f.Authority.Failure = new InvalidOperationException("controlled"); Assert.Equal(AiToolOutcomeV1.Unavailable, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
        f = new Fixture(); f.Owner.Failure = new InvalidOperationException("controlled");
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await f.Read()).Outcome); Assert.Equal(2, f.Authority.Calls);
    }

    [Fact]
    public async Task Permission_loss_in_owner_failure_path_overrides_native_notfound_and_ignoring_cancel_does_not_release()
    {
        var f = new Fixture(); f.Owner.Failure = new InventoryLabelDetailException(404, "native");
        f.Owner.After = () => f.Authority.DeniedPermission = ErpPermissions.InventoryBalancesRead;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        f = new Fixture(); using var cancel = new CancellationTokenSource(); f.Owner.After = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancel.Token)); Assert.Equal(1, f.Owner.Calls);
        f = new Fixture(); using var before = new CancellationTokenSource(); before.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: before.Token)); Assert.Equal(0, f.Owner.Calls);
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static InventoryLabelDetailV1 Detail(Guid id, Guid company)
    {
        var product = Guid.NewGuid(); var lot = Guid.NewGuid(); var location = Guid.NewGuid();
        return new("9007199254740993", new(id, company, "PRIVATE-CODE", product, lot, "PRIVATE-HEAT", "PRIVATE-COIL", "Standard", "Complete",
            [], [new("PRIVATE-DOCUMENT", DateTimeOffset.UnixEpoch)], [new(1, DateTimeOffset.UnixEpoch, "PRIVATE-PRINT-REASON")], new(lot, "PRIVATE-LOT", null)),
            new(id, "10.125", "8", "2.125", [new("Company", company, "Company", company, location, product, "Free", "8", 2),
                new("Company", company, "Company", company, location, product, "Blocked", "2.125", 1)], 3, 2, 1),
            new(id, "PRIVATE-CODE", [], false), new(id, [], false));
    }
    internal sealed class Fixture
    {
        public Guid Id { get; } = Guid.NewGuid();
        public AiReportingOtifToolTests.TestCompany Company { get; } = new(); public AiReportingOtifToolTests.TestUser User { get; } = new();
        public NativeOwner Owner { get; } = new(); public NativeAuthority Authority { get; } = new(); public InventoryLabelSummaryAiToolV1 Tool { get; }
        private readonly string actor;
        public string Arguments => JsonSerializer.Serialize(new { labelId = Id });
        public AiServerContextV1 Context => new(TestCompanyIds.CompanyA, actor, "session", "scope", "authority", "correlation", null, null, null);
        public Fixture() { actor = User.Actor; Authority.Actor = actor; Owner.Answer = Detail(Id, TestCompanyIds.CompanyA); Tool = new(Owner, Company, User, Authority, TimeProvider.System); }
        public Task<AiReadResultV1> Read(string? args = null, CancellationToken token = default) => Tool.ReadAsync(new(args ?? Arguments), Context, token);
        public void Drift(string fault)
        { if (fault == "actor") User.Actor = Guid.NewGuid().ToString(); if (fault == "company") Company.Set(TestCompanyIds.CompanyB); if (fault == "logout") User.IsAuthenticated = false; if (fault == "membership") User.Access = false; }
    }
    internal sealed class NativeOwner : IInventoryLabelDetailsV1
    {
        public InventoryLabelDetailV1 Answer = null!; public Exception? Failure; public Action? After; public int Calls; public Guid LastId;
        public Task<InventoryLabelDetailV1> GetAsync(Guid labelId, CancellationToken cancellationToken = default)
        { Calls++; LastId = labelId; After?.Invoke(); return Failure is { } error ? Task.FromException<InventoryLabelDetailV1>(error) : Task.FromResult(Answer); }
    }
    internal sealed class NativeAuthority : IErpAuthorityRevalidationService
    {
        public string? DeniedPermission, ScopedPermission, BatchFault; public int Calls, SingleCalls; public Action<int>? After; public Exception? Failure;
        public string Actor = string.Empty;
        public int FaultAt = 1;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        { SingleCalls++; throw new InvalidOperationException("Label summary requires a native coherent batch, never sequential fallback."); }
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(new[] { ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead }, permissions);
            Assert.Equal(TestCompanyIds.CompanyA, companyId); Calls++;
            if (Failure is { } error) return Task.FromException<AuthorityRevalidationBatch?>(error);
            After?.Invoke(Calls);
            var fault = Calls == FaultAt ? BatchFault : null;
            if (fault == "unsupported") return Task.FromResult<AuthorityRevalidationBatch?>(null);
            if (fault == "provider") return Task.FromException<AuthorityRevalidationBatch?>(new InvalidOperationException("controlled batch outage"));
            if (fault == "denied") return Task.FromResult<AuthorityRevalidationBatch?>(AuthorityRevalidationBatch.Denied(companyId));
            var scopes = permissions.ToDictionary(permission => permission, permission => new PermissionScope(
                permission != DeniedPermission, permission != ScopedPermission, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
            if (fault == "missing-permission") scopes.Remove(ErpPermissions.InventoryLabelsRead);
            if (fault == "extra-permission") scopes.Add("unexpected.permission", PermissionScope.Denied);
            var snapshot = new AuthorizationSnapshot("SENTETIK-coherent-label-authority", fault == "membership" ? new HashSet<Guid>() : new HashSet<Guid> { companyId }, scopes);
            return Task.FromResult<AuthorityRevalidationBatch?>(new(fault == "company" ? TestCompanyIds.CompanyB : companyId,
                fault == "actor" ? "other-actor" : Actor, snapshot));
        }
    }
}

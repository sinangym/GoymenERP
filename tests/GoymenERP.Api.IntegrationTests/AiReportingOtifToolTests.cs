using System.Reflection;
using System.Text.Json;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;

namespace GoymenERP.Api.IntegrationTests;

// Controlled public Reporting port; not a new report calculator, real SQL, provider or activation acceptance.
public sealed class AiReportingOtifToolTests
{
    [Fact]
    public async Task One_native_page_is_copied_exactly_and_never_claimed_as_period_total()
    {
        var f = new Fixture(); var answer = await f.Read();
        Assert.Equal(AiToolOutcomeV1.Succeeded, answer.Outcome);
        Assert.Equal(1, f.Owner.Calls);
        Assert.Equal((ReportingCatalogV1.Otif, 1, 2), f.Owner.Selection);
        Assert.Equal("2026-11-01", f.Owner.Parameters!["from"]);
        Assert.Equal("2026-11-28", f.Owner.Parameters["to"]);
        var content = JsonSerializer.Deserialize<ReportingOtifAiContentV1>(answer.ContentJson!, Json)!;
        Assert.True(content.Table.HasMore);
        Assert.Equal(content.Table.Summary.Select(item => item.Id), content.SummaryScopes.Select(item => item.Id));
        Assert.All(content.SummaryScopes.Where(item => item.Id != "unmeasuredLines"), item => Assert.Equal("selected-page", item.Scope));
        Assert.Equal("native-owner-scan-window", content.SummaryScopes.Single(item => item.Id == "unmeasuredLines").Scope);
        Assert.Equal(JsonSerializer.Serialize(f.Owner.Answer, Json), JsonSerializer.Serialize(content.Table, Json));
        Assert.Equal("100.0000", content.Table.Rows[0][6]);
        Assert.Equal("7", content.Table.Summary.Single(item => item.Id == "unmeasuredLines").Value);
        Assert.Equal(f.Company.CompanyId, answer.Source!.TargetId);
        Assert.Equal(ReportingOtifAiToolV1.TargetKind, answer.Source.TargetKind);
        Assert.Equal(f.Owner.Answer.GeneratedAtUtc, answer.Source.AsOfUtc);
        Assert.Equal(AiDataClassV1.Confidential, answer.Source.DataClass);
        Assert.Equal(ReportingCatalogV1.Find(ReportingCatalogV1.Otif)!.RequiredPermissions, f.Tool.Descriptor.RequiredPermissions);
        Assert.Equal(AiSourceVersionV1.Of([answer.ContentJson!]), answer.Source.SourceVersion);
        Assert.Equal(new[] { "summaryScopes", "table" }, JsonDocument.Parse(answer.ContentJson!).RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("{}")] [InlineData("[]")] [InlineData("not-json")]
    [InlineData("{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"pageSize\":2}")]
    [InlineData("{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"page\":1}")]
    [InlineData("{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"page\":0,\"pageSize\":2}")]
    [InlineData("{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"page\":2147483648,\"pageSize\":2}")]
    [InlineData("{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"page\":\"1\",\"pageSize\":2}")]
    [InlineData("{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"page\":1,\"pageSize\":501}")]
    [InlineData("{\"from\":\"2026-11-31\",\"to\":\"2026-11-28\",\"page\":1,\"pageSize\":2}")]
    [InlineData("{\"from\":\"2026-11-02\",\"to\":\"2026-11-01\",\"page\":1,\"pageSize\":2}")]
    [InlineData("{\"from\":\"2024-01-01\",\"to\":\"2026-11-28\",\"page\":1,\"pageSize\":2}")]
    public async Task Missing_or_invalid_native_selection_does_not_default_or_read(string json)
    {
        var f = new Fixture();
        Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(json)).Outcome);
        Assert.Equal(0, f.Owner.Calls); Assert.Equal(0, f.Authority.Calls);
    }

    [Theory]
    [InlineData("\"companyId\":\"00000000-0000-0000-0000-000000000001\",")]
    [InlineData("\"measure\":\"new-ratio\",")]
    [InlineData("\"page\":1,")]
    [InlineData("\"export\":true,")]
    public async Task Unknown_or_duplicate_fields_never_reach_owner(string extra)
    {
        var f = new Fixture();
        Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Read(f.Arguments.Insert(1, extra))).Outcome);
        Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Missing_or_scoped_native_reports_permission_denies_before_read(bool scoped)
    {
        var f = new Fixture(); f.Authority.Granted = scoped; f.Authority.CompanyWide = false;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("logout")] [InlineData("claims")]
    public async Task Scope_drift_during_owner_read_releases_nothing(string fault)
    {
        var f = new Fixture(); f.Owner.AfterRead = () => f.Drift(fault);
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        Assert.Equal(1, f.Owner.Calls);
    }

    [Fact]
    public async Task Foreign_captured_context_never_reaches_reporting()
    {
        var f = new Fixture();
        var answer = await f.Tool.ReadAsync(new(f.Arguments), f.Context with { CompanyId = TestCompanyIds.CompanyB });
        Assert.Equal(AiToolOutcomeV1.Denied, answer.Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData("actor")] [InlineData("company")] [InlineData("logout")] [InlineData("claims")]
    public async Task Final_normal_completing_authority_callback_cannot_release_to_changed_context(string fault)
    {
        var f = new Fixture(); f.Authority.After = count => { if (count == 2) f.Drift(fault); };
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("before")] [InlineData("initial")] [InlineData("owner")] [InlineData("final")]
    public async Task Token_ignoring_callbacks_do_not_release_after_cancellation(string boundary)
    {
        var f = new Fixture(); using var cancellation = new CancellationTokenSource();
        if (boundary == "before") cancellation.Cancel();
        if (boundary == "initial") f.Authority.After = count => { if (count == 1) cancellation.Cancel(); };
        if (boundary == "owner") f.Owner.AfterRead = cancellation.Cancel;
        if (boundary == "final") f.Authority.After = count => { if (count == 2) cancellation.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Read(token: cancellation.Token));
        Assert.Equal(boundary is "before" or "initial" ? 0 : 1, f.Owner.Calls);
    }

    [Fact]
    public async Task Native_permission_revocation_and_owner_failure_are_failclosed()
    {
        var f = new Fixture(); f.Owner.AfterRead = () => f.Authority.Granted = false;
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        f = new Fixture(); f.Authority.Failure = new InvalidOperationException("controlled");
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await f.Read()).Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData(400, AiToolOutcomeV1.Invalid)] [InlineData(422, AiToolOutcomeV1.Invalid)]
    [InlineData(403, AiToolOutcomeV1.Denied)] [InlineData(404, AiToolOutcomeV1.NotFound)]
    [InlineData(409, AiToolOutcomeV1.Conflict)] [InlineData(503, AiToolOutcomeV1.Unavailable)]
    public async Task Actual_native_errors_preserve_outcome_and_have_no_content(int status, AiToolOutcomeV1 expected)
    {
        var f = new Fixture(); f.Owner.Failure = new ReportingException(status, "controlled", "page");
        var result = await f.Read(); Assert.Equal(expected, result.Outcome);
        Assert.Null(result.ContentJson); Assert.Null(result.Source); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("company")] [InlineData("report")] [InlineData("parameters")]
    [InlineData("page")] [InlineData("size")] [InlineData("columns")]
    [InlineData("row-width")] [InlineData("summary-id")] [InlineData("summary-value")]
    [InlineData("statuses")] [InlineData("timestamp")] [InlineData("null")]
    public async Task Malformed_or_cross_selected_owner_table_is_unavailable(string fault)
    {
        var f = new Fixture(); var t = f.Owner.Answer;
        f.Owner.Answer = fault switch
        {
            "company" => t with { CompanyId = TestCompanyIds.CompanyB },
            "report" => t with { ReportId = ReportingCatalogV1.PartyAging },
            "parameters" => t with { Parameters = new Dictionary<string, string> { ["from"] = "2026-10-01", ["to"] = "2026-11-28" } },
            "page" => t with { Page = 2 }, "size" => t with { PageSize = 3 },
            "columns" => t with { Columns = ["rawProofJson"] },
            "row-width" => t with { Rows = [new string?[] { "broken" }] },
            "summary-id" => t with { Summary = [new("periodTotal", "1")] },
            "summary-value" => t with { Summary = [new("pageLines", "unknown")] },
            "statuses" => t with { SourceStatuses = [new("private", "raw-proof")] },
            "timestamp" => t with { GeneratedAtUtc = default },
            _ => null!
        };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Fact]
    public async Task Final_callback_mutation_cannot_change_detached_owner_facts()
    {
        var f = new Fixture(); var rows = new List<IReadOnlyList<string?>>(f.Owner.Answer.Rows);
        var summary = new List<ReportingSummaryItemV1>(f.Owner.Answer.Summary);
        f.Owner.Answer = f.Owner.Answer with { Rows = rows, Summary = summary };
        var expected = JsonSerializer.Serialize(f.Owner.Answer, Json);
        f.Authority.After = count => { if (count == 2) { rows.Clear(); summary.Clear(); } };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        var content = JsonSerializer.Deserialize<ReportingOtifAiContentV1>(result.ContentJson!, Json)!;
        Assert.Equal(expected, JsonSerializer.Serialize(content.Table, Json));
    }

    [Fact]
    public async Task Missing_owner_is_unavailable_and_not_a_fabricated_zero_report()
    {
        var f = new Fixture(); var tool = new ReportingOtifAiToolV1(null, f.Company, f.User, f.Authority);
        var result = await tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.ContentJson);
    }

    [Fact]
    public async Task Native_empty_page_without_percent_is_preserved_without_inferring_a_ratio()
    {
        var f = new Fixture();
        f.Owner.Answer = f.Owner.Answer with { Rows = [], HasMore = false,
            Summary = [new("pageLines", "0"), new("otifLines", "0"), new("unmeasuredLines", "5")] };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        var content = JsonSerializer.Deserialize<ReportingOtifAiContentV1>(result.ContentJson!, Json)!;
        Assert.Empty(content.Table.Rows);
        Assert.DoesNotContain(content.Table.Summary, item => item.Id == "otifPercent");
        Assert.Equal("5", content.Table.Summary.Single(item => item.Id == "unmeasuredLines").Value);
        Assert.DoesNotContain(content.SummaryScopes, item => item.Id == "otifPercent");
        Assert.Equal("native-owner-scan-window", content.SummaryScopes.Single(item => item.Id == "unmeasuredLines").Scope);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Native_scan_window_unmeasured_count_is_not_relabelled_as_page_or_period_even_when_page_has_one_row(bool hasMore)
    {
        var f = new Fixture(); f.Owner.Answer = f.Owner.Answer with { HasMore = hasMore };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        var content = JsonSerializer.Deserialize<ReportingOtifAiContentV1>(result.ContentJson!, Json)!;
        Assert.Single(content.Table.Rows);
        Assert.Equal("7", content.Table.Summary.Single(item => item.Id == "unmeasuredLines").Value);
        Assert.Equal("native-owner-scan-window", content.SummaryScopes.Single(item => item.Id == "unmeasuredLines").Scope);
        Assert.Equal("selected-page", content.SummaryScopes.Single(item => item.Id == "pageLines").Scope);
        Assert.Equal("selected-page", content.SummaryScopes.Single(item => item.Id == "otifLines").Scope);
        Assert.Equal("selected-page", content.SummaryScopes.Single(item => item.Id == "otifPercent").Scope);
        Assert.Equal(JsonSerializer.Serialize(f.Owner.Answer, Json), JsonSerializer.Serialize(content.Table, Json));
        Assert.Contains("native-owner scan window", f.Tool.Descriptor.Description, StringComparison.Ordinal);
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal sealed class Fixture
    {
        public string Arguments { get; } = "{\"from\":\"2026-11-01\",\"to\":\"2026-11-28\",\"page\":1,\"pageSize\":2}";
        public TestCompany Company { get; } = new();
        public TestUser User { get; } = new();
        public TestAuthority Authority { get; } = new();
        public IReportingServiceV1 Service { get; } = DispatchProxy.Create<IReportingServiceV1, OtifOwnerProxy>();
        public OtifOwnerProxy Owner => (OtifOwnerProxy)Service;
        public ReportingOtifAiToolV1 Tool { get; }
        public AiServerContextV1 Context => new(TestCompanyIds.CompanyA, Actor, "synthetic-session", "scope", "authority", "correlation", null, null, null);
        private readonly string Actor;
        public Fixture()
        {
            Actor = User.Actor;
            Owner.Answer = Table(TestCompanyIds.CompanyA);
            Tool = new(Service, Company, User, Authority);
        }
        public Task<AiReadResultV1> Read(string? json = null, CancellationToken token = default) => Tool.ReadAsync(new(json ?? Arguments), Context, token);
        public void Drift(string fault)
        {
            if (fault == "actor") User.Actor = Guid.NewGuid().ToString();
            if (fault == "company") Company.Set(TestCompanyIds.CompanyB);
            if (fault == "logout") User.IsAuthenticated = false;
            if (fault == "claims") User.Access = false;
        }
    }
    internal static ReportingTableV1 Table(Guid company) => new(company, ReportingCatalogV1.Otif,
        new Dictionary<string, string> { ["from"] = "2026-11-01", ["to"] = "2026-11-28" },
        ReportingCatalogV1.Find(ReportingCatalogV1.Otif)!.Columns.Select(column => column.Id).ToArray(),
        [new string?[] { "SENTETIK-order", Guid.NewGuid().ToString(), "1", Guid.NewGuid().ToString(), "kg", "2026-11-20", "100.0000", "100.0000", "100.0000", "2026-11-20", "true" }],
        1, 2, true, [new("pageLines", "1"), new("otifLines", "1"), new("unmeasuredLines", "7"), new("otifPercent", "100")], [], DateTimeOffset.UtcNow);

    public class OtifOwnerProxy : DispatchProxy
    {
        public ReportingTableV1 Answer { get; set; } = null!;
        public Exception? Failure { get; set; }
        public Action? AfterRead { get; set; }
        public int Calls { get; private set; }
        public (string Report, int Page, int Size) Selection { get; private set; }
        public IReadOnlyDictionary<string, string?>? Parameters { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IReportingServiceV1.RunAsync)) throw new NotSupportedException("Read-only OTIF owner call only.");
            Calls++; Selection = ((string)args![0]!, (int)args[2]!, (int)args[3]!);
            Parameters = (IReadOnlyDictionary<string, string?>)args[1]!;
            if (Failure is { } failure) return Task.FromException<ReportingTableV1>(failure);
            AfterRead?.Invoke(); return Task.FromResult(Answer);
        }
    }
    internal sealed class TestCompany : ICompanyContext
    {
        public bool IsResolved => CompanyId != Guid.Empty;
        public Guid CompanyId { get; private set; } = TestCompanyIds.CompanyA;
        public void Set(Guid companyId) => CompanyId = companyId;
    }
    internal sealed class TestUser : ICurrentUser
    {
        public string Actor { get; set; } = Guid.NewGuid().ToString();
        public bool IsAuthenticated { get; set; } = true;
        public bool Access { get; set; } = true;
        public string? UserId => Actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { TestCompanyIds.CompanyA };
        public bool CanAccessCompany(Guid companyId) => Access && AllowedCompanyIds.Contains(companyId);
    }
    internal sealed class TestAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted = true, CompanyWide = true;
        public int Calls;
        public Exception? Failure;
        public Action<int>? After;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(ErpPermissions.SalesReportsRead, permission); Assert.Equal(TestCompanyIds.CompanyA, companyId);
            Calls++;
            if (Failure is { } failure) return Task.FromException<PermissionScope>(failure);
            var answer = new PermissionScope(Granted, CompanyWide, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
            After?.Invoke(Calls); return Task.FromResult(answer);
        }
    }
}

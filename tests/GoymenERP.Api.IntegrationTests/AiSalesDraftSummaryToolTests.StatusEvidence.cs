using System.Text.Json;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiSalesDraftSummaryToolTests
{
    [Fact]
    public async Task Same_version_native_status_is_whitelisted_without_money_people_or_a_new_blocker_engine()
    {
        var f = new Fixture(); var status = f.Owner.StatusAnswer;
        f.Owner.StatusAnswer = status with
        {
            CustomerAcceptance = new("Pending", "PRIVATE-old-accepted-revision"),
            Source = new("Unreadable"),
            Realization = status.Realization with { State = "PolicyUnavailable", BasisRevision = "PRIVATE-basis" },
            Invoicing = new("NoSource", SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance, "PRIVATE-price-basis")
        };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(1, f.Owner.StatusCalls);
        var content = JsonSerializer.Deserialize<SalesDraftSummaryAiContentV1>(result.ContentJson!, StatusJson)!;
        Assert.Equal(new SalesDraftStatusAiEvidenceV1("Draft", "Preparing", "Pending", "Unreadable", "PolicyUnavailable",
            "NoSource", SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance, "NoSource", false), content.StatusEvidence);
        Assert.DoesNotContain("PRIVATE", result.ContentJson!); Assert.DoesNotContain("999999.99", result.ContentJson!);
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source!.SourceVersion);
        using var json = JsonDocument.Parse(result.ContentJson!);
        Assert.Equal(new[] { "customerAcceptance", "financialClosure", "internalApproval", "invoicing", "invoicingGate",
            "lifecycle", "readyToClose", "realization", "source" }, json.RootElement.GetProperty("statusEvidence").EnumerateObject().Select(p => p.Name));
        Assert.Equal([SalesPermissionManifestV1.DraftsRead], f.Tool.Descriptor.RequiredPermissions);
    }

    [Theory]
    [InlineData("version")] [InlineData("revision")] [InlineData("approval")]
    [InlineData("lifecycle")] [InlineData("acceptance")] [InlineData("source")]
    [InlineData("realization")] [InlineData("invoice-state")] [InlineData("gate")]
    [InlineData("financial")] [InlineData("null")]
    public async Task Unknown_or_different_native_status_never_becomes_explanation_content(string fault)
    {
        var f = new Fixture(); var status = f.Owner.StatusAnswer;
        f.Owner.StatusAnswer = fault switch
        {
            "version" => status with { DraftVersion = "8" }, "revision" => status with { Revision = "Rev.1" },
            "approval" => status with { InternalApproval = new("Approved") },
            "lifecycle" => status with { Lifecycle = new("NewPolicy") },
            "acceptance" => status with { CustomerAcceptance = new("NewPolicy", null) },
            "source" => status with { Source = new("NewPolicy") },
            "realization" => status with { Realization = status.Realization with { State = "NewPolicy" } },
            "invoice-state" => status with { Invoicing = status.Invoicing with { State = "NewPolicy" } },
            "gate" => status with { Invoicing = status.Invoicing with { Gate = "guessed-blocker" } },
            "financial" => status with { FinancialClosure = new("NewPolicy") },
            _ => null!
        };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.ContentJson); Assert.Null(result.Source);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(1, f.Owner.StatusCalls);
    }

    [Fact]
    public async Task Status_only_change_is_in_the_canonical_source_digest_without_changing_record_identity()
    {
        var f = new Fixture(); var before = await f.Read();
        f.Owner.StatusAnswer = f.Owner.StatusAnswer with { Source = new("Partial") };
        var after = await f.Read();
        Assert.Equal(AiToolOutcomeV1.Succeeded, after.Outcome);
        Assert.NotEqual(before.Source!.SourceVersion, after.Source!.SourceVersion);
        Assert.Equal(before.Source.TargetId, after.Source.TargetId);
        Assert.Equal(AiSourceVersionV1.Of([after.ContentJson!]), after.Source.SourceVersion);
    }

    [Fact]
    public async Task Owner_ready_flag_is_copied_instead_of_recomputed_by_the_tool()
    {
        var f = new Fixture();
        f.Owner.Answer = f.Owner.Answer with { Draft = f.Owner.Answer.Draft with { ApprovalState = "Approved" } };
        f.Owner.StatusAnswer = f.Owner.StatusAnswer with { Lifecycle = new("Active"), InternalApproval = new("Approved"),
            Source = new("Completed"), Realization = f.Owner.StatusAnswer.Realization with { State = "Completed" },
            Invoicing = new("Completed", SalesDraftInvoicingGatesV1.Open, "Rev.0"), FinancialClosure = new("Completed"), ReadyToClose = true };
        var result = await f.Read();
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        Assert.True(JsonSerializer.Deserialize<SalesDraftSummaryAiContentV1>(result.ContentJson!, StatusJson)!.StatusEvidence.ReadyToClose);
    }

    [Fact]
    public async Task Revocation_after_detail_prevents_status_owner_IO()
    {
        var f = new Fixture(); f.Owner.AfterRead = () => f.Authority.Revoke(SalesPermissionManifestV1.DraftsRead);
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Read()).Outcome);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(0, f.Owner.StatusCalls);
    }

    [Theory]
    [InlineData("permission")] [InlineData("actor")] [InlineData("company")]
    public async Task Native_status_await_cannot_release_after_authority_or_context_loss(string fault)
    {
        var f = new Fixture(); f.Owner.AfterStatusRead = () =>
        {
            if (fault == "permission") f.Authority.Revoke(SalesPermissionManifestV1.DraftsRead);
            if (fault == "actor") f.User.Actor = Guid.NewGuid().ToString();
            if (fault == "company") f.Company.Set(TestCompanyIds.CompanyB);
        };
        var result = await f.Read(); Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome);
        Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task Each_normal_completing_permission_await_honors_cancellation(int boundary)
    {
        var f = new Fixture(); var authority = new StatusAuthority(); using var cancelled = new CancellationTokenSource();
        authority.After = count => { if (count == boundary) cancelled.Cancel(); };
        var tool = StatusTool(f, authority);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tool.ReadAsync(new(JsonSerializer.Serialize(new { draftId = f.Id })), f.Context, cancelled.Token));
        Assert.Equal(boundary, authority.Calls);
        Assert.Equal(boundary < 3 ? 0 : 1, f.Owner.StatusCalls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Token_ignoring_detail_and_status_owner_awaits_cannot_release_after_cancel(bool status)
    {
        var f = new Fixture(); using var cancelled = new CancellationTokenSource();
        if (status) f.Owner.AfterStatusRead = cancelled.Cancel; else f.Owner.AfterRead = cancelled.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Tool.ReadAsync(new(JsonSerializer.Serialize(new { draftId = f.Id })), f.Context, cancelled.Token));
        Assert.Equal(status ? 1 : 0, f.Owner.StatusCalls);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Final_permission_callback_context_drift_releases_no_detail_or_status(bool company)
    {
        var f = new Fixture(); var authority = new StatusAuthority();
        authority.After = count =>
        {
            if (count != 4) return;
            if (company) f.Company.Set(TestCompanyIds.CompanyB); else f.User.Actor = Guid.NewGuid().ToString();
        };
        var result = await StatusTool(f, authority).ReadAsync(new(JsonSerializer.Serialize(new { draftId = f.Id })), f.Context);
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
        Assert.Equal(4, authority.Calls);
    }

    [Fact]
    public async Task Detail_lines_are_detached_before_later_permission_and_status_callbacks()
    {
        var f = new Fixture(); var mutable = f.Owner.Answer.Lines.ToList();
        f.Owner.Answer = f.Owner.Answer with { Lines = mutable };
        var authority = new StatusAuthority(); authority.After = count => { if (count == 2) mutable.Clear(); };
        var result = await StatusTool(f, authority).ReadAsync(new(JsonSerializer.Serialize(new { draftId = f.Id })), f.Context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        Assert.Equal("1.2500", Assert.Single(JsonSerializer.Deserialize<SalesDraftSummaryAiContentV1>(result.ContentJson!, StatusJson)!.Lines).Quantity);
    }

    [Theory]
    [InlineData(403, AiToolOutcomeV1.Denied)] [InlineData(404, AiToolOutcomeV1.NotFound)]
    [InlineData(409, AiToolOutcomeV1.Conflict)] [InlineData(503, AiToolOutcomeV1.Unavailable)]
    public async Task Status_owner_refusals_are_not_guessed_into_a_successful_explanation(int status, AiToolOutcomeV1 expected)
    {
        var f = new Fixture(); f.Owner.StatusFailure = new SalesDraftServiceException(status, "controlled");
        var result = await f.Read(); Assert.Equal(expected, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    private static readonly JsonSerializerOptions StatusJson = new(JsonSerializerDefaults.Web);
    internal static SummaryOwnerProxy StatusEvidenceOwner(Guid id, Guid companyId)
    {
        var f = new Fixture();
        f.Owner.Answer = f.Owner.Answer with { Draft = f.Owner.Answer.Draft with { Id = id, CompanyId = companyId, ApprovalState = "Approved" } };
        f.Owner.StatusAnswer = f.Owner.StatusAnswer with { Lifecycle = new("Active"), InternalApproval = new("Approved"),
            CustomerAcceptance = new("Pending", null),
            Invoicing = new("NoSource", SalesDraftInvoicingGatesV1.AwaitingCustomerAcceptance, null) };
        return f.Owner;
    }
    private static SalesDraftSummaryAiToolV1 StatusTool(Fixture f, IErpAuthorityRevalidationService authority) =>
        new((ISalesDraftService)f.Owner, f.Company, f.User, authority, TimeProvider.System);
    private sealed class StatusAuthority : IErpAuthorityRevalidationService
    {
        public int Calls;
        public Action<int>? After;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(SalesPermissionManifestV1.DraftsRead, permission);
            Calls++; After?.Invoke(Calls);
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}

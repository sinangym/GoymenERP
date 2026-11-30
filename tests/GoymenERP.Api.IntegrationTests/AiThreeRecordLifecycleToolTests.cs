using System.Reflection;
using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Three exact native read interfaces. No lists, tables, commands or domain calculators are substituted for a read.
public sealed class AiThreeRecordLifecycleToolTests
{
    [Fact]
    public async Task Return_last_price_callback_cannot_release_an_earlier_revoked_return_read_grant()
    {
        var f = new Fixture("return");
        f.Authority.OnProbe = (permission, count) =>
        { if (permission == SalesPermissionManifestV1.OrdersPriceRead && count == 6) f.Authority.Revoke(SalesPermissionManifestV1.ReturnsRead); };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.Source); Assert.Null(result.ContentJson);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(6, f.Authority.Probes);
    }

    [Theory]
    [InlineData("request")] [InlineData("service")] [InlineData("return")]
    public async Task Exact_native_owner_releases_only_closed_scalar_metadata_and_stable_source_digest(string family)
    {
        var f = new Fixture(family);
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome); Assert.Equal(1, f.Owner.Calls); Assert.Equal(f.Id, f.Owner.ReadId);
        Assert.Equal((f.TargetKind, f.Id), (result.Source!.TargetKind, result.Source.TargetId));
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source.SourceVersion);
        Assert.Equal(AiDataClassV1.Internal, result.Source.DataClass);
        using var json = JsonDocument.Parse(result.ContentJson!);
        Assert.Equal("9007199254740993", json.RootElement.GetProperty("version").GetString());
        Assert.Equal(family == "return" ? new[] { "returnId", "state", "version" } : new[] { "kind", "recordId", "status", "version" },
            json.RootElement.EnumerateObject().Select(property => property.Name));
        foreach (var forbidden in new[] { "PRIVATE", "9912345", "amount", "quantity", "price", "reason", "createdBy", "serviceName", "customerDocumentNo" })
            Assert.DoesNotContain(forbidden, result.ContentJson!, StringComparison.OrdinalIgnoreCase);
        var again = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(result.Source.SourceVersion, again.Source!.SourceVersion);
    }

    [Theory]
    [InlineData("request", "id")] [InlineData("service", "id")] [InlineData("return", "id")]
    [InlineData("request", "version")] [InlineData("service", "version")] [InlineData("return", "version")]
    [InlineData("request", "status")] [InlineData("service", "status")] [InlineData("return", "status")]
    [InlineData("request", "company")] [InlineData("service", "company")] [InlineData("service", "kind")]
    public async Task Foreign_or_malformed_selected_facts_do_not_ground_an_answer(string family, string fault)
    {
        var f = new Fixture(family); f.Fault(fault);
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Theory]
    [InlineData("request", "before")] [InlineData("service", "before")] [InlineData("return", "before")]
    [InlineData("request", "read")] [InlineData("service", "read")] [InlineData("return", "read")]
    [InlineData("request", "release")] [InlineData("service", "release")] [InlineData("return", "release")]
    [InlineData("request", "actor")] [InlineData("service", "actor")] [InlineData("return", "actor")]
    [InlineData("request", "company")] [InlineData("service", "company")] [InlineData("return", "company")]
    public async Task Current_company_actor_and_native_authority_are_required_until_release(string family, string phase)
    {
        var f = new Fixture(family); var context = f.Context;
        if (phase == "before") f.Authority.Revoke(f.Permission);
        if (phase == "read") f.Owner.AfterRead = () => f.Authority.Revoke(f.Permission);
        if (phase == "release") f.Authority.OnProbe = (_, count) => { if (count == (family == "return" ? 5 : 3)) f.Authority.Revoke(f.Permission); };
        if (phase == "actor") f.Owner.AfterRead = () => f.User.Actor = "SENTETIK-other";
        if (phase == "company") f.Owner.AfterRead = () => f.Company.Set(Guid.NewGuid());
        var result = await f.Tool.ReadAsync(new(f.Arguments), context);
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
        Assert.Equal(phase == "before" ? 0 : 1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("request")] [InlineData("service")]
    public async Task Purchasing_metadata_does_not_require_or_release_price_disclosure(string family)
    {
        var f = new Fixture(family); f.Authority.Revoke(PurchasingPermissionManifestV1.OrdersPriceRead);
        Assert.Equal(AiToolOutcomeV1.Succeeded, (await f.Tool.ReadAsync(new(f.Arguments), f.Context)).Outcome);
        Assert.Equal(new[] { PurchasingPermissionManifestV1.OrdersRead }, f.Tool.Descriptor.RequiredPermissions);
    }
    [Fact]
    public async Task Sales_return_native_price_read_requirement_is_preserved_even_for_the_reduced_projection()
    {
        var f = new Fixture("return"); f.Authority.Revoke(SalesPermissionManifestV1.OrdersPriceRead);
        Assert.Equal(AiToolOutcomeV1.Denied, (await f.Tool.ReadAsync(new(f.Arguments), f.Context)).Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Theory]
    [InlineData("request")] [InlineData("service")] [InlineData("return")]
    public async Task Strict_exact_identity_and_catalogue_gates_do_not_create_a_list_fallback(string family)
    {
        var f = new Fixture(family);
        foreach (var value in new[] { "{}", f.Arguments.Insert(1,"\"companyId\":\"" + f.Context.CompanyId + "\","),
            f.Arguments.Insert(1,"\"" + f.IdField + "\":\"" + f.Id + "\",") })
            Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Tool.ReadAsync(new(value),f.Context)).Outcome);
        Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(new AiToolCatalog([f.Tool],Options.Create(new AiRuntimeOptions { AllowedTools = [] })).Descriptors);
        f.Owner.AfterRead = () => throw new InvalidOperationException("SENTETIK dependency failure");
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await f.Tool.ReadAsync(new(f.Arguments),f.Context)).Outcome);
    }

    internal sealed class Fixture
    {
        internal readonly string Family;
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly AiSalesLineMarginExplanationToolTests.MarginCompany Company = new();
        internal readonly AiSalesLineMarginExplanationToolTests.MarginUser User;
        internal readonly AiPurchasingInvoiceStatusToolTests.Authority Authority = new();
        internal readonly RecordOwner Owner;
        internal readonly IAiOwnerReadToolV1 Tool;
        internal PurchaseRequestDetailView Request;
        internal PurchaseServiceOrderViewV1 Service;
        internal SalesCustomerReturnView Return;
        internal string Permission => Family == "return" ? SalesPermissionManifestV1.ReturnsRead : PurchasingPermissionManifestV1.OrdersRead;
        internal string IdField => Family == "request" ? PurchasingNeedAndServiceSummaryAiToolV1.RequestIdField
            : Family == "service" ? PurchasingNeedAndServiceSummaryAiToolV1.ServiceIdField : SalesCustomerReturnSummaryAiToolV1.ReturnIdField;
        internal string TargetKind => Family == "request" ? PurchasingNeedAndServiceSummaryAiToolV1.RequestTargetKind
            : Family == "service" ? PurchasingNeedAndServiceSummaryAiToolV1.ServiceTargetKind : SalesCustomerReturnSummaryAiToolV1.TargetKind;
        internal Fixture(string family, Guid? companyId = null)
        {
            Family = family; Company.Set(companyId ?? TestCompanyIds.CompanyA); User = new(Company.CompanyId); Authority.ActorSource = () => User.Actor;
            var at = DateTimeOffset.UnixEpoch; var shipment = Guid.NewGuid();
            Request = new(new(Id,Company.CompanyId,"Submitted","9007199254740993",new(2026,11,29),at,at,1),
                [new(Guid.NewGuid(),1,Guid.NewGuid(),"SENTETIK-PRIVATE-PRODUCT",Guid.NewGuid(),"9912345")]);
            Service = new(Company.CompanyId,Id,"SENTETIK-PRIVATE-NUMBER","9007199254740993","ServicePurchase","Approved",Guid.NewGuid(),Guid.NewGuid(),
                new(2026,11,29),Guid.NewGuid(),"TRY",true,"Visible",
                [new(Guid.NewGuid(),Guid.NewGuid(),"1","SENTETIK-PRIVATE-SERVICE",Guid.NewGuid(),"SENTETIK-PRIVATE-UNIT","2","0","9912345","19824690")],[],[],[]);
            var amounts = new SalesCustomerReturnAmountsView("9912345","0","0","9912345","9912345","0");
            Return = new(Id,"PendingApproval","9007199254740993",Guid.NewGuid(),"SENTETIK-PRIVATE-ORIGINAL",shipment,"SENTETIK-PRIVATE-CUSTOMER",new(2026,11,29),
                Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),2,null,null,null,amounts,null,false,"SENTETIK-PRIVATE-MAKER",at,
                "SENTETIK-PRIVATE-SUBMITTER",at,null,null,null,null,null,null,null,null,null,null,at,[new(1,Guid.NewGuid(),1,shipment,Guid.NewGuid(),Guid.NewGuid(),"1","9912345","0",null,true,false,amounts,null)]);
            if (family == "request")
            {
                var native = DispatchProxy.Create<IPurchasingService,RecordOwner>(); Owner = (RecordOwner)native;
                Tool = new PurchasingNeedAndServiceSummaryAiToolV1(false,native,null,Company,User,Authority,TimeProvider.System);
            }
            else if (family == "service")
            {
                var native = DispatchProxy.Create<IPurchaseServiceOrderServiceV1,RecordOwner>(); Owner = (RecordOwner)native;
                Tool = new PurchasingNeedAndServiceSummaryAiToolV1(true,null,native,Company,User,Authority,TimeProvider.System);
            }
            else
            {
                var native = DispatchProxy.Create<ISalesCustomerReturnService,RecordOwner>(); Owner = (RecordOwner)native;
                Tool = new SalesCustomerReturnSummaryAiToolV1(native,Company,User,Authority,TimeProvider.System);
            }
            Owner.ExpectedMethod = family == "request" ? nameof(IPurchasingService.GetRequestDetailAsync) : family == "service"
                ? nameof(IPurchaseServiceOrderServiceV1.ReadAsync) : nameof(ISalesCustomerReturnService.GetCustomerReturnAsync);
            Owner.Result = () => family == "request" ? Task.FromResult(Request) : family == "service" ? Task.FromResult(Service) : Task.FromResult(Return);
        }
        internal string Arguments => JsonSerializer.Serialize(new Dictionary<string,Guid> { [IdField] = Id });
        internal AiServerContextV1 Context => new(Company.CompanyId,User.Actor,"SENTETIK-session","scope-1","authority-1","SENTETIK-correlation",null,null,null);
        internal void Fault(string fault)
        {
            if (Family == "request") Request = Request with { Request = Request.Request with {
                Id = fault == "id" ? Guid.NewGuid() : Id, CompanyId = fault == "company" ? Guid.NewGuid() : Company.CompanyId,
                Version = fault == "version" ? "0" : Request.Request.Version, Status = fault == "status" ? "Unproven" : Request.Request.Status } };
            else if (Family == "service") Service = Service with { OrderId = fault == "id" ? Guid.NewGuid() : Id,
                CompanyId = fault == "company" ? Guid.NewGuid() : Company.CompanyId, Version = fault == "version" ? "0" : Service.Version,
                Status = fault == "status" ? "Unproven" : Service.Status, Kind = fault == "kind" ? "Unproven" : Service.Kind };
            else Return = Return with { Id = fault == "id" ? Guid.NewGuid() : Id, Version = fault == "version" ? "0" : Return.Version,
                State = fault == "status" ? "Unproven" : Return.State };
        }
    }
    public class RecordOwner : DispatchProxy
    {
        internal string ExpectedMethod = null!;
        internal Func<object> Result = null!;
        internal Action? AfterRead; internal int Calls; internal Guid ReadId;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != ExpectedMethod) throw new NotSupportedException("Only the exact native owner read is allowed.");
            ((CancellationToken)args![^1]!).ThrowIfCancellationRequested(); Calls++; ReadId = (Guid)args[0]!;
            AfterRead?.Invoke(); return Result();
        }
    }
}

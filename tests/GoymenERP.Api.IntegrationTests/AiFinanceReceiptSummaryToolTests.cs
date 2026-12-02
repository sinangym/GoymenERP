using System.Reflection;
using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiFinanceReceiptSummaryToolTests
{
    [Theory]
    [InlineData(SourceStage.Draft, AmountDisclosure.Redacted)]
    [InlineData(SourceStage.Recorded, AmountDisclosure.Unavailable)]
    [InlineData(SourceStage.Recorded, AmountDisclosure.Visible)]
    [InlineData(SourceStage.Reversed, AmountDisclosure.Redacted)]
    public async Task Native_source_stage_is_exact_metadata_independent_of_amount_disclosure(SourceStage stage, AmountDisclosure disclosure)
    {
        var f = new Fixture();
        var amount = new AmountView(disclosure, disclosure == AmountDisclosure.Visible ? new("991234567.89", Guid.NewGuid()) : null);
        f.Owner.Detail = f.Owner.Detail with { Source = f.Owner.Detail.Source with { Stage = stage, Amount = amount } };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        Assert.Equal(AiDataClassV1.Internal, result.Source!.DataClass);
        Assert.Equal((FinanceReceiptSummaryAiToolV1.TargetKind, f.Id), (result.Source.TargetKind, result.Source.TargetId));
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source.SourceVersion);
        using var json = JsonDocument.Parse(result.ContentJson!);
        Assert.Equal(new[] { "reversalSourceId", "reversesSourceId", "sourceId", "stage", "version" }, json.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(stage.ToString(), json.RootElement.GetProperty("stage").GetString());
        Assert.Equal("9007199254740993", json.RootElement.GetProperty("version").GetString());
        foreach (var privateField in new[] { "PRIVATE", "991234567", "amount", "description", "bankReference", "profile", "sourceNumber", "partyId", "treasuryAccountId" })
            Assert.DoesNotContain(privateField, result.ContentJson!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { FinancePermissionNames.DraftRead }, f.Tool.Descriptor.RequiredPermissions);
        Assert.Equal(new FinanceContext(f.Context.CompanyId, f.Context.ActorId, f.Context.CorrelationId, f.Context.CausationId), f.Owner.ReadContext);
        Assert.Equal(f.Id, f.Owner.ReadId); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("company")] [InlineData("id")] [InlineData("version")] [InlineData("stage")]
    [InlineData("empty-reversal")] [InlineData("self-reversal")]
    public async Task Foreign_or_malformed_selected_metadata_never_creates_a_record_source(string fault)
    {
        var f = new Fixture();
        f.Owner.Detail = fault switch
        {
            "company" => f.Owner.Detail with { Source = f.Owner.Detail.Source with { CompanyId = Guid.NewGuid() } },
            "id" => f.Owner.Detail with { Source = f.Owner.Detail.Source with { Id = Guid.NewGuid() } },
            "version" => f.Owner.Detail with { Source = f.Owner.Detail.Source with { Version = "09007199254740993" } },
            "stage" => f.Owner.Detail with { Source = f.Owner.Detail.Source with { Stage = (SourceStage)99 } },
            "empty-reversal" => f.Owner.Detail with { ReversalSourceId = Guid.Empty },
            _ => f.Owner.Detail with { ReversesSourceId = f.Id },
        };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.Source); Assert.Null(result.ContentJson);
    }

    [Theory]
    [InlineData("before")] [InlineData("read")] [InlineData("release")] [InlineData("actor")] [InlineData("company")]
    public async Task Current_native_metadata_authority_is_required_through_result_release(string phase)
    {
        var f = new Fixture(); var context = f.Context;
        if (phase == "before") f.Authority.Revoke(FinancePermissionNames.DraftRead);
        if (phase == "read") f.Owner.AfterRead = () => f.Authority.Revoke(FinancePermissionNames.DraftRead);
        if (phase == "release") f.Authority.OnProbe = (_, count) => { if (count == 3) f.Authority.Revoke(FinancePermissionNames.DraftRead); };
        if (phase == "actor") f.Owner.AfterRead = () => f.User.Actor = "SENTETIK-other";
        if (phase == "company") f.Owner.AfterRead = () => f.Company.Set(Guid.NewGuid());
        var result = await f.Tool.ReadAsync(new(f.Arguments), context);
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.Source); Assert.Null(result.ContentJson);
        Assert.Equal(phase == "before" ? 0 : 1, f.Owner.Calls);
    }

    [Theory]
    [InlineData(ReadOutcome.Denied, AiToolOutcomeV1.Denied)]
    [InlineData(ReadOutcome.NotFound, AiToolOutcomeV1.NotFound)]
    [InlineData(ReadOutcome.Unavailable, AiToolOutcomeV1.Unavailable)]
    public async Task Native_refusal_cannot_fall_back_to_a_company_source_list(ReadOutcome outcome, AiToolOutcomeV1 expected)
    {
        var f = new Fixture(); f.Owner.Outcome = outcome;
        Assert.Equal(expected, (await f.Tool.ReadAsync(new(f.Arguments), f.Context)).Outcome); Assert.Equal(1, f.Owner.Calls);
    }

    [Fact]
    public async Task Only_the_exact_source_id_argument_is_admitted_and_registration_never_enables_the_tool()
    {
        var f = new Fixture();
        foreach (var args in new[] { "{}", f.Arguments.Insert(1,"\"companyId\":\"" + f.Context.CompanyId + "\","),
            f.Arguments.Insert(1,"\"sourceId\":\"" + f.Id + "\",") })
            Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Tool.ReadAsync(new(args), f.Context)).Outcome);
        Assert.Equal(0, f.Owner.Calls);
        Assert.Empty(new AiToolCatalog([f.Tool], Options.Create(new AiRuntimeOptions { AllowedTools = [] })).Descriptors);
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await new FinanceReceiptSummaryAiToolV1(null, f.Company, f.User, f.Authority, TimeProvider.System)
            .ReadAsync(new(f.Arguments), f.Context)).Outcome);
    }

    internal sealed class Fixture
    {
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly AiSalesLineMarginExplanationToolTests.MarginCompany Company = new();
        internal readonly AiSalesLineMarginExplanationToolTests.MarginUser User;
        internal readonly AiPurchasingInvoiceStatusToolTests.Authority Authority = new();
        internal readonly IManualReceiptService Service;
        internal readonly ReceiptOwner Owner;
        internal readonly FinanceReceiptSummaryAiToolV1 Tool;
        internal Fixture(Guid? companyId = null)
        {
            Company.Set(companyId ?? TestCompanyIds.CompanyA); User = new(Company.CompanyId);
            Authority.ActorSource = () => User.Actor;
            Service = DispatchProxy.Create<IManualReceiptService, ReceiptOwner>(); Owner = (ReceiptOwner)Service;
            Owner.Detail = new(new(Id, Company.CompanyId, "SENTETIK-PRIVATE-NUMBER", "9007199254740993", SourceStage.Recorded,
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new(2026,11,29), null, new(AmountDisclosure.Redacted, null)),
                new("SENTETIK-PRIVATE-PROFILE", "1"), "SENTETIK-PRIVATE-BANKREF", "SENTETIK-PRIVATE-DESCRIPTION", DateTimeOffset.UnixEpoch,
                null, null, new(AllocationKnowledge.Unavailable, new(AmountDisclosure.Unavailable, null)));
            Tool = new(Service, Company, User, Authority, TimeProvider.System);
        }
        internal string Arguments => JsonSerializer.Serialize(new { sourceId = Id });
        internal AiServerContextV1 Context => new(Company.CompanyId, User.Actor, "SENTETIK-session", "scope-1", "authority-1", "SENTETIK-correlation", null, null, null);
    }
    public class ReceiptOwner : DispatchProxy
    {
        internal SourceDetail Detail = null!;
        internal ReadOutcome Outcome = ReadOutcome.Found;
        internal int Calls; internal Guid ReadId; internal FinanceContext? ReadContext; internal Action? AfterRead;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IManualReceiptService.DetailAuthorizedAsync)) throw new NotSupportedException("Only the native exact detail read is allowed.");
            ((CancellationToken)args![2]!).ThrowIfCancellationRequested(); Calls++;
            ReadContext = (FinanceContext)args[0]!; ReadId = ((SourceDetailRequest)args[1]!).SourceId;
            AfterRead?.Invoke(); return Task.FromResult(new ReadResult<SourceDetail>(Outcome, Outcome == ReadOutcome.Found ? Detail : null));
        }
    }
}

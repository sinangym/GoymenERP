using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Manufacturing.UnitTests;

/// <summary>
/// MFG-API command surface without a database or HTTP: request grammar, the Settings mass check,
/// the fresh authority fence and the envelope it builds, and the mapping of every refusal to one
/// status. What SQL and the host do is proven by the relational HTTP acceptance tests.
/// </summary>
public sealed partial class ManufacturingCommandServiceTests
{
    private const string Permission = "manufacturing.facts.record";
    // ProductStockCandidateFixture creates draft v1 and activates it; c161e0e7 publishes that exact accepted v2.
    private const string AcceptedProductFixtureVersion = "2";
    private const string ClosePermission = "manufacturing.orders.close";
    private const string CloseExceptionPermission = "manufacturing.orders.close-exception.approve";
    private const string LabelVersion = "7";
    private static readonly Guid Company = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherCompany = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid Actor = Guid.Parse("a1000000-0000-0000-0000-00000000000a");
    private static readonly Guid OtherActor = Guid.Parse("a2000000-0000-0000-0000-00000000000a");
    private static readonly Guid WorkCenter = Guid.Parse("c1000000-0000-0000-0000-00000000000c");
    private static readonly Guid Roll = Guid.Parse("b1000000-0000-0000-0000-00000000000b");
    private static readonly Guid Product = Guid.Parse("d1000000-0000-0000-0000-00000000000d");
    private static readonly Guid Location = Guid.Parse("e1000000-0000-0000-0000-00000000000e");
    private static readonly Guid Party = Guid.Parse("f1000000-0000-0000-0000-00000000000f");
    private static readonly Guid PartyAccount = Guid.Parse("f2000000-0000-0000-0000-00000000000f");
    private static readonly DateTimeOffset At = new(2026, 9, 18, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Inventory_issue_forwards_separate_fact_and_movement_identities_and_returns_the_fresh_order()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var issueId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        var result = await fixture.Service.IssueInventoryInputAsync(order.Id,
            new IssueInventoryInputRequestV1(issueId, order.Version, Roll, movementId, "10.125", At),
            "issue-inventory-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, 2, false),
            (result.Status, result.Resource?.Version, result.IsReplay));
        var command = Assert.Single(fixture.InputIssues.Commands);
        Assert.Equal((order.Id, issueId, Roll, movementId, 10.125m),
            (command.OrderId, command.IssueId, command.ParentLabelId, command.MovementId, command.Quantity.Value));
        Assert.Single(order.Issues);
        Assert.Single(fixture.Store.Commands);
    }

    [Fact]
    public async Task Inventory_return_forwards_the_fresh_parent_label_version_as_an_integer()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(20m), At);
        var returnId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        var result = await fixture.Service.ReturnInventoryInputAsync(order.Id,
            new ReturnInventoryInputRequestV1(returnId, order.Version, Roll, "8", movementId, "2", At.AddMinutes(1)),
            "return-inventory-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, 3), (result.Status, result.Resource?.Version));
        var command = Assert.Single(fixture.ReturnOutputs.Returns);
        Assert.Equal((returnId, 8L, movementId, 2m),
            (command.ReturnId, command.ExpectedParentLabelVersion, command.MovementId, command.Quantity.Value));
        Assert.Single(order.Returns);
    }

    [Fact]
    public async Task Inventory_output_forwards_every_explicit_identity_version_position_and_owner_fact()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(20m), At);
        var outputId = Guid.NewGuid();
        var lotId = Guid.NewGuid();
        var labelId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        var result = await fixture.Service.DeclareInventoryOutputAsync(order.Id,
            new DeclareInventoryOutputRequestV1(outputId, order.Version, Roll, "8", "GoodProduct",
                Product, "12", lotId, labelId, "LBL-OUT-1", "H-1", "C-1", ["quality-certificate"],
                "Company", Company, "Company", Company, Location, "Free", movementId, "20", At.AddMinutes(1),
                OutputLine: new("ClassLine", null, null)),
            "output-inventory-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, 3), (result.Status, result.Resource?.Version));
        var command = Assert.Single(fixture.ReturnOutputs.Outputs);
        Assert.Equal((outputId, 8L, OutputClass.GoodProduct, Product, "12", lotId, labelId, movementId),
            (command.OutputId, command.ExpectedParentLabelVersion, command.OutputClass, command.ProductId,
                command.ExpectedProductVersion, command.LotId, command.LabelId, command.MovementId));
        Assert.Equal(("Company", Company, "Company", Company, Location, "Free"),
            (command.OwnerKind, command.OwnerId, command.CustodianKind, command.CustodianId,
                command.LocationId, command.InitialBlock));
        Assert.Equal(PlanOutputLineReference.ClassLine, command.OutputLine);
        Assert.Equal(PlanOutputLineReference.ClassLine, Assert.Single(order.Outputs).OutputLine);
    }

    [Fact]
    public async Task Process_loss_is_a_server_fixed_non_stock_fact_and_never_calls_the_inventory_output_port()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(20m), At);

        var result = await fixture.Service.RecordProcessLossAsync(order.Id,
            new RecordFactRequestV1(Guid.NewGuid(), order.Version, Roll, "2.5", At.AddMinutes(1)),
            "process-loss-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, 3), (result.Status, result.Resource?.Version));
        var loss = Assert.Single(order.Outputs);
        Assert.Equal((OutputClass.ProcessLoss, 2.5m), (loss.Class, loss.Mass.Value));
        Assert.Empty(fixture.ReturnOutputs.Outputs);
        Assert.Equal(ManufacturingCommandNames.DeclareProcessLoss, Assert.Single(fixture.Store.Commands).Value.CommandName);
    }

    [Fact]
    public async Task Process_loss_is_refused_on_the_inventory_output_path_before_any_owner_call()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        var result = await fixture.Service.DeclareInventoryOutputAsync(order.Id,
            new DeclareInventoryOutputRequestV1(Guid.NewGuid(), order.Version, Roll, "8", "ProcessLoss",
                Product, "12", Guid.NewGuid(), Guid.NewGuid(), "LOSS-AS-STOCK", null, null, [],
                "Company", Company, "Company", Company, Location, "Free", Guid.NewGuid(), "2.5", At),
            "wrong-process-loss-path", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, "outputClass"), (result.Status, result.Field));
        Assert.Empty(fixture.ReturnOutputs.Outputs);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task Owner_port_version_refusal_keeps_its_code_and_versions_as_the_terminal_replay_answer()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        Assert.Equal("inventory_manufacturing_parent_label_version_conflict",
            InventoryManufacturingRealizationCodesV1.LabelVersionConflict);
        fixture.ReturnOutputs.Exception = new ManufacturingInventoryRealizationPortException(
            ManufacturingApiStatus.Conflict, InventoryManufacturingRealizationCodesV1.LabelVersionConflict,
            "expectedParentLabelVersion", 8, 9);

        var request = new ReturnInventoryInputRequestV1(
            Guid.NewGuid(), order.Version, Roll, "8", Guid.NewGuid(), "2", At);
        var result = await fixture.Service.ReturnInventoryInputAsync(order.Id, request,
            "return-inventory-conflict", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, InventoryManufacturingRealizationCodesV1.LabelVersionConflict,
                "expectedParentLabelVersion", 8L, 9L),
            (result.Status, result.Code, result.Field, result.ExpectedVersion, result.CurrentVersion));
        Assert.Single(fixture.Store.Commands);

        var replay = await fixture.Service.ReturnInventoryInputAsync(order.Id, request,
            "return-inventory-conflict", Permission, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict,
                InventoryManufacturingRealizationCodesV1.LabelVersionConflict, true),
            (replay.Status, replay.Code, replay.IsReplay));
    }

    [Theory]
    [InlineData("1e3")]
    [InlineData("-1")]
    [InlineData("1,5")]
    [InlineData(" 10")]
    [InlineData("10.")]
    [InlineData("+10")]
    [InlineData("0010")]
    [InlineData("")]
    public async Task A_kilogram_outside_plain_decimal_text_is_invalid_and_nothing_is_asked_or_stored(string text)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        var result = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, text), "key-1", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, "kg"),
            (result.Status, result.Code, result.Field));
        Assert.Equal(0, fixture.Settings.Asked);
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData("settings_access_denied", ManufacturingApiStatus.Denied)]
    [InlineData("settings_provider_unavailable", ManufacturingApiStatus.Unavailable)]
    [InlineData("settings_profile_invalid", ManufacturingApiStatus.Unavailable)]
    [InlineData(SettingsPrerequisiteCodesV1.UnitProfileNotFound, ManufacturingApiStatus.Unprocessable)]
    public async Task A_settings_refusal_keeps_its_meaning_and_nothing_is_stored(string code, ManufacturingApiStatus expected)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.Settings.Refusal = code;

        var result = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10"), "key-1", Permission,
            CancellationToken.None);

        Assert.Equal(expected, result.Status);
        Assert.Equal(code, result.Code);
        Assert.Empty(fixture.Store.Writes);
        // The original grant and the empty-command-read fence always run. A 422 refusal also rechecks before
        // releasing its no-winner answer; denied/unavailable refusals stop immediately.
        Assert.Equal(code == SettingsPrerequisiteCodesV1.UnitProfileNotFound ? 3 : 2, fixture.Authority.Asked);
        // A Settings refusal is not this key's answer: nothing is recorded, so a retry is re-evaluated.
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task More_decimals_than_the_profile_allows_is_refused_never_rounded()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        var result = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10.0001"), "key-1", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingMassCodes.ScaleExceeded),
            (result.Status, result.Code));
        Assert.Empty(fixture.Store.Writes);
    }

    // FİNANS #350 P2-1 sweep: decimal.TryParse rounds past a decimal's digits, so these texts would become whole
    // numbers (10¹⁴) and pass Ö2. The text is measured first: more significant digits than a decimal holds
    // exactly is invalid text, never rounded, and Settings is not asked.
    [Theory]
    [InlineData("100000000000000.000000000000001")]
    [InlineData("99999999999999.999999999999999999")]
    public async Task A_kilogram_text_a_decimal_cannot_hold_exactly_is_invalid_never_rounded(string text)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        var result = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, text), "key-1", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, "kg"),
            (result.Status, result.Code, result.Field));
        Assert.Equal(0, fixture.Settings.Asked);
        Assert.Empty(fixture.Store.Writes);
    }

    // Within the bound the text converts exactly and keeps its scale: twenty decimals, or trailing zeros past the
    // bound, still reach the Settings check unchanged.
    [Fact]
    public async Task A_kilogram_text_within_a_decimals_exact_digits_keeps_its_scale_for_settings()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        // Twenty decimals: exact, so Settings sees all of them and refuses the scale (never rounded to 0.123).
        var twenty = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "0.12345678901234567891"), "key-1",
            Permission, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingMassCodes.ScaleExceeded), (twenty.Status, twenty.Code));

        // Thirty-five characters, but twenty of them trailing zeros: fifteen significant digits, so it is valid text.
        var zeros = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "123456789012345.00000000000000000000"),
            "key-2", Permission, CancellationToken.None);
        Assert.NotEqual(ManufacturingApiStatus.Invalid, zeros.Status);

        Assert.Equal(2, fixture.Settings.Asked);
    }

    // Ö2 on the text, as Settings' ExactPositiveDecimalV1 counts it (FİNANS #353 INFO-1, coordinator ruling): every
    // written decimal counts, trailing zeros included. With the kilogram profile's scale 3, "10.500" is three
    // decimals and is recorded; "10.5000" claims a fourth and is refused, after Settings answered, never trimmed.
    [Fact]
    public async Task Trailing_zeros_in_the_text_count_as_decimals_as_the_settings_text_contract_counts_them()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        var padded = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10.5000"), "key-1", Permission,
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingMassCodes.ScaleExceeded, "kg"),
            (padded.Status, padded.Code, padded.Field));
        Assert.Equal(1, fixture.Settings.Asked);
        Assert.Empty(fixture.Store.Writes);

        var three = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10.500"), "key-2", Permission,
            CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.Ok, three.Status);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("site-scoped")]
    [InlineData("company-lost-access")]
    public async Task Only_a_fresh_company_wide_grant_writes(string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        switch (fault)
        {
            case "revoked":
                fixture.Authority.Scope = PermissionScope.Denied;
                break;
            case "site-scoped":
                fixture.Authority.Scope = Scope(companyWide: false);
                break;
            default:
                fixture.User.Companies.Clear();
                break;
        }

        var result = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10"), "key-1", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied), (result.Status, result.Code));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task The_envelope_is_the_servers_and_the_authority_is_measured_after_the_settings_read()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.Authority.Scope = Scope(companyWide: true, "PRODUCTION_OPERATOR", "AUDITOR");

        var result = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10.500"), " key-1 ".Trim(),
            Permission, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal(new[] { "authority", "authority", "settings", "authority" }, fixture.Calls);
        var metadata = Assert.Single(fixture.Store.Writes);
        Assert.Equal((Actor.ToString("D"), Permission, "corr-1", "key-1", "Web"),
            (metadata.ActorId, metadata.PermissionCode, metadata.CorrelationId, metadata.IdempotencyKey, metadata.SourceChannel));
        Assert.Equal(new[] { "AUDITOR", "PRODUCTION_OPERATOR" }, metadata.RoleCodes);
        Assert.Equal((Permission, Company), fixture.Authority.LastAsked);

        // The view: lossless text, no trailing zeros, and the roll's balance from the facts.
        var roll = Assert.Single(result.Resource!.Rolls);
        Assert.Equal(("10.5", "10.5", "0", "10.5"), (roll.IssuedKg, roll.NetIssuedKg, roll.WorkInProgressKg, roll.UnexplainedKg));
        Assert.False(roll.IsFullyAccounted);
        Assert.Equal("NotCalculated", result.Resource.CostStatus);
    }

    [Fact]
    public async Task A_fact_time_must_be_utc()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var local = new RecordFactRequestV1(Guid.NewGuid(), order.Version, Roll, "10", new DateTimeOffset(2026, 9, 18, 13, 0, 0,
            TimeSpan.FromHours(3)));

        var result = await fixture.Service.IssueInputAsync(order.Id, local, "key-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, "occurredAtUtc"), (result.Status, result.Field));
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData("scrap")]
    [InlineData("4")]
    [InlineData("GoodProduct ")]
    [InlineData(null)]
    public async Task An_output_class_is_only_one_of_the_five_names(string? outputClass)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        var result = await fixture.Service.DeclareOutputAsync(order.Id,
            new DeclareOutputRequestV1(Guid.NewGuid(), order.Version, Roll, outputClass, "1", At), "key-1", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, "outputClass"), (result.Status, result.Field));
    }

    [Fact]
    public async Task Refusals_map_to_one_status_each()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        // A stale version: 409 with both versions.
        var stale = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version + 5, "10"), "k1", Permission,
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.VersionConflict, order.Version + 5, order.Version),
            (stale.Status, stale.Code, stale.ExpectedVersion, stale.CurrentVersion));

        // A domain rule: 422 with its code (a roll the order does not have).
        var foreignRoll = new RecordFactRequestV1(Guid.NewGuid(), order.Version, Guid.NewGuid(), "10", At);
        var rule = await fixture.Service.IssueInputAsync(order.Id, foreignRoll, "k2", Permission, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.RollNotInOrder), (rule.Status, rule.Code));

        // A store refusal: another company's or an unknown order is 404, never a hint.
        var unknown = await fixture.Service.IssueInputAsync(Guid.NewGuid(), Fact(1, "10"), "k3", Permission,
            CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.NotFound, unknown.Status);

        fixture.Store.Fail = ManufacturingStoreCodes.FactIdConflict;
        var conflict = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10"), "k4", Permission,
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingStoreCodes.FactIdConflict), (conflict.Status, conflict.Code));

        fixture.Store.Fail = ManufacturingStoreCodes.ValueDoesNotFit;
        var tooLarge = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10"), "k5", Permission,
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingStoreCodes.ValueDoesNotFit),
            (tooLarge.Status, tooLarge.Code));
    }

    [Fact]
    public async Task A_plan_is_saved_for_the_context_company_at_the_servers_date_with_its_declared_target()
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "1000.250", LabelVersion)], new TargetRequestV1("GoodOutputMass", "950"));

        var result = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Created, result.Status);
        Assert.Equal((Company, WorkCenter, "Slitting", "Draft", 1L), (result.Resource!.CompanyId, result.Resource.WorkCenterId,
            result.Resource.Process, result.Resource.Status, result.Resource.Version));
        Assert.Equal("1000.25", Assert.Single(result.Resource.Inputs).PlannedKg);
        Assert.Equal(("GoodOutputMass", "950"), (result.Resource.Target!.Basis, result.Resource.Target.Kg));
        Assert.Equal(long.Parse(LabelVersion),
            Assert.Single(fixture.Store.Plans[result.Resource.PlanId].Inputs).ExpectedLabelVersion);
        Assert.Equal(new[] { DateOnly.FromDateTime(At.UtcDateTime), DateOnly.FromDateTime(At.UtcDateTime) }, fixture.Settings.Days);
        Assert.Equal(new InventoryParentRollSelectionV1(Roll, LabelVersion), Assert.Single(fixture.ParentRolls.Selections));
        Assert.Equal(["authority", "authority", "work-center", "authority", "settings", "parent-roll", "authority",
            "product", "authority", "authority"], fixture.Calls);
    }

    [Fact]
    public async Task A_customer_input_captures_the_exact_authorized_context_and_uses_its_inventory_position()
    {
        var fixture = new Fixture();
        var commercial = new PlanCommercialContextRequestV1(Party, PartyAccount, " party-v1 ", "account-v1/α");
        fixture.PartyAccounts.Account = new CounterpartyManufacturingPartyAccountV1(
            Party, PartyAccount, Company, true, true, true, true, " party-v1 ", "account-v1/α");
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "1000.250", LabelVersion, commercial)], null);

        var result = await fixture.Service.SavePlanAsync(
            request, "commercial-key", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Created, result.Status);
        var captured = Assert.Single(fixture.Store.Plans[result.Resource!.PlanId].Inputs).CommercialContext!;
        Assert.Equal((Party, PartyAccount, " party-v1 ", "account-v1/α"),
            (captured.PartyId, captured.CompanyPartyAccountId, captured.PartyVersion, captured.AccountVersion));
        Assert.Equal(new CapturedPlanCommercialContextViewV1(
            Party, PartyAccount, " party-v1 ", "account-v1/α"),
            Assert.Single(result.Resource.Inputs).CommercialContext);
        Assert.Empty(fixture.ParentRolls.Selections);
        var selection = Assert.Single(fixture.ParentRolls.ContextualSelections);
        Assert.Equal((Roll, LabelVersion, StockPartyKind.Counterparty, Party, StockPartyKind.Company, Company),
            (selection.LabelId, selection.ExpectedLabelVersion, selection.PositionContext.OwnerKind,
                selection.PositionContext.OwnerId, selection.PositionContext.CustodianKind,
                selection.PositionContext.CustodianId));
        Assert.Equal(["authority", "authority", "work-center", "authority", "settings", "party-account", "authority",
                "parent-roll-context", "authority", "product", "authority", "authority"],
            fixture.Calls);
    }

    [Fact]
    public async Task A_commercial_contexts_four_values_are_required_before_any_owner_read()
    {
        var valid = new PlanCommercialContextRequestV1(Party, PartyAccount, "party-v1", "account-v1");
        var cases = new (PlanCommercialContextRequestV1 Context, string Field)[]
        {
            (valid with { PartyId = Guid.Empty }, "inputs[0].commercialContext.partyId"),
            (valid with { CompanyPartyAccountId = Guid.Empty }, "inputs[0].commercialContext.companyPartyAccountId"),
            (valid with { PartyVersion = "" }, "inputs[0].commercialContext.partyVersion"),
            (valid with { PartyVersion = null }, "inputs[0].commercialContext.partyVersion"),
            (valid with { AccountVersion = "" }, "inputs[0].commercialContext.accountVersion"),
            (valid with { AccountVersion = null }, "inputs[0].commercialContext.accountVersion"),
        };

        foreach (var (commercial, field) in cases)
        {
            var fixture = new Fixture();
            var result = await fixture.Service.SavePlanAsync(
                new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
                    [new PlannedInputRequestV1(Roll, "1000", LabelVersion, commercial)], null),
                "invalid-commercial", "manufacturing.plans.write", CancellationToken.None);

            Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, field),
                (result.Status, result.Code, result.Field));
            Assert.Empty(fixture.Calls);
            Assert.Empty(fixture.Store.Writes);
        }
    }

    [Theory]
    [InlineData("denied", ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, null)]
    [InlineData("missing", ManufacturingApiStatus.NotFound, null, null)]
    [InlineData("unavailable", ManufacturingApiStatus.Unavailable, "counterparty_provider_unavailable", null)]
    [InlineData("inactive", ManufacturingApiStatus.Unprocessable,
        ManufacturingApiCodes.CommercialContextIneligible, "inputs[0].commercialContext")]
    [InlineData("role", ManufacturingApiStatus.Unprocessable,
        ManufacturingApiCodes.CommercialContextIneligible, "inputs[0].commercialContext")]
    public async Task A_commercial_owner_refusal_is_closed_without_inventory_or_a_write(
        string shape, ManufacturingApiStatus status, string? code, string? field)
    {
        var fixture = new Fixture();
        fixture.PartyAccounts.Outcome = shape switch
        {
            "denied" => CounterpartyManufacturingPartyAccountOutcomeV1.Denied,
            "missing" => CounterpartyManufacturingPartyAccountOutcomeV1.NotFound,
            "unavailable" => CounterpartyManufacturingPartyAccountOutcomeV1.Unavailable,
            _ => CounterpartyManufacturingPartyAccountOutcomeV1.Found,
        };
        if (shape is "inactive" or "role")
        {
            fixture.PartyAccounts.Account = new CounterpartyManufacturingPartyAccountV1(
                Party, PartyAccount, Company, shape != "inactive", true,
                shape != "role", false, "party-v1", "account-v1");
        }

        var result = await fixture.Service.SavePlanAsync(
            CommercialPlan(Guid.NewGuid()), "commercial-refusal", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((status, code, field), (result.Status, result.Code, result.Field));
        Assert.Empty(fixture.ParentRolls.ContextualSelections);
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData("party-v2", "account-v1", "inputs[0].commercialContext.partyVersion")]
    [InlineData("party-v1", "account-v2", "inputs[0].commercialContext.accountVersion")]
    public async Task A_stale_commercial_version_is_a_precise_conflict_before_inventory(
        string partyVersion, string accountVersion, string field)
    {
        var fixture = new Fixture();
        fixture.PartyAccounts.Account = new CounterpartyManufacturingPartyAccountV1(
            Party, PartyAccount, Company, true, true, true, false, partyVersion, accountVersion);

        var result = await fixture.Service.SavePlanAsync(
            CommercialPlan(Guid.NewGuid()), "commercial-version", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.CommercialContextVersionConflict, field),
            (result.Status, result.Code, result.Field));
        Assert.Empty(fixture.ParentRolls.ContextualSelections);
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData("found")]
    [InlineData("missing")]
    [InlineData("version")]
    [InlineData("ineligible")]
    public async Task A_grant_lost_during_the_commercial_owner_read_denies_before_answer_or_inventory(string shape)
    {
        var fixture = new Fixture();
        fixture.PartyAccounts.Outcome = shape == "missing"
            ? CounterpartyManufacturingPartyAccountOutcomeV1.NotFound
            : CounterpartyManufacturingPartyAccountOutcomeV1.Found;
        fixture.PartyAccounts.Account = new CounterpartyManufacturingPartyAccountV1(
            Party, PartyAccount, Company, shape != "ineligible", true, true, false,
            shape == "version" ? "party-v2" : "party-v1", "account-v1");
        fixture.PartyAccounts.AfterRead = () => fixture.Authority.Scope = PermissionScope.Denied;

        var result = await fixture.Service.SavePlanAsync(
            CommercialPlan(Guid.NewGuid()), $"commercial-revoked-{shape}", "manufacturing.plans.write",
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Single(fixture.PartyAccounts.Selections);
        Assert.Empty(fixture.ParentRolls.ContextualSelections);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_context_switch_during_the_commercial_owner_read_denies_before_inventory(string shape)
    {
        var fixture = new Fixture();
        fixture.PartyAccounts.AfterRead = shape == "actor"
            ? () => fixture.User.ActorId = OtherActor
            : () => fixture.CompanyContext.SwitchForTest(OtherCompany);

        var result = await fixture.Service.SavePlanAsync(
            CommercialPlan(Guid.NewGuid()), $"commercial-context-{shape}", "manufacturing.plans.write",
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Single(fixture.PartyAccounts.Selections);
        Assert.Empty(fixture.ParentRolls.ContextualSelections);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData("positive")]
    [InlineData("refusal")]
    [InlineData("exception")]
    public async Task Product_positive_refusal_and_exception_paths_recheck_captured_context_before_plan_save(string shape)
    {
        var fixture = new Fixture();
        fixture.ProductSnapshots.AfterRead = shape switch
        {
            "positive" => () => fixture.User.ActorId = OtherActor,
            "refusal" => () => fixture.CompanyContext.SwitchForTest(OtherCompany),
            _ => () => fixture.Authority.Scope = PermissionScope.Denied,
        };
        if (shape == "refusal")
        {
            fixture.ProductSnapshots.Errors = [new ProductFieldError("references.attributes.WIDTH", "required")];
        }
        else if (shape == "exception")
        {
            fixture.ProductSnapshots.Exception = new ProductOperationException(
                "product_manufacturing_technical_snapshot_unavailable", 503);
        }

        var result = await fixture.Service.SavePlanAsync(
            Plan(LabelVersion), $"product-context-switch-{shape}", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Equal(1, fixture.ProductSnapshots.Asked);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_grant_lost_during_a_contextual_inventory_exception_denies_before_the_owner_error()
    {
        var fixture = new Fixture();
        fixture.ParentRolls.Exception = new InventoryParentRollException(
            409, InventoryParentRollCodesV1.VersionConflict);
        fixture.ParentRolls.AfterRead = () => fixture.Authority.Scope = PermissionScope.Denied;

        var result = await fixture.Service.SavePlanAsync(
            CommercialPlan(Guid.NewGuid()), "inventory-context-revoked", "manufacturing.plans.write",
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Single(fixture.ParentRolls.ContextualSelections);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_commercial_plan_replays_before_owner_reads_and_versions_are_in_the_request_hash()
    {
        var fixture = new Fixture();
        var request = CommercialPlan(Guid.NewGuid());
        var created = await fixture.Service.SavePlanAsync(
            request, "commercial-replay", "manufacturing.plans.write", CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.Created, created.Status);

        fixture.PartyAccounts.Outcome = CounterpartyManufacturingPartyAccountOutcomeV1.Unavailable;
        var replay = await fixture.Service.SavePlanAsync(
            request, "commercial-replay", "manufacturing.plans.write", CancellationToken.None);
        var mismatch = await fixture.Service.SavePlanAsync(
            request with
            {
                Inputs = [request.Inputs![0] with
                {
                    CommercialContext = request.Inputs[0].CommercialContext! with { AccountVersion = "account-v2" },
                }],
            },
            "commercial-replay", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Created, true), (replay.Status, replay.IsReplay));
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict),
            (mismatch.Status, mismatch.Code));
        Assert.Single(fixture.PartyAccounts.Selections);
        Assert.Single(fixture.ParentRolls.ContextualSelections);
    }

    [Fact]
    public async Task A_legacy_plan_save_replays_for_both_omitted_and_explicit_null_commercial_context()
    {
        var fixture = new Fixture();
        var planId = Guid.NewGuid();
        var omitted = new SavePlanRequestV1(planId, WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null);
        var explicitNull = new SavePlanRequestV1(planId, WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion, null)], null);
        var explicitSpecNull = new SavePlanRequestV1(planId, WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion, null)], null, null);
        var legacyCanonical = new
        {
            planId,
            workCenterId = WorkCenter,
            inputs = new[] { new { rollId = Roll, expectedLabelVersion = LabelVersion, kg = "10" } },
            target = (object?)null,
        };
        SeedLegacyPlanReplay(fixture, ManufacturingCommandNames.SavePlan, "legacy-save-omitted",
            legacyCanonical, ManufacturingApiStatus.Created, LegacyPlanView(planId, 1));
        SeedLegacyPlanReplay(fixture, ManufacturingCommandNames.SavePlan, "legacy-save-null",
            legacyCanonical, ManufacturingApiStatus.Created, LegacyPlanView(planId, 1));
        SeedLegacyPlanReplay(fixture, ManufacturingCommandNames.SavePlan, "legacy-save-spec-null",
            legacyCanonical, ManufacturingApiStatus.Created, LegacyPlanView(planId, 1));
        fixture.ParentRolls.Exception = new InvalidOperationException("owner must not be read");
        fixture.PartyAccounts.Outcome = CounterpartyManufacturingPartyAccountOutcomeV1.Unavailable;

        var omittedReplay = await fixture.Service.SavePlanAsync(
            omitted, "legacy-save-omitted", "manufacturing.plans.write", CancellationToken.None);
        var nullReplay = await fixture.Service.SavePlanAsync(
            explicitNull, "legacy-save-null", "manufacturing.plans.write", CancellationToken.None);
        var specNullReplay = await fixture.Service.SavePlanAsync(
            explicitSpecNull, "legacy-save-spec-null", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Created, true, "corr-legacy"),
            (omittedReplay.Status, omittedReplay.IsReplay, omittedReplay.OriginalCorrelationId));
        Assert.Equal((ManufacturingApiStatus.Created, true, "corr-legacy"),
            (nullReplay.Status, nullReplay.IsReplay, nullReplay.OriginalCorrelationId));
        Assert.Equal((ManufacturingApiStatus.Created, true, "corr-legacy"),
            (specNullReplay.Status, specNullReplay.IsReplay, specNullReplay.OriginalCorrelationId));
        Assert.Equal(["authority", "authority", "authority", "authority", "authority", "authority"], fixture.Calls);
        Assert.Empty(fixture.ParentRolls.Selections);
        Assert.Empty(fixture.PartyAccounts.Selections);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_slitting_spec_is_in_the_canonical_request_and_replays_before_owner_reads()
    {
        var fixture = new Fixture();
        var planId = Guid.NewGuid();
        var request = new SavePlanRequestV1(planId, WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null,
            new SlittingSpecRequestV1([new SlitLineRequestV1("150.000", 4)], "2000.000"));

        var created = await fixture.Service.SavePlanAsync(
            request, "slitting-spec", "manufacturing.plans.write", CancellationToken.None);
        var replay = await fixture.Service.SavePlanAsync(
            request with
            {
                SlittingSpec = new SlittingSpecRequestV1([new SlitLineRequestV1("150", 4)], "2000"),
            },
            "slitting-spec", "manufacturing.plans.write", CancellationToken.None);
        var mismatch = await fixture.Service.SavePlanAsync(
            request with
            {
                SlittingSpec = new SlittingSpecRequestV1([new SlitLineRequestV1("150", 5)], "2000"),
            },
            "slitting-spec", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Created, created.Status);
        Assert.Equal((ManufacturingApiStatus.Created, true), (replay.Status, replay.IsReplay));
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict),
            (mismatch.Status, mismatch.Code));
        var replayedSpec = replay.Resource!.SlittingSpec!;
        Assert.Equal("2000", replayedSpec.WindingTargetKg);
        Assert.Equal([("150", 4)], replayedSpec.Lines.Select(line => (line.BandWidthMm, line.Count)));
        Assert.Single(fixture.ParentRolls.Selections);
        Assert.Single(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_legacy_plan_revision_replays_for_both_omitted_and_explicit_null_commercial_context()
    {
        var fixture = new Fixture();
        var planId = Guid.NewGuid();
        var omitted = new RevisePlanRequestV1(1, WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null, "legacy reason");
        var explicitNull = new RevisePlanRequestV1(1, WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion, null)], null, "legacy reason");
        var legacyCanonical = new
        {
            planId,
            expectedVersion = 1L,
            workCenterId = WorkCenter,
            inputs = new[] { new { rollId = Roll, expectedLabelVersion = LabelVersion, kg = "10" } },
            target = (object?)null,
            reason = "legacy reason",
        };
        SeedLegacyPlanReplay(fixture, ManufacturingCommandNames.RevisePlan, "legacy-revise-omitted",
            legacyCanonical, ManufacturingApiStatus.Ok, LegacyPlanView(planId, 2));
        SeedLegacyPlanReplay(fixture, ManufacturingCommandNames.RevisePlan, "legacy-revise-null",
            legacyCanonical, ManufacturingApiStatus.Ok, LegacyPlanView(planId, 2));
        fixture.ParentRolls.Exception = new InvalidOperationException("owner must not be read");
        fixture.PartyAccounts.Outcome = CounterpartyManufacturingPartyAccountOutcomeV1.Unavailable;

        var omittedReplay = await fixture.Service.RevisePlanAsync(
            planId, omitted, "legacy-revise-omitted", "manufacturing.plans.write", CancellationToken.None);
        var nullReplay = await fixture.Service.RevisePlanAsync(
            planId, explicitNull, "legacy-revise-null", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-legacy", 2L),
            (omittedReplay.Status, omittedReplay.IsReplay, omittedReplay.OriginalCorrelationId,
                omittedReplay.Resource!.Version));
        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-legacy", 2L),
            (nullReplay.Status, nullReplay.IsReplay, nullReplay.OriginalCorrelationId,
                nullReplay.Resource!.Version));
        Assert.Equal(["authority", "authority", "authority", "authority"], fixture.Calls);
        Assert.Empty(fixture.ParentRolls.Selections);
        Assert.Empty(fixture.PartyAccounts.Selections);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task Product_measure_trailing_zeroes_are_captured_exactly_while_a_real_fourth_decimal_is_refused()
    {
        var accepted = new Fixture();
        accepted.ProductSnapshots.ThicknessMm = 2.0000m;

        var result = await accepted.Service.SavePlanAsync(
            new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
                [new PlannedInputRequestV1(Roll, "1000", LabelVersion)], null),
            "key-exact", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Created, result.Status);
        var captured = Assert.Single(Assert.Single(accepted.Store.Plans.Values).Inputs).TechnicalSnapshot!;
        Assert.Equal(2m, captured.ThicknessMm);
        Assert.Equal((byte)4, captured.ThicknessMm.Scale);

        var refused = new Fixture();
        refused.ProductSnapshots.ThicknessMm = 2.0001m;
        var invalid = await refused.Service.SavePlanAsync(
            new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
                [new PlannedInputRequestV1(Roll, "1000", LabelVersion)], null),
            "key-inexact", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Unavailable, invalid.Status);
        Assert.Empty(refused.Store.Plans);
        Assert.Empty(refused.Store.Writes);
    }

    [Theory]
    [InlineData("Slitting", ManufacturingProcess.Slitting, 1)]
    [InlineData("ColdRolling", ManufacturingProcess.ColdRolling, 2)]
    [InlineData("TubeProfile", ManufacturingProcess.TubeProfile, 3)]
    [InlineData("Paint", ManufacturingProcess.Paint, 4)]
    [InlineData("CutToLength", ManufacturingProcess.CutToLength, 5)]
    public async Task A_saved_plan_uses_each_exact_organization_process_kind(
        string kind,
        ManufacturingProcess expected,
        int persistedValue)
    {
        var fixture = new Fixture();
        fixture.WorkCenters.Kind = kind;

        var result = await fixture.Service.SavePlanAsync(Plan(LabelVersion), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Created, result.Status);
        Assert.Equal(kind, result.Resource!.Process);
        Assert.Equal(expected, fixture.Store.Plans[result.Resource.PlanId].Process);
        Assert.Equal(persistedValue, (int)fixture.Store.Plans[result.Resource.PlanId].Process);
        Assert.Equal((Company, WorkCenter), Assert.Single(fixture.WorkCenters.Requests));
    }

    [Theory]
    [InlineData("slitting")]
    [InlineData("Painting")]
    [InlineData("Cold Rolling")]
    [InlineData("Tube/Profile")]
    [InlineData("5")]
    public async Task A_noncanonical_organization_process_kind_fails_closed_before_other_owner_reads(string kind)
    {
        var fixture = new Fixture();
        fixture.WorkCenters.Kind = kind;

        var result = await fixture.Service.SavePlanAsync(Plan(LabelVersion), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, (string?)null), (result.Status, result.Code));
        Assert.Equal(0, fixture.Settings.Asked);
        Assert.Equal(0, fixture.ParentRolls.Asked);
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("foreign")]
    [InlineData("kind")]
    [InlineData("failure")]
    [InlineData("provider")]
    public async Task A_missing_or_invalid_work_center_reference_fails_closed_before_other_owner_reads(string refusal)
    {
        var fixture = new Fixture(withWorkCenters: refusal != "provider");
        switch (refusal)
        {
            case "missing": fixture.WorkCenters.Missing = true; break;
            case "foreign": fixture.WorkCenters.ReturnedId = Guid.NewGuid(); break;
            case "kind": fixture.WorkCenters.Kind = "Unknown"; break;
            case "failure": fixture.WorkCenters.Exception = new InvalidOperationException("owner unavailable"); break;
        }

        var result = await fixture.Service.SavePlanAsync(Plan(LabelVersion), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(refusal == "missing" ? ManufacturingApiStatus.Unprocessable : ManufacturingApiStatus.Unavailable,
            result.Status);
        Assert.Equal(refusal == "missing" ? ManufacturingStoreCodes.WorkCenterNotFound : null, result.Code);
        Assert.Equal(0, fixture.Settings.Asked);
        Assert.Equal(0, fixture.ParentRolls.Asked);
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    /// <summary>
    /// K4.4: a created plan can be READ BACK, and the reopened answer is the created one — not merely
    /// "similar". Before this read existed a plan could be saved and approved and then never seen again,
    /// so "reopen" was a missing ANSWER rather than a missing screen.
    ///
    /// <para>
    /// The assertion compares the WHOLE view, not field by field: picking three fields would pass just as
    /// well if a fourth drifted, and a drifting fourth field is exactly what two projections kept in step
    /// by hand would produce. Comparing the two RECORDS cannot do that — <c>PlanViewV1</c> holds an
    /// <c>IReadOnlyList</c>, and a record compares that by REFERENCE, so two structurally identical views
    /// are unequal (measured: the first version of this test failed with the two values printing the same).
    /// So the comparison is on the serialized form, which is by value all the way down AND covers a field
    /// added to the view later without anyone editing this test.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_saved_plan_is_read_back_whole_and_the_reopened_answer_equals_the_created_one()
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "1000.250", LabelVersion)], new TargetRequestV1("GoodOutputMass", "950"));
        var created = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write", CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.Created, created.Status);

        var reopened = await fixture.Service.GetPlanAsync(created.Resource!.PlanId, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, reopened.Status);
        Assert.False(reopened.IsReplay);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(created.Resource),
            System.Text.Json.JsonSerializer.Serialize(reopened.Resource));
        // …and the serialized comparison is not vacuous: it really carries the plan's content.
        Assert.Equal("1000.25", Assert.Single(reopened.Resource!.Inputs).PlannedKg);
    }

    /// <summary>
    /// A plan id that names nothing, and the empty id, are both NOT FOUND — never a 403 and never an empty
    /// success. The empty id is separate on purpose: it never reaches the store, so without its own case a
    /// store that answered something for <c>Guid.Empty</c> would go unnoticed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unknown_or_empty_plan_id_is_not_found(bool empty)
    {
        var fixture = new Fixture();

        var result = await fixture.Service.GetPlanAsync(empty ? Guid.Empty : Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.NotFound, result.Status);
        Assert.Null(result.Resource);
    }

    /// <summary>The order read's rule, and for its reason: without a company context there is nothing to read for.</summary>
    [Fact]
    public async Task A_plan_read_without_the_company_context_is_denied()
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null);
        var created = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write", CancellationToken.None);
        fixture.User.Companies.Clear();

        Assert.Equal(ManufacturingApiStatus.Denied,
            (await fixture.Service.GetPlanAsync(created.Resource!.PlanId, CancellationToken.None)).Status);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_plan_read_rechecks_the_captured_actor_company_and_permission_after_the_store_read(string fault)
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null);
        var created = await fixture.Service.SavePlanAsync(request, "plan-read-fence", "manufacturing.plans.write",
            CancellationToken.None);
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Store.AfterFindPlan = _ => ApplyFreshFenceFault(fixture, fault);

        var result = await fixture.Service.GetPlanAsync(created.Resource!.PlanId, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Equal([ErpPermissions.ManufacturingPlansRead], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Fact]
    public async Task A_plan_read_fresh_grant_does_not_invent_a_company_wide_requirement()
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null);
        var created = await fixture.Service.SavePlanAsync(request, "plan-read-scope", "manufacturing.plans.write",
            CancellationToken.None);
        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scope = Scope(companyWide: false, "PLAN_READER");

        var result = await fixture.Service.GetPlanAsync(created.Resource!.PlanId, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal(created.Resource.PlanId, result.Resource!.PlanId);
        Assert.Equal([ErpPermissions.ManufacturingPlansRead], fixture.Authority.Permissions);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_failed_plan_read_rechecks_the_captured_context_and_permission_before_503(string fault)
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null);
        var created = await fixture.Service.SavePlanAsync(request, "failed-plan-read-fence",
            "manufacturing.plans.write", CancellationToken.None);
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Store.ReadFault = ManufacturingStoreCodes.ConcurrentChange;
        fixture.Store.AfterFindPlan = _ => ApplyFreshFenceFault(fixture, fault);

        var result = await fixture.Service.GetPlanAsync(created.Resource!.PlanId, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Equal([ErpPermissions.ManufacturingPlansRead], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Fact]
    public async Task A_failed_plan_read_keeps_503_when_the_captured_context_and_narrow_grant_are_unchanged()
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], null);
        var created = await fixture.Service.SavePlanAsync(request, "failed-plan-read-stable",
            "manufacturing.plans.write", CancellationToken.None);
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scope = Scope(companyWide: false, "PLAN_READER");
        fixture.Store.ReadFault = ManufacturingStoreCodes.ConcurrentChange;

        var result = await fixture.Service.GetPlanAsync(created.Resource!.PlanId, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, (string?)null, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Equal([ErpPermissions.ManufacturingPlansRead], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_plan_revision_read_rechecks_the_captured_context_and_permission_before_projecting_history(
        string fault)
    {
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(10m), long.Parse(LabelVersion), commercialContext:
                new PlanCommercialContextSnapshotV1(Party, PartyAccount, "party-v1", "account-v1"))]);
        fixture.Store.PlanRevisions[plan.Id] =
        [
            new ManufacturingPlanRevision(0, 1, WorkCenter, plan.Inputs, null, null, null, At),
        ];
        fixture.Authority.Permissions.Clear();
        fixture.Store.AfterListPlanRevisions = _ => ApplyFreshFenceFault(fixture, fault);

        var result = await fixture.Service.ListPlanRevisionsAsync(plan.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Null(result.Resource);
        Assert.Equal([ErpPermissions.ManufacturingPlansRead], fixture.Authority.Permissions);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_plan_revision_read_keeps_its_valid_narrow_grant_and_commercial_snapshot()
    {
        var fixture = new Fixture();
        var context = new PlanCommercialContextSnapshotV1(Party, PartyAccount, " party-v1 ", "account-v1/α");
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(10m), long.Parse(LabelVersion), commercialContext: context)]);
        fixture.Store.PlanRevisions[plan.Id] =
        [
            new ManufacturingPlanRevision(0, 1, WorkCenter, plan.Inputs, null, null, null, At),
        ];
        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scope = Scope(companyWide: false, "PLAN_READER");

        var result = await fixture.Service.ListPlanRevisionsAsync(plan.Id, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal(new CapturedPlanCommercialContextViewV1(
            Party, PartyAccount, " party-v1 ", "account-v1/α"),
            Assert.Single(Assert.Single(result.Resource!.Revisions).Inputs).CommercialContext);
        Assert.Equal([ErpPermissions.ManufacturingPlansRead], fixture.Authority.Permissions);
    }

    [Theory]
    [InlineData("inputMass")]
    [InlineData("1")]
    [InlineData("Unknown")]
    public async Task A_target_basis_is_only_its_own_name(string basis)
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "10", LabelVersion)], new TargetRequestV1(basis, "5"));

        var result = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, "target.basis"), (result.Status, result.Field));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_zero_planned_mass_is_the_domains_caller_error_behind_the_fence()
    {
        var fixture = new Fixture();
        var request = new SavePlanRequestV1(Guid.NewGuid(), WorkCenter,
            [new PlannedInputRequestV1(Roll, "0", LabelVersion)], null);

        var result = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Invalid, result.Status);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public void A_plan_input_publishes_label_version_as_required_and_non_nullable()
    {
        var constructor = Assert.Single(typeof(PlannedInputRequestV1).GetConstructors());
        var parameter = Assert.Single(constructor.GetParameters(), candidate =>
            candidate.Name == nameof(PlannedInputRequestV1.ExpectedLabelVersion));
        var property = typeof(PlannedInputRequestV1).GetProperty(
            nameof(PlannedInputRequestV1.ExpectedLabelVersion))!;
        var nullability = new NullabilityInfoContext();

        Assert.Equal(typeof(string), parameter.ParameterType);
        Assert.False(parameter.HasDefaultValue);
        Assert.Equal(NullabilityState.NotNull, nullability.Create(parameter).ReadState);
        Assert.Equal(NullabilityState.NotNull, nullability.Create(property).ReadState);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("not-a-version")]
    [InlineData("9223372036854775808")]
    public async Task A_missing_null_blank_or_invalid_plan_input_label_version_is_rejected(string? version)
    {
        var fixture = new Fixture();
        var request = Plan(version);

        var result = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid,
            "inputs[0].expectedLabelVersion"), (result.Status, result.Code, result.Field));
        Assert.Equal(0, fixture.Authority.Asked);
        Assert.Equal(0, fixture.Settings.Asked);
        Assert.Equal(0, fixture.ParentRolls.Asked);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_saved_plan_replays_before_owner_validation_and_label_version_is_in_the_request_hash()
    {
        var fixture = new Fixture();
        var request = Plan(LabelVersion);
        var created = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.Created, created.Status);
        Assert.Equal(1, fixture.ParentRolls.Asked);
        Assert.Equal(1, fixture.ProductSnapshots.Asked);
        Assert.Single(fixture.WorkCenters.Requests);

        fixture.ParentRolls.Exception = new InventoryParentRollException(503, InventoryParentRollCodesV1.Unavailable);
        var replay = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Created, true), (replay.Status, replay.IsReplay));
        Assert.Equal(1, fixture.ParentRolls.Asked);
        Assert.Equal(1, fixture.ProductSnapshots.Asked);
        Assert.Single(fixture.WorkCenters.Requests);

        var mismatch = await fixture.Service.SavePlanAsync(Plan("8", request.PlanId), "key-1",
            "manufacturing.plans.write", CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict, false),
            (mismatch.Status, mismatch.Code, mismatch.IsReplay));
        Assert.Equal(1, fixture.ParentRolls.Asked);
        Assert.Equal(1, fixture.ProductSnapshots.Asked);
        Assert.Single(fixture.WorkCenters.Requests);
    }

    [Fact]
    public async Task A_foreign_or_missing_parent_roll_is_a_code_less_terminal_not_found()
    {
        var fixture = new Fixture();
        fixture.ParentRolls.Exception = new InventoryParentRollException(404,
            InventoryParentRollCodesV1.InvalidReference);
        var request = Plan(LabelVersion);

        var first = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.NotFound, (string?)null, false),
            (first.Status, first.Code, first.IsReplay));
        Assert.Single(fixture.Store.Commands);

        fixture.ParentRolls.Exception = null;
        var replay = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.NotFound, (string?)null, true),
            (replay.Status, replay.Code, replay.IsReplay));
        Assert.Equal(1, fixture.ParentRolls.Asked);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_stale_label_version_is_terminal_and_replays_without_aggregate_versions()
    {
        var fixture = new Fixture();
        fixture.ParentRolls.Exception = new InventoryParentRollException(409,
            InventoryParentRollCodesV1.VersionConflict);
        var request = Plan(LabelVersion);

        var first = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, InventoryParentRollCodesV1.VersionConflict,
            (long?)null, (long?)null, false),
            (first.Status, first.Code, first.ExpectedVersion, first.CurrentVersion, first.IsReplay));
        Assert.Single(fixture.Store.Commands);

        fixture.ParentRolls.Exception = null;
        var replay = await fixture.Service.SavePlanAsync(request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, InventoryParentRollCodesV1.VersionConflict, true),
            (replay.Status, replay.Code, replay.IsReplay));
        Assert.Equal(1, fixture.ParentRolls.Asked);
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData(403, InventoryParentRollCodesV1.Forbidden, ManufacturingApiStatus.Denied,
        ManufacturingApiCodes.AuthorityDenied)]
    [InlineData(503, InventoryParentRollCodesV1.Unavailable, ManufacturingApiStatus.Unavailable,
        InventoryParentRollCodesV1.Unavailable)]
    [InlineData(409, InventoryParentRollCodesV1.ReadConflict, ManufacturingApiStatus.Conflict,
        InventoryParentRollCodesV1.ReadConflict)]
    [InlineData(422, InventoryParentRollCodesV1.ContextRequired, ManufacturingApiStatus.Unprocessable,
        InventoryParentRollCodesV1.ContextRequired)]
    [InlineData(422, InventoryParentRollCodesV1.NoPhysicalPosition, ManufacturingApiStatus.Unprocessable,
        InventoryParentRollCodesV1.NoPhysicalPosition)]
    public async Task A_nonterminal_owner_refusal_is_mapped_and_never_recorded(int status, string ownerCode,
        ManufacturingApiStatus expectedStatus, string expectedCode)
    {
        var fixture = new Fixture();
        fixture.ParentRolls.Exception = new InventoryParentRollException(status, ownerCode);

        var result = await fixture.Service.SavePlanAsync(Plan(LabelVersion), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((expectedStatus, expectedCode), (result.Status, result.Code));
        Assert.Single(fixture.ParentRolls.Selections);
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task The_final_manufacturing_fence_runs_after_all_owner_reads_and_can_refuse_the_write()
    {
        var fixture = new Fixture();
        for (var granted = 0; granted < 5; granted++)
        {
            fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        }
        fixture.Authority.Scopes.Enqueue(PermissionScope.Denied);

        var result = await fixture.Service.SavePlanAsync(Plan(LabelVersion), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Equal(["authority", "authority", "work-center", "authority", "settings", "parent-roll", "authority",
            "product", "authority", "authority"], fixture.Calls);
        Assert.Single(fixture.ParentRolls.Selections);
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_read_without_the_company_context_is_denied()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.User.Companies.Clear();

        Assert.Equal(ManufacturingApiStatus.Denied, (await fixture.Service.GetOrderAsync(order.Id, CancellationToken.None)).Status);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task An_order_read_rechecks_the_captured_context_and_permission_before_projecting_roll_context(
        string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Store.AfterFindOrder = _ => ApplyFreshFenceFault(fixture, fault);

        var result = await fixture.Service.GetOrderAsync(order.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Equal([ErpPermissions.ManufacturingOrdersRead], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Fact]
    public async Task An_order_read_fresh_grant_does_not_invent_a_company_wide_requirement()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scope = Scope(companyWide: false, "ORDER_READER");

        var result = await fixture.Service.GetOrderAsync(order.Id, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal(order.Id, result.Resource!.OrderId);
        Assert.Equal([ErpPermissions.ManufacturingOrdersRead], fixture.Authority.Permissions);
    }

    [Fact]
    public async Task The_mass_balance_read_is_bal003_from_the_facts_and_bal004_bal006_are_the_engines_unavailable_answers()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var issued = await fixture.Service.IssueInputAsync(order.Id, Fact(order.Version, "10.5"), "key-1", Permission,
            CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.Ok, issued.Status);

        var result = await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, false, (string?)null), (result.Status, result.IsReplay, result.Code));
        var view = result.Resource!;
        Assert.Equal((order.Id, issued.Resource!.Version, "GDC-BAL/1 (master v3 §28.9)"), (view.OrderId, view.Version, view.FormulaVersion));
        var roll = Assert.Single(view.Rolls);
        Assert.Equal(Roll, roll.ParentRollId);
        // BAL-003: 10.5 issued, nothing declared or measured → 10.5 unaccounted, the same number the order read shows.
        Assert.Equal(new MassDifferenceViewV1("10.5", "0", "10.5", false), roll.Difference);
        Assert.Equal(issued.Resource.Rolls.Single().UnexplainedKg, roll.Difference.DifferenceKg);
        // BAL-004 / BAL-006: the order supplies no input without a decision, so the engine names them; no number is guessed.
        Assert.Equal(("Unavailable", (string?)null), (roll.ScrapPercent.Outcome, roll.ScrapPercent.Value));
        Assert.Equal(["fireKg", "rawMaterialKg"], roll.ScrapPercent.MissingParameters);
        Assert.Equal(("Unavailable", (string?)null), (roll.ActualUnitKg.Outcome, roll.ActualUnitKg.Value));
        Assert.Equal(["actualKg", "actualCount"], roll.ActualUnitKg.MissingParameters);
        // A read: nothing is written by it.
        Assert.Single(fixture.Store.Writes);
    }

    [Fact]
    public async Task The_mass_balance_read_answers_like_the_order_read_denied_not_found_and_retryable()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();

        Assert.Equal(ManufacturingApiStatus.NotFound, (await fixture.Service.GetMassBalanceAsync(Guid.NewGuid(), CancellationToken.None)).Status);
        Assert.Equal(ManufacturingApiStatus.NotFound, (await fixture.Service.GetMassBalanceAsync(Guid.Empty, CancellationToken.None)).Status);

        fixture.Store.ReadFault = ManufacturingStoreCodes.ConcurrentChange;
        var busy = await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Unavailable, (string?)null), (busy.Status, busy.Code));
        Assert.Null(busy.Resource);
        fixture.Store.ReadFault = null;

        fixture.User.Companies.Clear();
        Assert.Equal(ManufacturingApiStatus.Denied, (await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None)).Status);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_mass_balance_read_rechecks_the_captured_context_and_permission_before_projecting_facts(
        string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Store.AfterFindOrder = _ => ApplyFreshFenceFault(fixture, fault);

        var result = await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Equal([ErpPermissions.ManufacturingOrdersRead], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_failed_mass_balance_read_rechecks_the_captured_context_and_permission_before_503(string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Store.ReadFault = ManufacturingStoreCodes.ConcurrentChange;
        fixture.Store.AfterFindOrder = _ => ApplyFreshFenceFault(fixture, fault);

        var result = await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Equal([ErpPermissions.ManufacturingOrdersRead], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Fact]
    public async Task A_mass_balance_read_keeps_its_valid_narrow_grant_for_success_and_503()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scope = Scope(companyWide: false, "ORDER_READER");

        var result = await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal(order.Id, result.Resource!.OrderId);
        Assert.Equal([ErpPermissions.ManufacturingOrdersRead], fixture.Authority.Permissions);

        fixture.Authority.Permissions.Clear();
        fixture.Store.ReadFault = ManufacturingStoreCodes.ConcurrentChange;
        var busy = await fixture.Service.GetMassBalanceAsync(order.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, (string?)null, false),
            (busy.Status, busy.Code, busy.IsReplay));
        Assert.Null(busy.Resource);
        Assert.Null(busy.OriginalCorrelationId);
        Assert.Equal([ErpPermissions.ManufacturingOrdersRead], fixture.Authority.Permissions);
    }

    [Fact]
    public async Task A_read_that_keeps_meeting_concurrent_commits_is_unavailable_not_a_conflict()
    {
        // FİNANS #313 INFO-4: the store has already re-read; what is left is retryable (503), and
        // 409 stays the commands' answer. The result names no resource and no code of its own.
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.Store.ReadFault = ManufacturingStoreCodes.ConcurrentChange;

        var result = await fixture.Service.GetOrderAsync(order.Id, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, false), (result.Status, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.Code);
    }

    [Fact]
    public async Task Any_other_read_refusal_is_not_hidden_behind_the_retryable_answer()
    {
        // Only the concurrent-change refusal is retryable; any other store refusal keeps its own path.
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        fixture.Store.ReadFault = ManufacturingStoreCodes.CompanyContextMismatch;

        var exception = await Assert.ThrowsAsync<ManufacturingStoreException>(
            () => fixture.Service.GetOrderAsync(order.Id, CancellationToken.None));
        Assert.Equal(ManufacturingStoreCodes.CompanyContextMismatch, exception.Code);
    }

    [Fact]
    public async Task The_same_key_and_request_replays_the_stored_answer_with_the_first_correlation()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var fact = Fact(order.Version, "10");

        var first = await fixture.Service.IssueInputAsync(order.Id, fact, "key-1", Permission, CancellationToken.None);
        // A request's correlation cannot change inside it; the stored record's first correlation is
        // what the replay names (the real SQL tests replay it as a separate HTTP request).
        var again = await fixture.Service.IssueInputAsync(order.Id, fact with { Kg = "10.000" }, "key-1", Permission,
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, false, (string?)null), (first.Status, first.IsReplay, first.OriginalCorrelationId));
        // 10.000 and 10 are one request: the kilograms are normalized before hashing.
        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-1"), (again.Status, again.IsReplay, again.OriginalCorrelationId));
        Assert.Equal(first.Resource!.Version, again.Resource!.Version);
        // One business write; the key's record was made in it (the store's Completion), not after it.
        Assert.Single(fixture.Store.Writes);
        var record = Assert.Single(fixture.Store.Commands.Values);
        Assert.Equal((ManufacturingCommandNames.IssueInput, "corr-1"), (record.CommandName, record.OriginalCorrelationId));
        // ADR-011 §2 itself, not the production helper: the uppercase SHA-256 of the trimmed key.
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("key-1"))),
            record.IdempotencyKeyHash);
        Assert.Matches("^[0-9A-F]{64}$", record.IdempotencyKeyHash);
        Assert.DoesNotContain("key-1", record.ResultJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_stored_answer_rechecks_the_original_command_fence_after_the_command_read(string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var fact = Fact(order.Version, "10");
        await fixture.Service.IssueInputAsync(order.Id, fact, "stored-fence", Permission, CancellationToken.None);
        var effects = (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count);
        fixture.Authority.Permissions.Clear();
        fixture.Store.AfterFindCommand = stored =>
        {
            if (stored is not null)
            {
                ApplyFreshFenceFault(fixture, fault);
            }
        };

        var result = await fixture.Service.IssueInputAsync(
            order.Id, fact, "stored-fence", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Equal([Permission, Permission], fixture.Authority.Permissions);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.Commands.Count, fixture.Store.AuditEvents.Count));
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task An_empty_initial_command_read_rechecks_the_captured_fence_before_any_owner_or_write(string fault)
    {
        var fixture = new Fixture();
        fixture.Authority.Permissions.Clear();
        fixture.Store.AfterFindCommand = stored =>
        {
            Assert.Null(stored);
            ApplyFreshFenceFault(fixture, fault);
        };

        var result = await fixture.Service.SavePlanAsync(
            Plan(LabelVersion), "initial-null-fence", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Equal([Permission, Permission], fixture.Authority.Permissions);
        Assert.Empty(fixture.WorkCenters.Requests);
        Assert.Equal(0, fixture.ParentRolls.Asked);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_nonterminal_commercial_refusal_rechecks_the_captured_fence_after_a_null_winner_read(
        string fault)
    {
        var fixture = new Fixture();
        fixture.PartyAccounts.Account = new CounterpartyManufacturingPartyAccountV1(
            Party, PartyAccount, Company, true, true, true, false, "party-v2", "account-v1");
        var commandReads = 0;
        fixture.Store.AfterFindCommand = stored =>
        {
            Assert.Null(stored);
            commandReads++;
            if (commandReads == 2)
            {
                ApplyFreshFenceFault(fixture, fault);
            }
        };

        var result = await fixture.Service.SavePlanAsync(
            CommercialPlan(Guid.NewGuid()), "commercial-null-winner-fence", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.Field);
        Assert.Equal(2, commandReads);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_concurrent_store_refusal_rechecks_the_captured_fence_after_a_null_winner_read(string fault)
    {
        var fixture = new Fixture();
        fixture.Store.Fail = ManufacturingStoreCodes.ConcurrentChange;
        var commandReads = 0;
        fixture.Store.AfterFindCommand = stored =>
        {
            Assert.Null(stored);
            commandReads++;
            if (commandReads == 2)
            {
                ApplyFreshFenceFault(fixture, fault);
            }
        };

        var result = await fixture.Service.SavePlanAsync(
            Plan(LabelVersion), "concurrent-null-winner-fence", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Equal(2, commandReads);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_terminal_record_race_rechecks_the_captured_fence_after_a_null_winner_read(string fault)
    {
        var fixture = new Fixture();
        fixture.Store.RecordCommandFault = ManufacturingStoreCodes.ConcurrentChange;
        var commandReads = 0;
        fixture.Store.AfterFindCommand = stored =>
        {
            Assert.Null(stored);
            commandReads++;
            if (commandReads == 2)
            {
                ApplyFreshFenceFault(fixture, fault);
            }
        };

        var result = await fixture.Service.IssueInputAsync(
            Guid.NewGuid(), Fact(1, "10"), "terminal-null-winner-fence", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Equal(2, commandReads);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Theory]
    [InlineData("other-request")]
    [InlineData("other-actor")]
    public async Task The_same_key_with_another_request_or_actor_is_a_conflict_that_discloses_nothing(string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var fact = Fact(order.Version, "10");
        await fixture.Service.IssueInputAsync(order.Id, fact, "key-1", Permission, CancellationToken.None);
        var stored = Assert.Single(fixture.Store.Commands.Values);
        if (fault == "other-actor")
        {
            // The same key and request, first used by another actor of the company.
            fixture.Store.Commands[(stored.CommandName, stored.IdempotencyKeyHash)] =
                stored with { ActorId = Guid.NewGuid().ToString("D") };
        }

        var request = fault == "other-actor" ? fact : fact with { Kg = "11" };
        var result = await fixture.Service.IssueInputAsync(order.Id, request, "key-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        Assert.Single(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_terminal_version_conflict_is_the_keys_answer()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var stale = Fact(order.Version + 5, "10");

        var first = await fixture.Service.IssueInputAsync(order.Id, stale, "key-1", Permission, CancellationToken.None);
        var again = await fixture.Service.IssueInputAsync(order.Id, stale, "key-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.VersionConflict, false),
            (first.Status, first.Code, first.IsReplay));
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.VersionConflict, true, order.Version + 5, order.Version),
            (again.Status, again.Code, again.IsReplay, again.ExpectedVersion, again.CurrentVersion));
        Assert.Single(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_terminal_not_found_is_the_keys_answer_and_names_no_code()
    {
        var fixture = new Fixture();
        var fact = Fact(1, "10");
        var unknown = Guid.NewGuid();

        var first = await fixture.Service.IssueInputAsync(unknown, fact, "key-1", Permission, CancellationToken.None);
        var again = await fixture.Service.IssueInputAsync(unknown, fact, "key-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.NotFound, (string?)null, false), (first.Status, first.Code, first.IsReplay));
        Assert.Equal((ManufacturingApiStatus.NotFound, (string?)null, true), (again.Status, again.Code, again.IsReplay));
        Assert.Single(fixture.Store.Commands);
    }

    [Fact]
    public async Task The_loser_of_a_race_on_one_key_answers_from_the_winners_record()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var fact = Fact(order.Version, "10");
        // The winner is the same request under the same key, committed first by another attempt.
        fixture.Store.RaceWinner = (metadata, result) => metadata.Completion!(result) with { OriginalCorrelationId = "corr-winner" };

        var loser = await fixture.Service.IssueInputAsync(order.Id, fact, "key-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-winner"), (loser.Status, loser.IsReplay, loser.OriginalCorrelationId));
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_concurrent_winner_answer_rechecks_the_original_command_fence_after_the_winner_read(string fault)
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var fact = Fact(order.Version, "10");
        fixture.Store.RaceWinner = (metadata, result) =>
            metadata.Completion!(result) with { OriginalCorrelationId = "corr-winner" };
        fixture.Store.AfterFindCommand = stored =>
        {
            if (stored is not null)
            {
                ApplyFreshFenceFault(fixture, fault);
            }
        };
        fixture.Authority.Permissions.Clear();

        var result = await fixture.Service.IssueInputAsync(
            order.Id, fact, "winner-fence", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.Resource);
        Assert.Null(result.OriginalCorrelationId);
        // Initial command grant, the empty-read fence, the write's final fence, then the winner answer fence.
        Assert.Equal([Permission, Permission, Permission, Permission], fixture.Authority.Permissions);
        Assert.Empty(fixture.Store.Writes);
        Assert.Single(fixture.Store.Commands);
        Assert.Empty(fixture.Store.AuditEvents);
    }

    [Fact]
    public async Task A_rule_refusal_after_the_winner_committed_answers_from_the_winners_record()
    {
        // §8, one exit: the other attempt of this key commits while this one runs; this one's rule then
        // refuses against the winner's state (here: a roll the order does not have, as the state it
        // read). The winner's record is the answer, not the rule's 422.
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        var fact = new RecordFactRequestV1(Guid.NewGuid(), order.Version, Guid.NewGuid(), "10", At);
        fixture.Store.OnWrite = metadata =>
        {
            var record = metadata.Completion!(order) with { OriginalCorrelationId = "corr-winner" };
            fixture.Store.Commands[(record.CommandName, record.IdempotencyKeyHash)] = record;
        };

        var result = await fixture.Service.IssueInputAsync(order.Id, fact, "key-1", Permission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-winner"), (result.Status, result.IsReplay, result.OriginalCorrelationId));
        Assert.Empty(fixture.Store.Writes);
    }

    // ---- MFG-ORD: the close command ----------------------------------------------------------------

    [Fact]
    public async Task The_close_is_recorded_once_and_the_same_key_answers_from_that_record()
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        // The version the CALLER read, kept: the close advances the order, and a replay is the same
        // request again, not the request the order would take next.
        var read = order.Version;

        var closed = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(read), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, false, null), (closed.Status, closed.IsReplay, closed.Code));
        Assert.Equal("Closed", closed.Resource!.Status);
        Assert.Equal(1, fixture.Settings.ToleranceAsked);
        Assert.NotNull(order.ClosurePolicy);
        Assert.Equal([ClosePermission, ClosePermission, ClosePermission, ClosePermission], fixture.Authority.Permissions);
        Assert.Equal(ClosePermission, Assert.Single(fixture.Store.Writes).PermissionCode);
        // §6: the record joined the business save, not a second one.
        Assert.Single(fixture.Store.Commands);

        // §4: the same key with the same request is the stored answer, not a second close (which the
        // domain would refuse as `manufacturing_order_closed`).
        var again = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(read), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-1"), (again.Status, again.IsReplay, again.OriginalCorrelationId));
        Assert.Single(fixture.Store.Writes);
        // U3-a (URT-D21): the closure released the plan's allocation remainder once; the replay released nothing.
        Assert.Equal((order.PlanId, ManufacturingPlanAllocationReleaseReasonV1.OrderClosed),
            Assert.Single(fixture.PlanAllocations.Releases));
    }

    [Fact]
    public async Task An_order_is_refused_closure_with_503_when_the_allocation_port_is_absent()
    {
        // TAKIP-U3a (#1004): no allocation port means nothing can release what the order's plan holds, so the
        // closure refuses (503) before the order store runs instead of closing without releasing (no fail-open).
        var fixture = new Fixture(withPlanAllocations: false);
        var order = await fixture.BalancedOrderAsync();
        var read = order.Version;

        var result = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(read), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingPlanAllocationCodesV1.Incomplete),
            (result.Status, result.Code));
        Assert.Null(order.ClosurePolicy);
        Assert.Equal(read, order.Version);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_legacy_normal_close_success_replays_without_rehashing_null_reason_or_any_new_effect()
    {
        const string key = "legacy-close-1";
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        var read = order.Version;
        order.Close(read, Actor, At);

        var storedView = new OrderViewV1(
            order.Id, Company, order.PlanId, order.WorkCenterId, order.Process.ToString(), order.Status.ToString(),
            order.Version, null, new RemainingTargetViewV1(null, null, null, null),
            [new RollBalanceViewV1(Roll, "1000", "100", "0", "100",
                Enum.GetValues<OutputClass>().ToDictionary(
                    outputClass => outputClass.ToString(),
                    outputClass => outputClass == OutputClass.GoodProduct ? "100" : "0",
                    StringComparer.Ordinal),
                "0", "0", true)],
            nameof(CostStatus.NotCalculated), Actor, At);
        var storedResult = new ManufacturingApiResult<OrderViewV1>(
            ManufacturingApiStatus.Ok, storedView, false, null);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var keyHash = TestSha256(key);
        var legacyRequestHash = TestSha256(ManufacturingCommandNames.CloseOrder + "|"
            + JsonSerializer.Serialize(new { orderId = order.Id, expectedVersion = read }, json));
        var legacy = new ManufacturingCommandRecord(
            ManufacturingCommandNames.CloseOrder,
            keyHash,
            Actor.ToString("D"),
            legacyRequestHash,
            JsonSerializer.Serialize(storedResult, json),
            "corr-legacy");
        fixture.Store.Commands.Add((ManufacturingCommandNames.CloseOrder, keyHash), legacy);

        var replay = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(read), key, ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-legacy", order.Id, order.Version),
            (replay.Status, replay.IsReplay, replay.OriginalCorrelationId,
                replay.Resource!.OrderId, replay.Resource.Version));

        var changedPayload = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(read, "Yeni istisna gerekçesi"), key,
            ClosePermission, CloseExceptionPermission, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict, false),
            (changedPayload.Status, changedPayload.Code, changedPayload.IsReplay));

        fixture.User.ActorId = OtherActor;
        var changedActor = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(read), key, ClosePermission, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict, false),
            (changedActor.Status, changedActor.Code, changedActor.IsReplay));

        Assert.Equal(0, fixture.Settings.ToleranceAsked);
        Assert.Empty(fixture.Store.PolicyDecisions);
        Assert.Empty(fixture.Store.AuditEvents);
        Assert.Empty(fixture.Store.Writes);
        Assert.Same(legacy, Assert.Single(fixture.Store.Commands).Value);
    }

    [Fact]
    public async Task An_out_of_tolerance_close_requires_a_reason_and_the_dedicated_fresh_permission()
    {
        var fixture = new Fixture();
        fixture.Settings.Tolerance = fixture.Settings.Tolerance with { MaximumFirePercent = 5m };
        var order = await fixture.FireOrderAsync();

        var required = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version), "close-plain", ClosePermission,
            CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ClosureAssessmentCodesV1.ApprovalRequired),
            (required.Status, required.Code));
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);

        var approved = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version, "  Ölçüm ve proses sorumlusu teyidi  "),
            "close-approved", ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, approved.Status);
        Assert.Equal(OrderStatus.Closed, order.Status);
        Assert.Equal("Ölçüm ve proses sorumlusu teyidi", order.ClosureExceptionApproval!.Reason);
        Assert.Equal((Company, order.Id, Actor, order.Version - 1),
            (order.ClosureExceptionApproval.CompanyId, order.ClosureExceptionApproval.OrderId,
                order.ClosureExceptionApproval.ApprovedByUserId, order.ClosureExceptionApproval.OrderVersion));
        Assert.Equal(
            [ClosePermission, ClosePermission, ClosePermission,
                ClosePermission, ClosePermission, CloseExceptionPermission, ClosePermission, CloseExceptionPermission,
                ClosePermission, CloseExceptionPermission],
            fixture.Authority.Permissions);
    }

    [Fact]
    public async Task Output_above_input_is_refused_before_any_exception_step_with_or_without_a_reason()
    {
        // URT-D41 (1)-(2), URT-D42 (2): 1 kg (1 %) more output than input is inside the 2 % tolerance and is still
        // refused; a reason does not open the approval path and the dedicated exception permission is never asked.
        var fixture = new Fixture();
        fixture.Settings.Tolerance = fixture.Settings.Tolerance with
        {
            MaximumFirePercent = 5m,
            MassBalanceDifferenceTolerancePercent = 2m,
        };
        var order = await fixture.ApprovedOrderAsync();
        order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(100m), At);
        order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.GoodProduct, new Kilograms(101m), At);

        var plain = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version), "close-plus-plain", ClosePermission,
            CloseExceptionPermission, CancellationToken.None);
        var reasoned = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version, "SENTETIK tartim teyidi"), "close-plus-reasoned",
            ClosePermission, CloseExceptionPermission, CancellationToken.None);

        foreach (var refused in new[] { plain, reasoned })
        {
            Assert.Equal((ManufacturingApiStatus.Unprocessable, ClosureAssessmentCodesV1.OutputExceedsInput, false),
                (refused.Status, refused.Code, refused.IsReplay));
            Assert.Null(refused.Resource);
        }

        Assert.Equal(2, fixture.Settings.ToleranceAsked);
        Assert.DoesNotContain(CloseExceptionPermission, fixture.Authority.Permissions);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Null(order.ClosureExceptionApproval);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.PolicyDecisions);
        Assert.Empty(fixture.Store.AuditEvents);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_reasoned_close_replay_remeasures_exception_authority_before_returning_its_immutable_answer()
    {
        const string key = "close-approved";
        const string reason = "Ölçüm ve proses sorumlusu teyidi";
        var fixture = new Fixture();
        fixture.Settings.Tolerance = fixture.Settings.Tolerance with { MaximumFirePercent = 5m };
        var order = await fixture.FireOrderAsync();
        var read = order.Version;

        var closed = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(read, $"  {reason}  "), key,
            ClosePermission, CloseExceptionPermission, CancellationToken.None);
        Assert.Equal((ManufacturingApiStatus.Ok, false, OrderStatus.Closed),
            (closed.Status, closed.IsReplay, order.Status));
        var stored = Assert.Single(fixture.Store.Commands).Value;
        var toleranceReads = fixture.Settings.ToleranceAsked;
        var effects = (fixture.Store.Writes.Count, fixture.Store.PolicyDecisions.Count, fixture.Store.AuditEvents.Count);
        Assert.Equal((1, 1, 1), effects);

        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        fixture.Authority.Scopes.Enqueue(PermissionScope.Denied);
        var revoked = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(read, reason), key,
            ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied, false),
            (revoked.Status, revoked.Code, revoked.IsReplay));
        Assert.Null(revoked.Resource);
        Assert.Equal([ClosePermission, ClosePermission, CloseExceptionPermission], fixture.Authority.Permissions);
        Assert.Equal(toleranceReads, fixture.Settings.ToleranceAsked);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.PolicyDecisions.Count, fixture.Store.AuditEvents.Count));
        Assert.Same(stored, Assert.Single(fixture.Store.Commands).Value);

        fixture.Authority.Permissions.Clear();
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_SUPERVISOR"));
        var replay = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(read, reason), key,
            ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, true, "corr-1", order.Id),
            (replay.Status, replay.IsReplay, replay.OriginalCorrelationId, replay.Resource!.OrderId));
        Assert.Equal([ClosePermission, ClosePermission, CloseExceptionPermission], fixture.Authority.Permissions);
        Assert.Equal(toleranceReads, fixture.Settings.ToleranceAsked);
        Assert.Equal(effects,
            (fixture.Store.Writes.Count, fixture.Store.PolicyDecisions.Count, fixture.Store.AuditEvents.Count));
        Assert.Same(stored, Assert.Single(fixture.Store.Commands).Value);
    }

    [Fact]
    public async Task Exception_authority_revoked_after_the_store_read_leaves_no_close_effect()
    {
        var fixture = new Fixture();
        fixture.Settings.Tolerance = fixture.Settings.Tolerance with { MaximumFirePercent = 5m };
        var order = await fixture.FireOrderAsync();
        for (var granted = 0; granted < 6; granted++)
        {
            fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        }
        fixture.Authority.Scopes.Enqueue(PermissionScope.Denied);

        var result = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version, "Kalıcılık öncesi teknik teyit"),
            "close-revoked-at-persistence", ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Equal(
            [ClosePermission, ClosePermission, CloseExceptionPermission, ClosePermission, CloseExceptionPermission,
                ClosePermission, CloseExceptionPermission],
            fixture.Authority.Permissions);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Null(order.ClosurePolicy);
        Assert.Empty(fixture.Store.PolicyDecisions);
        Assert.Empty(fixture.Store.AuditEvents);
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Company_or_actor_switch_after_the_store_read_leaves_no_close_effect(bool switchCompany)
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        fixture.Store.OnPolicyCloseRead = _ =>
        {
            if (switchCompany)
            {
                fixture.CompanyContext.SwitchForTest(OtherCompany);
            }
            else
            {
                fixture.User.ActorId = OtherActor;
            }
        };

        var result = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version), $"close-context-switch-{switchCompany}",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Equal([ClosePermission, ClosePermission, ClosePermission], fixture.Authority.Permissions);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Null(order.ClosurePolicy);
        Assert.Empty(fixture.Store.PolicyDecisions);
        Assert.Empty(fixture.Store.AuditEvents);
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task Ordinary_close_authority_cannot_approve_an_out_of_tolerance_exception()
    {
        var fixture = new Fixture();
        fixture.Settings.Tolerance = fixture.Settings.Tolerance with { MaximumFirePercent = 5m };
        var order = await fixture.FireOrderAsync();
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        fixture.Authority.Scopes.Enqueue(Scope(companyWide: true, "PRODUCTION_OPERATOR"));
        fixture.Authority.Scopes.Enqueue(PermissionScope.Denied);

        var result = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version, "Teknik teyit"), "close-denied",
            ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied),
            (result.Status, result.Code));
        Assert.Equal([ClosePermission, ClosePermission, CloseExceptionPermission], fixture.Authority.Permissions);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_reason_is_refused_without_asking_exception_authority_when_the_close_is_within_tolerance()
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();

        var result = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version, "Gereksiz onay"), "close-unexpected",
            ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ClosureAssessmentCodesV1.ApprovalUnexpected),
            (result.Status, result.Code));
        Assert.Equal([ClosePermission, ClosePermission, ClosePermission], fixture.Authority.Permissions);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_missing_tolerance_profile_fails_closed_without_a_default_or_a_write()
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        fixture.Settings.ToleranceRefusal = SettingsPrerequisiteCodesV1.ManufacturingToleranceProfileNotFound;

        var result = await fixture.Service.CloseOrderAsync(
            order.Id, new CloseOrderRequestV1(order.Version), "close-no-profile",
            ClosePermission, CloseExceptionPermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable,
                SettingsPrerequisiteCodesV1.ManufacturingToleranceProfileNotFound),
            (result.Status, result.Code));
        Assert.Equal(1, fixture.Settings.ToleranceAsked);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task The_close_key_with_another_version_is_a_conflict_that_discloses_nothing_and_closes_nothing()
    {
        // §3: the key names one attempt of one request. Sending the closed order's NEW version under the
        // first attempt's key is a different request, so it is answered with the non-disclosing conflict —
        // never with the first close's stored answer, and never with a second close.
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        var read = order.Version;
        var closed = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(read), "close-1",
            ClosePermission, CancellationToken.None);
        Assert.Equal(ManufacturingApiStatus.Ok, closed.Status);

        var moved = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(order.Version), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict, false),
            (moved.Status, moved.Code, moved.IsReplay));
        Assert.Null(moved.Resource);
        Assert.Single(fixture.Store.Writes);
        Assert.Single(fixture.Store.Commands);
    }

    [Fact]
    public async Task An_unexplained_difference_refuses_the_close_and_that_refusal_is_not_this_keys_answer()
    {
        var fixture = new Fixture();
        var order = await fixture.ApprovedOrderAsync();
        order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(100m), At);
        // 60 declared of 100 issued: the difference stays unexplained, and MFG-4 refuses the close.
        order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.GoodProduct, new Kilograms(60m), At);

        var result = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(order.Version), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ClosureAssessmentCodesV1.FireDeclarationRequired),
            (result.Status, result.Code));
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);
        // Not a terminal: the same key may be sent again once the missing realization is recorded.
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_stale_version_is_a_recorded_terminal_and_the_same_key_answers_from_it()
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        var stale = order.Version - 1;

        var conflict = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(stale), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.VersionConflict, stale, order.Version),
            (conflict.Status, conflict.Code, conflict.ExpectedVersion, conflict.CurrentVersion));
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);
        Assert.Single(fixture.Store.Commands);
        Assert.Equal(0, fixture.Settings.ToleranceAsked);

        var again = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(stale), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.VersionConflict, true),
            (again.Status, again.Code, again.IsReplay));
        Assert.Empty(fixture.Store.Writes);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public async Task A_close_without_the_version_it_read_is_invalid_and_no_authority_is_asked(long version)
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();

        var result = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(version), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, "expectedVersion"),
            (result.Status, result.Code, result.Field));
        Assert.Equal(0, fixture.Authority.Asked);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_malformed_exception_reason_is_rejected_before_authority_or_settings_are_asked()
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();

        foreach (var reason in new[] { "   ", "satır\nkırılması", new string('x', 257) })
        {
            var result = await fixture.Service.CloseOrderAsync(
                order.Id, new CloseOrderRequestV1(order.Version, reason), $"close-invalid-{reason.Length}",
                ClosePermission, CloseExceptionPermission, CancellationToken.None);

            Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, "exceptionReason"),
                (result.Status, result.Code, result.Field));
        }

        Assert.Equal(0, fixture.Authority.Asked);
        Assert.Equal(0, fixture.Settings.ToleranceAsked);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_grant_that_is_not_company_wide_does_not_close_an_order()
    {
        var fixture = new Fixture();
        var order = await fixture.BalancedOrderAsync();
        fixture.Authority.Scope = Scope(companyWide: false, "PRODUCTION_OPERATOR");

        var result = await fixture.Service.CloseOrderAsync(order.Id, new CloseOrderRequestV1(order.Version), "close-1",
            ClosePermission, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Denied, ManufacturingApiCodes.AuthorityDenied), (result.Status, result.Code));
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    // ---- MFG-ORD: the order list read --------------------------------------------------------------

    [Fact]
    public async Task The_list_answers_the_stored_summaries_as_text_with_the_page_the_store_gave()
    {
        var fixture = new Fixture();
        fixture.Store.Summaries.Add(Summary(OrderStatus.Open, new Kilograms(1500.250m), new Kilograms(1200m)));
        fixture.Store.Summaries.Add(Summary(OrderStatus.Closed, new Kilograms(800m), target: null));
        fixture.Store.NextCursor = "cursor-2";

        var result = await fixture.Service.ListOrdersAsync(null, null, null, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        var page = result.Resource!;
        Assert.Equal("cursor-2", page.NextCursor);
        Assert.Equal(["Open", "Closed"], page.Orders.Select(summary => summary.Status));
        // Kilograms keep the server's lossless text; a trailing zero is not a digit.
        Assert.Equal("1500.25", page.Orders[0].PlannedInputKg);
        Assert.Equal(new TargetViewV1("InputMass", "1200"), page.Orders[0].Target);
        Assert.Null(page.Orders[1].Target);
        // The default page and no filter: the store was asked exactly that.
        Assert.Equal((50, (string?)null, (OrderStatus?)null), Assert.Single(fixture.Store.ListCalls));
    }

    [Theory]
    [InlineData("Closed", OrderStatus.Closed)]
    [InlineData("Cancelled", OrderStatus.Cancelled)]
    public async Task The_list_passes_the_status_filter_and_the_cursor_it_was_given(string status, OrderStatus expected)
    {
        var fixture = new Fixture();

        var result = await fixture.Service.ListOrdersAsync(10, "cursor-1", status, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal((10, "cursor-1", (OrderStatus?)expected), Assert.Single(fixture.Store.ListCalls));
    }

    [Theory]
    [InlineData(0, null, "pageSize")]
    [InlineData(101, null, "pageSize")]
    [InlineData(null, "open", "status")]
    [InlineData(null, "1", "status")]
    [InlineData(null, "cancelled", "status")]
    public async Task A_list_request_outside_the_contract_is_invalid_and_the_store_is_not_asked(int? pageSize,
        string? status, string field)
    {
        var fixture = new Fixture();

        var result = await fixture.Service.ListOrdersAsync(pageSize, null, status, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, field),
            (result.Status, result.Code, result.Field));
        Assert.Empty(fixture.Store.ListCalls);
    }

    [Fact]
    public async Task A_cursor_the_store_refuses_is_answered_on_the_cursor_never_as_a_first_page()
    {
        var fixture = new Fixture();
        fixture.Store.Summaries.Add(Summary(OrderStatus.Open, new Kilograms(10m), target: null));
        fixture.Store.ListFault = ManufacturingStoreCodes.ListCursorInvalid;

        var result = await fixture.Service.ListOrdersAsync(null, "not-this-company", null, CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Invalid, ManufacturingApiCodes.RequestInvalid, "cursor"),
            (result.Status, result.Code, result.Field));
        Assert.Null(result.Resource);
    }

    [Fact]
    public async Task A_read_that_keeps_meeting_commits_is_retryable_for_the_list_too()
    {
        var fixture = new Fixture();
        fixture.Store.ListFault = ManufacturingStoreCodes.ConcurrentChange;

        var result = await fixture.Service.ListOrdersAsync(null, null, null, CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Unavailable, result.Status);
        Assert.Null(result.Resource);
    }

    private static ManufacturingOrderSummary Summary(OrderStatus status, Kilograms plannedInput, Kilograms? target) =>
        new(Guid.NewGuid(), Company, Guid.NewGuid(), WorkCenter, ManufacturingProcess.Slitting, status, 1, 2,
            plannedInput, target is null ? null : TargetBasis.InputMass, target, At,
            status == OrderStatus.Closed ? Actor : null, status == OrderStatus.Closed ? At : null);

    private static RecordFactRequestV1 Fact(long version, string kg) => new(Guid.NewGuid(), version, Roll, kg, At);

    private static SavePlanRequestV1 Plan(string? version, Guid? planId = null) =>
        // JSON missing and explicit null are both null at this service boundary; the public-contract
        // test above separately pins that conforming clients must provide the non-null constructor value.
        new(planId ?? Guid.NewGuid(), WorkCenter, [new PlannedInputRequestV1(Roll, "10", version!)], null);

    private static SavePlanRequestV1 CommercialPlan(Guid planId) => new(
        planId,
        WorkCenter,
        [new PlannedInputRequestV1(Roll, "10", LabelVersion,
            new PlanCommercialContextRequestV1(Party, PartyAccount, "party-v1", "account-v1"))],
        null);

    private static PermissionScope Scope(bool companyWide, params string[] roles) => new(true, companyWide,
        new HashSet<string>(roles, StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

    private static void ApplyFreshFenceFault(Fixture fixture, string fault)
    {
        switch (fault)
        {
            case "permission": fixture.Authority.Scope = PermissionScope.Denied; break;
            case "actor": fixture.User.ActorId = OtherActor; break;
            case "company": fixture.CompanyContext.SwitchForTest(OtherCompany); break;
            default: throw new ArgumentOutOfRangeException(nameof(fault), fault, null);
        }
    }

    [Fact]
    public async Task The_preparer_is_refused_approval_before_any_owner_read_and_the_key_stays_unrecorded()
    {
        // Üretim U2-d (URT-D2): the preparer of the current Draft version gets 422 before Settings, the final fence or
        // Inventory is asked and before the store's approval runs (this fake store would throw); nothing is recorded,
        // so a retry of the same key is decided again rather than replayed.
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        plan.RecordPreparer(Actor.ToString("D"));
        fixture.Store.Plans[plan.Id] = plan;

        foreach (var _ in new[] { 1, 2 })
        {
            var result = await fixture.Service.ApprovePlanAsync(plan.Id, new ApprovePlanRequestV1(plan.Version), "key-1",
                "manufacturing.plans.approve", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanSelfApproval, false),
                (result.Status, result.Code, result.IsReplay));
        }

        Assert.All(fixture.Calls, call => Assert.Equal("authority", call));
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
        Assert.Equal((PlanStatus.Draft, 1L), (plan.Status, plan.Version));
    }

    [Fact]
    public async Task A_termin_before_the_business_day_is_refused_approval_before_any_owner_read_and_the_key_stays_unrecorded()
    {
        // URT-D70: the termin was entered while it was still ahead; by the server's Istanbul business day (At) it has
        // passed. The approval answers 422 before Settings, the final fence or Inventory is asked and before the store's
        // approval runs (this fake store would throw); nothing is recorded, so the user moves the termin and retries.
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        plan.RecordPreparer(OtherActor.ToString("D"));
        var enteredOn = DateOnly.FromDateTime(At.UtcDateTime).AddDays(-10);
        plan.ChangeDueDate(plan.Version, plan.DueDateRevision, enteredOn.AddDays(1), orderClosed: false, enteredOn);
        fixture.Store.Plans[plan.Id] = plan;

        foreach (var _ in new[] { 1, 2 })
        {
            var result = await fixture.Service.ApprovePlanAsync(plan.Id, new ApprovePlanRequestV1(plan.Version), "key-1",
                "manufacturing.plans.approve", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.DueDateInPast, false),
                (result.Status, result.Code, result.IsReplay));
        }

        Assert.All(fixture.Calls, call => Assert.Equal("authority", call));
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
        Assert.Equal((PlanStatus.Draft, 1L), (plan.Status, plan.Version));
    }

    [Fact]
    public async Task The_preparer_is_refused_rejection_before_any_owner_read_and_the_key_stays_unrecorded()
    {
        // Üretim U2-d (URT-D2), the rejection's twin of the approval test above: the preparer gets 422 before the
        // Settings read and before the lifecycle store runs (it would throw); nothing is recorded.
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        plan.RecordPreparer(Actor.ToString("D"));
        fixture.Store.Plans[plan.Id] = plan;
        var service = new ManufacturingCommandService(fixture.Store, fixture.Store, fixture.Store,
            new ManufacturingMassVerifier(fixture.Settings), fixture.Authority, fixture.CompanyContext, fixture.User,
            fixture.Correlation, new FixedTime(), manufacturingTolerances: fixture.Settings,
            planLifecycle: new ThrowingLifecycleStore());

        foreach (var _ in new[] { 1, 2 })
        {
            var result = await service.RejectPlanAsync(plan.Id, new RejectPlanRequestV1(plan.Version, "Uygun değil"),
                "key-1", "manufacturing.plans.approve", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanSelfApproval, false),
                (result.Status, result.Code, result.IsReplay));
        }

        Assert.All(fixture.Calls, call => Assert.Equal("authority", call));
        Assert.Empty(fixture.Store.Commands);
        Assert.Empty(fixture.Store.Writes);
        Assert.Equal((PlanStatus.Draft, 1L), (plan.Status, plan.Version));
    }

    [Fact]
    public async Task A_draft_plan_is_refused_approval_with_503_before_any_inventory_read_when_the_allocation_port_is_absent()
    {
        // TAKIP-U3a (#1004): no allocation port means the plan's inputs cannot be allocated with the approval, so it
        // refuses (503) before Inventory is read and before the store runs instead of approving unallocated.
        var fixture = new Fixture(withPlanAllocations: false);
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        plan.RecordPreparer(OtherActor.ToString("D"));
        fixture.Store.Plans[plan.Id] = plan;
        var version = plan.Version;

        var result = await fixture.Service.ApprovePlanAsync(plan.Id, new ApprovePlanRequestV1(version), "key-1",
            "manufacturing.plans.approve", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingPlanAllocationCodesV1.Incomplete),
            (result.Status, result.Code));
        Assert.All(fixture.Calls, call => Assert.Equal("authority", call));
        Assert.Equal((PlanStatus.Draft, version), (plan.Status, plan.Version));
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task Without_the_allocation_port_only_a_plan_the_stored_state_refuses_for_good_reaches_the_store()
    {
        // TAKIP-U3a P3-1: a missing plan or an older stored version could still become the requested draft before the
        // store's write, so without the port it answers 503 and the store never runs. A newer stored version, or the
        // requested version in a non-draft status, is refused by the store (this fake store refuses every approval).
        var fixture = new Fixture(withPlanAllocations: false);
        var older = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        older.RecordPreparer(OtherActor.ToString("D"));
        fixture.Store.Plans[older.Id] = older;

        foreach (var (planId, expectedVersion) in new[] { (Guid.NewGuid(), 1L), (older.Id, older.Version + 1) })
        {
            var result = await fixture.Service.ApprovePlanAsync(planId, new ApprovePlanRequestV1(expectedVersion),
                $"key-{planId:N}", "manufacturing.plans.approve", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingPlanAllocationCodesV1.Incomplete),
                (result.Status, result.Code));
        }

        Assert.Equal((PlanStatus.Draft, 1L), (older.Status, older.Version));
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);

        var approved = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        approved.RecordPreparer(OtherActor.ToString("D"));
        approved = approved.ApprovedOrStored(Guid.NewGuid(), new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));
        fixture.Store.Plans[approved.Id] = approved;
        foreach (var expectedVersion in new[] { approved.Version - 1, approved.Version })
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => fixture.Service.ApprovePlanAsync(approved.Id,
                new ApprovePlanRequestV1(expectedVersion), $"key-approved-{expectedVersion}",
                "manufacturing.plans.approve", CancellationToken.None));
        }
    }

    [Fact]
    public async Task An_approved_plan_is_refused_cancellation_with_503_when_the_allocation_port_is_absent()
    {
        // TAKIP-U3a (#1004): no allocation port means nothing can release what the approved plan holds, so the
        // cancellation refuses (503) before the lifecycle store runs (it would throw) instead of failing open.
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        plan.RecordPreparer(OtherActor.ToString("D"));
        plan = plan.ApprovedOrStored(Guid.NewGuid(), new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));
        fixture.Store.Plans[plan.Id] = plan;
        var version = plan.Version;
        var service = new ManufacturingCommandService(fixture.Store, fixture.Store, fixture.Store,
            new ManufacturingMassVerifier(fixture.Settings), fixture.Authority, fixture.CompanyContext, fixture.User,
            fixture.Correlation, new FixedTime(), manufacturingTolerances: fixture.Settings,
            planLifecycle: new ThrowingLifecycleStore());

        var result = await service.CancelPlanAsync(plan.Id, new CancelPlanRequestV1(version, "Vazgecildi"), "key-1",
            "manufacturing.plans.cancel", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingPlanAllocationCodesV1.Incomplete),
            (result.Status, result.Code));
        Assert.Equal((PlanStatus.Approved, version), (plan.Status, plan.Version));
    }

    private static readonly Guid SalesOrder = Guid.Parse("50000000-0000-0000-0000-00000000a001");
    private static readonly Guid SalesOrderLine = Guid.Parse("50000000-0000-0000-0000-00000000a002");
    private static readonly Guid SalesProduct = Guid.Parse("50000000-0000-0000-0000-00000000a003");

    private static (Fixture Fixture, ProductionPlan Plan, SalesOrderLinePort Lines, ManufacturingCommandService Service)
        SalesOrderLinkCase(bool withLinkStore = true, bool withLinePort = true)
    {
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        fixture.Store.Plans[plan.Id] = plan;
        var lines = new SalesOrderLinePort(fixture.Calls);
        var service = new ManufacturingCommandService(fixture.Store, fixture.Store, fixture.Store,
            new ManufacturingMassVerifier(fixture.Settings), fixture.Authority, fixture.CompanyContext, fixture.User,
            fixture.Correlation, new FixedTime(), manufacturingTolerances: fixture.Settings,
            planSalesOrderLinks: withLinkStore ? fixture.Store : null, salesOrderLines: withLinePort ? lines : null);
        return (fixture, plan, lines, service);
    }

    private static ChangePlanSalesOrderLinkRequestV1 LinkRequest(long linkRevision = 0) =>
        new(1, linkRevision, SalesOrder, SalesOrderLine);

    [Fact]
    public async Task A_plan_is_linked_to_an_approved_sales_order_line_once_and_the_key_replays_the_answer()
    {
        // Üretim U2-b / API-16: the line Sales answered is stored with the actor and the clock; the plan's version stays,
        // its link revision moves; the same key answers the stored view without asking Sales or writing again.
        var (fixture, plan, lines, service) = SalesOrderLinkCase();

        var first = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);
        var replay = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, false), (first.Status, first.IsReplay));
        Assert.Equal((ManufacturingApiStatus.Ok, true), (replay.Status, replay.IsReplay));
        var view = Assert.IsType<PlanViewV1>(first.Resource);
        Assert.Equal((1L, 1L), (view.Version, view.SalesOrderLinkRevision));
        var link = Assert.IsType<PlanSalesOrderLinkViewV1>(view.SalesOrderLink);
        Assert.Equal((SalesOrder, SalesOrderLine, Party, PartyAccount, SalesProduct, 4, Actor.ToString("D"), At),
            (link.SalesOrderId, link.SalesOrderLineId, link.CustomerPartyId, link.CustomerAccountId, link.ProductId,
                link.LineRevision, link.LinkedBy, link.LinkedAtUtc));
        Assert.Equal(2, lines.Asked); // URT-D113: once before the save and once more under the line lock.
        Assert.Single(fixture.Store.Writes);
        Assert.Single(fixture.Store.Commands);
        Assert.Equal((1L, 1L), (plan.Version, plan.SalesOrderLinkRevision));
    }

    [Fact]
    public async Task A_link_is_removed_without_asking_sales_and_a_stale_link_revision_is_409()
    {
        var (fixture, plan, lines, service) = SalesOrderLinkCase();
        await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1", "manufacturing.plans.write",
            CancellationToken.None);

        var stale = await service.ChangePlanSalesOrderLinkAsync(plan.Id, new(1, 0, null, null), "key-2",
            "manufacturing.plans.write", CancellationToken.None);
        var removed = await service.ChangePlanSalesOrderLinkAsync(plan.Id, new(1, 1, null, null), "key-3",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.PlanSalesOrderLinkChanged),
            (stale.Status, stale.Code));
        Assert.Equal(ManufacturingApiStatus.Ok, removed.Status);
        Assert.Null(removed.Resource!.SalesOrderLink);
        Assert.Equal(2L, removed.Resource.SalesOrderLinkRevision);
        Assert.Equal(2, lines.Asked); // URT-D113: once before the save and once more under the line lock.
        Assert.Equal(2, fixture.Store.Writes.Count);
        Assert.Null(plan.SalesOrderLink);
    }

    [Theory]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.NotApproved, ManufacturingApiStatus.Unprocessable,
        ManufacturingRuleCodes.PlanSalesOrderLineNotApproved)]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.NotFound, ManufacturingApiStatus.Unprocessable,
        ManufacturingRuleCodes.PlanSalesOrderLineNotFound)]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.Unavailable, ManufacturingApiStatus.Unavailable,
        ManufacturingRuleCodes.PlanSalesOrderLineUnavailable)]
    public async Task A_line_sales_does_not_answer_as_approved_links_nothing_and_records_no_key(
        ManufacturingSalesOrderLineOutcomeV1 outcome, ManufacturingApiStatus status, string code)
    {
        var (fixture, plan, lines, service) = SalesOrderLinkCase();
        lines.Outcome = outcome;

        var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((status, code), (result.Status, result.Code));
        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
        Assert.Equal(0L, plan.SalesOrderLinkRevision);
    }

    /// <summary>URT-D113: what Sales answers under the line's lock decides, not the answer read before it.</summary>
    [Theory]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.NotApproved, ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanSalesOrderLineNotApproved)]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.NotFound, ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanSalesOrderLineNotFound)]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.Unavailable, ManufacturingApiStatus.Unavailable, ManufacturingRuleCodes.PlanSalesOrderLineUnavailable)]
    [InlineData(ManufacturingSalesOrderLineOutcomeV1.Approved, ManufacturingApiStatus.Conflict, ManufacturingStoreCodes.ConcurrentChange)]
    public async Task A_line_that_changes_before_its_lock_is_taken_links_nothing(ManufacturingSalesOrderLineOutcomeV1 outcome, ManufacturingApiStatus status, string code)
    {
        var (fixture, plan, lines, service) = SalesOrderLinkCase();
        fixture.Store.BeforeLinkLock = () =>
        {
            lines.Outcome = outcome;
            lines.Answered = lines.Line with { LineRevision = lines.Line.LineRevision + 1 };
        };

        var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1", "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((status, code), (result.Status, result.Code));
        Assert.Empty(fixture.Store.Writes);
        Assert.Null(plan.SalesOrderLink);
    }

    [Fact]
    public async Task An_approved_answer_for_another_company_or_line_is_503_and_links_nothing()
    {
        var (fixture, plan, lines, service) = SalesOrderLinkCase();
        foreach (var answered in new[]
                 {
                     lines.Line with { CompanyId = Guid.NewGuid() },
                     lines.Line with { SalesOrderLineId = Guid.NewGuid() },
                     lines.Line with { CustomerPartyId = Guid.Empty },
                     lines.Line with { LineRevision = -1 },
                 })
        {
            lines.Answered = answered;
            var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
                "manufacturing.plans.write", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingRuleCodes.PlanSalesOrderLineUnavailable),
                (result.Status, result.Code));
        }

        Assert.Empty(fixture.Store.Writes);
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task Without_the_line_port_or_the_link_store_the_link_is_503()
    {
        var (_, noPortPlan, _, noPort) = SalesOrderLinkCase(withLinePort: false);
        var (_, noStorePlan, _, noStore) = SalesOrderLinkCase(withLinkStore: false);

        var withoutPort = await noPort.ChangePlanSalesOrderLinkAsync(noPortPlan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);
        var withoutStore = await noStore.ChangePlanSalesOrderLinkAsync(noStorePlan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingRuleCodes.PlanSalesOrderLineUnavailable),
            (withoutPort.Status, withoutPort.Code));
        Assert.Equal(ManufacturingApiStatus.Unavailable, withoutStore.Status);
        Assert.Equal(0L, noPortPlan.SalesOrderLinkRevision);
    }

    [Fact]
    public async Task A_closed_order_refuses_the_link_with_422()
    {
        var (fixture, plan, _, service) = SalesOrderLinkCase();
        fixture.Store.OrderClosed = true;

        var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanSalesOrderLinkOrderClosed),
            (result.Status, result.Code));
        Assert.Empty(fixture.Store.Commands);
    }

    [Fact]
    public async Task A_malformed_sales_order_link_request_is_400_before_any_read()
    {
        var (fixture, plan, lines, service) = SalesOrderLinkCase();
        var cases = new (ChangePlanSalesOrderLinkRequestV1? Request, string Field)[]
        {
            (null, "expectedVersion"),
            (new(0, 0, SalesOrder, SalesOrderLine), "expectedVersion"),
            (new(1, -1, SalesOrder, SalesOrderLine), "expectedLinkRevision"),
            (new(1, 0, SalesOrder, null), "salesOrderLineId"),
            (new(1, 0, null, SalesOrderLine), "salesOrderLineId"),
            (new(1, 0, Guid.Empty, SalesOrderLine), "salesOrderLineId"),
            (new(1, 0, SalesOrder, Guid.Empty), "salesOrderLineId"),
        };

        foreach (var (request, field) in cases)
        {
            var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, request, "key-1",
                "manufacturing.plans.write", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Invalid, field), (result.Status, result.Field));
        }

        Assert.Equal(0, lines.Asked);
        Assert.Empty(fixture.Calls);
        Assert.Empty(fixture.Store.Commands);
    }

    private static readonly DateOnly DueDay = new(2026, 12, 31);

    private static (Fixture Fixture, ProductionPlan Plan, ManufacturingCommandService Service) DueDateCase(
        bool withDueDateStore = true)
    {
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m))]);
        fixture.Store.Plans[plan.Id] = plan;
        var service = new ManufacturingCommandService(fixture.Store, fixture.Store, fixture.Store,
            new ManufacturingMassVerifier(fixture.Settings), fixture.Authority, fixture.CompanyContext, fixture.User,
            fixture.Correlation, new FixedTime(), manufacturingTolerances: fixture.Settings,
            planDueDates: withDueDateStore ? fixture.Store : null);
        return (fixture, plan, service);
    }

    [Fact]
    public async Task A_hand_entered_termin_is_stored_once_and_the_key_replays_the_answer()
    {
        // Üretim F-010a (URT-D29): the day the user typed is kept as it is; the plan's version stays, its termin revision
        // moves; the same key answers the stored view without writing again.
        var (fixture, plan, service) = DueDateCase();
        var request = new ChangePlanDueDateRequestV1(1, 0, DueDay);

        var first = await service.ChangePlanDueDateAsync(plan.Id, request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);
        var replay = await service.ChangePlanDueDateAsync(plan.Id, request, "key-1", "manufacturing.plans.write",
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, false), (first.Status, first.IsReplay));
        Assert.Equal((ManufacturingApiStatus.Ok, true), (replay.Status, replay.IsReplay));
        var view = Assert.IsType<PlanViewV1>(first.Resource);
        Assert.Equal((DueDay as DateOnly?, 1L, 1L), (view.RequestedDueDate, view.DueDateRevision, view.Version));
        Assert.Equal(view.RequestedDueDate, replay.Resource!.RequestedDueDate);
        Assert.Single(fixture.Store.Writes);
        Assert.Single(fixture.Store.Commands);
        Assert.Equal((1L, 1L), (plan.Version, plan.DueDateRevision));
    }

    [Fact]
    public async Task The_same_key_with_another_day_is_refused_and_writes_nothing_more()
    {
        var (fixture, plan, service) = DueDateCase();
        await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, DueDay), "key-1", "manufacturing.plans.write",
            CancellationToken.None);

        var other = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, DueDay.AddDays(1)), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingApiCodes.IdempotencyConflict),
            (other.Status, other.Code));
        Assert.Single(fixture.Store.Writes);
        Assert.Equal(DueDay, plan.RequestedDueDate);
    }

    [Fact]
    public async Task A_termin_is_removed_with_null_and_a_stale_termin_revision_is_409()
    {
        var (fixture, plan, service) = DueDateCase();
        await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, DueDay), "key-1", "manufacturing.plans.write",
            CancellationToken.None);

        var stale = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, null), "key-2",
            "manufacturing.plans.write", CancellationToken.None);
        var removed = await service.ChangePlanDueDateAsync(plan.Id, new(1, 1, null), "key-3",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.PlanDueDateChanged),
            (stale.Status, stale.Code));
        Assert.Equal(ManufacturingApiStatus.Ok, removed.Status);
        Assert.Null(removed.Resource!.RequestedDueDate);
        Assert.Equal(2L, removed.Resource.DueDateRevision);
        Assert.Equal(2, fixture.Store.Writes.Count);
        Assert.Null(plan.RequestedDueDate);
    }

    [Fact]
    public async Task A_closed_order_or_no_change_refuses_the_termin_with_422()
    {
        var (fixture, plan, service) = DueDateCase();

        var noChange = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, null), "key-1",
            "manufacturing.plans.write", CancellationToken.None);
        fixture.Store.OrderClosed = true;
        var closed = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, DueDay), "key-2",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanDueDateNoChange),
            (noChange.Status, noChange.Code));
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanDueDateOrderClosed),
            (closed.Status, closed.Code));
        Assert.Equal((null as DateOnly?, 0L), (plan.RequestedDueDate, plan.DueDateRevision));
    }

    [Fact]
    public async Task Without_the_termin_store_the_termin_is_503_and_nothing_changes()
    {
        var (_, plan, service) = DueDateCase(withDueDateStore: false);

        var result = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, DueDay), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Unavailable, result.Status);
        Assert.Equal(0L, plan.DueDateRevision);
    }

    [Fact]
    public async Task A_malformed_termin_request_is_400_before_any_read()
    {
        var (fixture, plan, service) = DueDateCase();
        var cases = new (ChangePlanDueDateRequestV1? Request, string Field)[]
        {
            (null, "expectedVersion"),
            (new(0, 0, DueDay), "expectedVersion"),
            (new(1, -1, DueDay), "expectedDueDateRevision"),
            (new(1, 0, DateOnly.MinValue), "requestedDueDate"),
        };

        foreach (var (request, field) in cases)
        {
            var result = await service.ChangePlanDueDateAsync(plan.Id, request, "key-1", "manufacturing.plans.write",
                CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Invalid, field), (result.Status, result.Field));
        }

        Assert.Empty(fixture.Calls);
        Assert.Empty(fixture.Store.Commands);
        Assert.Equal(0L, plan.DueDateRevision);
    }

    [Fact]
    public async Task A_plan_termin_before_the_Istanbul_business_day_is_422_and_nothing_changes()
    {
        // URT-D66 (1): the server's clock gives today's Istanbul business day (2026-09-18); the client sends no "today".
        var (fixture, plan, service) = DueDateCase();

        var past = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, new DateOnly(2026, 9, 17)), "key-1",
            "manufacturing.plans.write", CancellationToken.None);
        var today = await service.ChangePlanDueDateAsync(plan.Id, new(1, 0, new DateOnly(2026, 9, 18)), "key-2",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.DueDateInPast), (past.Status, past.Code));
        Assert.Equal(ManufacturingApiStatus.Ok, today.Status);
        Assert.Equal([new DateOnly(2026, 9, 18), new DateOnly(2026, 9, 18)], fixture.Store.BusinessDays);
        Assert.Single(fixture.Store.Writes);
    }

    private static (Fixture Fixture, ManufacturingCommandService Service) OrderDueDateCase(bool withOrderDueDateStore = true)
    {
        var fixture = new Fixture();
        var service = new ManufacturingCommandService(fixture.Store, fixture.Store, fixture.Store,
            new ManufacturingMassVerifier(fixture.Settings), fixture.Authority, fixture.CompanyContext, fixture.User,
            fixture.Correlation, new FixedTime(), manufacturingTolerances: fixture.Settings,
            orderDueDates: withOrderDueDateStore ? fixture.Store : null);
        return (fixture, service);
    }

    [Fact]
    public async Task An_order_termin_change_is_stored_once_and_the_key_replays_the_answer()
    {
        // URT-D66 (3)/(4): the order opens with the plan's termin; the change moves the order's termin revision only.
        var (fixture, service) = OrderDueDateCase();
        var order = await fixture.ApprovedOrderAsync();
        var version = order.Version;
        var request = new ChangeOrderDueDateRequestV1(0, DueDay.AddDays(10));

        var first = await service.ChangeOrderDueDateAsync(order.Id, request, "key-1", "manufacturing.orders.write",
            CancellationToken.None);
        var replay = await service.ChangeOrderDueDateAsync(order.Id, request, "key-1", "manufacturing.orders.write",
            CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Ok, false), (first.Status, first.IsReplay));
        Assert.Equal((ManufacturingApiStatus.Ok, true), (replay.Status, replay.IsReplay));
        var view = Assert.IsType<OrderViewV1>(first.Resource);
        Assert.Equal((DueDay.AddDays(10) as DateOnly?, 1L, DueDay as DateOnly?, true, version),
            (view.DueDate, view.DueDateRevision, view.PlanDueDate, view.DueDateDiffersFromPlan, view.Version));
        Assert.Equal(view.DueDate, replay.Resource!.DueDate);
        Assert.Single(fixture.Store.Writes);
        Assert.Single(fixture.Store.Commands);
        Assert.Equal((1L, version), (order.DueDateRevision, order.Version));
    }

    [Fact]
    public async Task A_stale_order_termin_revision_is_409_and_a_closed_order_no_change_or_past_day_is_422()
    {
        var (fixture, service) = OrderDueDateCase();
        var order = await fixture.ApprovedOrderAsync();

        var stale = await service.ChangeOrderDueDateAsync(order.Id, new(1, DueDay.AddDays(1)), "key-1",
            "manufacturing.orders.write", CancellationToken.None);
        var noChange = await service.ChangeOrderDueDateAsync(order.Id, new(0, DueDay), "key-2",
            "manufacturing.orders.write", CancellationToken.None);
        var past = await service.ChangeOrderDueDateAsync(order.Id, new(0, new DateOnly(2026, 9, 17)), "key-3",
            "manufacturing.orders.write", CancellationToken.None);
        var balanced = await fixture.BalancedOrderAsync();
        balanced.Close(balanced.Version, Actor, At);
        var closed = await service.ChangeOrderDueDateAsync(balanced.Id, new(0, DueDay.AddDays(1)), "key-4",
            "manufacturing.orders.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Conflict, ManufacturingRuleCodes.OrderDueDateChanged),
            (stale.Status, stale.Code));
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.OrderDueDateNoChange),
            (noChange.Status, noChange.Code));
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.DueDateInPast),
            (past.Status, past.Code));
        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.OrderDueDateOrderClosed),
            (closed.Status, closed.Code));
        Assert.Empty(fixture.Store.Writes);
        Assert.Equal((DueDay as DateOnly?, 0L), (order.DueDate, order.DueDateRevision));
    }

    [Fact]
    public async Task An_unknown_order_is_404_for_the_order_termin()
    {
        var (fixture, service) = OrderDueDateCase();

        var result = await service.ChangeOrderDueDateAsync(Guid.NewGuid(), new(0, DueDay), "key-1",
            "manufacturing.orders.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.NotFound, result.Status);
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task Without_the_order_termin_store_the_order_termin_is_503_and_nothing_changes()
    {
        var (fixture, service) = OrderDueDateCase(withOrderDueDateStore: false);
        var order = await fixture.ApprovedOrderAsync();

        var result = await service.ChangeOrderDueDateAsync(order.Id, new(0, DueDay.AddDays(1)), "key-1",
            "manufacturing.orders.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Unavailable, result.Status);
        Assert.Equal((DueDay as DateOnly?, 0L), (order.DueDate, order.DueDateRevision));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_malformed_order_termin_request_is_400_before_any_read()
    {
        var (fixture, service) = OrderDueDateCase();
        var order = await fixture.ApprovedOrderAsync();
        var cases = new (Guid OrderId, ChangeOrderDueDateRequestV1? Request, string Field)[]
        {
            (order.Id, null, "expectedDueDateRevision"),
            (Guid.Empty, new(0, DueDay.AddDays(1)), "expectedDueDateRevision"),
            (order.Id, new(-1, DueDay.AddDays(1)), "expectedDueDateRevision"),
            (order.Id, new(0, DateOnly.MinValue), "dueDate"),
        };

        foreach (var (orderId, request, field) in cases)
        {
            var result = await service.ChangeOrderDueDateAsync(orderId, request, "key-1", "manufacturing.orders.write",
                CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Invalid, field), (result.Status, result.Field));
        }

        Assert.Empty(fixture.Calls);
        Assert.Empty(fixture.Store.Commands);
        Assert.Equal(0L, order.DueDateRevision);
    }

    private static (Fixture Fixture, ProductionPlan Plan, SubcontractOrderPort Orders, ManufacturingCommandService Service)
        CustomerGoodsLinkCase(bool withOrderPort = true)
    {
        var fixture = new Fixture();
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(1000m), commercialContext:
                new PlanCommercialContextSnapshotV1(Party, PartyAccount, "party-v1", "account-v1"))]);
        fixture.Store.Plans[plan.Id] = plan;
        var orders = new SubcontractOrderPort(fixture.Calls);
        var service = new ManufacturingCommandService(fixture.Store, fixture.Store, fixture.Store,
            new ManufacturingMassVerifier(fixture.Settings), fixture.Authority, fixture.CompanyContext, fixture.User,
            fixture.Correlation, new FixedTime(), manufacturingTolerances: fixture.Settings,
            planSalesOrderLinks: fixture.Store, salesOrderLines: new SalesOrderLinePort(fixture.Calls),
            subcontractServiceOrders: withOrderPort ? orders : null);
        return (fixture, plan, orders, service);
    }

    [Fact]
    public async Task A_customer_goods_plan_links_to_its_customers_open_approved_subcontract_order_line()
    {
        // Üretim U5-b / API-36 (URT-D16, URT-D22): the plan's customer goods are processed under that customer's subcontract
        // service order; Sales is asked after the line, then the link is stored as for any plan.
        var (fixture, plan, orders, service) = CustomerGoodsLinkCase();

        var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.Equal(1, orders.Asked);
        Assert.Equal(SalesOrder, plan.SalesOrderLink!.SalesOrderId);
        Assert.Single(fixture.Store.Writes);
    }

    [Fact]
    public async Task A_plan_without_customer_goods_does_not_ask_for_a_subcontract_order()
    {
        var (fixture, plan, _, service) = SalesOrderLinkCase();

        var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal(ManufacturingApiStatus.Ok, result.Status);
        Assert.DoesNotContain("subcontract-order", fixture.Calls);
    }

    public static TheoryData<string> CustomerGoodsRefusals() =>
        ["normal-order", "not-found", "closed", "not-approved", "basis-unusable", "other-party", "other-account",
            "line-outside-basis"];

    [Theory]
    [MemberData(nameof(CustomerGoodsRefusals))]
    public async Task A_customer_goods_plan_is_not_linked_outside_its_customers_usable_subcontract_order(string variant)
    {
        var (fixture, plan, orders, service) = CustomerGoodsLinkCase();
        (orders.Outcome, orders.Answered) = variant switch
        {
            "normal-order" => (ManufacturingSubcontractServiceOrderOutcomeV1.NotSubcontractService, null),
            "not-found" => (ManufacturingSubcontractServiceOrderOutcomeV1.NotFound, null),
            "closed" => (ManufacturingSubcontractServiceOrderOutcomeV1.Found, orders.Order with { IsOpen = false }),
            "not-approved" => (ManufacturingSubcontractServiceOrderOutcomeV1.Found, orders.Order with { IsApproved = false }),
            "basis-unusable" => (ManufacturingSubcontractServiceOrderOutcomeV1.Found, orders.Order with { BasisUsable = false }),
            "other-party" => (ManufacturingSubcontractServiceOrderOutcomeV1.Found,
                orders.Order with { CustomerPartyId = Guid.NewGuid() }),
            "other-account" => (ManufacturingSubcontractServiceOrderOutcomeV1.Found,
                orders.Order with { CustomerAccountId = Guid.NewGuid() }),
            _ => (ManufacturingSubcontractServiceOrderOutcomeV1.Found, orders.Order with { BasisLineIds = [Guid.NewGuid()] }),
        };

        var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unprocessable, ManufacturingRuleCodes.PlanCustomerGoodsRequireSubcontractOrder),
            (result.Status, result.Code));
        Assert.Empty(fixture.Store.Writes);
        Assert.Null(plan.SalesOrderLink);
        Assert.Equal(0L, plan.SalesOrderLinkRevision);
    }

    [Fact]
    public async Task An_unreadable_or_foreign_subcontract_answer_or_a_missing_port_is_503_and_links_nothing()
    {
        var (fixture, plan, orders, service) = CustomerGoodsLinkCase();
        foreach (var (outcome, answered, throws) in new (ManufacturingSubcontractServiceOrderOutcomeV1,
                     ManufacturingSubcontractServiceOrderV1?, bool)[]
                 {
                     (ManufacturingSubcontractServiceOrderOutcomeV1.Unavailable, null, false),
                     (ManufacturingSubcontractServiceOrderOutcomeV1.Found, orders.Order with { CompanyId = Guid.NewGuid() }, false),
                     (ManufacturingSubcontractServiceOrderOutcomeV1.Found, orders.Order with { SalesOrderId = Guid.NewGuid() }, false),
                     ((ManufacturingSubcontractServiceOrderOutcomeV1)99, null, false),
                     (ManufacturingSubcontractServiceOrderOutcomeV1.Found, null, true),
                 })
        {
            (orders.Outcome, orders.Answered, orders.Throws) = (outcome, answered, throws);
            var result = await service.ChangePlanSalesOrderLinkAsync(plan.Id, LinkRequest(), "key-1",
                "manufacturing.plans.write", CancellationToken.None);
            Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingRuleCodes.PlanSalesOrderLineUnavailable),
                (result.Status, result.Code));
        }

        var (_, noPortPlan, _, noPort) = CustomerGoodsLinkCase(withOrderPort: false);
        var withoutPort = await noPort.ChangePlanSalesOrderLinkAsync(noPortPlan.Id, LinkRequest(), "key-1",
            "manufacturing.plans.write", CancellationToken.None);

        Assert.Equal((ManufacturingApiStatus.Unavailable, ManufacturingRuleCodes.PlanSalesOrderLineUnavailable),
            (withoutPort.Status, withoutPort.Code));
        Assert.Empty(fixture.Store.Writes);
        Assert.Null(plan.SalesOrderLink);
        Assert.Null(noPortPlan.SalesOrderLink);
    }

    private sealed class SubcontractOrderPort(List<string> calls) : IManufacturingSubcontractServiceOrderPortV1
    {
        public ManufacturingSubcontractServiceOrderV1 Order { get; } =
            new(Company, SalesOrder, Party, PartyAccount, true, true, true, [SalesOrderLine]);

        public ManufacturingSubcontractServiceOrderV1? Answered { get; set; }

        public ManufacturingSubcontractServiceOrderOutcomeV1 Outcome { get; set; } =
            ManufacturingSubcontractServiceOrderOutcomeV1.Found;

        public bool Throws { get; set; }

        public int Asked { get; private set; }

        public Task<ManufacturingSubcontractServiceOrderAnswerV1> GetAsync(Guid salesOrderId,
            CancellationToken cancellationToken = default)
        {
            Asked++;
            calls.Add("subcontract-order");
            if (Throws)
            {
                throw new InvalidOperationException("Satış okunamadı.");
            }

            return Task.FromResult(new ManufacturingSubcontractServiceOrderAnswerV1(Outcome,
                Outcome == ManufacturingSubcontractServiceOrderOutcomeV1.Found ? Answered ?? Order : Answered));
        }
    }

    private sealed class SalesOrderLinePort(List<string> calls) : IManufacturingSalesOrderLineReferencePortV1
    {
        public ManufacturingSalesOrderLineV1 Line { get; } =
            new(Company, SalesOrder, SalesOrderLine, Party, PartyAccount, SalesProduct, 4);

        public ManufacturingSalesOrderLineV1? Answered { get; set; }

        public ManufacturingSalesOrderLineOutcomeV1 Outcome { get; set; } = ManufacturingSalesOrderLineOutcomeV1.Approved;

        public int Asked { get; private set; }

        public Task<ManufacturingSalesOrderLineAnswerV1> GetApprovedLineAsync(Guid salesOrderId, Guid salesOrderLineId,
            CancellationToken cancellationToken = default)
        {
            Asked++;
            calls.Add("sales-order-line");
            return Task.FromResult(new ManufacturingSalesOrderLineAnswerV1(Outcome,
                Outcome == ManufacturingSalesOrderLineOutcomeV1.Approved ? Answered ?? Line : null));
        }
    }

    private sealed class ThrowingLifecycleStore : IManufacturingPlanLifecycleStore
    {
        public Task<ManufacturingApiResult<PlanViewV1>> ExecutePlanRejectionAsync(
            Func<CancellationToken, Task<ManufacturingApiResult<PlanViewV1>>> execute,
            Func<CancellationToken, Task> freshDecisionFence, CancellationToken cancellationToken = default) =>
            execute(cancellationToken);

        public Task<ProductionPlan> RejectPlanAsync(Guid planId, long expectedVersion, Guid rejectedByUserId,
            DateTimeOffset rejectedAt, string reason, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The preparer must be refused before the lifecycle store runs.");

        public Task<ProductionPlan> CancelPlanAsync(Guid planId, long expectedVersion, Guid cancelledByUserId,
            DateTimeOffset cancelledAt, string reason, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Not used.");
    }

    /// <summary>
    /// The allocation port as the host wraps the write: the delegate runs, and the release reason is recorded so a
    /// test sees that the order's closure released the plan's remainder.
    /// </summary>
    private sealed class PassThroughPlanAllocationPort : IManufacturingPlanAllocationPortV1
    {
        public List<(Guid PlanId, ManufacturingPlanAllocationReleaseReasonV1 Reason)> Releases { get; } = [];

        public List<Guid> ReleasedPlanWrites { get; } = [];

        public async Task<T> WriteReleasedPlanAsync<T>(Guid planId, Func<CancellationToken, Task<T>> write,
            ManufacturingCommandMetadata metadata, CancellationToken cancellationToken)
        {
            var written = await write(cancellationToken);
            ReleasedPlanWrites.Add(planId);
            return written;
        }

        public async Task<T> ApproveAndAllocateAsync<T>(Guid planId, IReadOnlyDictionary<Guid, long> labelVersions,
            Func<CancellationToken, Task<T>> approve, ManufacturingCommandMetadata metadata,
            Func<CancellationToken, Task> freshDecisionFence, CancellationToken cancellationToken)
        {
            await freshDecisionFence(cancellationToken);
            var result = await approve(cancellationToken);
            await freshDecisionFence(cancellationToken);
            return result;
        }

        public async Task<T> WriteAndReleaseAsync<T>(Guid planId, ManufacturingPlanAllocationReleaseReasonV1 reason,
            Func<CancellationToken, Task<T>> write, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken)
        {
            var written = await write(cancellationToken);
            Releases.Add((planId, reason));
            return written;
        }
    }

    [Fact]
    public async Task Paint_save_and_preview_require_actual_owner_references_but_replay_does_not_replace_the_stored_snapshot()
    {
        var source = new PaintSelectionPort();
        var fixture = new Fixture(paintSelections: source); fixture.WorkCenters.Kind = "Paint";
        var selection = new PlanPaintSelectionV1(Guid.NewGuid(), "12", "3", "synthetic-source:3", Guid.NewGuid(), Guid.NewGuid(), "4", "5");
        var request = Plan(LabelVersion) with { ProcessSpec = new(PaintSelection: selection) };
        var preview = await fixture.Service.PreviewPlanAsync(new(WorkCenter, request.Inputs, request.Target,
            ProcessSpec: request.ProcessSpec), ErpPermissions.ManufacturingPlansWrite, default);
        Assert.Equal(ManufacturingApiStatus.Ok, preview.Status); Assert.Empty(fixture.Store.Writes);
        var saved = await fixture.Service.SavePlanAsync(request, "paint-save", ErpPermissions.ManufacturingPlansWrite, default);
        Assert.Equal(ManufacturingApiStatus.Created, saved.Status); Assert.Equal(selection, saved.Resource!.ProcessSpec!.PaintSelection);
        var readsBeforeReplay = source.Reads; source.Outcome = ManufacturingPaintSelectionOutcomeV1.Unavailable;
        var replay = await fixture.Service.SavePlanAsync(request, "paint-save", ErpPermissions.ManufacturingPlansWrite, default);
        Assert.True(replay.IsReplay); Assert.Equal(readsBeforeReplay, source.Reads);
        Assert.Equal(selection, replay.Resource!.ProcessSpec!.PaintSelection);
        var unavailable = await fixture.Service.SavePlanAsync(request with { PlanId = Guid.NewGuid() }, "paint-unavailable", ErpPermissions.ManufacturingPlansWrite, default);
        Assert.Equal(ManufacturingApiStatus.Unavailable, unavailable.Status); Assert.Single(fixture.Store.Plans);
    }

    [Fact]
    public async Task Paint_free_text_is_not_a_product_membership_and_revoked_authority_after_owner_read_writes_nothing()
    {
        var source = new PaintSelectionPort(); var fixture = new Fixture(paintSelections: source); fixture.WorkCenters.Kind = "Paint";
        var freeText = Plan(LabelVersion) with { ProcessSpec = new(PaintDescription: "Sentetik boya / tedarikçi notu") };
        var refused = await fixture.Service.SavePlanAsync(freeText, "paint-free-text", ErpPermissions.ManufacturingPlansWrite, default);
        Assert.Equal(ManufacturingPaintCodesV1.Required, refused.Code); Assert.Empty(fixture.Store.Writes); Assert.Equal(0, source.Reads);
        source.DuringRead = () => fixture.Authority.Scope = PermissionScope.Denied;
        var selection = new PlanPaintSelectionV1(Guid.NewGuid(), "12", "3", "synthetic-source:3", Guid.NewGuid(), Guid.NewGuid(), "4", "5");
        var denied = await fixture.Service.SavePlanAsync(freeText with { ProcessSpec = new(PaintSelection: selection) },
            "paint-revoked", ErpPermissions.ManufacturingPlansWrite, default);
        Assert.Equal(ManufacturingApiStatus.Denied, denied.Status); Assert.Empty(fixture.Store.Writes);
    }

    private sealed class PaintSelectionPort : IManufacturingPaintSelectionSourceV1
    {
        public int Reads; public Action? DuringRead;
        public ManufacturingPaintSelectionOutcomeV1 Outcome = ManufacturingPaintSelectionOutcomeV1.Available;
        public Task<ManufacturingPaintSelectionAnswerV1> ValidateAsync(Guid companyId, PlanPaintSelectionV1 selection, CancellationToken cancellationToken)
        { Reads++; DuringRead?.Invoke(); return Task.FromResult(new ManufacturingPaintSelectionAnswerV1(Outcome, companyId,
            Outcome == ManufacturingPaintSelectionOutcomeV1.Available ? selection : null)); }
        public Task<ManufacturingPaintCatalogV1> ListAsync(Guid companyId, string? query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Fixture
    {
        public Fixture(bool withWorkCenters = true, bool withPlanAllocations = true, bool withOutputCorrections = true,
            IManufacturingPaintSelectionSourceV1? paintSelections = null,
            ISettingsManufacturingParameterProviderV1? manufacturingParameters = null, bool withProductPieces = true)
        {
            CompanyContext = new MutableCompanyContext(Company);
            var correlation = new CorrelationContext();
            correlation.Set("corr-1", null, "Web", null, null);
            Settings = new SettingsPort(Calls);
            Authority = new AuthorityPort(Calls) { Scope = Scope(companyWide: true, "PRODUCTION_OPERATOR") };
            ParentRolls = new ParentRollPort(Calls);
            WorkCenters = new WorkCenterPort(Calls);
            ProductSnapshots = new ProductSnapshotPort(Calls);
            PartyAccounts = new PartyAccountPort(Calls);
            InputIssues = new InputIssuePort(Store);
            ReturnOutputs = new ReturnOutputPort(Store);
            OutputCorrections = new OutputCorrectionPort(Store);
            Correlation = correlation;
            Service = new ManufacturingCommandService(Store, Store, Store, new ManufacturingMassVerifier(Settings), Authority,
                CompanyContext, User, correlation, new FixedTime(), ParentRolls, withWorkCenters ? WorkCenters : null,
                InputIssues, ReturnOutputs, manufacturingTolerances: Settings,
                planRevisions: Store,
                productTechnicalSnapshots: ProductSnapshots, partyAccounts: PartyAccounts,
                contextualParentRolls: ParentRolls, planAllocations: withPlanAllocations ? PlanAllocations : null,
                outputCorrections: withOutputCorrections ? OutputCorrections : null, paintSelections: paintSelections,
                manufacturingParameters: manufacturingParameters,
                productKilogramsPerPiece: withProductPieces ? ProductPieces : null);
        }

        /// <summary>AK-7: the Product owner's theoretical kg per piece; by default the piece unit is not on the card.</summary>
        public ProductPiecePort ProductPieces { get; } = new();

        public List<string> Calls { get; } = [];

        public PassThroughPlanAllocationPort PlanAllocations { get; } = new();

        public CorrelationContext Correlation { get; }

        public MutableCompanyContext CompanyContext { get; }

        public FakeStore Store { get; } = new();

        public SettingsPort Settings { get; }

        public AuthorityPort Authority { get; }

        public ParentRollPort ParentRolls { get; }

        public WorkCenterPort WorkCenters { get; }

        public ProductSnapshotPort ProductSnapshots { get; }

        public PartyAccountPort PartyAccounts { get; }

        public InputIssuePort InputIssues { get; }

        public ReturnOutputPort ReturnOutputs { get; }

        public OutputCorrectionPort OutputCorrections { get; }

        public User User { get; } = new();

        public ManufacturingCommandService Service { get; }

        /// <summary>An order whose one roll accounts for everything issued: the close's own condition (MFG-4).</summary>
        public async Task<ProductionOrder> BalancedOrderAsync()
        {
            var order = await ApprovedOrderAsync();
            order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(100m), At);
            order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.GoodProduct, new Kilograms(100m), At);
            return order;
        }

        public async Task<ProductionOrder> FireOrderAsync()
        {
            var order = await ApprovedOrderAsync();
            order.IssueInput(order.Version, Guid.NewGuid(), Roll, new Kilograms(100m), At);
            order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.GoodProduct,
                new Kilograms(90m), At);
            order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.ProcessLoss,
                new Kilograms(10m), At);
            return order;
        }

        public async Task<ProductionOrder> ApprovedOrderAsync()
        {
            var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
                [new PlannedInput(Roll, new Kilograms(1000m))]);
            plan = plan.ApprovedOrStored(Actor, At);
            var order = ProductionOrder.FromApprovedPlan(Guid.NewGuid(), plan);
            Store.Orders[order.Id] = order;
            await Task.CompletedTask;
            return order;
        }
    }

    private sealed class InputIssuePort(FakeStore store) : IManufacturingInventoryInputIssuePortV1
    {
        public List<ManufacturingInventoryInputIssuePortCommandV1> Commands { get; } = [];

        /// <summary>Inventory's refusal of the issue, thrown before anything is written (SAT-D318 tests).</summary>
        public Func<ManufacturingCommandMetadata, Exception>? Refusal { get; set; }

        public Task<ManufacturingInventoryInputIssuePortResultV1> IssueAsync(
            ManufacturingInventoryInputIssuePortCommandV1 command,
            ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken)
        {
            Commands.Add(command);
            if (Refusal is { } refusal)
            {
                throw refusal(metadata);
            }

            var order = store.Orders[command.OrderId];
            order.IssueInput(command.ExpectedOrderVersion, command.IssueId, command.ParentLabelId,
                command.Quantity, command.OccurredAtUtc);
            Complete(store, metadata, order);
            return Task.FromResult(new ManufacturingInventoryInputIssuePortResultV1(
                order.Version,
                8,
                new ManufacturingInventoryPositionSnapshotV1(
                    "Company", Company, "Company", Company, Guid.NewGuid()),
                false));
        }
    }

    private sealed class ReturnOutputPort(FakeStore store) : IManufacturingInventoryReturnOutputPortV1
    {
        public Exception? Exception { get; set; }

        public List<ManufacturingInventoryInputReturnPortCommandV1> Returns { get; } = [];

        public List<ManufacturingInventoryOutputPortCommandV1> Outputs { get; } = [];

        public Task<ManufacturingInventoryInputReturnPortResultV1> ReturnAsync(
            ManufacturingInventoryInputReturnPortCommandV1 command,
            ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken)
        {
            ThrowIfConfigured();
            Returns.Add(command);
            var order = store.Orders[command.OrderId];
            order.ReturnUnusedInput(command.ExpectedOrderVersion, command.ReturnId, command.ParentLabelId,
                command.Quantity, command.OccurredAtUtc);
            Complete(store, metadata, order);
            return Task.FromResult(new ManufacturingInventoryInputReturnPortResultV1(
                order.Version, command.ExpectedParentLabelVersion + 1, false));
        }

        public Task<ManufacturingInventoryOutputPortResultV1> DeclareOutputAsync(
            ManufacturingInventoryOutputPortCommandV1 command,
            ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken)
        {
            ThrowIfConfigured();
            Outputs.Add(command);
            var order = store.Orders[command.OrderId];
            order.DeclareOutput(command.ExpectedOrderVersion, command.OutputId, command.ParentLabelId,
                command.OutputClass, command.Quantity, command.OccurredAtUtc, command.OutputLine, command.Pieces, command.WidthMm);
            Complete(store, metadata, order);
            return Task.FromResult(new ManufacturingInventoryOutputPortResultV1(
                order.Version, command.ExpectedParentLabelVersion + 1, 1, false));
        }

        public (int Index, Exception Refusal)? RefusedRow { get; set; }

        public Task<bool> DeclareOutputsAsync(IReadOnlyList<ManufacturingInventoryOutputPortCommandV1> commands,
            ManufacturingCommandMetadata metadata, CancellationToken cancellationToken)
        {
            if (RefusedRow is { } refused) throw new ManufacturingInventoryOutputRowRefusedException(refused.Index, refused.Refusal);
            var order = store.Orders[commands[0].OrderId];
            foreach (var command in commands)
            {
                Outputs.Add(command);
                order.DeclareOutput(command.ExpectedOrderVersion, command.OutputId, command.ParentLabelId,
                    command.OutputClass, command.Quantity, command.OccurredAtUtc, command.OutputLine, command.Pieces, command.WidthMm);
            }

            Complete(store, metadata, order);
            return Task.FromResult(false);
        }

        private void ThrowIfConfigured()
        {
            if (Exception is { } exception)
            {
                throw exception;
            }
        }
    }

    private static void Complete(FakeStore store, ManufacturingCommandMetadata metadata, ProductionOrder order)
    {
        if (metadata.Completion is not { } completion)
        {
            return;
        }

        var record = completion(order);
        store.Commands.Add((record.CommandName, record.IdempotencyKeyHash), record);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => At;
    }

    private static string TestSha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static PlanViewV1 LegacyPlanView(Guid planId, long version) => new(
        planId,
        Company,
        WorkCenter,
        ManufacturingProcess.Slitting.ToString(),
        "Draft",
        version,
        [new PlannedInputViewV1(Roll, "10")],
        null,
        null,
        null);

    private static void SeedLegacyPlanReplay(Fixture fixture, string commandName, string key, object canonical,
        ManufacturingApiStatus status, PlanViewV1 view)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var keyHash = TestSha256(key);
        var requestHash = TestSha256(commandName + "|" + JsonSerializer.Serialize(canonical, json));
        var result = new ManufacturingApiResult<PlanViewV1>(status, view, false, null);
        var legacyResultJson = JsonSerializer.Serialize(result, json)
            .Replace(",\"commercialContext\":null", string.Empty, StringComparison.Ordinal);
        fixture.Store.Commands.Add((commandName, keyHash), new ManufacturingCommandRecord(
            commandName,
            keyHash,
            Actor.ToString("D"),
            requestHash,
            legacyResultJson,
            "corr-legacy"));
    }

    private sealed class MutableCompanyContext(Guid companyId) : ICompanyContext
    {
        private Guid _companyId = companyId;

        public bool IsResolved => _companyId != Guid.Empty;

        public Guid CompanyId => IsResolved
            ? _companyId
            : throw new InvalidOperationException("Şirket bağlamı henüz belirlenmedi.");

        public void Set(Guid newCompanyId)
        {
            if (newCompanyId == Guid.Empty)
            {
                throw new ArgumentException("Şirket kimliği boş olamaz.", nameof(newCompanyId));
            }

            if (_companyId != newCompanyId)
            {
                throw new InvalidOperationException("Bir istek içinde şirket bağlamı değiştirilemez.");
            }
        }

        public void SwitchForTest(Guid newCompanyId) => _companyId = newCompanyId;
    }

    private sealed class User : ICurrentUser
    {
        public HashSet<Guid> Companies { get; } = [Company];

        public Guid ActorId { get; set; } = Actor;

        public bool IsAuthenticated => true;

        public string? UserId => ActorId.ToString("D");

        public IReadOnlySet<Guid> AllowedCompanyIds => Companies;

        public bool CanAccessCompany(Guid companyId) => Companies.Contains(companyId);
    }

    private sealed class AuthorityPort(List<string> calls) : IErpAuthorityRevalidationService
    {
        public PermissionScope Scope { get; set; } = PermissionScope.Denied;

        public int Asked { get; private set; }

        public (string Permission, Guid Company) LastAsked { get; private set; }

        public List<string> Permissions { get; } = [];

        public Queue<PermissionScope> Scopes { get; } = new();

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Asked++;
            calls.Add("authority");
            Permissions.Add(permission);
            LastAsked = (permission, companyId);
            return Task.FromResult(Scopes.TryDequeue(out var scope) ? scope : Scope);
        }
    }

    private sealed class ParentRollPort(List<string> calls)
        : IInventoryParentRollValidationV1, IInventoryContextualParentRollReferencesV1
    {
        public string PhysicalKg { get; set; } = "10000";
        public string? UnblockedPhysicalKg { get; set; }
        public string BlockedPhysicalKg { get; set; } = "0";

        public int Asked { get; private set; }

        public Exception? Exception { get; set; }

        public Action? AfterRead { get; set; }

        public List<InventoryParentRollSelectionV1> Selections { get; } = [];

        public List<InventoryContextualParentRollSelectionV1> ContextualSelections { get; } = [];

        public Task<InventoryParentRollReferenceV1> ValidateAsync(InventoryParentRollSelectionV1 selection,
            CancellationToken cancellationToken = default)
        {
            Asked++;
            calls.Add("parent-roll");
            Selections.Add(selection);
            AfterRead?.Invoke();
            if (Exception is { } exception)
            {
                throw exception;
            }

            return Task.FromResult(new InventoryParentRollReferenceV1(
                Company, selection.LabelId, selection.ExpectedLabelVersion, "LBL-1", Guid.NewGuid(),
                new InventoryLotV1(Guid.NewGuid(), null, null), null, null, "Complete", [], [],
                PhysicalKg, UnblockedPhysicalKg ?? PhysicalKg, BlockedPhysicalKg, [],
                DraftSelectable: true, DraftRefusalCode: null, ProductionUseRequiresRevalidation: true)
            { ProductVersion = AcceptedProductFixtureVersion });
        }

        public Task<InventoryParentRollCandidatesV1> SearchAsync(InventoryContextualParentRollQueryV1 query,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        Task<InventoryParentRollReferenceV1> IInventoryContextualParentRollReferencesV1.ValidateAsync(
            InventoryContextualParentRollSelectionV1 selection, CancellationToken cancellationToken)
        {
            calls.Add("parent-roll-context");
            ContextualSelections.Add(selection);
            AfterRead?.Invoke();
            if (Exception is { } exception)
            {
                throw exception;
            }

            return Task.FromResult(new InventoryParentRollReferenceV1(
                Company, selection.LabelId, selection.ExpectedLabelVersion, "LBL-1", Guid.NewGuid(),
                new InventoryLotV1(Guid.NewGuid(), null, null), null, null, "Complete", [], [],
                PhysicalKg, UnblockedPhysicalKg ?? PhysicalKg, BlockedPhysicalKg, [],
                DraftSelectable: true, DraftRefusalCode: null, ProductionUseRequiresRevalidation: true)
            { ProductVersion = AcceptedProductFixtureVersion });
        }
    }

    private sealed class PartyAccountPort(List<string> calls) : ICounterpartyManufacturingPartyAccountSourceV1
    {
        public CounterpartyManufacturingPartyAccountOutcomeV1 Outcome { get; set; } =
            CounterpartyManufacturingPartyAccountOutcomeV1.Found;

        public CounterpartyManufacturingPartyAccountV1? Account { get; set; }

        public Action? AfterRead { get; set; }

        public List<(Guid PartyId, Guid AccountId)> Selections { get; } = [];

        public Task<CounterpartyManufacturingPartyAccountSearchAnswerV1> SearchAuthorizedAsync(
            CounterpartyManufacturingPartyAccountSearchV1 query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CounterpartyManufacturingPartyAccountAnswerV1> GetAuthorizedAsync(Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken = default)
        {
            calls.Add("party-account");
            Selections.Add((partyId, companyAccountId));
            var answer = new CounterpartyManufacturingPartyAccountAnswerV1(Outcome,
                Account ?? new CounterpartyManufacturingPartyAccountV1(
                    partyId, companyAccountId, Company, true, true, true, false, "party-v1", "account-v1"));
            AfterRead?.Invoke();
            return Task.FromResult(answer);
        }
    }

    private sealed class WorkCenterPort(List<string> calls) : IOrganizationWorkCenterPlanningReferenceV1
    {
        public string Kind { get; set; } = "Slitting";
        public Guid ReturnedId { get; set; } = WorkCenter;
        public bool Missing { get; set; }
        public Exception? Exception { get; set; }
        public Action? AfterRead { get; set; }
        public List<(Guid CompanyId, Guid WorkCenterId)> Requests { get; } = [];

        public Task<OrganizationWorkCenterPlanningReferenceV1?> ReadAsync(
            Guid companyId,
            Guid workCenterId,
            CancellationToken cancellationToken = default)
        {
            calls.Add("work-center");
            Requests.Add((companyId, workCenterId));
            AfterRead?.Invoke();
            if (Exception is { } exception)
            {
                throw exception;
            }

            return Task.FromResult(Missing
                ? null
                : new OrganizationWorkCenterPlanningReferenceV1(ReturnedId, Kind));
        }
    }

    private sealed class ProductSnapshotPort(List<string> calls) : IProductManufacturingTechnicalSnapshotV1
    {
        public int Asked { get; private set; }

        public decimal ThicknessMm { get; set; } = 2m;

        public Exception? Exception { get; set; }

        public Action? AfterRead { get; set; }

        public IReadOnlyList<ProductFieldError> Errors { get; set; } = [];

        public Task<ProductManufacturingTechnicalSnapshotResultV1> ReadAsync(
            ProductManufacturingTechnicalSnapshotSelectionV1 selection, CancellationToken cancellationToken)
        {
            Asked++;
            calls.Add("product");
            AfterRead?.Invoke();
            if (Exception is { } exception)
            {
                throw exception;
            }

            var snapshot = Errors.Count == 0
                ? new ProductManufacturingTechnicalSnapshotV1(
                    selection.ProductId,
                    selection.ExpectedProductVersion,
                    new ProductManufacturingFamilyRevisionV1(Guid.Parse("f1000000-0000-0000-0000-000000000001"),
                        "COIL", "family-r1"),
                    new ProductManufacturingTemplateRevisionV1(Guid.Parse("f2000000-0000-0000-0000-000000000002"),
                        "3", "COIL-SHEET", "template-r3"),
                    ThicknessMm,
                    1500m,
                    new ProductManufacturingKilogramUnitV1(Company, SettingsUnitIdentitiesV1.Kilogram, "kg",
                        Guid.Parse("4a790fdc-2a6b-5126-835f-d3a13d28b71c"), "1"),
                    selection.EffectiveOn)
                : null;
            return Task.FromResult(new ProductManufacturingTechnicalSnapshotResultV1(snapshot, Errors));
        }
    }

    private sealed class SettingsPort(List<string> calls) : ISettingsPrerequisiteProvider,
        ISettingsManufacturingToleranceProviderV1
    {
        public string? Refusal { get; set; }

        public int Asked { get; private set; }

        public List<DateOnly> Days { get; } = [];

        public string? ToleranceRefusal { get; set; }

        public int ToleranceAsked { get; private set; }

        public ManufacturingToleranceProfileV1 Tolerance { get; set; } = new(
            Company, SettingsManufacturingProcessesV1.Slitting,
            new ProfileVersionV1(Guid.Parse("4a790fdc-2a6b-5126-835f-d3a13d28b71d"), 1),
            0m, true, new DateOnly(2026, 9, 1), null);

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default)
        {
            Asked++;
            Days.Add(effectiveOn);
            if (!calls.Contains("settings"))
            {
                calls.Add("settings");
            }

            if (Refusal is { } code)
            {
                throw new SettingsPrerequisiteException(code);
            }

            return Task.FromResult(new UnitProfileV1(Company, SettingsUnitIdentitiesV1.Kilogram, "kg", "mass", true,
                new ProfileVersionV1(Guid.Parse("4a790fdc-2a6b-5126-835f-d3a13d28b71c"), 1), 3, true,
                new DateOnly(2026, 9, 18), null));
        }

        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ManufacturingToleranceProfileV1> GetManufacturingToleranceAsync(
            string process, DateOnly effectiveOn, CancellationToken cancellationToken = default)
        {
            ToleranceAsked++;
            calls.Add("tolerance");
            if (ToleranceRefusal is { } code)
            {
                throw new SettingsPrerequisiteException(code);
            }

            return Task.FromResult(Tolerance);
        }
    }

    /// <summary>An in-memory store with the store's contract: the company's records, the domain's rules.</summary>
    private sealed class FakeStore : IManufacturingPlanStore, IManufacturingPlanRevisionStore,
        IManufacturingOrderStore, IManufacturingCommandLog, IManufacturingPlanSalesOrderLinkStore,
        IManufacturingPlanDueDateStore, IManufacturingOrderDueDateStore
    {
        /// <summary>Whether the plan's order is closed when the sales order link changes (U2-b).</summary>
        public bool OrderClosed { get; set; }

        /// <summary>What happens to the sales order between the first read and the lock (URT-D113).</summary>
        public Action? BeforeLinkLock { get; set; }

        public async Task<ProductionPlan> ChangeSalesOrderLinkAsync(Guid planId, long expectedVersion,
            long expectedLinkRevision, PlanSalesOrderLink? link, ManufacturingCommandMetadata metadata,
            Func<CancellationToken, Task>? requireLineStillApproved = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal(link is null, requireLineStillApproved is null);
            BeforeLinkLock?.Invoke();
            if (requireLineStillApproved is not null) await requireLineStillApproved(cancellationToken);
            Guard();
            OnWrite?.Invoke(metadata);
            var plan = Plans.GetValueOrDefault(planId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.PlanNotFound, "yok");
            plan.ChangeSalesOrderLink(expectedVersion, expectedLinkRevision, link, OrderClosed);
            Complete(metadata, plan);
            Writes.Add(metadata);
            return plan;
        }

        public Task<ProductionPlan> ChangeDueDateAsync(Guid planId, long expectedVersion, long expectedDueDateRevision,
            DateOnly? dueDate, DateOnly businessToday, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var plan = Plans.GetValueOrDefault(planId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.PlanNotFound, "yok");
            BusinessDays.Add(businessToday);
            plan.ChangeDueDate(expectedVersion, expectedDueDateRevision, dueDate, OrderClosed, businessToday);
            Complete(metadata, plan);
            Writes.Add(metadata);
            return Task.FromResult(plan);
        }

        /// <summary>The business days the service handed to the termin writes (URT-D66 (1)).</summary>
        public List<DateOnly> BusinessDays { get; } = [];

        public Task<ProductionOrder> ChangeOrderDueDateAsync(Guid orderId, long expectedDueDateRevision, DateOnly dueDate,
            DateOnly businessToday, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var order = Orders.GetValueOrDefault(orderId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.OrderNotFound, "yok");
            BusinessDays.Add(businessToday);
            order.ChangeDueDate(expectedDueDateRevision, dueDate, businessToday);
            Complete(metadata, order);
            Writes.Add(metadata);
            return Task.FromResult(order);
        }

        public Dictionary<(string Command, string KeyHash), ManufacturingCommandRecord> Commands { get; } = [];

        /// <summary>Runs when a write starts: another attempt of the same key committing meanwhile.</summary>
        public Action<ManufacturingCommandMetadata>? OnWrite { get; set; }

        /// <summary>Runs after the policy-close read and before its persistence authority fence.</summary>
        public Action<ManufacturingCommandMetadata>? OnPolicyCloseRead { get; set; }

        /// <summary>Another attempt of the same key that commits first (ADR-011 §8).</summary>
        public Func<ManufacturingCommandMetadata, object, ManufacturingCommandRecord>? RaceWinner { get; set; }

        public Action<ManufacturingCommandRecord?>? AfterFindCommand { get; set; }

        public Action<ProductionPlan?>? AfterFindPlan { get; set; }

        public Action<IReadOnlyList<ManufacturingPlanRevision>?>? AfterListPlanRevisions { get; set; }

        public Action<ProductionOrder?>? AfterFindOrder { get; set; }

        public string? RecordCommandFault { get; set; }

        public Task<ManufacturingCommandRecord?> FindCommandAsync(string commandName, string idempotencyKeyHash,
            CancellationToken cancellationToken = default)
        {
            var stored = Commands.GetValueOrDefault((commandName, idempotencyKeyHash));
            AfterFindCommand?.Invoke(stored);
            return Task.FromResult(stored);
        }

        public int RecordCommandCalls { get; private set; }

        public Task RecordCommandAsync(ManufacturingCommandRecord record, CancellationToken cancellationToken = default)
        {
            RecordCommandCalls++;
            if (RecordCommandFault is { } fault)
            {
                throw new ManufacturingStoreException(fault, "sentetik komut kaydı reddi");
            }

            if (!Commands.TryAdd((record.CommandName, record.IdempotencyKeyHash), record))
            {
                throw new ManufacturingStoreException(ManufacturingStoreCodes.ConcurrentChange, "yarış");
            }

            return Task.CompletedTask;
        }

        /// <summary>The store's contract: the completion's record joins the business write, or a race loses it.</summary>
        private void Complete(ManufacturingCommandMetadata metadata, object result)
        {
            if (RaceWinner is { } winner)
            {
                var record = winner(metadata, result);
                Commands[(record.CommandName, record.IdempotencyKeyHash)] = record;
                throw new ManufacturingStoreException(ManufacturingStoreCodes.ConcurrentChange, "yarış");
            }

            if (metadata.Completion is { } completion)
            {
                var record = completion(result);
                Commands.Add((record.CommandName, record.IdempotencyKeyHash), record);
            }
        }

        public Dictionary<Guid, ProductionPlan> Plans { get; } = [];

        public Dictionary<Guid, IReadOnlyList<ManufacturingPlanRevision>> PlanRevisions { get; } = [];

        public Dictionary<Guid, ProductionOrder> Orders { get; } = [];

        public List<ManufacturingCommandMetadata> Writes { get; } = [];

        public List<Guid> PolicyDecisions { get; } = [];

        public List<Guid> AuditEvents { get; } = [];

        public string? Fail { get; set; }

        public Task<ManufacturingWriteOutcome> SavePlanAsync(ProductionPlan plan, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Guard();
            Complete(metadata, plan);
            Writes.Add(metadata);
            Plans[plan.Id] = plan;
            return Task.FromResult(ManufacturingWriteOutcome.Recorded);
        }

        public Task<ProductionPlan> ApprovePlanAsync(Guid planId, long expectedVersion, Guid approvedByUserId,
            DateTimeOffset approvedAt, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProductionPlan?> FindPlanAsync(Guid planId, CancellationToken cancellationToken = default)
        {
            var plan = Plans.GetValueOrDefault(planId);
            AfterFindPlan?.Invoke(plan);
            if (ReadFault is { } code)
            {
                throw new ManufacturingStoreException(code, "sentetik okuma reddi");
            }

            return Task.FromResult(plan);
        }

        public Task<ProductionPlan> RevisePlanAsync(Guid planId, long expectedVersion, Guid workCenterId,
            ManufacturingProcess workCenterProcess, IReadOnlyList<PlannedInput> inputs, ProductionTarget? target,
            string reason, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var plan = Plans.GetValueOrDefault(planId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.PlanNotFound, "yok");
            plan.Revise(expectedVersion, workCenterId, workCenterProcess, inputs, target);
            Complete(metadata, plan);
            Writes.Add(metadata);
            return Task.FromResult(plan);
        }

        public Task<IReadOnlyList<ManufacturingPlanRevision>?> ListPlanRevisionsAsync(Guid planId,
            CancellationToken cancellationToken = default)
        {
            var revisions = PlanRevisions.GetValueOrDefault(planId);
            AfterListPlanRevisions?.Invoke(revisions);
            return Task.FromResult(revisions);
        }

        public Task<ManufacturingWriteOutcome> CreateOrderAsync(Guid orderId, Guid planId, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ManufacturingWriteOutcome> IssueInputAsync(Guid orderId, long expectedVersion, Guid issueId,
            Guid parentRollId, Kilograms mass, DateTimeOffset issuedAt, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var order = Orders.GetValueOrDefault(orderId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.OrderNotFound, "yok");
            order.IssueInput(expectedVersion, issueId, parentRollId, mass, issuedAt);
            Complete(metadata, order);
            Writes.Add(metadata);
            return Task.FromResult(ManufacturingWriteOutcome.Recorded);
        }

        public Task<ManufacturingWriteOutcome> ReturnUnusedInputAsync(Guid orderId, long expectedVersion, Guid returnId,
            Guid parentRollId, Kilograms mass, DateTimeOffset returnedAt, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ManufacturingWriteOutcome> DeclareOutputAsync(Guid orderId, long expectedVersion, Guid outputId,
            Guid parentRollId, OutputClass outputClass, Kilograms mass, DateTimeOffset declaredAt,
            ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var order = Orders.GetValueOrDefault(orderId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.OrderNotFound, "yok");
            order.DeclareOutput(expectedVersion, outputId, parentRollId, outputClass, mass, declaredAt);
            Complete(metadata, order);
            Writes.Add(metadata);
            return Task.FromResult(ManufacturingWriteOutcome.Recorded);
        }

        public Task<ManufacturingWriteOutcome> RecordWorkInProgressAsync(Guid orderId, long expectedVersion, Guid measurementId,
            Guid parentRollId, Kilograms mass, DateTimeOffset measuredAt, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CloseOrderAsync(Guid orderId, long expectedVersion, Guid closedByUserId, DateTimeOffset closedAt,
            ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var order = Orders.GetValueOrDefault(orderId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.OrderNotFound, "yok");
            // The domain decides, as the real store does; nothing below runs for a refused close.
            order.Close(expectedVersion, closedByUserId, closedAt);
            Complete(metadata, order);
            Writes.Add(metadata);
            return Task.CompletedTask;
        }

        public async Task CloseOrderWithPolicyAsync(Guid orderId, long expectedVersion, Guid closedByUserId,
            DateTimeOffset closedAt, ClosureTolerancePolicySnapshotV1 policy,
            ClosureExceptionApprovalV1? exceptionApproval,
            ManufacturingPersistenceAuthorityFenceV1 persistenceAuthority, ManufacturingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Guard();
            OnWrite?.Invoke(metadata);
            var order = Orders.GetValueOrDefault(orderId)
                ?? throw new ManufacturingStoreException(ManufacturingStoreCodes.OrderNotFound, "yok");
            OnPolicyCloseRead?.Invoke(metadata);
            if (!await persistenceAuthority.RevalidateAsync(order.CompanyId, closedByUserId, cancellationToken))
            {
                throw new ManufacturingStoreException(ManufacturingStoreCodes.AuthorityDenied, "yetki yok");
            }

            order.CloseWithPolicy(expectedVersion, closedByUserId, closedAt, policy, exceptionApproval);
            PolicyDecisions.Add(orderId);
            AuditEvents.Add(orderId);
            Complete(metadata, order);
            Writes.Add(metadata);
        }

        /// <summary>What the list answers, and what it was asked.</summary>
        public List<ManufacturingOrderSummary> Summaries { get; } = [];

        public List<(int PageSize, string? Cursor, OrderStatus? Status)> ListCalls { get; } = [];

        public string? NextCursor { get; set; }

        public string? ListFault { get; set; }

        public Task<ManufacturingOrderPage> ListOrdersAsync(int pageSize, string? cursor, OrderStatus? status,
            CancellationToken cancellationToken = default)
        {
            ListCalls.Add((pageSize, cursor, status));
            if (ListFault is { } code)
            {
                throw new ManufacturingStoreException(code, "sentetik liste reddi");
            }

            var rows = Summaries.Where(summary => status is null || summary.Status == status).ToList();
            return Task.FromResult(new ManufacturingOrderPage(rows, NextCursor));
        }

        /// <summary>A read the store itself refuses (for example re-reads that keep meeting commits).</summary>
        public string? ReadFault { get; set; }

        public Task<ProductionOrder?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            var order = Orders.GetValueOrDefault(orderId);
            AfterFindOrder?.Invoke(order);
            return ReadFault is { } code
                ? throw new ManufacturingStoreException(code, "sentetik okuma reddi")
                : Task.FromResult(order);
        }

        private void Guard()
        {
            if (Fail is { } code)
            {
                throw new ManufacturingStoreException(code, "sentetik ret");
            }
        }
    }
}

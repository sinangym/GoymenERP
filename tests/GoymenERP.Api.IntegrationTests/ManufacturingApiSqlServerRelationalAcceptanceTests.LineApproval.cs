using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-180 and AG-182 on the real host and SQL Server. SYNTHETIC: the suite's 1 mm × 1000 mm coil at the catalog's
/// 7850 kg/m³ cut to 1000 mm is 7.850 kg a piece, so 47.100 kg take exactly six and seven need 54.950 kg.
/// </summary>
public sealed partial class ManufacturingApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cut_plan_approval_is_refused_without_effect_until_its_cut_lines_exist_and_fit_the_roll()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA, LifecycleGrants);
        using var client = run.ClientFor(user, CompanyA);
        var approver = await run.ApproverAsync(CompanyA);
        var roll = await run.StockedLabelAsync($"SYN-AG180-{Guid.NewGuid():N}");
        var center = await run.WorkCenterOfKindAsync(CompanyA, "CutToLength");
        var inputs = new[] { new PlannedInputRequestV1(roll.Id, "47.1", roll.Version) };
        var planId = Guid.NewGuid();
        await PlanAsync(client, HttpStatusCode.Created, $"{Base}/plans", new SavePlanRequestV1(planId, center, inputs, null));
        await run.EnterTerminAsync(planId);

        await AssertApprovalRefusedAsync(1, HttpStatusCode.UnprocessableEntity, ManufacturingRuleCodes.PlanParametersUnavailable);
        await PlanAsync(client, HttpStatusCode.OK, $"{Base}/plans/{planId}/revision",
            new RevisePlanRequestV1(1, center, inputs, null, "SENTETIK yedi parça", Cut(7)));
        await AssertApprovalRefusedAsync(2, HttpStatusCode.UnprocessableEntity, ManufacturingRuleCodes.PlanEngineRefused);
        await PlanAsync(client, HttpStatusCode.OK, $"{Base}/plans/{planId}/revision",
            new RevisePlanRequestV1(2, center, inputs, null, "SENTETIK altı parça", Cut(6)));
        await AssertApprovalRefusedAsync(2, HttpStatusCode.Conflict, code: null, storedVersion: 3);

        var approved = await PlanAsync(approver, HttpStatusCode.OK, $"{Base}/plans/{planId}/approval", new ApprovePlanRequestV1(3));
        Assert.Equal(("Approved", 4L), (approved.Status, approved.Version));
        Assert.Equal(47.1m, await run.ScalarAsync<decimal>(
            "SELECT SUM(RemainingKg) FROM inventory.Allocations WHERE CompanyId = @c AND DemandId = @p AND Status = 1",
            ("@c", CompanyA), ("@p", planId)));

        async Task AssertApprovalRefusedAsync(long version, HttpStatusCode status, string? code, long? storedVersion = null)
        {
            var before = await ApprovalEffectsAsync(run, planId, roll.Id);
            using var refused = await approver.PostWithKeyAsync($"{Base}/plans/{planId}/approval", new ApprovePlanRequestV1(version));
            Assert.Equal(status, refused.StatusCode);
            if (code is not null)
            {
                Assert.Equal(code, (await Problem(refused)).Code);
            }

            Assert.Equal(before, await ApprovalEffectsAsync(run, planId, roll.Id));
            Assert.Equal((0, roll.Version), (before.Allocations, before.LabelVersion));
            var stored = (await client.GetFromJsonAsync<PlanViewV1>($"{Base}/plans/{planId}"))!;
            Assert.Equal(("Draft", storedVersion ?? version), (stored.Status, stored.Version));
        }
    }

    [SqlServerFact]
    public async Task Cut_plan_reapproval_is_refused_without_a_new_allocation_when_the_revised_roll_mass_is_too_small()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
            [.. AllWrites, ErpPermissions.ManufacturingPlansRead, ErpPermissions.ManufacturingOrdersCancel]);
        using var client = run.ClientFor(user, CompanyA);
        var approver = await run.ApproverAsync(CompanyA);
        var roll = await run.StockedLabelAsync($"SYN-AG180-RE-{Guid.NewGuid():N}");
        var center = await run.WorkCenterOfKindAsync(CompanyA, "CutToLength");
        var planId = Guid.NewGuid();
        // An approved plan keeps its cut lines; only the input label and its kg are recomputed (URT-D37).
        var sevenPieces = Cut(7);
        await PlanAsync(client, HttpStatusCode.Created, $"{Base}/plans", new SavePlanRequestV1(planId, center,
            [new PlannedInputRequestV1(roll.Id, "54.95", roll.Version)], null, CutToLengthSpec: sevenPieces));
        await run.EnterTerminAsync(planId);
        await PlanAsync(approver, HttpStatusCode.OK, $"{Base}/plans/{planId}/approval", new ApprovePlanRequestV1(1));
        var orderId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostWithKeyAsync($"{Base}/orders",
            new CreateOrderRequestV1(orderId, planId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostWithKeyAsync($"{Base}/orders/{orderId}/cancellation",
            new CancelOrderRequestV1(1, "SENTETIK iptal"))).StatusCode);
        var smaller = await ReviseAsync("47.1", "SENTETIK küçük girdi");

        var before = await ApprovalEffectsAsync(run, planId, roll.Id);
        using (var refused = await approver.PostWithKeyAsync($"{Base}/plans/{planId}/reapproval",
                   new ReapprovePlanRequestV1(smaller.Version, [roll.Id])))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal(ManufacturingRuleCodes.PlanEngineRefused, (await Problem(refused)).Code);
        }

        Assert.Equal(before, await ApprovalEffectsAsync(run, planId, roll.Id));
        Assert.Equal((1, 0), (before.Allocations, before.ActiveAllocations));
        var stored = (await client.GetFromJsonAsync<PlanViewV1>($"{Base}/plans/{planId}"))!;
        Assert.Equal((true, smaller.Version), (stored.RequiresReapproval, stored.Version));

        var fitting = await ReviseAsync("54.95", "SENTETIK yeten girdi");
        var reapproved = await PlanAsync(approver, HttpStatusCode.OK, $"{Base}/plans/{planId}/reapproval",
            new ReapprovePlanRequestV1(fitting.Version, [roll.Id]));
        Assert.False(reapproved.RequiresReapproval);
        Assert.Equal((2, 1), await AllocationCountsAsync());

        async Task<PlanViewV1> ReviseAsync(string kg, string reason)
        {
            var current = (await client.GetFromJsonAsync<PlanViewV1>($"{Base}/plans/{planId}"))!;
            return await PlanAsync(client, HttpStatusCode.OK, $"{Base}/plans/{planId}/revision", new RevisePlanRequestV1(
                current.Version, center, [new PlannedInputRequestV1(roll.Id, kg, await run.CurrentLabelVersionAsync(roll.Id))],
                null, reason, sevenPieces));
        }

        async Task<(int, int)> AllocationCountsAsync()
        {
            var effects = await ApprovalEffectsAsync(run, planId, roll.Id);
            return (effects.Allocations, effects.ActiveAllocations);
        }
    }

    [SqlServerFact]
    public async Task Tube_plan_keeps_a_four_decimal_unit_kg_and_rounds_the_total_once_on_real_sql()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA, LifecycleGrants);
        using var client = run.ClientFor(user, CompanyA);
        var roll = await run.StockedLabelAsync($"SYN-AG182-{Guid.NewGuid():N}");
        var center = await run.WorkCenterOfKindAsync(CompanyA, "TubeProfile");
        var inputs = new[] { new PlannedInputRequestV1(roll.Id, "100", roll.Version) };
        SavePlanRequestV1 Save(Guid id, string unitKg) => new(id, center, inputs, null, LineSpeedMetresPerMinute: "30",
            ProcessSpec: new PlanProcessSpecRequestV1(PackageCount: 1, PiecesPerPackage: 3, PieceLengthMm: "6000", UnitKg: unitKg));

        var planId = Guid.NewGuid();
        var created = await PlanAsync(client, HttpStatusCode.Created, $"{Base}/plans", Save(planId, "1.2345"));
        Assert.Equal(("1.2345", "3.704"), (created.ProcessSpec!.UnitKg, TotalKg(created)));
        Assert.Equal(1.2345m, await run.ScalarAsync<decimal>(
            "SELECT UnitKg FROM manufacturing.Plans WHERE CompanyId = @c AND Id = @p", ("@c", CompanyA), ("@p", planId)));
        var tooFine = Guid.NewGuid();
        using (var refused = await client.PostWithKeyAsync($"{Base}/plans", Save(tooFine, "1.23456")))
        {
            Assert.Equal((HttpStatusCode.BadRequest, "processSpec"), (refused.StatusCode, await FieldAsync(refused)));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Plans WHERE Id = @p", ("@p", tooFine)));

        await run.EnterTerminAsync(planId);
        var approved = await PlanAsync(await run.ApproverAsync(CompanyA), HttpStatusCode.OK, $"{Base}/plans/{planId}/approval",
            new ApprovePlanRequestV1(1));
        // This host has no TubeProfile settings profile, so the approval captures none; the stored plan value still answers.
        Assert.Equal(("Approved", null, "1.2345", "3.704"),
            (approved.Status, approved.ParameterSnapshot, approved.ProcessSpec!.UnitKg, TotalKg(approved)));
        var reopened = (await client.GetFromJsonAsync<PlanViewV1>($"{Base}/plans/{planId}"))!;
        Assert.Equal(("1.2345", "3.704"), (reopened.ProcessSpec!.UnitKg, TotalKg(reopened)));

        static string? TotalKg(PlanViewV1 plan) => Assert.Single(
            Assert.Single(plan.Calculation!.Answers, answer => answer.Formula == "TUB-004").Values, value => value.Name == "totalKg").Value;
    }

    private static CutToLengthSpecRequestV1 Cut(int pieces) =>
        new([new CutToLengthLineRequestV1(Guid.NewGuid(), 1, "1000", pieces)]);

    /// <summary>What an approval would leave behind: allocations, the label's version, the plan's approval and the audit trail.</summary>
    private static async Task<ApprovalEffects> ApprovalEffectsAsync(Run run, Guid planId, Guid labelId) => new(
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE DemandId = @p", ("@p", planId)),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Allocations WHERE DemandId = @p AND Status = 1", ("@p", planId)),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.PlanInputAllocations WHERE PlanId = @p", ("@p", planId)),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.PlanReapprovals WHERE PlanId = @p", ("@p", planId)),
        await run.CurrentLabelVersionAsync(labelId),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType LIKE N'manufacturing.plan.%approved.v1' "
            + "AND EntityId = @p", ("@p", planId.ToString("D"))));

    private sealed record ApprovalEffects(int Allocations, int ActiveAllocations, int PlanAllocations, int Reapprovals,
        string LabelVersion, int ApprovalAudits);
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingApiSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-179: a slitting plan with its bands (2 × 490 mm of a 1,000 mm coil) is approved, its order issues 1,000 kg, declares
    /// 990 kg good and 10 kg scrap, and closes; the captured closing policy is the slitting one.
    /// </summary>
    [SqlServerFact]
    public async Task Banded_slitting_plan_is_approved_and_its_order_closes()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var closer = await run.GrantAsync(TestUsers.CompanyA, CompanyA, [.. AllWrites, ErpPermissions.ManufacturingOrdersClose]);
        using var client = run.ClientFor(closer, CompanyA);
        var (orderId, roll) = await run.OpenOrderAsync(closer, ManufacturingProcess.Slitting,
            slitting: new SlittingSpecRequestV1([new SlitLineRequestV1("490", 2)], null, "980"));
        var issued = await run.OkAsync(client, $"{Base}/orders/{orderId}/input-issues",
            Run.Issue(1, roll, "1000", CatalogDay.AddMinutes(-30)));
        var good = await run.OkAsync(client, $"{Base}/orders/{orderId}/outputs",
            await run.OutputAsync(client, issued.Version, roll, "GoodProduct", "990", CatalogDay.AddMinutes(-20)));
        var balanced = await run.OkAsync(client, $"{Base}/orders/{orderId}/outputs",
            await run.OutputAsync(client, good.Version, roll, "Scrap", "10", CatalogDay.AddMinutes(-10)));

        var closed = await run.OkAsync(client, $"{Base}/orders/{orderId}/close", new CloseOrderRequestV1(balanced.Version));

        Assert.Equal(("Closed", balanced.Version + 1), (closed.Status, closed.Version));
        Assert.Equal(nameof(ManufacturingProcess.Slitting), (await run.ClosureSnapshotAsync(orderId)).Process);
    }

    /// <summary>
    /// The slitting line end to end (plan approval, order, input issue, outputs, close): a 5,000 kg coil of 1,000 mm is slit
    /// into three bands of 400, 350 and 240 mm (2,000 + 1,750 + 1,200 kg) and 50 kg of edge scrap, 5,000 kg together. Each
    /// band is one label on its own plan line, every command is sent twice with its key, and the stock moves once per fact.
    /// Cost (URT-D75, URT-D79, URT-D80): the coil is 10 TL/kg = 50,000 TL and the month's scrap price 7.01 TL/kg = 350.50 TL,
    /// so the bands carry 49,649.50 / 4,950 kg; the one kuruş the rounding leaves goes to the heaviest band.
    /// </summary>
    [SqlServerFact]
    public async Task A_five_ton_coil_is_slit_into_three_bands_and_scrap_and_each_stock_movement_is_written_once()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA, [.. AllWrites, ErpPermissions.ManufacturingOrdersClose,
            ErpPermissions.ManufacturingReportsRead, ErpPermissions.ManufacturingScrapPricesWrite]);
        using var client = run.ClientFor(user, CompanyA);
        var roll = await run.StockedLabelAsync($"SYN-MFG-COIL-{Guid.NewGuid():N}", costed: true, kilograms: 5000m);
        var price = await client.PostWithKeyAsync($"{Base}/scrap-prices", new RecordMonthlyScrapPriceRequestV1(CatalogDay.Year, CatalogDay.Month, "7.01"));
        Assert.True(price.StatusCode == HttpStatusCode.Created, await price.Content.ReadAsStringAsync());
        var plan = new SavePlanRequestV1(Guid.NewGuid(),
            await run.WorkCenterOfKindAsync(CompanyA, nameof(ManufacturingProcess.Slitting)),
            [new PlannedInputRequestV1(roll.Id, "5000", roll.Version)], null,
            new SlittingSpecRequestV1([new("400", 1), new("350", 1), new("240", 1)], null, "990"), null, "50");
        var created = await client.PostWithKeyAsync($"{Base}/plans", plan);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        await run.EnterTerminAsync(plan.PlanId);
        var approval = await (await run.ApproverAsync(CompanyA)).PostWithKeyAsync($"{Base}/plans/{plan.PlanId}/approval",
            new ApprovePlanRequestV1(1));
        Assert.True(approval.StatusCode == HttpStatusCode.OK, await approval.Content.ReadAsStringAsync());
        var orderId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created,
            (await client.PostWithKeyAsync($"{Base}/orders", new CreateOrderRequestV1(orderId, plan.PlanId))).StatusCode);
        Task<int> MovementsAsync() => run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId = @c", ("@c", CompanyA));
        async Task<OrderViewV1> OnceAsync<T>(string path, T body)
        {
            var key = Guid.NewGuid().ToString("N");
            var first = await run.OkAsync(client, $"{Base}/orders/{orderId}/{path}", body, key);
            var movements = await MovementsAsync();
            using var again = await client.PostWithKeyAsync($"{Base}/orders/{orderId}/{path}", body, key);
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal("true", Assert.Single(again.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal(movements, await MovementsAsync());
            return first;
        }

        Task<int> LabelsAsync() => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels WHERE CompanyId = @c", ("@c", CompanyA));
        var before = await MovementsAsync();
        var labelsBefore = await LabelsAsync();
        var order = await OnceAsync("input-issues", Run.Issue(1, roll.Id, "5000", CatalogDay.AddMinutes(-30)));
        (string Class, string Kg, decimal Mass, int? Line)[] made =
            [("GoodProduct", "2000", 2000m, 1), ("GoodProduct", "1750", 1750m, 2), ("GoodProduct", "1200", 1200m, 3), ("Scrap", "50", 50m, null)];
        var labels = new List<Guid>();
        foreach (var (outputClass, kg, mass, line) in made)
        {
            var output = await run.OutputAsync(client, order.Version, roll.Id, outputClass, kg, CatalogDay.AddMinutes(-20 + labels.Count)) with
            {
                OutputLine = line is null ? new("ClassLine", null, null) : new("SlitLine", line, null),
            };
            order = await OnceAsync("outputs", output);
            labels.Add(output.LabelId);
            Assert.Equal(mass, await run.ScalarAsync<decimal>(
                "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @l", ("@l", output.LabelId)));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM inventory.MovementLines WHERE LabelId = @l AND Direction = 1", ("@l", output.LabelId)));
            Assert.Equal(line ?? 0, await run.ScalarAsync<int>(
                "SELECT COALESCE(OutputLineSequence, 0) FROM manufacturing.Facts WHERE Id = @o", ("@o", output.OutputId)));
        }

        var balance = Assert.Single(order.Rolls);
        Assert.True(balance.IsFullyAccounted);
        Assert.Equal(("5000", "0", "0"), (balance.NetIssuedKg, balance.WorkInProgressKg, balance.UnexplainedKg));
        Assert.Equal(("4950", "50"), (balance.OutputsKg["GoodProduct"], balance.OutputsKg["Scrap"]));

        var closed = await OnceAsync("close", new CloseOrderRequestV1(order.Version));

        Assert.Equal(("Closed", order.Version + 1), (closed.Status, closed.Version));
        Assert.Equal(nameof(ManufacturingProcess.Slitting), (await run.ClosureSnapshotAsync(orderId)).Process);
        // One issue and one entry per output (three bands and the scrap); neither a repeat nor the close adds another.
        Assert.Equal(before + 5, await MovementsAsync());
        Assert.Equal((4, labelsBefore + 4), (labels.Distinct().Count(), await LabelsAsync()));
        Assert.Equal(5000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.MovementLines WHERE LabelId = @l AND Direction = 2", ("@l", roll.Id)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @l", ("@l", roll.Id)));
        Assert.Equal(5000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE CompanyId = @c", ("@c", CompanyA)));

        // The coil's 50,000 TL is exactly the bands' and the scrap's shares: 20,060.41 + 17,552.85 + 12,036.24 + 350.50.
        static decimal Tl(string? text) => decimal.Parse(text!, System.Globalization.CultureInfo.InvariantCulture);
        var generation = Assert.Single((await client.GetFromJsonAsync<ManufacturingCostGenerationHistoryV1>(
            $"{Base}/orders/{orderId}/cost-generations"))!.Generations);
        Assert.Equal("Recognized", generation.State);
        Assert.Equal([20060.41m, 17552.85m, 12036.24m, 350.50m], labels.Select(label =>
            Tl(generation.Outputs.Single(output => output.LabelId == label).OriginalTlAmount)));
        Assert.Equal(50000m, generation.Outputs.Sum(output => Tl(output.OriginalTlAmount)));
        var cost = (await client.GetFromJsonAsync<ProductionCostViewV1>($"{Base}/orders/{orderId}/production-cost"))!;
        Assert.Equal(("available", 50000m, 50000m, 0.01m, labels[0]),
            (cost.Status, Tl(cost.InputTotalTl), Tl(cost.DistributedTotalTl), Tl(cost.RemainderTl), cost.RemainderLabelId!.Value));
    }

    /// <summary>
    /// The existing immutable Slitting domain/persistence content through the public contract: preview and create take
    /// the same ordered lines, replay uses their canonical values, a fresh read returns the stored values, and approval
    /// remains fail-closed while the external calculation parameters have no approved source.
    /// </summary>
    [SqlServerFact]
    public async Task Slitting_draft_spec_previews_creates_replays_reopens_and_refuses_approval_without_parameters()
    {
        await using var run = await Run.StartAsync();
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
            [.. AllWrites, ErpPermissions.ManufacturingPlansRead]);
        using var client = run.ClientFor(user, CompanyA);
        var workCenter = await run.WorkCenterOfKindAsync(CompanyA, "Slitting");
        var roll = await run.StockedLabelAsync("SYN-MFG-SLITTING-SPEC");
        var planId = Guid.NewGuid();
        var inputs = new[] { new PlannedInputRequestV1(roll.Id, "1000", roll.Version) };
        var spec = new SlittingSpecRequestV1(
            [new SlitLineRequestV1("150.000", 4), new SlitLineRequestV1("240", 3)], "2000.000");

        using (var noPermission = run.ClientFor(TestUsers.CompanyAViewer, CompanyA))
        {
            using var refused = await noPermission.PostWithKeyAsync($"{Base}/plans",
                new SavePlanRequestV1(planId, workCenter, inputs, null, spec), "slitting-no-permission");
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Plans WHERE CompanyId = @c AND Id = @p",
            ("@c", CompanyA), ("@p", planId)));

        using (var invalidResponse = await client.PostWithKeyAsync($"{Base}/plans",
                   new SavePlanRequestV1(Guid.NewGuid(), workCenter, inputs, null, new SlittingSpecRequestV1([])),
                   "slitting-empty"))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, invalidResponse.StatusCode);
            using var invalidProblem = JsonDocument.Parse(await invalidResponse.Content.ReadAsStringAsync());
            Assert.Equal(ManufacturingRuleCodes.SlittingSpecWithoutLines,
                invalidProblem.RootElement.GetProperty("code").GetString());
        }

        var coldRolling = await run.WorkCenterOfKindAsync(CompanyA, "ColdRolling");
        using (var wrongProcess = await client.PostWithKeyAsync($"{Base}/plans",
                   new SavePlanRequestV1(Guid.NewGuid(), coldRolling, inputs, null, spec), "slitting-wrong-process"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongProcess.StatusCode);
            using var wrongProcessProblem = JsonDocument.Parse(await wrongProcess.Content.ReadAsStringAsync());
            Assert.Equal("slittingSpec", wrongProcessProblem.RootElement.GetProperty("field").GetString());
        }

        using var previewResponse = await client.PostAsJsonAsync(
            $"{Base}/plans/preview", new PlanPreviewRequestV1(workCenter, inputs, null, spec));
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var preview = (await previewResponse.Content.ReadFromJsonAsync<PlanPreviewViewV1>())!;
        Assert.DoesNotContain(preview.MissingParameters,
            parameter => parameter.StartsWith("lines[", StringComparison.Ordinal));
        Assert.Contains("netUsableWidthMm", preview.MissingParameters);

        var request = new SavePlanRequestV1(planId, workCenter, inputs, null, spec);
        using var createdResponse = await client.PostWithKeyAsync($"{Base}/plans", request, "slitting-spec");
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = (await createdResponse.Content.ReadFromJsonAsync<PlanViewV1>())!;
        var createdSpec = created.SlittingSpec!;
        Assert.Equal("2000", createdSpec.WindingTargetKg);
        Assert.Equal([("150", 4), ("240", 3)],
            createdSpec.Lines.Select(line => (line.BandWidthMm, line.Count)));
        Assert.Equal(JsonSerializer.Serialize(preview), JsonSerializer.Serialize(created.Calculation));

        var canonicalReplay = request with
        {
            SlittingSpec = new SlittingSpecRequestV1(
                [new SlitLineRequestV1("150", 4), new SlitLineRequestV1("240.0", 3)], "2000"),
        };
        using var replayResponse = await client.PostWithKeyAsync(
            $"{Base}/plans", canonicalReplay, "slitting-spec");
        Assert.Equal(HttpStatusCode.Created, replayResponse.StatusCode);
        Assert.Equal("true", Assert.Single(replayResponse.Headers.GetValues("Idempotency-Replayed")));

        using var mismatchResponse = await client.PostWithKeyAsync(
            $"{Base}/plans", request with
            {
                SlittingSpec = new SlittingSpecRequestV1(
                    [new SlitLineRequestV1("150", 5), new SlitLineRequestV1("240", 3)], "2000"),
            },
            "slitting-spec");
        Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);

        using var reopenedResponse = await client.GetAsync($"{Base}/plans/{planId:D}");
        Assert.Equal(HttpStatusCode.OK, reopenedResponse.StatusCode);
        var reopened = (await reopenedResponse.Content.ReadFromJsonAsync<PlanViewV1>())!;
        Assert.Equal(JsonSerializer.Serialize(created), JsonSerializer.Serialize(reopened));

        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.PlanSlitLines WHERE CompanyId = @c AND PlanId = @p",
            ("@c", CompanyA), ("@p", planId)));
        Assert.Equal(150m, await run.ScalarAsync<decimal>(
            "SELECT BandWidthMm FROM manufacturing.PlanSlitLines WHERE CompanyId = @c AND PlanId = @p AND Sequence = 1",
            ("@c", CompanyA), ("@p", planId)));
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT BandCount FROM manufacturing.PlanSlitLines WHERE CompanyId = @c AND PlanId = @p AND Sequence = 1",
            ("@c", CompanyA), ("@p", planId)));
        Assert.Equal(240m, await run.ScalarAsync<decimal>(
            "SELECT BandWidthMm FROM manufacturing.PlanSlitLines WHERE CompanyId = @c AND PlanId = @p AND Sequence = 2",
            ("@c", CompanyA), ("@p", planId)));
        Assert.Equal(2000m, await run.ScalarAsync<decimal>(
            "SELECT WindingTargetKg FROM manufacturing.Plans WHERE CompanyId = @c AND Id = @p",
            ("@c", CompanyA), ("@p", planId)));
        Assert.Equal((1, 1),
            (await run.ScalarAsync<int>(
                    "SELECT MIN(Sequence) FROM manufacturing.PlanSlitLines WHERE CompanyId = @c AND PlanId = @p",
                    ("@c", CompanyA), ("@p", planId)),
                await run.ScalarAsync<int>(
                    "SELECT MAX(Sequence) - COUNT(*) + 1 FROM manufacturing.PlanSlitLines WHERE CompanyId = @c AND PlanId = @p",
                    ("@c", CompanyA), ("@p", planId))));

        var foreignPlanId = Guid.NewGuid();
        var foreignUser = await run.GrantAsync(TestUsers.CompanyB, CompanyB, AllWrites);
        using (var foreignClient = run.ClientFor(foreignUser, CompanyB))
        using (var foreignResponse = await foreignClient.PostWithKeyAsync($"{Base}/plans",
                   new SavePlanRequestV1(foreignPlanId, workCenter, inputs, null, spec), "slitting-foreign"))
        {
            Assert.Equal(
                (HttpStatusCode.UnprocessableEntity, ManufacturingStoreCodes.WorkCenterNotFound),
                (foreignResponse.StatusCode, (await Problem(foreignResponse)).Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Plans WHERE Id = @p", ("@p", foreignPlanId)));

        await run.EnterTerminAsync(planId);
        using var approvalResponse = await (await run.ApproverAsync(CompanyA)).PostWithKeyAsync(
            $"{Base}/plans/{planId:D}/approval", new ApprovePlanRequestV1(created.Version), "slitting-approve");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, approvalResponse.StatusCode);
        using var problem = JsonDocument.Parse(await approvalResponse.Content.ReadAsStringAsync());
        Assert.Equal(ManufacturingRuleCodes.PlanParametersUnavailable,
            problem.RootElement.GetProperty("code").GetString());
        Assert.Equal((1, 1L),
            (await run.ScalarAsync<int>(
                    "SELECT Status FROM manufacturing.Plans WHERE CompanyId = @c AND Id = @p",
                    ("@c", CompanyA), ("@p", planId)),
                await run.ScalarAsync<long>(
                    "SELECT Version FROM manufacturing.Plans WHERE CompanyId = @c AND Id = @p",
                    ("@c", CompanyA), ("@p", planId))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Commands WHERE CompanyId = @c AND CommandName = @n",
            ("@c", CompanyA), ("@n", ManufacturingCommandNames.SavePlan)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Commands WHERE CompanyId = @c AND CommandName = @n",
            ("@c", CompanyA), ("@n", ManufacturingCommandNames.ApprovePlan)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CompanyId = @c AND EntityType = N'Manufacturing.ProductionPlan' AND EntityId = @p",
            ("@c", CompanyA), ("@p", planId.ToString("D"))));
    }
}

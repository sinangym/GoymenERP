using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Api.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D532 on real SQL: small weight residues go to zero together, a residue at the percent goes alone. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Small_weight_residues_are_approved_together_or_not_at_all_and_one_at_the_percent_only_alone()
    {
        await using var run = await Run.StartAsync();
        // 2 of 500 kg is 0.4 %, 2.5 of 500 kg is exactly 0.5 %.
        var small = await ShipLeavingResidueAsync(run, "SYN-RES-SMALL", "498");
        var other = await ShipLeavingResidueAsync(run, "SYN-RES-OTHER", "499");
        var exact = await ShipLeavingResidueAsync(run, "SYN-RES-EXACT", "497.5");
        var approver = RaceDecider(run);

        IReadOnlyList<InventoryWeightResidueFactV1> facts;
        await using (var scope = run.Store(CompanyA)) facts = await scope.Store.ReadWeightResiduesAsync(100);
        Assert.Equal([(small.LabelId, 2m, 500m, true), (other.LabelId, 1m, 500m, true), (exact.LabelId, 2.5m, 500m, false)],
            facts.Select(fact => (fact.LabelId, fact.QuantityKg, fact.BookedKg, fact.IsBelow(0.5m))));
        Assert.All(facts, fact => Assert.True(fact.LoadingInstructionId is not null && fact.LoadingInstructionId == fact.LoadingInstructionLineId));
        Assert.All(facts, fact => Assert.False(fact.IsBelow(0m)));
        Assert.Single(await ReadResiduesAsync(run, [other.LabelId]));
        await using (var foreign = run.Store(CompanyB)) Assert.Empty(await foreign.Store.ReadWeightResiduesAsync(100));

        var rules = Rules(facts, "SENTETIK-tartan");
        // Every refusal leaves every label as it is and names the one that stopped it.
        await RefusedAsync(run, [small, exact], rules, approver, InventoryWeightResidueCodesV1.OneByOne, exact.LabelId);
        await RefusedAsync(run, [small, other], new(0.5m, facts.ToDictionary(fact => fact.ShipmentMovementId, fact =>
            fact.LabelId == other.LabelId ? null : (IReadOnlyList<string>?)["SENTETIK-tartan"])), approver, InventoryWeightResidueCodesV1.OneByOne, other.LabelId);
        await RefusedAsync(run, [small, other], rules, approver with { ActorId = facts[0].ShippedBy }, InventoryWeightResidueCodesV1.SamePerson, null);
        await RefusedAsync(run, [small, other], rules, approver with { ActorId = "sentetik-TARTAN" }, InventoryWeightResidueCodesV1.SamePerson, null);
        await RefusedAsync(run, [small, other with { LabelVersion = other.LabelVersion + 1 }], rules, approver,
            InventoryStockCountCodesV1.LabelVersionConflict, other.LabelId);
        await RefusedAsync(run, [small], new(0.5m, new Dictionary<Guid, IReadOnlyList<string>?>()), approver,
            InventoryStockCountCodesV1.ConcurrentChange, small.LabelId);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCounts"));
        Assert.Equal((0, 2m), await PiecesAndKilogramsAsync(run, small.LabelId));

        var together = Request(small, other);
        var approved = await ApproveResiduesAsync(run, together, rules, approver);
        Assert.False(approved.IsReplay);
        Assert.Equal(new[] { (small.LabelId, "2"), (other.LabelId, "1") }.Order(), approved.Approved.Labels.Select(label => (label.LabelId, label.QuantityKg)).Order());
        foreach (var label in new[] { small, other }) Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, label.LabelId));
        Assert.Equal((0, 2.5m), await PiecesAndKilogramsAsync(run, exact.LabelId));

        // Same key: the same answer and nothing more; other content under it is a conflict.
        var replay = await ApproveResiduesAsync(run, together, rules, approver);
        Assert.True(replay.IsReplay);
        Assert.Equal(JsonSerializer.Serialize(approved.Approved), JsonSerializer.Serialize(replay.Approved));
        await RefusedAsync(run, [exact], rules, approver, InventoryStockCountCodesV1.IdempotencyConflict, null, sameKey: true);
        await RefusedAsync(run, [await CurrentAsync(run, small)], rules, approver, InventoryWeightResidueCodesV1.NotAResidue, small.LabelId);

        // It is an ordinary approved count: the shipment's recorder counted, the approver decided, the audit names the approver.
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCounts AS c JOIN inventory.StockCountDecisions AS d "
            + "ON d.CountId = c.Id WHERE c.RecordedBy = @shipper AND d.DecidedBy = @approver AND d.Decision = 1 AND c.CountedKg = 0",
            ("@shipper", facts[0].ShippedBy), ("@approver", approver.ActorId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Inventory.StockCount' "
            + "AND ActorId <> @approver", ("@approver", approver.ActorId)));

        // Exactly the percent, and an unknown weigher: alone.
        await ApproveResiduesAsync(run, Request(exact), new(0.5m, facts.ToDictionary(fact => fact.ShipmentMovementId, _ => (IReadOnlyList<string>?)null)),
            RaceDecider(run));
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, exact.LabelId));
        Assert.Empty(await ReadResiduesAsync(run, null));
    }

    [SqlServerFact]
    public async Task Two_approvals_of_the_same_residues_at_once_take_them_to_zero_once()
    {
        await using var run = await Run.StartAsync();
        var first = await ShipLeavingResidueAsync(run, "SYN-RES-RACE-1", "498");
        var second = await ShipLeavingResidueAsync(run, "SYN-RES-RACE-2", "499");
        var rules = Rules(await ReadResiduesAsync(run, null), "SENTETIK-tartan");
        async Task<bool> TryAsync()
        {
            try { await ApproveResiduesAsync(run, Request(first, second), rules, RaceDecider(run)); return true; }
            catch (InventoryStockCountException refused) when (refused.Status == 409) { return false; }
        }

        Assert.Single(await Task.WhenAll(TryAsync(), TryAsync()), true);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.StockCounts"));
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, first.LabelId));
        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, second.LabelId));
    }

    [SqlServerFact]
    public async Task The_residue_list_and_approval_answer_over_HTTP_with_the_percent_of_Settings()
    {
        await using var run = await Run.StartAsync();
        var small = await ShipLeavingResidueAsync(run, "SYN-RES-HTTP-1", "498");
        var other = await ShipLeavingResidueAsync(run, "SYN-RES-HTTP-2", "499");
        using (var denied = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(InventoryWeightResidueApiV1.ListPath)).StatusCode);
        using var client = run.Factory.CreateClientFor(
            await GrantResidueApproverAsync(run, TestUsers.CompanyA, CompanyA, ErpPermissions.InventoryStockCountApprove), CompanyA);

        // Who weighed cannot be read: that is no answer, never "nobody".
        await RenameWeighingsAsync("VehicleWeighings", "VehicleWeighings_away");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(InventoryWeightResidueApiV1.ListPath)).StatusCode);
        await RenameWeighingsAsync("VehicleWeighings_away", "VehicleWeighings");

        // Logistics knows nobody who weighed this synthetic shipment: the list says so and offers no common approval.
        var list = (await client.GetFromJsonAsync<InventoryWeightResiduesV1>(InventoryWeightResidueApiV1.ListPath))!;
        Assert.Equal(("0.5", false), (list.TogetherBelowPercent, list.WindowFull));
        Assert.Equal([(small.LabelId, "2", "500", "0.4", false, true, false), (other.LabelId, "1", "500", "0.2", false, true, false)],
            list.Items.Select(item => (item.LabelId, item.QuantityKg, item.LastShipmentBookedKg, item.SharePercent, item.ApprovableTogether,
                item.ReaderMayApprove, item.WeigherKnown)));

        using (var refused = await PostAsync("residue-both", Request(small, other)))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(InventoryWeightResidueCodesV1.OneByOne, problem.GetProperty("code").GetString());
            Assert.Contains(problem.GetProperty("labelId").GetGuid(), new[] { small.LabelId, other.LabelId });
        }

        using (var empty = await PostAsync("residue-empty", new([], "SENTETIK"))) Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using (var created = await PostAsync("residue-one", Request(small))) Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using (var replayed = await PostAsync("residue-one", Request(small)))
        {
            Assert.Equal(HttpStatusCode.OK, replayed.StatusCode);
            Assert.Equal("true", Assert.Single(replayed.Headers.GetValues("Idempotency-Replayed")));
        }

        Assert.Equal((0, 0m), await PiecesAndKilogramsAsync(run, small.LabelId));
        Assert.Equal((0, 1m), await PiecesAndKilogramsAsync(run, other.LabelId));

        async Task RenameWeighingsAsync(string from, string to)
        {
            await using var context = run.Context(CompanyA);
            await context.Database.ExecuteSqlAsync($"EXEC sp_rename {"logistics." + from}, {to}");
        }

        async Task<HttpResponseMessage> PostAsync(string key, ApproveInventoryWeightResiduesV1 body)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, InventoryWeightResidueApiV1.ApprovePath) { Content = JsonContent.Create(body) };
            message.Headers.Add("Idempotency-Key", key);
            return await client.SendAsync(message);
        }
    }

    private static async Task<PhysicalSource> ShipLeavingResidueAsync(Run run, string code, string weighed)
    {
        var label = await SeedPieceSourceAsync(run, code, 500m, 40, 30m);
        var allocationId = await AllocateLastPiecesAsync(run, label);
        await ShipPiecesAsync(run, await CurrentAsync(run, label), allocationId, Guid.NewGuid(), weighed, 40, instructionId: Guid.NewGuid());
        return await CurrentAsync(run, label);
    }

    private static ApproveInventoryWeightResiduesV1 Request(params PhysicalSource[] labels) => new([.. labels.Select(label =>
        new ApproveInventoryWeightResidueV1(label.LabelId, label.LabelVersion.ToString(CultureInfo.InvariantCulture)))], "SENTETIK artık kapatma");

    private static InventoryWeightResidueRulesV1 Rules(IEnumerable<InventoryWeightResidueFactV1> facts, params string[] weighers) =>
        new(0.5m, facts.ToDictionary(fact => fact.ShipmentMovementId, _ => (IReadOnlyList<string>?)weighers));

    private static async Task<IReadOnlyList<InventoryWeightResidueFactV1>> ReadResiduesAsync(Run run, IReadOnlyCollection<Guid>? labels)
    {
        await using var scope = run.Store(CompanyA);
        return await scope.Store.ReadWeightResiduesAsync(100, labels);
    }

    private static async Task<InventoryWeightResiduesApprovedResultV1> ApproveResiduesAsync(Run run, ApproveInventoryWeightResiduesV1 request,
        InventoryWeightResidueRulesV1 rules, InventoryCommandMetadata approver)
    {
        await using var scope = run.Store(CompanyA);
        return await scope.Store.ApproveWeightResiduesAsync(request, rules, approver, static _ => Task.CompletedTask);
    }

    private static async Task RefusedAsync(Run run, PhysicalSource[] labels, InventoryWeightResidueRulesV1 rules, InventoryCommandMetadata approver,
        string code, Guid? labelId, bool sameKey = false)
    {
        var refused = await Assert.ThrowsAsync<InventoryStockCountException>(() => ApproveResiduesAsync(run, Request(labels), rules,
            sameKey ? approver : approver with { IdempotencyKey = Guid.NewGuid().ToString("N") }));
        Assert.Equal((409, code), (refused.Status, refused.Code));
        if (labelId is not null) Assert.Equal(labelId, refused.LabelId);
    }

    private static async Task<string> GrantResidueApproverAsync(Run run, string developmentUser, Guid company, params string[] permissions)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var link = await dbContext.ExternalIdentities.SingleOrDefaultAsync(
            x => x.Issuer == BootstrapIdentityOptions.Issuer && x.Subject == developmentUser);
        Guid actor;
        if (link is null)
        {
            actor = Guid.NewGuid();
            dbContext.Users.Add(new UserAccount(actor, "Synthetic residue approver", null));
            dbContext.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor,
                BootstrapIdentityOptions.Issuer, developmentUser));
        }
        else
        {
            actor = link.UserId;
        }

        var roleId = Guid.NewGuid();
        var role = new RoleDefinition(roleId, $"T20A-{roleId:N}", "Synthetic residue approval test role", true);
        foreach (var permission in permissions)
        {
            role.AddPermission(permission);
        }

        var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company,
            DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
        assignment.AddScope(AccessScopeType.Company, company);
        dbContext.Roles.Add(role);
        dbContext.RoleAssignments.Add(assignment);
        await dbContext.SaveChangesAsync();
        return developmentUser;
    }
}

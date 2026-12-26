using System.Net;
using System.Net.Http.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D564 over the host on real SQL: the user reserves another quality themselves, once the delivery document names what is loaded.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private const string DifferentProductPath = "/api/v1/inventory/physical-allocations/different-product";

    [SqlServerFact]
    public async Task Another_quality_is_reserved_only_by_the_users_choice_and_only_while_the_document_names_it()
    {
        await using var run = await Run.StartAsync();
        var loaded = await SeedFreePhysicalSourceAsync(run, CompanyA, "SYN-DIFF-S275", 4_500m);
        await ExecuteAsync(run, "UPDATE inventory.Labels SET ProductVersion = N'3' WHERE Id = @label", ("@label", loaded.LabelId));
        var foreign = await SeedFreePhysicalSourceAsync(run, CompanyB, "SYN-DIFF-B", 100m);
        var line = new SalesOrderLineReferenceV1(CompanyA, Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "7",
            SettingsUnitIdentitiesV1.Kilogram, "5000", 0, 4);
        var actor = await GrantAllocationAsync(run, TestUsers.CompanyA, CompanyA, ErpPermissions.InventoryPhysicalAllocationWrite);
        await using var closedHost = Host(printsLoaded: false);
        await using var openHost = Host(printsLoaded: true);
        using var closed = ClientFor(closedHost, actor, CompanyA);
        using var open = ClientFor(openHost, actor, CompanyA);
        var before = await AllocationEffectCountsAsync(run);

        // The server never offers it, and the similar-product flag does not let it through.
        var offered = (await open.GetFromJsonAsync<InventoryAllocationSuggestionsV1>(
            $"/api/v1/inventory/physical-allocations/suggestions?salesOrderId={line.OrderId:D}&salesOrderLineId={line.LineId:D}"))!;
        Assert.Empty(offered.Items);
        Assert.Equal(InventoryAllocationCodesV1.SubstituteNotSimilar, await RefusedAsync(open, HttpStatusCode.UnprocessableEntity,
            Choice(Guid.NewGuid()) with { ChoosesDifferentProduct = null, IsSubstitute = true }));

        // What is different is shown before the choice.
        var seen = (await closed.GetFromJsonAsync<InventoryDifferentProductV1>(Compare(loaded.LabelId)))!;
        Assert.Equal((false, "4500", (bool?)false), (seen.CanChoose, seen.UnreservedKg, seen.SameQualityAndType));
        Assert.Equal((line.ProductId, "SAC-S235JR", 1_500m), (seen.Ordered.ProductId, seen.Ordered.ProductCode, seen.Ordered.WidthMm));
        Assert.Equal((loaded.ProductId, "SAC-S275JR", 1_250m), (seen.Loaded.ProductId, seen.Loaded.ProductCode, seen.Loaded.WidthMm));
        Assert.True(seen.LotsComplete);
        Assert.Null(Assert.Single(seen.Lots).DeclaredQuality);
        Assert.Equal(HttpStatusCode.NotFound, (await closed.GetAsync(Compare(foreign.LabelId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await closed.GetAsync(Compare(loaded.LabelId) + "&labelId=" + Guid.NewGuid())).StatusCode);

        // The gate: while the delivery document would print the ordered quality, nothing is reserved.
        Assert.Equal(InventoryAllocationCodesV1.LoadedProductNotOnDocument, await RefusedAsync(closed, HttpStatusCode.Conflict, Choice(Guid.NewGuid())));
        Assert.Equal(InventoryAllocationCodesV1.ValidationFailed, await RefusedAsync(open, HttpStatusCode.BadRequest,
            Choice(Guid.NewGuid()) with { IsSubstitute = true }));
        Assert.Equal(before.Allocations, (await AllocationEffectCountsAsync(run)).Allocations);

        Assert.True((await open.GetFromJsonAsync<InventoryDifferentProductV1>(Compare(loaded.LabelId)))!.CanChoose);
        var chosen = Choice(Guid.NewGuid());
        using var created = await PostAsync(open, chosen, "SYN-DIFF-chosen");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var view = (await created.Content.ReadFromJsonAsync<InventoryPhysicalAllocationViewV1>())!;
        Assert.Equal((line.ProductId, "7", true, (Guid?)loaded.ProductId, "3", "4500", chosen.Reason),
            (view.ProductId, view.DemandProductVersion, view.IsSubstitute, view.LabelProductId, view.LabelProductVersion, view.RemainingKg, view.Reason));
        // The same key answers the stored choice also after the gate has closed again.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(closed, chosen, "SYN-DIFF-chosen")).StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND Operation = N'CreateWithDifferentProduct' "
            + "AND Reason = @reason AND ActorId <> N''", ("@id", chosen.AllocationId.ToString("D")), ("@reason", chosen.Reason)));
        // Reserved in full, it is not there to be chosen again.
        Assert.Equal(HttpStatusCode.Conflict, (await open.GetAsync(Compare(loaded.LabelId))).StatusCode);

        string Compare(Guid label) => $"{DifferentProductPath}?salesOrderId={line.OrderId:D}&salesOrderLineId={line.LineId:D}&labelId={label:D}";

        CreateInventoryPhysicalAllocationRequestV1 Choice(Guid id) => new(id, line.OrderId, line.LineId, loaded.LabelId, loaded.LabelVersion.ToString(),
            "4500", "SENTETIK musteri S275JR kabul etti", null, ChoosesDifferentProduct: true);

        WebApplicationFactory<Program> Host(bool printsLoaded) => run.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISalesOrderLineReferencePortV1>();
            services.AddSingleton<ISalesOrderLineReferencePortV1>(new FixedApprovedSalesLine(new(SalesOrderLineReferenceOutcomeV1.Approved, line, null)));
            services.RemoveAll<ISalesOrderDeliveryReadPortV1>();
            services.AddSingleton<ISalesOrderDeliveryReadPortV1>(new NoRecordedSalesDeliveries(CompanyA));
            services.RemoveAll<IInventoryFutureUnitConverterV1>();
            services.AddScoped<IInventoryFutureUnitConverterV1>(provider =>
                new InventorySettingsFutureUnitConverterV1(provider.GetRequiredService<ISettingsUnitIdentityCatalogV1>()));
            services.RemoveAll<IInventoryProductSimilarityFactsV1>();
            services.AddSingleton<IInventoryProductSimilarityFactsV1>(new TwoQualities(line.ProductId, loaded.ProductId));
            // The default registration stays in the closed host: that is what runs until the delivery document answers.
            if (!printsLoaded) return;
            services.RemoveAll<IInventoryLoadedProductDocumentV1>();
            services.AddSingleton<IInventoryLoadedProductDocumentV1>(new LoadedProductDocument());
        }));
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, CreateInventoryPhysicalAllocationRequestV1 body, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/inventory/physical-allocations") { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private static async Task<string> RefusedAsync(HttpClient client, HttpStatusCode status, CreateInventoryPhysicalAllocationRequestV1 body)
    {
        using var response = await PostAsync(client, body, $"SYN-DIFF-{Guid.NewGuid():N}");
        Assert.Equal(status, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("code").GetString()!;
    }

    private sealed class LoadedProductDocument : IInventoryLoadedProductDocumentV1
    {
        public bool PrintsLoadedProduct => true;
    }

    private sealed class TwoQualities(Guid ordered, Guid loaded) : IInventoryProductSimilarityFactsV1
    {
        public Task<IReadOnlyList<InventoryProductSimilarityFactsV1>> ReadAsync(IReadOnlyList<InventoryProductVersionV1> selections,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<InventoryProductSimilarityFactsV1>>([.. selections.Select(item =>
                item.ProductId == ordered ? new InventoryProductSimilarityFactsV1(item.ProductId, item.ProductVersion, "SAC-S235JR", "SENTETIK S235JR", "s235", 2m, 1_500m, 3_000m, "none")
                : item.ProductId == loaded ? new InventoryProductSimilarityFactsV1(item.ProductId, item.ProductVersion, "SAC-S275JR", "SENTETIK S275JR", "s275", 2m, 1_250m, 3_000m, "none")
                : new InventoryProductSimilarityFactsV1(item.ProductId, item.ProductVersion, null, null, null, null, null, null, null))]);
    }
}

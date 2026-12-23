using GoymenERP.Api.InventoryRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KLN-D41 / URT-D62 on real SQL: goods receipt and production output ask Inventory's one label register. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_label_register_answers_the_held_codes_of_its_own_company_in_any_spelling_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        await using (var a = run.Store(CompanyA))
        {
            // A label without stock holds its code as well.
            await a.Labels.SaveLabelAsync(NewLabel(CompanyA, "SYN-REG-1"), Metadata(run));
            await a.Labels.SaveLabelAsync(NewLabel(CompanyA, "SYN-REG-2"), Metadata(run));
        }

        await using (var b = run.Store(CompanyB))
        {
            await b.Labels.SaveLabelAsync(
                new MaterialLabel(Guid.NewGuid(), CompanyB, "SYN-REG-FOREIGN", Product, LotB, "product-v1"), Metadata(run));
        }

        var companyContext = new CompanyContext();
        companyContext.Set(CompanyA);
        await using var context = run.Context(CompanyA);
        var adapter = new InventoryLabelCodeRegisterAdapter(new InventoryLabelCodeRegisterReadPort(context, companyContext));
        IPurchaseLabelCodeRegisterReadPortV1 receipt = adapter;
        IManufacturingLabelCodeRegisterReadPortV1 output = adapter;

        var held = await receipt.RegisteredAsync(CompanyA, ["syn-reg-1", "SYN-REG-1", "SYN-REG-FOREIGN", "SYN-REG-FREE"], default);
        Assert.Equal(["SYN-REG-1"], held);
        Assert.Contains("syn-reg-1", held);
        Assert.Equal(["SYN-REG-2"], await output.RegisteredAsync(CompanyA, ["SYN-REG-2"], default));
        Assert.Empty(await output.RegisteredAsync(CompanyA, [], default));
        Assert.Empty(context.ChangeTracker.Entries());

        // Another company's question is refused; an empty answer would read as "free".
        await Assert.ThrowsAsync<InvalidOperationException>(() => receipt.RegisteredAsync(CompanyB, ["SYN-REG-FOREIGN"], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new InventoryLabelCodeRegisterReadPort(context, new CompanyContext())
            .RegisteredAsync(CompanyA, ["SYN-REG-1"]));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Labels"));
    }
}

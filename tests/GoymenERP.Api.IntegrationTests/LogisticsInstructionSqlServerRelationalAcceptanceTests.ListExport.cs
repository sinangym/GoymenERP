using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039 (KLN-D152): the loading instruction list as a file on real SQL Server. SENTETIK / NOT_ENV.</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_loading_instruction_list_leaves_with_its_status_filter_for_its_own_company_only()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        Guid id;
        await using (var a = run.Store(CompanyA))
        {
            id = (await a.Store.StoreInstructionAsync(run.Envelope("k-create"), Hash("create-1"), Day, () => Instruction(owners))).Instruction.Instruction.Id;
        }

        const string export = $"{LogisticsEndpoints.InstructionsPath}/export?format=csv";
        using (var reader = run.Factory.CreateClientFor(await run.GrantAsync(TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.InstructionsRead), CompanyA))
        {
            var file = await ListExportEvidence.CsvAsync(reader, export + "&status=Draft");
            Assert.Equal((2, "Talimat,Durum,İndirme kaydı,İş tarihi,Müşteri kimliği,Satır,Oluşturulma"), (file.Length, file[0]));
            Assert.StartsWith($"{id:D},Taslak,,", file[1], StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(reader, export + "&status=Issued"));
            await ListExportEvidence.RefusedAsync(reader, export + "&status=x", HttpStatusCode.BadRequest);
        }

        using (var other = run.Factory.CreateClientFor(await run.GrantAsync(TestUsers.CompanyB, CompanyB, LogisticsPermissionManifestV1.InstructionsRead), CompanyB))
        {
            Assert.Single(await ListExportEvidence.CsvAsync(other, export));
        }

        using (var ungranted = run.Factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
        {
            await ListExportEvidence.RefusedAsync(ungranted, export, HttpStatusCode.Forbidden);
        }

        Assert.Equal([("list.yukleme-talimatlari", 1), ("list.yukleme-talimatlari", 0), ("list.yukleme-talimatlari", 0)],
            (await ListExportEvidence.RecordsAsync(run.Factory.DatabaseConnectionString)).Select(record => (record.List, record.Rows)));
    }
}

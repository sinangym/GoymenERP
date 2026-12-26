using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039 (KLN-D152): a reference list as a file on real SQL Server. SENTETIK / NOT_ENV.</summary>
public sealed partial class SettingsReferenceListSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_reference_list_leaves_for_its_own_company_under_its_own_read_right()
    {
        await using var run = await HostRun.StartAsync();
        using var editor = run.Client(await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage), CompanyA);
        using var viewer = run.Client(await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead), CompanyA);
        using var other = run.Client(await run.GrantAsync(TestUsers.CompanyB, CompanyB, Manage), CompanyB);
        await run.CommandAsync(editor, Expenses + "/entries", "create", new CreateSettingsReferenceListEntryRequestV1("NAKLIYE", "SENTETIK nakliye", "SENTETIK"));

        var file = await ListExportEvidence.CsvAsync(editor, Expenses + "/export?format=csv");
        Assert.Equal((2, "Kod,Ad,Durum,Sürüm,Kaydeden,Kayıt zamanı"), (file.Length, file[0]));
        Assert.StartsWith("NAKLIYE,SENTETIK nakliye,Aktif,1,", file[1], StringComparison.Ordinal);
        Assert.Single(await ListExportEvidence.CsvAsync(other, Expenses + "/export?format=csv"));
        await ListExportEvidence.RefusedAsync(viewer, Expenses + "/export?format=csv", HttpStatusCode.Forbidden);
        await ListExportEvidence.RefusedAsync(editor, Root + "/paint-colors/export?format=csv", HttpStatusCode.Forbidden);
        await ListExportEvidence.RefusedAsync(editor, Expenses + "/export?format=csv&status=Active", HttpStatusCode.BadRequest);
        Assert.Equal(2, await run.CountAsync($"""
            SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [PermissionCode] = N'{Manage}' AND [EntityId] IN
                (SELECT CONVERT(nvarchar(36), [Id]) FROM [reporting].[ExportRecords] WHERE [ReportId] = N'list.ayar-expense-types')
            """));
    }
}

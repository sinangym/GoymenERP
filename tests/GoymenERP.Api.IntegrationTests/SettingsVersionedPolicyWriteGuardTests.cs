using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SettingsVersionedPolicyWriteGuardTests
{
    [Theory]
    [InlineData("gateway", false)] [InlineData("gateway", true)]
    [InlineData("route", false)] [InlineData("route", true)]
    [InlineData("calendar", false)] [InlineData("calendar", true)]
    [InlineData("deadline", false)] [InlineData("deadline", true)]
    public async Task Existing_policy_payload_cannot_change_under_the_same_immutable_version(string kind, bool asyncSave)
    {
        var companyId = Guid.NewGuid();
        var company = new CompanyContext(); company.Set(companyId);
        using var database = new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>()
            .UseSqlServer("Server=127.0.0.1,1;Database=NOT_OPENED;Integrated Security=True;TrustServerCertificate=True").Options, company);
        object row = kind switch
        {
            "gateway" => new AiGatewayPolicyVersionRow { CompanyId = companyId, Version = 1, MaxUnitsPerRequest = 1 },
            "route" => new AiGatewayModelRouteRow { CompanyId = companyId, Version = 1, TaskKind = 1, DataClass = 1, ModelDeployment = "SENTETIK-old" },
            "calendar" => new LegalDeadlineCalendarVersionRow { CompanyId = companyId, Version = 1, Reason = "SENTETIK-old" },
            _ => new LegalDeadlineCalendarEntryRow { CompanyId = companyId, Version = 1, Obligation = 1, DueDayOfMonth = 15 }
        };
        database.Attach(row);
        switch (row)
        {
            case AiGatewayPolicyVersionRow policy: policy.MaxUnitsPerRequest = 2; break;
            case AiGatewayModelRouteRow route: route.ModelDeployment = "SENTETIK-new"; break;
            case LegalDeadlineCalendarVersionRow calendar: calendar.Reason = "SENTETIK-new"; break;
            case LegalDeadlineCalendarEntryRow deadline: deadline.DueDayOfMonth = 20; break;
        }
        var failure = asyncSave
            ? await Assert.ThrowsAsync<InvalidOperationException>(() => database.SaveChangesAsync())
            : Assert.Throws<InvalidOperationException>(() => database.SaveChanges());
        Assert.Equal("Ayarlar kaydı değiştirilemez; yeni sürüm yazılır.", failure.Message);
        Assert.Equal(System.Data.ConnectionState.Closed, database.Database.GetDbConnection().State);
    }
}

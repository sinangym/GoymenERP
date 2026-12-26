using System.Net;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SettingsSalesContractDiscountLimitSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// FNS-D260 (c): changing the journal General Manager limit keeps the old and the new value as two versions, each with the
    /// person, the time and its reason; the audit of the change names the previous limit; a blank reason is refused and stores
    /// nothing. Synthetic amounts on real SQL Server.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D260_a_journal_GM_limit_change_keeps_old_and_new_value_person_time_and_a_required_reason()
    {
        await using var run = await HostRun.StartAsync();
        using var editor = run.Client(await run.GrantAsync(TestUsers.CompanyA, CompanyA, JournalGmManage), CompanyA);
        var before = DateTimeOffset.UtcNow.AddMinutes(-1);
        await run.CommandAsync(editor, JournalGmRoot + "/versions", "gm-d260-first",
            new RecordAccountingJournalGmApprovalLimitRequestV1("0", "1234.50", "SENTETIK ilk limit"));

        foreach (var blank in new[] { "", "   " })
        {
            using var refused = await editor.SendAsync(Json(JournalGmRoot + "/versions", $"gm-d260-blank-{blank.Length}",
                new RecordAccountingJournalGmApprovalLimitRequestV1("1", "2000.00", blank)));
            await ProblemAsync(refused, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.ReasonRequired);
        }
        Assert.Equal("1", (await ReadJournalGmAsync(editor)).Version);

        await run.CommandAsync(editor, JournalGmRoot + "/versions", "gm-d260-change",
            new RecordAccountingJournalGmApprovalLimitRequestV1("1", "2000.00", "SENTETIK limit artışı"));
        var read = await ReadJournalGmAsync(editor);
        Assert.Equal(("2", "2000.00"), (read.Version, read.LimitTl));
        Assert.Equal([("2", "2000.00", "SENTETIK limit artışı"), ("1", "1234.50", "SENTETIK ilk limit")],
            read.Versions.Select(version => (version.Version, version.LimitTl, version.Reason)));
        Assert.All(read.Versions, version =>
        {
            Assert.True(Guid.TryParse(version.RecordedBy, out var person) && person != Guid.Empty);
            Assert.InRange(version.RecordedAtUtc, before, DateTimeOffset.UtcNow.AddMinutes(1));
        });
        Assert.Equal(read.Versions[0].RecordedBy, read.Versions[1].RecordedBy);
        Assert.Equal(2, await run.CountAsync(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.AccountingJournalGmApprovalLimit'"));
        Assert.Equal(1, await run.CountAsync(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.AccountingJournalGmApprovalLimit' "
            + "AND [AfterJson] LIKE N'%1234.5%' AND [AfterJson] LIKE N'%2000%'"));
    }
}

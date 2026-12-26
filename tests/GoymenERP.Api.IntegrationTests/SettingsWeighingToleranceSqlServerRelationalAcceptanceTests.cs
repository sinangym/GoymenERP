using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Weighing_tolerances_start_at_the_decided_percents_record_versions_and_the_migrations_Down_refuses_while_they_exist()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsSalesPolicyPermissionManifestV1.DeliveryToleranceManage);
        using var editor = run.Client(subject, CompanyA);
        using var foreign = run.Client(subject, CompanyB);
        const string root = "/api/v1/settings/company-policies/weighing-tolerances";
        var guard = Assert.IsType<SqlOperation>(new AddWeighingTolerancePolicies().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var initial = await editor.GetFromJsonAsync<WeighingTolerancesViewV1>(root);
        Assert.Equal(CompanyA, initial!.CompanyId);
        // Only the three decided rates have a start value (SAT-D344, SAT-D531, SAT-D532); the bands are empty until recorded (OPEN-004).
        Assert.Equal([("excess-approval", "0.5", "0"), ("shortfall-approval", "3", "0"), ("residue-approval", "0.5", "0"), ("band-warning", null, "0"), ("band-approval", null, "0"),
            ("band-block", null, "0")], initial.Percents.Select(percent => (percent.Name, percent.Percent, percent.Version)).ToArray());
        using (var denied = await foreign.GetAsync(root)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        foreach (var (name, percent) in new[] { ("shortfall-approval", "100.1"), ("shortfall-approval", "3,5"), ("band-warning", "0"),
                     ("excess-approval", "0"), ("unknown", "3") })
            using (var invalid = await editor.SendAsync(Json($"{root}/{name}/versions", $"weighing-{name}-{percent}".Replace(',', '-'),
                       new RecordWeighingToleranceRequestV1("0", percent, "SENTETIK oran"))))
                await ProblemAsync(invalid, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.RequestInvalid);
        await run.CommandAsync(editor, root + "/band-approval/versions", "weighing-band-approval",
            new RecordWeighingToleranceRequestV1("0", "2", "SENTETIK bant"));
        using (var notRising = await editor.SendAsync(Json(root + "/band-warning/versions", "weighing-band-order",
                   new RecordWeighingToleranceRequestV1("0", "2", "SENTETIK oran"))))
            await ProblemAsync(notRising, HttpStatusCode.UnprocessableEntity, CompanyPolicyProblemCodesV1.WeighingBandsNotRising);

        var shortfall = new RecordWeighingToleranceRequestV1("0", "2.5", "SENTETIK eksik oranı");
        await run.CommandAsync(editor, root + "/shortfall-approval/versions", "weighing-shortfall", shortfall);
        await run.CommandAsync(editor, root + "/shortfall-approval/versions", "weighing-shortfall", shortfall, replay: true);

        // SAT-D532: zero is a residue rate (each residue is approved alone); its own migration guards it.
        var residueGuard = Assert.IsType<SqlOperation>(new AddWeighingResidueTolerancePolicy().DownOperations[0]).Sql;
        await run.ExecuteAsync(residueGuard);
        await run.CommandAsync(editor, root + "/residue-approval/versions", "weighing-residue",
            new RecordWeighingToleranceRequestV1("0", "0", "SENTETIK artık oranı"));
        Assert.Equal(52720, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(residueGuard))).Number);

        var current = await editor.GetFromJsonAsync<WeighingTolerancesViewV1>(root);
        Assert.Equal(("2.5", "1"), current!.Percents.Where(percent => percent.Name == "shortfall-approval")
            .Select(percent => (percent.Percent, percent.Version)).Single());
        Assert.Equal(("0", "1"), current.Percents.Where(percent => percent.Name == "residue-approval")
            .Select(percent => (percent.Percent, percent.Version)).Single());
        Assert.Equal(3, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.WeighingTolerance'"));
        Assert.Equal(52688, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [Theory]
    [InlineData(false, "THROW 52688")]
    [InlineData(true, "THROW 52720")]
    public void Weighing_tolerance_migration_is_constraint_only_and_Down_first_guards_recorded_percents(bool residue, string guard)
    {
        Migration migration = residue ? new AddWeighingResidueTolerancePolicy() : new AddWeighingTolerancePolicies();
        Assert.All(migration.UpOperations, operation => Assert.True(operation is DropCheckConstraintOperation or AddCheckConstraintOperation));
        Assert.Contains(guard, Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
}

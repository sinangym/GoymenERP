using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ASSUMPTION-GECDEVIR-1 (YOL-D152): the late-transfer last day as a versioned company policy on the existing
/// opening-period authority — the decided default as version 0, a reason, expected version, replay, audit, the provider
/// Finance reads, the value CHECK and the forward-fix Down (THROW 52780). SENTETIK data only.
/// </summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    private const string LastDayRoot = "/api/v1/settings/company-policies/finance-opening-late-transfer-last-day";

    [SqlServerFact]
    public async Task The_late_transfer_last_day_starts_at_the_decided_default_records_versions_and_the_migrations_Down_refuses_while_one_exists()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        using var editor = run.Client(subject, CompanyA);
        using var foreign = run.Client(subject, CompanyB);
        var guard = Assert.IsType<SqlOperation>(new AddFinanceOpeningLateTransferLastDayPolicy().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var initial = await editor.GetFromJsonAsync<FinanceOpeningLateTransferLastDayViewV1>(LastDayRoot);
        Assert.Equal((CompanyA, new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 15), "0"),
            (initial!.CompanyId, initial.LastDay, initial.DecidedDefaultLastDay, initial.Version));
        Assert.Empty(initial.Versions);
        using (var denied = await foreign.GetAsync(LastDayRoot)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await using (var port = run.Port(CompanyA))
        {
            var answer = await ((ISettingsFinanceOpeningLateTransferDeadlineProviderV1)port.Value).GetOpeningLateTransferDeadlineAsync(CompanyA);
            Assert.Equal((new DateOnly(2027, 1, 15), 0L), (answer.LastDay, answer.Version));
        }

        using (var outside = await editor.SendAsync(Json(LastDayRoot + "/versions", "last-day-outside",
                   new RecordFinanceOpeningLateTransferLastDayRequestV1("0", new DateOnly(2031, 1, 1), "SENTETIK"))))
            await ProblemAsync(outside, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.RequestInvalid);
        using (var reasonless = await editor.SendAsync(Json(LastDayRoot + "/versions", "last-day-reasonless",
                   new RecordFinanceOpeningLateTransferLastDayRequestV1("0", new DateOnly(2027, 1, 10), " "))))
            await ProblemAsync(reasonless, HttpStatusCode.BadRequest, CompanyPolicyProblemCodesV1.ReasonRequired);
        var earlier = new RecordFinanceOpeningLateTransferLastDayRequestV1("0", new DateOnly(2027, 1, 10), "SENTETIK erken kapanış");
        await run.CommandAsync(editor, LastDayRoot + "/versions", "last-day-earlier", earlier);
        await run.CommandAsync(editor, LastDayRoot + "/versions", "last-day-earlier", earlier, replay: true);
        using (var mismatch = await editor.SendAsync(Json(LastDayRoot + "/versions", "last-day-earlier",
                   earlier with { LastDay = new DateOnly(2027, 1, 11) })))
            await ProblemAsync(mismatch, HttpStatusCode.Conflict, CompanyPolicyProblemCodesV1.IdempotencyConflict);
        using (var stale = await editor.SendAsync(Json(LastDayRoot + "/versions", "last-day-stale", earlier)))
            await ProblemAsync(stale, HttpStatusCode.Conflict, CompanyPolicyProblemCodesV1.VersionConflict);
        await run.CommandAsync(editor, LastDayRoot + "/versions", "last-day-later",
            new RecordFinanceOpeningLateTransferLastDayRequestV1("1", new DateOnly(2027, 1, 31), "SENTETIK uzatma"));

        var current = await editor.GetFromJsonAsync<FinanceOpeningLateTransferLastDayViewV1>(LastDayRoot);
        Assert.Equal((new DateOnly(2027, 1, 31), "2"), (current!.LastDay, current.Version));
        Assert.Equal([("2", new DateOnly(2027, 1, 31), "SENTETIK uzatma"), ("1", new DateOnly(2027, 1, 10), "SENTETIK erken kapanış")],
            current.Versions.Select(version => (version.Version, version.LastDay, version.Reason)).ToArray());
        Assert.All(current.Versions, version => Assert.False(string.IsNullOrWhiteSpace(version.RecordedBy)));
        Assert.Equal(2, await run.CountAsync(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.FinanceOpeningLateTransferLastDay'"));
        Assert.Equal(20270131, await run.CountAsync(
            "SELECT [WholeNumberValue] FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] = 'finance.opening-late-transfer-last-day' AND [Version] = 2"));
        await using (var port = run.Port(CompanyA))
        {
            var answer = await ((ISettingsFinanceOpeningLateTransferDeadlineProviderV1)port.Value).GetOpeningLateTransferDeadlineAsync(CompanyA);
            Assert.Equal((new DateOnly(2027, 1, 31), 2L), (answer.LastDay, answer.Version));
            var other = await Assert.ThrowsAsync<SettingsPrerequisiteException>(() =>
                ((ISettingsFinanceOpeningLateTransferDeadlineProviderV1)port.Value).GetOpeningLateTransferDeadlineAsync(CompanyB));
            Assert.Equal(CompanyPolicyProblemCodesV1.AccessDenied, other.Code);
        }

        // The value CHECK: an impossible day, a day outside the bounds and another value column are refused by the database.
        foreach (var values in new[] { "20270230, NULL", "20310101, NULL", "20270120, 1" })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                "INSERT INTO [settings].[CompanyPolicyVersions] ([CompanyId],[PolicyKey],[Version],[WholeNumberValue],[BooleanValue],"
                + $"[RecordedAtUtc],[RecordedBy],[Reason]) VALUES ('{CompanyA:D}','finance.opening-late-transfer-last-day',3,{values},"
                + "SYSUTCDATETIME(),N'SENTETIK',N'SENTETIK')"));
            Assert.Equal(547, refused.Number);
        }

        var downRefused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52780, downRefused.Number);
        Assert.Equal(2, await run.CountAsync(
            "SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] = 'finance.opening-late-transfer-last-day'"));
    }

    /// <summary>
    /// inceleme: one valid sample row per policy key. The test fails with a clear message when the code knows a key without a
    /// sample here; the keys come from <see cref="CompanyPolicyKeysV1"/>, never from a hand-written list.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> PolicySamples = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CompanyPolicyKeysV1.FinanceOpeningPeriod] = "[BooleanValue] = 1",
        [CompanyPolicyKeysV1.ManufacturingIncludeScrapCost] = "[BooleanValue] = 0",
        [CompanyPolicyKeysV1.ManufacturingDueDateBuffer] = "[WholeNumberValue] = 3",
        [CompanyPolicyKeysV1.NotificationActiveDays] = "[WholeNumberValue] = 30",
        [CompanyPolicyKeysV1.WorkApprovalDurationHours] = "[WholeNumberValue] = 4",
        [CompanyPolicyKeysV1.WorkApprovalDurationBusinessDays] = "[WholeNumberValue] = 2",
        [CompanyPolicyKeysV1.WorkDigestTimeMorning] = "[WholeNumberValue] = 540",
        [CompanyPolicyKeysV1.WorkDigestTimeMidday] = "[WholeNumberValue] = 780",
        [CompanyPolicyKeysV1.WorkDigestTimeEvening] = "[WholeNumberValue] = 1020",
        [CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay] = "[WholeNumberValue] = 20270115",
        [CompanyPolicyKeysV1.SalesSubcontractTaxDefault] = "[VatApplies] = 1, [VatPercent] = 20, [WithholdingApplies] = 0",
        [CompanyPolicyKeysV1.PurchasingSubcontractTaxDefault] = "[VatApplies] = 1, [VatPercent] = 20, [WithholdingApplies] = 1, [WithholdingPercent] = 50",
        [CompanyPolicyKeysV1.SalesContractDiscountLimit] = "[PercentValue] = 10",
        // Combined opening base: the FNS-D136 journal GM approval limit (a TL amount ≥ 0 in AmountValue, every other column null).
        [CompanyPolicyKeysV1.AccountingJournalGmApprovalLimit] = "[AmountValue] = 1000.00",
        [CompanyPolicyKeysV1.FinanceEmployeeAdvancePolicy] = "[WholeNumberValue] = 30, [CurrencyId] = 'b7410000-0000-4000-8000-000000000001', [AmountText] = '1000'",
        [CompanyPolicyKeysV1.WeighingExcessApproval] = "[PercentValue] = 2",
        [CompanyPolicyKeysV1.WeighingShortfallApproval] = "[PercentValue] = 0",
        [CompanyPolicyKeysV1.WeighingResidueApproval] = "[PercentValue] = 0",
        [CompanyPolicyKeysV1.WeighingBandWarning] = "[PercentValue] = 1",
        [CompanyPolicyKeysV1.WeighingBandApproval] = "[PercentValue] = 2",
        [CompanyPolicyKeysV1.WeighingBandBlock] = "[PercentValue] = 3",
    };

    [SqlServerFact]
    public async Task Every_policy_key_the_code_knows_stores_one_valid_version_and_the_last_day_Down_restores_the_previous_list()
    {
        await using var run = await HostRun.StartAsync();
        var declared = typeof(CompanyPolicyKeysV1).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string)).Select(field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(declared, CompanyPolicyKeysV1.All.Order(StringComparer.Ordinal).ToArray());
        foreach (var key in CompanyPolicyKeysV1.All)
        {
            Assert.True(PolicySamples.ContainsKey(key),
                $"Policy key '{key}' has no sample value in PolicySamples; add one so every key the code knows is proven storable.");
            await run.ExecuteAsync(InsertPolicy(key, 1));
        }

        Assert.Equal(CompanyPolicyKeysV1.All.Count, await run.CountAsync(
            "SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [Reason] = N'SENTETIK tum anahtarlar'"));

        // The Down refuses (52780) while a last-day row exists, and changes nothing.
        var migration = new AddFinanceOpeningLateTransferLastDayPolicy();
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(Sql(migration.DownOperations)));
        Assert.Equal(52780, refused.Number);
        await run.ExecuteAsync(InsertPolicy(CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay, 2));

        // Without one, the Down restores the previous list: every other key is still accepted, the last day is refused.
        await run.ExecuteAsync(
            "DELETE FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] = 'finance.opening-late-transfer-last-day'");
        await run.ExecuteAsync(Sql(migration.DownOperations));
        foreach (var key in CompanyPolicyKeysV1.All.Where(key => key != CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay))
            await run.ExecuteAsync(InsertPolicy(key, 2));
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            InsertPolicy(CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay, 1)))).Number);

        // Up again (pure DDL) accepts the last day once more.
        await run.ExecuteAsync(Sql(migration.UpOperations));
        await run.ExecuteAsync(InsertPolicy(CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay, 1));
    }

    private static string InsertPolicy(string key, int version)
    {
        var columns = PolicySamples[key].Split(", ").Select(pair => pair.Split(" = ")).ToArray();
        return "INSERT INTO [settings].[CompanyPolicyVersions] ([CompanyId],[PolicyKey],[Version],[RecordedAtUtc],[RecordedBy],[Reason],"
            + string.Join(",", columns.Select(column => column[0])) + $") VALUES ('{CompanyA:D}','{key}',{version},SYSUTCDATETIME(),"
            + "N'SENTETIK',N'SENTETIK tum anahtarlar'," + string.Join(",", columns.Select(column => column[1])) + ")";
    }

    /// <summary>The migration's operations as one batch (its guard first): constraint drops/adds and raw SQL only.</summary>
    private static string Sql(IEnumerable<MigrationOperation> operations) => string.Join("\n", operations.Select(operation => operation switch
    {
        SqlOperation sql => sql.Sql,
        DropCheckConstraintOperation drop => $"ALTER TABLE [{drop.Schema}].[{drop.Table}] DROP CONSTRAINT [{drop.Name}];",
        AddCheckConstraintOperation add => $"ALTER TABLE [{add.Schema}].[{add.Table}] ADD CONSTRAINT [{add.Name}] CHECK ({add.Sql});",
        _ => throw new InvalidOperationException($"Unexpected operation {operation.GetType().Name} in the last-day migration."),
    }));

    [Fact]
    public void The_late_transfer_last_day_migration_is_constraint_only_and_its_Down_first_guards_recorded_days()
    {
        var migration = new AddFinanceOpeningLateTransferLastDayPolicy();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52780", guard, StringComparison.Ordinal);
        Assert.Contains("'finance.opening-late-transfer-last-day'", guard, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        var key = Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            operation => operation.Name == "CK_SettingsCompanyPolicyVersions_Key");
        Assert.Contains("'finance.opening-late-transfer-last-day'", key.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_late_transfer_last_day_is_stored_as_yyyyMMdd_and_read_back_only_within_its_bounds()
    {
        Assert.Equal(20270115, SettingsFinanceOpeningLateTransferDefaultsV1.ToStoredValue(new DateOnly(2027, 1, 15)));
        Assert.True(SettingsFinanceOpeningLateTransferDefaultsV1.TryFromStoredValue(20261231, out var day));
        Assert.Equal(new DateOnly(2026, 12, 31), day);
        Assert.All(new[] { 0, -1, 20270230, 20271301, 20251231, 20310101, 2027011 },
            value => Assert.False(SettingsFinanceOpeningLateTransferDefaultsV1.TryFromStoredValue(value, out _)));
    }
}

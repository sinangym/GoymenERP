using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// K-109 (merge trial 7): AddEmployeeAdvancePolicy (İP-15) and AddWeighingTolerancePolicies (SAT-D344/D531) each rebuilt the
/// CompanyPolicyVersions key and value checks without the other's keys. RebuildCompanyPolicyKeyAndValueChecks, last in the
/// Settings chain, rebuilds them from the merged model. On real SQL every key of both lanes is written, an unknown key and an
/// out-of-rule value are refused by the database (547), and the Down refuses with 52777 while an İP-15 row exists. SENTETIK only.
/// </summary>
public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_combined_policy_checks_keep_both_lanes_keys_refuse_foreign_shapes_and_their_down_refuses_while_an_advance_row_exists()
    {
        await using var run = await HostRun.StartAsync();
        var currency = SettingsCurrencyIdentitiesV1.TurkishLira;
        string Insert(string key, int version, string values) => $"""
            INSERT INTO [settings].[CompanyPolicyVersions]
                ([CompanyId], [PolicyKey], [Version], [WholeNumberValue], [AmountValue], [CurrencyId], [AmountText], [PercentValue], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', '{key}', {version}, {values}, SYSUTCDATETIME(), N'SENTETIK', N'SENTETIK birleşik kısıt')
            """;

        await run.ExecuteAsync(Insert("finance.employee-advance-policy", 1, $"30, NULL, '{currency:D}', '10000', NULL"));
        await run.ExecuteAsync(Insert("accounting.journal-gm-approval-limit", 1, "NULL, 2500.00, NULL, NULL, NULL"));
        string[] weighing = ["logistics.weighing-excess-approval", "logistics.weighing-shortfall-approval",
            "logistics.weighing-band-warning", "logistics.weighing-band-approval", "logistics.weighing-band-block",
            "logistics.weighing-residue-approval"];
        foreach (var key in weighing)
        {
            await run.ExecuteAsync(Insert(key, 1, "NULL, NULL, NULL, NULL, 3.00"));
        }

        Assert.Equal(8, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] IN "
            + "(N'finance.employee-advance-policy', N'accounting.journal-gm-approval-limit', N'logistics.weighing-excess-approval', "
            + "N'logistics.weighing-shortfall-approval', N'logistics.weighing-band-warning', N'logistics.weighing-band-approval', "
            + "N'logistics.weighing-band-block', N'logistics.weighing-residue-approval')"));

        foreach (var (key, values) in new[]
        {
            ("sentetik.unknown-policy", "NULL, NULL, NULL, NULL, 3.00"),                            // a key neither lane knows
            ("logistics.weighing-excess-approval", "NULL, NULL, NULL, NULL, 0.00"),                 // only the shortfall may be zero
            ("logistics.weighing-band-block", "NULL, NULL, NULL, NULL, 101.00"),                    // above one hundred percent
            ("logistics.weighing-shortfall-approval", "NULL, NULL, NULL, NULL, NULL"),              // a weighing key without a percent
            ("finance.employee-advance-policy", $"0, NULL, '{currency:D}', '10000', NULL"),         // zero open days
            ("accounting.journal-gm-approval-limit", "NULL, -1, NULL, NULL, NULL"),                 // a negative GM limit
        })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(Insert(key, 2, values)));
            Assert.Equal(547, refused.Number);
        }

        var down = Assert.IsType<SqlOperation>(new RebuildCompanyPolicyKeyAndValueChecks().DownOperations[0]).Sql;
        Assert.Equal(52777, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(down))).Number);
        Assert.Equal(8, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CompanyPolicyVersions] WHERE [CompanyId] = '"
            + CompanyA.ToString("D") + "' AND [RecordedBy] = N'SENTETIK' AND [Reason] = N'SENTETIK birleşik kısıt'"));

        // Without an İP-15 row the guard lets the Down narrow the checks back to the weighing-residue migration's lists.
        await run.ExecuteAsync("DELETE FROM [settings].[CompanyPolicyVersions] WHERE [PolicyKey] IN "
            + "(N'finance.employee-advance-policy', N'accounting.journal-gm-approval-limit')");
        await run.ExecuteAsync(down);
        foreach (var operation in new RebuildCompanyPolicyKeyAndValueChecks().DownOperations.Skip(1))
        {
            await run.ExecuteAsync(operation switch
            {
                DropCheckConstraintOperation drop => $"ALTER TABLE [settings].[CompanyPolicyVersions] DROP CONSTRAINT [{drop.Name}]",
                AddCheckConstraintOperation add => $"ALTER TABLE [settings].[CompanyPolicyVersions] ADD CONSTRAINT [{add.Name}] CHECK ({add.Sql})",
                _ => throw new InvalidOperationException(operation.GetType().Name),
            });
        }

        var narrowed = await Assert.ThrowsAsync<SqlException>(() =>
            run.ExecuteAsync(Insert("finance.employee-advance-policy", 1, $"30, NULL, '{currency:D}', '10000', NULL")));
        Assert.Equal(547, narrowed.Number);
        await run.ExecuteAsync(Insert("logistics.weighing-residue-approval", 2, "NULL, NULL, NULL, NULL, 1.00"));
    }
}

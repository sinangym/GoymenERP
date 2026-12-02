using System.Net;
using System.Net.Http.Json;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SettingsCompanyPolicySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Scheduled_limit_keeps_legacy_hash_and_null_replay_and_Down_refuses_only_explicit_retained_limits()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsAiGatewayPermissionsV1.Manage);
        using var editor = run.Client(subject, CompanyA);
        var guard = Assert.IsType<SqlOperation>(new AddAiScheduledMorningTaskPolicyLimit().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        const string reason = "SENTETIK legacy closed policy";
        var request = new RecordAiGatewayPolicyRequestV1("0", null, null, [], [], reason);
        await run.CommandAsync(editor, AiGatewayRoot + "/versions", "scheduled-limit-legacy", request);
        // Omission and explicit null must retain the pre-extension command hash and original terminal answer.
        await run.CommandAsync(editor, AiGatewayRoot + "/versions", "scheduled-limit-legacy", new
        {
            expectedVersion = "0", monthlyUsageCeiling = (long?)null, maxUnitsPerRequest = (int?)null,
            enabledFeatures = Array.Empty<string>(), routes = Array.Empty<RecordAiModelRouteV1>(), reason,
            maximumActiveMorningTasks = (int?)null,
        }, replay: true);
        var legacyHash = IdempotencyHash.ComputePayload(new
        {
            Key = "ai.gateway-policy", ExpectedVersion = 0L, MonthlyUsageCeiling = (long?)null,
            MaxUnitsPerRequest = (int?)null, Features = Array.Empty<string>(), Routes = Array.Empty<object>(), Reason = reason,
        });
        await using (var connection = new SqlConnection(run.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM [idempotency].[CommandExecutions] WHERE [CommandName]=N'settings.ai-gateway-policy.record.v1' AND [RequestHash]=@hash";
            command.Parameters.AddWithValue("@hash", legacyHash);
            Assert.Equal(1, (int)(await command.ExecuteScalarAsync())!);
        }
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[AiGatewayPolicyVersions] WHERE [MaximumActiveMorningTasks] IS NULL"));
        await run.ExecuteAsync(guard);
        using (var changed = await editor.SendAsync(Json(AiGatewayRoot + "/versions", "scheduled-limit-legacy",
                   request with { MaximumActiveMorningTasks = 2 })))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var explicitLimit = request with { ExpectedVersion = "1", MaximumActiveMorningTasks = 2 };
        await run.CommandAsync(editor, AiGatewayRoot + "/versions", "scheduled-limit-explicit", explicitLimit);
        await run.CommandAsync(editor, AiGatewayRoot + "/versions", "scheduled-limit-explicit", explicitLimit, replay: true);
        var view = await editor.GetFromJsonAsync<AiGatewayPolicyViewV1>(AiGatewayRoot);
        Assert.Equal(2, view!.MaximumActiveMorningTasks);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[AiGatewayPolicyVersions] WHERE [Version]=1 AND [MaximumActiveMorningTasks] IS NULL"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52374, refused.Number);
        var invalid = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE [settings].[AiGatewayPolicyVersions] SET [MaximumActiveMorningTasks]=0 WHERE [Version]=2"));
        Assert.Equal(547, invalid.Number);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[AiGatewayPolicyVersions] WHERE [Version]=2 AND [MaximumActiveMorningTasks]=2"));
        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType]=N'Settings.AiGatewayPolicy'"));
    }
}

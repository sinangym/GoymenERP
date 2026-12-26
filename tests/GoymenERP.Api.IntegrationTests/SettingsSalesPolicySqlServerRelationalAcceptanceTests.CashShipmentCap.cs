using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Peşin müşteri kuralı, Adım 1
/// against a REAL SQL Server through the REAL host: <c>sales.cash-shipment-weighing-difference-cap</c> (TL, per company, on the
/// shipment total including VAT) is recorded under the existing <c>settings.sales-approval-thresholds.manage</c> as one
/// reasoned, audited, versioned save; without a record the provider answers version 0 (not permissive); another company sees
/// nothing; the migration's Down refuses (52656) while a version exists. Every grant is a fresh synthetic role.
/// </summary>
public sealed partial class SettingsSalesPolicySqlServerRelationalAcceptanceTests
{
    private const string CapPath = Root + "/cash-shipment-weighing-difference-cap";
    private const int CapDownGuardNumber = 52656;

    [SqlServerFact]
    public async Task The_cash_shipment_weighing_difference_cap_is_recorded_read_isolated_and_guarded_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var (editorSubject, editorActor) = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Threshold);
        var (viewerSubject, _) = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, Tolerance);
        var (editorBSubject, editorBActor) = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Threshold);
        using var editor = run.Client(editorSubject, CompanyA);
        using var viewer = run.Client(viewerSubject, CompanyA);
        using var editorB = run.Client(editorBSubject, CompanyB);

        // Without a record: version "0" — not a permissive value.
        var empty = await run.JsonAsync(editor, CapPath);
        Assert.Equal(("0", 0), (empty.GetProperty("version").GetString(), empty.GetProperty("versions").GetArrayLength()));
        Assert.Equal(("0", 0L), await ProviderAsync(run, CompanyA, editorActor));
        using (var forbidden = await viewer.GetAsync(CapPath))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // The decided starting value is recorded as the first version, with its reason and decision reference.
        var record = new RecordCashShipmentWeighingDifferenceCapRequestV1("0", "10000", "SENTETIK başlangıç değeri",
            "SENTETIK onay kaydı 22 Aralık 2026");
        await run.CommandAsync(editor, $"{CapPath}/versions", "k-cap-1", record, HttpStatusCode.NoContent);
        await run.CommandAsync(editor, $"{CapPath}/versions", "k-cap-1", record, HttpStatusCode.NoContent, replayed: true);
        using (var stale = await editor.SendAsync(Json(HttpMethod.Post, $"{CapPath}/versions", "k-cap-stale", record)))
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, SalesPolicyProblemCodesV1.VersionConflict);
        using (var invalid = await editor.SendAsync(Json(HttpMethod.Post, $"{CapPath}/versions", "k-cap-bad",
                   record with { ExpectedVersion = "1", Amount = "-5" })))
            await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, SalesPolicyProblemCodesV1.RequestInvalid);
        await run.CommandAsync(editor, $"{CapPath}/versions", "k-cap-2",
            new RecordCashShipmentWeighingDifferenceCapRequestV1("1", "12500.50", "SENTETIK güncelleme"), HttpStatusCode.NoContent);

        var view = await run.JsonAsync(editor, CapPath);
        Assert.Equal("2", view.GetProperty("version").GetString());
        Assert.Equal(["10000|UserMaintained|SENTETIK onay kaydı 22 Aralık 2026", "12500.50|UserMaintained|"],
            view.GetProperty("versions").EnumerateArray().Select(version =>
                $"{version.GetProperty("amount").GetString()}|{version.GetProperty("sourceKind").GetString()}|"
                + version.GetProperty("decisionReference").GetString()));
        Assert.Equal(("12500.50", 2L), await ProviderAsync(run, CompanyA, editorActor));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EventType] = N'settings.cash-shipment-weighing-difference-cap.recorded.v1' "
            + "AND [CompanyId] = @c AND [PermissionCode] = @p", ("@c", CompanyA), ("@p", Threshold)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [settings].[CashShipmentWeighingDifferenceCapVersions] WHERE [CompanyId] = @c AND [Version] = 1 "
            + "AND [CapAmount] = 10000 AND [CapAmountScale] = 0 AND [CurrencyId] = @tl", ("@c", CompanyA),
            ("@tl", SettingsCurrencyIdentitiesV1.TurkishLira)));

        // Another company sees nothing of A's cap.
        var other = await run.JsonAsync(editorB, CapPath);
        Assert.Equal("0", other.GetProperty("version").GetString());
        Assert.Equal(("0", 0L), await ProviderAsync(run, CompanyB, editorBActor));

        // Forward fix: the Down refuses while a version exists; an empty store rolls back freely.
        var guard = Assert.IsType<SqlOperation>(new AddCashShipmentWeighingDifferenceCap().DownOperations[0]).Sql;
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(CapDownGuardNumber, refused.Number);
        await run.ExecuteAsync("DELETE FROM [settings].[CashShipmentWeighingDifferenceCapVersions];");
        await run.ExecuteAsync(guard);
    }

    private static async Task<(string Amount, long Version)> ProviderAsync(HostRun run, Guid company, string actor)
    {
        var companyContext = new CompanyContext();
        companyContext.Set(company);
        await using var context = run.SettingsContext(company);
        var provider = new SettingsSalesPolicyProviderV1(context, companyContext, new CapUser(actor, company));
        var answer = await provider.GetCashShipmentWeighingDifferenceCapAsync(CancellationToken.None);
        Assert.Equal((company, SettingsCurrencyIdentitiesV1.TurkishLira), (answer.CompanyId, answer.CurrencyId));
        Assert.Equal($"sales.cash-shipment-weighing-difference-cap:{answer.Version}", answer.VersionText);
        Assert.True(answer.VatIncluded);
        // The company is server context: a caller without access to it is refused.
        await using var other = run.SettingsContext(company);
        var refused = await Assert.ThrowsAsync<SettingsPrerequisiteException>(() =>
            new SettingsSalesPolicyProviderV1(other, companyContext, new CapUser(actor, company == CompanyA ? CompanyB : CompanyA))
                .GetCashShipmentWeighingDifferenceCapAsync(CancellationToken.None));
        Assert.Equal("settings_access_denied", refused.Code);
        return (answer.AmountText, answer.Version);
    }

    private sealed class CapUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}

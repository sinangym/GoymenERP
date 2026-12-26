using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>İP-15 / FNS-D145: real host/SQL evidence for the unseeded two-level cost centers (SENTETIK data only).</summary>
public sealed class SettingsCostCenterSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private const string Root = SettingsCostCenterEndpoints.CostCentersPath;
    private const string Manage = SettingsCostCenterPermissionManifestV1.Manage;
    private const string AuditCount = "SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Settings.CostCenter'";

    [SqlServerFact]
    public async Task Cost_centers_keep_two_levels_company_replay_version_authority_and_audit_on_real_sql()
    {
        await using var run = await HostRun.StartAsync();
        var editorSubject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        var viewerSubject = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, ErpPermissions.SalesDraftsRead);
        var otherSubject = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Manage);
        using var editor = run.Client(editorSubject, CompanyA);
        using var viewer = run.Client(viewerSubject, CompanyA);
        using var other = run.Client(otherSubject, CompanyB);

        var department = new CreateSettingsCostCenterRequestV1("Department", null, "URETIM", "SENTETIK Üretim", "SENTETIK oluşturma",
            "Production");
        using (var denied = await viewer.GetAsync(Root)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await viewer.SendAsync(Json(Root, "denied", department))) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Empty((await run.ReadAsync(editor)).CostCenters);
        using (var query = await editor.GetAsync(Root + "?companyId=" + CompanyB.ToString("D")))
            await ProblemAsync(query, HttpStatusCode.BadRequest, SettingsCostCenterProblemCodesV1.RequestInvalid);
        using (var noKey = Json(Root, "unused", department))
        {
            noKey.Headers.Remove("Idempotency-Key");
            using var refused = await editor.SendAsync(noKey);
            await ProblemAsync(refused, HttpStatusCode.BadRequest, SettingsCostCenterProblemCodesV1.CommandMetadataInvalid);
        }

        using (var noReason = await editor.SendAsync(Json(Root, "no-reason", department with { Reason = " " })))
            await ProblemAsync(noReason, HttpStatusCode.BadRequest, SettingsCostCenterProblemCodesV1.ReasonRequired);
        Assert.Equal(0, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenters]"));

        await run.CommandAsync(editor, Root, "department", department);
        await run.CommandAsync(editor, Root, "department", department, replay: true);
        using (var changed = await editor.SendAsync(Json(Root, "department", department with { Name = "SENTETIK başka" })))
            await ProblemAsync(changed, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.IdempotencyConflict);
        using (var duplicate = await editor.SendAsync(Json(Root, "duplicate", department)))
            await ProblemAsync(duplicate, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.CodeConflict);
        using (var shape = await editor.SendAsync(Json(Root, "shape", department with { Level = "Line" })))
            await ProblemAsync(shape, HttpStatusCode.BadRequest, SettingsCostCenterProblemCodesV1.RequestInvalid);
        // FNS-D145: a department is one of the seven kinds; a line carries none of its own.
        foreach (var kind in new string?[] { null, "Bakim", "production" })
        {
            using var badKind = await editor.SendAsync(Json(Root, "kind-" + kind, department with { Code = "K-1", DepartmentKind = kind }));
            await ProblemAsync(badKind, HttpStatusCode.BadRequest, SettingsCostCenterProblemCodesV1.RequestInvalid);
        }

        var dept = Assert.Single((await run.ReadAsync(editor)).CostCenters);
        Assert.Equal(("Department", "Production", (Guid?)null, "URETIM", true, "1"),
            (dept.Level, dept.DepartmentKind, dept.ParentId, dept.Code, dept.Active, dept.Version));
        using (var lineWithKind = await editor.SendAsync(Json(Root, "line-kind",
                   new CreateSettingsCostCenterRequestV1("Line", dept.Id, "HAT-K", "SENTETIK hat", "SENTETIK", "Production"))))
            await ProblemAsync(lineWithKind, HttpStatusCode.BadRequest, SettingsCostCenterProblemCodesV1.RequestInvalid);
        using (var orphan = await editor.SendAsync(Json(Root, "orphan",
                   new CreateSettingsCostCenterRequestV1("Line", Guid.NewGuid(), "HAT-1", "SENTETIK hat", "SENTETIK"))))
            await ProblemAsync(orphan, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.ParentInvalid);
        var line = new CreateSettingsCostCenterRequestV1("Line", dept.Id, "HAT-1", "SENTETIK Hat 1", "SENTETIK hat");
        await run.CommandAsync(editor, Root, "line", line);
        using (var nested = await editor.SendAsync(Json(Root, "nested", line with { Code = "HAT-1-A",
                   ParentId = (await run.ReadAsync(editor)).CostCenters[1].Id })))
            await ProblemAsync(nested, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.ParentInvalid);

        var listed = (await run.ReadAsync(editor)).CostCenters;
        Assert.Equal(["URETIM", "HAT-1"], listed.Select(row => row.Code));
        var lineView = listed[1];
        Assert.Equal(("Line", (string?)null, (Guid?)dept.Id), (lineView.Level, lineView.DepartmentKind, lineView.ParentId));

        var deptVersions = $"{Root}/{dept.Id:D}/versions";
        var lineVersions = $"{Root}/{lineView.Id:D}/versions";
        var deactivateDept = new RecordSettingsCostCenterRequestV1("1", "SENTETIK Üretim", false, "SENTETIK pasif");
        using (var busy = await editor.SendAsync(Json(deptVersions, "busy", deactivateDept)))
            await ProblemAsync(busy, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.HasActiveLines);
        await run.CommandAsync(editor, lineVersions, "line-off", new RecordSettingsCostCenterRequestV1("1", "SENTETIK Hat 1", false, "SENTETIK pasif"));
        await run.CommandAsync(editor, deptVersions, "dept-off", deactivateDept);
        await run.CommandAsync(editor, deptVersions, "dept-off", deactivateDept, replay: true);
        using (var stale = await editor.SendAsync(Json(deptVersions, "stale", deactivateDept)))
            await ProblemAsync(stale, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.VersionConflict);
        using (var underInactive = await editor.SendAsync(Json(lineVersions, "line-on",
                   new RecordSettingsCostCenterRequestV1("2", "SENTETIK Hat 1", true, "SENTETIK etkin"))))
            await ProblemAsync(underInactive, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.ParentInactive);
        using (var newUnderInactive = await editor.SendAsync(Json(Root, "line-2", line with { Code = "HAT-2" })))
            await ProblemAsync(newUnderInactive, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.ParentInactive);
        await run.CommandAsync(editor, deptVersions, "noop", deactivateDept with { ExpectedVersion = "2" });

        Assert.Equal(2, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenters]"));
        Assert.Equal(4, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenterVersions]"));
        Assert.Equal(4, await run.CountAsync(AuditCount));

        await using (var port = run.Port(CompanyA))
        {
            var lookup = await port.Value.GetAsync(CompanyA, lineView.Id);
            Assert.Equal(SettingsCostCenterLookupOutcomeV1.Inactive, lookup.Outcome);
            Assert.Equal((SettingsCostCenterLevelV1.Line, (Guid?)dept.Id, 2L, SettingsCostCenterDepartmentKindV1.Production),
                (lookup.CostCenter!.Level, lookup.CostCenter.ParentId, lookup.CostCenter.Version, lookup.CostCenter.DepartmentKind));
            Assert.Equal(SettingsCostCenterLookupOutcomeV1.NotFound, (await port.Value.GetAsync(CompanyA, Guid.NewGuid())).Outcome);
            // İP-15 review (#1500): an inactive line is not offered to an expense line.
            Assert.Empty((await port.Value.ListActiveLinesAsync(CompanyA))!);
        }

        Assert.Empty((await run.ReadAsync(other)).CostCenters);
        using (var foreign = await other.SendAsync(Json(deptVersions, "foreign", deactivateDept with { ExpectedVersion = "2", Active = true })))
            await ProblemAsync(foreign, HttpStatusCode.NotFound, SettingsCostCenterProblemCodesV1.EntryNotFound);
        using (var foreignParent = await other.SendAsync(Json(Root, "foreign-line", line with { Code = "HAT-B" })))
            await ProblemAsync(foreignParent, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.ParentInvalid);
        await using (var port = run.Port(CompanyB))
        {
            Assert.Equal(SettingsCostCenterLookupOutcomeV1.NotFound, (await port.Value.GetAsync(CompanyB, dept.Id)).Outcome);
            var refused = await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => port.Value.GetAsync(CompanyA, dept.Id));
            Assert.Equal(SettingsCostCenterProblemCodesV1.AccessDenied, refused.Code);
            Assert.Empty((await port.Value.ListActiveLinesAsync(CompanyB))!);
            Assert.Equal(SettingsCostCenterProblemCodesV1.AccessDenied,
                (await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => port.Value.ListActiveLinesAsync(CompanyA))).Code);
        }

        await run.CommandAsync(editor, deptVersions, "dept-on", deactivateDept with { ExpectedVersion = "2", Active = true });
        await run.CommandAsync(editor, lineVersions, "line-on-2", new RecordSettingsCostCenterRequestV1("2", "SENTETIK Hat 1", true, "SENTETIK etkin"));
        await using (var port = run.Port(CompanyA))
        {
            Assert.Equal(SettingsCostCenterLookupOutcomeV1.Found, (await port.Value.GetAsync(CompanyA, lineView.Id)).Outcome);
            var offered = Assert.Single((await port.Value.ListActiveLinesAsync(CompanyA))!);
            Assert.Equal((lineView.Id, SettingsCostCenterDepartmentKindV1.Production), (offered.Id, offered.DepartmentKind));
        }
        Assert.Equal(6, await run.CountAsync(AuditCount));

        // İP-15 review (#1500): an active line under a department made inactive around the service is not offered, and a
        // line the reader cannot read whole (no version) makes the whole list unavailable (null), never a partial one.
        await run.ExecuteAsync($"""
            INSERT INTO [settings].[CostCenterVersions] ([CompanyId], [EntryId], [Version], [Name], [Active], [RecordedAtUtc], [RecordedBy], [Reason])
            VALUES ('{CompanyA:D}', '{dept.Id:D}', 4, N'SENTETIK Üretim', 0, SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK');
            """);
        await using (var port = run.Port(CompanyA))
            Assert.Empty((await port.Value.ListActiveLinesAsync(CompanyA))!);
        await run.ExecuteAsync($"""
            INSERT INTO [settings].[CostCenters] ([CompanyId], [EntryId], [Level], [DepartmentKind], [ParentEntryId], [Code], [CreatedAtUtc], [CreatedBy])
            VALUES ('{CompanyA:D}', NEWID(), 'Line', NULL, '{dept.Id:D}', 'HAT-X', SYSDATETIMEOFFSET(), N'SENTETIK');
            """);
        await using (var port = run.Port(CompanyA))
            Assert.Null(await port.Value.ListActiveLinesAsync(CompanyA));
    }

    [SqlServerFact]
    public async Task The_cost_center_migration_Down_passes_on_an_empty_store_and_refuses_while_a_cost_center_exists()
    {
        await using var run = await HostRun.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCostCenters().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        using var client = run.Client(subject, CompanyA);
        await run.CommandAsync(client, Root, "guard",
            new CreateSettingsCostCenterRequestV1("Department", null, "SENTETIK", "SENTETIK", "SENTETIK", "Management"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52610, refused.Number);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenters]"));
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenterVersions]"));
    }

    [SqlServerFact]
    public async Task A_line_cannot_point_at_a_parent_of_another_company_in_the_store()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyB, CompanyB, Manage);
        using var client = run.Client(subject, CompanyB);
        await run.CommandAsync(client, Root, "b-dept",
            new CreateSettingsCostCenterRequestV1("Department", null, "DEPO", "SENTETIK Depo", "SENTETIK", "Warehouse"));
        var parent = Assert.Single((await run.ReadAsync(client)).CostCenters).Id;
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [settings].[CostCenters] ([CompanyId], [EntryId], [Level], [ParentEntryId], [Code], [CreatedAtUtc], [CreatedBy])
            VALUES ('{CompanyA:D}', '{Guid.NewGuid():D}', 'Line', '{parent:D}', 'HAT-X', SYSDATETIMEOFFSET(), N'SENTETIK');
            """));
        Assert.Equal(547, refused.Number);
        var noParent = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
            INSERT INTO [settings].[CostCenters] ([CompanyId], [EntryId], [Level], [ParentEntryId], [Code], [CreatedAtUtc], [CreatedBy])
            VALUES ('{CompanyB:D}', '{Guid.NewGuid():D}', 'Line', NULL, 'HAT-Y', SYSDATETIMEOFFSET(), N'SENTETIK');
            """));
        Assert.Equal(547, noParent.Number);
        foreach (var (level, kind, parentSql, code) in new[] { ("Department", "NULL", "NULL", "KX1"),
                     ("Department", "'Bakim'", "NULL", "KX2"), ("Line", "'Sales'", $"'{parent:D}'", "KX3") })
        {
            var kindRefused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync($"""
                INSERT INTO [settings].[CostCenters] ([CompanyId], [EntryId], [Level], [DepartmentKind], [ParentEntryId], [Code], [CreatedAtUtc], [CreatedBy])
                VALUES ('{CompanyB:D}', '{Guid.NewGuid():D}', '{level}', {kind}, {parentSql}, '{code}', SYSDATETIMEOFFSET(), N'SENTETIK');
                """));
            Assert.Equal(547, kindRefused.Number);
        }

        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenters]"));
    }

    /// <summary>
    /// K3-REVIEW-A P2-1 (#1471): adding a line waits for the department's application lock and decides on the state committed
    /// while it waited. Another session holds the lock, deactivates the department and commits; the waiting command then sees
    /// the inactive department and refuses, so no active line ever stands under an inactive department.
    /// </summary>
    [SqlServerFact]
    public async Task A_line_added_while_its_department_is_being_deactivated_waits_for_the_lock_and_is_refused()
    {
        await using var run = await HostRun.StartAsync();
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage);
        using var client = run.Client(subject, CompanyA);
        await run.CommandAsync(client, Root, "dept",
            new CreateSettingsCostCenterRequestV1("Department", null, "BAKIM", "SENTETIK Bakım", "SENTETIK", "Maintenance"));
        var department = Assert.Single((await run.ReadAsync(client)).CostCenters).Id;

        await using var holder = new SqlConnection(run.ConnectionString);
        await holder.OpenAsync();
        await using var held = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var acquire = new SqlCommand(
                   "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000; SELECT @r;",
                   holder, held))
        {
            acquire.Parameters.AddWithValue("@resource", CostCenterDepartmentLock.ResourceName(CompanyA, department));
            Assert.True((int)(await acquire.ExecuteScalarAsync())! >= 0);
        }

        var adding = client.SendAsync(Json(Root, "line-while-locked",
            new CreateSettingsCostCenterRequestV1("Line", department, "HAT-L", "SENTETIK hat", "SENTETIK")));
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(adding.IsCompleted);

        await using (var deactivate = new SqlCommand($"""
                   INSERT INTO [settings].[CostCenterVersions] ([CompanyId], [EntryId], [Version], [Name], [Active], [RecordedAtUtc], [RecordedBy], [Reason])
                   VALUES ('{CompanyA:D}', '{department:D}', 2, N'SENTETIK Bakım', 0, SYSDATETIMEOFFSET(), N'SENTETIK', N'SENTETIK pasif');
                   """, holder, held))
            await deactivate.ExecuteNonQueryAsync();
        await held.CommitAsync();

        using var refused = await adding;
        await ProblemAsync(refused, HttpStatusCode.Conflict, SettingsCostCenterProblemCodesV1.ParentInactive);
        Assert.Equal(1, await run.CountAsync("SELECT COUNT(*) FROM [settings].[CostCenters]"));
    }

    private static HttpRequestMessage Json(string path, string key, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", $"cost-center-{key}");
        return request;
    }

    [SqlServerFact]
    public async Task The_mapping_screen_reads_departments_and_expense_items_active_and_inactive_with_the_mapping_read_permission_only()
    {
        // İP-15 (C's posting account mapping screen): one read of the Settings departments (no lines) and expense items, active and
        // inactive, by code, with the ids the expense records carry; only the accounting mapping read permission is asked.
        await using var run = await HostRun.StartAsync();
        using var editor = run.Client(await run.GrantAsync(TestUsers.CompanyA, CompanyA, Manage), CompanyA);
        await run.GrantAsync(TestUsers.CompanyA, CompanyA, SettingsReferenceListPermissionManifestV1.PurchasingListsManage);
        using var reader = run.Client(await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA,
            GoymenERP.Modules.Accounting.Application.AccountingPostingAccountMappingPermissionNamesV1.Read), CompanyA);
        using var outsider = run.Client(TestUsers.CompanyB, CompanyB);
        const string Dimensions = AccountingEndpoints.ExpenseDimensionsPath;

        using (var empty = await reader.GetAsync(Dimensions))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            Assert.True(empty.Headers.CacheControl is { Private: true, NoStore: true });
            using var json = JsonDocument.Parse(await empty.Content.ReadAsStringAsync());
            Assert.Empty(json.RootElement.GetProperty("departments").EnumerateArray());
        }

        await run.CommandAsync(editor, Root, "dim-d1", new CreateSettingsCostCenterRequestV1("Department", null, "URETIM", "SENTETIK Üretim",
            "SENTETIK oluşturma", "Production"));
        await run.CommandAsync(editor, Root, "dim-d2", new CreateSettingsCostCenterRequestV1("Department", null, "IDARI", "SENTETIK İdari",
            "SENTETIK oluşturma", "Management"));
        var centers = (await run.ReadAsync(editor)).CostCenters;
        var production = centers.Single(x => x.Code == "URETIM");
        var management = centers.Single(x => x.Code == "IDARI");
        await run.CommandAsync(editor, Root, "dim-l1", new CreateSettingsCostCenterRequestV1("Line", production.Id, "HAT1", "SENTETIK Hat 1",
            "SENTETIK oluşturma", null));
        await run.CommandAsync(editor, $"{Root}/{management.Id:D}/versions", "dim-d2-off",
            new RecordSettingsCostCenterRequestV1(management.Version, management.Name, false, "SENTETIK pasif"));

        const string Types = SettingsReferenceListEndpoints.ReferenceListsPath + "/" + SettingsReferenceListKindsV1.ExpenseTypeSlug;
        await run.CommandAsync(editor, Types + "/entries", "dim-t1", new CreateSettingsReferenceListEntryRequestV1("YAKIT", "SENTETIK Yakıt", "SENTETIK"));
        await run.CommandAsync(editor, Types + "/entries", "dim-t2", new CreateSettingsReferenceListEntryRequestV1("KIRTASIYE", "SENTETIK Kırtasiye", "SENTETIK"));
        SettingsReferenceListViewV1 list;
        using (var listed = await editor.GetAsync(Types)) list = (await listed.Content.ReadFromJsonAsync<SettingsReferenceListViewV1>())!;
        var fuel = list.Entries.Single(x => x.Code == "YAKIT");
        await run.CommandAsync(editor, $"{Types}/entries/{fuel.Id:D}/versions", "dim-t1-off",
            new RecordSettingsReferenceListEntryRequestV1(fuel.Version, fuel.Name, false, "SENTETIK pasif"));

        using (var read = await reader.GetAsync(Dimensions))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            using var json = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.Equal(["companyId", "departments", "expenseItems"], root.EnumerateObject().Select(x => x.Name));
            Assert.Equal(CompanyA, root.GetProperty("companyId").GetGuid());
            Assert.Equal([(management.Id, "IDARI", false), (production.Id, "URETIM", true)], root.GetProperty("departments").EnumerateArray()
                .Select(x => (x.GetProperty("id").GetGuid(), x.GetProperty("code").GetString()!, x.GetProperty("isActive").GetBoolean())));
            Assert.Equal([("KIRTASIYE", true), ("YAKIT", false)], root.GetProperty("expenseItems").EnumerateArray()
                .Select(x => (x.GetProperty("code").GetString()!, x.GetProperty("isActive").GetBoolean())));
            Assert.Equal(fuel.Id, root.GetProperty("expenseItems")[1].GetProperty("id").GetGuid());
            Assert.Equal("SENTETIK Üretim", root.GetProperty("departments")[1].GetProperty("name").GetString());
        }

        // Only the mapping read permission opens it; the query string is closed; another company sees its own (empty) store.
        using (var denied = await editor.GetAsync(Dimensions)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var query = await reader.GetAsync(Dimensions + "?companyId=" + CompanyB.ToString("D")))
            Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);
        using (var other = await outsider.GetAsync(Dimensions)) Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
    }

    private static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private sealed class FixedActor(Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-cost-center-reader";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid candidate) => AllowedCompanyIds.Contains(candidate);
    }

    private sealed class PortScope(SettingsDbContext database, ISettingsCostCenterReaderV1 value) : IAsyncDisposable
    {
        public ISettingsCostCenterReaderV1 Value { get; } = value;
        public ValueTask DisposeAsync() => database.DisposeAsync();
    }

    private sealed class HostRun(string baseConnectionString, SqlServerRelationalApiFactory factory) : IAsyncDisposable
    {
        public static async Task<HostRun> StartAsync()
        {
            var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var run = new HostRun(connection, new SqlServerRelationalApiFactory(connection));
            using var client = run.Client(TestUsers.CompanyA, CompanyA);
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            return run;
        }

        public HttpClient Client(string subject, Guid company)
        {
            var client = factory.CreateClientFor(subject, company);
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            client.DefaultRequestHeaders.Remove("X-Correlation-Id");
            return client;
        }

        public async Task<SettingsCostCenterListViewV1> ReadAsync(HttpClient client)
        {
            using var response = await client.GetAsync(Root);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<SettingsCostCenterListViewV1>())!;
        }

        public async Task CommandAsync(HttpClient client, string path, string key, object body, bool replay = false)
        {
            using var response = await client.SendAsync(Json(path, key, body));
            Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.Equal(replay, response.Headers.Contains("Idempotency-Replayed"));
        }

        public PortScope Port(Guid company)
        {
            var context = new CompanyContext();
            context.Set(company);
            var database = new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>()
                .UseSqlServer(factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SettingsDbContext.Schema)).Options, context);
            return new PortScope(database, new SettingsCostCenterReaderV1(database, context, new FixedActor(company)));
        }

        public async Task<string> GrantAsync(string subject, Guid company, string permission)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var link = await database.ExternalIdentities.SingleOrDefaultAsync(row => row.Issuer == BootstrapIdentityOptions.Issuer && row.Subject == subject);
            var actor = link?.UserId ?? Guid.NewGuid();
            if (link is null)
            {
                database.Users.Add(new UserAccount(actor, "SENTETIK masraf merkezi kullanıcısı", null));
                database.ExternalIdentities.Add(new ExternalIdentityLink(Guid.NewGuid(), actor, BootstrapIdentityOptions.Issuer, subject));
            }
            var roleId = Guid.NewGuid();
            var role = new RoleDefinition(roleId, $"MMK-{roleId:N}", "SENTETIK masraf merkezi rolü", true);
            role.AddPermission(permission);
            var assignment = new RoleAssignment(Guid.NewGuid(), actor, roleId, company, DateTimeOffset.UtcNow.AddMinutes(-1), null, approvedByUserId: null);
            assignment.AddScope(AccessScopeType.Company, company);
            database.Roles.Add(role);
            database.RoleAssignments.Add(assignment);
            await database.SaveChangesAsync();
            return subject;
        }

        public string ConnectionString => factory.DatabaseConnectionString;

        public async Task<int> CountAsync(string sql)
        {
            await using var connection = new SqlConnection(factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            return (int)(await command.ExecuteScalarAsync())!;
        }

        public async Task ExecuteAsync(string sql)
        {
            await using var connection = new SqlConnection(factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_dispatch_note_keeps_its_vehicle_driver_and_carrier_per_version_masked_and_only_while_it_is_a_draft_LOJ_D31()
    {
        await using var run = await Run.StartAsync();
        var (id, note, _) = await DraftedInstructionAsync(run, Owners.For(CompanyA));
        var path = $"/api/v1/logistics/dispatch-notes/{note:D}/transport";
        var guard = Assert.IsType<SqlOperation>(new AddDispatchNoteTransports().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        var logged = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var watched = run.Factory.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddFilter<TextLoggerProvider>(null, LogLevel.Trace);
            logging.AddProvider(new TextLoggerProvider(logged));
        }));
        using var client = ClientFor(await run.GrantAsync(TestUsers.CompanyA, CompanyA, LogisticsPermissionManifestV1.InstructionsRead,
            LogisticsPermissionManifestV1.DispatchNotesCreate, LogisticsPermissionManifestV1.DispatchNotesApprove));
        var empty = await ReadAsync(client);
        Assert.Equal(("0", true, JsonValueKind.Null), (Text(empty, "version"), empty.GetProperty("canChange").GetBoolean(),
            empty.GetProperty("vehiclePlate").ValueKind));

        const string first = """{"expectedVersion":"0","vehiclePlate":"34 abc 123","carrierName":"SENTETIK Nakliyat","driverName":"SENTETIK Sofor","driverPhone":"0532 000 12 34","driverNationalId":"10000000146"}""";
        using (var saved = await client.SendAsync(Post("transport-1", first)))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var body = await saved.Content.ReadAsStringAsync();
            Assert.DoesNotContain("10000000146", body, StringComparison.Ordinal);
            Assert.DoesNotContain("05320001234", body, StringComparison.Ordinal);
            var view = JsonDocument.Parse(body).RootElement.GetProperty("transport");
            Assert.Equal(("1", "34ABC123", "*******1234", "*******0146"), (Text(view, "version"), Text(view, "vehiclePlate"),
                Text(view, "driverPhoneMasked"), Text(view, "driverNationalIdMasked")));
        }

        using (var replay = await client.SendAsync(Post("transport-1", first)))
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        using (var otherBody = await client.SendAsync(Post("transport-1", """{"expectedVersion":"0","vehiclePlate":"06XYZ1"}""")))
            Assert.Equal((HttpStatusCode.Conflict, LogisticsProblemCodesV1.SameKeyPayloadMismatch), await CodeAsync(otherBody));
        using (var stale = await client.SendAsync(Post("transport-stale", """{"expectedVersion":"0","vehiclePlate":"06XYZ1"}""")))
            Assert.Equal((HttpStatusCode.Conflict, LogisticsDispatchTransportCodesV1.VersionConflict), await CodeAsync(stale));
        using (var badId = await client.SendAsync(Post("transport-bad-id", """{"expectedVersion":"1","driverNationalId":"10000000147"}""")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, badId.StatusCode);
            // The refusal names the field, never the typed number.
            Assert.DoesNotContain("10000000147", await badId.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // The vehicle changes; the hidden values are carried over without anyone retyping or seeing them.
        using (var changed = await client.SendAsync(Post("transport-2",
            """{"expectedVersion":"1","vehiclePlate":"06XYZ1","trailerPlate":"06 D 9","driverName":"SENTETIK Sofor","keepDriverPhone":true,"keepDriverNationalId":true}""")))
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.DispatchNoteTransports WHERE DispatchNoteId = @n AND Version = 2 "
            + "AND VehiclePlate = '06XYZ1' AND DriverPhone = '05320001234' AND DriverNationalId = '10000000146' AND CarrierName IS NULL", ("@n", note)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.DispatchNoteTransports WHERE DispatchNoteId = @n AND Version = 1 "
            + "AND VehiclePlate = '34ABC123'", ("@n", note)));

        // No table but the record itself holds the identity number or the phone, in any text column of any schema.
        Assert.Equal("logistics.DispatchNoteTransports", await run.ScalarAsync<string>(TablesHolding, ("@a", "%10000000146%"), ("@b", "%05320001234%")));
        Assert.Equal("", await run.ScalarAsync<string>(TablesHolding, ("@a", "%10000000147%"), ("@b", "%10000000147%")));

        // The audit names what changed, never the driver.
        const string events = "FROM audit.AuditEvents WHERE EventType = N'logistics.dispatch-note.transport-recorded.v1'";
        Assert.Equal(2, await run.ScalarAsync<int>($"SELECT COUNT(*) {events}"));
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) {events} AND (AfterJson LIKE N'%10000000146%' OR AfterJson LIKE N'%05320001234%' "
            + "OR AfterJson LIKE N'%SENTETIK Sofor%')"));

        using (var approved = await client.SendAsync(Command($"{id:D}/dispatch-notes/{note:D}/approve", "transport-approve", """{"expectedVersion":"10"}""")))
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        using (var late = await client.SendAsync(Post("transport-late", """{"expectedVersion":"2","vehiclePlate":"01A1"}""")))
            Assert.Equal((HttpStatusCode.Conflict, LogisticsDispatchTransportCodesV1.NoteNotDraft), await CodeAsync(late));
        var final = await ReadAsync(client);
        Assert.Equal(("2", false, "06D9"), (Text(final, "version"), final.GetProperty("canChange").GetBoolean(), Text(final, "trailerPlate")));

        using (var reader = ClientFor(await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, LogisticsPermissionManifestV1.InstructionsRead)))
        {
            await ReadAsync(reader);
            using var refused = await reader.SendAsync(Post("transport-reader", """{"expectedVersion":"2","vehiclePlate":"01A1"}"""));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
        using (var other = run.Factory.CreateClientFor(await run.GrantAsync(TestUsers.CompanyB, CompanyB,
            LogisticsPermissionManifestV1.InstructionsRead), CompanyB))
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);

        Assert.Equal(52779, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        // Every log line of the host at the lowest level: the requests were logged, the driver's numbers were not.
        Assert.Contains(logged, line => line.Contains("/transport", StringComparison.Ordinal));
        Assert.All(new[] { "10000000146", "10000000147", "05320001234", "0532 000 12 34" },
            hidden => Assert.DoesNotContain(logged, line => line.Contains(hidden, StringComparison.Ordinal)));

        HttpClient ClientFor(string user)
        {
            var created = HostedClientFor(watched, user, CompanyA);
            created.DefaultRequestHeaders.Remove("Idempotency-Key");
            created.DefaultRequestHeaders.Remove("X-Correlation-Id");
            return created;
        }

        HttpRequestMessage Post(string key, string json)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("Idempotency-Key", key);
            request.Headers.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
            return request;
        }

        async Task<JsonElement> ReadAsync(HttpClient from)
        {
            using var response = await from.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        }

        static string? Text(JsonElement view, string name) => view.GetProperty(name).GetString();

        static async Task<(HttpStatusCode, string?)> CodeAsync(HttpResponseMessage response) => (response.StatusCode,
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
    }

    /// <summary>Names every table with a text column that holds one of two patterns.</summary>
    private const string TablesHolding = """
        DECLARE @sql nvarchar(max) = N'', @found nvarchar(max) = N'';
        SELECT @sql += N'IF EXISTS (SELECT 1 FROM ' + QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) + N' WHERE '
            + STRING_AGG(CAST(QUOTENAME(c.name) + N' LIKE @a OR ' + QUOTENAME(c.name) + N' LIKE @b' AS nvarchar(max)), N' OR ')
            + N') SET @found += N''' + s.name + N'.' + t.name + N' '';'
        FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id JOIN sys.columns c ON c.object_id = t.object_id
        WHERE TYPE_NAME(c.system_type_id) IN (N'nvarchar', N'varchar', N'nchar', N'char')
        GROUP BY s.name, t.name;
        EXEC sp_executesql @sql, N'@a nvarchar(100), @b nvarchar(100), @found nvarchar(max) OUTPUT', @a, @b, @found OUTPUT;
        SELECT RTRIM(@found);
        """;

    private sealed class TextLoggerProvider(System.Collections.Concurrent.ConcurrentQueue<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull { lines.Enqueue(state.ToString() ?? ""); return null; }
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => lines.Enqueue(formatter(state, exception) + " " + exception);
        public void Dispose() { }
    }
}

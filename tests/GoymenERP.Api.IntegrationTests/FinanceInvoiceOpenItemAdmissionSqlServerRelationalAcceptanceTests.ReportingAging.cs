using System.Text;
using System.Text.Json;
using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;
using GoymenERP.Modules.Reporting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_historical_owner_regenerates_WP14_after_late_invoice_without_rewriting_old_export_or_using_later_return_or_unknown_dates()
    {
        // Actual Finance admission/credit/read, WP14 adapter, SQL export record and audit writer.
        // Party and authority prerequisites remain explicit synthetic fixture inputs; no historical
        // netting or unsupported transfer+credit/cancellation combination is fabricated here.
        await using var run = await Run.StartAsync();
        var asOf = new DateOnly(2000, 1, 1); var due = asOf.AddDays(-31);
        var reader = Guid.NewGuid().ToString("D");
        var company = new CompanyContext(); company.Set(CompanyA);
        var user = new FixedCurrentUser(reader, CompanyA);
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-WP14-dated-SQL", null, SourceChannels.Integration, null, null);
        var parameters = new Dictionary<string, string?> { ["asOf"] = "2000-01-01", ["direction"] = "receivable" };
        var firstInvoice = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null,
            Installment(1, "100.00") with { DueOn = due }) with { EconomicDate = asOf };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "wp14-first", firstInvoice)).Outcome);
        await using (var setup = ReportingDatabase()) await setup.Database.MigrateAsync();

        var original = await Export("100");
        var originalBytes = original.Content.ToArray();
        string originalRow;
        DateTimeOffset originalRecordedAt;
        await using (var read = ReportingDatabase())
        {
            var retained = await read.Exports.AsNoTracking().SingleAsync(row => row.Id == original.ExportId);
            originalRow = JsonSerializer.Serialize(retained); originalRecordedAt = retained.RecordedAtUtc;
        }

        // Admitted after the first file left the system, but economically on the requested old day.
        var lateInvoice = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null,
            Installment(1, "75.00") with { DueOn = due }) with { EconomicDate = asOf };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "wp14-late", lateInvoice)).Outcome);
        await using (var read = run.EconomicDateContext())
        {
            var admitted = await read.OpenItems.AsNoTracking().SingleAsync(row => row.Id == lateInvoice.Installments[0].OpenItemId);
            Assert.Equal(asOf, admitted.EconomicDate); Assert.Equal(due, admitted.DueOn);
            Assert.True(admitted.CreatedAtUtc >= originalRecordedAt);
            Assert.NotEqual(asOf, DateOnly.FromDateTime(admitted.CreatedAtUtc.UtcDateTime));
        }
        var regenerated = await Export("175");
        Assert.NotEqual(original.ExportId, regenerated.ExportId);
        Assert.NotEqual(original.ContentSha256, regenerated.ContentSha256);

        // A later actual native customer-return credit changes today's stored open item,
        // while the old day is reconstructed from its original amount and dated credit proof.
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.ReturnWithEconomicDateAsync(firstInvoice, "25.00", asOf.AddDays(10))).Outcome);
        var afterReturn = await Export("175");
        Assert.Equal(regenerated.Content, afterReturn.Content);
        Assert.Equal(regenerated.ContentSha256, afterReturn.ContentSha256);
        Assert.Equal("75.00", await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id=@id",
            ("@id", firstInvoice.Installments[0].OpenItemId)));

        // Unknown legacy dates must remain unavailable all the way through WP14; no new
        // export or guessed zero/current balance is allowed to replace the earlier files.
        var unknown = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "5.00") with { DueOn = due });
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "wp14-unknown", unknown)).Outcome);
        var unavailable = await Assert.ThrowsAsync<ReportingException>(() => Export("unused"));
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), (unavailable.StatusCode, unavailable.Code));
        await using (var read = ReportingDatabase())
        {
            Assert.Equal(3, await read.Exports.CountAsync());
            Assert.Equal(originalRow, JsonSerializer.Serialize(await read.Exports.AsNoTracking().SingleAsync(row => row.Id == original.ExportId)));
        }
        Assert.Equal(originalBytes, original.Content);
        Assert.Equal(original.ContentSha256, ReportingFileWritersV1.Sha256(originalBytes));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'reporting.report.exported.v1'"));
        await using (var edit = ReportingDatabase())
        {
            var retained = await edit.Exports.SingleAsync(row => row.Id == original.ExportId);
            retained.ContentSha256 = regenerated.ContentSha256;
            await Assert.ThrowsAsync<InvalidOperationException>(() => edit.SaveChangesAsync());
        }
        await using (var read = ReportingDatabase())
            Assert.Equal(originalRow, JsonSerializer.Serialize(await read.Exports.AsNoTracking().SingleAsync(row => row.Id == original.ExportId)));

        ReportingDbContext ReportingDatabase(AuditEventCollector? collector = null)
        {
            var options = new DbContextOptionsBuilder<ReportingDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReportingDbContext.Schema));
            if (collector is not null) options.AddInterceptors(new AuditSaveChangesInterceptor(collector, company));
            return new(options.Options, company);
        }

        async Task<ReportingFileV1> Export(string expected)
        {
            await using var finance = run.EconomicDateContext();
            var owner = new FinanceOpenItemReadService(finance, company, user, new Wp14HistoricalReadPermission(reader));
            var source = new ReportingFinancePartyAgingSourceV1(owner, company, user, correlation);
            var audit = new AuditEventCollector();
            await using var reporting = ReportingDatabase(audit);
            var disconnected = new ReportingNotConnectedSourcesV1();
            var service = new ReportingServiceV1(reporting, company, user, new Wp14ExportPermission(reader),
                disconnected, disconnected, disconnected, disconnected, disconnected, source, disconnected, disconnected, disconnected, disconnected, disconnected, audit, correlation,
                TimeProvider.System);
            var table = await service.RunAsync(ReportingCatalogV1.PartyAging, parameters, null, null);
            var row = Assert.Single(table.Rows);
            Assert.Equal(expected, row[table.Columns.ToList().IndexOf("overdue31To60")]);
            Assert.Equal(expected, row[table.Columns.ToList().IndexOf("total")]);
            var file = await service.ExportAsync(ReportingCatalogV1.PartyAging,
                new("csv", parameters, 1, 100, ["overdue31To60", "total"]));
            Assert.Equal(1, file.RowCount);
            // P2-e3 (review B): the dishonoured instrument flag is appended to every party aging selection; an invoice is "Hayır".
            Assert.EndsWith($"{expected},{expected},Hayır\r\n", Encoding.UTF8.GetString(file.Content));
            Assert.Equal(file.ContentSha256, ReportingFileWritersV1.Sha256(file.Content));
            Assert.False(finance.ChangeTracker.HasChanges());
            return file;
        }
    }

    private sealed class Wp14HistoricalReadPermission(string actor) : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Assert.Equal((CompanyA, actor), (context.CompanyId, context.ActorId));
            return Task.FromResult<FinanceOpenItemReadAuthorityV1?>(new(context.CompanyId, context.ActorId,
                PermissionDecision.Allowed, PermissionDecision.Allowed));
        }
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken token)
            => throw new InvalidOperationException("The dated owner must use its coherent read-authority image.");
    }
    private sealed class Wp14ExportPermission(string actorId) : IErpAuthorityRevalidationService
    {
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions,
            Guid companyId, CancellationToken token = default)
            => Task.FromResult<AuthorityRevalidationBatch?>(new(companyId, actorId,
                new AuthorizationSnapshot("SENTETIK-WP14", new HashSet<Guid> { CompanyA },
                    permissions.ToDictionary(permission => permission, permission => Scope(permission, companyId), StringComparer.Ordinal))));
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
            => Task.FromResult(Scope(permission, companyId));
        private static PermissionScope Scope(string permission, Guid companyId) =>
            new(companyId == CompanyA && permission is (ErpPermissions.FinanceOpenItemsRead
                or ErpPermissions.FinanceOpenItemsAmountRead or ErpPermissions.ReportingExport), true,
                new HashSet<string> { "SENTETIK-WP14" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
    }
}

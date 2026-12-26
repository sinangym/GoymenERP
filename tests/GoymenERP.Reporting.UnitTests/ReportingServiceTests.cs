using System.IO.Compression;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK data only. The report centre service over the in-memory store with fake owner sources.</summary>
public sealed partial class ReportingServiceTests
{
    private static readonly Guid Reader = Guid.Parse("a0000000-0000-4000-8000-000000000001");
    private static readonly Guid Other = Guid.Parse("a0000000-0000-4000-8000-000000000002");
    private static readonly Guid Label = Guid.Parse("1a000000-0000-4000-8000-000000000001");
    private static readonly Guid Product = Guid.Parse("b0000000-0000-4000-8000-000000000001");
    private static readonly Guid Location = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly string[] InventoryRead = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];

    private static Dictionary<string, string?> AgingParameters() => new()
    {
        ["asOf"] = "2026-11-22",
    };

    private static ReportingHarness WithStock()
    {
        var harness = new ReportingHarness();
        // Entered 2026-11-01 Istanbul time (21 days); the second inherited 2026-09-01 (82 days) from its split source; the third
        // has an entry the owner could not name.
        harness.StockAging.Rows.Add(new(Label, "ETK-1", Product, Location, "D-1", null, "1250.5", new DateTimeOffset(2026, 10, 31, 22, 30, 0, TimeSpan.Zero),
            false));
        harness.StockAging.Rows.Add(new(Guid.Parse("1a000000-0000-4000-8000-000000000002"), "=ETK-2", Product, Location, null, null, "300",
            new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero), true));
        harness.StockAging.Rows.Add(new(Guid.Parse("1a000000-0000-4000-8000-000000000003"), "ETK-3", Product, Location, null, null, "50", null, false));
        return harness;
    }

    private static ReportingCommandMetadataV1 Meta(string key, string correlation = "corr-1") => new(key, correlation, null);

    [Fact]
    public async Task The_catalogue_lists_only_reports_whose_every_owner_permission_is_held_now()
    {
        var harness = new ReportingHarness();
        var none = await harness.Service(Reader).ListReportsAsync();
        Assert.Empty(none.Reports);
        Assert.False(none.CanBuildAuditorPackage);

        var inventory = await harness.Service(Reader, [.. InventoryRead, ErpPermissions.ReportingExport]).ListReportsAsync();
        Assert.Equal(ReportingHarness.Company, inventory.CompanyId);
        Assert.Equal(new[] { "stock-aging", "recall", "ready-stock" }, inventory.Reports.Select(report => report.Id).ToArray());
        Assert.All(inventory.Reports, report => Assert.True(report.CanExport));

        // ROL-D15: the intercompany dump appears only for its own separate permission.
        var financeOnly = await harness.Service(Reader, ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead).ListReportsAsync();
        Assert.Equal(new[] { "party-aging", "receivable-aging-summary" }, financeOnly.Reports.Select(report => report.Id).ToArray());
        var intercompany = await harness.Service(Reader, ErpPermissions.ReportingIntercompanyRead, ErpPermissions.FinanceOpenItemsRead,
            ErpPermissions.FinanceOpenItemsAmountRead).ListReportsAsync();
        Assert.Equal(new[] { "intercompany", "party-aging", "receivable-aging-summary" }, intercompany.Reports.Select(report => report.Id).ToArray());
        Assert.False(intercompany.Reports[0].CanExport);
        Assert.Equal("date", inventory.Reports[0].Parameters.Single(parameter => parameter.Id == "asOf").Kind);
    }

    [Fact]
    public async Task Stock_aging_asks_the_owner_for_the_context_company_and_computes_ages_and_buckets_in_the_backend()
    {
        var harness = WithStock();
        var table = await harness.Service(Reader, InventoryRead).RunAsync("stock-aging", AgingParameters(), null, null);
        Assert.Equal(new[] { ReportingHarness.Company }, harness.StockAging.AskedCompanies.ToArray());
        Assert.Equal(ReportingHarness.Company, table.CompanyId);
        Assert.Equal(new string?[] { "ETK-1", Label.ToString("D"), Product.ToString("D"), Location.ToString("D"), "D-1", null, "1250.5",
            "2026-11-01", "false", "21", "0-30" }, table.Rows[0].ToArray());
        Assert.Equal(new string?[] { "2026-09-01", "true", "82", "61-90" }, table.Rows[1].Skip(7).ToArray());
        // An entry the owner could not name stays unknown, never guessed.
        Assert.Equal(new string?[] { null, "false", null, null }, table.Rows[2].Skip(7).ToArray());
        Assert.Contains(table.Summary, item => item is { Id: "bucketKg:0-30", Value: "1250.5" });
        Assert.Contains(table.Summary, item => item is { Id: "bucketKg:61-90", Value: "300" });
        Assert.Contains(table.Summary, item => item is { Id: "unknownAgeKg", Value: "50" });
        Assert.Contains(table.Summary, item => item is { Id: "pageTotalKg", Value: "1600.5" });
        Assert.Empty(table.SourceStatuses);
    }

    [Fact]
    public async Task Stock_aging_states_how_many_base_unit_positions_it_leaves_out_instead_of_hiding_or_zero_filling_them()
    {
        // YOL-D45: base-unit stock (pieces, metres…) is neither converted to kilograms nor shown as zero; the table is marked incomplete.
        var harness = WithStock(); harness.StockAging.BaseUnitPositionsNotAged = 2;
        var table = await harness.Service(Reader, InventoryRead).RunAsync("stock-aging", AgingParameters(), null, null);
        Assert.Equal(new ReportingSummaryItemV1("baseUnitPositionsNotAged", "2"), Assert.Single(table.SourceStatuses));
        Assert.Contains(table.Summary, item => item is { Id: "pageTotalKg", Value: "1600.5" });
        Assert.Equal(3, table.Rows.Count);
        harness.StockAging.BaseUnitPositionsNotAged = -1;
        Assert.Equal(503, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, InventoryRead).RunAsync("stock-aging", AgingParameters(), null, null))).StatusCode);
    }

    [Fact]
    public async Task Without_an_owner_permission_the_report_is_forbidden_and_no_owner_is_asked()
    {
        var harness = WithStock();
        var refused = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ErpPermissions.InventoryLabelsRead).RunAsync("stock-aging", AgingParameters(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Empty(harness.StockAging.AskedCompanies);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, InventoryRead).RunAsync("unknown", new Dictionary<string, string?>(), null, null))).StatusCode);
    }

    [Fact]
    public async Task A_permission_revoked_while_the_owner_read_ran_releases_nothing()
    {
        var harness = WithStock();
        var authority = new FakeAuthority(InventoryRead) { RevokeAfter = 2 };
        var service = harness.Service(Reader, ReportingHarness.Company, authority);
        var refused = await Assert.ThrowsAsync<ReportingException>(() => service.RunAsync("stock-aging", AgingParameters(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Single(harness.StockAging.AskedCompanies);
    }

    [Fact]
    public async Task An_owner_answer_for_another_company_or_a_failed_owner_is_fail_closed()
    {
        var harness = WithStock();
        harness.StockAging.AnswerAs = ReportingHarness.OtherCompany;
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Code(() =>
            harness.Service(Reader, InventoryRead).RunAsync("stock-aging", AgingParameters(), null, null)));
        harness.StockAging.AnswerAs = null;
        harness.StockAging.Outcome = ReportingSourceOutcomeV1.Unavailable;
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Code(() =>
            harness.Service(Reader, InventoryRead).RunAsync("stock-aging", AgingParameters(), null, null)));
        harness.StockAging.Outcome = ReportingSourceOutcomeV1.Denied;
        Assert.Equal((403, "forbidden"), await Code(() =>
            harness.Service(Reader, InventoryRead).RunAsync("stock-aging", AgingParameters(), null, null)));
    }

    [Fact]
    public async Task A_source_the_host_did_not_connect_answers_not_connected_and_never_an_empty_report()
    {
        var harness = new ReportingHarness();
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await Code(() => harness.Service(Reader, ErpPermissions.SalesReportsRead)
            .RunAsync("otif", new Dictionary<string, string?> { ["from"] = "2026-11-01", ["to"] = "2026-11-30" }, null, null)));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await Code(() => harness.Service(Reader, ErpPermissions.ReportingIntercompanyRead,
                ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead)
            .RunAsync("intercompany", new Dictionary<string, string?> { ["from"] = "2026-11-01", ["to"] = "2026-11-30" }, null, null)));
    }

    [Fact]
    public async Task Recall_pages_the_owner_trace_and_counts_customers_and_labels()
    {
        var harness = new ReportingHarness();
        var at = new DateTimeOffset(2026, 11, 3, 10, 0, 0, TimeSpan.Zero);
        harness.Recall.Rows.Add(new(Label, "ETK-1", "SupplierReceipt", at, "1000", "Supplier", "S-1", "Tedarikçi", "purchasing.goods-receipt", Guid.NewGuid()));
        harness.Recall.Rows.Add(new(Label, "ETK-1", "Shipment", at.AddDays(2), "400", "Customer", "C-1", "Müşteri Bir", "logistics.definite-shipment", Guid.NewGuid()));
        harness.Recall.Rows.Add(new(Label, "ETK-1", "Shipment", at.AddDays(3), "600", "Customer", "C-2", "Müşteri İki", "logistics.definite-shipment", Guid.NewGuid()));
        var parameters = new Dictionary<string, string?> { ["labelId"] = Label.ToString("D"), ["direction"] = "forward" };
        var page = await harness.Service(Reader, InventoryRead).RunAsync("recall", parameters, 1, 2);
        Assert.Equal(2, page.Rows.Count);
        Assert.True(page.HasMore);
        Assert.Equal("2026-11-03T10:00:00Z", page.Rows[0][3]);
        Assert.Contains(page.Summary, item => item is { Id: "customers", Value: "2" });
        Assert.Contains(page.SourceStatuses, item => item is { Id: "windowFull", Value: "false" });
        var last = await harness.Service(Reader, InventoryRead).RunAsync("recall", parameters, 2, 2);
        Assert.False(last.HasMore);
        Assert.Equal("C-2", Assert.Single(last.Rows)[6]);
        harness.Recall.Outcome = ReportingSourceOutcomeV1.NotFound;
        Assert.Equal((404, "not_found"), await Code(() => harness.Service(Reader, InventoryRead).RunAsync("recall", parameters, null, null)));
    }

    [Fact]
    public async Task An_export_needs_the_export_permission_and_writes_one_record_and_one_audit_event_with_the_content_hash()
    {
        var harness = WithStock();
        var request = new ReportingExportRequestV1("csv", AgingParameters(), 1, 100, ["labelCode", "physicalKg", "bucket"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, InventoryRead).ExportAsync("stock-aging", request))).StatusCode);
        await using (var empty = harness.Database())
            Assert.Empty(await empty.Exports.ToListAsync());
        Assert.Empty(harness.Audit.Events);

        var file = await harness.Service(Reader, [.. InventoryRead, ErpPermissions.ReportingExport]).ExportAsync("stock-aging", request);
        var text = Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);
        Assert.Equal("Etiket,Fiziksel kg,Yaş aralığı\r\nETK-1,1250.5,0-30\r\n'=ETK-2,300,61-90\r\nETK-3,50,\r\n", text);
        Assert.Equal(3, file.RowCount);
        await using var database = harness.Database();
        var record = Assert.Single(await database.Exports.ToListAsync());
        Assert.Equal((ReportingHarness.Company, Reader, "stock-aging", "csv", 1, 100, 3, file.ContentSha256, file.ExportId, "corr-test"),
            (record.CompanyId, record.ActorUserId, record.ReportId, record.Format, record.Page, record.PageSize, record.RowCount, record.ContentSha256,
                record.Id, record.CorrelationId));
        Assert.Equal("""{"asOf":"2026-11-22"}""", record.ParametersJson);
        var audit = Assert.Single(harness.Audit.Events);
        Assert.Equal(("reporting.report.exported.v1", ReportingHarness.Company, ErpPermissions.ReportingExport, file.ExportId.ToString("D")),
            (audit.EventType, audit.CompanyId, audit.PermissionCode, audit.EntityId));
        Assert.Contains(file.ContentSha256, audit.AfterJson);
    }

    [Fact]
    public async Task Without_a_resolved_correlation_the_audit_still_names_an_allowed_source_channel()
    {
        // "api" is not an allowed audit channel: the audit writer refused it and the export or saved view failed with it.
        var harness = new ReportingHarness { CorrelationResolved = false };
        await harness.Service(Reader, InventoryRead).CreateSavedViewAsync(
            new ReportingSavedViewRequestV1("stock-aging", "Görünüm", new Dictionary<string, string?>(), ["labelCode"], null), Meta("k-channel"));
        await harness.Service(Reader, [.. InventoryRead, ErpPermissions.ReportingExport])
            .ExportAsync("stock-aging", new ReportingExportRequestV1("csv", AgingParameters(), 1, 100, ["labelCode"]));
        Assert.Equal(2, harness.Audit.Events.Count);
        Assert.All(harness.Audit.Events, audit => Assert.Equal(SourceChannels.Web, audit.SourceChannel));
    }

    [Fact]
    public async Task A_stock_aging_export_carries_the_base_unit_positions_it_left_out_and_hashes_that_content()
    {
        var harness = WithStock(); harness.StockAging.BaseUnitPositionsNotAged = 2;
        var request = new ReportingExportRequestV1("csv", AgingParameters(), 1, 100, ["labelCode", "physicalKg", "bucket"]);
        var file = await harness.Service(Reader, [.. InventoryRead, ErpPermissions.ReportingExport]).ExportAsync("stock-aging", request);
        var text = Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);
        Assert.Equal("Etiket,Fiziksel kg,Yaş aralığı\r\nETK-1,1250.5,0-30\r\n'=ETK-2,300,61-90\r\nETK-3,50,\r\n\r\nKaynak durumu\r\n"
            + "\"Yaşlandırmaya dahil edilmeyen temel birimli (adet, metre vb.) stok pozisyonu\",2\r\n", text);
        Assert.Equal(3, file.RowCount);
        await using var database = harness.Database();
        var record = Assert.Single(await database.Exports.ToListAsync());
        Assert.Equal((file.ContentSha256, 3), (record.ContentSha256, record.RowCount));
        Assert.Equal(ReportingFileWritersV1.Sha256(file.Content), record.ContentSha256);
    }

    [Fact]
    public async Task An_export_refuses_an_unknown_column_format_or_oversized_page_before_reading()
    {
        var harness = WithStock();
        var service = harness.Service(Reader, [.. InventoryRead, ErpPermissions.ReportingExport]);
        Assert.Equal((400, ReportingProblemCodesV1.FormatInvalid), await Code(() => service.ExportAsync("stock-aging",
            new("pdf", AgingParameters(), null, null, null))));
        Assert.Equal((400, ReportingProblemCodesV1.PageInvalid), await Code(() => service.ExportAsync("stock-aging",
            new("xlsx", AgingParameters(), 1, ReportingCatalogV1.MaximumExportPageSize + 1, null))));
        Assert.Equal((400, ReportingProblemCodesV1.ParameterInvalid), await Code(() => service.ExportAsync("stock-aging",
            new("xlsx", AgingParameters(), null, null, ["labelCode", "secret"]))));
        Assert.Empty(harness.StockAging.AskedCompanies);
    }

    [Fact]
    public async Task The_auditor_package_holds_only_sections_the_actor_may_read_and_is_recorded()
    {
        var harness = WithStock();
        var service = harness.Service(Reader, [ErpPermissions.ReportingAuditorPackageExport, ErpPermissions.AccountingJournalsRead]);
        var file = await service.BuildAuditorPackageAsync(new("2026-01-01", "2026-11-22"));
        using var archive = new ZipArchive(new MemoryStream(file.Content));
        Assert.Equal(new[] { "manifest.json", "sections/trial-balance.csv" }, archive.Entries.Select(entry => entry.FullName).ToArray());
        using var manifest = JsonDocument.Parse(new StreamReader(archive.GetEntry("manifest.json")!.Open()).ReadToEnd());
        var sections = manifest.RootElement.GetProperty("sections").EnumerateArray()
            .ToDictionary(section => section.GetProperty("id").GetString()!, section => section.GetProperty("status").GetString());
        Assert.Equal("included", sections["trial-balance"]);
        Assert.Equal("forbidden", sections["stock-positions"]);
        Assert.Equal("forbidden", sections["intercompany"]);
        Assert.Equal("forbidden", sections["receivables-aging"]);
        Assert.False(sections.ContainsKey("counterparty-balances"));
        Assert.Equal("not-connected", sections["document-trail"]);
        Assert.Equal(ReportingHarness.Company, manifest.RootElement.GetProperty("companyId").GetGuid());
        Assert.Empty(harness.StockAging.AskedCompanies);
        await using var database = harness.Database();
        var record = Assert.Single(await database.Exports.ToListAsync());
        Assert.Equal((2, "auditor-package", "zip", (int?)null), (record.Kind, record.ReportId, record.Format, record.Page));
        Assert.Equal("reporting.auditor-package.exported.v1", Assert.Single(harness.Audit.Events).EventType);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ErpPermissions.AccountingJournalsRead).BuildAuditorPackageAsync(new("2026-01-01", "2026-11-22")))).StatusCode);
    }

    [Fact]
    public async Task A_saved_view_is_personal_replays_its_key_and_refuses_a_reused_key_with_another_body()
    {
        var harness = new ReportingHarness();
        var request = new ReportingSavedViewRequestV1("stock-aging", " 90 gün ", new Dictionary<string, string?> { ["locationId"] = "10000000-0000-4000-8000-000000000001" },
            ["labelCode", "bucket"], null);
        var created = await harness.Service(Reader, InventoryRead).CreateSavedViewAsync(request, Meta("k1"));
        Assert.False(created.IsReplay);
        Assert.Equal(("90 gün", "1", true), (created.View.Name, created.View.Version, created.View.IsActive));
        Assert.Equal("10000000-0000-4000-8000-000000000001", created.View.Parameters["locationId"]);
        var replay = await harness.Service(Reader, InventoryRead).CreateSavedViewAsync(request, Meta("k1", "corr-2"));
        Assert.Equal((true, "corr-1", created.View.Id), (replay.IsReplay, replay.CorrelationId, replay.View.Id));
        Assert.Equal((409, ReportingProblemCodesV1.SameKeyPayloadMismatch), await Code(() =>
            harness.Service(Reader, InventoryRead).CreateSavedViewAsync(request with { Name = "Başka" }, Meta("k1"))));
        Assert.Equal((409, ReportingProblemCodesV1.SavedViewNameTaken), await Code(() =>
            harness.Service(Reader, InventoryRead).CreateSavedViewAsync(request, Meta("k2"))));

        Assert.Empty((await harness.Service(Other, InventoryRead).ListSavedViewsAsync("stock-aging")).Items);
        Assert.Equal((404, "not_found"), await Code(() => harness.Service(Other, InventoryRead)
            .PassivateSavedViewAsync(created.View.Id, new("1"), Meta("o1"))));
        Assert.Single((await harness.Service(Reader, InventoryRead).ListSavedViewsAsync("stock-aging")).Items);
        Assert.Equal("reporting.saved-view.created.v1", Assert.Single(harness.Audit.Events).EventType);
    }

    [Fact]
    public async Task A_saved_view_moves_by_expected_version_and_a_stale_version_is_a_durable_refusal()
    {
        var harness = new ReportingHarness();
        var created = await harness.Service(Reader, InventoryRead).CreateSavedViewAsync(
            new("recall", "Geri çağırma", new Dictionary<string, string?> { ["direction"] = "forward" }, ["labelCode", "partyName"], null), Meta("c1"));
        var updated = await harness.Service(Reader, InventoryRead).UpdateSavedViewAsync(created.View.Id,
            new("recall", "Geri çağırma (ileri)", new Dictionary<string, string?> { ["direction"] = "forward" }, ["partyName"], "1"), Meta("u1"));
        Assert.Equal(("2", "Geri çağırma (ileri)"), (updated.View.Version, updated.View.Name));
        var stale = new ReportingSavedViewRequestV1("recall", "Eski", null, ["labelCode"], "1");
        Assert.Equal((409, ReportingProblemCodesV1.VersionMismatch), await Code(() =>
            harness.Service(Reader, InventoryRead).UpdateSavedViewAsync(created.View.Id, stale, Meta("u2"))));
        var again = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, InventoryRead).UpdateSavedViewAsync(created.View.Id, stale, Meta("u2", "corr-9")));
        Assert.Equal((409, ReportingProblemCodesV1.VersionMismatch, true), (again.StatusCode, again.Code, again.IsReplay));
        Assert.Equal((422, ReportingProblemCodesV1.SavedViewInvalid), await Code(() => harness.Service(Reader, InventoryRead)
            .UpdateSavedViewAsync(created.View.Id, new("recall", "X", new Dictionary<string, string?> { ["direction"] = "sideways" }, ["labelCode"], "2"),
                Meta("u3"))));
        var passive = await harness.Service(Reader, InventoryRead).PassivateSavedViewAsync(created.View.Id, new("2"), Meta("p1"));
        Assert.Equal(("3", false), (passive.View.Version, passive.View.IsActive));
        Assert.Equal((409, ReportingProblemCodesV1.SavedViewPassive), await Code(() =>
            harness.Service(Reader, InventoryRead).PassivateSavedViewAsync(created.View.Id, new("3"), Meta("p2"))));
        Assert.Empty((await harness.Service(Reader, InventoryRead).ListSavedViewsAsync("recall")).Items);
        await using var database = harness.Database();
        Assert.Single(await database.SavedViews.ToListAsync());
    }

    [Fact]
    public async Task Another_companys_saved_view_and_export_records_are_invisible()
    {
        var harness = new ReportingHarness();
        var created = await harness.Service(Reader, InventoryRead).CreateSavedViewAsync(
            new("recall", "Benim", null, ["labelCode"], null), Meta("x1"));
        var foreign = harness.Service(Reader, ReportingHarness.OtherCompany, new FakeAuthority(InventoryRead));
        Assert.Empty((await foreign.ListSavedViewsAsync("recall")).Items);
        Assert.Equal((404, "not_found"), await Code(() => foreign.PassivateSavedViewAsync(created.View.Id, new("1"), Meta("x2"))));
        await using var other = harness.Database(new FixedCompany(ReportingHarness.OtherCompany));
        Assert.Empty(await other.SavedViews.ToListAsync());
    }

    [Fact]
    public async Task Party_aging_groups_open_items_per_party_account_and_currency_in_the_decided_buckets_without_mixing_currencies()
    {
        var harness = new ReportingHarness();
        var party = Guid.Parse("e0000000-0000-4000-8000-000000000001");
        var account = Guid.Parse("e1000000-0000-4000-8000-000000000001");
        var tryCurrency = Guid.Parse("e2000000-0000-4000-8000-000000000001");
        var usd = Guid.Parse("e2000000-0000-4000-8000-000000000002");
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 12, 1), "100.50"));
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 11, 22), "10"));
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 8, 1), "5"));
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, null, "1"));
        harness.PartyAging.Receivables.Add(new(party, account, usd, new DateOnly(2026, 10, 1), "7"));
        var permissions = new[] { ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead };
        var table = await harness.Service(Reader, permissions).RunAsync("party-aging",
            new Dictionary<string, string?> { ["asOf"] = "2026-11-22", ["direction"] = "receivable" }, null, null);
        Assert.Equal(new[] { (ReportingHarness.Company, true) }, harness.PartyAging.Asked.ToArray());
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(new string?[] { party.ToString("D"), account.ToString("D"), tryCurrency.ToString("D"), "100.5", "10", "0", "0", "0", "5", "1", "116.5", "4", "false" },
            table.Rows[0].ToArray());
        Assert.Equal(new string?[] { "0", "0", "0", "7", "0", "0", "0", "7", "1", "false" }, table.Rows[1].Skip(3).ToArray());

        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, ErpPermissions.FinanceOpenItemsRead)
            .RunAsync("party-aging", new Dictionary<string, string?> { ["asOf"] = "2026-11-22", ["direction"] = "payable" }, null, null))).StatusCode);
        harness.PartyAging.WindowFull = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceWindowFull), await Code(() => harness.Service(Reader, permissions)
            .RunAsync("party-aging", new Dictionary<string, string?> { ["asOf"] = "2026-11-22", ["direction"] = "receivable" }, null, null)));
    }

    [Fact]
    public async Task Party_aging_keeps_a_dishonoured_instrument_receivable_in_its_own_flagged_row_beside_the_accounts_invoices()
    {
        // P2-e3 (YOL-D115, SINAN-CEVAP 7654029844): shown apart from invoice receivables.
        var harness = new ReportingHarness();
        var party = Guid.Parse("e0000000-0000-4000-8000-000000000003");
        var account = Guid.Parse("e1000000-0000-4000-8000-000000000003");
        var tryCurrency = Guid.Parse("e2000000-0000-4000-8000-000000000001");
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 12, 1), "100"));
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 10, 1), "40", DishonouredInstrument: true));
        var permissions = new[] { ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead };
        var table = await harness.Service(Reader, permissions).RunAsync("party-aging",
            new Dictionary<string, string?> { ["asOf"] = "2026-11-22", ["direction"] = "receivable" }, null, null);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(new string?[] { "100", "0", "0", "0", "0", "0", "0", "100", "1", "false" }, table.Rows[0].Skip(3).ToArray());
        Assert.Equal(new string?[] { "0", "0", "0", "40", "0", "0", "0", "40", "1", "true" }, table.Rows[1].Skip(3).ToArray());
        Assert.Equal("dishonouredInstrument", ReportingCatalogV1.Find(ReportingCatalogV1.PartyAging)!.Columns[^1].Id);
        Assert.Equal("Karşılıksız evrak", ReportingTextsTrV1.Header("dishonouredInstrument"));
    }

    [Fact]
    public async Task A_party_aging_export_or_saved_view_that_leaves_out_the_dishonoured_flag_keeps_it_so_rows_stay_distinct()
    {
        // P2-e3 review B: without the flag two rows of the same party, account and currency would look alike.
        var harness = new ReportingHarness();
        var party = Guid.Parse("e0000000-0000-4000-8000-000000000004");
        var account = Guid.Parse("e1000000-0000-4000-8000-000000000004");
        var tryCurrency = Guid.Parse("e2000000-0000-4000-8000-000000000001");
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 12, 1), "100"));
        harness.PartyAging.Receivables.Add(new(party, account, tryCurrency, new DateOnly(2026, 10, 1), "40", DishonouredInstrument: true));
        var parameters = new Dictionary<string, string?> { ["asOf"] = "2026-11-22", ["direction"] = "receivable" };
        var file = await harness.Service(Reader, ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead,
            ErpPermissions.ReportingExport).ExportAsync("party-aging", new ReportingExportRequestV1("csv", parameters, 1, 100, ["partyId", "total"]));
        var text = Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);
        Assert.Equal($"Cari kimliği,Toplam açık,Karşılıksız evrak\r\n{party:D},100,Hayır\r\n{party:D},40,Evet\r\n", text);
        var view = await harness.Service(Reader, ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead)
            .CreateSavedViewAsync(new ReportingSavedViewRequestV1("party-aging", "SENTETIK", parameters, ["partyId", "total"], null), Meta("pa"));
        Assert.Equal(["partyId", "total", "dishonouredInstrument"], view.View.Columns);
        Assert.Equal(["dishonouredInstrument"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.PartyAging));
        Assert.Empty(ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.StockAging));
    }

    [Fact]
    public async Task The_auditor_package_carries_receivable_and_payable_aging_as_of_the_period_end_for_a_finance_reader()
    {
        var harness = new ReportingHarness();
        harness.PartyAging.Payables.Add(new(Guid.Parse("e0000000-0000-4000-8000-000000000009"), Guid.Parse("e1000000-0000-4000-8000-000000000009"),
            Guid.Parse("e2000000-0000-4000-8000-000000000001"), new DateOnly(2026, 6, 30), "40"));
        var file = await harness.Service(Reader, ErpPermissions.ReportingAuditorPackageExport, ErpPermissions.FinanceOpenItemsRead,
            ErpPermissions.FinanceOpenItemsAmountRead).BuildAuditorPackageAsync(new("2026-01-01", "2026-06-30"));
        Assert.Equal(new[] { new DateOnly(2026, 6, 30), new DateOnly(2026, 6, 30) }, harness.PartyAging.AskedAsOf);
        using var archive = new ZipArchive(new MemoryStream(file.Content));
        Assert.Contains("sections/payables-aging.csv", archive.Entries.Select(entry => entry.FullName));
        Assert.Contains("sections/receivables-aging.csv", archive.Entries.Select(entry => entry.FullName));
        var payables = new StreamReader(archive.GetEntry("sections/payables-aging.csv")!.Open()).ReadToEnd();
        // Due on the period end itself: the "due today" column (S-7), not overdue.
        Assert.Contains(",0,40,0,0,0,0,0,40,1", payables);
    }

    [Fact]
    public async Task Current_balances_cannot_be_exported_as_complete_historical_aging_without_a_dated_owner_source()
    {
        var harness = new ReportingHarness();
        harness.PartyAging.HistoricalConnected = false;
        harness.PartyAging.Receivables.Add(new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 11, 1), "100"));
        var permissions = new[] { ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead };
        var error = await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, permissions).RunAsync("party-aging",
            new Dictionary<string, string?> { ["asOf"] = "2026-10-31", ["direction"] = "receivable" }, null, null));
        Assert.Equal(503, error.StatusCode);
        Assert.Equal(ReportingProblemCodesV1.SourceNotConnected, error.Code);
        var file = await harness.Service(Reader, [.. permissions, ErpPermissions.ReportingAuditorPackageExport])
            .BuildAuditorPackageAsync(new("2026-01-01", "2026-10-31"));
        using var archive = new ZipArchive(new MemoryStream(file.Content));
        Assert.DoesNotContain(archive.Entries, entry => entry.FullName is "sections/receivables-aging.csv" or "sections/payables-aging.csv");
        using var manifest = JsonDocument.Parse(new StreamReader(archive.GetEntry("manifest.json")!.Open()).ReadToEnd());
        foreach (var id in new[] { "receivables-aging", "payables-aging" })
        {
            var section = Assert.Single(manifest.RootElement.GetProperty("sections").EnumerateArray(), item => item.GetProperty("id").GetString() == id);
            Assert.Equal("not-connected", section.GetProperty("status").GetString());
            Assert.False(section.GetProperty("complete").GetBoolean());
        }
        Assert.Empty(harness.PartyAging.Asked);
    }

    [Theory]
    [InlineData("csv", ErpPermissions.InventoryLabelsRead, false)]
    [InlineData("xlsx", ErpPermissions.ReportingExport, true)]
    [InlineData("zip", ErpPermissions.AccountingJournalsRead, false)]
    [InlineData("zip", ErpPermissions.ReportingAuditorPackageExport, true)]
    public async Task Export_bytes_are_not_released_when_required_authority_is_revoked_during_native_save(string format, string revoked, bool afterSave)
    {
        var harness = WithStock();
        var authority = new FakeAuthority([.. InventoryRead, ErpPermissions.ReportingExport,
            ErpPermissions.ReportingAuditorPackageExport, ErpPermissions.AccountingJournalsRead]);
        var saveObserved = false;
        void Revoke() { saveObserved = true; authority.Revoke(revoked); }
        if (afterSave) harness.SavedExport = Revoke; else harness.SavingExport = Revoke;
        var service = harness.Service(Reader, ReportingHarness.Company, authority);
        var error = format == "zip"
            ? await Assert.ThrowsAsync<ReportingException>(() => service.BuildAuditorPackageAsync(new("2026-01-01", "2026-11-22")))
            : await Assert.ThrowsAsync<ReportingException>(() => service.ExportAsync("stock-aging", new(format, AgingParameters(), 1, 100, null)));
        Assert.True(saveObserved); Assert.Equal(403, error.StatusCode);
        // This proves fail-closed release at the actual EF boundary, not transaction rollback in the unit provider.
    }

    [Theory]
    [InlineData(ErpPermissions.AccountingJournalsRead)]
    [InlineData(ErpPermissions.InventoryLabelsRead)]
    [InlineData(ErpPermissions.InventoryBalancesRead)]
    [InlineData(ErpPermissions.ReportingIntercompanyRead)]
    [InlineData(ErpPermissions.FinanceOpenItemsRead)]
    [InlineData(ErpPermissions.FinanceOpenItemsAmountRead)]
    public async Task Auditor_package_revalidates_every_actually_included_owner_after_the_last_section(string revoked)
    {
        var harness = WithStock(); harness.Intercompany.Outcome = ReportingSourceOutcomeV1.Found;
        var authority = new FakeAuthority([.. InventoryRead, ErpPermissions.ReportingAuditorPackageExport, ErpPermissions.AccountingJournalsRead,
            ErpPermissions.ReportingIntercompanyRead, ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead]);
        harness.PartyAging.AfterRead = receivable => { if (!receivable) authority.Revoke(revoked); };
        var error = await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, ReportingHarness.Company, authority)
            .BuildAuditorPackageAsync(new("2026-01-01", "2026-11-22")));
        Assert.Equal(403, error.StatusCode);
        await using var database = harness.Database(); Assert.Empty(await database.Exports.ToListAsync());
        Assert.Empty(harness.Audit.Events);
    }

    [Fact]
    public async Task Auditor_package_does_not_require_a_revoked_permission_for_a_section_that_was_not_connected_or_included()
    {
        var harness = WithStock(); harness.TrialBalance.Outcome = ReportingSourceOutcomeV1.NotConnected;
        var authority = new FakeAuthority([.. InventoryRead, ErpPermissions.ReportingAuditorPackageExport, ErpPermissions.AccountingJournalsRead]);
        harness.StockAging.AfterRead = () => authority.Revoke(ErpPermissions.AccountingJournalsRead);
        var file = await harness.Service(Reader, ReportingHarness.Company, authority).BuildAuditorPackageAsync(new("2026-01-01", "2026-11-22"));
        using var archive = new ZipArchive(new MemoryStream(file.Content));
        Assert.Contains("sections/stock-positions.csv", archive.Entries.Select(x => x.FullName));
        Assert.DoesNotContain("sections/trial-balance.csv", archive.Entries.Select(x => x.FullName));
        Assert.Equal(1, authority.AskedPermissions.Count(x => x == ErpPermissions.AccountingJournalsRead));
    }

    [Theory]
    [InlineData("party-aging", false)]
    [InlineData("party-aging", true)]
    [InlineData("intercompany", false)]
    [InlineData("intercompany", true)]
    public async Task Final_multi_permission_fence_does_not_release_rows_or_bytes_from_sequentially_stale_grants(string reportId, bool export)
    {
        var harness = SensitiveOwnerRows();
        var required = ReportingCatalogV1.Find(reportId)!.RequiredPermissions;
        var permissions = export ? required.Append(ErpPermissions.ReportingExport).ToArray() : required.ToArray();
        var authority = new FakeAuthority(permissions);
        var armed = false; var revoked = false; var saved = false; var afterSaveImages = 0; var lateSingles = 0;
        // Run has one final image after the owner read. Export has a post-save image inside RecordExport
        // AND a final image after it returns: revoke only during that last image, immediately before byte release.
        // An earlier grant was already returned when the LAST sequential permission measurement revokes it.
        authority.BeforeSingle = permission =>
        {
            if (export && saved && permission == permissions[0]) armed = ++afterSaveImages == 2;
            if (!armed) return;
            lateSingles++;
            if (permission == permissions[^1]) { authority.Revoke(permissions[0]); revoked = true; }
        };
        // The fake provides one explicit immutable image of its current state; it does not establish native SQL atomicity.
        authority.BeforeBatch = requested =>
        {
            if (export && saved) armed = ++afterSaveImages == 2;
            if (armed && requested.Contains(permissions[^1])) { authority.Revoke(permissions[0]); revoked = true; }
        };
        harness.PartyAging.AfterRead = _ => { if (!export) armed = true; };
        harness.Intercompany.AfterRead = () => { if (!export) armed = true; };
        harness.SavedExport = () => saved = true;
        var service = harness.Service(Reader, ReportingHarness.Company, authority);
        var error = export
            ? await Assert.ThrowsAsync<ReportingException>(() => service.ExportAsync(reportId,
                new("csv", SensitiveParameters(reportId), 1, 100, null)))
            : await Assert.ThrowsAsync<ReportingException>(() => service.RunAsync(reportId, SensitiveParameters(reportId), null, null));
        Assert.True(armed); Assert.True(revoked); Assert.Equal(403, error.StatusCode);
        Assert.Equal(0, lateSingles); Assert.True(authority.BatchCalls > 0);
        if (export) { Assert.True(saved); Assert.Equal(2, afterSaveImages); }
        // Export's unit provider proves fail-closed byte release after SaveChanges, not durable SQL rollback.
    }

    [Theory]
    [InlineData("null", 503)]
    [InlineData("missing", 503)]
    [InlineData("extra", 503)]
    [InlineData("replacement", 503)]
    [InlineData("foreign-company", 503)]
    [InlineData("foreign-actor", 503)]
    [InlineData("foreign-denial", 503)]
    [InlineData("failure", 503)]
    [InlineData("denied", 403)]
    [InlineData("permission-denied", 403)]
    [InlineData("partial-scope", 403)]
    [InlineData("no-company", 403)]
    [InlineData("changed-actor", 403)]
    [InlineData("changed-company", 403)]
    [InlineData("changed-membership", 403)]
    [InlineData("changed-authentication", 403)]
    public async Task Final_batch_requires_the_exact_actor_company_and_permission_image_without_falling_back(string fault, int status)
    {
        var harness = SensitiveOwnerRows();
        var authority = new FakeAuthority(ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead);
        authority.TransformBatch = image =>
        {
            Assert.NotNull(image);
            var scopes = image.Snapshot.PermissionScopes.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            switch (fault)
            {
                case "null": return null;
                case "missing": scopes.Remove(ErpPermissions.FinanceOpenItemsRead); break;
                case "extra": scopes.Add(ErpPermissions.ReportingExport, scopes.Values.First()); break;
                case "replacement": scopes.Remove(ErpPermissions.FinanceOpenItemsRead); scopes.Add(ErpPermissions.ReportingExport, scopes.Values.First()); break;
                case "foreign-company": return image with { CompanyId = ReportingHarness.OtherCompany };
                case "foreign-actor": return image with { ActorId = Other.ToString("D") };
                case "foreign-denial": return AuthorityRevalidationBatch.Denied(ReportingHarness.OtherCompany);
                case "failure": throw new InvalidOperationException("SENTETIK unavailable authority owner");
                case "denied": return AuthorityRevalidationBatch.Denied(ReportingHarness.Company);
                case "permission-denied": scopes[ErpPermissions.FinanceOpenItemsRead] = PermissionScope.Denied; break;
                case "partial-scope": scopes[ErpPermissions.FinanceOpenItemsRead] = scopes[ErpPermissions.FinanceOpenItemsRead] with { IsCompanyWide = false }; break;
                case "no-company": return image with { Snapshot = new AuthorizationSnapshot("SENTETIK-no-company", new HashSet<Guid>(), scopes) };
                case "changed-actor": harness.LastUser!.ActorId = Other.ToString("D"); break;
                case "changed-company": harness.LastCompany!.Set(ReportingHarness.OtherCompany); break;
                case "changed-membership": harness.LastUser!.Access = false; break;
                case "changed-authentication": harness.LastUser!.Authenticated = false; break;
            }
            return image with { Snapshot = new AuthorizationSnapshot("SENTETIK-batch-fault", image.Snapshot.AllowedCompanyIds, scopes) };
        };
        var error = await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, ReportingHarness.Company, authority)
            .RunAsync("party-aging", SensitiveParameters("party-aging"), null, null));
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(status == 403 ? "forbidden" : ReportingProblemCodesV1.SourceUnavailable, error.Code);
        Assert.Equal(1, authority.BatchCalls);
        Assert.Equal(new[] { ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead,
            ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead }, authority.AskedPermissions.ToArray());
        await using var database = harness.Database(); Assert.Empty(await database.Exports.ToListAsync());
        Assert.Empty(harness.Audit.Events);
    }

    [Fact]
    public async Task Final_fence_rejects_a_legacy_single_permission_provider_instead_of_releasing_a_report()
    {
        var harness = SensitiveOwnerRows();
        var authority = new SingleOnlyReportingAuthority();
        var error = await Assert.ThrowsAsync<ReportingException>(() => harness.Service(Reader, ReportingHarness.Company, authority)
            .RunAsync("party-aging", SensitiveParameters("party-aging"), null, null));
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), (error.StatusCode, error.Code));
        Assert.Equal(2, authority.Calls);
    }

    [Fact]
    public async Task Final_coherent_grant_image_releases_the_actual_owner_rows_and_measures_both_permissions_together()
    {
        var harness = SensitiveOwnerRows();
        var authority = new FakeAuthority(ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead);
        var service = harness.Service(Reader, ReportingHarness.Company, authority);
        var table = await service.RunAsync("party-aging", SensitiveParameters("party-aging"), null, null);
        Assert.Contains("123.45", Assert.Single(table.Rows));
        Assert.Equal(1, authority.BatchCalls);
        Assert.Equal(new[] { ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead,
            ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead }, authority.AskedPermissions.ToArray());
    }

    [Fact]
    public async Task Final_batch_preserves_cancellation_and_releases_no_rows()
    {
        var harness = SensitiveOwnerRows();
        using var cancellation = new CancellationTokenSource();
        var authority = new FakeAuthority(ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead);
        authority.BeforeBatch = _ => cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Service(Reader, ReportingHarness.Company, authority)
            .RunAsync("party-aging", SensitiveParameters("party-aging"), null, null, cancellation.Token));
        Assert.Equal(1, authority.BatchCalls);
        Assert.Empty(harness.Audit.Events);
    }

    private sealed class SingleOnlyReportingAuthority : IErpAuthorityRevalidationService
    {
        public int Calls;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Calls++;
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }

    private static ReportingHarness SensitiveOwnerRows()
    {
        var harness = new ReportingHarness();
        harness.PartyAging.Receivables.Add(new(Product, Location, Label, new DateOnly(2026, 11, 1), "123.45"));
        harness.Intercompany.Outcome = ReportingSourceOutcomeV1.Found;
        harness.Intercompany.Rows.Add(new(new DateOnly(2026, 11, 1), "invoice", Label, Product,
            ReportingHarness.OtherCompany, "receivable", Location, "123.45", "123.45", "open"));
        return harness;
    }

    private static Dictionary<string, string?> SensitiveParameters(string reportId) => reportId == "party-aging"
        ? new() { ["asOf"] = "2026-11-22", ["direction"] = "receivable" }
        : new() { ["from"] = "2026-01-01", ["to"] = "2026-11-22" };

    private static readonly string[] ReturnRead = [ErpPermissions.SalesReturnsRead, ErpPermissions.SalesOrdersPriceRead];
    private static readonly Guid ReturnParty = Guid.Parse("e0000000-0000-4000-8000-000000000101");
    private static readonly Guid ReturnCurrency = Guid.Parse("e2000000-0000-4000-8000-000000000101");

    private static Dictionary<string, string?> ReturnPeriod() => new() { ["from"] = "2026-11-01", ["to"] = "2026-11-30" };

    private static ReportingCustomerReturnSourceRowV1 ReturnRow(int number, DateOnly date, string state = "PendingApproval",
        string amount = "240.00") => new(Guid.Parse($"7e000000-0000-4000-8000-{number:D12}"), $"SENTETIK-MIF-{number}", date,
        $"SENTETIK-FTR-{number}", ReturnParty, state, ReturnCurrency, amount, number % 2 == 1, false, 1,
        new DateTimeOffset(2026, 11, 7, 8, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task The_customer_return_report_is_listed_only_for_the_sales_return_list_gate_and_runs_the_owner_rows_unchanged()
    {
        var harness = new ReportingHarness();
        Assert.DoesNotContain((await harness.Service(Reader, ErpPermissions.SalesReturnsRead).ListReportsAsync()).Reports,
            report => report.Id == ReportingCatalogV1.CustomerReturns);
        Assert.DoesNotContain((await harness.Service(Reader, ErpPermissions.SalesOrdersPriceRead).ListReportsAsync()).Reports,
            report => report.Id == ReportingCatalogV1.CustomerReturns);
        var listed = Assert.Single((await harness.Service(Reader, ReturnRead).ListReportsAsync()).Reports);
        Assert.Equal(("customer-returns", "sales", false), (listed.Id, listed.OwnerModule, listed.CanExport));
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ErpPermissions.SalesReturnsRead).RunAsync("customer-returns", ReturnPeriod(), null, null))).StatusCode);
        Assert.Empty(harness.CustomerReturns.Asked);

        harness.CustomerReturns.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 1), "Finalized", "1180.40"));
        harness.CustomerReturns.Rows.Add(ReturnRow(2, new DateOnly(2026, 11, 30), "Draft", "-0.005"));
        harness.CustomerReturns.HasMore = true;
        var table = await harness.Service(Reader, ReturnRead).RunAsync("customer-returns", ReturnPeriod(), 2, 2);
        Assert.Equal((ReportingHarness.Company, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), 2, 2), Assert.Single(harness.CustomerReturns.Asked));
        Assert.Equal(ReportingCatalogV1.Find("customer-returns")!.Columns.Select(column => column.Id), table.Columns);
        // Sales' exact amount text passes unchanged (never re-rounded or recomputed); the state is Sales' wire name.
        Assert.Equal(new string?[] { "SENTETIK-MIF-1", "2026-11-01", "SENTETIK-FTR-1", ReturnParty.ToString("D"), "Finalized",
            ReturnCurrency.ToString("D"), "1180.40", "true", "false", "1", "2026-11-07T08:00:00Z", "7e000000-0000-4000-8000-000000000001" },
            table.Rows[0].ToArray());
        Assert.Equal(("Draft", "-0.005"), (table.Rows[1][4], table.Rows[1][6]));
        Assert.Equal((2, 2, true), (table.Page, table.PageSize, table.HasMore));
        Assert.Equal(new ReportingSummaryItemV1("pageRows", "2"), Assert.Single(table.Summary));
    }

    [Fact]
    public async Task The_customer_return_report_without_a_connected_sales_source_or_with_a_malformed_owner_page_shows_no_rows()
    {
        var notConnected = new ReportingHarness();
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await Code(() => new ReportingServiceV1(notConnected.Database(),
            new FixedCompany(ReportingHarness.Company), new FakeUser(Reader, ReportingHarness.Company), new FakeAuthority(ReturnRead) { ActorId = Reader.ToString("D") },
            notConnected.StockAging, notConnected.NotConnected, notConnected.Recall, notConnected.Intercompany, notConnected.TrialBalance,
            notConnected.PartyAging, notConnected.NotConnected, notConnected.PartyBalances, notConnected.ReadyStock, notConnected.Shipments, notConnected.DispatchDifference, notConnected.Audit, new FakeCorrelation(), new FixedTime())
            .RunAsync("customer-returns", ReturnPeriod(), null, null)));

        async Task<(int, string)> RunWith(Action<FakeCustomerReturns> arrange)
        {
            var harness = new ReportingHarness();
            arrange(harness.CustomerReturns);
            return await Code(() => harness.Service(Reader, ReturnRead).RunAsync("customer-returns", ReturnPeriod(), null, null));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.Rows.Add(ReturnRow(1, new DateOnly(2026, 10, 31)))));
        Assert.Equal(unavailable, await RunWith(source => source.Rows.Add(ReturnRow(1, new DateOnly(2026, 12, 1)))));
        Assert.Equal(unavailable, await RunWith(source =>
        {
            source.Rows.Add(ReturnRow(2, new DateOnly(2026, 11, 9)));
            source.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 8)));
        }));
        Assert.Equal(unavailable, await RunWith(source =>
        {
            source.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 8)));
            source.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 9)));
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 8), amount: "1,180.40"))));
        Assert.Equal(unavailable, await RunWith(source => source.AnswerAs = ReportingHarness.OtherCompany));
        Assert.Equal((403, "forbidden"), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Denied));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.NotConnected));
    }

    [Fact]
    public async Task A_customer_return_export_needs_the_export_permission_and_keeps_the_return_id_column()
    {
        var harness = new ReportingHarness();
        harness.CustomerReturns.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 7)));
        var request = new ReportingExportRequestV1("csv", ReturnPeriod(), 1, 100, ["customerDocumentNo", "lineTotalAmount"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReturnRead).ExportAsync("customer-returns", request))).StatusCode);
        var file = await harness.Service(Reader, [.. ReturnRead, ErpPermissions.ReportingExport]).ExportAsync("customer-returns", request);
        var text = Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);
        Assert.Equal("Müşteri belge no,İade toplamı,İade kimliği\r\nSENTETIK-MIF-1,240.00,7e000000-0000-4000-8000-000000000001\r\n", text);
        Assert.Equal(("reporting.report.exported.v1", 1), (Assert.Single(harness.Audit.Events).EventType, file.RowCount));
    }

    [Fact]
    public async Task A_customer_return_export_writes_the_state_as_the_screen_shows_it_while_the_run_keeps_the_wire_value()
    {
        var harness = new ReportingHarness();
        harness.CustomerReturns.Rows.Add(ReturnRow(1, new DateOnly(2026, 11, 7), "PendingApproval"));
        harness.CustomerReturns.Rows.Add(ReturnRow(2, new DateOnly(2026, 11, 8), "Cancelled"));
        harness.CustomerReturns.Rows.Add(ReturnRow(3, new DateOnly(2026, 11, 9), "SENTETIK-FutureState"));
        var service = harness.Service(Reader, [.. ReturnRead, ErpPermissions.ReportingExport]);

        // The run result is the owner's wire value; the screen maps it (reportingText.ts cellValueLabels).
        var table = await service.RunAsync("customer-returns", ReturnPeriod(), null, null);
        Assert.Equal(new string?[] { "PendingApproval", "Cancelled", "SENTETIK-FutureState" }, table.Rows.Select(row => row[4]).ToArray());

        // The file has no screen: the state leaves as the screen's text; a state without a text is written as sent (as the screen shows it).
        var csv = await service.ExportAsync("customer-returns", new ReportingExportRequestV1("csv", ReturnPeriod(), 1, 100,
            ["customerDocumentNo", "state", "lineCount"]));
        Assert.Equal("Müşteri belge no,Durum,Satır,İade kimliği\r\n"
            + "SENTETIK-MIF-1,Onay bekliyor,1,7e000000-0000-4000-8000-000000000001\r\n"
            + "SENTETIK-MIF-2,İptal edildi,1,7e000000-0000-4000-8000-000000000002\r\n"
            + "SENTETIK-MIF-3,SENTETIK-FutureState,1,7e000000-0000-4000-8000-000000000003\r\n",
            Encoding.UTF8.GetString(csv.Content, 3, csv.Content.Length - 3));

        var xlsx = await service.ExportAsync("customer-returns", new ReportingExportRequestV1("xlsx", ReturnPeriod(), 1, 100, ["state"]));
        using var archive = new ZipArchive(new MemoryStream(xlsx.Content));
        var sheet = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
        Assert.Contains("<t xml:space=\"preserve\">Onay bekliyor</t>", sheet, StringComparison.Ordinal);
        Assert.Contains("<t xml:space=\"preserve\">İptal edildi</t>", sheet, StringComparison.Ordinal);
        Assert.DoesNotContain(">PendingApproval<", sheet, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_decided_wire_enum_columns_have_export_value_texts_and_an_other_column_or_report_keeps_its_value()
    {
        // KLN-D126: the customer return state; YOL-D143: the party balance list's sides and states; YOL-D144: the ready stock's
        // row kinds, piece states and allocation kinds; YOL-D143: the shipment report's allocation and measurement states.
        Assert.Equal(new[] { "customer-returns", "party-balances", "ready-stock", "shipments", "dispatch-difference" },
            ReportingTextsTrV1.CellValueLabels.Keys.ToArray());
        Assert.Equal(new[] { "unitKind" }, ReportingTextsTrV1.CellValueLabels["dispatch-difference"].Keys.ToArray());
        Assert.Equal(new[] { "readyState", "measureState" }, ReportingTextsTrV1.CellValueLabels["shipments"].Keys.ToArray());
        Assert.Equal(new[] { "rowKind", "pieceState", "demandKind", "ownership", "ownerKind", "availableState" }, ReportingTextsTrV1.CellValueLabels["ready-stock"].Keys.ToArray());
        Assert.Equal(new[] { "balanceSide", "tryEquivalentSide", "tryEquivalentState", "calculation" },
            ReportingTextsTrV1.CellValueLabels["party-balances"].Keys.ToArray());
        Assert.Equal(new[] { "state" }, ReportingTextsTrV1.CellValueLabels["customer-returns"].Keys.ToArray());
        Assert.Equal("Kesinleşti", ReportingTextsTrV1.CellValue("customer-returns", "state", "Finalized"));
        Assert.Equal("Finalized", ReportingTextsTrV1.CellValue("customer-returns", "customerDocumentNo", "Finalized"));
        // The intercompany status has no screen text (reportingText.ts), so its file keeps the owner's value.
        Assert.Equal("Finalized", ReportingTextsTrV1.CellValue("intercompany", "status", "Finalized"));
        Assert.Null(ReportingTextsTrV1.CellValue("customer-returns", "state", null));
    }

    private static async Task<(int, string)> Code(Func<Task> action)
    {
        var exception = await Assert.ThrowsAsync<ReportingException>(action);
        return (exception.StatusCode, exception.Code);
    }
}

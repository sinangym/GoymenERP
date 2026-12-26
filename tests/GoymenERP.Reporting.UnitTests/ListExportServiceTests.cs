using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>AG-039: the shared list export. The list and its rows are SENTETIK; the price column stands for any priced list.</summary>
public sealed class ListExportServiceTests
{
    private const string Read = ErpPermissions.CounterpartyPartiesRead;
    private const string Export = ErpPermissions.CounterpartyPartiesExport;
    private const string Price = ErpPermissions.ManufacturingScrapPricesRead;
    private static readonly Guid Reader = Guid.Parse("a1000000-0000-4000-8000-0000000000e1");
    private static readonly Row[] TwoRows = [new("C-1", "SENTETIK, A.Ş.", "12.50"), new("=C-2", null, "3")];

    [Fact]
    public async Task A_list_leaves_as_a_file_with_one_record_and_one_audit_event_that_name_the_list_its_filters_and_columns()
    {
        var harness = new ReportingHarness();
        var file = await Service(harness, new FakeAuthority(Read, Price)).ExportAsync(Request(TwoRows));

        Assert.Equal("Kod,Unvan,Fiyat\r\nC-1,\"SENTETIK, A.Ş.\",12.50\r\n'=C-2,,3\r\n", Text(file));
        Assert.Equal((2, "text/csv; charset=utf-8"), (file.RowCount, file.ContentType));
        Assert.StartsWith("cariler-", file.FileName, StringComparison.Ordinal);
        await using var database = harness.Database();
        var record = Assert.Single(await database.Exports.ToListAsync());
        Assert.Equal((file.ExportId, ReportingHarness.Company, Reader, "list.cariler", 2, file.ContentSha256),
            (record.Id, record.CompanyId, record.ActorUserId, record.ReportId, record.RowCount, record.ContentSha256));
        Assert.Equal("""{"kind":"1","q":"SENTETIK"}""", record.ParametersJson);
        var audit = Assert.Single(harness.Audit.Events);
        Assert.Equal(("reporting.list.exported.v1", Read, Reader.ToString("D")), (audit.EventType, audit.PermissionCode, audit.ActorId));
        foreach (var expected in new[] { "list.cariler", "\"rowCount\":2", "\"q\":\"SENTETIK\"", "\"price\"", file.ContentSha256 })
            Assert.Contains(expected, audit.AfterJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_price_permission_the_price_column_is_absent_from_the_file_and_the_record()
    {
        var harness = new ReportingHarness();
        var file = await Service(harness, new FakeAuthority(Read)).ExportAsync(Request(TwoRows));
        Assert.Equal("Kod,Unvan\r\nC-1,\"SENTETIK, A.Ş.\"\r\n'=C-2,\r\n", Text(file));
        await using var database = harness.Database();
        Assert.Equal("""["code","legalName"]""", (await database.Exports.SingleAsync()).ColumnsJson);
    }

    /// <summary>KLN-D152: the list's own read is what counts; the report export permission neither replaces it nor is asked for.</summary>
    [Theory]
    [InlineData(Price)]
    [InlineData(ErpPermissions.ReportingExport)]
    public async Task Who_may_not_read_the_list_is_refused_before_it_is_read(string held)
    {
        var harness = new ReportingHarness();
        var reads = 0;
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, new FakeAuthority(held))
            .ExportAsync(Request(TwoRows, onRead: _ => reads++)));
        Assert.Equal((403, 0), (refusal.StatusCode, reads));
        await NothingLeftAsync(harness);
    }

    /// <summary>A reader limited to some records gets exactly what the owner's read gives them; a limited price permission shows no price.</summary>
    [Fact]
    public async Task A_reader_limited_to_some_records_exports_only_the_rows_the_owner_returned_and_no_price()
    {
        var harness = new ReportingHarness();
        var file = await Service(harness, new LimitedAuthority()).ExportAsync(Request([TwoRows[0]]));
        Assert.Equal("Kod,Unvan\r\nC-1,\"SENTETIK, A.Ş.\"\r\n", Text(file));
        await using var database = harness.Database();
        Assert.Equal(1, (await database.Exports.SingleAsync()).RowCount);
    }

    [Fact]
    public async Task A_price_permission_lost_while_the_list_is_read_lets_no_file_out()
    {
        var harness = new ReportingHarness();
        var authority = new FakeAuthority(Read, Price);
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, authority)
            .ExportAsync(Request(TwoRows, onRead: _ => authority.Revoke(Price))));
        Assert.Equal(403, refusal.StatusCode);
        await NothingLeftAsync(harness);
    }

    [Fact]
    public async Task An_empty_list_is_a_file_with_headers_only_and_a_list_over_the_limit_is_refused_and_never_cut()
    {
        var harness = new ReportingHarness();
        var service = Service(harness, new FakeAuthority(Read));
        var empty = await service.ExportAsync(Request([]));
        Assert.Equal((0, "Kod,Unvan\r\n"), (empty.RowCount, Text(empty)));

        var asked = 0;
        var full = Enumerable.Range(1, ListExportLimits.MaximumRows).Select(number => new Row("C-" + number, "SENTETIK", "1")).ToArray();
        Assert.Equal(ListExportLimits.MaximumRows, (await service.ExportAsync(Request(full, onRead: limit => asked = limit))).RowCount);
        Assert.Equal(ListExportLimits.MaximumRows + 1, asked);
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => service.ExportAsync(Request([.. full, new("C-0", null, null)])));
        Assert.Equal((422, ListExportLimits.TooLargeCode), (refusal.StatusCode, refusal.Code));
        Assert.Equal(2, harness.Audit.Events.Count);
    }

    [Fact]
    public async Task An_unknown_format_a_silent_owner_or_another_company_gives_no_file()
    {
        var harness = new ReportingHarness();
        var service = Service(harness, new FakeAuthority(Read));
        Assert.Equal((400, ReportingProblemCodesV1.FormatInvalid), await Refusal(() => service.ExportAsync(Request(TwoRows, format: "pdf"))));
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Refusal(() => service.ExportAsync(Request(null))));
        Assert.Equal(403, (await Refusal(() => Service(harness, new FakeAuthority(Read), Guid.NewGuid())
            .ExportAsync(Request(TwoRows)))).Item1);
        await NothingLeftAsync(harness);

        static async Task<(int, string)> Refusal(Func<Task> export)
        {
            var refusal = await Assert.ThrowsAsync<ReportingException>(export);
            return (refusal.StatusCode, refusal.Code);
        }
    }

    /// <summary>Product's read right is not in the permission catalogue: the owner measures it, as often as a catalogue permission.</summary>
    [Fact]
    public async Task An_owner_that_measures_its_own_read_right_decides_instead_of_the_catalogue_and_a_right_lost_meanwhile_gives_no_file()
    {
        const string right = "sentetik.owner.read";
        var harness = new ReportingHarness();
        var service = Service(harness, new FakeAuthority());
        var measured = 0;
        var file = await service.ExportAsync(Request(TwoRows) with { ReadPermission = right, HoldsReadRight = _ => Task.FromResult(++measured > 0) });
        Assert.Equal((2, 3), (file.RowCount, measured));
        Assert.Equal(right, Assert.Single(harness.Audit.Events).PermissionCode);

        var lost = new ReportingHarness();
        var held = true;
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => Service(lost, new FakeAuthority(Read)).ExportAsync(
            Request(TwoRows, onRead: _ => held = false) with { ReadPermission = right, HoldsReadRight = _ => Task.FromResult(held) }));
        Assert.Equal(403, refusal.StatusCode);
        await NothingLeftAsync(lost);
    }

    /// <summary>KLN-D158: for a list with an export permission of its own, reading and exporting are two rights and both are asked.</summary>
    [Theory]
    [InlineData(Read)]
    [InlineData(Export)]
    public async Task A_list_with_its_own_export_permission_is_refused_to_who_holds_only_one_of_the_two(string held)
    {
        var harness = new ReportingHarness();
        var reads = 0;
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, new FakeAuthority(held))
            .ExportAsync(Request(TwoRows, onRead: _ => reads++) with { ExportPermission = Export }));
        Assert.Equal((403, 0), (refusal.StatusCode, reads));
        await NothingLeftAsync(harness);
    }

    [Fact]
    public async Task With_both_rights_the_file_leaves_and_the_audit_event_names_the_export_permission()
    {
        var harness = new ReportingHarness();
        var file = await Service(harness, new FakeAuthority(Read, Export)).ExportAsync(Request(TwoRows) with { ExportPermission = Export });
        Assert.Equal(2, file.RowCount);
        Assert.Equal(Export, Assert.Single(harness.Audit.Events).PermissionCode);
    }

    [Fact]
    public async Task An_export_permission_lost_while_the_list_is_read_or_limited_to_some_records_lets_no_file_out()
    {
        var harness = new ReportingHarness();
        var authority = new FakeAuthority(Read, Export);
        var lost = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, authority)
            .ExportAsync(Request(TwoRows, onRead: _ => authority.Revoke(Export)) with { ExportPermission = Export }));
        var limited = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, new LimitedAuthority())
            .ExportAsync(Request(TwoRows) with { ExportPermission = Export }));
        Assert.Equal((403, 403), (lost.StatusCode, limited.StatusCode));
        await NothingLeftAsync(harness);
    }

    private sealed class LimitedAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, false, new HashSet<string>(["ROLE-TEST"]), new HashSet<Guid>([Reader]), new HashSet<Guid>(), new HashSet<Guid>()));
    }

    private sealed record Row(string Code, string? LegalName, string? Price);

    private static ListExportRequest<Row> Request(IReadOnlyList<Row>? rows, string format = "csv", Action<int>? onRead = null) => new(
        "cariler", "Cariler", format, Read, new Dictionary<string, string> { ["q"] = "SENTETIK", ["kind"] = "1" },
        [
            new("code", "Kod", ReportingColumnKindV1.Text, row => row.Code),
            new("legalName", "Unvan", ReportingColumnKindV1.Text, row => row.LegalName),
            new("price", "Fiyat", ReportingColumnKindV1.Number, row => row.Price, Price),
        ],
        (limit, _) =>
        {
            onRead?.Invoke(limit);
            return Task.FromResult<IReadOnlyList<Row>?>(rows);
        });

    private static ListExportService Service(ReportingHarness harness, IErpAuthorityRevalidationService authority, Guid? userCompany = null)
    {
        var company = new FixedCompany(ReportingHarness.Company);
        return new ListExportService(harness.Database(company), company, new FakeUser(Reader, userCompany ?? ReportingHarness.Company), authority,
            harness.Audit, new FakeCorrelation(), new FixedTime());
    }

    private static string Text(ReportingFileV1 file) => Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3);

    private static async Task NothingLeftAsync(ReportingHarness harness)
    {
        await using var database = harness.Database();
        Assert.Empty(await database.Exports.ToListAsync());
        Assert.Empty(harness.Audit.Events);
    }
}

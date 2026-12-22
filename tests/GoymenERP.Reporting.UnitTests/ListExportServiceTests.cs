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
    private const string Price = ErpPermissions.ManufacturingScrapPricesRead;
    private static readonly Guid Reader = Guid.Parse("a1000000-0000-4000-8000-0000000000e1");
    private static readonly Row[] TwoRows = [new("C-1", "SENTETIK, A.Ş.", "12.50"), new("=C-2", null, "3")];

    [Fact]
    public async Task A_list_leaves_as_a_file_with_one_record_and_one_audit_event_that_name_the_list_its_filters_and_columns()
    {
        var harness = new ReportingHarness();
        var file = await Service(harness, new FakeAuthority(Read, ErpPermissions.ReportingExport, Price)).ExportAsync(Request(TwoRows));

        Assert.Equal("Kod,Unvan,Fiyat\r\nC-1,\"SENTETIK, A.Ş.\",12.50\r\n'=C-2,,3\r\n", Text(file));
        Assert.Equal((2, "text/csv; charset=utf-8"), (file.RowCount, file.ContentType));
        Assert.StartsWith("cariler-", file.FileName, StringComparison.Ordinal);
        await using var database = harness.Database();
        var record = Assert.Single(await database.Exports.ToListAsync());
        Assert.Equal((file.ExportId, ReportingHarness.Company, Reader, "list.cariler", 2, file.ContentSha256),
            (record.Id, record.CompanyId, record.ActorUserId, record.ReportId, record.RowCount, record.ContentSha256));
        Assert.Equal("""{"kind":"1","q":"SENTETIK"}""", record.ParametersJson);
        var audit = Assert.Single(harness.Audit.Events);
        Assert.Equal(("reporting.list.exported.v1", ErpPermissions.ReportingExport, Reader.ToString("D")), (audit.EventType, audit.PermissionCode, audit.ActorId));
        foreach (var expected in new[] { "list.cariler", "\"q\":\"SENTETIK\"", "\"price\"", file.ContentSha256 })
            Assert.Contains(expected, audit.AfterJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_price_permission_the_price_column_is_absent_from_the_file_and_the_record()
    {
        var harness = new ReportingHarness();
        var file = await Service(harness, new FakeAuthority(Read, ErpPermissions.ReportingExport)).ExportAsync(Request(TwoRows));
        Assert.Equal("Kod,Unvan\r\nC-1,\"SENTETIK, A.Ş.\"\r\n'=C-2,\r\n", Text(file));
        await using var database = harness.Database();
        Assert.Equal("""["code","legalName"]""", (await database.Exports.SingleAsync()).ColumnsJson);
    }

    [Theory]
    [InlineData(Read)]
    [InlineData(ErpPermissions.ReportingExport)]
    public async Task One_of_the_two_permissions_alone_is_refused_before_the_list_is_read(string held)
    {
        var harness = new ReportingHarness();
        var reads = 0;
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, new FakeAuthority(held))
            .ExportAsync(Request(TwoRows, onRead: _ => reads++)));
        Assert.Equal((403, 0), (refusal.StatusCode, reads));
        await NothingLeftAsync(harness);
    }

    [Fact]
    public async Task A_price_permission_lost_while_the_list_is_read_lets_no_file_out()
    {
        var harness = new ReportingHarness();
        var authority = new FakeAuthority(Read, ErpPermissions.ReportingExport, Price);
        var refusal = await Assert.ThrowsAsync<ReportingException>(() => Service(harness, authority)
            .ExportAsync(Request(TwoRows, onRead: _ => authority.Revoke(Price))));
        Assert.Equal(403, refusal.StatusCode);
        await NothingLeftAsync(harness);
    }

    [Fact]
    public async Task An_empty_list_is_a_file_with_headers_only_and_a_list_over_the_limit_is_refused_and_never_cut()
    {
        var harness = new ReportingHarness();
        var service = Service(harness, new FakeAuthority(Read, ErpPermissions.ReportingExport));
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
        var service = Service(harness, new FakeAuthority(Read, ErpPermissions.ReportingExport));
        Assert.Equal((400, ReportingProblemCodesV1.FormatInvalid), await Refusal(() => service.ExportAsync(Request(TwoRows, format: "pdf"))));
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Refusal(() => service.ExportAsync(Request(null))));
        Assert.Equal(403, (await Refusal(() => Service(harness, new FakeAuthority(Read, ErpPermissions.ReportingExport), Guid.NewGuid())
            .ExportAsync(Request(TwoRows)))).Item1);
        await NothingLeftAsync(harness);

        static async Task<(int, string)> Refusal(Func<Task> export)
        {
            var refusal = await Assert.ThrowsAsync<ReportingException>(export);
            return (refusal.StatusCode, refusal.Code);
        }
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

    private static ListExportService Service(ReportingHarness harness, FakeAuthority authority, Guid? userCompany = null)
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

using System.Net;
using System.Text;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// H-4 through the REAL host and SQL Server: the list's query filters (strict ISO dates, a status by its exact name, a
/// bank fragment) and its footer, and the entry / exit slip PDFs (attachment, nosniff, company-bound, 400 / 403). SENTETIK.
/// </summary>
public sealed partial class FinanceCustomerInstrumentApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_filtered_list_footer_and_the_slip_pdfs_are_served_over_HTTP_for_the_selected_company()
    {
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Clerk, CompanyA, PortfolioGrants);
        await run.GrantAsync(Other, CompanyB, FinancePermissionNames.CustomerInstrumentRead,
            FinancePermissionNames.CustomerInstrumentAmountRead);
        using var clerk = run.Client(Clerk, CompanyA);
        using var foreignCompany = run.Client(Other, CompanyB);
        using var ungranted = run.Client(Other, CompanyA);

        var ids = new List<Guid>();
        foreach (var serial in new[] { "SENTETIK-CEK-H4-1", "SENTETIK-CEK-H4-2" })
        {
            using var received = await clerk.SendAsync(Post(FinanceEndpoints.CustomerInstrumentsPath, $"SENTETIK-{serial}",
                Guid.NewGuid().ToString("N"), Receive(serial)));
            Assert.Equal(HttpStatusCode.OK, received.StatusCode);
            ids.Add((await Json(received)).GetProperty("resource").GetProperty("id").GetGuid());
        }

        using (var deposited = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{ids[0]:D}/status-changes",
                   "SENTETIK-h4-deposit", Guid.NewGuid().ToString("N"),
                   new CustomerInstrumentStatusChangeRequest(ids[0], "1", CustomerInstrumentTransition.DepositForCollection,
                       new DateOnly(2026, 9, 25), bank, null))))
        {
            Assert.Equal(HttpStatusCode.OK, deposited.StatusCode);
        }

        using (var list = await clerk.GetAsync(
                   $"{FinanceEndpoints.CustomerInstrumentsPath}?status=InPortfolio&bankName=SENTETIK&dueFrom=2026-10-01&dueTo=2026-10-31"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var body = await Json(list);
            Assert.Equal(ids[1], Assert.Single(body.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
            var total = Assert.Single(body.GetProperty("totals").EnumerateArray());
            Assert.Equal((Lira, 1, "1000.00"), (total.GetProperty("currencyId").GetGuid(), total.GetProperty("count").GetInt32(),
                total.GetProperty("amount").GetProperty("money").GetProperty("amount").GetString()));
        }

        using (var all = await clerk.GetAsync(FinanceEndpoints.CustomerInstrumentsPath))
        {
            var total = Assert.Single((await Json(all)).GetProperty("totals").EnumerateArray());
            // md.2: one at the bank, one in the portfolio — both uncollected, so remaining = face value over HTTP too.
            Assert.Equal((2, "2000.00", "2000.00"), (total.GetProperty("count").GetInt32(),
                total.GetProperty("amount").GetProperty("money").GetProperty("amount").GetString(),
                total.GetProperty("remaining").GetProperty("money").GetProperty("amount").GetString()));
        }

        // Company B's reader lists none of company A's instruments and gets no footer line.
        using (var foreign = await foreignCompany.GetAsync($"{FinanceEndpoints.CustomerInstrumentsPath}?bankName=SENTETIK"))
        {
            Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
            var body = await Json(foreign);
            Assert.Empty(body.GetProperty("items").EnumerateArray());
            Assert.Empty(body.GetProperty("totals").EnumerateArray());
        }

        foreach (var invalid in new[]
                 {
                     "status=inportfolio", "status=1", "status=99", "dueFrom=2026-1-01", "dueFrom=2026-11-01&dueTo=2026-10-01",
                     "bankName=%20SENTETIK", "status=InPortfolio&status=Collected", "dueTo=2026-10-31&dueTo=2026-11-30",
                 })
        {
            using var refused = await clerk.GetAsync($"{FinanceEndpoints.CustomerInstrumentsPath}?{invalid}");
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, invalid);
        }

        foreach (var (direction, prefix) in new[] { ("Entry", "Cek_Giris_Bordrosu"), ("Exit", "Cek_Cikis_Bordrosu") })
        {
            using var pdf = await clerk.GetAsync($"{FinanceEndpoints.CustomerInstrumentSlipPdfPath}?direction={direction}&from=2026-09-01&to=2026-09-30");
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
            Assert.Equal("nosniff", Assert.Single(pdf.Headers.GetValues("X-Content-Type-Options")));
            Assert.StartsWith(prefix, pdf.Content.Headers.ContentDisposition!.FileNameStar ?? pdf.Content.Headers.ContentDisposition.FileName,
                StringComparison.Ordinal);
            var bytes = await pdf.Content.ReadAsByteArrayAsync();
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        }

        // Company B's reader gets its own (empty) slip; a reader without the grant in company A gets 403; bad queries 400.
        using (var foreignSlip = await foreignCompany.GetAsync($"{FinanceEndpoints.CustomerInstrumentSlipPdfPath}?direction=Entry&from=2026-09-01&to=2026-09-30"))
        {
            Assert.Equal(HttpStatusCode.OK, foreignSlip.StatusCode);
        }

        using (var forbidden = await ungranted.GetAsync($"{FinanceEndpoints.CustomerInstrumentSlipPdfPath}?direction=Entry&from=2026-09-01&to=2026-09-30"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        foreach (var invalid in new[]
                 {
                     "direction=entry&from=2026-09-01&to=2026-09-30", "direction=1&from=2026-09-01&to=2026-09-30",
                     "direction=Entry&from=2026-09-30&to=2026-09-01", "direction=Entry&from=2026-9-01&to=2026-09-30",
                     "direction=Entry&to=2026-09-30",
                 })
        {
            using var refused = await clerk.GetAsync($"{FinanceEndpoints.CustomerInstrumentSlipPdfPath}?{invalid}");
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, invalid);
        }
    }
}

using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A11 race with the REAL increase command on the REAL host and a REAL SQL Server: the bağlantı allocation
/// revision route (15 → 20 kg) and the order cancellation route run at the same time, several rounds. Whatever wins, a cancelled order
/// never keeps a bound share, and an order that was not cancelled keeps what its successful increase recorded. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A11_a_real_increase_and_a_real_cancellation_racing_never_leave_a_share_on_a_cancelled_order_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        await GrantAsync(run, TestUsers.CompanyA, Company, SalesPermissionManifestV1.ContractsWrite, SalesPermissionManifestV1.ContractsRead,
            SalesPermissionManifestV1.OrdersCancel, SalesPermissionManifestV1.DraftsRead);
        var outcomes = new List<string>();
        for (var round = 0; round < 5; round++)
        {
            var (draft, line, contractId) = await A11OrderWithShareAsync(run, $"a11-inc-{round}", shareOf: 15m, requested: null);
            var allocation = await run.ScalarAsync<Guid>(LastRevision("[AllocationId]"), ("@l", line));
            var commitmentVersion = await run.ScalarAsync<long>(
                "SELECT [Version] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
            using var increaseClient = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
            using var cancelClient = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
            string token;
            using (var impact = await cancelClient.GetAsync($"/api/v1/sales/drafts/{draft.Id:D}/cancellation-impact"))
            {
                var body = await impact.Content.ReadAsStringAsync();
                Assert.True(impact.StatusCode == HttpStatusCode.OK, body);
                token = JsonDocument.Parse(body).RootElement.GetProperty("impactToken").GetString()!;
            }

            var increase = increaseClient.SendAsync(Post($"/api/v1/sales/contracts/{contractId:D}/commitment/allocations/{allocation:D}/revisions",
                $"{{\"expectedVersion\":\"{commitmentVersion}\",\"quantity\":\"20\",\"reason\":\"SENTETIK artış\"}}", $"a11-inc-{round}-increase"));
            var cancel = cancelClient.SendAsync(Post($"/api/v1/sales/drafts/{draft.Id:D}/cancel",
                $"{{\"expectedVersion\":\"{draft.Version}\",\"reason\":\"SENTETIK iptal\",\"impactToken\":\"{token}\"}}", $"a11-inc-{round}-cancel"));
            using var increased = await increase;
            using var cancelled = await cancel;

            var isCancelled = await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCancellations] WHERE [DraftId] = @d", ("@d", draft.Id)) == 1;
            var share = await run.ScalarAsync<decimal>(LastRevision("[Quantity]"), ("@l", line));
            var allocated = await run.ScalarAsync<decimal>(
                "SELECT [AllocatedQuantity] FROM [sales].[ContractCommitments] WHERE [ContractId] = @c", ("@c", contractId));
            outcomes.Add($"{(int)increased.StatusCode}/{(int)cancelled.StatusCode}/{(isCancelled ? "cancelled" : "open")}/{share}");
            Assert.Equal(isCancelled, cancelled.StatusCode == HttpStatusCode.OK);
            if (isCancelled)
            {
                Assert.True(share == 0m && allocated == 0m, $"round {round}: a cancelled order kept a {share} share ({string.Join(", ", outcomes)})");
            }
            else
            {
                Assert.Equal(increased.StatusCode == HttpStatusCode.OK ? 20m : 15m, share);
            }
        }
    }
}

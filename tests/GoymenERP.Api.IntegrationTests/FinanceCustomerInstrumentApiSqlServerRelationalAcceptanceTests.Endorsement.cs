using System.Net;
using System.Text;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f1a / P2-f1c over the REAL host and SQL Server: the endorse endpoint's HTTP contract (the Idempotency-Key header,
/// the strict JSON body, the route/body id match, the replay headers, the stale 409 and the date field's own 422 issue),
/// and the P2-f1c endpoints — the overdue endorsed list, the per-item bulk settlement and the endorsement allocation —
/// as a client sees them. The supplier role and the open period are SENTETIK stand-ins; grants are synthetic roles of
/// this test's own database (never a real role).
/// </summary>
public sealed partial class FinanceCustomerInstrumentApiSqlServerRelationalAcceptanceTests
{
    private static readonly Guid Supplier = Guid.Parse("f1600000-0000-4000-8000-000000000011");
    private static readonly Guid SupplierAccount = Guid.Parse("f1600000-0000-4000-8000-000000000012");

    [SqlServerFact]
    public async Task The_endorse_endpoint_reads_the_key_and_a_strict_body_matches_the_route_and_replays_with_its_headers()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Clerk, CompanyA, [.. PortfolioGrants, FinancePermissionNames.CustomerInstrumentEndorse]);
        using var clerk = run.Client(Clerk, CompanyA);
        var id = await ReceiveOverHttpAsync(clerk, "SENTETIK-CEK-HTTP-E1");
        var path = $"{FinanceEndpoints.CustomerInstrumentsPath}/{id:D}/endorse";
        var endorse = new CustomerInstrumentEndorseRequest(id, "1", Supplier, SupplierAccount, new DateOnly(2026, 9, 26),
            "SENTETIK ciro", Purpose: FinanceOutgoingPurposeV1.SupplierPayment);

        // No Idempotency-Key: a code-less 400; surrounding whitespace in the key is refused, never trimmed.
        using (var request = Post(path, "unused", Guid.NewGuid().ToString("N"), endorse))
        {
            request.Headers.Remove("Idempotency-Key");
            using var missingKey = await clerk.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        }

        using (var request = Post(path, "unused", Guid.NewGuid().ToString("N"), endorse))
        {
            request.Headers.Remove("Idempotency-Key");
            request.Headers.TryAddWithoutValidation("Idempotency-Key", " SENTETIK-padded ");
            using var padded = await clerk.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, padded.StatusCode);
        }

        // Strict body: an unknown field is a 400, a non-JSON body a 415, another instrument in the body than the route a 400.
        using (var unknown = await clerk.SendAsync(Raw(path, "SENTETIK-endorse-unknown",
                   $$"""{"instrumentId":"{{id:D}}","expectedVersion":"1","endorseePartyId":"{{Supplier:D}}","endorseeCompanyAccountId":"{{SupplierAccount:D}}","endorsedOn":"2026-09-26","note":null,"extra":1}""",
                   "application/json")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        }

        using (var text = await clerk.SendAsync(Raw(path, "SENTETIK-endorse-text", "endorse", "text/plain")))
        {
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, text.StatusCode);
        }

        using (var mismatch = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{Guid.NewGuid():D}/endorse",
                   "SENTETIK-endorse-mismatch", Guid.NewGuid().ToString("N"), endorse)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        }

        // #1285 review P3: a missing date is the date field's own issue.
        using (var noDate = await clerk.SendAsync(Post(path, "SENTETIK-endorse-no-date", Guid.NewGuid().ToString("N"),
                   endorse with { EndorsedOn = default })))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, noDate.StatusCode);
            var issue = Assert.Single((await Json(noDate)).GetProperty("issues").EnumerateArray());
            Assert.Equal(("endorsedOn", CustomerInstrumentRules.EndorsedOnRequired),
                (issue.GetProperty("field").GetString(), issue.GetProperty("code").GetString()));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE ToStatus = 7"));
        var firstCorrelation = Guid.NewGuid().ToString("N");
        using (var endorsed = await clerk.SendAsync(Post(path, "SENTETIK-endorse", firstCorrelation, endorse)))
        {
            Assert.Equal(HttpStatusCode.OK, endorsed.StatusCode);
            Assert.False(endorsed.Headers.Contains("Idempotency-Replayed"));
            var resource = (await Json(endorsed)).GetProperty("resource");
            Assert.Equal(("Endorsed", "2", SupplierAccount), (resource.GetProperty("status").GetString(),
                resource.GetProperty("version").GetString(), resource.GetProperty("endorseeCompanyAccountId").GetGuid()));
        }

        using (var replay = await clerk.SendAsync(Post(path, "SENTETIK-endorse", Guid.NewGuid().ToString("N"), endorse)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal(firstCorrelation, Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        using (var otherPayload = await clerk.SendAsync(Post(path, "SENTETIK-endorse", Guid.NewGuid().ToString("N"),
                   endorse with { Note = "SENTETIK başka" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, otherPayload.StatusCode);
        }

        using (var stale = await clerk.SendAsync(Post(path, "SENTETIK-endorse-stale", Guid.NewGuid().ToString("N"), endorse)))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("VersionConflict", (await Json(stale)).GetProperty("outcome").GetString());
        }

        // Without the endorse grant the endpoint answers a code-less 403 and writes nothing.
        await run.GrantAsync(Other, CompanyA, PortfolioGrants);
        using var noEndorse = run.Client(Other, CompanyA);
        var second = await ReceiveOverHttpAsync(noEndorse, "SENTETIK-CEK-HTTP-E2");
        using (var denied = await noEndorse.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{second:D}/endorse",
                   "SENTETIK-endorse-denied", Guid.NewGuid().ToString("N"), endorse with { InstrumentId = second })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE ToStatus = 7"));
    }

    [SqlServerFact]
    public async Task Overdue_endorsements_are_listed_settled_per_item_and_an_endorsement_is_allocated_over_HTTP()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Clerk, CompanyA, [.. PortfolioGrants, FinancePermissionNames.CustomerInstrumentEndorse,
            FinancePermissionNames.AllocationWrite, FinancePermissionNames.AllocationRead]);
        using var clerk = run.Client(Clerk, CompanyA);
        var allocated = await EndorseOverHttpAsync(clerk, "SENTETIK-CEK-HTTP-A1");
        var settled = await EndorseOverHttpAsync(clerk, "SENTETIK-CEK-HTTP-A2");
        var item = await run.OpenItemAsync("1000.00");

        // The endorsement allocation: route/body mismatch 400, then one save; the list shows what is left unallocated.
        var allocation = new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), allocated, "2", item, "1", "600.00",
            "SENTETIK ciro dağıtımı", new DateOnly(2026, 9, 28));
        using (var mismatch = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{settled:D}/allocations",
                   "SENTETIK-allocate-mismatch", Guid.NewGuid().ToString("N"), allocation)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        }

        var allocationCorrelation = Guid.NewGuid().ToString("N");
        using (var created = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{allocated:D}/allocations",
                   "SENTETIK-allocate", allocationCorrelation, allocation)))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            Assert.Equal("600.00", (await Json(created)).GetProperty("resource").GetProperty("amount").GetProperty("money")
                .GetProperty("amount").GetString());
        }

        using (var replay = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{allocated:D}/allocations",
                   "SENTETIK-allocate", Guid.NewGuid().ToString("N"), allocation)))
        {
            Assert.Equal(allocationCorrelation, Assert.Single(replay.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        using (var page = await clerk.GetAsync($"{FinanceEndpoints.CustomerInstrumentsPath}/{allocated:D}/allocations"))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var body = await Json(page);
            Assert.Equal(("1000.00", "400.00"), (
                body.GetProperty("originalAmount").GetProperty("money").GetProperty("amount").GetString(),
                body.GetProperty("unallocatedAmount").GetProperty("money").GetProperty("amount").GetString()));
            Assert.Single(body.GetProperty("items").EnumerateArray());
        }

        using (var missing = await clerk.GetAsync($"{FinanceEndpoints.CustomerInstrumentsPath}/{Guid.NewGuid():D}/allocations"))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        // The overdue list: a half-named endorsee is a 400, an inexact date a 400; both endorsed cheques are overdue.
        var overduePath = $"{FinanceEndpoints.CustomerInstrumentsPath}/overdue-endorsements";
        using (var half = await clerk.GetAsync($"{overduePath}?asOf=2026-10-20&endorseePartyId={Supplier:D}"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, half.StatusCode);
        }

        using (var inexact = await clerk.GetAsync($"{overduePath}?asOf=2026-10-2"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, inexact.StatusCode);
        }

        using (var overdue = await clerk.GetAsync($"{overduePath}?asOf=2026-10-20"))
        {
            Assert.Equal(HttpStatusCode.OK, overdue.StatusCode);
            Assert.Equal(2, (await Json(overdue)).GetProperty("items").GetArrayLength());
        }

        // The bulk settlement: per-item outcomes in one 200 (one settled, one stale), no replay header on a fresh request.
        var bulk = new CustomerInstrumentBulkSettleRequest(new DateOnly(2026, 10, 20),
            [new(settled, "2", new CustomerInstrumentSettlementEvidence(CustomerInstrumentSettlementEvidenceKind.BankStatementLine,
                "SENTETIK-HTTP-EKSTRE-1", new DateOnly(2026, 10, 20))), new(allocated, "1")], null);
        using (var answer = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/endorsement-settlements",
                   "SENTETIK-bulk", Guid.NewGuid().ToString("N"), bulk)))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.False(answer.Headers.Contains("Idempotency-Replayed"));
            var items = (await Json(answer)).GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(["Succeeded", "VersionConflict"], items.Select(row => row.GetProperty("outcome").GetString()));
        }

        // #1292 review B v2 P2-1: the same key with another list is the declared 409 JSON result, with no item attempted
        // (the allocated cheque stays endorsed and no item command is recorded for it under this key).
        using (var conflict = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/endorsement-settlements",
                   "SENTETIK-bulk", Guid.NewGuid().ToString("N"), bulk with { Items = [new(allocated, "2")] })))
        {
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal("application/json", conflict.Content.Headers.ContentType?.MediaType);
            Assert.False(conflict.Headers.Contains("Idempotency-Replayed"));
            var body = await Json(conflict);
            Assert.Equal("IdempotencyConflict", body.GetProperty("outcome").GetString());
            Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        }

        using (var empty = await clerk.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/endorsement-settlements",
                   "SENTETIK-bulk-empty", Guid.NewGuid().ToString("N"), bulk with { Items = [] })))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE [Status] = 8"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM finance.CustomerInstruments WHERE [Status] = 7 AND Id = '{allocated:D}'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.customer-instrument.allocation.created.v1' "
            + "AND PermissionCode = N'finance.allocation.write'"));
    }

    private static async Task<Guid> ReceiveOverHttpAsync(HttpClient client, string serial)
    {
        using var received = await client.SendAsync(Post(FinanceEndpoints.CustomerInstrumentsPath, $"receive-{serial}",
            Guid.NewGuid().ToString("N"), Receive(serial)));
        Assert.Equal(HttpStatusCode.OK, received.StatusCode);
        return (await Json(received)).GetProperty("resource").GetProperty("id").GetGuid();
    }

    private static async Task<Guid> EndorseOverHttpAsync(HttpClient client, string serial)
    {
        var id = await ReceiveOverHttpAsync(client, serial);
        using var endorsed = await client.SendAsync(Post($"{FinanceEndpoints.CustomerInstrumentsPath}/{id:D}/endorse",
            $"endorse-{serial}", Guid.NewGuid().ToString("N"), new CustomerInstrumentEndorseRequest(id, "1", Supplier,
                SupplierAccount, new DateOnly(2026, 9, 26), null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment)));
        Assert.Equal(HttpStatusCode.OK, endorsed.StatusCode);
        return id;
    }

    private static HttpRequestMessage Raw(string path, string key, string body, string mediaType)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        return request;
    }

    /// <summary>SENTETIK: the endorsee account carries the Supplier role, the customer's own account does not.</summary>
    private sealed class SyntheticSuppliers : IFinancePartyAccountPortV2
    {
        public Task<ReadResult<PartyAccountEligibilityV2>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken)
        {
            var roles = companyAccountId == SupplierAccount ? FinancePartyAccountRoles.Supplier : FinancePartyAccountRoles.Customer;
            return Task.FromResult(context.CompanyId != CompanyA
                ? new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.NotFound, null)
                : new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Found, new PartyAccountEligibilityV2(
                    partyId, companyAccountId, context.CompanyId, IsActive: true, IsPartyActive: true, roles,
                    new DraftPartyLabel(partyId, companyAccountId, "SNT-320", "SENTETIK Tedarikçi A.Ş.", null, "1", "1"),
                    FinanceSupplierIbanRules.Classify(roles, FinanceSupplierIbanSourceAnswer.Unavailable))));
        }
    }
}

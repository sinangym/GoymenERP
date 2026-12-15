using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KLN-D130 (#1189 7698644929): the order rejection and resubmission routes' wire contract over the stub service.</summary>
public sealed partial class PurchasingHttpAcceptanceTests
{
    [Fact]
    public async Task An_order_rejection_answers_200_with_the_last_rejection_and_a_replay_carries_the_first_attempts_headers()
    {
        var id = Guid.NewGuid();
        var rejectedAt = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
        var marked = OrderDetail(id, "Draft", "3") with { Rejection = new("SENTETIK-approver", rejectedAt, "SENTETIK fiyat yüksek") };
        RejectPurchaseOrderRequest? forwarded = null;
        var service = new StubService
        {
            RejectOrder = (_, request) => { forwarded = request; return Task.FromResult(new PurchaseOrderResponse(marked, false, "SENTETIK-reject")); },
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/rejection", "SENTETIK-order-reject",
                   """{"expectedVersion":"2","reason":"SENTETIK fiyat yüksek"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal("Draft", detail.GetProperty("order").GetProperty("status").GetString());
            var rejection = detail.GetProperty("rejection");
            Assert.Equal("SENTETIK-approver", rejection.GetProperty("rejectedBy").GetString());
            Assert.Equal(rejectedAt, rejection.GetProperty("rejectedAtUtc").GetDateTimeOffset());
            Assert.Equal("SENTETIK fiyat yüksek", rejection.GetProperty("reason").GetString());
        }

        Assert.Equal(new RejectPurchaseOrderRequest("2", "SENTETIK fiyat yüksek"), forwarded);
        service.RejectOrder = (_, _) => Task.FromResult(new PurchaseOrderResponse(marked, true, "SENTETIK-reject"));
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/rejection", "SENTETIK-order-reject",
                   """{"expectedVersion":"2","reason":"SENTETIK fiyat yüksek"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-reject", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        // A stale version is a recorded terminal refusal; the same key replays it with the first attempt's headers.
        service.RejectOrder = (_, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.VersionConflict,
            [new("expectedVersion", "version_conflict")], isReplay: true, originalCorrelationId: "SENTETIK-stale");
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/rejection", "SENTETIK-order-reject-stale",
                   """{"expectedVersion":"1","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-stale", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
            Assert.Equal(PurchasingProblemCodesV1.VersionConflict, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        foreach (var (code, field) in new[]
                 {
                     (PurchasingProblemCodesV1.OrderSameActor, "actor"),
                     (PurchasingProblemCodesV1.OrderRejected, "status"),
                 })
        {
            service.RejectOrder = (_, _) => throw new PurchasingServiceException(409, code, [new(field, code)]);
            using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/rejection", $"SENTETIK-{Guid.NewGuid():N}",
                """{"expectedVersion":"3","reason":"SENTETIK"}"""));
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, problem.GetProperty("code").GetString());
            Assert.Equal(field, problem.GetProperty("errors")[0].GetProperty("field").GetString());
        }

        service.RejectOrder = (_, _) => throw new PurchasingServiceException(422, PurchasingProblemCodesV1.OrderRejectionReasonRequired,
            [new("reason", PurchasingProblemCodesV1.OrderRejectionReasonRequired)]);
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/rejection", "SENTETIK-order-reject-blank",
                   """{"expectedVersion":"3","reason":" "}""")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal("reason", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0].GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task An_order_resubmission_answers_200_without_a_rejection_and_replays_its_terminal_refusals()
    {
        var id = Guid.NewGuid();
        var cleared = OrderDetail(id, "Draft", "4");
        ResubmitPurchaseOrderRequest? forwarded = null;
        var service = new StubService
        {
            ResubmitOrder = (_, request) => { forwarded = request; return Task.FromResult(new PurchaseOrderResponse(cleared, false, "SENTETIK-resubmit")); },
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/resubmission", "SENTETIK-order-resubmit",
                   """{"expectedVersion":"3"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal("4", detail.GetProperty("order").GetProperty("version").GetString());
            Assert.False(detail.TryGetProperty("rejection", out _));
        }

        Assert.Equal(new ResubmitPurchaseOrderRequest("3"), forwarded);
        service.ResubmitOrder = (_, _) => Task.FromResult(new PurchaseOrderResponse(cleared, true, "SENTETIK-resubmit"));
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/resubmission", "SENTETIK-order-resubmit",
                   """{"expectedVersion":"3"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-resubmit", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        foreach (var (code, field, replay) in new[]
                 {
                     (PurchasingProblemCodesV1.VersionConflict, "expectedVersion", true),
                     (PurchasingProblemCodesV1.OrderNotRejected, "status", false),
                     (PurchasingProblemCodesV1.OrderNotPreparer, "actor", false),
                 })
        {
            service.ResubmitOrder = (_, _) => throw new PurchasingServiceException(409, code, [new(field, code)],
                isReplay: replay, originalCorrelationId: replay ? "SENTETIK-first" : null);
            using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/resubmission", $"SENTETIK-{Guid.NewGuid():N}",
                """{"expectedVersion":"2"}"""));
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(replay, response.Headers.Contains("Idempotency-Replayed"));
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, problem.GetProperty("code").GetString());
            Assert.Equal(field, problem.GetProperty("errors")[0].GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task Order_rejection_and_resubmission_refuse_loose_bodies_and_missing_keys_before_the_service()
    {
        var service = new StubService();
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var id = Guid.NewGuid();

        foreach (var (path, body) in new[]
                 {
                     ("rejection", """{"expectedVersion":"2"}"""),
                     ("rejection", """{"expectedVersion":"2","reason":null}"""),
                     ("rejection", """{"expectedVersion":2,"reason":"x"}"""),
                     ("rejection", """{"expectedVersion":"2","reason":"x","extra":1}"""),
                     ("resubmission", """{"expectedVersion":"2","reason":"x"}"""),
                     ("resubmission", """{"expectedVersion":2}"""),
                     ("resubmission", """{}"""),
                 })
        {
            using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/{path}", $"SENTETIK-bad-{Guid.NewGuid():N}", body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        foreach (var path in new[] { "rejection", "resubmission" })
        {
            using var missingKey = new HttpRequestMessage(HttpMethod.Post, $"{PurchasingApiV1.OrdersPath}/{id:D}/{path}")
            { Content = new StringContent("""{"expectedVersion":"2"}""", Encoding.UTF8, "application/json") };
            using var response = await client.SendAsync(missingKey);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(PurchasingProblemCodesV1.CommandMetadataInvalid, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        Assert.Equal(0, service.Calls);
    }

    [Theory]
    [InlineData("rejection", 403)]
    [InlineData("rejection", 404)]
    [InlineData("resubmission", 403)]
    [InlineData("resubmission", 404)]
    public async Task Order_rejection_and_resubmission_answer_code_less_owner_failures(string path, int status)
    {
        var refusal = new PurchasingServiceException(status, status == 403 ? "forbidden" : "not_found");
        var service = new StubService { RejectOrder = (_, _) => throw refusal, ResubmitOrder = (_, _) => throw refusal };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var body = path == "rejection" ? """{"expectedVersion":"2","reason":"SENTETIK"}""" : """{"expectedVersion":"2"}""";

        using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{Guid.NewGuid():D}/{path}", $"SENTETIK-{Guid.NewGuid():N}", body));

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(1, service.Calls);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-031: the line approval routes' wire contract over the stub service.</summary>
public sealed partial class PurchasingHttpAcceptanceTests
{
    [Fact]
    public async Task A_line_decision_reaches_the_service_with_its_line_and_a_malformed_kind_step_or_extra_field_does_not()
    {
        var (id, line) = (Guid.NewGuid(), Guid.NewGuid());
        (Guid, Guid, DecidePurchaseOrderLineRequest)? forwarded = null;
        var service = new StubService
        {
            DecideLine = (order, item, request) =>
            {
                forwarded = (order, item, request);
                return Task.FromResult(new PurchaseOrderResponse(OrderDetail(id, "Draft", "4"), false, "SENTETIK-line"));
            },
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{id:D}/lines/{line:D}/decision";

        using (var response = await client.SendAsync(Post(path, "SENTETIK-line-1",
                   """{"expectedVersion":"3","kind":"Department","step":"Owner","approved":false,"reason":"SENTETIK gerek yok"}""")))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((id, line, new DecidePurchaseOrderLineRequest("3", "Department", "Owner", false, "SENTETIK gerek yok")), forwarded);

        var calls = service.Calls;
        foreach (var body in new[]
                 {
                     """{"expectedVersion":"3","kind":"department","step":"Owner","approved":true,"reason":null}""",
                     """{"expectedVersion":"3","kind":"Department","step":"Manager","approved":true,"reason":null}""",
                     """{"expectedVersion":"3","kind":"Department","step":"Owner","approved":true,"reason":null,"limit":"1"}""",
                     """{"expectedVersion":"0","kind":"Department","step":"Owner","approved":true,"reason":null}""",
                 })
        {
            using var response = await client.SendAsync(Post(path, $"SENTETIK-{Guid.NewGuid():N}", body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);
        service.DecideLine = (_, _, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderLineApproverUndefined, [new("departmentId", "not_defined")]);
        using (var response = await client.SendAsync(Post(path, "SENTETIK-line-2",
                   """{"expectedVersion":"3","kind":"Department","step":"Owner","approved":true,"reason":null}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(PurchasingProblemCodesV1.OrderLineApproverUndefined, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
    }

    [Theory]
    [InlineData(403, "forbidden")] // Another department's responsible person.
    [InlineData(409, PurchasingProblemCodesV1.OrderSameActor)]
    [InlineData(409, PurchasingProblemCodesV1.OrderLineServiceStarted)]
    [InlineData(409, PurchasingProblemCodesV1.OrderLineNoOtherApprover)]
    public async Task A_refused_line_decision_keeps_its_status_and_code_on_the_wire(int status, string code)
    {
        var service = new StubService { DecideLine = (_, _, _) => throw new PurchasingServiceException(status, code) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{Guid.NewGuid():D}/lines/{Guid.NewGuid():D}/decision", "SENTETIK-refused",
            """{"expectedVersion":"3","kind":"Department","step":"Owner","approved":false,"reason":"SENTETIK"}"""));
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_line_kind_choice_and_the_line_approval_read_answer_on_their_routes()
    {
        var (id, line, department) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        ClassifyPurchaseOrderLineRequest? forwarded = null;
        var service = new StubService
        {
            ClassifyLine = (_, _, request) =>
            {
                forwarded = request;
                return Task.FromResult(new PurchaseOrderResponse(OrderDetail(id, "Draft", "4"), false, "SENTETIK-kind"));
            },
            LineApprovals = order => Task.FromResult(new PurchaseOrderLineApprovalsView(Guid.NewGuid(), order, "4", true,
                [new(line, "Department", department, "Waiting", "Owner", null, [])])),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/lines/{line:D}/approval-kind", "SENTETIK-kind",
                   $$"""{"expectedVersion":"3","kind":"Department","departmentId":"{{department:D}}"}""")))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new ClassifyPurchaseOrderLineRequest("3", "Department", department), forwarded);

        using var read = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/line-approvals");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True(read.Headers.CacheControl!.NoStore);
        var item = (await read.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("lines")[0];
        Assert.Equal(("Waiting", "Owner"), (item.GetProperty("status").GetString(), item.GetProperty("nextStep").GetString()));
        using var query = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/line-approvals?all=true");
        Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>The purchasing routes' wire contract over a stub service (the Sales / Logistics HTTP acceptance pattern): metadata, statuses, headers, code boundary.</summary>
public sealed partial class PurchasingHttpAcceptanceTests(GoymenErpApiFactory factory) : PurchasingHttpAcceptanceTestBase, IClassFixture<GoymenErpApiFactory>
{
    [Theory]
    [InlineData("permission_unregistered")]
    [InlineData("counterparty_provider_unavailable")]
    [InlineData("product_eligibility_unavailable")]
    [InlineData("reference_provider_invalid")]
    [InlineData("service_unavailable")]
    public async Task A_503_of_the_service_reaches_the_wire_only_as_the_platforms_public_code(string sourceCode)
    {
        var service = new StubService { CreateOrder = () => throw new PurchasingServiceException(503, sourceCode) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using var response = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-503", OrderBody()));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("service_unavailable", JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        if (sourceCode != "service_unavailable")
        {
            Assert.DoesNotContain(sourceCode, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_created_order_answers_201_with_its_location_and_a_replay_carries_the_first_attempts_headers()
    {
        var id = Guid.NewGuid();
        var service = new StubService { CreateOrder = () => Task.FromResult(new PurchaseOrderResponse(OrderDetail(id), false, "SENTETIK-corr-1")) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-created", OrderBody())))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(new Uri(client.BaseAddress!, $"{PurchasingApiV1.OrdersPath.TrimStart('/')}/{id:D}"), response.Headers.Location);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            Assert.Equal(id, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("order").GetProperty("id").GetGuid());
        }

        service.CreateOrder = () => Task.FromResult(new PurchaseOrderResponse(OrderDetail(id), true, "SENTETIK-first"));
        using (var response = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-created", OrderBody())))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        }

        // A recorded terminal refusal of the approval (the Σ-shares rule, §7) replays with the same headers and its field errors.
        service.Approve = () => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestLineOverSourced,
            [new("lines[0].sourceRequestLineId", "purchasing_request_line_over_sourced")], isReplay: true, originalCorrelationId: "SENTETIK-first");
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/approval", "SENTETIK-approve", "{\"expectedVersion\":\"2\"}")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.RequestLineOverSourced, problem.GetProperty("code").GetString());
            Assert.Equal("lines[0].sourceRequestLineId", problem.GetProperty("errors")[0].GetProperty("field").GetString());
        }

        // The approval after the transition answers 200 with the order.
        service.Approve = () => Task.FromResult(new PurchaseOrderResponse(OrderDetail(id, "Approved", "3"), false, "SENTETIK-corr-2"));
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/approval", "SENTETIK-approve-2", "{\"expectedVersion\":\"2\"}")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Approved", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("order").GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task Read_routes_require_supplier_display_while_command_wire_shape_stays_unchanged()
    {
        var detail = OrderDetail(PurchaseOrderId);
        var service = new StubService
        {
            CreateOrder = () => Task.FromResult(new PurchaseOrderResponse(detail, false, "SENTETIK-create")),
            Approve = () => Task.FromResult(new PurchaseOrderResponse(detail, false, "SENTETIK-approve")),
        };
        var owner = new StubOrderRecordSource { Detail = detail };
        var displays = new StubSupplierDisplaySource();
        using var host = CreateHost(service, owner, displays);
        using var client = CreateClient(host);

        using (var listResponse = await client.GetAsync(PurchasingApiV1.OrdersPath))
        {
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var list = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
            var supplier = list.GetProperty("items")[0].GetProperty("supplierDisplay");
            Assert.Equal("TED-HTTP", supplier.GetProperty("code").GetString());
            Assert.Equal(detail.Order.SupplierPartyId, supplier.GetProperty("partyId").GetGuid());
        }

        using (var detailResponse = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{PurchaseOrderId:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
            var body = await detailResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Tedarikçi HTTP A.Ş.", body.GetProperty("order").GetProperty("supplierDisplay").GetProperty("legalName").GetString());
        }

        using (var createResponse = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-read-shape-create", OrderBody())))
        {
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            var order = (await createResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("order");
            Assert.False(order.TryGetProperty("supplierDisplay", out _));
        }

        using (var approvalResponse = await client.SendAsync(Post(
                   $"{PurchasingApiV1.OrdersPath}/{PurchaseOrderId:D}/approval",
                   "SENTETIK-read-shape-approve",
                   "{\"expectedVersion\":\"2\"}")))
        {
            Assert.Equal(HttpStatusCode.OK, approvalResponse.StatusCode);
            var order = (await approvalResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("order");
            Assert.False(order.TryGetProperty("supplierDisplay", out _));
        }

        Assert.Equal(2, displays.Requests.Count);
    }

    [Fact]
    public async Task Order_list_accepts_one_exact_supplier_filter_while_request_list_rejects_it()
    {
        var supplierPartyId = Guid.Parse("60000000-0000-0000-0000-000000000006");
        var owner = new StubOrderRecordSource();
        using var host = CreateHost(new StubService(), owner, new StubSupplierDisplaySource());
        using var client = CreateClient(host);

        using (var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}?supplierPartyId={supplierPartyId:D}&status=Draft"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal((supplierPartyId, "Draft"), (owner.LastQuery?.SupplierPartyId, owner.LastQuery?.Status));
        }

        using (var response = await client.GetAsync($"{PurchasingApiV1.RequestsPath}?supplierPartyId={supplierPartyId:D}"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}?supplierPartyId={Guid.Empty:D}"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Historical_inactive_supplier_remains_visible_while_missing_relation_closes_list_and_detail()
    {
        var detail = OrderDetail(PurchaseOrderId);
        var service = new StubService();
        var owner = new StubOrderRecordSource { Detail = detail };
        var historical = new StubSupplierDisplaySource
        {
            Answer = request => new PurchasingSupplierDisplayBatchAnswerV1(
                PurchasingSupplierDisplayBatchOutcomeV1.Success,
                [.. request.PartyIds.Select(id => new PurchasingSupplierDisplayV1(
                    id,
                    "PASIF-HTTP",
                    "Pasif Tarihsel Tedarikçi",
                    null))]),
        };
        using (var historicalHost = CreateHost(service, owner, historical))
        using (var historicalClient = CreateClient(historicalHost))
        {
            using var listResponse = await historicalClient.GetAsync(PurchasingApiV1.OrdersPath);
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var list = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("PASIF-HTTP", list.GetProperty("items")[0].GetProperty("supplierDisplay").GetProperty("code").GetString());

            using var detailResponse = await historicalClient.GetAsync($"{PurchasingApiV1.OrdersPath}/{PurchaseOrderId:D}");
            Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
            var body = await detailResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Pasif Tarihsel Tedarikçi", body.GetProperty("order").GetProperty("supplierDisplay").GetProperty("legalName").GetString());
        }

        var missing = new StubSupplierDisplaySource
        {
            Answer = _ => new PurchasingSupplierDisplayBatchAnswerV1(
                PurchasingSupplierDisplayBatchOutcomeV1.Success,
                []),
        };
        using var missingHost = CreateHost(service, owner, missing);
        using var missingClient = CreateClient(missingHost);
        using var missingList = await missingClient.GetAsync(PurchasingApiV1.OrdersPath);
        using var missingDetail = await missingClient.GetAsync($"{PurchasingApiV1.OrdersPath}/{PurchaseOrderId:D}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, missingList.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, missingDetail.StatusCode);
        Assert.DoesNotContain(detail.Order.SupplierPartyId.ToString(), await missingList.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(detail.Order.SupplierPartyId.ToString(), await missingDetail.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_created_request_answers_201_under_the_requests_path_and_its_submission_200()
    {
        var id = Guid.NewGuid();
        var service = new StubService
        {
            CreateRequest = () => Task.FromResult(new PurchaseRequestResponse(RequestDetail(id, "Draft", "2"), false, "SENTETIK-corr-1")),
            Submit = () => Task.FromResult(new PurchaseRequestResponse(RequestDetail(id, "Submitted", "3"), false, "SENTETIK-corr-2")),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, "SENTETIK-req", RequestBody())))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(new Uri(client.BaseAddress!, $"{PurchasingApiV1.RequestsPath.TrimStart('/')}/{id:D}"), response.Headers.Location);
        }

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/submission", "SENTETIK-submit", "{\"expectedVersion\":\"2\"}")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Submitted", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("request").GetProperty("status").GetString());
        }

        Assert.Equal(2, service.Calls);
    }

    [Fact]
    public async Task A_request_line_source_reaches_the_service_and_the_wire_and_a_loose_source_is_refused_before_it()
    {
        // A1-2 (plan API-02): the optional line source is read strictly; the response carries it on the line and the
        // summary's kinds. No new permission or route: the create route is unchanged.
        var id = Guid.NewGuid();
        var productionPlan = Guid.NewGuid();
        var productionPlanLine = Guid.NewGuid();
        var detail = RequestDetail(id, "Draft", "2") with
        {
            Request = RequestDetail(id, "Draft", "2").Request with { SourceKinds = ["Production"] },
            Lines = [new PurchaseRequestLineView(Guid.NewGuid(), 1, Guid.NewGuid(), "7", Guid.NewGuid(), "6")
            {
                Source = new PurchaseRequestLineSourceView("Production", productionPlan, productionPlanLine),
            }],
        };
        var service = new StubService { CreateRequest = () => Task.FromResult(new PurchaseRequestResponse(detail, false, "SENTETIK-corr-1")) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        var source = $$""","source":{"kind":"Production","documentId":"{{productionPlan:D}}","documentLineId":"{{productionPlanLine:D}}"}""";
        using (var response = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, "SENTETIK-source", RequestBody(source))))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var line = body.GetProperty("detail").GetProperty("lines")[0].GetProperty("source");
            Assert.Equal(("Production", productionPlan.ToString("D"), productionPlanLine.ToString("D")),
                (line.GetProperty("kind").GetString(), line.GetProperty("documentId").GetString(), line.GetProperty("documentLineId").GetString()));
            Assert.Equal("[\"Production\"]", body.GetProperty("detail").GetProperty("request").GetProperty("sourceKinds").GetRawText());
        }

        Assert.Equal(new PurchaseRequestLineSourceRequest("Production", productionPlan, productionPlanLine), service.LastCreateRequest!.Lines[0].Source);

        foreach (var loose in new[]
        {
            $$""","source":{"kind":"Manual","documentId":"{{productionPlan:D}}","documentLineId":"{{productionPlanLine:D}}"}""",
            $$""","source":{"kind":"Sales","documentId":"{{Guid.Empty:D}}","documentLineId":"{{productionPlanLine:D}}"}""",
            $$""","source":{"kind":"Sales","documentId":"{{productionPlan:D}}"}""",
            $$""","source":{"kind":"Sales","documentId":"{{productionPlan:D}}","documentLineId":"{{productionPlanLine:D}}","extra":1}""",
        })
        {
            using var response = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, $"SENTETIK-loose-{Guid.NewGuid():N}", RequestBody(loose)));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("validation_failed", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        Assert.Equal(1, service.Calls);

        // A manual line (no source on the request) is emitted with an explicit "source": null and the summary names only Manual.
        var manualDetail = RequestDetail(id, "Draft", "2") with
        {
            Request = RequestDetail(id, "Draft", "2").Request with { SourceKinds = ["Manual"] },
        };
        service.CreateRequest = () => Task.FromResult(new PurchaseRequestResponse(manualDetail, false, "SENTETIK-corr-2"));
        using (var response = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, "SENTETIK-manual", RequestBody())))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var manualLine = body.GetProperty("detail").GetProperty("lines")[0];
            Assert.True(manualLine.TryGetProperty("source", out var manualSource));
            Assert.Equal(JsonValueKind.Null, manualSource.ValueKind);
            Assert.Equal("[\"Manual\"]", body.GetProperty("detail").GetProperty("request").GetProperty("sourceKinds").GetRawText());
        }

        Assert.Null(service.LastCreateRequest!.Lines[0].Source);
        Assert.Equal(2, service.Calls);
    }

    [Fact]
    public async Task A_sales_sourced_line_is_read_strictly_and_the_services_refusal_is_a_422_naming_the_line_source()
    {
        // A1-2b (SAT-D219, SAT-D220; fail-closed): "Sales" is still a well-formed kind on the wire (strict JSON is unchanged), but
        // the service refuses it until MOD-03; the refusal reaches the client as 422 validation_failed with lines[i].source.
        var service = new StubService
        {
            CreateRequest = () => throw new PurchasingServiceException(422, "validation_failed",
                [new("lines[0].source", "purchasing_request_source_sales_unavailable")]),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        var source = $$""","source":{"kind":"Sales","documentId":"{{Guid.NewGuid():D}}","documentLineId":"{{Guid.NewGuid():D}}"}""";
        using (var response = await client.SendAsync(Post(PurchasingApiV1.RequestsPath, "SENTETIK-sales-source", RequestBody(source))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
            var error = Assert.Single(problem.GetProperty("errors").EnumerateArray());
            Assert.Equal(("lines[0].source", "purchasing_request_source_sales_unavailable"),
                (error.GetProperty("field").GetString(), error.GetProperty("code").GetString()));
        }

        Assert.Equal("Sales", service.LastCreateRequest!.Lines[0].Source!.Kind);
        Assert.Equal(1, service.Calls);
    }

    [Fact]
    public async Task A_request_is_approved_and_rejected_over_its_own_routes_with_strict_bodies_and_replayed_terminal_refusals()
    {
        // A1-1 (plan API-01): POST …/approval and …/rejection answer 200 with the request and its decision; a terminal
        // refusal (409, §7) replays with the first attempt's headers; a malformed body never reaches the service.
        var id = Guid.NewGuid();
        var decidedAt = new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);
        var service = new StubService
        {
            ApproveRequest = (requestId, body) => Task.FromResult(new PurchaseRequestResponse(
                RequestDetail(requestId, "Approved", "4") with { Approval = new PurchaseRequestDecisionView("SENTETIK-manager", decidedAt, null) },
                false, "SENTETIK-corr-approve")),
            RejectRequest = (requestId, body) => Task.FromResult(new PurchaseRequestResponse(
                RequestDetail(requestId, "Rejected", "5") with { Rejection = new PurchaseRequestDecisionView("SENTETIK-manager", decidedAt, body.Reason) },
                false, "SENTETIK-corr-reject")),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/approval", "SENTETIK-request-approve", """{"expectedVersion":"3"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal(("Approved", "4"), (detail.GetProperty("request").GetProperty("status").GetString(), detail.GetProperty("request").GetProperty("version").GetString()));
            Assert.Equal("SENTETIK-manager", detail.GetProperty("approval").GetProperty("decidedBy").GetString());
            Assert.Equal(JsonValueKind.Null, detail.GetProperty("rejection").ValueKind);
        }

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/rejection", "SENTETIK-request-reject",
                   """{"expectedVersion":"4","reason":"SENTETIK ihtiyaç kalktı"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal("Rejected", detail.GetProperty("request").GetProperty("status").GetString());
            Assert.Equal("SENTETIK ihtiyaç kalktı", detail.GetProperty("rejection").GetProperty("reason").GetString());
        }

        var calls = service.Calls;
        foreach (var (path, body) in new[]
                 {
                     ("approval", """{"expectedVersion":"3","reason":"x"}"""),
                     ("approval", """{"expectedVersion":3}"""),
                     ("rejection", """{"expectedVersion":"4"}"""),
                     ("rejection", """{"expectedVersion":"4","reason":null}"""),
                     ("rejection", """{"expectedVersion":"0","reason":"x"}"""),
                 })
        {
            using var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/{path}", $"SENTETIK-bad-{Guid.NewGuid():N}", body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var missingKey = new HttpRequestMessage(HttpMethod.Post, $"{PurchasingApiV1.RequestsPath}/{id:D}/approval")
               { Content = new StringContent("""{"expectedVersion":"3"}""", Encoding.UTF8, "application/json") })
        using (var response = await client.SendAsync(missingKey))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(PurchasingProblemCodesV1.CommandMetadataInvalid, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        Assert.Equal(calls, service.Calls);

        service.RejectRequest = (_, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestHasApprovedOrder,
            [new("status", "purchasing_request_has_approved_order")], isReplay: true, originalCorrelationId: "SENTETIK-first-reject");
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/rejection", "SENTETIK-request-reject-blocked",
                   """{"expectedVersion":"4","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first-reject", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.RequestHasApprovedOrder, problem.GetProperty("code").GetString());
        }

        service.ApproveRequest = (_, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestSameActor,
            [new("actor", "purchasing_request_same_actor")]);
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/approval", "SENTETIK-request-self", """{"expectedVersion":"3"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(PurchasingProblemCodesV1.RequestSameActor, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        service.RejectRequest = (_, _) => throw new PurchasingServiceException(422, PurchasingProblemCodesV1.RequestRejectionReasonRequired,
            [new("reason", "purchasing_request_rejection_reason_required")]);
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/rejection", "SENTETIK-request-blank", """{"expectedVersion":"4","reason":" "}""")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal("reason", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors")[0].GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task Order_detail_exposes_only_the_ordered_immutable_acceptance_history()
    {
        var first = Guid.Parse("61000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("61000000-0000-0000-0000-000000000002");
        var firstAt = new DateTimeOffset(2026, 10, 5, 9, 0, 0, TimeSpan.Zero);
        var baseDetail = OrderDetail(PurchaseOrderId, "Approved", "5");
        var line = Assert.Single(baseDetail.Lines).LineId;
        var detail = baseDetail with
        {
            Acceptances =
            [
                new PurchaseOrderAcceptanceHistoryView(first, line, "40", firstAt),
                new PurchaseOrderAcceptanceHistoryView(second, line, "25", firstAt.AddMinutes(1)),
            ],
        };
        var service = new StubService();
        var owner = new StubOrderRecordSource { Detail = detail };
        using var host = CreateHost(service, owner, new StubSupplierDisplaySource());
        using var client = CreateClient(host);

        using var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{PurchaseOrderId:D}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivateNoStore(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        // A1-3 (No.161 §2): the cancellation is always on the wire, null unless the order is Cancelled; each line carries its
        // cancelled remainder ("0" until then).
        // A2a-1 (PRS-02): the price disclosure, the currency and "fiyat bekliyor" are always on the wire; a Withheld detail carries
        // no price on any line (null, never a zero), and the owner's disclosure is passed through as answered.
        Assert.Equal(new[] { "order", "lines", "acceptances", "cancellation", "priceDisclosure", "currency", "pricePending" },
            body.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("Withheld", body.RootElement.GetProperty("priceDisclosure").GetString());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("pricePending").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("lines")[0].GetProperty("price").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("cancellation").ValueKind);
        Assert.Equal("0", body.RootElement.GetProperty("lines")[0].GetProperty("cancelled").GetString());
        var acceptances = body.RootElement.GetProperty("acceptances");
        Assert.Equal(2, acceptances.GetArrayLength());
        Assert.Equal(new[] { "acceptanceId", "lineId", "quantity", "recordedAtUtc" },
            acceptances[0].EnumerateObject().Select(property => property.Name));
        Assert.Equal((first, line, "40", firstAt),
            (acceptances[0].GetProperty("acceptanceId").GetGuid(), acceptances[0].GetProperty("lineId").GetGuid(),
                acceptances[0].GetProperty("quantity").GetString(), acceptances[0].GetProperty("recordedAtUtc").GetDateTimeOffset()));
        Assert.Equal(second, acceptances[1].GetProperty("acceptanceId").GetGuid());
        // A3 API-30 (ALS-D33): the line's quantity-only delivery schedule is the one schedule on the wire (empty when none is
        // recorded); no payment or other schedule is.
        Assert.Equal(JsonValueKind.Array, body.RootElement.GetProperty("lines")[0].GetProperty("deliverySchedule").ValueKind);
        Assert.Equal(0, body.RootElement.GetProperty("lines")[0].GetProperty("deliverySchedule").GetArrayLength());
        string payload = body.RootElement.GetRawText().Replace("\"deliverySchedule\"", string.Empty, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "unitPrice", "lineAmount", "discount", "tax", "payment", "schedule", "invoice", "openItem" })
        {
            Assert.DoesNotContain(forbidden, payload, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(404, "not_found")]
    [InlineData(403, "forbidden")]
    [InlineData(503, "service_unavailable")]
    public async Task Order_detail_failures_release_no_acceptance_history(int status, string code)
    {
        var protectedAcceptance = Guid.Parse("63000000-0000-0000-0000-000000000001");
        var service = new StubService();
        var owner = new StubOrderRecordSource
        {
            GetOrder = _ => throw new PurchasingServiceException(status, code),
        };
        using var host = CreateHost(service, owner, new StubSupplierDisplaySource());
        using var client = CreateClient(host);

        using var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{PurchaseOrderId:D}");

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        AssertPrivateNoStore(response);
        string payload = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(PurchaseOrderId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(protectedAcceptance.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("acceptances", payload, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_missing_key_a_wrong_media_type_and_a_loose_body_are_refused_before_the_service()
    {
        var service = new StubService();
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var none = new HttpRequestMessage(HttpMethod.Post, PurchasingApiV1.OrdersPath) { Content = new StringContent(OrderBody(), Encoding.UTF8, "application/json") })
        using (var response = await client.SendAsync(none))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(PurchasingProblemCodesV1.CommandMetadataInvalid, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        using (var text = Post(PurchasingApiV1.OrdersPath, "SENTETIK-text", OrderBody(), "text/plain"))
        using (var response = await client.SendAsync(text))
        {
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        }

        using (var loose = Post($"{PurchasingApiV1.OrdersPath}/{Guid.NewGuid():D}/approval", "SENTETIK-loose", "{\"expectedVersion\":\"1\",\"reason\":\"x\"}"))
        using (var response = await client.SendAsync(loose))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("validation_failed", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        // A bound line without a source request is a shape error, refused before the service.
        using (var unbound = Post(PurchasingApiV1.OrdersPath, "SENTETIK-unbound", OrderBody(sourceRequest: false, boundLine: true)))
        using (var response = await client.SendAsync(unbound))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task Goods_receipt_quantity_comparison_returns_exact_contract_and_private_cache_headers()
    {
        var service = new StubService
        {
            Comparison = (purchaseOrderId, acceptanceId) => Task.FromResult(new PurchaseGoodsReceiptQuantityComparisonV1(
                CompanyA, acceptanceId, purchaseOrderId, PurchaseOrderLineId, "7", ProductId, "3", UnitId,
                "100.25", "101.75", "SameKilogramUnit", "100.25", "1.5"))
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(ComparisonPath(PurchaseOrderId, AcceptanceId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivateNoStore(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            new[]
            {
                "companyId", "acceptanceId", "purchaseOrderId", "purchaseOrderLineId",
                "purchaseOrderVersion", "productId", "productVersion", "unitId",
                "acceptedQuantity", "measuredQuantityKg", "comparisonStatus",
                "acceptedQuantityKg", "measuredMinusAcceptedKg"
            },
            body.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(CompanyA, body.RootElement.GetProperty("companyId").GetGuid());
        Assert.Equal(AcceptanceId, body.RootElement.GetProperty("acceptanceId").GetGuid());
        Assert.Equal("1.5", body.RootElement.GetProperty("measuredMinusAcceptedKg").GetString());
        Assert.Equal(1, service.Calls);
    }

    [Fact]
    public async Task Goods_receipt_quantity_comparison_unknown_or_foreign_record_is_code_less_not_found()
    {
        var service = new StubService
        {
            Comparison = (_, _) => throw new PurchasingServiceException(404, "not_found")
        };
        using var host = CreateHost(service);
        using var unknownClient = CreateClient(host);
        using var foreignClient = CreateClient(host, TestUsers.CompanyB, TestCompanyIds.CompanyB);

        foreach (var client in new[] { unknownClient, foreignClient })
        {
            using var response = await client.GetAsync(ComparisonPath(PurchaseOrderId, AcceptanceId));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            AssertPrivateNoStore(response);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(body.RootElement.TryGetProperty("code", out _));
        }

        Assert.Equal(2, service.Calls);
    }

    [Fact]
    public async Task Goods_receipt_quantity_comparison_maps_invalid_source_to_public_service_unavailable()
    {
        var service = new StubService
        {
            Comparison = (_, _) => throw new PurchasingServiceException(503, PurchaseGoodsReceiptCodesV1.SourceInvalid)
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(ComparisonPath(PurchaseOrderId, AcceptanceId));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertPrivateNoStore(response);
        var payload = await response.Content.ReadAsStringAsync();
        using var body = JsonDocument.Parse(payload);
        Assert.Equal("service_unavailable", body.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain(PurchaseGoodsReceiptCodesV1.SourceInvalid, payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Goods_receipt_quantity_comparison_late_authority_failure_exposes_no_protected_data()
    {
        var service = new StubService
        {
            Comparison = (_, _) => throw new PurchasingServiceException(403, "forbidden")
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using var response = await client.GetAsync(ComparisonPath(PurchaseOrderId, AcceptanceId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertPrivateNoStore(response);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(PurchaseOrderId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AcceptanceId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ProductId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Goods_receipt_detail_reopens_the_exact_stored_receipt_with_private_cache_headers()
    {
        var receipt = ReceiptDetail();
        var service = new StubService
        {
            Receipt = (orderId, acceptanceId) =>
            {
                Assert.Equal(PurchaseOrderId, orderId);
                Assert.Equal(AcceptanceId, acceptanceId);
                return Task.FromResult(new PurchaseGoodsReceiptDetailV1(receipt));
            }
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        using var response = await client.GetAsync(ReceiptPath(PurchaseOrderId, AcceptanceId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivateNoStore(response);
        var actual = await response.Content.ReadFromJsonAsync<PurchaseGoodsReceiptDetailV1>();
        Assert.Equal(receipt, actual?.Receipt);
        Assert.Equal(1, service.Calls);
        Assert.False(response.Headers.Contains("Idempotency-Replayed"));
    }

    [Theory]
    [InlineData(403, "forbidden")]
    [InlineData(404, "not_found")]
    [InlineData(503, "purchasing_goods_receipt_source_invalid")]
    public async Task Goods_receipt_detail_refusal_exposes_no_protected_record(int status, string code)
    {
        var service = new StubService { Receipt = (_, _) => throw new PurchasingServiceException(status, code) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        using var response = await client.GetAsync(ReceiptPath(PurchaseOrderId, AcceptanceId));

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        AssertPrivateNoStore(response);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(PurchaseOrderId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AcceptanceId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SENTETIK-RECEIPT-DETAIL", payload, StringComparison.Ordinal);
        if (status == 503) Assert.DoesNotContain(code, payload, StringComparison.Ordinal);
        else if (status == 403)
            Assert.Equal("forbidden", JsonDocument.Parse(payload).RootElement.GetProperty("code").GetString());
        else Assert.False(JsonDocument.Parse(payload).RootElement.TryGetProperty("code", out _));
    }

    [Fact]
    public async Task Goods_receipt_detail_rejects_unknown_queries_before_owner_read_and_requires_authentication()
    {
        var service = new StubService { Receipt = (_, _) => Task.FromResult(new PurchaseGoodsReceiptDetailV1(ReceiptDetail())) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        using var invalid = await client.GetAsync(ReceiptPath(PurchaseOrderId, AcceptanceId) + "?unknown=1");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        AssertPrivateNoStore(invalid);
        using var anonymous = host.CreateClient();
        using var denied = await anonymous.GetAsync(ReceiptPath(PurchaseOrderId, AcceptanceId));
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(0, service.Calls);
    }

    private static PurchaseGoodsReceiptViewV1 ReceiptDetail() => new(
        CompanyA, AcceptanceId, PurchaseOrderId, PurchaseOrderLineId, "7", ProductId, "3", UnitId,
        "100.25", "400.75", Guid.NewGuid(), Guid.NewGuid(), "SENTETIK-RECEIPT-DETAIL", "1",
        Guid.NewGuid(), Guid.NewGuid(), "101.75", "Blocked", DateTimeOffset.Parse("2026-10-13T00:00:00Z"));
    [Fact]
    public async Task A_request_is_withdrawn_over_its_own_route_with_a_strict_body_and_replayed_terminal_refusals()
    {
        // A1-1b (plan API-01b; ALS-D46, ALS-D47): POST …/withdrawal answers 200 with the Withdrawn request, its withdrawal and
        // the recorded preparer and submitter; a terminal refusal (409, §7) replays with the first attempt's headers; a malformed body never
        // reaches the service; a blank reason is the domain's 422 on the reason field.
        var id = Guid.NewGuid();
        var withdrawnAt = new DateTimeOffset(2026, 11, 2, 11, 0, 0, TimeSpan.Zero);
        var service = new StubService
        {
            WithdrawRequest = (requestId, body) => Task.FromResult(new PurchaseRequestResponse(
                RequestDetail(requestId, "Withdrawn", "4") with
                {
                    Withdrawal = new PurchaseRequestDecisionView("SENTETIK-submitter", withdrawnAt, body.Reason),
                    PreparedBy = "SENTETIK-preparer",
                    SubmittedBy = "SENTETIK-submitter",
                },
                false, "SENTETIK-corr-withdraw")),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/withdrawal", "SENTETIK-request-withdraw",
                   """{"expectedVersion":"3","reason":"SENTETIK yanlış ürün"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal(("Withdrawn", "4"), (detail.GetProperty("request").GetProperty("status").GetString(), detail.GetProperty("request").GetProperty("version").GetString()));
            Assert.Equal("SENTETIK-submitter", detail.GetProperty("withdrawal").GetProperty("decidedBy").GetString());
            Assert.Equal("SENTETIK yanlış ürün", detail.GetProperty("withdrawal").GetProperty("reason").GetString());
            Assert.Equal("SENTETIK-submitter", detail.GetProperty("submittedBy").GetString());
            Assert.Equal("SENTETIK-preparer", detail.GetProperty("preparedBy").GetString());
            Assert.Equal(JsonValueKind.Null, detail.GetProperty("rejection").ValueKind);
        }

        var calls = service.Calls;
        foreach (var body in new[]
                 {
                     """{"expectedVersion":"3"}""",
                     """{"expectedVersion":"3","reason":null}""",
                     """{"expectedVersion":"0","reason":"x"}""",
                     """{"expectedVersion":3,"reason":"x"}""",
                     """{"expectedVersion":"3","reason":"x","actor":"SENTETIK-other"}""",
                 })
        {
            using var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/withdrawal", $"SENTETIK-bad-{Guid.NewGuid():N}", body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);

        service.WithdrawRequest = (_, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.RequestNotPreparer,
            [new("actor", "purchasing_request_not_preparer")], isReplay: true, originalCorrelationId: "SENTETIK-first-withdraw");
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/withdrawal", "SENTETIK-request-withdraw-other",
                   """{"expectedVersion":"3","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first-withdraw", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
            Assert.Equal(PurchasingProblemCodesV1.RequestNotPreparer, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        service.WithdrawRequest = (_, _) => throw new PurchasingServiceException(422, PurchasingProblemCodesV1.RequestWithdrawalReasonRequired,
            [new("reason", "purchasing_request_withdrawal_reason_required")]);
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/withdrawal", "SENTETIK-request-withdraw-blank",
                   """{"expectedVersion":"3","reason":" "}""")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.RequestWithdrawalReasonRequired, problem.GetProperty("code").GetString());
            Assert.Equal("reason", problem.GetProperty("errors")[0].GetProperty("field").GetString());
        }
    }

    [Theory]
    [InlineData("approval", 403, "forbidden")]
    [InlineData("rejection", 403, "forbidden")]
    [InlineData("withdrawal", 403, "forbidden")]
    [InlineData("approval", 404, "not_found")]
    [InlineData("rejection", 404, "not_found")]
    [InlineData("withdrawal", 404, "not_found")]
    public async Task A_request_decision_route_maps_the_services_403_and_404_directly_and_releases_no_request(string route, int status, string code)
    {
        // #900 review P3: the decision and withdrawal routes answer the service's authorization (403) and unknown /
        // foreign-company (404) refusals as they are, with no request data and no replay headers.
        var id = Guid.NewGuid();
        PurchasingServiceException Refusal() => new(status, code);
        var service = new StubService
        {
            ApproveRequest = (_, _) => throw Refusal(),
            RejectRequest = (_, _) => throw Refusal(),
            WithdrawRequest = (_, _) => throw Refusal(),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var body = route == "approval" ? """{"expectedVersion":"3"}""" : """{"expectedVersion":"3","reason":"SENTETIK"}""";

        using var response = await client.SendAsync(Post($"{PurchasingApiV1.RequestsPath}/{id:D}/{route}", $"SENTETIK-{route}-{status}", body));

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(1, service.Calls);
        Assert.False(response.Headers.Contains("Idempotency-Replayed"));
        var payload = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(id.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"detail\":{", payload, StringComparison.Ordinal);
        // The platform's shapes: a 403 carries only the public "forbidden" code, a 404 none; neither names which rule held.
        using var problem = JsonDocument.Parse(payload);
        if (status == 403)
        {
            Assert.Equal("forbidden", problem.RootElement.GetProperty("code").GetString());
        }
        else
        {
            Assert.False(problem.RootElement.TryGetProperty("code", out _));
        }
    }

    [Fact]
    public async Task An_order_remainder_is_cancelled_over_its_own_route_with_a_strict_body_and_replayed_terminal_refusals()
    {
        // A1-3 (plan API-10; No.161 §2): POST …/cancellation answers 200 with the Cancelled order, each line's cancelled remainder and
        // the recorded cancellation; a terminal refusal (409, §7) replays with the first attempt's headers; a malformed body never
        // reaches the service; a blank reason is the domain's 422 on the reason field.
        var id = Guid.NewGuid();
        var cancelledAt = new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);
        CancelPurchaseOrderRequest? seen = null;
        var service = new StubService
        {
            CancelOrder = (orderId, body) =>
            {
                seen = body;
                var detail = OrderDetail(orderId, "Cancelled", "5");
                return Task.FromResult(new PurchaseOrderResponse(detail with
                {
                    Lines = [detail.Lines[0] with { Accepted = "2", Remaining = "0", Cancelled = "4" }],
                    Cancellation = new PurchaseOrderCancellationView("SENTETIK-canceller", cancelledAt, body.Reason),
                }, false, "SENTETIK-corr-cancel"));
            },
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation", "SENTETIK-order-cancel",
                   """{"expectedVersion":"4","reason":"SENTETIK tedarikçi kalanı gönderemiyor"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            AssertPrivateNoStore(response);
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal(("Cancelled", "5"), (detail.GetProperty("order").GetProperty("status").GetString(), detail.GetProperty("order").GetProperty("version").GetString()));
            var line = detail.GetProperty("lines")[0];
            Assert.Equal(("2", "4", "0"), (line.GetProperty("accepted").GetString(), line.GetProperty("cancelled").GetString(), line.GetProperty("remaining").GetString()));
            Assert.Equal("SENTETIK-canceller", detail.GetProperty("cancellation").GetProperty("cancelledBy").GetString());
            Assert.Equal("SENTETIK tedarikçi kalanı gönderemiyor", detail.GetProperty("cancellation").GetProperty("reason").GetString());
        }

        Assert.Equal(("4", "SENTETIK tedarikçi kalanı gönderemiyor"), (seen!.ExpectedVersion, seen.Reason));
        var calls = service.Calls;
        foreach (var body in new[]
                 {
                     """{"expectedVersion":"4"}""",
                     """{"expectedVersion":"4","reason":null}""",
                     """{"expectedVersion":"0","reason":"x"}""",
                     """{"expectedVersion":4,"reason":"x"}""",
                     """{"expectedVersion":"4","reason":"x","lines":[]}""",
                     """{"expectedVersion":"4","reason":"x","quantity":"1"}""",
                 })
        {
            using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation", $"SENTETIK-bad-{Guid.NewGuid():N}", body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var missingKey = new HttpRequestMessage(HttpMethod.Post, $"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation")
               {
                   Content = new StringContent("""{"expectedVersion":"4","reason":"x"}""", Encoding.UTF8, "application/json"),
               })
        using (var response = await client.SendAsync(missingKey))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);

        service.CancelOrder = (_, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderNothingToCancel,
            [new("lines", "purchasing_order_nothing_to_cancel")], isReplay: true, originalCorrelationId: "SENTETIK-first-cancel");
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation", "SENTETIK-order-cancel-full",
                   """{"expectedVersion":"4","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first-cancel", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
            Assert.Equal(PurchasingProblemCodesV1.OrderNothingToCancel, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        service.CancelOrder = (_, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderState,
            [new("status", "purchasing_order_not_cancellable")]);
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation", "SENTETIK-order-cancel-draft",
                   """{"expectedVersion":"2","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.OrderState, problem.GetProperty("code").GetString());
            Assert.Equal("purchasing_order_not_cancellable", problem.GetProperty("errors")[0].GetProperty("code").GetString());
        }

        service.CancelOrder = (_, _) => throw new PurchasingServiceException(422, PurchasingProblemCodesV1.OrderCancellationReasonRequired,
            [new("reason", "purchasing_order_cancellation_reason_required")]);
        using (var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation", "SENTETIK-order-cancel-blank",
                   """{"expectedVersion":"4","reason":" "}""")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.OrderCancellationReasonRequired, problem.GetProperty("code").GetString());
            Assert.Equal("reason", problem.GetProperty("errors")[0].GetProperty("field").GetString());
        }
    }

    [Fact]
    public async Task A_line_delivery_schedule_is_set_over_its_own_route_with_a_strict_body_and_replayed_terminal_refusals()
    {
        // A3 API-30 (ALS-D33, ALS-D21): POST …/lines/{lineId}/schedule answers 200 with the order and the line's schedule; a
        // malformed body (no slice, a duplicate or empty slice id, a zero or non-decimal quantity, an unknown member) never reaches
        // the service; a terminal refusal replays with the first attempt's headers; a schedule rule is the domain's 422 on slices.
        var id = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        (Guid Order, Guid Line, SetPurchaseOrderLineScheduleRequest Body)? seen = null;
        var service = new StubService
        {
            SetLineSchedule = (orderId, line, body) =>
            {
                seen = (orderId, line, body);
                var detail = OrderDetail(orderId, "Approved", "3");
                return Task.FromResult(new PurchaseOrderResponse(detail with
                {
                    Lines = [detail.Lines[0] with
                    {
                        DeliverySchedule = [.. body.Slices.Select((slice, index) =>
                            new PurchaseOrderDeliverySliceView(slice.SliceId, index + 1, slice.Quantity, slice.DeliveryDate))],
                    }],
                }, false, "SENTETIK-corr-schedule"));
            },
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{id:D}/lines/{lineId:D}/schedule";

        using (var response = await client.SendAsync(Post(path, "SENTETIK-line-schedule",
                   $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"4","deliveryDate":"2026-12-01"},{"sliceId":"{{second:D}}","quantity":"2.5","deliveryDate":"2026-12-15"}]}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            AssertPrivateNoStore(response);
            var schedule = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("lines")[0]
                .GetProperty("deliverySchedule");
            Assert.Equal(2, schedule.GetArrayLength());
            Assert.Equal((first.ToString("D"), 1, "4", "2026-12-01"), (schedule[0].GetProperty("sliceId").GetString(),
                schedule[0].GetProperty("sliceNo").GetInt32(), schedule[0].GetProperty("quantity").GetString(),
                schedule[0].GetProperty("deliveryDate").GetString()));
            Assert.Equal(("2.5", 2), (schedule[1].GetProperty("quantity").GetString(), schedule[1].GetProperty("sliceNo").GetInt32()));
        }

        Assert.Equal((id, lineId, "2", 2), (seen!.Value.Order, seen.Value.Line, seen.Value.Body.ExpectedVersion, seen.Value.Body.Slices.Count));
        Assert.Equal(new DateOnly(2026, 12, 15), seen.Value.Body.Slices[1].DeliveryDate);
        var calls = service.Calls;
        foreach (var body in new[]
                 {
                     """{"expectedVersion":"2"}""",
                     """{"expectedVersion":"2","slices":[]}""",
                     """{"expectedVersion":"2","slices":null}""",
                     $$"""{"expectedVersion":"0","slices":[{"sliceId":"{{first:D}}","quantity":"1","deliveryDate":"2026-12-01"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{Guid.Empty:D}}","quantity":"1","deliveryDate":"2026-12-01"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"1","deliveryDate":"2026-12-01"},{"sliceId":"{{first:D}}","quantity":"1","deliveryDate":"2026-12-02"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"0","deliveryDate":"2026-12-01"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"1,5","deliveryDate":"2026-12-01"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":1,"deliveryDate":"2026-12-01"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"1"}]}""",
                     $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"1","deliveryDate":"2026-12-01","unitId":"{{first:D}}"}]}""",
                     $$"""{"expectedVersion":"2","lineId":"{{lineId:D}}","slices":[{"sliceId":"{{first:D}}","quantity":"1","deliveryDate":"2026-12-01"}]}""",
                 })
        {
            using var response = await client.SendAsync(Post(path, $"SENTETIK-bad-{Guid.NewGuid():N}", body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);

        var valid = $$"""{"expectedVersion":"2","slices":[{"sliceId":"{{first:D}}","quantity":"6","deliveryDate":"2026-12-01"}]}""";
        service.SetLineSchedule = (_, _, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderState,
            [new("status", "purchasing_order_cancelled")], isReplay: true, originalCorrelationId: "SENTETIK-first-schedule");
        using (var response = await client.SendAsync(Post(path, "SENTETIK-line-schedule-cancelled", valid)))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first-schedule", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
            Assert.Equal(PurchasingProblemCodesV1.OrderState, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        service.SetLineSchedule = (_, _, _) => throw new PurchasingServiceException(422, "validation_failed",
            [new("slices", "purchasing_schedule_total_mismatch")]);
        using (var response = await client.SendAsync(Post(path, "SENTETIK-line-schedule-total", valid)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("slices", problem.GetProperty("errors")[0].GetProperty("field").GetString());
            Assert.Equal("purchasing_schedule_total_mismatch", problem.GetProperty("errors")[0].GetProperty("code").GetString());
        }

        service.SetLineSchedule = (_, _, _) => throw new PurchasingServiceException(404, "not_found");
        using (var response = await client.SendAsync(Post(path, "SENTETIK-line-schedule-missing", valid)))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task The_cancel_impact_preview_answers_the_owners_view_privately_and_refuses_a_query_before_the_service()
    {
        // A1-3 (plan API-10): GET …/cancel-impact reads only; the preview carries the blocker the command would answer and each
        // line's remainder to cancel; an unknown query is a 400 before the service; 403 / 404 stay the platform's shapes.
        var id = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var service = new StubService
        {
            CancelImpact = orderId => Task.FromResult(new PurchaseOrderCancelImpactView(orderId, "Approved", "4", null, true, null, true,
                [new PurchaseOrderCancelImpactLineView(lineId, 1, "General", ProductId, UnitId, "6", "2", "4")])),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/cancel-impact"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateNoStore(response);
            var impact = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(impact.GetProperty("cancellable").GetBoolean());
            Assert.Equal(JsonValueKind.Null, impact.GetProperty("blocker").ValueKind);
            Assert.True(impact.GetProperty("hasAcceptance").GetBoolean());
            Assert.Equal("4", impact.GetProperty("lines")[0].GetProperty("toCancel").GetString());
        }

        var calls = service.Calls;
        using (var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/cancel-impact?quantity=1"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);
        foreach (var (status, code) in new[] { (403, "forbidden"), (404, "not_found") })
        {
            service.CancelImpact = _ => throw new PurchasingServiceException(status, code);
            using var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/cancel-impact");
            Assert.Equal((HttpStatusCode)status, response.StatusCode);
            var payload = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(id.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("lines", payload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_schedule_history_route_answers_every_revision_privately_and_refuses_a_query_before_the_service()
    {
        // F-027 (ALS-D94, ALS-D81): GET …/lines/{lineId}/schedule-history reads only; each revision carries its order version, its
        // recorder and time and its slices; an unknown query is a 400 before the service; 403 / 404 / 503 stay code-less.
        var id = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var firstSlice = Guid.NewGuid();
        var service = new StubService
        {
            ScheduleHistory = (orderId, line) => Task.FromResult(new PurchaseOrderLineScheduleHistoryView(orderId, line, "5",
            [
                new PurchaseOrderLineScheduleRevisionView("3", "synthetic-actor", DateTimeOffset.UnixEpoch,
                    [new PurchaseOrderDeliverySliceView(firstSlice, 1, "10", new DateOnly(2026, 12, 1))]),
                new PurchaseOrderLineScheduleRevisionView("5", "synthetic-actor", DateTimeOffset.UnixEpoch.AddDays(1),
                [
                    new PurchaseOrderDeliverySliceView(firstSlice, 1, "4", new DateOnly(2026, 12, 1)),
                    new PurchaseOrderDeliverySliceView(Guid.NewGuid(), 2, "6", new DateOnly(2027, 1, 15)),
                ]),
            ])),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var path = $"{PurchasingApiV1.OrdersPath}/{id:D}/lines/{lineId:D}/schedule-history";

        using (var response = await client.GetAsync(path))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateNoStore(response);
            var history = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((id.ToString("D"), lineId.ToString("D"), "5"), (history.GetProperty("orderId").GetString(),
                history.GetProperty("lineId").GetString(), history.GetProperty("orderVersion").GetString()));
            var revisions = history.GetProperty("revisions");
            Assert.Equal(2, revisions.GetArrayLength());
            Assert.Equal(("3", "synthetic-actor"), (revisions[0].GetProperty("orderVersion").GetString(),
                revisions[0].GetProperty("recordedBy").GetString()));
            Assert.Equal(JsonValueKind.String, revisions[0].GetProperty("recordedAtUtc").ValueKind);
            Assert.Equal(("6", "2027-01-15", 2), (revisions[1].GetProperty("slices")[1].GetProperty("quantity").GetString(),
                revisions[1].GetProperty("slices")[1].GetProperty("deliveryDate").GetString(),
                revisions[1].GetProperty("slices")[1].GetProperty("sliceNo").GetInt32()));
        }

        var calls = service.Calls;
        using (var response = await client.GetAsync($"{path}?version=3"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);
        foreach (var (status, code) in new[] { (403, "forbidden"), (404, "not_found"), (503, "service_unavailable") })
        {
            service.ScheduleHistory = (_, _) => throw new PurchasingServiceException(status, code);
            using var response = await client.GetAsync(path);
            Assert.Equal((HttpStatusCode)status, response.StatusCode);
            var payload = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(lineId.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("revisions", payload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_totals_route_answers_the_owners_view_privately_and_refuses_a_query_before_the_service()
    {
        // A2a-2 (plan API-20): GET …/totals reads only; withholding is "NotComputable" (unreadable share, ALS-D78) and its amounts null; an unknown query
        // is a 400 before the service; 403 / 404 / 503 stay the platform's code-less shapes.
        var id = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var service = new StubService
        {
            Totals = orderId => Task.FromResult(new PurchaseOrderTotalsView(orderId, "2", "Visible", new PurchaseOrderCurrencyView(Guid.NewGuid(), "TRY", 2),
                "Computed", 0, "100", "Computed", 0, "20", "120", "NotComputable", "tax_source_invalid", null, null,
                [new PurchaseOrderLineTotalView(lineId, 1, "Computed", "10", "100", "Computed", null, "20", "20", "120", "NotComputable")])),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/totals"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateNoStore(response);
            var totals = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("120", "NotComputable", "tax_source_invalid", JsonValueKind.Null),
                (totals.GetProperty("grossAmount").GetString(), totals.GetProperty("withholdingState").GetString(),
                    totals.GetProperty("withholdingReason").GetString(), totals.GetProperty("payableAmount").ValueKind));
            Assert.Equal("20", totals.GetProperty("lines")[0].GetProperty("vatAmount").GetString());
        }

        var calls = service.Calls;
        using (var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/totals?scale=4"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);
        foreach (var (status, code) in new[] { (403, "forbidden"), (404, "not_found"), (503, "reference_provider_invalid") })
        {
            service.Totals = _ => throw new PurchasingServiceException(status, code);
            using var response = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/{id:D}/totals");
            Assert.Equal((HttpStatusCode)status, response.StatusCode);
            var payload = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(id.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("reference_provider_invalid", payload, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(403, "forbidden")]
    [InlineData(404, "not_found")]
    public async Task The_cancellation_route_maps_the_services_403_and_404_directly_and_releases_no_order(int status, string code)
    {
        var id = Guid.NewGuid();
        var service = new StubService { CancelOrder = (_, _) => throw new PurchasingServiceException(status, code) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using var response = await client.SendAsync(Post($"{PurchasingApiV1.OrdersPath}/{id:D}/cancellation", $"SENTETIK-cancel-{status}",
            """{"expectedVersion":"4","reason":"SENTETIK"}"""));

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(1, service.Calls);
        Assert.False(response.Headers.Contains("Idempotency-Replayed"));
        var payload = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(id.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"detail\":{", payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_priced_order_body_binds_its_currency_and_line_price_and_a_malformed_price_is_a_400_before_the_service()
    {
        // A2a-1 (TEK-01, ALS-D5): currencyId and each line's price are strict wire members — an unknown member, an empty price
        // unit or currency, or a price that is not plain decimal text is refused at the shape, before the service.
        var id = Guid.NewGuid();
        var service = new StubService { CreateOrder = () => Task.FromResult(new PurchaseOrderResponse(OrderDetail(id), false, "SENTETIK-priced")) };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var currency = Guid.NewGuid();
        var priced = $$"""{"unitPrice":"41.25","discountPercent":"2.5"}""";

        using (var response = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-priced-1", PricedOrderBody(currency, priced))))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        var bound = service.LastCreateOrder!;
        Assert.Equal(currency, bound.CurrencyId);
        Assert.Equal(new PurchaseOrderLinePriceRequest("41.25", null, "2.5", null), bound.Lines[0].Price);
        var calls = service.Calls;
        foreach (var (key, body) in new[]
                 {
                     ("bad-member", PricedOrderBody(currency, """{"unitPrice":"1","vatRate":"20"}""")),
                     ("empty-unit", PricedOrderBody(currency, $$"""{"unitPrice":"1","priceUnitId":"{{Guid.Empty:D}}"}""")),
                     ("number", PricedOrderBody(currency, """{"unitPrice":1}""")),
                     ("signed", PricedOrderBody(currency, """{"unitPrice":"-1"}""")),
                     ("comma", PricedOrderBody(currency, """{"unitPrice":"1,5"}""")),
                     ("no-price", PricedOrderBody(currency, """{"discountPercent":"1"}""")),
                     ("bad-discount", PricedOrderBody(currency, """{"unitPrice":"1","discountAmount":"x"}""")),
                     ("empty-currency", PricedOrderBody(Guid.Empty, priced)),
                 })
        {
            using var response = await client.SendAsync(Post(PurchasingApiV1.OrdersPath, "SENTETIK-priced-" + key, body));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);
    }

    [Fact]
    public async Task The_currency_candidates_answer_privately_refuse_a_query_and_keep_an_unavailable_owner_code_less()
    {
        // A2a-1: GET …/references/currencies lists the owner's purchasing currencies; an owner without one is a code-less 503.
        var currency = Guid.NewGuid();
        var service = new StubService
        {
            Currencies = () => Task.FromResult(new PurchasingCurrencyCandidatesResponseV1([new PurchasingCurrencyCandidateViewV1(currency, "TRY", "TRY")])),
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);

        using (var response = await client.GetAsync(PurchasingApiV1.CurrencyCandidatesPath))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateNoStore(response);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var item = body.GetProperty("items")[0];
            Assert.Equal((currency.ToString("D"), "TRY"), (item.GetProperty("currencyId").GetString(), item.GetProperty("code").GetString()));
        }

        var calls = service.Calls;
        using (var response = await client.GetAsync(PurchasingApiV1.CurrencyCandidatesPath + "?operation=sales.order-draft.v1"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(calls, service.Calls);
        service.Currencies = () => throw new PurchasingServiceException(503, "settings_provider_unavailable");
        using (var response = await client.GetAsync(PurchasingApiV1.CurrencyCandidatesPath))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.DoesNotContain("settings_provider_unavailable", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    private static string PricedOrderBody(Guid currency, string price) =>
        $$"""{"supplierPartyId":"{{Guid.NewGuid():D}}","companyAccountId":"{{Guid.NewGuid():D}}","sourceRequestId":null,"effectiveOn":"2026-11-07","lines":[{"lineId":"{{Guid.NewGuid():D}}","productId":"{{Guid.NewGuid():D}}","expectedProductVersion":"7","unitId":"{{Guid.NewGuid():D}}","quantity":"6","sourceRequestLineId":null,"price":{{price}}}],"currencyId":"{{currency:D}}"}""";

    private static string OrderBody(bool sourceRequest = true, bool boundLine = true)
    {
        var source = sourceRequest ? $"\"{Guid.NewGuid():D}\"" : "null";
        var bound = boundLine ? $"\"{Guid.NewGuid():D}\"" : "null";
        return $$"""{"supplierPartyId":"{{Guid.NewGuid():D}}","companyAccountId":"{{Guid.NewGuid():D}}","sourceRequestId":{{source}},"effectiveOn":"2026-09-19","lines":[{"lineId":"{{Guid.NewGuid():D}}","productId":"{{Guid.NewGuid():D}}","expectedProductVersion":"7","unitId":"{{Guid.NewGuid():D}}","quantity":"6","sourceRequestLineId":{{bound}}}]}""";
    }

    private static string RequestBody(string source = "") =>
        $$"""{"effectiveOn":"2026-09-19","lines":[{"lineId":"{{Guid.NewGuid():D}}","productId":"{{Guid.NewGuid():D}}","expectedProductVersion":"7","unitId":"{{Guid.NewGuid():D}}","quantity":"6"{{source}}}]}""";

    [Fact]
    public async Task A_general_line_is_closed_and_reopened_over_its_own_routes_with_a_strict_body_and_replayed_terminal_refusals()
    {
        // API-11 (ALS-D10/D12, ALIS_F017 v1 §3.6): POST …/lines/{lineId}/closure answers 200 with the order, the line's closed
        // remainder and its recorded closure; …/reopening returns it. A terminal refusal (409, §7) replays with the first attempt's
        // headers; a malformed body never reaches the service; a blank reason is the domain's 422 on the reason field.
        var id = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var closedAt = new DateTimeOffset(2026, 11, 14, 9, 0, 0, TimeSpan.Zero);
        (Guid Order, Guid Line, ClosePurchaseOrderLineRequest Body)? closeSeen = null;
        (Guid Order, Guid Line, ReopenPurchaseOrderLineRequest Body)? reopenSeen = null;
        var service = new StubService
        {
            CloseLine = (orderId, line, body) =>
            {
                closeSeen = (orderId, line, body);
                var detail = OrderDetail(orderId, "Approved", "5");
                return Task.FromResult(new PurchaseOrderResponse(detail with
                {
                    Lines = [detail.Lines[0] with
                    {
                        Accepted = "2", Remaining = "0", Closed = "4",
                        Closure = new PurchaseOrderLineClosureView("SENTETIK-kapatan", closedAt, body.Reason),
                    }],
                }, false, "SENTETIK-corr-close"));
            },
            ReopenLine = (orderId, line, body) =>
            {
                reopenSeen = (orderId, line, body);
                var detail = OrderDetail(orderId, "Approved", "6");
                return Task.FromResult(new PurchaseOrderResponse(detail with
                {
                    Lines = [detail.Lines[0] with { Accepted = "2", Remaining = "4" }],
                }, false, "SENTETIK-corr-reopen"));
            },
        };
        using var host = CreateHost(service);
        using var client = CreateClient(host);
        var closurePath = $"{PurchasingApiV1.OrdersPath}/{id:D}/lines/{lineId:D}/closure";
        var reopeningPath = $"{PurchasingApiV1.OrdersPath}/{id:D}/lines/{lineId:D}/reopening";

        using (var response = await client.SendAsync(Post(closurePath, "SENTETIK-line-close",
                   """{"expectedVersion":"4","reason":"SENTETIK tedarikçi kalanı gönderemiyor"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Idempotency-Replayed"));
            AssertPrivateNoStore(response);
            var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail");
            Assert.Equal(("Approved", "5"), (detail.GetProperty("order").GetProperty("status").GetString(), detail.GetProperty("order").GetProperty("version").GetString()));
            var line = detail.GetProperty("lines")[0];
            Assert.Equal(("2", "4", "0", "0"),
                (line.GetProperty("accepted").GetString(), line.GetProperty("closed").GetString(), line.GetProperty("cancelled").GetString(),
                    line.GetProperty("remaining").GetString()));
            Assert.Equal("SENTETIK-kapatan", line.GetProperty("closure").GetProperty("closedBy").GetString());
            Assert.Equal("SENTETIK tedarikçi kalanı gönderemiyor", line.GetProperty("closure").GetProperty("reason").GetString());
        }

        Assert.Equal((id, lineId, "4", "SENTETIK tedarikçi kalanı gönderemiyor"),
            (closeSeen!.Value.Order, closeSeen.Value.Line, closeSeen.Value.Body.ExpectedVersion, closeSeen.Value.Body.Reason));

        using (var response = await client.SendAsync(Post(reopeningPath, "SENTETIK-line-reopen",
                   """{"expectedVersion":"5","reason":"SENTETIK tedarikçi kalanı gönderecek"}""")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var line = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetProperty("lines")[0];
            Assert.Equal(("0", "4"), (line.GetProperty("closed").GetString(), line.GetProperty("remaining").GetString()));
            Assert.Equal(JsonValueKind.Null, line.GetProperty("closure").ValueKind);
        }

        Assert.Equal((id, lineId, "5"), (reopenSeen!.Value.Order, reopenSeen.Value.Line, reopenSeen.Value.Body.ExpectedVersion));
        var calls = service.Calls;
        foreach (var path in new[] { closurePath, reopeningPath })
        {
            foreach (var body in new[]
                     {
                         """{"expectedVersion":"4"}""",
                         """{"expectedVersion":"4","reason":null}""",
                         """{"expectedVersion":"0","reason":"x"}""",
                         """{"expectedVersion":4,"reason":"x"}""",
                         """{"expectedVersion":"4","reason":"x","quantity":"1"}""",
                         """{"expectedVersion":"4","reason":"x","closed":true}""",
                     })
            {
                using var response = await client.SendAsync(Post(path, $"SENTETIK-bad-{Guid.NewGuid():N}", body));
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }

            using var missingKey = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = new StringContent("""{"expectedVersion":"4","reason":"x"}""", Encoding.UTF8, "application/json"),
            };
            using var missingKeyResponse = await client.SendAsync(missingKey);
            Assert.Equal(HttpStatusCode.BadRequest, missingKeyResponse.StatusCode);
        }

        Assert.Equal(calls, service.Calls);

        service.CloseLine = (_, _, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.LineNothingToClose,
            [new("line", "purchasing_line_nothing_to_close")], isReplay: true, originalCorrelationId: "SENTETIK-first-close");
        using (var response = await client.SendAsync(Post(closurePath, "SENTETIK-line-close-full", """{"expectedVersion":"4","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal("SENTETIK-first-close", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
            Assert.Equal(PurchasingProblemCodesV1.LineNothingToClose, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        service.ReopenLine = (_, _, _) => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.LineClosureState,
            [new("line", "purchasing_line_not_closed")]);
        using (var response = await client.SendAsync(Post(reopeningPath, "SENTETIK-line-reopen-open", """{"expectedVersion":"4","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.LineClosureState, problem.GetProperty("code").GetString());
            Assert.Equal("purchasing_line_not_closed", problem.GetProperty("errors")[0].GetProperty("code").GetString());
        }

        service.CloseLine = (_, _, _) => throw new PurchasingServiceException(422, PurchasingProblemCodesV1.LineClosureReasonRequired,
            [new("reason", "purchasing_line_closure_reason_required")]);
        using (var response = await client.SendAsync(Post(closurePath, "SENTETIK-line-close-blank", """{"expectedVersion":"4","reason":" "}""")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(PurchasingProblemCodesV1.LineClosureReasonRequired, problem.GetProperty("code").GetString());
            Assert.Equal("reason", problem.GetProperty("errors")[0].GetProperty("field").GetString());
        }

        service.CloseLine = (_, _, _) => throw new PurchasingServiceException(404, "not_found");
        using (var response = await client.SendAsync(Post(closurePath, "SENTETIK-line-close-missing", """{"expectedVersion":"4","reason":"SENTETIK"}""")))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    private static PurchaseRequestDetailView RequestDetail(Guid id, string status, string version) => new(
        new PurchaseRequestSummaryView(id, CompanyA, status, version, new DateOnly(2026, 9, 19), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1),
        [new PurchaseRequestLineView(Guid.NewGuid(), 1, Guid.NewGuid(), "7", Guid.NewGuid(), "6")]);

    private WebApplicationFactory<Program> CreateHost(
        StubService service,
        StubOrderRecordSource? orderSource = null,
        StubSupplierDisplaySource? displaySource = null) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Scoped<IPurchasingService>(_ => service));
            services.Replace(ServiceDescriptor.Scoped<IPurchaseGoodsReceiptQuantityComparisonServiceV1>(_ => service));
            services.Replace(ServiceDescriptor.Scoped<IPurchaseGoodsReceiptServiceV1>(_ => service));
            if (orderSource is not null)
            {
                services.RemoveAll<IPurchasingOrderRecordReadSourceV1>();
                services.AddScoped<IPurchasingOrderRecordReadSourceV1>(_ => orderSource);
                services.RemoveAll<IErpAuthorityRevalidationService>();
                services.AddScoped<IErpAuthorityRevalidationService, StubAuthority>();
            }

            if (displaySource is not null)
            {
                services.RemoveAll<IPurchasingSupplierDisplaySourceV1>();
                services.AddScoped<IPurchasingSupplierDisplaySourceV1>(_ => displaySource);
            }
        }));

    private static string ComparisonPath(Guid purchaseOrderId, Guid acceptanceId) =>
        $"/api/v1/purchasing/orders/{purchaseOrderId:D}/goods-receipts/{acceptanceId:D}/quantity-comparison";

    private sealed class StubService : IPurchasingService, IPurchaseGoodsReceiptQuantityComparisonServiceV1,
        IPurchaseGoodsReceiptServiceV1
    {
        public int Calls { get; private set; }
        public Func<Task<PurchaseRequestResponse>> CreateRequest { get; set; } = () => throw new InvalidOperationException("not expected");
        public Func<Task<PurchaseRequestResponse>> Submit { get; set; } = () => throw new InvalidOperationException("not expected");
        public Func<Guid, ApprovePurchaseRequestRequest, Task<PurchaseRequestResponse>> ApproveRequest { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, RejectPurchaseRequestRequest, Task<PurchaseRequestResponse>> RejectRequest { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, WithdrawPurchaseRequestRequest, Task<PurchaseRequestResponse>> WithdrawRequest { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Task<PurchaseOrderResponse>> CreateOrder { get; set; } = () => throw new InvalidOperationException("not expected");
        public Func<Task<PurchasingCurrencyCandidatesResponseV1>> Currencies { get; set; } = () => throw new InvalidOperationException("not expected");
        public CreatePurchaseOrderRequest? LastCreateOrder { get; private set; }
        public Func<Task<PurchaseOrderResponse>> Approve { get; set; } = () => throw new InvalidOperationException("not expected");
        public Func<Guid, CancelPurchaseOrderRequest, Task<PurchaseOrderResponse>> CancelOrder { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, RejectPurchaseOrderRequest, Task<PurchaseOrderResponse>> RejectOrder { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, ResubmitPurchaseOrderRequest, Task<PurchaseOrderResponse>> ResubmitOrder { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, Task<PurchaseOrderCancelImpactView>> CancelImpact { get; set; } = _ => throw new InvalidOperationException("not expected");
        public Func<Guid, Guid, SetPurchaseOrderLineScheduleRequest, Task<PurchaseOrderResponse>> SetLineSchedule { get; set; }
            = (_, _, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, Guid, ClosePurchaseOrderLineRequest, Task<PurchaseOrderResponse>> CloseLine { get; set; }
            = (_, _, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, Guid, ReopenPurchaseOrderLineRequest, Task<PurchaseOrderResponse>> ReopenLine { get; set; }
            = (_, _, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, Task<PurchaseOrderTotalsView>> Totals { get; set; } = _ => throw new InvalidOperationException("not expected");
        public Func<Guid, Guid, Task<PurchaseOrderLineScheduleHistoryView>> ScheduleHistory { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, Task<PurchaseOrderDetailView>> GetOrder { get; set; } = _ => throw new InvalidOperationException("not expected");
        public Func<Guid, Guid, Task<PurchaseGoodsReceiptQuantityComparisonV1>> Comparison { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");
        public Func<Guid, Guid, Task<PurchaseGoodsReceiptDetailV1>> Receipt { get; set; }
            = (_, _) => throw new InvalidOperationException("not expected");

        public Task<PurchaseGoodsReceiptDetailV1> GetGoodsReceiptAsync(Guid orderId, Guid acceptanceId,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Receipt(orderId, acceptanceId);
        }

        public Task<PurchaseGoodsReceiptResponseV1> RecordGoodsReceiptAsync(Guid orderId, Guid lineId,
            RecordPurchaseGoodsReceiptV1 request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("not expected");

        public Task<PurchaseGoodsReceiptOptionsV1> GetGoodsReceiptOptionsAsync(Guid orderId, Guid lineId,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("not expected");

        public Task<PurchaseGoodsReceiptPageV1> GetGoodsReceiptsAsync(Guid orderId, int limit = 100,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("not expected");

        public Task<PurchaseGoodsReceiptQuantityComparisonV1> GetGoodsReceiptQuantityComparisonAsync(
            Guid purchaseOrderId, Guid acceptanceId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Comparison(purchaseOrderId, acceptanceId);
        }

        public CreatePurchaseRequestRequest? LastCreateRequest { get; private set; }

        public Task<PurchaseRequestResponse> CreateRequestAsync(CreatePurchaseRequestRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastCreateRequest = request;
            return CreateRequest();
        }

        public Task<PurchaseRequestResponse> SubmitRequestAsync(Guid requestId, SubmitPurchaseRequestRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Submit();
        }

        public Task<PurchaseRequestResponse> ApproveRequestAsync(Guid requestId, ApprovePurchaseRequestRequest request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return ApproveRequest(requestId, request);
        }

        public Task<PurchaseRequestResponse> RejectRequestAsync(Guid requestId, RejectPurchaseRequestRequest request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return RejectRequest(requestId, request);
        }

        public Task<PurchaseRequestResponse> WithdrawRequestAsync(Guid requestId, WithdrawPurchaseRequestRequest request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return WithdrawRequest(requestId, request);
        }

        public Task<PurchaseRequestDetailView> GetRequestDetailAsync(Guid requestId, CancellationToken cancellationToken = default) =>
            throw new PurchasingServiceException(404, "not_found");

        public Task<PurchaseRequestListResponse> GetRequestListAsync(PurchaseRequestListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PurchaseRequestListResponse([], null));

        public Task<PurchaseOrderResponse> CreateOrderAsync(CreatePurchaseOrderRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastCreateOrder = request;
            return CreateOrder();
        }

        public Task<PurchasingCurrencyCandidatesResponseV1> GetCurrencyCandidatesAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Currencies();
        }

        public Task<PurchaseOrderResponse> ApproveOrderAsync(Guid orderId, ApprovePurchaseOrderRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Approve();
        }

        public Task<PurchaseOrderDetailView> GetOrderDetailAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return GetOrder(orderId);
        }

        public Task<PurchaseOrderResponse> CancelOrderAsync(Guid orderId, CancelPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return CancelOrder(orderId, request);
        }

        public Task<PurchaseOrderResponse> RejectOrderAsync(Guid orderId, RejectPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return RejectOrder(orderId, request);
        }

        public Func<Guid, Guid, ClassifyPurchaseOrderLineRequest, Task<PurchaseOrderResponse>> ClassifyLine { get; set; } = (_, _, _) => throw new NotSupportedException();
        public Func<Guid, Guid, DecidePurchaseOrderLineRequest, Task<PurchaseOrderResponse>> DecideLine { get; set; } = (_, _, _) => throw new NotSupportedException();
        public Func<Guid, Task<PurchaseOrderLineApprovalsView>> LineApprovals { get; set; } = _ => throw new NotSupportedException();

        public Task<PurchaseOrderResponse> ClassifyOrderLineAsync(Guid orderId, Guid lineId, ClassifyPurchaseOrderLineRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return ClassifyLine(orderId, lineId, request);
        }

        public Task<PurchaseOrderResponse> DecideOrderLineAsync(Guid orderId, Guid lineId, DecidePurchaseOrderLineRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return DecideLine(orderId, lineId, request);
        }

        public Task<PurchaseOrderLineApprovalsView> GetOrderLineApprovalsAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return LineApprovals(orderId);
        }

        public Task<PurchaseOrderResponse> ResubmitOrderAsync(Guid orderId, ResubmitPurchaseOrderRequest request, PurchasingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return ResubmitOrder(orderId, request);
        }

        public Task<PurchaseOrderCancelImpactView> GetOrderCancelImpactAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return CancelImpact(orderId);
        }

        public Task<PurchaseOrderResponse> SetOrderLineScheduleAsync(Guid orderId, Guid lineId, SetPurchaseOrderLineScheduleRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return SetLineSchedule(orderId, lineId, request);
        }

        public Task<PurchaseOrderResponse> CloseOrderLineAsync(Guid orderId, Guid lineId, ClosePurchaseOrderLineRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return CloseLine(orderId, lineId, request);
        }

        public Task<PurchaseOrderResponse> ChangeOrderExchangeRateAsync(Guid orderId, ChangePurchaseOrderExchangeRateRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PurchaseOrderExchangeRateView> GetOrderExchangeRateAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PurchaseOrderFutureAllocationLinksView> GetOrderFutureAllocationsAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PurchaseFutureAllocationReleaseResponse> ReleaseOrderFutureAllocationAsync(Guid orderId, Guid allocationId,
            ReleasePurchaseFutureAllocationRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PurchaseOrderResponse> CancelOrderWithAllocationReleaseAsync(Guid orderId, CancelPurchaseOrderWithAllocationReleaseRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PurchaseOrderResponse> CloseOrderLineWithAllocationReleaseAsync(Guid orderId, Guid lineId,
            ClosePurchaseOrderLineWithAllocationReleaseRequest request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PurchaseOrderResponse> ReopenOrderLineAsync(Guid orderId, Guid lineId, ReopenPurchaseOrderLineRequest request,
            PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++;
            return ReopenLine(orderId, lineId, request);
        }

        public Task<PurchaseOrderTotalsView> GetOrderTotalsAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Totals(orderId);
        }

        public Task<PurchaseOrderLineScheduleHistoryView> GetOrderLineScheduleHistoryAsync(Guid orderId, Guid lineId,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return ScheduleHistory(orderId, lineId);
        }

        public Task<PurchaseOrderListResponse> GetOrderListAsync(PurchaseOrderListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PurchaseOrderListResponse([], null));
    }

    private sealed class StubOrderRecordSource : IPurchasingOrderRecordReadSourceV1
    {
        public PurchaseOrderDetailView Detail { get; init; } = OrderDetail(PurchaseOrderId);
        public Func<Guid, Task<PurchaseOrderDetailView>>? GetOrder { get; init; }
        public PurchaseOrderListQuery? LastQuery { get; private set; }

        public Task<PurchaseOrderDetailView> GetOrderDetailAsync(
            Guid orderId,
            CancellationToken cancellationToken = default) =>
            GetOrder?.Invoke(orderId) ?? Task.FromResult(Detail);

        public Task<PurchaseOrderListResponse> GetOrderListAsync(
            PurchaseOrderListQuery query,
            CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            return Task.FromResult(new PurchaseOrderListResponse([Detail.Order], null));
        }
    }

    private sealed class StubSupplierDisplaySource : IPurchasingSupplierDisplaySourceV1
    {
        public List<PurchasingSupplierDisplayBatchRequestV1> Requests { get; } = [];
        public Func<PurchasingSupplierDisplayBatchRequestV1, PurchasingSupplierDisplayBatchAnswerV1>? Answer { get; init; }

        public Task<PurchasingSupplierDisplayBatchAnswerV1> GetAuthorizedBatchAsync(
            PurchasingSupplierDisplayBatchRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Answer is not null)
            {
                return Task.FromResult(Answer(request));
            }

            return Task.FromResult(new PurchasingSupplierDisplayBatchAnswerV1(
                PurchasingSupplierDisplayBatchOutcomeV1.Success,
                [.. request.PartyIds.Select(id => new PurchasingSupplierDisplayV1(
                    id,
                    "TED-HTTP",
                    "Tedarikçi HTTP A.Ş.",
                    "HTTP Metal"))]));
        }
    }

    private sealed class StubAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(
            string permission,
            Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(
                true,
                true,
                new HashSet<string>(StringComparer.Ordinal) { "PURCHASING-HTTP" },
                new HashSet<Guid>(),
                new HashSet<Guid>(),
                new HashSet<Guid>()));
    }
}

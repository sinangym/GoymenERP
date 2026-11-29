using System.Reflection;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SalesStoreDiagnosticProblemContractTests
{
    [Theory]
    [InlineData(typeof(SalesContractService))]
    [InlineData(typeof(SalesCustomerReturnService))]
    [InlineData(typeof(SalesDraftService))]
    [InlineData(typeof(SalesInvoiceService))]
    [InlineData(typeof(SalesOrderSignedApprovalService))]
    [InlineData(typeof(SalesRiskExceptionService))]
    public void Native_store_mapping_retains_private_cause_without_adding_it_to_the_actual_HTTP_problem(Type owner)
    {
        var map = owner.GetMethod("Store", BindingFlags.NonPublic | BindingFlags.Static, [typeof(SalesDraftStoreException)]);
        Assert.NotNull(map);
        var toProblem = typeof(SalesEndpoints).GetMethod("DraftProblem", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(SalesDraftServiceException), typeof(ICorrelationContext)]);
        Assert.NotNull(toProblem);
        foreach (var (storeCode, status, code) in new[]
        {
            (SalesDraftStoreCodes.SameKeyPayloadMismatch, 409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch),
            (SalesDraftStoreCodes.ConcurrentChange, 409, SalesDraftProblemCodesV1.ConcurrentChange),
            (SalesDraftStoreCodes.CompanyContextMismatch, 403, "forbidden"),
            (SalesDraftProblemCodesV1.OwnerReferenceUnavailable, 503, "service_unavailable"),
        })
        {
            var cause = new InvalidOperationException("SENTETIK private persistence detail");
            var original = new SalesDraftStoreException(storeCode, "SENTETIK private store detail", cause);
            var mapped = Assert.IsType<SalesDraftServiceException>(map.Invoke(null, [original]));
            Assert.Equal((status, code), (mapped.Status, mapped.Code)); Assert.Empty(mapped.Errors);
            Assert.Same(original, mapped.InnerException); Assert.Same(cause, original.InnerException);
            Assert.Equal($"{status} {code}", mapped.Message);
            var http = Assert.IsType<ProblemHttpResult>(toProblem.Invoke(null, [mapped, new CorrelationContext()]));
            Assert.Equal(status, http.StatusCode); Assert.Null(http.ProblemDetails.Detail);
            Assert.Null(http.ProblemDetails.Instance);
            Assert.Equal(status == 409 ? new[] {"code", "correlationId"} : [], http.ProblemDetails.Extensions.Keys.Order().ToArray());
            if (status == 409) Assert.Equal(code, http.ProblemDetails.Extensions["code"]);
            var json = JsonSerializer.Serialize(http.ProblemDetails);
            Assert.DoesNotContain("SENTETIK", json); Assert.DoesNotContain(nameof(Exception.InnerException), json);
            Assert.DoesNotContain(nameof(InvalidOperationException), json);
        }
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S10 / FNS-D270: the customer refund cash-use 503 reaches the client with its own code in the REAL
/// response body of the draft save, approval and record endpoints (the platform 503 writer would replace it with
/// service_unavailable). A SYNTHETIC manual payment service answers the refusal; everything after it is the real pipeline.
/// </summary>
public sealed class FinanceCustomerRefundUnavailableHttpTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Theory]
    [InlineData("")]
    [InlineData("/d0400000-0000-4000-8000-000000000301/approval")]
    [InlineData("/d0400000-0000-4000-8000-000000000301/record")]
    [InlineData("/d0400000-0000-4000-8000-000000000301/cancellation")]
    [InlineData("/d0400000-0000-4000-8000-000000000301/rejection")]
    public async Task A_customer_refund_cash_use_unavailable_answers_503_with_its_code_in_the_real_body(string suffix)
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IManualBankPaymentService>();
            services.AddScoped<IManualBankPaymentService, UnavailableService>();
            services.RemoveAll<IManualBankPaymentClosureServiceV1>();
            services.AddScoped<IManualBankPaymentClosureServiceV1, UnavailableService>();
        }));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", TestUsers.GroupAdmin);
        client.DefaultRequestHeaders.Add("X-Company-Id", TestCompanyIds.CompanyA.ToString("D"));
        client.DefaultRequestHeaders.Add("Idempotency-Key", "SENTETIK-refund-unavailable");
        var correlation = Guid.NewGuid().ToString("N");
        client.DefaultRequestHeaders.Add("X-Correlation-Id", correlation);
        var body = suffix.Length == 0
            ? "{\"paymentId\":null,\"expectedVersion\":null,\"preparation\":{\"partyId\":\"d0400000-0000-4000-8000-000000000302\",\"companyAccountId\":\"d0400000-0000-4000-8000-000000000303\",\"treasuryAccountId\":\"d0400000-0000-4000-8000-000000000304\",\"money\":{\"amount\":\"1.00\",\"currencyId\":\"d0400000-0000-4000-8000-000000000305\"},\"profile\":{\"profileId\":\"d0400000-0000-4000-8000-000000000306\",\"version\":\"1\"},\"occurredOn\":\"2026-12-23\",\"valueOn\":null,\"bankReference\":null,\"description\":\"SENTETIK\",\"purpose\":\"CustomerAdvanceRefund\"},\"linkedDocument\":null}"
            : suffix.EndsWith("approval", StringComparison.Ordinal)
                ? "{\"paymentId\":\"d0400000-0000-4000-8000-000000000301\",\"expectedVersion\":\"1\"}"
                : suffix.EndsWith("record", StringComparison.Ordinal)
                    ? "{\"paymentId\":\"d0400000-0000-4000-8000-000000000301\",\"expectedVersion\":\"2\",\"bankResultConfirmed\":true}"
                    : "{\"paymentId\":\"d0400000-0000-4000-8000-000000000301\",\"expectedVersion\":\"2\",\"reason\":\"SENTETIK\"}";

        using var answer = await client.PostAsync("/api/v1/finance/manual-bank-payments" + suffix,
            new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Equal("application/problem+json", answer.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        Assert.Equal(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable, problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(503, problem.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.RootElement.GetProperty("correlationId").GetString()));
    }

    private sealed class UnavailableService : IManualBankPaymentService, IManualBankPaymentClosureServiceV1
    {
        public Task<ManualBankPaymentCommandResult> CancelAsync(FinanceContext context, CommandMetadata metadata,
            CancelManualBankPaymentRequest request, CancellationToken cancellationToken) => Task.FromResult(Refused(context));

        public Task<ManualBankPaymentCommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata,
            RejectManualBankPaymentRequest request, CancellationToken cancellationToken) => Task.FromResult(Refused(context));

        private static ManualBankPaymentCommandResult Refused(FinanceContext context) => new(CommandOutcome.Unavailable, null, false,
            context.CorrelationId, [new ValidationIssue("money.amount", FinanceCustomerRefundProblemCodesV1.CashUseUnavailable)]);

        public Task<ManualBankPaymentCommandResult> DraftSaveAsync(FinanceContext context, CommandMetadata metadata,
            ManualBankPaymentDraftSaveRequest request, CancellationToken cancellationToken) => Task.FromResult(Refused(context));

        public Task<ManualBankPaymentCommandResult> ApproveAsync(FinanceContext context, CommandMetadata metadata,
            ApproveManualBankPaymentRequest request, CancellationToken cancellationToken) => Task.FromResult(Refused(context));

        public Task<ManualBankPaymentCommandResult> RecordAsync(FinanceContext context, CommandMetadata metadata,
            RecordManualBankPaymentRequest request, CancellationToken cancellationToken) => Task.FromResult(Refused(context));

        public Task<ReadResult<ManualBankPaymentPage>> ListAuthorizedAsync(FinanceContext context, string? cursor,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ReadResult<ManualBankPaymentView>> DetailAuthorizedAsync(FinanceContext context, Guid paymentId,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

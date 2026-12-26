using GoymenERP.Api.Shell;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SalesCustomerReturnFinanceRefusalSourceTests
{
    private static readonly Guid Company = Guid.Parse("5e000000-0000-4000-8000-000000000001");
    private static readonly Guid Return = Guid.Parse("5e000000-0000-4000-8000-000000000002");
    private static readonly DateTimeOffset At = new(2027, 1, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Finances_record_reaches_Sales_unchanged_and_nothing_known_stays_null()
    {
        Assert.Null(await Read(null));
        Assert.Equal(new SalesCustomerReturnFinanceRefusalReadV1(Company, Return, SalesCustomerReturnFinanceStateV1.Accepted, null),
            await Read(new(Company, Return, FinanceCustomerReturnStandingV1.Accepted, null)));
        foreach (var (from, to) in new[]
                 {
                     (FinanceCustomerReturnRefusalPermanenceV1.Permanent, SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent),
                     (FinanceCustomerReturnRefusalPermanenceV1.Temporary, SalesCustomerReturnFinanceRefusalPermanenceV1.Temporary),
                 })
        {
            var refusal = Refusal("3") with { Permanence = from };
            Assert.Equal(new SalesCustomerReturnFinanceRefusalReadV1(Company, Return, SalesCustomerReturnFinanceStateV1.Refused,
                    new(refusal.RefusalId, refusal.Code, to, At, 3, null)),
                await Read(new(Company, Return, FinanceCustomerReturnStandingV1.Refused, refusal)));
        }
    }

    [Fact]
    public async Task An_answer_that_cannot_be_read_safely_throws_and_is_never_taken_for_no_refusal()
    {
        FinanceCustomerReturnStandingAnswerV1[] answers =
        [
            new(Return, Return, FinanceCustomerReturnStandingV1.Accepted, null),
            new(Company, Company, FinanceCustomerReturnStandingV1.Accepted, null),
            new(Company, Return, FinanceCustomerReturnStandingV1.Refused, null),
            new(Company, Return, FinanceCustomerReturnStandingV1.Accepted, Refusal("3")),
            new(Company, Return, FinanceCustomerReturnStandingV1.Refused, Refusal("x")),
            new(Company, Return, FinanceCustomerReturnStandingV1.Refused, Refusal("0")),
            new(Company, Return, FinanceCustomerReturnStandingV1.Refused, Refusal("3") with { Permanence = 0 }),
        ];
        foreach (var answer in answers) await Assert.ThrowsAsync<InvalidOperationException>(() => Read(answer));
    }

    private static FinanceCustomerReturnRefusalV1 Refusal(string version) => new(Guid.Parse("5e000000-0000-4000-8000-000000000003"),
        "SENTETIK_code", FinanceCustomerReturnRefusalPermanenceV1.Temporary, At, version);

    private static Task<SalesCustomerReturnFinanceRefusalReadV1?> Read(FinanceCustomerReturnStandingAnswerV1? answer) =>
        new SalesCustomerReturnFinanceRefusalSourceV1(new Standing(answer)).ReadAsync(Company, Return);

    private sealed class Standing(FinanceCustomerReturnStandingAnswerV1? answer) : IFinanceCustomerReturnStandingReadPortV1
    {
        public Task<FinanceCustomerReturnStandingAnswerV1?> ReadAsync(Guid companyId, Guid customerReturnId,
            CancellationToken cancellationToken = default) => Task.FromResult(answer);
    }
}

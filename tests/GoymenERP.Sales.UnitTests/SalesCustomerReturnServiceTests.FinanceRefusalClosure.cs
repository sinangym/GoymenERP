using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using static GoymenERP.Sales.UnitTests.SalesCustomerReturnFixtures;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// KT-16 / YOL-D153 over SYNTHETIC owners: an approved return Finance refused for good is closed under <c>sales.returns.approve</c>
/// by a second person with a reason. Only a PERMANENT refusal of THIS version closes it; none, accepted, temporary or another version
/// is 409 (not recorded); Finance unbound or unreadable is 503 (not recorded). The read shows the closure, Finance's reading and the
/// physical arrival ("Unknown" while Logistics is not bound).
/// </summary>
public sealed partial class SalesCustomerReturnServiceTests
{
    private const string Closer = "SENTETIK-finance-closer";
    private static readonly Guid RefusalId = Guid.Parse("f1f1f1f1-f1f1-4f1f-8f1f-f1f1f1f1f1f1");

    private sealed class Refusals(Func<Guid, Guid, SalesCustomerReturnFinanceRefusalReadV1?> answer) : ISalesCustomerReturnFinanceRefusalSourceV1
    {
        public Func<Guid, Guid, SalesCustomerReturnFinanceRefusalReadV1?> Answer { get; set; } = answer;
        public int Reads { get; private set; }

        public Task<SalesCustomerReturnFinanceRefusalReadV1?> ReadAsync(Guid companyId, Guid salesCustomerReturnId,
            CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Answer(companyId, salesCustomerReturnId));
        }
    }

    private static SalesCustomerReturnFinanceRefusalReadV1 Refused(Guid company, Guid id,
        SalesCustomerReturnFinanceRefusalPermanenceV1 permanence = SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent, long version = 3) =>
        new(company, id, SalesCustomerReturnFinanceStateV1.Refused,
            new SalesCustomerReturnFinanceRefusalFactV1(RefusalId, "finance_original_invoice_cancelled", permanence, Now, version, "Orijinal fatura iptal"));

    [Fact]
    public async Task KT16_a_permanent_refusal_of_this_version_closes_the_approved_return_once_by_a_second_person()
    {
        var (service, store, _, authority) = Build(Closer);
        store.Stored = ApprovedReturn();
        var refusals = new Refusals((company, id) => Refused(company, id));
        service.WithFinanceRefusals(refusals);

        var result = await service.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", "Finans orijinal faturayı iptal etti"), Metadata);

        Assert.Equal(("FinanceRefusedClosed", "4"), (result.CustomerReturn.State, result.CustomerReturn.Version));
        Assert.Equal(SalesPermissionManifestV1.ReturnsApprove, authority.Asked[0]);
        Assert.Equal((Closer, RefusalId, "finance_original_invoice_cancelled"),
            (store.Stored!.Facts.FinanceClosedBy, store.Stored.Facts.FinanceRefusalId, store.Stored.Facts.FinanceRefusalCode));
        Assert.Equal(1, refusals.Reads);

        var view = await service.GetCustomerReturnFinanceClosureAsync(ReturnId);
        Assert.Equal(("FinanceRefusedClosed", "RefusedPermanent", "Unknown", "Finans orijinal faturayı iptal etti"),
            (view.State, view.FinanceReading, view.PhysicalReceipt, view.Closure!.Reason));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("accepted")]
    [InlineData("temporary")]
    [InlineData("other-version")]
    public async Task KT16_without_a_permanent_refusal_of_this_version_the_return_stays_approved_and_the_answer_is_409_not_recorded(string answer)
    {
        var (service, store, _, _) = Build(Closer);
        store.Stored = ApprovedReturn();
        service.WithFinanceRefusals(new Refusals((company, id) => answer switch
        {
            "none" => null,
            "accepted" => new(company, id, SalesCustomerReturnFinanceStateV1.Accepted, null),
            "temporary" => Refused(company, id, SalesCustomerReturnFinanceRefusalPermanenceV1.Temporary),
            _ => Refused(company, id, version: 2),
        }));

        var refused = await Refused(() => service.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", "neden"), Metadata));

        Assert.Equal((409, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalNotPermanent), (refused.Status, refused.Code));
        Assert.Equal(SalesCustomerReturnState.Approved, store.Stored!.State);
        Assert.Empty(store.Refusals);
    }

    [Fact]
    public async Task KT16_finance_unbound_or_unreadable_is_503_and_the_second_person_and_reason_rules_come_first()
    {
        var (service, store, _, _) = Build(Closer);
        store.Stored = ApprovedReturn();
        var unbound = await Refused(() => service.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", "neden"), Metadata));
        Assert.Equal((503, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalUnavailable), (unbound.Status, unbound.Code));

        var refusals = new Refusals((company, id) => Refused(Guid.NewGuid(), id));
        service.WithFinanceRefusals(refusals);
        var foreign = await Refused(() => service.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", "neden"), Metadata));
        Assert.Equal((503, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalUnavailable), (foreign.Status, foreign.Code));
        refusals.Answer = (_, _) => throw new InvalidOperationException("SENTETIK Finance down");
        var failing = await Refused(() => service.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", "neden"), Metadata));
        Assert.Equal(503, failing.Status);
        Assert.Equal(SalesCustomerReturnState.Approved, store.Stored!.State);

        // The approver never closes (recorded 409) and a blank reason is 422 — both before Finance is asked.
        refusals.Answer = (company, id) => Refused(company, id);
        var reads = refusals.Reads;
        var (approverService, approverStore, _, _) = Build(Approver);
        approverStore.Stored = ApprovedReturn();
        approverService.WithFinanceRefusals(refusals);
        var self = await Refused(() => approverService.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", "neden"), Metadata));
        Assert.Equal((409, SalesCustomerReturnProblemCodesV1.SelfApproval), (self.Status, self.Code));
        Assert.Equal(SalesCustomerReturnCommands.CloseAfterFinanceRefusalV1, Assert.Single(approverStore.Refusals).Command);
        var blank = await Refused(() => service.CloseCustomerReturnAfterFinanceRefusalAsync(ReturnId,
            new SalesDraftStateCommandRequest("3", " "), Metadata));
        Assert.Equal(422, blank.Status);
        Assert.Equal(("reason", SalesRuleCodes.CustomerReturnFinanceClosureReasonRequired), (blank.Errors![0].Field, blank.Errors[0].Code));
        Assert.Equal(reads, refusals.Reads);
    }
}

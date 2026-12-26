using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D33): the decision facts the Finance follow-up sources read, on SYNTHETIC rows. A decision needs its
/// stored decider and time; a pending record carries none; anything else breaks the owner's invariants and answers null
/// (Unavailable), never an invented decision.
/// </summary>
public sealed class FinanceWorkInboxFollowUpFactsTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly DateTimeOffset Since = new(2026, 11, 20, 9, 0, 0, TimeSpan.FromHours(3));

    [Fact]
    public void A_status_fact_needs_the_stored_decider_and_time_and_a_pending_record_carries_neither()
    {
        var id = Guid.NewGuid();
        Assert.Equal(WorkInboxDecisionFactV1.Pending(Company, id, Since.ToUniversalTime()),
            FinanceWorkInboxRead.StatusFact(Company, id, Since, true, null, null, null));
        Assert.Equal(WorkInboxDecisionFactV1.Decided(Company, id, Since.ToUniversalTime(), Since.AddHours(1).ToUniversalTime(),
                WorkInboxDecisionsV1.Rejected),
            FinanceWorkInboxRead.StatusFact(Company, id, Since, false, WorkInboxDecisionsV1.Rejected, "SENTETIK-checker", Since.AddHours(1)));
        Assert.Null(FinanceWorkInboxRead.StatusFact(Company, id, Since, true, null, "SENTETIK-checker", null));
        Assert.Null(FinanceWorkInboxRead.StatusFact(Company, id, Since, false, WorkInboxDecisionsV1.Approved, null, Since.AddHours(1)));
        Assert.Null(FinanceWorkInboxRead.StatusFact(Company, id, Since, false, WorkInboxDecisionsV1.Approved, "SENTETIK-checker", null));
        Assert.Null(FinanceWorkInboxRead.StatusFact(Company, id, Since, false, null, "SENTETIK-checker", Since));
        Assert.Null(FinanceWorkInboxRead.StatusFact(Guid.Empty, id, Since, true, null, null, null));
    }

    [Fact]
    public void An_official_sales_invoice_with_two_outcomes_or_a_status_without_its_actor_is_unavailable()
    {
        var invoice = new FinanceOfficialSalesInvoiceRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Status = (int)FinanceOfficialSalesInvoiceStatusV1.Approved,
            RecordedBy = "SENTETIK-maker", RecordedAtUtc = Since, ApprovedBy = "SENTETIK-checker", ApprovedAtUtc = Since.AddHours(1),
            OfficialNo = "SENTETIK-1", Ettn = Guid.NewGuid().ToString("D"), CorrelationId = "SENTETIK", PdfSha256 = new string('a', 64),
            PayableAmountText = "1", PayableFunctionalAmountText = "1", TaxBaseFunctionalAmountText = "1",
            VatFunctionalAmountText = "0", WithholdingFunctionalAmountText = "0",
        };
        Assert.Equal(WorkInboxDecisionsV1.Approved, FinanceOfficialSalesInvoiceWorkInboxSourceV1.DecisionFact(invoice)!.Decision);
        invoice.RejectedBy = "SENTETIK-other";
        Assert.Null(FinanceOfficialSalesInvoiceWorkInboxSourceV1.DecisionFact(invoice));
        invoice.RejectedBy = null;
        invoice.ApprovedAtUtc = null;
        Assert.Null(FinanceOfficialSalesInvoiceWorkInboxSourceV1.DecisionFact(invoice));
        invoice.Status = (int)FinanceOfficialSalesInvoiceStatusV1.PendingApproval;
        invoice.ApprovedBy = null;
        Assert.True(FinanceOfficialSalesInvoiceWorkInboxSourceV1.DecisionFact(invoice)!.StillPending);
    }

    [Fact]
    public void A_cash_exchange_proposal_answers_its_own_decision_and_ended_when_another_approval_settled_its_transfer()
    {
        var transfer = Guid.NewGuid();
        var proposal = new CashExchangeBookValueProposalRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, TransferId = transfer, PreparedBy = "SENTETIK-maker", PreparedAtUtc = Since,
        };
        CashExchangeBookValueDecisionRow Decision(Guid proposalId, bool approved) => new()
        {
            CompanyId = Company, ProposalId = proposalId, TransferId = transfer, Approved = approved, PreparedBy = "SENTETIK-maker",
            DecidedBy = "SENTETIK-checker", DecidedAtUtc = Since.AddHours(2), Reason = approved ? null : "SENTETIK",
        };

        Assert.True(FinanceCashExchangeBookValueWorkInboxSourceV1.DecisionFact(proposal, [])!.StillPending);
        Assert.Equal(WorkInboxDecisionsV1.Rejected,
            FinanceCashExchangeBookValueWorkInboxSourceV1.DecisionFact(proposal, [Decision(proposal.Id, false)])!.Decision);
        Assert.Equal(WorkInboxDecisionFactV1.Ended(Company, proposal.Id, Since.ToUniversalTime()),
            FinanceCashExchangeBookValueWorkInboxSourceV1.DecisionFact(proposal, [Decision(Guid.NewGuid(), true)]));
        Assert.Null(FinanceCashExchangeBookValueWorkInboxSourceV1.DecisionFact(proposal,
            [Decision(proposal.Id, false), Decision(proposal.Id, true)]));
    }

    [Fact]
    public void An_expense_payment_approved_without_its_approver_or_an_approved_credit_limit_without_its_time_is_unavailable()
    {
        var payment = new ExpensePaymentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Status = ExpensePaymentStatuses.Approved, PreparedBy = "SENTETIK-maker",
            PreparedAtUtc = Since, ApprovedAtUtc = Since.AddHours(1),
        };
        Assert.Null(FinanceExpensePaymentWorkInboxSourceV1.DecisionFact(payment));
        var limit = new FinanceCreditLimitRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Status = FinanceCreditAccountService.Approved, ProposedBy = "SENTETIK-maker",
            ProposedAtUtc = Since, DecidedBy = "SENTETIK-checker", AmountText = "1", SourceJson = "{}",
        };
        Assert.Null(FinanceBankCreditLimitWorkInboxSourceV1.DecisionFact(limit));
    }
}

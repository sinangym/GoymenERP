using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1c (SINAN-CEVAP 7568133617 item 2): an invoice closed by an endorsed customer instrument's allocation is Settled
/// exactly when the endorsement still stands and its whole allocation aggregate reconciles; anything else is Unknown, and
/// a released (dishonoured) endorsement allocation no longer closes anything. SENTETIK.
/// </summary>
public sealed partial class FinanceSalesInvoiceSettlementTests
{
    [Fact]
    public void An_invoice_closed_by_an_endorsement_allocation_is_settled_only_while_the_endorsement_reconciles()
    {
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(EndorsedProof()).Status);
        // Partly closed by the endorsement: open, not unknown.
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, Project(EndorsedProof(allocated: "4", unallocated: "6",
            outstanding: "6")).Status);
    }

    [Theory]
    [InlineData("dishonoured")]
    [InlineData("released")]
    [InlineData("missing-state")]
    [InlineData("state-mismatch")]
    [InlineData("other-account")]
    [InlineData("other-currency")]
    [InlineData("missing-instrument")]
    public void An_endorsement_allocation_that_does_not_reconcile_never_settles(string fault)
    {
        var proof = EndorsedProof();
        switch (fault)
        {
            case "dishonoured": proof.EndorsedInstruments![0].Status = (int)CustomerInstrumentStatus.Bounced; break;
            case "released":
                // The allocation was reversed but the item still claims to be closed.
                proof.EndorsementAllocations![0].Status = FinanceAllocationStatuses.Released;
                break;
            case "missing-state": proof = proof with { EndorsementStates = [] }; break;
            case "state-mismatch": proof.EndorsementStates![0].UnallocatedAmountText = "1"; break;
            case "other-account": proof.EndorsedInstruments![0].CompanyAccountId = Guid.NewGuid(); break;
            case "other-currency": proof.EndorsementAllocations![0].CurrencyId = Guid.NewGuid(); break;
            case "missing-instrument": proof = proof with { EndorsedInstruments = [] }; break;
        }

        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(proof).Status);
    }

    private static FinanceSalesInvoiceSettlementReaderV1.Snapshot EndorsedProof(string allocated = "10",
        string unallocated = "0", string outstanding = "0")
    {
        // One installment of 10, no receipt allocation: the endorsement alone explains what is closed.
        var proof = Proof(outstanding);
        proof = proof with { Allocations = [], Sources = [], Events = [], States = [] };
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.Endorsed, PartyId = Party, CompanyAccountId = Account,
            CurrencyId = Currency, AmountText = "10", EndorseePartyId = Guid.NewGuid(), EndorseeCompanyAccountId = Guid.NewGuid(),
        };
        var allocation = new CustomerInstrumentAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument.Id, OpenItemId = proof.Items[0].Id,
            CurrencyId = Currency, AmountText = allocated, Status = FinanceAllocationStatuses.Active, Version = 1,
            Reason = "SENTETIK", EconomicDate = new DateOnly(2026, 11, 20), CreatedBy = "SENTETIK", CreatedAtUtc = Now,
        };
        var state = new CustomerInstrumentAllocationStateRow
        {
            CompanyId = Company, InstrumentId = instrument.Id, CurrencyId = Currency, OriginalAmountText = "10",
            UnallocatedAmountText = unallocated, Version = 1,
        };
        return proof with
        {
            EndorsementAllocations = [allocation],
            EndorsementStates = [state],
            EndorsedInstruments = [instrument],
        };
    }
}

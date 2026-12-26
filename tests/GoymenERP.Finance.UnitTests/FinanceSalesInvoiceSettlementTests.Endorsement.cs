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

    /// <summary>
    /// FNS-D276: a revoked verified settlement keeps its allocation (the used part is not reversed): the allocation still
    /// settles its item; the same Bounced instrument without its revocation step never reconciles (the theory below).
    /// </summary>
    [Fact]
    public void A_revoked_settlements_kept_allocation_still_settles_its_item()
    {
        var proof = EndorsedProof();
        var expected = Project(proof).Status;
        proof.EndorsedInstruments![0].Status = (int)CustomerInstrumentStatus.Bounced;
        proof = proof with { RevokedSettlements = [proof.EndorsedInstruments![0].Id] };
        Assert.NotEqual(FinanceSalesInvoiceSettlementStatusV1.Unknown, expected);
        Assert.Equal(expected, Project(proof).Status);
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

    [Fact]
    public void A_cross_currency_or_beneficiary_endorsement_allocation_settles_on_its_item_side_and_resolved_positions()
    {
        // P2-f1d item 1: a foreign instrument of 1 closed the TRY installment's 10 at rate 10 (FX-D item side).
        var foreign = Guid.NewGuid();
        var cross = EndorsedProof(allocated: "1", unallocated: "0", instrumentCurrency: foreign, face: "1");
        cross.EndorsementAllocations![0].ItemCurrencyId = Currency;
        cross.EndorsementAllocations[0].ItemAmountText = "10";
        cross.EndorsementAllocations[0].ExchangeRateText = "10";
        cross.EndorsementAllocations[0].RateDay = new DateOnly(2026, 11, 19);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(cross).Status);
        // An item side that does not explain the closed amount never settles.
        cross.EndorsementAllocations[0].ItemAmountText = "9";
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(cross).Status);

        // P2-f1d item 2: the beneficiary a balance transfer moved the credit AND the item to allocated it.
        var successorParty = Guid.NewGuid();
        var successorAccount = Guid.NewGuid();
        var moved = EndorsedProof();
        moved.EndorsementAllocations![0].AllocationPartyId = successorParty;
        moved.EndorsementAllocations[0].AllocationAccountId = successorAccount;
        FinancePartyBalanceAssignmentRow Assignment(int kind, Guid source) => new()
        {
            CompanyId = Company, Kind = kind, SourceId = source, OriginalPartyId = Party, OriginalAccountId = Account,
            CurrentPartyId = successorParty, CurrentAccountId = successorAccount, CurrencyId = Currency,
            AvailableAmountText = "0", LastTransferId = Guid.NewGuid(), Version = 2,
        };
        var withPositions = moved with
        {
            Assignments = [Assignment(FinanceBalanceAssignmentKinds.OpenItem, moved.Items[0].Id)],
            EndorsementAssignments = [Assignment(FinanceBalanceAssignmentKinds.Endorsement, moved.EndorsedInstruments![0].Id)],
        };
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, Project(withPositions).Status);
        // Without the endorsement credit's position the beneficiary is not proven: unknown, never settled.
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(withPositions with { EndorsementAssignments = [] }).Status);
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Unknown, Project(moved).Status);
    }

    private static FinanceSalesInvoiceSettlementReaderV1.Snapshot EndorsedProof(string allocated = "10",
        string unallocated = "0", string outstanding = "0", Guid? instrumentCurrency = null, string face = "10")
    {
        // One installment of 10, no receipt allocation: the endorsement alone explains what is closed.
        var proof = Proof(outstanding);
        proof = proof with { Allocations = [], Sources = [], Events = [], States = [] };
        var instrument = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, Version = 2, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.Endorsed, PartyId = Party, CompanyAccountId = Account,
            CurrencyId = instrumentCurrency ?? Currency, AmountText = face, EndorseePartyId = Guid.NewGuid(),
            EndorseeCompanyAccountId = Guid.NewGuid(),
        };
        var allocation = new CustomerInstrumentAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, InstrumentId = instrument.Id, OpenItemId = proof.Items[0].Id,
            CurrencyId = instrumentCurrency ?? Currency, AmountText = allocated, Status = FinanceAllocationStatuses.Active, Version = 1,
            Reason = "SENTETIK", EconomicDate = new DateOnly(2026, 11, 20), CreatedBy = "SENTETIK", CreatedAtUtc = Now,
        };
        var state = new CustomerInstrumentAllocationStateRow
        {
            CompanyId = Company, InstrumentId = instrument.Id, CurrencyId = instrumentCurrency ?? Currency, OriginalAmountText = face,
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

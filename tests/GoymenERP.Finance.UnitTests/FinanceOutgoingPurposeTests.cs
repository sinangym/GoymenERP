using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D166: the purpose of a given instrument is required and known; what each purpose puts in the advance.</summary>
public sealed class FinanceOutgoingPurposeTests
{
    private static GivenInstrumentIssueRequest Request(FinanceOutgoingPurposeV1? purpose) => new(GivenInstrumentKind.Cheque,
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SENTETIK-1", new DateOnly(2027, 1, 31), new DateOnly(2026, 12, 23),
        new MoneyText("100.00", Guid.NewGuid()), null, purpose);

    [Fact]
    public void A_given_instrument_without_a_purpose_or_with_an_unknown_one_is_refused_on_the_purpose_field()
    {
        Assert.Contains(GivenInstrumentRules.ValidateShape(Request(null)),
            x => x.Field == "purpose" && x.Code == FinanceOutgoingPurposeCodesV1.Required);
        Assert.Contains(GivenInstrumentRules.ValidateShape(Request((FinanceOutgoingPurposeV1)9)),
            x => x.Field == "purpose" && x.Code == FinanceOutgoingPurposeCodesV1.Invalid);
        Assert.DoesNotContain(GivenInstrumentRules.ValidateShape(Request(FinanceOutgoingPurposeV1.SupplierAdvance)),
            x => x.Field == "purpose");
    }

    [Theory]
    [InlineData(FinanceOutgoingPurposeV1.SupplierAdvance, "100.00", FinancePartyMovementPurposesV1.SupplierAdvance)]
    [InlineData(FinanceOutgoingPurposeV1.CustomerAdvanceRefund, "100.00", FinancePartyMovementPurposesV1.CustomerAdvanceRefund)]
    [InlineData(FinanceOutgoingPurposeV1.SupplierPayment, null, FinancePartyMovementPurposesV1.SupplierPayment)]
    public void Each_purpose_puts_its_part_in_the_advance_and_an_invoice_payment_without_an_invoice_is_unknown(
        FinanceOutgoingPurposeV1 purpose, string? advance, string eventPurpose)
    {
        Assert.Equal(advance, FinanceAdvanceAllocationOutboxV1.Outgoing(purpose, "100.00"));
        Assert.Equal(eventPurpose, FinanceAdvanceAllocationOutboxV1.OutgoingPurpose((int)purpose));
        Assert.Equal(FinancePartyMovementPurposesV1.Unspecified, FinanceAdvanceAllocationOutboxV1.OutgoingPurpose(null));
    }
}

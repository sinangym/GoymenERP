using System.Globalization;
using System.Numerics;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

internal sealed record FinanceAllocationMutation(
    string SourceUnallocated,
    string OpenItemOutstanding,
    int OpenItemStatus);

internal sealed record FinanceSourceReversalBarrier(
    string OriginalAmount,
    string UnallocatedAmount,
    long Version);

/// <summary>
/// Pure F-03 invariants. It performs arbitrary-precision decimal arithmetic over canonical text;
/// no CLR/database decimal range, floating point or rounding participates in an allocation.
/// </summary>
internal static class FinanceAllocationPolicy
{
    public static FinanceSourceReversalBarrier PrepareReversalBarrier(
        ReceiptDraftRow source,
        FinanceSourceAllocationStateRow? sourceState)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Stage != ReceiptStages.Recorded
            || !FinanceExactDecimalText.TryParsePositive(source.AmountText, out var sourceAmount))
        {
            throw Failure("sourceId", "finance_allocation_state_invalid");
        }

        if (sourceState is not null
            && (sourceState.CompanyId != source.CompanyId || sourceState.SourceId != source.Id
                || sourceState.CurrencyId != source.CurrencyId || sourceState.Version < 1
                || !FinanceExactDecimalText.Equal(sourceState.OriginalAmountText, source.AmountText)
                || !FinanceExactDecimalText.Equal(sourceState.UnallocatedAmountText, source.AmountText)))
        {
            throw Failure("sourceId", "finance_allocation_state_invalid");
        }

        return new FinanceSourceReversalBarrier(
            source.AmountText,
            sourceAmount.Subtract(sourceAmount).Text,
            sourceState is null ? 1 : checked(sourceState.Version + 1));
    }

    public static FinanceAllocationMutation Create(
        ReceiptDraftRow source,
        FinanceOpenItemRow openItem,
        FinanceSourceAllocationStateRow? sourceState,
        CreateFinanceAllocationRequest request,
        Guid? currentSourceAccountId = null,
        Guid? currentOpenItemAccountId = null,
        FinanceCrossCurrencyPlan? crossCurrency = null)
    {
        Preflight(source, openItem, sourceState, request, currentSourceAccountId, currentOpenItemAccountId);
        if (!CurrenciesMatch(source.CurrencyId, openItem.CurrencyId, crossCurrency))
        {
            throw Failure("request", "finance_allocation_reference_invalid");
        }

        return Apply(sourceState?.UnallocatedAmountText ?? source.AmountText, openItem.OutstandingAmountText,
            crossCurrency?.SourceAmount ?? request.Amount, crossCurrency?.ItemAmount ?? request.Amount, source.AmountText);
    }

    /// <summary>
    /// Every refusal of a receipt allocation that does not depend on the amount or the currency pair: identity, expected
    /// versions, reason, date, references, direction and stored state. FX-D runs it before the cross-currency plan reads
    /// a rate, so a stale or invalid request keeps its own code (k3-command-skeleton order).
    /// </summary>
    public static void Preflight(
        ReceiptDraftRow source,
        FinanceOpenItemRow openItem,
        FinanceSourceAllocationStateRow? sourceState,
        CreateFinanceAllocationRequest request,
        Guid? currentSourceAccountId = null,
        Guid? currentOpenItemAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(openItem);
        ArgumentNullException.ThrowIfNull(request);
        RequireIdentity(request.AllocationId, request.SourceId, request.OpenItemId);
        RequireVersion(request.ExpectedSourceVersion, source.Version);
        RequireVersion(request.ExpectedOpenItemVersion, openItem.Version);
        RequireReason(request.Reason);
        if (request.EconomicDate == default(DateOnly))
            throw new FinanceAllocationPolicyException("economicDate", "finance_allocation_economic_date_invalid");

        if (source.Id != request.SourceId || openItem.Id != request.OpenItemId
            || source.CompanyId != openItem.CompanyId
            || currentSourceAccountId.HasValue != currentOpenItemAccountId.HasValue
            || (currentSourceAccountId ?? source.CompanyAccountId) != (currentOpenItemAccountId ?? openItem.CompanyAccountId)
            || currentSourceAccountId == Guid.Empty || currentOpenItemAccountId == Guid.Empty
            || source.Stage != ReceiptStages.Recorded
            || openItem.Status != FinanceOpenItemStatuses.Open)
        {
            throw Failure("request", "finance_allocation_reference_invalid");
        }
        // MOD-15 / ALS-D42: a receipt (money in) closes only a receivable. Closing a payable with a receipt would be an
        // offset, which is its own approved Finance operation, never a side effect of an allocation.
        if (openItem.Direction != FinanceOpenItemDirectionCodes.Receivable)
        {
            throw Failure("openItemId", "finance_allocation_direction_mismatch");
        }

        if (sourceState is not null
            && (sourceState.CompanyId != source.CompanyId || sourceState.SourceId != source.Id
                || sourceState.CurrencyId != source.CurrencyId
                || !FinanceExactDecimalText.Equal(sourceState.OriginalAmountText, source.AmountText)))
        {
            throw Failure("sourceId", "finance_allocation_state_invalid");
        }
    }

    public static FinanceAllocationMutation Release(
        FinanceAllocationRow allocation,
        FinanceOpenItemRow openItem,
        FinanceSourceAllocationStateRow sourceState,
        ReleaseFinanceAllocationRequest request)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        ArgumentNullException.ThrowIfNull(openItem);
        ArgumentNullException.ThrowIfNull(sourceState);
        ArgumentNullException.ThrowIfNull(request);
        RequireIdentity(request.AllocationId);
        RequireVersion(request.ExpectedAllocationVersion, allocation.Version);
        RequireVersion(request.ExpectedOpenItemVersion, openItem.Version);
        RequireReason(request.Reason);
        if (request.EconomicDate == default(DateOnly)
            || (request.EconomicDate.HasValue && allocation.EconomicDate.HasValue
                && request.EconomicDate.Value < allocation.EconomicDate.Value))
            throw new FinanceAllocationPolicyException("economicDate", "finance_allocation_economic_date_invalid");

        if (allocation.Id != request.AllocationId
            || allocation.Status != FinanceAllocationStatuses.Active
            || allocation.CompanyId != openItem.CompanyId || allocation.CompanyId != sourceState.CompanyId
            || allocation.OpenItemId != openItem.Id || allocation.SourceId != sourceState.SourceId
            || FinanceAllocationSides.ItemCurrency(allocation) != openItem.CurrencyId
            || allocation.CurrencyId != sourceState.CurrencyId)
        {
            throw Failure("allocationId", "finance_allocation_state_invalid");
        }

        if (!FinanceExactDecimalText.TryParsePositive(allocation.AmountText, out var amount)
            || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var itemAmount)
            || !FinanceExactDecimalText.TryParseNonNegative(sourceState.UnallocatedAmountText, out var sourceAvailable)
            || !FinanceExactDecimalText.TryParseNonNegative(openItem.OutstandingAmountText, out var itemOutstanding)
            || !FinanceExactDecimalText.TryParsePositive(openItem.OriginalAmountText, out var itemOriginal))
        {
            throw Failure("amount", "finance_allocation_amount_invalid");
        }

        var sourceAfter = sourceAvailable.Add(amount);
        var itemAfter = itemOutstanding.Add(itemAmount);
        if (itemAfter.CompareTo(itemOriginal) > 0)
        {
            throw Failure("openItemId", "finance_open_item_balance_invalid");
        }

        return new FinanceAllocationMutation(
            sourceAfter.Text,
            itemAfter.Text,
            FinanceOpenItemStatuses.Open);
    }

    /// <summary>
    /// F3a / API-20 (DEC-FIN-006): a RECORDED manual bank payment (money out) applied to an open PAYABLE item of the
    /// same company, account and currency. A receivable with a payment would be an offset — its own approved Finance
    /// operation — so it is refused like a receipt on a payable. The arithmetic is the receipt allocation's.
    /// </summary>
    public static FinanceAllocationMutation CreatePayment(
        ManualBankPaymentRow payment,
        FinanceOpenItemRow openItem,
        FinancePaymentAllocationStateRow? paymentState,
        CreateFinancePaymentAllocationRequest request,
        Guid? currentPaymentAccountId = null,
        Guid? currentOpenItemAccountId = null,
        FinanceCrossCurrencyPlan? crossCurrency = null)
    {
        PreflightPayment(payment, openItem, paymentState, request, currentPaymentAccountId, currentOpenItemAccountId);
        if (!CurrenciesMatch(payment.CurrencyId, openItem.CurrencyId, crossCurrency))
        {
            throw Failure("request", "finance_allocation_reference_invalid");
        }

        return Apply(paymentState?.UnallocatedAmountText ?? payment.AmountText, openItem.OutstandingAmountText,
            crossCurrency?.SourceAmount ?? request.Amount, crossCurrency?.ItemAmount ?? request.Amount, payment.AmountText);
    }

    /// <summary>The payment allocation's refusals that depend on neither the amount nor the currency pair (see <see cref="Preflight"/>).</summary>
    public static void PreflightPayment(
        ManualBankPaymentRow payment,
        FinanceOpenItemRow openItem,
        FinancePaymentAllocationStateRow? paymentState,
        CreateFinancePaymentAllocationRequest request,
        Guid? currentPaymentAccountId = null,
        Guid? currentOpenItemAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(openItem);
        ArgumentNullException.ThrowIfNull(request);
        RequireIdentity(request.AllocationId, request.PaymentId, request.OpenItemId);
        RequireVersion(request.ExpectedPaymentVersion, payment.Version);
        RequireVersion(request.ExpectedOpenItemVersion, openItem.Version);
        RequireReason(request.Reason);
        if (request.EconomicDate == default(DateOnly))
            throw new FinanceAllocationPolicyException("economicDate", "finance_allocation_economic_date_invalid");

        if (payment.Id != request.PaymentId || openItem.Id != request.OpenItemId
            || payment.CompanyId != openItem.CompanyId
            || currentPaymentAccountId.HasValue != currentOpenItemAccountId.HasValue
            || (currentPaymentAccountId ?? payment.CompanyAccountId) != (currentOpenItemAccountId ?? openItem.CompanyAccountId)
            || currentPaymentAccountId == Guid.Empty || currentOpenItemAccountId == Guid.Empty
            || payment.Status != ManualBankPaymentStatuses.Recorded
            || openItem.Status != FinanceOpenItemStatuses.Open)
        {
            throw Failure("request", "finance_allocation_reference_invalid");
        }
        if (openItem.Direction != FinanceOpenItemDirectionCodes.Payable)
        {
            throw Failure("openItemId", "finance_allocation_direction_mismatch");
        }

        if (paymentState is not null
            && (paymentState.CompanyId != payment.CompanyId || paymentState.PaymentId != payment.Id
                || paymentState.CurrencyId != payment.CurrencyId
                || !FinanceExactDecimalText.Equal(paymentState.OriginalAmountText, payment.AmountText)))
        {
            throw Failure("paymentId", "finance_allocation_state_invalid");
        }
    }

    public static FinanceAllocationMutation ReleasePayment(
        FinancePaymentAllocationRow allocation,
        FinanceOpenItemRow openItem,
        FinancePaymentAllocationStateRow paymentState,
        ReleaseFinanceAllocationRequest request)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        ArgumentNullException.ThrowIfNull(openItem);
        ArgumentNullException.ThrowIfNull(paymentState);
        ArgumentNullException.ThrowIfNull(request);
        RequireIdentity(request.AllocationId);
        RequireVersion(request.ExpectedAllocationVersion, allocation.Version);
        RequireVersion(request.ExpectedOpenItemVersion, openItem.Version);
        RequireReason(request.Reason);
        if (request.EconomicDate == default(DateOnly)
            || (request.EconomicDate.HasValue && allocation.EconomicDate.HasValue
                && request.EconomicDate.Value < allocation.EconomicDate.Value))
            throw new FinanceAllocationPolicyException("economicDate", "finance_allocation_economic_date_invalid");

        if (allocation.Id != request.AllocationId
            || allocation.Status != FinanceAllocationStatuses.Active
            || allocation.CompanyId != openItem.CompanyId || allocation.CompanyId != paymentState.CompanyId
            || allocation.OpenItemId != openItem.Id || allocation.PaymentId != paymentState.PaymentId
            || FinanceAllocationSides.ItemCurrency(allocation) != openItem.CurrencyId
            || allocation.CurrencyId != paymentState.CurrencyId
            || openItem.Direction != FinanceOpenItemDirectionCodes.Payable
            || openItem.Status == FinanceOpenItemStatuses.Cancelled)
        {
            throw Failure("allocationId", "finance_allocation_state_invalid");
        }

        return Restore(allocation.AmountText, FinanceAllocationSides.ItemAmount(allocation),
            paymentState.UnallocatedAmountText, paymentState.OriginalAmountText,
            openItem.OutstandingAmountText, openItem.OriginalAmountText);
    }

    /// <summary>
    /// P2-f1c (SINAN-CEVAP 7568133617 item 2): an ENDORSED customer instrument allocated to an open RECEIVABLE item, like a
    /// receipt (the same arithmetic, scale rule and refusal codes). The instrument must be Endorsed or EndorsementSettled (a
    /// dishonoured one re-opened its receivable: nothing is allocatable), the item open and the date on or after the
    /// endorsement. P2-f1d (SINAN-CEVAP 7578572430): a TRY / foreign pair carries its FX-D <paramref name="crossCurrency"/>
    /// plan (item 1), and the instrument's and the item's account are the positions the allocating account holds - the
    /// instrument's own account, or the beneficiary a balance transfer moved the credit to (item 2).
    /// </summary>
    public static FinanceAllocationMutation CreateEndorsement(
        CustomerInstrumentRow instrument,
        FinanceOpenItemRow openItem,
        CustomerInstrumentAllocationStateRow? state,
        CreateCustomerInstrumentAllocationRequest request,
        DateOnly endorsedOn,
        Guid? currentSourceAccountId = null,
        Guid? currentOpenItemAccountId = null,
        FinanceCrossCurrencyPlan? crossCurrency = null)
    {
        PreflightEndorsement(instrument, openItem, state, request, endorsedOn, currentSourceAccountId, currentOpenItemAccountId);
        if (!CurrenciesMatch(instrument.CurrencyId, openItem.CurrencyId, crossCurrency))
        {
            throw Failure("request", "finance_allocation_reference_invalid");
        }

        return Apply(state?.UnallocatedAmountText ?? instrument.AmountText, openItem.OutstandingAmountText,
            crossCurrency?.SourceAmount ?? request.Amount, crossCurrency?.ItemAmount ?? request.Amount, instrument.AmountText);
    }

    /// <summary>P2-f2: the endorsement of an opening instrument whose customer was credited before the ERP is not a source.</summary>
    public const string OpeningInstrumentNotAllocatable = "finance_allocation_source_opening_instrument";

    /// <summary>
    /// The endorsement allocation's refusals that depend on neither the amount nor the currency pair (see
    /// <see cref="Preflight"/>); FX-D runs them before the cross-currency plan reads a rate.
    /// </summary>

    public static void PreflightEndorsement(
        CustomerInstrumentRow instrument,
        FinanceOpenItemRow openItem,
        CustomerInstrumentAllocationStateRow? state,
        CreateCustomerInstrumentAllocationRequest request,
        DateOnly endorsedOn,
        Guid? currentSourceAccountId = null,
        Guid? currentOpenItemAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentNullException.ThrowIfNull(openItem);
        ArgumentNullException.ThrowIfNull(request);
        RequireIdentity(request.AllocationId, request.InstrumentId, request.OpenItemId);
        RequireVersion(request.ExpectedInstrumentVersion, instrument.Version);
        RequireVersion(request.ExpectedOpenItemVersion, openItem.Version);
        RequireReason(request.Reason);
        if (instrument.Status is not ((int)CustomerInstrumentStatus.Endorsed or (int)CustomerInstrumentStatus.EndorsementSettled))
        {
            throw Failure("instrumentId", "finance_allocation_source_not_endorsed");
        }

        // P2-f2: an opening instrument whose receivable the opening closed (or that was endorsed before the opening) gave
        // the customer no credit in the ERP when endorsed, so there is nothing to allocate.
        if (CustomerInstrumentOpening.ClosedReceivable(instrument.OpeningStatus))
        {
            throw Failure("instrumentId", OpeningInstrumentNotAllocatable);
        }

        if (request.EconomicDate == default || request.EconomicDate < endorsedOn)
        {
            throw Failure("economicDate", "finance_allocation_economic_date_invalid");
        }

        // Without a beneficiary the instrument's own account and party allocate; with one, the positions the caller
        // selected (the same beneficiary on both sides) must name one account.
        var ownAccount = currentSourceAccountId is null && currentOpenItemAccountId is null;
        if (instrument.Id != request.InstrumentId || openItem.Id != request.OpenItemId
            || instrument.CompanyId != openItem.CompanyId
            || currentSourceAccountId.HasValue != currentOpenItemAccountId.HasValue
            || currentSourceAccountId == Guid.Empty || currentOpenItemAccountId == Guid.Empty
            || (ownAccount
                ? instrument.PartyId != openItem.PartyId || instrument.CompanyAccountId != openItem.CompanyAccountId
                : currentSourceAccountId != currentOpenItemAccountId)
            || openItem.Status != FinanceOpenItemStatuses.Open)
        {
            throw Failure("request", "finance_allocation_reference_invalid");
        }

        // MOD-15 / ALS-D42: like a receipt, the endorsement (customer credit) closes only a receivable.
        if (openItem.Direction != FinanceOpenItemDirectionCodes.Receivable)
        {
            throw Failure("openItemId", "finance_allocation_direction_mismatch");
        }

        if (state is not null
            && (state.CompanyId != instrument.CompanyId || state.InstrumentId != instrument.Id
                || state.CurrencyId != instrument.CurrencyId
                || !FinanceExactDecimalText.Equal(state.OriginalAmountText, instrument.AmountText)))
        {
            throw Failure("instrumentId", "finance_allocation_state_invalid");
        }
    }

    /// <summary>
    /// P2-f1c: the release of one active endorsement allocation (the command, the dishonour's reverse entry or the invoice
    /// cancellation): the amount returns to the instrument's unallocated amount and the item's outstanding amount.
    /// <paramref name="request"/> is null for a release the system makes in another command's save (no caller versions).
    /// </summary>
    public static FinanceAllocationMutation ReleaseEndorsement(
        CustomerInstrumentAllocationRow allocation,
        FinanceOpenItemRow openItem,
        CustomerInstrumentAllocationStateRow state,
        ReleaseCustomerInstrumentAllocationRequest? request,
        DateOnly releasedOn)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        ArgumentNullException.ThrowIfNull(openItem);
        ArgumentNullException.ThrowIfNull(state);
        if (request is not null)
        {
            RequireIdentity(request.AllocationId);
            RequireVersion(request.ExpectedAllocationVersion, allocation.Version);
            RequireVersion(request.ExpectedOpenItemVersion, openItem.Version);
            RequireReason(request.Reason);
            if (allocation.Id != request.AllocationId)
            {
                throw Failure("allocationId", "finance_allocation_state_invalid");
            }
        }

        if (releasedOn == default || releasedOn < allocation.EconomicDate)
        {
            throw Failure("economicDate", "finance_allocation_economic_date_invalid");
        }

        if (allocation.Status != FinanceAllocationStatuses.Active
            || allocation.CompanyId != openItem.CompanyId || allocation.CompanyId != state.CompanyId
            || allocation.OpenItemId != openItem.Id || allocation.InstrumentId != state.InstrumentId
            || FinanceAllocationSides.ItemCurrency(allocation) != openItem.CurrencyId
            || allocation.CurrencyId != state.CurrencyId
            || openItem.Direction != FinanceOpenItemDirectionCodes.Receivable
            || openItem.Status == FinanceOpenItemStatuses.Cancelled)
        {
            throw Failure("allocationId", "finance_allocation_state_invalid");
        }

        // P2-f1d: a cross-currency allocation returns each side in its own currency (the instrument's, the item's).
        return Restore(allocation.AmountText, FinanceAllocationSides.ItemAmount(allocation), state.UnallocatedAmountText,
            state.OriginalAmountText, openItem.OutstandingAmountText, openItem.OriginalAmountText);
    }

    /// <summary>
    /// FX-D (FNS-D159): the source side and the open item side of the allocation; the same text for a same-currency
    /// allocation, each in its own currency for a cross-currency one.
    /// </summary>
    private static bool CurrenciesMatch(Guid sourceCurrencyId, Guid itemCurrencyId, FinanceCrossCurrencyPlan? crossCurrency) =>
        crossCurrency is null
            ? sourceCurrencyId == itemCurrencyId
            : sourceCurrencyId != itemCurrencyId && crossCurrency.ItemCurrencyId == itemCurrencyId;

    private static FinanceAllocationMutation Apply(
        string available, string outstanding, string requestedSource, string requestedItem, string sourceOriginal)
    {
        if (!FinanceExactDecimalText.TryParsePositive(requestedSource, out var sourceAmount)
            || !FinanceExactDecimalText.TryParsePositive(requestedItem, out var itemAmount)
            || !FinanceExactDecimalText.TryParseNonNegative(available, out var sourceAvailable)
            || !FinanceExactDecimalText.TryParseNonNegative(outstanding, out var itemOutstanding))
        {
            throw Failure("amount", "finance_allocation_amount_invalid");
        }
        if (sourceAmount.CompareTo(sourceAvailable) > 0)
        {
            throw Failure("amount", "finance_allocation_exceeds_source");
        }
        if (itemAmount.CompareTo(itemOutstanding) > 0)
        {
            throw Failure("amount", "finance_allocation_exceeds_open_item");
        }
        RequireScaleWithinBalances(sourceAmount, itemAmount, sourceOriginal, itemOutstanding);

        var sourceAfter = sourceAvailable.Subtract(sourceAmount);
        var itemAfter = itemOutstanding.Subtract(itemAmount);
        return new FinanceAllocationMutation(
            sourceAfter.Text,
            itemAfter.Text,
            itemAfter.IsZero ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open);
    }

    /// <summary>
    /// FNS-D16 (Sinan 2026-11-11): the payment and receipt paths share one rule — an allocation amount never carries more
    /// decimal places than its source (payment/receipt) and, as an implementation detail, never more than the open item's
    /// outstanding text, so neither stored balance text grows in scale. The check follows the exceeds checks, so an
    /// amount that is too large keeps its more specific code.
    /// </summary>
    private static void RequireScaleWithinBalances(FinanceExactDecimalText sourceAmount,
        FinanceExactDecimalText itemAmount, string sourceOriginal, FinanceExactDecimalText itemOutstanding)
    {
        if (!FinanceExactDecimalText.TryParsePositive(sourceOriginal, out var source)
            || sourceAmount.Scale > source.Scale || itemAmount.Scale > itemOutstanding.Scale)
        {
            throw Failure("amount", "finance_allocation_amount_invalid");
        }
    }

    private static FinanceAllocationMutation Restore(string allocated, string allocatedItem,
        string sourceUnallocated, string sourceOriginal, string itemOutstanding, string itemOriginal)
    {
        if (!FinanceExactDecimalText.TryParsePositive(allocated, out var amount)
            || !FinanceExactDecimalText.TryParsePositive(allocatedItem, out var itemAmount)
            || !FinanceExactDecimalText.TryParseNonNegative(sourceUnallocated, out var sourceAvailable)
            || !FinanceExactDecimalText.TryParsePositive(sourceOriginal, out var sourceTotal)
            || !FinanceExactDecimalText.TryParseNonNegative(itemOutstanding, out var outstanding)
            || !FinanceExactDecimalText.TryParsePositive(itemOriginal, out var original))
        {
            throw Failure("amount", "finance_allocation_amount_invalid");
        }

        var sourceAfter = sourceAvailable.Add(amount);
        var itemAfter = outstanding.Add(itemAmount);
        if (sourceAfter.CompareTo(sourceTotal) > 0)
        {
            throw Failure("paymentId", "finance_allocation_state_invalid");
        }
        if (itemAfter.CompareTo(original) > 0)
        {
            throw Failure("openItemId", "finance_open_item_balance_invalid");
        }

        return new FinanceAllocationMutation(sourceAfter.Text, itemAfter.Text, FinanceOpenItemStatuses.Open);
    }

    private static void RequireIdentity(params Guid[] ids)
    {
        if (ids.Any(id => id == Guid.Empty))
        {
            throw Failure("identity", "identity_required");
        }
    }

    private static void RequireVersion(string value, long actual)
    {
        if (string.IsNullOrEmpty(value) || value.Any(character => !char.IsAsciiDigit(character))
            || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var expected)
            || expected <= 0 || expected != actual)
        {
            throw Failure("expectedVersion", "version_conflict");
        }
    }

    private static void RequireReason(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1000)
        {
            throw Failure("reason", "validation_failed");
        }
    }

    private static FinanceAllocationPolicyException Failure(string field, string code) => new(field, code);
}

internal sealed class FinanceAllocationPolicyException(string field, string code) : Exception(code)
{
    public string Field { get; } = field;
    public string Code { get; } = code;
}

internal readonly record struct FinanceExactDecimalText(BigInteger Unscaled, int Scale)
{
    public bool IsZero => Unscaled.IsZero;

    public string Text => Format(Unscaled, Scale);

    public int CompareTo(FinanceExactDecimalText other)
    {
        var scale = Math.Max(Scale, other.Scale);
        return Align(Unscaled, Scale, scale).CompareTo(Align(other.Unscaled, other.Scale, scale));
    }

    public FinanceExactDecimalText Add(FinanceExactDecimalText other)
    {
        var scale = Math.Max(Scale, other.Scale);
        return new FinanceExactDecimalText(
            Align(Unscaled, Scale, scale) + Align(other.Unscaled, other.Scale, scale), scale);
    }

    public FinanceExactDecimalText Subtract(FinanceExactDecimalText other)
    {
        var scale = Math.Max(Scale, other.Scale);
        var result = Align(Unscaled, Scale, scale) - Align(other.Unscaled, other.Scale, scale);
        if (result.Sign < 0)
        {
            throw new InvalidOperationException("Finance amount subtraction cannot become negative.");
        }
        return new FinanceExactDecimalText(result, scale);
    }

    public static bool Equal(string left, string right) =>
        TryParseNonNegative(left, out var a) && TryParseNonNegative(right, out var b) && a.CompareTo(b) == 0;

    public static bool TryParsePositive(string? value, out FinanceExactDecimalText parsed) =>
        TryParse(value, requirePositive: true, out parsed);

    public static bool TryParseNonNegative(string? value, out FinanceExactDecimalText parsed) =>
        TryParse(value, requirePositive: false, out parsed);

    private static bool TryParse(string? value, bool requirePositive, out FinanceExactDecimalText parsed)
    {
        parsed = default;
        if (string.IsNullOrEmpty(value) || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || value.Count(character => character == '.') > 1
            || value.Any(character => !char.IsAsciiDigit(character) && character != '.'))
        {
            return false;
        }

        var separator = value.IndexOf('.');
        if (separator == 0 || separator == value.Length - 1)
        {
            return false;
        }
        var scale = separator < 0 ? 0 : value.Length - separator - 1;
        var digits = separator < 0 ? value : value.Remove(separator, 1);
        if (!BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var unscaled)
            || unscaled.Sign < 0 || requirePositive && unscaled.IsZero)
        {
            return false;
        }
        parsed = new FinanceExactDecimalText(unscaled, scale);
        return true;
    }

    private static BigInteger Align(BigInteger value, int fromScale, int toScale) =>
        value * BigInteger.Pow(10, toScale - fromScale);

    private static string Format(BigInteger value, int scale)
    {
        var digits = value.ToString(CultureInfo.InvariantCulture);
        if (scale == 0)
        {
            return digits;
        }
        if (digits.Length <= scale)
        {
            digits = digits.PadLeft(scale + 1, '0');
        }
        return digits.Insert(digits.Length - scale, ".");
    }
}

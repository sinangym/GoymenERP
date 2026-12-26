using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// AG-078: what one instrument or offset movement asks of Accounting, before any account is known. The source
/// movement (kind, id, version) is the one source document, not its event: a movement published again under a new event id keeps its identity,
/// and every later version of the same instrument is a document of its own.
/// <paramref name="ReversesSourceId"/> names the source a counter voucher takes back. <paramref name="TreasuryAccountId"/> is the exact
/// cash or bank account of the treasury line; its mapping never falls back to another one.
/// </summary>
internal sealed record AccountingFinanceMovementVoucherPlanV1(
    string? WaitingReason,
    Guid SourceDocumentId,
    string SourceKind,
    Guid SourceId,
    string SourceVersion,
    DateOnly VoucherDate,
    string Purpose,
    IReadOnlyList<AccountingSourceDocumentPlannedLineV1> Lines,
    Guid? ReversesSourceId,
    Guid? TreasuryAccountId = null)
{
    internal const string DebitKey = "finance-debit";
    internal const string CreditKey = "finance-credit";
    internal const string TlPending = "finance_tl_pending";
    internal const string EmployeeAdvanceKey = "employee-advance";
    internal const string CashKey = "cash";
    internal const string BankKey = "bank";
    internal const string CardKey = "card";
    internal const string PartyKey = "party";
    internal const string CashReceiptPurpose = "party-cash-receipt";
    internal const string PaymentPurpose = "party-payment";
    private const string OffsetPurpose = "party-offset";
    private const string AllocationKind = AccountingSourceDocumentKindsV1.AdvanceAllocation;

    /// <summary>
    /// Two equal lines on the accounts the approved mapping will name; no side or account is chosen by status here. An instrument selects
    /// by its status step, so an unmapped step (also one Finance adds later) waits. Null for a bank receipt in TL: a
    /// person prepares it from Finance's own record, so one receipt has one path. One without a TL amount, and a reversal, are held to be seen.
    /// </summary>
    internal static AccountingFinanceMovementVoucherPlanV1? From(AccountingFinancePartyMovementEventV1 movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        if (movement.SourceKind is "receipt" or "payment") return Treasury(movement);
        // An offset with an advance on one side is booked by its allocation event, so it is never booked twice.
        if (AccountingAdvanceVoucherRulesV1.IsBookedByAllocation(movement.AdvanceSide)) return null;
        var reversal = movement.SourceKind == "party-offset-reversal";
        if (!reversal && movement.SourceKind is not ("customer-instrument" or "given-instrument" or OffsetPurpose))
        {
            return null;
        }

        if (movement.SourceKind is "customer-instrument" or "given-instrument" && string.IsNullOrWhiteSpace(movement.Instrument?.ToStatus))
        {
            throw new OutboxPermanentFailureException("invalid_payload", "Çek/senet hareketi yeni durumunu taşımalıdır.");
        }

        // Without an exact TL amount there are no lines at all; a foreign amount is never booked as TL.
        var posted = AccountingSourceDocumentAmountsV1.TryParse(movement.PostableTlAmount, out var amount) && amount > 0m;
        var step = movement.Instrument is { } instrument ? Step(instrument.FromStatus, instrument.ToStatus!) : null;
        return new(posted ? null : TlPending, DocumentId(movement.SourceKind!, movement.SourceId, movement.SourceVersion!),
            movement.SourceKind!, movement.SourceId, movement.SourceVersion!,
            movement.EconomicDay, reversal ? OffsetPurpose : movement.SourceKind!,
            posted ? NamedLines(amount, step, reversal) : [],
            movement.ReversesSourceId);
    }

    private static AccountingSourceDocumentPlannedLineV1[] NamedLines(decimal amount, string? step, bool reversal) =>
    [
        new(DebitKey, reversal ? AccountingSourceDocumentSidesV1.Credit : AccountingSourceDocumentSidesV1.Debit, amount, null, null, step, null, null),
        new(CreditKey, reversal ? AccountingSourceDocumentSidesV1.Debit : AccountingSourceDocumentSidesV1.Credit, amount, null, null, step, null, null),
    ];

    private static AccountingSourceDocumentPlannedLineV1[] TreasuryLines(decimal amount, bool receipt, bool cash, bool reversal)
    {
        var treasurySide = receipt != reversal ? AccountingSourceDocumentSidesV1.Debit : AccountingSourceDocumentSidesV1.Credit;
        var partySide = treasurySide == AccountingSourceDocumentSidesV1.Debit ? AccountingSourceDocumentSidesV1.Credit : AccountingSourceDocumentSidesV1.Debit;
        return [new(cash ? CashKey : BankKey, treasurySide, amount, null, null, null, null, null),
            new(PartyKey, partySide, amount, null, null, null, null, null)];
    }

    /// <summary>The lines of an admitted offer, from the same rule as its event; the offer itself carries no side.</summary>
    internal static IReadOnlyList<AccountingSourceDocumentPlannedLineV1> OfferLines(string documentKind, AccountingFinanceDocumentV1 finance, decimal amount,
        decimal advance = 0m) =>
        documentKind == AllocationKind ? AllocationLines(finance.Step, amount)
        : documentKind == EmployeeAdvanceKey ? AdvanceLines(amount, finance.Step == AccountingEmployeeAdvanceMovementEventV1.Payment, finance.TreasuryKind!,
            finance.RefundedReceivableOf is not null)
        : documentKind is CashReceiptPurpose or PaymentPurpose
            ? AdvancePart(TreasuryLines(amount, documentKind == CashReceiptPurpose, finance.TreasuryKind == CashKey, reversal: false),
                AccountingAdvanceVoucherRulesV1.AdvanceKey(finance.PaymentPurpose), advance)
            : NamedLines(amount, finance.Step, reversal: false);

    /// <summary>The party line gives the advance part to the advance account; a wholly advance amount leaves no party line.</summary>
    private static AccountingSourceDocumentPlannedLineV1[] AdvancePart(AccountingSourceDocumentPlannedLineV1[] lines, string advanceKey, decimal advance)
    {
        if (advance == 0m) return lines;
        var party = lines[^1];
        var split = party with { MappingKey = advanceKey, Amount = advance };
        return advance == party.Amount ? [.. lines[..^1], split] : [.. lines[..^1], party with { Amount = party.Amount - advance }, split];
    }

    private static AccountingSourceDocumentPlannedLineV1[] AllocationLines(string? step, decimal amount)
    {
        var (debit, credit) = AccountingAdvanceVoucherRulesV1.AllocationKeys(step) ?? throw new ArgumentOutOfRangeException(nameof(step));
        return [new(debit, AccountingSourceDocumentSidesV1.Debit, amount, null, null, null, null, null),
            new(credit, AccountingSourceDocumentSidesV1.Credit, amount, null, null, null, null, null)];
    }

    private static AccountingSourceDocumentPlannedLineV1[] AdvanceLines(decimal amount, bool advanceGrows, string treasuryKey, bool closesReceivable)
    {
        var (advance, treasury) = advanceGrows ? (AccountingSourceDocumentSidesV1.Debit, AccountingSourceDocumentSidesV1.Credit)
            : (AccountingSourceDocumentSidesV1.Credit, AccountingSourceDocumentSidesV1.Debit);
        return [new(closesReceivable ? Inbox.AccountingRejectedExpenseReceivableV1.ReceivableKey : EmployeeAdvanceKey, advance, amount, null, null, null, null, null),
            new(treasuryKey, treasury, amount, null, null, null, null, null)];
    }

    /// <summary>
    /// Cash and bank grow on the debit side; the party takes the other side. A reversal mirrors its movement on its own day.
    /// </summary>
    private static AccountingFinanceMovementVoucherPlanV1? Treasury(AccountingFinancePartyMovementEventV1 movement)
    {
        if (movement.Treasury is not { Kind: "Cash" or "Bank" } treasury || treasury.AccountId == Guid.Empty)
        {
            throw new OutboxPermanentFailureException("invalid_payload", "Tahsilat ve ödeme hareketi kasa ya da banka hesabını taşımalıdır.");
        }

        var receipt = movement.SourceKind == "receipt";
        var bankReceipt = receipt && treasury.Kind == "Bank";
        // One with a known advance part or another purpose is held here, because the person's path would credit all of it to the customer.
        // One without a TL amount is held too: the person's path cannot book it, so nobody would see it waiting.
        var posted = AccountingSourceDocumentAmountsV1.TryParse(movement.PostableTlAmount, out var amount) && amount > 0m;
        if (bankReceipt && posted && movement.ReversesSourceId is null
            && AccountingAdvanceVoucherRulesV1.IsPersonsBankReceipt(movement.Purpose, movement.AdvanceAmount))
        {
            return null;
        }

        var purpose = bankReceipt ? AccountingSourceDocumentKindsV1.PartyBankReceipt : receipt ? CashReceiptPurpose : PaymentPurpose;
        return new(posted ? null : TlPending, DocumentId(purpose, movement.SourceId, movement.SourceVersion!), movement.SourceKind!,
            movement.SourceId, movement.SourceVersion!, movement.EconomicDay, purpose,
            posted ? TreasuryLines(amount, receipt, treasury.Kind == "Cash", movement.ReversesSourceId.HasValue) : [],
            movement.ReversesSourceId, treasury.AccountId);
    }

    internal static string TreasuryKeyOf(AccountingEmployeeAdvanceMovementV1 movement) =>
        movement.SourceKind == AccountingEmployeeAdvanceMovementEventV1.Bank ? BankKey : CashKey;

    /// <summary>
    /// A payment debits the employee advance (or, on a refund, the receivable of a rejected payment) and credits cash or bank, a refund the opposite; a rejection mirrors the movement it takes back on its
    /// own day. The accounts come from the approved mapping. An advance in another currency has no TL amount here and waits.
    /// </summary>
    internal static AccountingFinanceMovementVoucherPlanV1 From(AccountingEmployeeAdvanceMovementEventV1 advance, Guid functionalCurrencyId)
    {
        ArgumentNullException.ThrowIfNull(advance);
        var movement = advance.Movement!;
        var posted = AccountingSourceDocumentAmountsV1.TryParse(movement.Amount, out var amount) && amount > 0m
            && movement.CurrencyId == functionalCurrencyId;
        var rejected = movement.ReversalOn is not null;
        var version = movement.Version.ToString(CultureInfo.InvariantCulture);
        return new(posted ? null : TlPending, DocumentId(EmployeeAdvanceKey, movement.Id, version), EmployeeAdvanceKey, movement.Id, version,
            movement.ReversalOn ?? movement.OccurredOn,
            EmployeeAdvanceKey,
            posted ? AdvanceLines(amount, movement.Kind == AccountingEmployeeAdvanceMovementEventV1.Payment != rejected,
                TreasuryKeyOf(movement), advance.ClosedReceivableOf is not null) : [],
            rejected ? movement.Id : null, movement.TreasuryAccountId);
    }

    /// <summary>A version is a number, so "2" and "02" are one movement.</summary>
    internal static Guid DocumentId(string sourceKind, Guid sourceId, string sourceVersion)
    {
        var version = long.Parse(sourceVersion, NumberStyles.None, CultureInfo.InvariantCulture);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"goymenerp.accounting.finance-movement.v1|{sourceKind}|{sourceId:N}|{version}")))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>The mapping selector of one status step; the first movement of an instrument starts from <c>New</c>.</summary>
    internal static string Step(string? fromStatus, string toStatus) => $"{fromStatus ?? "New"}-{toStatus}";
}

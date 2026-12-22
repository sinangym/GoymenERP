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

    /// <summary>
    /// Two equal lines on the accounts the approved mapping will name; no side or account is chosen by status here. An instrument selects
    /// by its status step, so an unmapped step (also one Finance adds later) waits. Null for a bank receipt: a
    /// person prepares it from Finance's own record, so one receipt has one path. Its reversal is held for the accountant to see.
    /// </summary>
    internal static AccountingFinanceMovementVoucherPlanV1? From(AccountingFinancePartyMovementEventV1 movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        if (movement.SourceKind is "receipt" or "payment") return Treasury(movement);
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
    internal static IReadOnlyList<AccountingSourceDocumentPlannedLineV1> OfferLines(string documentKind, AccountingFinanceDocumentV1 finance, decimal amount) =>
        documentKind is CashReceiptPurpose or PaymentPurpose
            ? TreasuryLines(amount, documentKind == CashReceiptPurpose, finance.TreasuryKind == CashKey, reversal: false)
            : NamedLines(amount, finance.Step, reversal: false);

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
        if (bankReceipt && movement.ReversesSourceId is null)
        {
            return null;
        }

        var posted = AccountingSourceDocumentAmountsV1.TryParse(movement.PostableTlAmount, out var amount) && amount > 0m;
        var purpose = bankReceipt ? AccountingSourceDocumentKindsV1.PartyBankReceipt : receipt ? CashReceiptPurpose : PaymentPurpose;
        return new(posted ? null : TlPending, DocumentId(purpose, movement.SourceId, movement.SourceVersion!), movement.SourceKind!,
            movement.SourceId, movement.SourceVersion!, movement.EconomicDay, purpose,
            posted ? TreasuryLines(amount, receipt, treasury.Kind == "Cash", movement.ReversesSourceId.HasValue) : [],
            movement.ReversesSourceId, treasury.AccountId);
    }

    /// <summary>
    /// A payment debits the employee advance and credits cash, a refund the opposite; a rejection mirrors the movement it takes back on its
    /// own day. The accounts come from the approved mapping. An advance in another currency has no TL amount here and waits.
    /// </summary>
    internal static AccountingFinanceMovementVoucherPlanV1 From(AccountingEmployeeAdvanceMovementEventV1 advance, Guid functionalCurrencyId)
    {
        ArgumentNullException.ThrowIfNull(advance);
        var movement = advance.Movement!;
        var posted = movement.CurrencyId == functionalCurrencyId & AccountingSourceDocumentAmountsV1.TryParse(movement.Amount, out var amount);
        var rejected = movement.ReversalOn is not null;
        var advanceSide = movement.Kind == AccountingEmployeeAdvanceMovementEventV1.Payment != rejected
            ? AccountingSourceDocumentSidesV1.Debit
            : AccountingSourceDocumentSidesV1.Credit;
        var cashSide = advanceSide == AccountingSourceDocumentSidesV1.Debit
            ? AccountingSourceDocumentSidesV1.Credit
            : AccountingSourceDocumentSidesV1.Debit;
        var version = movement.Version.ToString(CultureInfo.InvariantCulture);
        return new(posted ? null : TlPending, DocumentId(EmployeeAdvanceKey, movement.Id, version), EmployeeAdvanceKey, movement.Id, version,
            movement.ReversalOn ?? movement.OccurredOn,
            EmployeeAdvanceKey,
            posted ? [new(EmployeeAdvanceKey, advanceSide, amount, null, null, null, null, null), new(CashKey, cashSide, amount, null, null, null, null, null)] : [],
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

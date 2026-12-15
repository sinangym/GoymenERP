using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// H-4 (çek/senet listesi): the customer instrument list's server-side filters and its footer, and the two portfolio
// slips ("Çek Giriş Bordrosu" / "Çek Çıkış Bordrosu"). Read-only; no money, stock or party effect; the existing
// ReadCustomerInstruments / ReadCustomerInstrumentAmount authorities only (no new permission name).
//
// The footer is, per currency, the count and the exact sum of face values of EVERY instrument the filter matches (not
// only the returned page; #1377 review P2-2: an opening reversal is left out of every footer figure unless the status filter
// asks for exactly those — then their count and face value, and a zero remaining), and the remaining (kalan) sum — SINAN-CEVAP 7704604342 md.2: what is not yet collected, i.e.
// the matching instruments in the portfolio, at the bank, bounced / protested or endorsed and not yet paid, each at the
// amount the ONE documentary-risk rule counts for it (FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync: a
// live dishonoured instrument capped by the open receivable, a linked one by what its item has not collected), so the
// figure equals the customer risk screen's documentary risk. An opening reversal is never in it. When the rule cannot
// answer, the remaining sum is Unavailable (never estimated).

/// <summary>
/// The list's filters, every one optional and applied by the server: the due date range (inclusive), one status, and a
/// bank name fragment (matched within the drawee bank name, as the database collation compares text).
/// </summary>
public sealed record CustomerInstrumentListFilter(
    DateOnly? DueFrom,
    DateOnly? DueTo,
    CustomerInstrumentStatus? Status,
    string? BankName)
{
    /// <summary>No filter: the whole company portfolio.</summary>
    public static CustomerInstrumentListFilter None { get; } = new(null, null, null, null);
}

/// <summary>
/// The footer of one currency: how many instruments the filter matches, the exact sum of their face values, and the
/// remaining (not yet collected) sum by the documentary-risk rule — in that currency (amounts of different currencies are
/// never added). Both amounts follow the amount grant; <paramref name="Remaining"/> is Unavailable when the rule cannot
/// answer, and may be a visible zero (every match collected, returned or settled).
/// </summary>
public sealed record CustomerInstrumentListTotal(Guid CurrencyId, int Count, AmountView Amount, AmountView Remaining);

/// <summary>A slip's footer of one currency: its line count and the exact face value sum.</summary>
public sealed record CustomerInstrumentSlipTotal(Guid CurrencyId, int Count, AmountView Amount);

/// <summary>Which portfolio slip: the instruments taken in, or the ones given out of the portfolio.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomerInstrumentSlipDirection>))]
public enum CustomerInstrumentSlipDirection
{
    /// <summary>
    /// "Çek Giriş Bordrosu": received from a customer in the ERP (an opening instrument is not a receipt), or taken back
    /// from the bank into the portfolio (SINAN-CEVAP 7704604342 md.3).
    /// </summary>
    Entry = 1,

    /// <summary>"Çek Çıkış Bordrosu": endorsed to a supplier, deposited at a bank for collection, or returned to the customer.</summary>
    Exit = 2,
}

/// <summary>The recorded movement a slip line stands for.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomerInstrumentSlipMovement>))]
public enum CustomerInstrumentSlipMovement
{
    /// <summary>The receipt into the portfolio (the movement without a previous status).</summary>
    Received = 1,

    /// <summary>InPortfolio → Endorsed ("ciro").</summary>
    Endorsed = 2,

    /// <summary>InPortfolio → AtBankForCollection ("bankaya tahsile").</summary>
    DepositedForCollection = 3,

    /// <summary>InPortfolio / Bounced / Protested → ReturnedToCustomer ("müşteriye iade").</summary>
    ReturnedToCustomer = 4,

    /// <summary>AtBankForCollection → InPortfolio ("bankadan geri alındı"; md.3: an entry).</summary>
    WithdrawnFromBank = 5,
}

/// <summary>The slip's scope: the direction and an inclusive range of movement business dates.</summary>
public sealed record CustomerInstrumentSlipRequest(CustomerInstrumentSlipDirection Direction, DateOnly From, DateOnly To);

/// <summary>
/// One slip line: the instrument's own facts as recorded, the movement and its business date, the customer, and the
/// other side of an exit (the endorsee supplier, the bank account, or the customer it went back to). A display name is
/// null when its owner did not disclose it to the reader.
/// </summary>
public sealed record CustomerInstrumentSlipLine(
    Guid InstrumentId,
    CustomerInstrumentKind Kind,
    string SerialNumber,
    string Drawer,
    string? BankName,
    string? BranchName,
    DateOnly DueOn,
    DateOnly OccurredOn,
    CustomerInstrumentSlipMovement Movement,
    Guid PartyId,
    Guid CompanyAccountId,
    string? CustomerName,
    string? CounterpartyName,
    Guid CurrencyId,
    AmountView Amount);

public sealed record CustomerInstrumentSlipView(
    Guid CompanyId,
    CustomerInstrumentSlipDirection Direction,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<CustomerInstrumentSlipLine> Lines,
    IReadOnlyList<CustomerInstrumentSlipTotal> Totals);

public enum CustomerInstrumentSlipOutcome
{
    Found = 1,
    Invalid = 2,
    Denied = 3,
    Unavailable = 4,
    TooManyLines = 5,
}

public sealed record CustomerInstrumentSlipResult(CustomerInstrumentSlipOutcome Outcome, CustomerInstrumentSlipView? Slip);

/// <summary>H-4's pure rules: the filter's shape, the slip's range and line bound, and which movement goes on which slip.</summary>
public static class CustomerInstrumentListRules
{
    /// <summary>The most lines one slip carries (a technical bound of one document, not a business limit).</summary>
    public const int SlipLineWindow = 1000;

    /// <summary>The stated refusal of a slip whose range holds more lines than <see cref="SlipLineWindow"/>.</summary>
    public const string SlipTooManyLinesCode = "finance_customer_instrument_slip_too_many_lines";

    /// <summary>The stated refusal of a slip too large for the PDF page bound.</summary>
    public const string SlipTooLargeCode = "finance_customer_instrument_slip_too_large";

    /// <summary>
    /// A filter the server can apply: a range whose start is not after its end, a defined status, and a bank fragment
    /// that is canonical text (no surrounding spaces) within the stored bank name's length.
    /// </summary>
    public static bool IsValid(CustomerInstrumentListFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.DueFrom is { } from && filter.DueTo is { } to && from > to)
        {
            return false;
        }

        if (filter.Status is { } status && !Enum.IsDefined(status))
        {
            return false;
        }

        return filter.BankName is null
            || (filter.BankName.Length > 0 && filter.BankName.Length <= CustomerInstrumentRules.PartyTextMaximumLength
                && string.Equals(filter.BankName, filter.BankName.Trim(), StringComparison.Ordinal)
                && !filter.BankName.Any(char.IsControl));
    }

    public static bool IsValid(CustomerInstrumentSlipRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Enum.IsDefined(request.Direction) && request.From <= request.To;
    }

    /// <summary>
    /// The slip a recorded movement belongs to, or null when it is on neither (SINAN-CEVAP 7704604342 md.3). Entry: the
    /// receipt of an instrument received in the ERP, and the withdrawal from the bank back into the portfolio. Exit: the
    /// endorsement, the deposit at a bank for collection and the return to the customer. Never on a slip: a collection, an
    /// opening instrument's carried-over first movement, a dishonour or a settlement.
    /// </summary>
    public static CustomerInstrumentSlipMovement? MovementOf(CustomerInstrumentStatus? from, CustomerInstrumentStatus to,
        bool isOpening) => (from, to) switch
    {
        (null, _) => isOpening ? null : CustomerInstrumentSlipMovement.Received,
        (CustomerInstrumentStatus.AtBankForCollection, CustomerInstrumentStatus.InPortfolio) =>
            CustomerInstrumentSlipMovement.WithdrawnFromBank,
        (CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Endorsed) => CustomerInstrumentSlipMovement.Endorsed,
        (CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.AtBankForCollection) =>
            CustomerInstrumentSlipMovement.DepositedForCollection,
        (CustomerInstrumentStatus.InPortfolio or CustomerInstrumentStatus.Bounced or CustomerInstrumentStatus.Protested,
            CustomerInstrumentStatus.ReturnedToCustomer) => CustomerInstrumentSlipMovement.ReturnedToCustomer,
        _ => null,
    };

    /// <summary>The direction a slip movement belongs to.</summary>
    public static CustomerInstrumentSlipDirection DirectionOf(CustomerInstrumentSlipMovement movement) =>
        movement is CustomerInstrumentSlipMovement.Received or CustomerInstrumentSlipMovement.WithdrawnFromBank
            ? CustomerInstrumentSlipDirection.Entry
            : CustomerInstrumentSlipDirection.Exit;
}

/// <summary>H-4: the filtered list, its footer and the slips (read-only).</summary>
public interface ICustomerInstrumentListReader
{
    /// <summary>
    /// One page of the instruments the filter matches, newest received first, with the footer of EVERY matching
    /// instrument per currency. An invalid filter or a malformed / foreign cursor is NotFound (the endpoint's 400).
    /// </summary>
    Task<ReadResult<CustomerInstrumentPage>> ListAuthorizedAsync(FinanceContext context, CustomerInstrumentListFilter filter,
        string? cursor, CancellationToken cancellationToken);

    /// <summary>
    /// #1377 review P2-1 (b): the same page WITHOUT the footer (its <see cref="CustomerInstrumentPage.Totals"/> is empty), for
    /// an internal caller that only walks the rows; nothing of the footer — and so no remaining-sum rule — is read.
    /// </summary>
    Task<ReadResult<CustomerInstrumentPage>> ListPageAuthorizedAsync(FinanceContext context, CustomerInstrumentListFilter filter,
        string? cursor, CancellationToken cancellationToken);

    /// <summary>The movements of one slip in the range, oldest first, and their footer per currency.</summary>
    Task<CustomerInstrumentSlipResult> SlipAuthorizedAsync(FinanceContext context, CustomerInstrumentSlipRequest request,
        CancellationToken cancellationToken);
}

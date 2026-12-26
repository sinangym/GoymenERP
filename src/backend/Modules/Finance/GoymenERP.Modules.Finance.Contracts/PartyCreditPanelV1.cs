using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

// F018 plan §L3 (FNS-D27 (2), FNS-D31 (4), FNS-D58): the read behind the Finance panel of the Cari card. Finance owns the
// credit limit and the collateral (SAT-D51); the Cari card only shows this answer and sends edits to the Finance
// endpoints. One company account (cari hesap) of the server-resolved company; nothing is written (no attempt, audit
// or version effect).
//
// Every figure is per currency as exact decimal text (never converted, never rounded) and is computed here, by the same
// backend calculators the Sales risk port and the collateral master use — never on the screen:
// - CreditLimit: the account's effective (approved) limit; NotSet when none (never zero, never unlimited).
// - OpenReceivables: the Sales risk port's open receivables input (open receivable items less unallocated payments).
// - HeldCollateral ("mevcut teminat"): the held received collaterals in force on the read date, at their amount. The
//   read date (AsOf) is the company business day (FNS-D75, Europe/Istanbul), never the server's UTC date; without a
//   business day the panel fails closed.
// - WeightedCollateral ("sayılan teminat"): the same at the Settings rate of their type (FNS-D31 (3)).
// - CollateralUtilization ("teminat doluluğu"): the open receivables taken from the weighted collateral — per currency
//   the smaller of the two. FNS-D74: a collateral covers only receivables in its own currency; collateral in another
//   currency is zero cover (never converted at a rate), so a currency with receivables and no collateral of its own
//   contributes nothing — a recorded zero, still Available, not Unavailable.
// - DocumentaryRisk ("evraklı risk", FNS-D58): uncollected customer cheques/notes; a breakdown, never added to a risk.
// - PendingCashReceipts ("onay bekleyen tahsilat", 2A — SENTETIK onay kaydı 2A, 22 Aralık 2026, Kaynak: FNS-D241,
//   SINAN_KARARLARI_2026-12-23_PESIN_KANTAR_BANKA.md): what the account's cash receipts still waiting for their second person (FNS-D207 Pending) would have given
//   — their unallocated share plus what they allocated to the account's items. The limit does NOT count it (not in
//   OpenReceivables' deduction, and an item such a receipt closed stays open there); the balance already moved (FNS-D207).
//   Information only, under the open receivables' authority.
//
// The gross risk ("riskteki tutar") and the limit headroom are NOT here: they are the Sales risk calculator's answer
// (F018 §L3). A figure the caller may not read is Withheld (no amount disclosed); one Finance cannot read exactly is
// Unavailable ("hesaplanamadı") — never a partial sum.

[JsonConverter(typeof(JsonStringEnumConverter<PartyCreditPanelFigureState>))]
public enum PartyCreditPanelFigureState { Available, Unavailable, NotSet, Withheld }

public sealed record PartyCreditPanelAmountView(Guid CurrencyId, string Amount);

// Available: Amounts is complete (an empty list is a recorded zero). Otherwise Amounts is empty and ReasonCode says why.
public sealed record PartyCreditPanelFigureView(
    PartyCreditPanelFigureState State,
    IReadOnlyList<PartyCreditPanelAmountView> Amounts,
    string? ReasonCode);

public sealed record PartyCreditPanelView(
    Guid CompanyId,
    Guid PartyId,
    Guid CompanyAccountId,
    DateOnly AsOf,
    PartyCreditPanelFigureView CreditLimit,
    PartyCreditPanelFigureView OpenReceivables,
    PartyCreditPanelFigureView HeldCollateral,
    PartyCreditPanelFigureView WeightedCollateral,
    PartyCreditPanelFigureView CollateralUtilization,
    PartyCreditPanelFigureView DocumentaryRisk,
    PartyCreditPanelWorkingTermsView WorkingTerms,
    PartyCreditPanelFigureView PendingCashReceipts);

// Peşin müşteri kuralı: the account's working terms beside its limit, under the credit
// limit read (Withheld otherwise, no value disclosed). Available: Terms is NotSelected, Credit or Cash and Revision is the
// account's working terms revision ("0" for NotSelected without a record). Withheld: Terms and Revision are null.
public sealed record PartyCreditPanelWorkingTermsView(
    PartyCreditPanelFigureState State,
    PartyWorkingTerms? Terms,
    string? Revision,
    string? ReasonCode);

// Under the credit limit read or the collateral read authority (either opens the panel; a figure under the other one
// is Withheld). The party must be an account of the server-resolved company the caller can see.
public interface IFinancePartyCreditPanelReader
{
    Task<ReadResult<PartyCreditPanelView>> GetAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken);
}

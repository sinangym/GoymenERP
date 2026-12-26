using System.Data;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// S10 + FNS-D270: a customer refund never exceeds the customer's refundable money
/// (<see cref="Measure"/>, the one formula: collected − reserved refund requests − cash used by shipments, never below zero).
/// Cash a shipment used is freed only when the goods come back (a finalized return credit on the invoice), the shipment is
/// cancelled (Sales' release row), the collection is allocated to the shipment's invoice or an approved party offset (not
/// reversed) pays that invoice.
/// <para>
/// Concurrency: in a relational transaction the customer-account application lock the shipment payment gate takes FIRST
/// (<see cref="IFinanceCustomerCashUsePortV1.LockResource"/>) is taken before anything is read (draft save, approval and
/// record alike); it is released with the transaction. Refund requests and shipments on the same customer money are measured
/// one after the other. Lock order: the payment's own lock (<see cref="LockPaymentAsync"/>, when a stored request is acted on),
/// then the account lock, then the module's own rows; reads of the other module run under RCSI. Offset approval and offset
/// reversal approval take the same account lock.
/// </para>
/// Only an outgoing payment the risk reads as a refund is checked (purpose not <see cref="ManualBankPaymentPurpose.SupplierPayment"/>,
/// SAT-D492's filter). Fail-closed: no composed port, no lock, or an unknown measure refuses (503).
/// </summary>
internal static class FinanceCustomerRefundCashUseGuard
{
    internal const string ExceedsCode = FinanceCustomerRefundProblemCodesV1.ExceedsRefundable;
    internal const string UnavailableCode = FinanceCustomerRefundProblemCodesV1.CashUseUnavailable;

    private const string LockStatement =
        "DECLARE @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = @timeout; "
        + "SELECT @result;";

    private const int LockTimeoutMilliseconds = 15000;
    private static readonly FinanceExactDecimalText Zero = new FinanceExactDecimalText(0, 0);

    /// <summary>Whether the refundable money could be measured.</summary>
    internal enum MeasureStatus
    {
        /// <summary>Every figure was read; <see cref="Measure.Refundable"/> is set.</summary>
        Known = 1,

        /// <summary>
        /// The shipment cash use could not be read (the port is not composed, failed, answered another account / currency or
        /// nothing, or an unreadable amount). Held, Closed, ActiveUses and Refundable are null; Finance's own CollectedAvailable
        /// and ReservedRefunds are filled. The refund command turns it into 503; a passive reader may show a warning.
        /// </summary>
        CashUseUnknown = 2,

        /// <summary>Finance's own read failed (the cash cover or the reserved refunds): every figure is null. The refund command: 503.</summary>
        FinanceUnknown = 3,
    }

    /// <summary>
    /// THE one computation of the customer's refundable money (S10, proje 23 Aralık 2026: one function; the refund command
    /// and Finance's passive gate both call <see cref="MeasureAsync"/>):
    /// <c>Refundable = CollectedAvailable − ReservedRefunds − ActiveUses</c>, never below zero, where
    /// <c>CollectedAvailable</c> = unallocated collections + the advance part of finalized customer return credits (less what
    /// a pending receipt or an uncollected / dishonoured endorsement paid on that invoice) − recorded refunds (Finance's cash
    /// cover figure), <c>ReservedRefunds</c> = refund requests not yet recorded — Draft (the state an
    /// approver acts on: there is no separate submit step) and Approved — of the account in the currency, except the payment
    /// being checked (its own reservation is never deducted twice), and
    /// <c>ActiveUses</c> = <c>Held</c> (Sales' ledger: uses − releases) − <c>Closed</c> (Σ per attributed invoice
    /// min(used, allocated + returned + offset)). Which figures are null for an unknown status: see <see cref="MeasureStatus"/>.
    /// </summary>
    internal sealed record Measure(MeasureStatus Status, FinanceExactDecimalText? CollectedAvailable, FinanceExactDecimalText? Held,
        FinanceExactDecimalText? Closed, FinanceExactDecimalText? ActiveUses, FinanceExactDecimalText? ReservedRefunds,
        FinanceExactDecimalText? Refundable)
    {
        internal static readonly Measure FinanceUnknown = new Measure(MeasureStatus.FinanceUnknown, null, null, null, null, null, null);

        internal static Measure CashUseUnknown(FinanceExactDecimalText collected, FinanceExactDecimalText reservedRefunds) =>
            new Measure(MeasureStatus.CashUseUnknown, collected, null, null, null, reservedRefunds, null);
    }

    /// <summary>
    /// Null = the refund may go on; otherwise the refusal. A payment the risk does not read as a refund (SupplierPayment) is never
    /// checked. 503 (<see cref="UnavailableCode"/>): the port is not composed, the lock is not granted, or the measure is
    /// <see cref="MeasureStatus.CashUseUnknown"/> (fail-closed). 409 (<see cref="CommandOutcome.VersionConflict"/>,
    /// <see cref="ExceedsCode"/>): the amount is above <see cref="Measure.Refundable"/> by even 0.01 — for every customer, with
    /// or without a shipment use (FNS-D270).
    /// </summary>
    internal static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> RefusalAsync(FinanceDbContext database,
        ICompanyContext companyContext, IFinanceCustomerCashUsePortV1? port, Guid companyId, Guid partyId, Guid companyAccountId,
        Guid currencyId, int? purpose, string amountText, DateOnly asOf, CancellationToken cancellationToken, Guid? paymentId = null)
    {
        if (purpose == (int)ManualBankPaymentPurpose.SupplierPayment) return null;
        var unavailable = (CommandOutcome.Unavailable, new ValidationIssue("money.amount", UnavailableCode));
        if (port is null || !FinanceExactDecimalText.TryParsePositive(amountText, out var amount)) return unavailable;
        if (!await LockAccountAsync(database, port.LockResource(companyId, companyAccountId), cancellationToken)) return unavailable;
        var measure = await MeasureAsync(database, companyContext, port, companyId, partyId, companyAccountId, currencyId, asOf,
            cancellationToken, paymentId);
        if (measure.Status != MeasureStatus.Known || measure.Refundable is not { } refundable) return unavailable;
        // FNS-D270: every customer refund is capped at the refundable money, shipment use or not.
        return amount.CompareTo(refundable) > 0
            ? (CommandOutcome.VersionConflict, new ValidationIssue("money.amount", ExceedsCode))
            : null;
    }

    /// <summary>
    /// Takes the customer-account lock early (approval and record call this right after reading their payment row, before their
    /// serializable reads take range locks, so two refunds, or a refund and a shipment, queue on the lock and not on each other's
    /// ranges). False = not granted. Re-entrant: <see cref="RefusalAsync"/> takes it again in the same transaction at no cost.
    /// No port: true here; <see cref="RefusalAsync"/> refuses it (503).
    /// </summary>
    internal static Task<bool> LockAsync(FinanceDbContext database, IFinanceCustomerCashUsePortV1? port, Guid companyId,
        Guid companyAccountId, int? purpose, CancellationToken cancellationToken) =>
        port is null || purpose == (int)ManualBankPaymentPurpose.SupplierPayment
            ? Task.FromResult(true)
            : LockAccountAsync(database, port.LockResource(companyId, companyAccountId), cancellationToken);

    /// <summary>
    /// Refund cancel/reject slice: the payment's own application lock (cancel, reject, approval and record take it before
    /// reading the row; lock order everywhere: payment, then customer account). False = not granted; true outside a relational
    /// transaction.
    /// </summary>
    internal static Task<bool> LockPaymentAsync(FinanceDbContext database, Guid companyId, Guid paymentId,
        CancellationToken cancellationToken) =>
        LockAccountAsync(database, $"goymen:finance-manual-payment:{companyId:N}:{paymentId:N}", cancellationToken);

    /// <summary>
    /// Measures <see cref="Measure"/> (the one formula). Never throws for a missing / failing / mismatched port or an unreadable
    /// figure: the status says what is unknown. Only cancellation propagates. Takes no lock (the caller does).
    /// </summary>
    internal static async Task<Measure> MeasureAsync(FinanceDbContext database, ICompanyContext companyContext,
        IFinanceCustomerCashUsePortV1? port, Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId, DateOnly asOf,
        CancellationToken cancellationToken, Guid? paymentId = null)
    {
        // The shipment owner's side first: unknown is remembered, never thrown.
        FinanceCustomerCashUseV1? uses = null;
        var held = Zero;
        if (port is not null)
        {
            try
            {
                uses = await port.ReadAsync(companyId, partyId, companyAccountId, currencyId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                uses = null;
            }
        }

        if (uses is null || uses.CompanyId != companyId || uses.CompanyAccountId != companyAccountId || uses.CurrencyId != currencyId
            || uses.CashUseInvoices is null || !Amount(uses.HeldAmountText, out held)
            || uses.CashUseInvoices.Any(use => use is null || !Amount(use.UsedAmountText, out _)))
        {
            uses = null;
        }

        // Finance's own side: the cover (with the attributed invoices when the uses are known) and the reserved refunds.
        FinancePartyCashCoverV1? cover;
        FinanceExactDecimalText? reservedRefunds;
        try
        {
            cover = await new FinancePartyCashCoverReadV1(database, companyContext).ReadAsync(new FinancePartyCashCoverRequestV1(
                companyId, partyId, companyAccountId, currencyId, asOf, uses?.CashUseInvoices ?? []), cancellationToken);
            reservedRefunds = await ReservedRefundsAsync(database, companyId, partyId, companyAccountId, currencyId, paymentId,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Measure.FinanceUnknown;
        }

        if (cover is null || reservedRefunds is not { } approved || !Amount(cover.CollectedAvailableText, out var collected)
            || cover.CashUseInvoices.Count != (uses?.CashUseInvoices.Count ?? 0))
        {
            return Measure.FinanceUnknown;
        }

        if (uses is null)
        {
            return Compute(collected, approved, null, null);
        }

        var invoices = new List<InvoiceUse>(uses.CashUseInvoices.Count);
        foreach (var (use, answer) in uses.CashUseInvoices.Zip(cover.CashUseInvoices))
        {
            if (answer.SalesInvoiceId != use.SalesInvoiceId || !Amount(answer.AllocatedAmountText, out var allocated)
                || !Amount(answer.ReturnedAmountText, out var returned) || !Amount(answer.OffsetAmountText, out var offset))
            {
                return Measure.FinanceUnknown;
            }

            Amount(use.UsedAmountText, out var used);
            invoices.Add(new InvoiceUse(used, allocated, returned, answer.InvoiceKnown, offset));
        }

        return Compute(collected, approved, held, invoices);
    }

    /// <summary>
    /// One attributed invoice of the shipment use: its use, what was allocated to it, what a return reduced, known or not, and
    /// (S10 offset fix) what approved, unreversed party offsets closed on it.
    /// </summary>
    internal sealed record InvoiceUse(FinanceExactDecimalText Used, FinanceExactDecimalText Allocated, FinanceExactDecimalText Returned,
        bool InvoiceKnown, FinanceExactDecimalText Offset = default);

    /// <summary>
    /// The pure arithmetic of <see cref="Measure"/> (no I/O; <see cref="MeasureAsync"/> calls it, the golden table tests it).
    /// <paramref name="collected"/> or <paramref name="reservedRefunds"/> null → FinanceUnknown (all null);
    /// <paramref name="held"/> or <paramref name="invoices"/> null → CashUseUnknown (Finance figures kept); otherwise Known:
    /// Closed = Σ known invoices min(used, allocated + returned + offset); ActiveUses = max(0, Held − Closed);
    /// Refundable = max(0, CollectedAvailable − ReservedRefunds − ActiveUses).
    /// </summary>
    internal static Measure Compute(FinanceExactDecimalText? collected, FinanceExactDecimalText? reservedRefunds,
        FinanceExactDecimalText? held, IReadOnlyList<InvoiceUse>? invoices)
    {
        if (collected is not { } available || reservedRefunds is not { } approved) return Measure.FinanceUnknown;
        if (held is not { } holding || invoices is null) return Measure.CashUseUnknown(available, approved);
        var closed = Zero;
        foreach (var invoice in invoices)
        {
            if (!invoice.InvoiceKnown) continue;
            var settled = invoice.Allocated.Add(invoice.Returned).Add(invoice.Offset);
            closed = closed.Add(invoice.Used.CompareTo(settled) <= 0 ? invoice.Used : settled);
        }

        var active = holding.CompareTo(closed) > 0 ? holding.Subtract(closed) : Zero;
        var taken = active.Add(approved);
        var refundable = available.CompareTo(taken) > 0 ? available.Subtract(taken) : Zero;
        return new Measure(MeasureStatus.Known, available, holding, closed, active, approved, refundable);
    }

    /// <summary>
    /// FNS-D270 reservations: Draft and Approved (not yet recorded) manual payments the risk reads as refunds (purpose not
    /// SupplierPayment) on the account in the currency, except <paramref name="paymentId"/>: money already promised back, not yet in CollectedAvailable's refunds. A
    /// draft is approvable as it is (no submit step), so it reserves from its save; a recorded one is in the refunds instead.
    /// Null when a stored amount is unreadable.
    /// </summary>
    internal static async Task<FinanceExactDecimalText?> ReservedRefundsAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        Guid companyAccountId, Guid currencyId, Guid? paymentId, CancellationToken cancellationToken)
    {
        const int supplierPayment = (int)ManualBankPaymentPurpose.SupplierPayment;
        const int draft = ManualBankPaymentStatuses.Draft;
        const int approved = ManualBankPaymentStatuses.Approved;
        var amounts = await database.ManualBankPayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                && row.CurrencyId == currencyId && (row.Status == draft || row.Status == approved)
                && (row.Purpose == null || row.Purpose != supplierPayment)
                && (paymentId == null || row.Id != paymentId))
            .Select(row => row.AmountText).ToListAsync(cancellationToken);
        var sum = Zero;
        foreach (var text in amounts)
        {
            if (!FinanceExactDecimalText.TryParsePositive(text, out var amount)) return null;
            sum = sum.Add(amount);
        }

        return sum;
    }

    private static bool Amount(string? text, out FinanceExactDecimalText value) =>
        FinanceExactDecimalText.TryParseNonNegative(text ?? string.Empty, out value);

    /// <summary>
    /// Takes the customer-account lock in the caller's open relational transaction. False when it is not granted. Without a
    /// relational transaction (an approval, the synthetic in-memory store) there is nothing to serialize and it answers true;
    /// the record re-checks under the lock.
    /// </summary>
    private static async Task<bool> LockAccountAsync(FinanceDbContext database, string resourceName, CancellationToken cancellationToken)
    {
        if (!database.Database.IsRelational() || database.Database.CurrentTransaction is not { } transaction) return true;
        if (string.IsNullOrWhiteSpace(resourceName) || resourceName.Length > 255) return false;
        var connection = database.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = LockStatement;
        command.CommandTimeout = LockTimeoutMilliseconds / 1000 + 5;
        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.DbType = DbType.String;
        resource.Value = resourceName;
        command.Parameters.Add(resource);
        var timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout";
        timeout.DbType = DbType.Int32;
        timeout.Value = LockTimeoutMilliseconds;
        command.Parameters.Add(timeout);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int code && code >= 0;
    }
}

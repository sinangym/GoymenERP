using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-043 / FNS-D144: a supplier advance stays an open item on the supplier's account (the
/// recorded payment's unallocated part); when an invoice of the same purchase order is admitted, the system proposes the
/// offset; accounting approves (partly or fully) or rejects; the approval is the ordinary payment allocation — no new money
/// movement. The preparer never decides (FNS-D157): neither the person who admitted the invoice (the proposal's maker) nor
/// the person who prepared the advance payment.
/// <list type="bullet">
/// <item><b>Link</b> says which purchase order a supplier payment is paid in advance for (Purchasing's order read: same
/// supplier account and currency, still open). One link per payment. The advance limit is Q-27, still open: none is
/// applied.</item>
/// <item><b>Propose</b> (<see cref="ProposeForInvoice"/>) runs inside the invoice admission's own save: each linked,
/// recorded advance in the invoice's currency with an unallocated part is proposed against the new payable items, in due
/// date then id order, for the lowest of what the advance, the item and the advance's order certainly still have on the
/// invoice (FNS-D277, <see cref="FinanceInvoiceOrderShares"/>). An unreadable share proposes nothing. Another currency never
/// enters.</item>
/// <item><b>Approve / reject</b> run in one SERIALIZABLE transaction whose first step is the supplier account's lock (the
/// same lock the passive gate and, after it, the AG-080 return cap use); the advance and the item are measured again at
/// that point and a proposal they no longer cover is refused as stale (409), never applied twice.</item>
/// </list>
/// An invoice cancellation releases the allocation (F2b) and the advance is open again; nothing here moves money.
/// </summary>
public sealed class FinanceSupplierAdvanceServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IFinancePermissionPort permissions,
    IAuditEventCollector audit,
    FinanceSupplierAdvanceEnvelopes envelopes,
    TimeProvider clock,
    IFinancePurchaseOrderReadPortV1? orders = null,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceSupplierReturnPendingPortV1? supplierReturns = null,
    IFinanceInvoiceOrderSharePortV1? orderShares = null) : IFinanceSupplierAdvanceServiceV1
{
    public const string LinkCommand = "finance.supplier-advances.link";
    public const string ApproveCommand = "finance.supplier-advance-offsets.approve";
    public const string RejectCommand = "finance.supplier-advance-offsets.reject";
    private const string LinkEntityType = "Finance.SupplierAdvanceLink";
    private const string OffsetEntityType = "Finance.SupplierAdvanceOffset";
    private const int IdentityMaximumLength = 128;
    private const int ReasonMaximumLength = 500;
    private const int AmountMaximumLength = 64;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceSupplierAdvanceCommandResultV1> LinkAsync(FinanceContext context, CommandMetadata metadata,
        LinkFinanceSupplierAdvanceV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.LinkSupplierAdvance, cancellationToken) is { } refusal)
            return Refused(context, refusal);
        if (!Key(metadata) || request is null || request.PaymentId == Guid.Empty || request.PurchaseOrderId == Guid.Empty
            || request.ProformaDocumentId == Guid.Empty)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => LinkCoreAsync(context, metadata, request, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public Task<FinanceSupplierAdvanceCommandResultV1> ApproveOffsetAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceSupplierAdvanceOffsetV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, proposalId, request, approve: true, cancellationToken);

    public Task<FinanceSupplierAdvanceCommandResultV1> RejectOffsetAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceSupplierAdvanceOffsetV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, proposalId, request, approve: false, cancellationToken);

    public async Task<(ReadOutcome Outcome, FinanceSupplierAdvanceOffsetPageV1? Page)> PendingOffsetsAuthorizedAsync(
        FinanceContext context, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ApproveSupplierAdvanceOffset, cancellationToken) is { } refused)
            return (refused == CommandOutcome.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied, null);
        var rows = await database.SupplierAdvanceOffsetProposals.AsNoTracking()
            .Where(x => x.CompanyId == context.CompanyId && x.Status == SupplierAdvanceOffsetProposalStatuses.Pending)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveSupplierAdvanceOffset, cancellationToken) is { } late)
            return (late == CommandOutcome.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied, null);
        return (ReadOutcome.Found, new FinanceSupplierAdvanceOffsetPageV1(rows.Select(View).ToArray()));
    }

    /// <summary>
    /// The proposals for one admitted invoice, added to the admission's own save (the admission is the maker). Pure over the
    /// rows read here: same company, party account and currency; recorded, unreversed advances linked to one of the
    /// invoice's orders, with an unallocated part; no pending proposal already on the same advance and item.
    /// </summary>
    internal static async Task ProposeForInvoice(FinanceDbContext database, FinanceContext context, Guid invoiceId,
        IReadOnlyList<Guid> purchaseOrderIds, IReadOnlyList<FinanceOpenItemRow> newItems, DateTimeOffset now,
        IFinanceInvoiceOrderSharePortV1? orderShares, CancellationToken cancellationToken)
    {
        if (purchaseOrderIds.Count == 0 || newItems.Count == 0) return;
        var payable = newItems.Where(x => x.Direction == FinanceOpenItemDirectionCodes.Payable
                && x.Status == FinanceOpenItemStatuses.Open)
            .OrderBy(x => x.DueOn ?? DateOnly.MaxValue).ThenBy(x => x.Id).ToList();
        if (payable.Count == 0) return;
        var party = payable[0].PartyId;
        var account = payable[0].CompanyAccountId;
        var currency = payable[0].CurrencyId;
        var orders = purchaseOrderIds.Distinct().ToArray();
        var company = context.CompanyId;
        var links = await database.SupplierAdvanceLinks.AsNoTracking()
            .Where(x => x.CompanyId == company && orders.Contains(x.PurchaseOrderId) && x.PartyId == party && x.CompanyAccountId == account
                && x.CurrencyId == currency)
            .OrderBy(x => x.LinkedAtUtc).ThenBy(x => x.PaymentId).ToListAsync(cancellationToken);
        if (links.Count == 0) return;
        // FNS-D277: read only when an advance is linked; the admission itself never waits for it.
        if (await FinanceInvoiceOrderShares.ReadAsync(database, orderShares, null, company, invoiceId, currency, cancellationToken, payable)
            is not { } certain) return;
        var orderLeft = orders.ToDictionary(x => x, certain.Of);
        var paymentIds = links.Select(x => x.PaymentId).ToArray();
        var payments = await database.ManualBankPayments.AsNoTracking()
            .Where(x => x.CompanyId == company && paymentIds.Contains(x.Id) && x.Status == ManualBankPaymentStatuses.Recorded
                && x.CurrencyId == currency)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var reversed = (await database.OutgoingMoneyEventReversals.AsNoTracking()
            .Where(x => x.CompanyId == company && paymentIds.Contains(x.PaymentId))
            .Select(x => x.PaymentId).ToListAsync(cancellationToken)).ToHashSet();
        var states = await database.PaymentAllocationStates.AsNoTracking()
            .Where(x => x.CompanyId == company && paymentIds.Contains(x.PaymentId))
            .ToDictionaryAsync(x => x.PaymentId, x => x.UnallocatedAmountText, cancellationToken);
        var pending = await database.SupplierAdvanceOffsetProposals.AsNoTracking()
            .Where(x => x.CompanyId == company && paymentIds.Contains(x.PaymentId)
                && x.Status == SupplierAdvanceOffsetProposalStatuses.Pending)
            .Select(x => new { x.PaymentId, x.ProposedAmountText }).ToListAsync(cancellationToken);
        // ASSUMPTION-AG043-REFUND-1: the account's unallocated incoming money is the advance paid back; each advance's share
        // comes from the one rule approval also uses (an unreadable amount proposes nothing).
        if (await RefundSharesAsync(database, company, account, currency, cancellationToken) is not { } shares) return;
        var itemLeft = new Dictionary<Guid, FinanceExactDecimalText>();
        foreach (var item in payable)
            if (FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var left)) itemLeft[item.Id] = left;
        foreach (var link in links)
        {
            if (!payments.TryGetValue(link.PaymentId, out var payment) || reversed.Contains(payment.Id)) continue;
            if (!FinanceExactDecimalText.TryParseNonNegative(states.GetValueOrDefault(payment.Id) ?? payment.AmountText,
                    out var advanceLeft)) continue;
            var refunded = shares.TryGetValue(payment.Id, out var refundShare) ? refundShare : Zero();
            advanceLeft = advanceLeft.CompareTo(refunded) <= 0 ? Zero() : advanceLeft.Subtract(refunded);
            foreach (var promised in pending.Where(x => x.PaymentId == payment.Id))
                if (FinanceExactDecimalText.TryParseNonNegative(promised.ProposedAmountText, out var used))
                    advanceLeft = advanceLeft.CompareTo(used) <= 0 ? Zero() : advanceLeft.Subtract(used);
            foreach (var item in payable)
            {
                var share = orderLeft[link.PurchaseOrderId];
                if (advanceLeft.IsZero || share.IsZero) break;
                if (!itemLeft.TryGetValue(item.Id, out var open) || open.IsZero) continue;
                var amount = advanceLeft.CompareTo(open) <= 0 ? advanceLeft : open;
                if (amount.CompareTo(share) > 0) amount = share;
                database.SupplierAdvanceOffsetProposals.Add(new SupplierAdvanceOffsetProposalRow
                {
                    Id = Derive(payment.Id, item.Id), CompanyId = context.CompanyId, PaymentId = payment.Id,
                    OpenItemId = item.Id, InvoiceId = invoiceId, PurchaseOrderId = link.PurchaseOrderId, PartyId = party,
                    CompanyAccountId = account, CurrencyId = currency, ProposedAmountText = amount.Text,
                    Status = SupplierAdvanceOffsetProposalStatuses.Pending, ProposedBy = context.ActorId,
                    ProposedAtUtc = now, Version = 1,
                });
                advanceLeft = advanceLeft.Subtract(amount);
                itemLeft[item.Id] = open.Subtract(amount);
                orderLeft[link.PurchaseOrderId] = share.Subtract(amount);
            }
        }
    }

    private async Task<FinanceSupplierAdvanceCommandResultV1> LinkCoreAsync(FinanceContext context, CommandMetadata metadata,
        LinkFinanceSupplierAdvanceV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(LinkCommand, request);
        if (await PriorAsync(context, metadata, LinkCommand, payload, FinanceAction.LinkSupplierAdvance, cancellationToken)
            is { } prior) return prior;
        var payment = await database.ManualBankPayments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == context.CompanyId && x.Id == request.PaymentId, cancellationToken);
        if (payment is null)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.PaymentNotFound);
        if (payment.Purpose is { } purpose && purpose != (int)ManualBankPaymentPurpose.SupplierPayment)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.PaymentNotSupplierPayment);
        if (await database.OutgoingMoneyEventReversals.AsNoTracking().AnyAsync(x => x.CompanyId == context.CompanyId && x.PaymentId == payment.Id, cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.PaymentReversed);
        if (await database.SupplierAdvanceLinks.AsNoTracking().AnyAsync(x => x.CompanyId == context.CompanyId && x.PaymentId == payment.Id, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.AlreadyLinked);
        FinancePurchaseOrderReadResultV1 answer;
        try
        {
            answer = orders is null
                ? new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.Unavailable, null)
                : await orders.ReadAsync(context.CompanyId, request.PurchaseOrderId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            answer = new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.Unavailable, null);
        }
        if (await FenceAsync(context, FinanceAction.LinkSupplierAdvance, cancellationToken) is { } fenced)
            return Refused(context, fenced);
        switch (answer)
        {
            case { Outcome: FinancePurchaseOrderReadOutcomeV1.NotFound }:
                return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.OrderNotFound);
            case { Outcome: FinancePurchaseOrderReadOutcomeV1.Found, Order: { } order }
                when order.CompanyId == context.CompanyId && order.PurchaseOrderId == request.PurchaseOrderId
                    && !string.IsNullOrWhiteSpace(order.Version):
                if (order.PartyId != payment.PartyId || order.CompanyAccountId != payment.CompanyAccountId
                    || order.CurrencyId != payment.CurrencyId)
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.OrderMismatch);
                if (order.State == FinancePurchaseOrderStateV1.NotApproved)
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.OrderNotApproved);
                if (order.State != FinancePurchaseOrderStateV1.Open)
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.OrderNotOpen);
                var row = new SupplierAdvanceLinkRow
                {
                    CompanyId = context.CompanyId, PaymentId = payment.Id, PurchaseOrderId = order.PurchaseOrderId,
                    PurchaseOrderVersion = order.Version, ProformaDocumentId = request.ProformaDocumentId,
                    PartyId = payment.PartyId, CompanyAccountId = payment.CompanyAccountId, CurrencyId = payment.CurrencyId,
                    Version = 1, LinkedBy = context.ActorId, LinkedAtUtc = clock.GetUtcNow(),
                };
                database.SupplierAdvanceLinks.Add(row);
                var result = new FinanceSupplierAdvanceCommandResultV1(CommandOutcome.Succeeded, View(row), null, null, false,
                    context.CorrelationId);
                AddCommand(context, metadata, LinkCommand, payload, result);
                audit.Enqueue(Draft(context, metadata, envelopes.Link, "finance.supplier-advance.linked.v1", LinkEntityType,
                    row.PaymentId.ToString("D"), "Link", null, 1, "{}", JsonSerializer.Serialize(View(row), Json), null,
                    "Tedarikçi ödemesi siparişin avansı olarak bağlandı; para hareketi yok"));
                return await SaveAsync(context, metadata, LinkCommand, payload, FinanceAction.LinkSupplierAdvance, result,
                    cancellationToken);
            default:
                return Refused(context, CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.OrderUnavailable);
        }
    }

    private async Task<FinanceSupplierAdvanceCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceSupplierAdvanceOffsetV1 request, bool approve, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ApproveSupplierAdvanceOffset, cancellationToken) is { } refusal)
            return Refused(context, refusal);
        if (!Key(metadata) || proposalId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || (request.Amount is not null && (!approve || request.Amount.Length > AmountMaximumLength
                || !FinanceExactDecimalText.TryParsePositive(request.Amount, out _)))
            || (request.Reason is not null && !Text(request.Reason, ReasonMaximumLength)) || (!approve && request.Reason is null))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            async () =>
            {
                // The supplier account's lock is the transaction's first step: the proposal read by its key, then the lock.
                var scope = await database.SupplierAdvanceOffsetProposals.AsNoTracking().Where(x => x.CompanyId == context.CompanyId && x.Id == proposalId)
                    .Select(x => new { x.CompanyAccountId, x.CurrencyId }).SingleOrDefaultAsync(cancellationToken);
                if (scope is not null && !await FinancePassivePartyGate.LockAccountAsync(database, context.CompanyId,
                        scope.CompanyAccountId, scope.CurrencyId, cancellationToken))
                    return Refused(context, CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.Unavailable);
                return await DecideCoreAsync(context, metadata, proposalId, request, approve, cancellationToken);
            },
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private async Task<FinanceSupplierAdvanceCommandResultV1> DecideCoreAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceSupplierAdvanceOffsetV1 request, bool approve, CancellationToken cancellationToken)
    {
        var command = approve ? ApproveCommand : RejectCommand;
        var payload = PayloadHash(command, new { proposalId, request });
        if (await PriorAsync(context, metadata, command, payload, FinanceAction.ApproveSupplierAdvanceOffset, cancellationToken)
            is { } prior) return prior;
        var row = await database.SupplierAdvanceOffsetProposals.SingleOrDefaultAsync(
            x => x.CompanyId == context.CompanyId && x.Id == proposalId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ProposalNotFound);
        Version(request.ExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, command, payload,
                Refused(context, CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.VersionConflict), cancellationToken);
        if (row.Status != SupplierAdvanceOffsetProposalStatuses.Pending)
            return await TerminalAsync(context, metadata, command, payload,
                Refused(context, CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.NotPending), cancellationToken);
        var payment = await database.ManualBankPayments.SingleOrDefaultAsync(
            x => x.CompanyId == context.CompanyId && x.Id == row.PaymentId, cancellationToken);
        // FNS-D157: the preparer never decides — neither the admission that proposed it nor the advance's own preparer.
        if (approve && (string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal)
                || (payment is not null && string.Equals(payment.PreparedBy, context.ActorId, StringComparison.Ordinal))))
            return Refused(context, CommandOutcome.Denied, FinanceSupplierAdvanceCodesV1.DeciderIsPreparer);
        var now = clock.GetUtcNow();
        var before = JsonSerializer.Serialize(View(row), Json);
        var versionBefore = row.Version;
        if (approve)
        {
            FinanceExactDecimalText.TryParsePositive(row.ProposedAmountText, out var proposed);
            var amount = proposed;
            if (request.Amount is not null)
            {
                FinanceExactDecimalText.TryParsePositive(request.Amount, out amount);
                if (amount.CompareTo(proposed) > 0)
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.AmountExceedsProposal);
            }
            var item = await database.OpenItems.SingleOrDefaultAsync(x => x.CompanyId == context.CompanyId && x.Id == row.OpenItemId,
                cancellationToken);
            if (payment is null || item is null)
                return await CloseInvalidAsync(context, metadata, command, payload, row, now, cancellationToken);
            if (item.ExchangeRateText is not null || item.FunctionalAmountText is not null)
                return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.ForeignCurrencyOpen);
            // The offset is dated with the company's business day; without its zone nothing is dated by guess (no UTC day).
            if (!FinanceBusinessDay.TryDateOf(now, out var today))
                return Refused(context, CommandOutcome.Unavailable, FinanceBusinessDay.BusinessDayUnavailable);
            var state = await database.PaymentAllocationStates.SingleOrDefaultAsync(
                x => x.CompanyId == context.CompanyId && x.PaymentId == payment.Id, cancellationToken);
            switch (await StaleAsync(context.CompanyId, payment, item, state, row, amount, cancellationToken))
            {
                case Fit.Invalid:
                    return await CloseInvalidAsync(context, metadata, command, payload, row, now, cancellationToken);
                case Fit.Stale:
                    return Refused(context, CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.Stale);
                case Fit.RefundPending:
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceSupplierAdvanceCodesV1.RefundPending);
            }
            var allocationId = Derive(row.Id, Guid.Empty);
            FinanceAllocationMutation mutation;
            try
            {
                var allocationRequest = new CreateFinancePaymentAllocationRequest(allocationId, payment.Id,
                    payment.Version.ToString(CultureInfo.InvariantCulture), item.Id, item.Version.ToString(CultureInfo.InvariantCulture),
                    amount.Text, "Tedarikçi avansı mahsubu (FNS-D144)", EconomicDate: today);
                mutation = FinanceAllocationPolicy.CreatePayment(payment, item, state, allocationRequest);
                // AG-080 / Q-06: the same return cap as any payment allocation, after the account lock (taken first above).
                // inceleme: the offset allocates an advance that is already a recorded payment of the account, so like a
                // manual allocation it settles that payment and is not measured again on the account — only the invoice cap.
                await FinanceSupplierReturnPaymentCap.RequireAsync(database, supplierReturns, context.CompanyId, item, amount.Text,
                    cancellationToken);
            }
            catch (FinanceAllocationPolicyException exception)
            {
                return Refused(context, CommandOutcome.ValidationFailed, exception.Code);
            }
            // FNS-D277 / FNS-D290: measured again here, under the account lock — an earlier decision, a payment without an order or a
            // return since the proposal lowers what the advance's order certainly still owes on this invoice.
            if (await FinanceInvoiceOrderShares.ReadAsync(database, orderShares, supplierReturns, context.CompanyId, item.SourceId,
                    item.CurrencyId, cancellationToken) is not { } certain)
                return Refused(context, CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.OrderShareUnavailable);
            if (certain.Refusal(row.PurchaseOrderId, amount) is { } exceeds)
                return Refused(context, CommandOutcome.ValidationFailed, exceeds);
            if (state is null)
            {
                database.PaymentAllocationStates.Add(new FinancePaymentAllocationStateRow
                {
                    CompanyId = context.CompanyId, PaymentId = payment.Id, CurrencyId = payment.CurrencyId,
                    OriginalAmountText = payment.AmountText, UnallocatedAmountText = mutation.SourceUnallocated, Version = 1,
                    UpdatedBy = context.ActorId, UpdatedAtUtc = now,
                });
            }
            else
            {
                state.UnallocatedAmountText = mutation.SourceUnallocated;
                state.Version = checked(state.Version + 1);
                state.UpdatedBy = context.ActorId;
                state.UpdatedAtUtc = now;
            }
            item.OutstandingAmountText = mutation.OpenItemOutstanding;
            item.Status = mutation.OpenItemStatus;
            item.Version = checked(item.Version + 1);
            item.UpdatedBy = context.ActorId;
            item.UpdatedAtUtc = now;
            var allocation = new FinancePaymentAllocationRow
            {
                Id = allocationId, CompanyId = context.CompanyId, PaymentId = payment.Id, OpenItemId = item.Id,
                CurrencyId = payment.CurrencyId, AmountText = amount.Text, Reason = "Tedarikçi avansı mahsubu (FNS-D144)",
                Status = FinanceAllocationStatuses.Active, Version = 1, CreatedBy = context.ActorId, CreatedAtUtc = now,
                EconomicDate = today,
            };
            database.PaymentAllocations.Add(allocation);
            // FNS-D150: the offset binds the advance's part to the invoice — the applied event in the same save.
            try
            {
                await FinanceAdvanceAllocationOutboxV1.PaymentAppliedAsync(database, context, payment, allocation, item, now,
                    cancellationToken);
            }
            catch (FinanceAdvanceAmountUnreadableException)
            {
                database.ChangeTracker.Clear();
                return Refused(context, CommandOutcome.Unavailable, FinanceAdvanceAmountUnreadableException.Code);
            }
            row.Status = SupplierAdvanceOffsetProposalStatuses.Approved;
            row.ApprovedAmountText = amount.Text;
            row.AllocationId = allocationId;
        }
        else row.Status = SupplierAdvanceOffsetProposalStatuses.Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = request.Reason;
        row.Version = checked(row.Version + 1);
        var result = new FinanceSupplierAdvanceCommandResultV1(CommandOutcome.Succeeded, null, View(row), null, false,
            context.CorrelationId);
        AddCommand(context, metadata, command, payload, result);
        var approval = JsonSerializer.Serialize(new
        {
            rule = "maker-checker",
            proposedBy = row.ProposedBy,
            advancePreparedBy = payment?.PreparedBy,
            decidedBy = context.ActorId,
            decision = approve ? "approved" : "rejected",
        }, Json);
        audit.Enqueue(Draft(context, metadata, envelopes.Approve,
            approve ? "finance.supplier-advance-offset.approved.v1" : "finance.supplier-advance-offset.rejected.v1",
            OffsetEntityType, row.Id.ToString("D"), approve ? "Approve" : "Reject", versionBefore, row.Version, before,
            JsonSerializer.Serialize(View(row), Json), approval,
            approve ? "Tedarikçi avansı faturayla mahsup edildi; para hareketi yok"
                : "Tedarikçi avansı mahsup önerisi reddedildi; avans açık kalem olarak kaldı"));
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApproveSupplierAdvanceOffset, result,
            cancellationToken);
    }

    private enum Fit { Fits, Stale, Invalid, RefundPending }

    /// <summary>
    /// Whether <paramref name="amount"/> can still be offset, measured under the account lock. Invalid: nothing of this
    /// proposal can ever be approved (the advance is not a recorded, unreversed payment of the account any more, the item is
    /// closed, either was transferred, or nothing of the advance or the item is left) — the proposal closes with that one
    /// reason. Stale: less than <paramref name="amount"/> is left, a smaller amount may still pass. RefundPending:
    /// ASSUMPTION-AG043-REFUND-1 — the account's unallocated incoming money counts as the advance paid back, so what is
    /// usable is the advance's unallocated part less it; the offset waits until that money is allocated or reversed.
    /// </summary>
    private async Task<Fit> StaleAsync(Guid companyId, ManualBankPaymentRow payment, FinanceOpenItemRow item,
        FinancePaymentAllocationStateRow? state, SupplierAdvanceOffsetProposalRow row, FinanceExactDecimalText amount,
        CancellationToken cancellationToken)
    {
        if (payment.Status != ManualBankPaymentStatuses.Recorded || payment.CurrencyId != row.CurrencyId
            || item.Status != FinanceOpenItemStatuses.Open || item.CurrencyId != row.CurrencyId
            || item.CompanyAccountId != row.CompanyAccountId || payment.CompanyAccountId != row.CompanyAccountId)
            return Fit.Invalid;
        if (await database.OutgoingMoneyEventReversals.AsNoTracking()
                .AnyAsync(x => x.CompanyId == companyId && x.PaymentId == payment.Id, cancellationToken))
            return Fit.Invalid;
        var ids = new[] { payment.Id, item.Id };
        if (await database.PartyBalanceAssignments.AsNoTracking()
                .AnyAsync(x => x.CompanyId == companyId && ids.Contains(x.SourceId), cancellationToken))
            return Fit.Invalid;
        if (!FinanceExactDecimalText.TryParseNonNegative(state?.UnallocatedAmountText ?? payment.AmountText, out var advance)
            || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var open))
            return Fit.Stale;
        if (advance.IsZero || open.IsZero) return Fit.Invalid;
        if (amount.CompareTo(advance) > 0 || amount.CompareTo(open) > 0) return Fit.Stale;
        if (await RefundSharesAsync(database, companyId, row.CompanyAccountId, row.CurrencyId, cancellationToken) is not { } shares)
            return Fit.Stale;
        var refund = (shares.TryGetValue(payment.Id, out var refundShare) ? refundShare : Zero());
        var usable = advance.CompareTo(refund) <= 0 ? Zero() : advance.Subtract(refund);
        return amount.CompareTo(usable) > 0 ? Fit.RefundPending : Fit.Fits;
    }

    internal enum LinkedAdvanceGate { Free, OffsetPending, LinkedToOpenOrder, InvoiceHasOtherOrders, ExceedsOrderShare, ReturnShareUnproven, ShareUnavailable, OrderUnavailable, OrderNotFound }

    /// <summary>
    /// FNS-D253, FNS-D277 / kural: whether <paramref name="amount"/> of <paramref name="paymentId"/> may be
    /// allocated by hand to <paramref name="openItemId"/>. An unlinked payment is free. A linked advance with a pending offset
    /// proposal waits for that decision. While its order is Open (or back to NotApproved) it goes only to that order's invoices,
    /// and at most to the order's certain open minimum there — never to older debt or to another order's part. A closed,
    /// cancelled or fully invoiced order frees the advance (no lock-in; the return cap still applies to the allocation). An
    /// unreadable order or share, or an order Purchasing cannot find while the bond exists, is a temporary refusal.
    /// </summary>
    internal static async Task<LinkedAdvanceGate> LinkedAdvanceGateAsync(FinanceDbContext database,
        IFinancePurchaseOrderReadPortV1? orders, Guid companyId, Guid paymentId, FinanceOpenItemRow item, string amount,
        IFinanceInvoiceOrderSharePortV1? orderShares, IFinanceSupplierReturnPendingPortV1? supplierReturns,
        CancellationToken cancellationToken)
    {
        var order = await database.SupplierAdvanceLinks.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.PaymentId == paymentId)
            .Select(x => (Guid?)x.PurchaseOrderId).SingleOrDefaultAsync(cancellationToken);
        if (order is not { } orderId) return LinkedAdvanceGate.Free;
        var pending = SupplierAdvanceOffsetProposalStatuses.Pending;
        if (await database.SupplierAdvanceOffsetProposals.AsNoTracking()
                .AnyAsync(x => x.CompanyId == companyId && x.PaymentId == paymentId && x.Status == pending, cancellationToken))
            return LinkedAdvanceGate.OffsetPending;
        // The invoice's own orders, as its admission named them. None known (no order, or admitted before the table): not its
        // own invoice. The advance's order among them: at most its certain share.
        var invoiceOrders = await database.InvoicePurchaseOrders.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.InvoiceId == item.SourceId).Select(x => x.PurchaseOrderId)
            .ToListAsync(cancellationToken);
        if (invoiceOrders.Contains(orderId))
        {
            var certain = await FinanceInvoiceOrderShares.ReadAsync(database, orderShares, supplierReturns, companyId, item.SourceId,
                item.CurrencyId, cancellationToken);
            // An amount the policy will refuse on its own is left to it.
            var refusal = certain is null || !FinanceExactDecimalText.TryParsePositive(amount, out var asked)
                ? null : certain.Refusal(orderId, asked);
            if (certain is not null && refusal is null) return LinkedAdvanceGate.Free;
            var whileOpen = refusal switch
            {
                null => LinkedAdvanceGate.ShareUnavailable,
                FinanceSupplierAdvanceCodesV1.ReturnShareUnproven => LinkedAdvanceGate.ReturnShareUnproven,
                _ => LinkedAdvanceGate.ExceedsOrderShare,
            };
            return await OrderGateAsync(orders, companyId, orderId, whileOpen, cancellationToken);
        }
        return await OrderGateAsync(orders, companyId, orderId,
            invoiceOrders.Count > 0 ? LinkedAdvanceGate.InvoiceHasOtherOrders : LinkedAdvanceGate.LinkedToOpenOrder, cancellationToken);
    }

    /// <summary><paramref name="whileOpen"/> while the order is alive; free once it is closed, cancelled or fully invoiced.</summary>
    private static async Task<LinkedAdvanceGate> OrderGateAsync(IFinancePurchaseOrderReadPortV1? orders, Guid companyId, Guid orderId,
        LinkedAdvanceGate whileOpen, CancellationToken cancellationToken)
    {
        FinancePurchaseOrderReadResultV1 answer;
        try
        {
            if (orders is null) return LinkedAdvanceGate.OrderUnavailable;
            answer = await orders.ReadAsync(companyId, orderId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return LinkedAdvanceGate.OrderUnavailable;
        }
        return answer switch
        {
            // proje kuralı: a linked order Purchasing cannot find does not free the advance;
            // it waits like an unreadable one, with its own reason.
            { Outcome: FinancePurchaseOrderReadOutcomeV1.NotFound } => LinkedAdvanceGate.OrderNotFound,
            { Outcome: FinancePurchaseOrderReadOutcomeV1.Found, Order: { } found }
                when found.CompanyId == companyId && found.PurchaseOrderId == orderId =>
                found.State switch
                {
                    // Still alive: its invoices may come and propose the offset.
                    FinancePurchaseOrderStateV1.Open or FinancePurchaseOrderStateV1.NotApproved => whileOpen,
                    FinancePurchaseOrderStateV1.Closed or FinancePurchaseOrderStateV1.Cancelled
                        or FinancePurchaseOrderStateV1.FullyInvoiced => LinkedAdvanceGate.Free,
                    // A state this Finance does not know yet: fail closed, temporarily.
                    _ => LinkedAdvanceGate.OrderUnavailable,
                },
            _ => LinkedAdvanceGate.OrderUnavailable,
        };
    }

    /// <summary>
    /// The one refund rule of proposal and approval. FNS-D263: a receipt marked as an advance's refund lowers
    /// that advance alone, by its frozen part. The money nobody marked (<see cref="RefundCreditAsync"/>) is spread over what
    /// the account's advances in the currency still have — order-linked ones first, in link order — each taking at most
    /// that. An advance's usable part is its unallocated part less its share, so the account's total usable is the advances'
    /// unallocated total less the refunds, never a refund taken off each advance again. Null when an amount is unreadable.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, FinanceExactDecimalText>?> RefundSharesAsync(FinanceDbContext database,
        Guid companyId, Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        if (await RefundCreditAsync(database, companyId, companyAccountId, currencyId, cancellationToken) is not { } refund
            || await FinanceAdvanceRefundsV1.OpenAdvancesAsync(database, companyId, companyAccountId, currencyId, cancellationToken)
                is not { } advances)
            return null;
        var spread = SpreadRefund(advances.Select(x => (x.PaymentId, x.Left)).ToList(), refund);
        return advances.ToDictionary(x => x.PaymentId, x => spread[x.PaymentId].Add(x.Refunded));
    }

    /// <summary>Pure part of <see cref="RefundSharesAsync"/>: the refund taken off the advances in the given order.</summary>
    internal static IReadOnlyDictionary<Guid, FinanceExactDecimalText> SpreadRefund(
        IReadOnlyList<(Guid PaymentId, FinanceExactDecimalText Unallocated)> advancesInLinkOrder, FinanceExactDecimalText refund)
    {
        var shares = new Dictionary<Guid, FinanceExactDecimalText>();
        var left = refund;
        foreach (var (paymentId, unallocated) in advancesInLinkOrder)
        {
            var share = unallocated.CompareTo(left) <= 0 ? unallocated : left;
            shares[paymentId] = share;
            left = left.Subtract(share);
        }
        return shares;
    }

    /// <summary>
    /// ASSUMPTION-AG043-REFUND-1, narrowed by FNS-D263: the supplier account's unallocated
    /// incoming money in the currency that nobody marked — it may be an advance paid back, so an offset waits for it. A
    /// marked refund's own part is not in it; an approved reversal or a rejected cash receipt has none. Null when an amount
    /// is unreadable.
    /// </summary>
    internal static async Task<FinanceExactDecimalText?> RefundCreditAsync(FinanceDbContext database, Guid companyId,
        Guid companyAccountId, Guid currencyId, CancellationToken cancellationToken) =>
        (await FinanceAdvanceRefundsV1.UnmarkedAsync(database, companyId, companyAccountId, currencyId, cancellationToken))?.Total;

    /// <summary>
    /// P3-2: a proposal nothing of which can ever be approved closes with its one reason (status Rejected,
    /// <see cref="FinanceSupplierAdvanceCodesV1.Stale"/> as the decision reason) in the same save as the refusal's receipt
    /// and audit; the answer is the stale refusal. A temporary shortfall (a smaller amount, a pending refund) never closes it.
    /// </summary>
    private async Task<FinanceSupplierAdvanceCommandResultV1> CloseInvalidAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, SupplierAdvanceOffsetProposalRow row, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var before = JsonSerializer.Serialize(View(row), Json);
        var versionBefore = row.Version;
        row.Status = SupplierAdvanceOffsetProposalStatuses.Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = FinanceSupplierAdvanceCodesV1.Stale;
        row.Version = checked(row.Version + 1);
        var refusal = Refused(context, CommandOutcome.VersionConflict, FinanceSupplierAdvanceCodesV1.Stale);
        AddCommand(context, metadata, command, payload, refusal);
        audit.Enqueue(Draft(context, metadata, envelopes.Approve, "finance.supplier-advance-offset.closed-invalid.v1",
            OffsetEntityType, row.Id.ToString("D"), "Close", versionBefore, row.Version, before,
            JsonSerializer.Serialize(View(row), Json), JsonSerializer.Serialize(new { reason = FinanceSupplierAdvanceCodesV1.Stale }, Json),
            "Tedarikçi avansı mahsup önerisi artık uygulanamadığı için kapandı"));
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApproveSupplierAdvanceOffset, refusal,
            cancellationToken);
    }

    private async Task<FinanceSupplierAdvanceCommandResultV1?> PriorAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var key = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await database.SupplierAdvanceCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == context.CompanyId && x.CommandName == command && x.KeyHash == key, cancellationToken);
        if (prior is null) return null;
        if (await FenceAsync(context, action, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload)
            return Refused(context, CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinanceSupplierAdvanceCommandResultV1>(prior.ResultJson, Json)
                ?? throw new JsonException();
            return stored with { Replayed = true };
        }
        catch (JsonException) { return Refused(context, CommandOutcome.Unavailable, FinanceSupplierAdvanceCodesV1.Unavailable); }
    }

    private void AddCommand(FinanceContext context, CommandMetadata metadata, string command, string payload,
        FinanceSupplierAdvanceCommandResultV1 result) =>
        database.SupplierAdvanceCommands.Add(new SupplierAdvanceCommandRow
        {
            CompanyId = context.CompanyId, CommandName = command, KeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId, PayloadHash = payload, ResultJson = JsonSerializer.Serialize(result, Json),
        });

    private async Task<FinanceSupplierAdvanceCommandResultV1> TerminalAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, FinanceSupplierAdvanceCommandResultV1 refusal, CancellationToken cancellationToken)
    {
        database.ChangeTracker.Clear();
        AddCommand(context, metadata, command, payload, refusal);
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApproveSupplierAdvanceOffset, refusal,
            cancellationToken);
    }

    private async Task<FinanceSupplierAdvanceCommandResultV1> SaveAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, FinanceAction action, FinanceSupplierAdvanceCommandResultV1 result,
        CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, action, cancellationToken) is { } fenced)
        {
            database.ChangeTracker.Clear();
            return Refused(context, fenced);
        }
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(database)) throw;
            database.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, command, payload, action, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, "concurrent_change");
        }
        return result;
    }

    private static AuditEventDraft Draft(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope,
        string eventType, string entityType, string entityId, string operation, long? versionBefore, long versionAfter,
        string before, string after, string? approvalContextJson, string reason) =>
        new(context.CompanyId, eventType, entityType, entityId, operation, versionBefore, versionAfter, AuditActorTypes.User,
            context.ActorId, envelope.PermissionCode, envelope.RoleCodes, before, after, reason, approvalContextJson,
            AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey);

    /// <summary>The action's own name plus the party ledger amount reads (advances and offsets show amounts).</summary>
    private async Task<CommandOutcome?> FenceAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return CommandOutcome.Denied;
        foreach (var required in new[] { action, FinanceAction.ReadPartyLedger, FinanceAction.ReadPartyLedgerAmount })
        {
            var decision = await permissions.CheckAsync(context, required, null, cancellationToken);
            if (!Same(context)) return CommandOutcome.Denied;
            if (decision != PermissionDecision.Allowed)
                return decision == PermissionDecision.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable;
        }
        return null;
    }

    private bool Same(FinanceContext context) => context is not null && company.IsResolved
        && company.CompanyId == context.CompanyId && context.CompanyId != Guid.Empty && user.IsAuthenticated
        && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId)
        && Text(context.ActorId, IdentityMaximumLength) && Text(context.CorrelationId, IdentityMaximumLength)
        && (context.CausationId is null || Text(context.CausationId, IdentityMaximumLength));

    private static bool Key(CommandMetadata? metadata) => metadata is not null && Text(metadata.IdempotencyKey, IdentityMaximumLength);

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();

    private static bool Version(string? text, out long version)
    {
        version = 0;
        return text is { Length: > 0 and <= 19 } && text[0] != '0' && text.All(char.IsAsciiDigit)
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1;
    }

    /// <summary>A stable id from two ids, so a retried admission proposes the same row and an approval the same allocation.</summary>
    internal static Guid Derive(Guid first, Guid second)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"ag043:{first:N}:{second:N}"));
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes.AsSpan(0, 16));
    }

    internal static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    internal static FinanceSupplierAdvanceLinkViewV1 View(SupplierAdvanceLinkRow row) => new(row.CompanyId, row.PaymentId,
        row.PurchaseOrderId, row.PurchaseOrderVersion, row.ProformaDocumentId, row.PartyId, row.CompanyAccountId, row.CurrencyId,
        row.LinkedBy, row.LinkedAtUtc, row.Version.ToString(CultureInfo.InvariantCulture));

    internal static FinanceSupplierAdvanceOffsetViewV1 View(SupplierAdvanceOffsetProposalRow row) => new(row.Id, row.CompanyId,
        row.PaymentId, row.OpenItemId, row.InvoiceId, row.PurchaseOrderId, row.PartyId, row.CompanyAccountId, row.CurrencyId,
        row.ProposedAmountText, (FinanceSupplierAdvanceOffsetStatusV1)row.Status, row.ApprovedAmountText, row.AllocationId,
        row.ProposedBy, row.ProposedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason,
        row.Version.ToString(CultureInfo.InvariantCulture));

    private static FinanceSupplierAdvanceCommandResultV1 Refused(FinanceContext context, CommandOutcome outcome, string? code = null) =>
        new(outcome, null, null, code, false, context?.CorrelationId);

    private static FinanceExactDecimalText Zero()
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var zero);
        return zero;
    }
}

public sealed record FinanceSupplierAdvanceEnvelopes(FinanceAuditEnvelope Link, FinanceAuditEnvelope Approve);

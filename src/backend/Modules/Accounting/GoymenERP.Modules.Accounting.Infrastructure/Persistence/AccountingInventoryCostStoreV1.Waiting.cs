using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingInventoryCostStoreV1
{
    private const int WaitingStatus = (int)AccountingSourceDocumentAdmissionStatusV1.Waiting;
    private const string InboxActor = "inbox." + AccountingInventoryCostInboxV1.ConsumerName;

    /// <summary>
    /// A sale whose stock cost is unknown is held and its delivery ends; every other missing proof is still retried. The hold is
    /// committed before the cost is read once more: a completion event that ran in between found no held sale and does not come again.
    /// </summary>
    public async Task AcceptAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.EventType == AccountingWaitingInventoryCostV1.ShipmentCostCompletedEventType)
        {
            await OfferShipmentAsync(AccountingWaitingInventoryCostV1.ReadCompleted(envelope, Company()), cancellationToken);
        }
        else if (!await TryAcceptAsync(envelope, cancellationToken) && await HoldAsync(envelope, cancellationToken))
        {
            await TryAcceptAsync(envelope, cancellationToken);
        }
    }

    public async Task<AccountingWaitingInventoryCostAnswerV1?> OfferAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default)
    {
        var captured = Company();
        var held = await Held().Where(x => x.SourceDocumentId == sourceDocumentId).Select(x => x.RequestJson).SingleOrDefaultAsync(cancellationToken);
        RequireCompany(captured);
        if (AccountingWaitingInventoryCostV1.Thaw(held, captured) is not { } envelope) return null;
        return await OfferHeldAsync(envelope, cancellationToken) ? new(true, AccountingWaitingInventoryCostV1.Proposed)
            : new(false, AccountingWaitingInventoryCostV1.CostUnavailable);
    }

    private IQueryable<AccountingSourceDocumentAdmissionRow> Held() => db.SourceDocumentAdmissions.AsNoTracking()
        .Where(x => x.DocumentKind == AccountingWaitingInventoryCostV1.DocumentKind && x.Status == WaitingStatus)
        .StillWaiting(db.InventoryCostSources).NotCancelled(db.SourceInvoiceCancellations);

    private async Task OfferShipmentAsync(AccountingShipmentCostCompletedEventV1 completed, CancellationToken token)
    {
        var shipment = completed.ShipmentId.ToString("D");
        var held = await Held().Where(x => x.RequestJson!.Contains(shipment)).OrderBy(x => x.FirstAttemptedAtUtc).ThenBy(x => x.SourceDocumentId)
            .Select(x => x.RequestJson).ToListAsync(token);
        RequireCompany(completed.CompanyId);
        foreach (var envelope in held.Select(x => AccountingWaitingInventoryCostV1.Thaw(x, completed.CompanyId)).OfType<WorkInboxEventV1>())
        {
            if (AccountingWaitingInventoryCostV1.ReadSale(envelope).Lines?.Any(x => x?.ShipmentSource?.ShipmentId == completed.ShipmentId) == true)
                await OfferHeldAsync(envelope, token);
        }
    }

    private async Task<bool> OfferHeldAsync(WorkInboxEventV1 envelope, CancellationToken token)
    {
        if (await TryAcceptAsync(envelope, token)) return true;
        await HoldAsync(envelope, token);
        return false;
    }

    private async Task<bool> TryAcceptAsync(WorkInboxEventV1 envelope, CancellationToken token)
    {
        try
        {
            await AcceptSourceAsync(envelope, token);
            return true;
        }
        catch (AccountingInvoiceJournalRetryException exception) when (exception.Reason == AccountingWaitingInventoryCostV1.CostUnavailable
            && envelope.EventType == AccountingInventoryCostInboxV1.SalesEventType)
        {
            return false;
        }
    }

    /// <summary>True when the sale is held for the first time; otherwise only its attempt facts change.</summary>
    private async Task<bool> HoldAsync(WorkInboxEventV1 envelope, CancellationToken token)
    {
        var captured = Company();
        var sale = AccountingWaitingInventoryCostV1.ReadSale(envelope);
        var id = AccountingWaitingInventoryCostV1.DocumentId(sale.InvoiceId, sale.Version);
        var hash = AccountingInventoryCostSourceValidationV1.Sha256(envelope.PayloadJson);
        var metadata = new AccountingCommandMetadata(InboxActor, InboxActor, [], envelope.CorrelationId,
            envelope.CausationId ?? envelope.EventId.ToString("D"), envelope.EventId.ToString("D"), SourceChannels.System);
        return await Atomic(metadata, null, async () =>
        {
            var now = clock.GetUtcNow();
            var row = await db.SourceDocumentAdmissions.SingleOrDefaultAsync(x => x.SourceDocumentId == id, token);
            RequireCompany(captured);
            var added = row is null;
            if (row is null)
            {
                row = new AccountingSourceDocumentAdmissionRow
                {
                    CompanyId = captured, SourceDocumentId = id, DocumentKind = AccountingWaitingInventoryCostV1.DocumentKind,
                    InvoiceId = sale.InvoiceId, FinalizedVersion = sale.Version, SourceActorId = Guid.Parse(sale.FinalizedBy!),
                    IdempotencyKeyHash = AccountingInventoryCostSourceValidationV1.Sha256(AccountingWaitingInventoryCostV1.DocumentKind + "|" + envelope.EventId.ToString("D")),
                    RequestHash = hash, RequestJson = AccountingWaitingInventoryCostV1.Freeze(envelope), Status = WaitingStatus,
                    ReasonCode = AccountingWaitingInventoryCostV1.CostUnavailable, AttemptCount = 1, Version = 1, FirstAttemptedAtUtc = now, CreatedAtUtc = now,
                };
                db.SourceDocumentAdmissions.Add(row);
            }
            else
            {
                if (row.RequestHash != hash) throw Refuse("inventory_cost_source_conflict");
                row.AttemptCount = checked(row.AttemptCount + 1);
                row.Version += 1;
            }

            row.LastAttemptedAtUtc = now;
            row.CorrelationId = envelope.CorrelationId;
            row.UpdatedAtUtc = now;
            audit.Enqueue(new AuditEventDraft(captured, "accounting.inventory-cost.waiting.v1", "Accounting.SourceDocumentAdmission",
                id.ToString("D"), "waiting", added ? null : row.Version - 1, row.Version, AuditActorTypes.System, InboxActor, InboxActor, [], "{}",
                Encode(new { row.SourceDocumentId, row.DocumentKind, row.InvoiceId, row.FinalizedVersion, row.ReasonCode, row.AttemptCount, row.Version }),
                "Satılan malın maliyeti bekleniyor; tutar yazılmadı.", Encode(new { envelope.EventId, PayloadHash = hash }),
                AuditAiInvolvement.None, null, SourceChannels.System, null, null, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            return added;
        }, token);
    }
}

internal static class AccountingWaitingInventoryCostQueryV1
{
    /// <summary>A held sale stops waiting when its cost source exists; that row is the only record of it, so the two can never disagree.</summary>
    internal static IQueryable<AccountingSourceDocumentAdmissionRow> StillWaiting(this IQueryable<AccountingSourceDocumentAdmissionRow> rows,
        IQueryable<AccountingInventoryCostSourceRow> sources) => rows.Where(row => row.DocumentKind != AccountingWaitingInventoryCostV1.DocumentKind
            || !sources.Any(x => x.CompanyId == row.CompanyId && x.Kind == (int)AccountingInventoryCostKindV1.SalesInvoicedShipment
                && x.InvoiceId == row.InvoiceId && x.InvoiceVersion == row.FinalizedVersion));

    /// <summary>A document cancelled before it got a voucher never makes one, so it no longer waits; its row and its cancellation stay as they are.
    /// A held sales cost is cancelled with its sales invoice, whose cancellation carries the invoice's own kind.</summary>
    internal static IQueryable<AccountingSourceDocumentAdmissionRow> NotCancelled(this IQueryable<AccountingSourceDocumentAdmissionRow> rows,
        IQueryable<AccountingSourceInvoiceCancellationRow> cancellations) => rows.Where(row => !cancellations.Any(x => x.CompanyId == row.CompanyId
            && x.DocumentKind == (row.DocumentKind == AccountingWaitingInventoryCostV1.DocumentKind ? AccountingSourceDocumentKindsV1.SalesInvoice : row.DocumentKind)
            && x.InvoiceId == row.InvoiceId && x.FinalizedVersion == row.FinalizedVersion));
}

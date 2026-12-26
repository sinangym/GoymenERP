using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALS-D162 (ASSUMPTION-ALSD162-1): whoever may match the invoice answers whether the invoiced pieces weigh the same; whoever may approve an
/// invoice difference approves the kilograms, never their own entry. No new permission.
/// </summary>
public sealed partial class PurchaseIncomingInvoiceWorkflow
{
    public async Task<PurchaseInvoiceWeightSharesViewV1> ReadWeightSharesAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Read, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, cancellationToken, invoiceId);
        PurchaseInvoiceWeightSharesFactsV1? facts;
        try { facts = invoiceId == Guid.Empty ? null : await Weights().ReadWeightSharesAsync(invoiceId, cancellationToken); }
        catch (InvalidOperationException) { await FenceAsync(scope, cancellationToken); throw new PurchasingServiceException(503, "service_unavailable"); }
        await FenceAsync(scope, cancellationToken);
        return PurchaseInvoiceWeightShareWireV1.View(facts ?? throw new PurchasingServiceException(404, "not_found"), scope.Actor);
    }

    public async Task<PurchaseInvoicePendingWeightsV1> ReadPendingWeightsAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Read, cancellationToken);
        PurchaseInvoicePendingWeightsV1 pending;
        try { pending = await records.ReadVisibleAsync(scope.Company, scope.Actor, visibility =>
            Weights().ReadPendingWeightsAsync(scope.Actor, visibility, cancellationToken), cancellationToken); }
        catch (InvalidOperationException) { await FenceAsync(scope, cancellationToken); throw new PurchasingServiceException(503, "service_unavailable"); }
        await FenceAsync(scope, cancellationToken);
        return pending;
    }

    public async Task<PurchaseInvoiceWeightShareCommandResponseV1> AnswerWeightAsync(Guid invoiceId, PurchaseInvoiceWeightAnswerRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Match, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, cancellationToken, invoiceId);
        return await AppendWeightAsync(scope, invoiceId, new(request.InvoiceLineId, request.GoodsAcceptanceId, request.GoodsAcceptanceLineId, request.AdjustmentId), PurchaseInvoiceWeightShareCommandsV1.Answer,
            request, metadata, (invoice, share, ledger) => request.AdjustmentId is not null
                ? ledger.AnswerReturn(PurchaseInvoiceWeightShareWireV1.Version(request.ExpectedVersion), PurchaseInvoiceWeightShareWireV1.Answer(request), scope.Actor, time.GetUtcNow())
                : ledger.Answer(PurchaseInvoiceWeightShareWireV1.Version(request.ExpectedVersion),
                PurchaseInvoiceWeightShareWireV1.Answer(request), share.EqualShareKg,
                invoice.FinalizedAtUtc is not null, scope.Actor, time.GetUtcNow()), cancellationToken);
    }

    public async Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideWeightAsync(Guid invoiceId, PurchaseInvoiceWeightDecisionRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, cancellationToken, invoiceId);
        return await AppendWeightAsync(scope, invoiceId, new(request.InvoiceLineId, request.GoodsAcceptanceId, request.GoodsAcceptanceLineId, request.AdjustmentId), PurchaseInvoiceWeightShareCommandsV1.Decide,
            request, metadata, (_, share, ledger) => ledger.Decide(PurchaseInvoiceWeightShareWireV1.Version(request.ExpectedVersion), request.Approve,
                request.Reason, share.EqualShareKg, scope.Actor, time.GetUtcNow()), cancellationToken);
    }

    private async Task<PurchaseInvoiceWeightShareCommandResponseV1> AppendWeightAsync(Scope scope, Guid invoiceId, PurchaseInvoiceWeightShareKeyV1 key,
        string command, object request, PurchasingCommandMetadata metadata,
        Func<PurchaseIncomingInvoiceSnapshot, PurchaseInvoiceWeightShareFactsV1, PurchaseInvoiceWeightLedger, PurchaseInvoiceWeightStep> step, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (invoiceId == Guid.Empty) throw new PurchasingServiceException(404, "not_found");
        var hash = PurchasingRequestHash.Compute(command, invoiceId, request); var envelope = Envelope(scope, metadata);
        await FenceAsync(scope, token);
        try
        {
            var result = await Weights().FindWeightAttemptAsync(invoiceId, command, envelope, hash, token);
            if (result is null)
            {
                try
                {
                    result = await Weights().AppendWeightStepAsync(invoiceId, key, command, envelope, hash, step,
                        cancellationToken => FenceAsync(scope, cancellationToken), token);
                }
                catch (PurchasingVersionConflictException) { result = await RefusedAsync(PurchasingProblemCodesV1.VersionConflict); }
                catch (PurchasingRuleException exception) { result = await RefusedAsync(exception.Code); }
            }

            await FenceAsync(scope, token);
            if (result is null) throw new PurchasingServiceException(404, "not_found");
            if (result.Refusal is { } refusal) throw new PurchasingServiceException(refusal.Status, refusal.Code, refusal.Errors, result.IsReplay, result.OriginalCorrelationId);
            return new(PurchaseInvoiceWeightShareWireV1.View(result.Facts!, scope.Actor), result.IsReplay, result.OriginalCorrelationId);
        }
        catch (Exception exception) when (exception is ArgumentException or System.Text.Json.JsonException)
        { throw new PurchasingServiceException(400, "validation_failed"); }
        catch (PurchasingStoreException exception) { await FenceAsync(scope, token); throw Map(exception); }

        async Task<PurchaseInvoiceWeightShareWriteResultV1> RefusedAsync(string code)
        {
            var retained = await store.RecordIncomingInvoiceRefusalAsync(command, envelope, hash, new(409, code, [new("weight", code)]),
                cancellationToken => FenceAsync(scope, cancellationToken), token);
            return new(null, retained.Refusal, retained.IsReplay, retained.OriginalCorrelationId);
        }
    }

    private IPurchaseInvoiceWeightShareStoreV1 Weights() => weights ?? throw new PurchasingServiceException(503, "service_unavailable");
}

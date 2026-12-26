using System.Globalization;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// ALS-D170 (FNS-D281): when neither the return's own split nor the receipt's invoices say which goods went back, who records supplier returns
/// writes both parts from the documents and another person with <c>purchasing.orders.approve</c> decides. Nothing reads the parts before that.
/// </summary>
public sealed partial class PurchasingService : IPurchaseReturnShareServiceV1
{
    private IPurchaseReturnShareStoreV1 ReturnShares => store as IPurchaseReturnShareStoreV1 ?? throw new PurchasingServiceException(503, "service_unavailable");

    public async Task<PurchaseReturnSharesViewV1> GetReturnSharesAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        await RequireVisibleOrderAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
        return await ReturnSharesViewAsync(scope, bindings.ReadPermission, orderId, cancellationToken);
    }

    public Task<PurchaseReturnShareResponseV1> RequestReturnShareAsync(Guid orderId, RequestPurchaseReturnShareV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReturnShareCommandAsync(orderId, PurchasingCommands.ReturnShareRequestV1, bindings.SupplierReturnPermission, request, metadata, (envelope, hash, fence, token) =>
        {
            var invoiced = Part(request.InvoicedQuantity, "invoicedQuantity"); var uninvoiced = Part(request.UninvoicedQuantity, "uninvoicedQuantity");
            return ReturnShares.RequestReturnShareAsync(orderId, ParseVersion(request.ExpectedVersion), request.SupplierReturnId, source =>
            {
                if (source is null || source.GoodsAcceptanceId != request.GoodsAcceptanceId) throw new PurchasingServiceException(404, "not_found");
                if (source.Uninvoiced is not null || source.Room is not { } room)
                    throw new PurchasingRuleException(PurchaseReturnShares.AlreadyKnown, "İadenin faturalı ve faturasız payı kayıtlardan zaten biliniyor.");
                var claim = PurchaseReturnShares.Claim(source.SupplierReturnId, source.GoodsAcceptanceId, room, invoiced, uninvoiced, request.DispatchNo, request.InvoiceIds);
                PurchaseReturnShares.RequireStill(claim, room, source.BilledAgain);
                return claim;
            }, request.Reason, envelope, hash, fence, token);
        }, cancellationToken);

        static decimal Part(string text, string field) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            && decimal.Round(value, PurchaseIncomingInvoice.MaximumStoredScale) == value ? value
            : throw new PurchasingServiceException(422, "validation_failed", [new(field, "quantity_invalid")]);
    }

    public Task<PurchaseReturnShareResponseV1> DecideReturnShareAsync(Guid orderId, Guid claimId, DecidePurchaseReturnShareV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReturnShareCommandAsync(orderId, PurchasingCommands.ReturnShareDecideV1, bindings.ApprovePermission, new { claimId, request }, metadata,
            (envelope, hash, fence, token) => ReturnShares.DecideReturnShareAsync(orderId, claimId, request, envelope, hash, fence, token), cancellationToken);
    }

    private async Task<PurchaseReturnShareResponseV1> ReturnShareCommandAsync(Guid orderId, string command, string? permission, object hashed, PurchasingCommandMetadata metadata,
        Func<PurchasingWriteEnvelope, string, Func<CancellationToken, Task>, CancellationToken, Task<PurchaseReturnShareWriteV1?>> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(permission, cancellationToken);
        await RequireVisibleOrderAsync(scope, permission, orderId, cancellationToken);
        var hash = PurchasingRequestHash.Compute(command, orderId, hashed);
        var envelope = Envelope(scope, metadata, permission!);
        PurchaseReturnShareWriteV1? written;
        try
        {
            written = await ReturnShares.FindReturnShareStepAsync(envelope, hash, cancellationToken);
            if (written is null)
            {
                // A recorded refusal of this key is repeated; the steps themselves are found above.
                if (await FindReplayAsync(scope, permission, envelope, hash, command, cancellationToken) is { } earlier) ThrowIfRefusal(earlier);
                await FenceAsync(cancellationToken);
                written = await write(envelope, hash, FenceAsync, cancellationToken);
            }
        }
        catch (PurchasingVersionConflictException) { return await RefusedAsync(PurchasingProblemCodesV1.VersionConflict, "expectedVersion", "version_conflict"); }
        // What the person can put right in the form is not kept under the key.
        catch (PurchasingRuleException exception) when (exception.Code is PurchaseReturnShares.Exceeds or PurchaseReturnShares.EvidenceMissing)
        { throw new PurchasingServiceException(422, exception.Code, [new("invoicedQuantity", exception.Code)]); }
        catch (PurchasingRuleException exception) when (exception.Code.StartsWith("purchasing_return_share_", StringComparison.Ordinal))
        { return await RefusedAsync(exception.Code, "supplierReturnId", exception.Code); }
        catch (PurchasingStoreException exception) { throw Store(exception); }

        if (written is null) throw new PurchasingServiceException(404, "not_found");
        return new(written.ClaimId, await ReturnSharesViewAsync(scope, permission, orderId, cancellationToken), written.IsReplay, written.OriginalCorrelationId);

        Task FenceAsync(CancellationToken token) => RequireStillAsync(scope, permission, token);

        Task<PurchaseReturnShareResponseV1> RefusedAsync(string code, string field, string fieldCode) => TerminalAsync<PurchaseReturnShareResponseV1>(scope, permission,
            envelope, hash, command, new PurchasingTerminalRefusal(409, code, [new(field, fieldCode)]),
            _ => throw new PurchasingServiceException(409, PurchasingProblemCodesV1.ConcurrentChange), cancellationToken);
    }

    private async Task<PurchaseReturnSharesViewV1> ReturnSharesViewAsync(Scope scope, string? permission, Guid orderId, CancellationToken cancellationToken)
    {
        var facts = await GuardedAsync(scope, permission, () => ReturnShares.ReadReturnSharesAsync(orderId, cancellationToken), cancellationToken)
            ?? throw new PurchasingServiceException(404, "not_found");
        var writing = await MayAsync(bindings.SupplierReturnPermission); var approving = await MayAsync(bindings.ApprovePermission);
        await RequireStillAsync(scope, permission, cancellationToken);
        var order = facts.Parent.Order; var reader = scope.ActorId.Trim();
        var lines = order.Lines.Select((line, index) => (Line: line, LineNo: index + 1)).ToDictionary(item => item.Line.Id);
        return new(order.Id, Text(order.Version), writing, [.. facts.Returns.Select(source => (Source: source,
                Claims: facts.Claims.Where(claim => claim.Claim.SupplierReturnId == source.SupplierReturnId).ToArray()))
            .Where(item => item.Source.Room is not null || item.Claims.Length > 0).Select(item => View(item.Source, item.Claims))
            .OrderBy(item => item.LineNo).ThenBy(item => item.SupplierReturnId)]);

        async Task<bool> MayAsync(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var measured = await authority.RevalidatePermissionScopeAsync(name, scope.CompanyId, cancellationToken);
            return measured.IsGranted && measured.IsCompanyWide;
        }

        static string Amount(decimal value) => PurchaseAcceptanceParticipantContractV1.FormatQuantity(value);

        PurchaseReturnShareReturnV1 View(PurchaseReturnShareSourceV1 source, PurchaseReturnShareRecordV1[] claims)
        {
            var (line, lineNo) = lines[source.OrderLineId];
            var state = claims.Any(claim => claim.Approved is null) ? PurchaseReturnShareStatesV1.Waiting
                : source.Declared ? PurchaseReturnShareStatesV1.Approved
                : source.Uninvoiced is null ? PurchaseReturnShareStatesV1.Unknown : PurchaseReturnShareStatesV1.Known;
            return new(source.SupplierReturnId, source.GoodsAcceptanceId, line.Id, lineNo, line.ProductId, line.UnitId, Amount(source.Quantity), source.RecordedAtUtc, state,
                Amount(source.Room?.MaximumInvoiced ?? source.Quantity - source.Uninvoiced!.Value), Amount(source.Room?.MaximumUninvoiced ?? source.Uninvoiced!.Value),
                [.. (source.Room?.Invoices ?? []).Where(invoice => !invoice.LeftReturnOut)
                    .Select(invoice => new PurchaseReturnShareInvoiceViewV1(invoice.InvoiceId, invoice.DocumentNo, invoice.InvoiceDate, Amount(invoice.Quantity)))],
                [.. claims.Select(claim => Item(source, claim))]);
        }

        PurchaseReturnShareItemV1 Item(PurchaseReturnShareSourceV1 source, PurchaseReturnShareRecordV1 item)
        {
            var waiting = item.Approved is null; var claim = item.Claim;
            var changed = waiting && (source.Room is not { } room || !PurchaseReturnShares.IsStill(claim, room) || source.BilledAgain > claim.Invoiced);
            return new(item.ClaimId, item.Approved switch { null => "Requested", true => "Approved", false => "Refused" }, Amount(claim.Invoiced), Amount(claim.Uninvoiced),
                claim.DispatchNo, claim.InvoiceIds, item.Reason, item.RequestedAtUtc, item.DecisionReason, item.DecidedAtUtc, changed,
                approving && waiting && !changed && IndependentPersonV1.MayDecide(reader, [item.RequestedBy]), approving && waiting);
        }
    }
}

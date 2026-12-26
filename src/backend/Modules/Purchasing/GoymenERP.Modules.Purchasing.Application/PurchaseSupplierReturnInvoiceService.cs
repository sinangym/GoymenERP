using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>
/// AG-080: the commands of the supplier return invoice. Purchasing commits first and offers the frozen document to Finance
/// afterwards; a refused or missing Finance answer leaves it FinancePending and is reported, never taken as accepted. No amount is
/// accepted from the caller: the official document's lines are only compared with the calculated ones.
/// </summary>
public sealed class PurchaseSupplierReturnInvoiceService(ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority,
    ICorrelationContext correlation, IPurchaseSupplierReturnInvoiceStoreV1 store, IPurchaseSupplierReturnFinancePortV1? finance = null,
    IPurchaseIncomingInvoiceDiagnosticsV1? diagnostics = null, IPurchasingRecordGateV1? records = null) : IPurchaseSupplierReturnInvoiceServiceV1
{
    private const int PageSize = 25;
    private const int MaximumPage = 10_000;
    private const int MaximumAnswerWrites = 3;

    public async Task<PurchaseSupplierReturnInvoicePageV1> ListAsync(Guid? originalInvoiceId, string? status, int pageIndex,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Read, cancellationToken);
        PurchaseSupplierReturnInvoiceStatus? wanted = null;
        if (status is not null)
            wanted = Enum.GetValues<PurchaseSupplierReturnInvoiceStatus>().Cast<PurchaseSupplierReturnInvoiceStatus?>()
                .FirstOrDefault(value => value.ToString() == status) ?? throw Invalid();
        if (pageIndex is < 0 or > MaximumPage || originalInvoiceId == Guid.Empty) throw Invalid();
        var rows = await ReadOwnAsync(scope, () => records.ReadVisibleAsync(scope.Company, scope.Actor, visibility =>
            store.ListAsync(originalInvoiceId, wanted, visibility, pageIndex * PageSize, PageSize + 1, cancellationToken), cancellationToken), cancellationToken);
        return new(pageIndex, rows.Count > PageSize, rows.Take(PageSize).Select(row => View(row, scope.Company)).ToArray());
    }

    public async Task<PurchaseSupplierReturnInvoiceViewV1> ReadAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Read, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        return View(await FindAsync(scope, returnInvoiceId, cancellationToken), scope.Company);
    }

    public async Task<PurchaseSupplierReturnInvoiceCandidatesV1> CandidatesAsync(Guid originalInvoiceId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, cancellationToken);
        await RequireVisibleInvoiceAsync(scope, originalInvoiceId, cancellationToken);
        if (originalInvoiceId == Guid.Empty) throw NotFound();
        return new(originalInvoiceId, await ReadOwnAsync(scope, () => store.CandidatesAsync(originalInvoiceId, cancellationToken), cancellationToken) ?? throw NotFound());
    }

    public async Task<PurchaseSupplierReturnAwaitingInvoicePageV1> AwaitingAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseIncomingInvoicePermissionNamesV1.Read, cancellationToken);
        if (pageIndex is < 0 or > MaximumPage) throw Invalid();
        var rows = await ReadOwnAsync(scope, () => records.ReadVisibleAsync(scope.Company, scope.Actor, visibility =>
            store.AwaitingAsync(visibility, pageIndex * PageSize, PageSize + 1, cancellationToken), cancellationToken), cancellationToken);
        return new(pageIndex, rows.Count > PageSize, rows.Take(PageSize).ToArray());
    }

    public async Task<PurchaseSupplierReturnInvoiceInstallmentsV1> InstallmentsAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var invoice = PurchaseSupplierReturnInvoice.Restore(await FindAsync(scope, returnInvoiceId, cancellationToken));
        if (invoice.Status is not (PurchaseSupplierReturnInvoiceStatus.Approved or PurchaseSupplierReturnInvoiceStatus.FinancePending))
            throw new PurchasingServiceException(409, PurchaseSupplierReturnInvoice.StateConflict);
        if (finance is null) throw Unavailable();
        PurchaseSupplierReturnInstallmentAnswerV1? answer;
        try
        {
            answer = await finance.ReadInstallmentsAsync(new(scope.Company, scope.Actor, correlation.CorrelationId, correlation.CausationId, invoice.Id,
                invoice.Original.InvoiceId, invoice.Original.Version.ToString(CultureInfo.InvariantCulture),
                PurchaseSupplierReturnInvoiceWireV1.Money(invoice.Amounts!.Payable, invoice.Original.MoneyScale)), cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            diagnostics?.FinanceHandoffFailed(scope.Company, invoice.Id, "supplier_return_installments", exception);
            answer = null;
        }

        await FenceAsync(scope, cancellationToken);
        return answer switch
        {
            { Outcome: PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, Installments: { Installments: not null } installments } => installments,
            { Outcome: PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused } => throw new PurchasingServiceException(409, PurchaseSupplierReturnInvoice.FinanceRefused,
                [new("finance", answer.Reason)]),
            _ => throw Unavailable(),
        };
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> CreateAsync(PurchaseSupplierReturnInvoiceCreateRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, cancellationToken);
        if (request.OriginalInvoiceId == Guid.Empty || request.Lines is not { Count: > 0 and <= PurchaseSupplierReturnInvoice.MaximumLines }
            || request.Lines.Any(line => line?.Shares is not { Count: > 0 } || line.OriginalInvoiceLineId == Guid.Empty
                || line.Shares.Any(share => share is null || share.SupplierReturnId == Guid.Empty || share.SupplierReturnLineId == Guid.Empty
                    || !PurchaseSupplierReturnInvoice.ValidQuantityReason(share.QuantityReason))))
            throw Invalid();
        await RequireVisibleInvoiceAsync(scope, request.OriginalInvoiceId, cancellationToken);
        var lines = request.Lines.Select((line, index) => new PurchaseSupplierReturnInvoiceLineRequestV1(Guid.NewGuid(), index + 1, line.OriginalInvoiceLineId,
            line.Shares.Select(share => new PurchaseSupplierReturnInvoiceShareRequestV1(share.SupplierReturnId, share.SupplierReturnLineId,
                Positive(share.Quantity), Positive(share.QuantityKg), share.QuantityReason)).ToArray())).ToArray();
        return await ExecuteAsync(scope, Guid.Empty, PurchaseSupplierReturnInvoiceCommandsV1.Create, request, metadata, async (envelope, hash) =>
            await store.CreateAsync(Guid.NewGuid(), request.OriginalInvoiceId, lines, envelope, hash, token => FenceAsync(scope, token), cancellationToken),
            cancellationToken);
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RepriceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceVersionRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        return await ExecuteAsync(scope, returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.Price, request, metadata, (envelope, hash) =>
            store.RepriceAsync(returnInvoiceId, expected, envelope, hash, token => FenceAsync(scope, token), cancellationToken), cancellationToken);
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> ApproveAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceVersionRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Approve, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        return await MutateAsync(scope, returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.Approve, request, metadata,
            (invoice, now) => invoice.Approve(expected, scope.Actor, now), cancellationToken);
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RecordDifferenceAsync(Guid returnInvoiceId,
        PurchaseSupplierReturnInvoiceDifferenceRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        var (identity, lines) = Official(request.Official);
        return await MutateAsync(scope, returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.RecordDifference, request, metadata,
            (invoice, now) => invoice.RecordDifference(expected, identity, lines, request.Reason, scope.Actor, now), cancellationToken);
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> CancelAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceCancelRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        return await MutateAsync(scope, returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.Cancel, request, metadata,
            (invoice, now) => invoice.Cancel(expected, scope.Actor, request.Reason, now), cancellationToken);
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> FinalizeAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceFinalizeRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        var (identity, lines) = Official(request.Official);
        var installments = Installments(request.Allocations);
        var committed = await MutateAsync(scope, returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.Finalize, request, metadata,
            (invoice, now) => invoice.Finalize(expected, identity, lines, scope.Actor, now, installments), cancellationToken);
        try
        {
            // The document is committed. Its current state, not the replayed one, decides whether Finance still has to be asked.
            var admitted = await AdmitAsync(scope, await FindAsync(scope, returnInvoiceId, cancellationToken), metadata, cancellationToken);
            return admitted with { IsReplay = committed.IsReplay, OriginalCorrelationId = committed.OriginalCorrelationId };
        }
        catch (OperationCanceledException) { throw; }
        catch (PurchasingServiceException exception) when (exception.Status is 401 or 403) { throw; }
        catch (Exception exception)
        {
            diagnostics?.FinanceHandoffFailed(scope.Company, returnInvoiceId, "supplier_return_after_finalization", exception);
            return committed with { FinanceOutcome = "unavailable" };
        }
    }

    public async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RetryFinanceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceFinanceRequestV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize, cancellationToken);
        await RequireVisibleAsync(scope, returnInvoiceId, cancellationToken);
        var expected = Version(request.ExpectedVersion);
        var installments = Installments(request.Allocations);
        var invoice = await FindAsync(scope, returnInvoiceId, cancellationToken);
        // An accepted document answers the same whatever version the caller still holds; nothing is offered or written twice.
        if (invoice.Status != PurchaseSupplierReturnInvoiceStatus.FinanceAccepted)
        {
            if (invoice.Version != expected) throw new PurchasingServiceException(409, PurchasingProblemCodesV1.VersionConflict);
            if (invoice.Status != PurchaseSupplierReturnInvoiceStatus.FinancePending)
                throw new PurchasingServiceException(409, PurchaseSupplierReturnInvoice.StateConflict);
            var current = PurchaseSupplierReturnInvoice.Restore(invoice);
            if (current.InstallmentChoices[^1].RefusalReason is not null)
            {
                await MutateAsync(scope, returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.ChooseInstallments, request, metadata,
                    (document, now) => document.ChooseInstallments(expected, installments, scope.Actor, now), cancellationToken);
                invoice = await FindAsync(scope, returnInvoiceId, cancellationToken);
            }
            else if (installments is not null && !current.IsCurrentChoice(installments))
                throw new PurchasingServiceException(409, PurchaseSupplierReturnInvoice.InstallmentsFixed,
                    [new("allocations", PurchaseSupplierReturnInvoice.InstallmentsFixed)]);
        }

        return await AdmitAsync(scope, invoice, metadata, cancellationToken);
    }

    private async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> AdmitAsync(Scope scope, PurchaseSupplierReturnInvoiceSnapshot snapshot,
        PurchasingCommandMetadata metadata, CancellationToken token)
    {
        if (snapshot.Status == PurchaseSupplierReturnInvoiceStatus.FinanceAccepted)
            return new(View(snapshot, scope.Company), true, metadata.CorrelationId, "admitted");
        // A refused choice is not offered again; the user first makes another one.
        if (snapshot.InstallmentChoices is [.., { RefusalReason: { } refused }])
            return new(View(snapshot, scope.Company), false, metadata.CorrelationId, Outcome(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused), refused);
        var document = PurchaseSupplierReturnInvoice.Restore(snapshot);
        var offer = PurchaseSupplierReturnFinanceOfferV1.From(document, scope.Actor, metadata.CorrelationId, metadata.CausationId);
        var answer = await AskFinanceAsync(scope, offer, token);
        // Finance holds an acceptance of this document with other content. Repeating an earlier stored choice finds it: Finance replays
        // the acceptance it already has, or refuses again; neither can accept the document a second time.
        int? earlier = null;
        for (var index = document.InstallmentChoices.Count - 2; index >= 0 && answer is
            { Outcome: PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, Reason: PurchaseSupplierReturnFinanceAnswerV1.AcceptedWithOtherContent }; index--)
        {
            earlier = index;
            offer = PurchaseSupplierReturnFinanceOfferV1.From(document, scope.Actor, metadata.CorrelationId, metadata.CausationId, index);
            answer = await AskFinanceAsync(scope, offer, token);
        }

        if (earlier is { } found && answer.Outcome == PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted)
            return await RecordAnswerAsync(scope, snapshot, PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance, offer, metadata,
                (invoice, now) => invoice.AcknowledgeFinance(invoice.Version, snapshot.Id, now, found), "admitted",
                PurchaseSupplierReturnFinanceAnswerV1.EarlierInstallmentsAccepted, token);
        if (earlier is not null) return new(View(snapshot, scope.Company), false, metadata.CorrelationId, Outcome(answer.Outcome), answer.Reason);
        if (answer.RefusesInstallments)
            return await RecordAnswerAsync(scope, snapshot, PurchaseSupplierReturnInvoiceCommandsV1.RefuseInstallments, offer, metadata,
                (invoice, now) => invoice.RefuseInstallments(invoice.Version, answer.Reason, now), Outcome(answer.Outcome), answer.Reason, token);
        if (answer.Outcome != PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted)
            return new(View(snapshot, scope.Company), false, metadata.CorrelationId, Outcome(answer.Outcome), answer.Reason);
        return await RecordAnswerAsync(scope, snapshot, PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance, offer, metadata,
            (invoice, now) => invoice.AcknowledgeFinance(invoice.Version, snapshot.Id, now), "admitted", null, token);
    }

    private async Task<PurchaseSupplierReturnFinanceAnswerV1> AskFinanceAsync(Scope scope, PurchaseSupplierReturnFinanceOfferV1 offer, CancellationToken token)
    {
        PurchaseSupplierReturnFinanceAnswerV1 answer;
        try
        {
            answer = finance is null ? PurchaseSupplierReturnFinanceAnswerV1.Unavailable
                : await finance.OfferAsync(offer, token) ?? PurchaseSupplierReturnFinanceAnswerV1.Unavailable;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            diagnostics?.FinanceHandoffFailed(scope.Company, offer.ReturnInvoiceId, "supplier_return_offer", exception);
            answer = PurchaseSupplierReturnFinanceAnswerV1.Unavailable;
        }

        await FenceAsync(scope, token);
        return answer;
    }

    /// <summary>
    /// Writes Finance's answer once. Another request may have written an answer meanwhile: the document is then read again. An acceptance
    /// is a fact, so it is written on whatever version still waits; a refusal is written only on the version it answered.
    /// </summary>
    private async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RecordAnswerAsync(Scope scope, PurchaseSupplierReturnInvoiceSnapshot snapshot,
        string command, PurchaseSupplierReturnFinanceOfferV1 offer, PurchasingCommandMetadata metadata,
        Action<PurchaseSupplierReturnInvoice, DateTimeOffset> write, string outcome, string? reason, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            var version = snapshot.Version;
            try
            {
                // Its own key per version and offer: whichever retry learns the answer writes it once, and a lost race never blocks the next.
                var written = await MutateAsync(scope, snapshot.Id, command,
                    new PurchaseSupplierReturnInvoiceVersionRequestV1(version.ToString(CultureInfo.InvariantCulture)),
                    metadata with { IdempotencyKey = $"return-answer:{snapshot.Id:N}:{version.ToString(CultureInfo.InvariantCulture)}:{offer.IdempotencyKey[^64..]}" },
                    (invoice, now) =>
                    {
                        if (invoice.Version != version) throw new PurchasingVersionConflictException(version, invoice.Version);
                        write(invoice, now);
                    }, token);
                return written with { FinanceOutcome = outcome, FinanceReason = reason };
            }
            catch (PurchasingServiceException exception) when (exception.Status == 409 && attempt <= MaximumAnswerWrites)
            {
                snapshot = await FindAsync(scope, snapshot.Id, token);
                if (snapshot.Status == PurchaseSupplierReturnInvoiceStatus.FinanceAccepted)
                    return new(View(snapshot, scope.Company), true, metadata.CorrelationId, "admitted");
                if (command == PurchaseSupplierReturnInvoiceCommandsV1.RefuseInstallments && snapshot.Version != version)
                    return new(View(snapshot, scope.Company), false, metadata.CorrelationId, outcome, reason);
            }
        }
    }

    private Task<PurchaseSupplierReturnInvoiceCommandResponseV1> MutateAsync(Scope scope, Guid id, string command, object request,
        PurchasingCommandMetadata metadata, Action<PurchaseSupplierReturnInvoice, DateTimeOffset> mutate, CancellationToken token) =>
        ExecuteAsync(scope, id, command, request, metadata, (envelope, hash) => store.MutateAsync(id, command, envelope, hash, (invoice, now) =>
        {
            if (invoice.CompanyId != scope.Company) throw Unavailable();
            mutate(invoice, now);
        }, cancellationToken => FenceAsync(scope, cancellationToken), token), token);

    /// <summary>Replay first, then one owner write; a rule refusal is kept for the key, a busy line or a race is not.</summary>
    private async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> ExecuteAsync(Scope scope, Guid id, string command, object request,
        PurchasingCommandMetadata metadata, Func<PurchasingWriteEnvelope, string, Task<PurchaseSupplierReturnInvoiceWriteResultV1?>> write, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var envelope = Envelope(scope, metadata);
        var hash = PurchasingRequestHash.Compute(command, id, request);
        try
        {
            if (await store.FindAttemptAsync(command, envelope, hash, token) is { } replay)
            {
                await FenceAsync(scope, token);
                return Result(replay, scope.Company, id);
            }

            if (id == Guid.Empty && command != PurchaseSupplierReturnInvoiceCommandsV1.Create) throw NotFound();
            string refusal;
            try
            {
                var written = await write(envelope, hash);
                await FenceAsync(scope, token);
                return Result(written ?? throw NotFound(), scope.Company, id);
            }
            catch (PurchasingVersionConflictException) { refusal = PurchasingProblemCodesV1.VersionConflict; }
            catch (PurchasingRuleException exception) { refusal = exception.Code; }

            var kept = await store.RecordRefusalAsync(command, envelope, hash, new(409, refusal, [new("invoice", refusal)]),
                cancellationToken => FenceAsync(scope, cancellationToken), token);
            await FenceAsync(scope, token);
            return Result(kept, scope.Company, id);
        }
        catch (ArgumentException) { throw Invalid(); }
        catch (PurchasingStoreException exception) { await FenceAsync(scope, token); throw Map(exception); }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException or OverflowException)
        { await FenceAsync(scope, token); throw Unavailable(exception); }
    }

    /// <summary>ROL-D60: seen by its preparer; a new one is prepared only from an invoice the person sees.</summary>
    private Task RequireVisibleAsync(Scope scope, Guid returnInvoiceId, CancellationToken token) =>
        records.RequireVisibleAsync(PurchasingRecordKindV1.SupplierReturnInvoice, scope.Company, scope.Actor, returnInvoiceId, token);

    private Task RequireVisibleInvoiceAsync(Scope scope, Guid invoiceId, CancellationToken token) =>
        records.RequireVisibleAsync(PurchasingRecordKindV1.IncomingInvoice, scope.Company, scope.Actor, invoiceId, token);

    private async Task<PurchaseSupplierReturnInvoiceSnapshot> FindAsync(Scope scope, Guid id, CancellationToken token) =>
        id == Guid.Empty ? throw NotFound() : await ReadOwnAsync(scope, () => store.FindAsync(id, token), token) ?? throw NotFound();

    private async Task<T> ReadOwnAsync<T>(Scope scope, Func<Task<T>> read, CancellationToken token)
    {
        try
        {
            var value = await read();
            await FenceAsync(scope, token);
            return value;
        }
        catch (PurchasingStoreException exception) { await FenceAsync(scope, token); throw Map(exception); }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException or ArgumentException or PurchasingRuleException)
        { await FenceAsync(scope, token); throw Unavailable(exception); }
    }

    private async Task<Scope> RequireAsync(string permission, CancellationToken token)
    {
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw new PurchasingServiceException(401, "unauthenticated");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw Forbidden();
        var companyId = company.CompanyId;
        var actor = user.UserId;
        string[] required = [permission, PurchasingPermissionManifestV1.OrdersPriceRead];
        AuthorityRevalidationBatch? image;
        try { image = await authority.RevalidatePermissionScopesAsync(required, companyId, token); }
        catch (Exception exception) when (exception is not OperationCanceledException) { throw Unavailable(exception); }
        token.ThrowIfCancellationRequested();
        if (!company.IsResolved || company.CompanyId != companyId || !user.IsAuthenticated || user.UserId != actor || !user.CanAccessCompany(companyId))
            throw Forbidden();
        if (image is null || image.CompanyId != companyId) throw Unavailable();
        if (image.IsDenied) throw Forbidden();
        if (image.ActorId != actor || image.Snapshot is not { } snapshot || snapshot.PermissionScopes.Count != required.Length
            || required.Any(name => !snapshot.PermissionScopes.ContainsKey(name))) throw Unavailable();
        if (!snapshot.AllowedCompanyIds.Contains(companyId)
            || required.Any(name => snapshot.PermissionScopes[name] is not { IsGranted: true, IsCompanyWide: true })) throw Forbidden();
        return new(companyId, actor, permission, snapshot.PermissionScopes[permission].RoleCodes.Order(StringComparer.Ordinal).ToArray());
    }

    private async Task FenceAsync(Scope scope, CancellationToken token)
    {
        var current = await RequireAsync(scope.Permission, token);
        if (current.Company != scope.Company || current.Actor != scope.Actor) throw Forbidden();
    }

    private PurchasingWriteEnvelope Envelope(Scope scope, PurchasingCommandMetadata metadata) => new(scope.Actor, scope.Permission, scope.Roles,
        metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);

    private static PurchaseSupplierReturnInvoiceCommandResponseV1 Result(PurchaseSupplierReturnInvoiceWriteResultV1 result, Guid companyId, Guid id)
    {
        if (result.Refusal is { } refusal)
            throw new PurchasingServiceException(refusal.Status, refusal.Code, refusal.Errors, result.IsReplay, result.OriginalCorrelationId);
        if (result.Invoice is not { } invoice || (id != Guid.Empty && invoice.Id != id)) throw Unavailable();
        return new(View(invoice, companyId), result.IsReplay, result.OriginalCorrelationId);
    }

    private static PurchaseSupplierReturnInvoiceViewV1 View(PurchaseSupplierReturnInvoiceSnapshot snapshot, Guid companyId) =>
        snapshot.CompanyId == companyId ? PurchaseSupplierReturnInvoiceWireV1.View(snapshot) : throw Unavailable();

    private static (PurchaseSupplierReturnInvoiceOfficialIdentity, PurchaseSupplierReturnInvoiceOfficialLine[]) Official(PurchaseSupplierReturnInvoiceOfficialInputV1? input)
    {
        if (input?.Lines is not { Count: > 0 and <= PurchaseSupplierReturnInvoice.MaximumLines } lines || lines.Any(line => line is null)) throw Invalid();
        return (new(input.DocumentNo, input.DocumentDate, input.Ettn), lines.Select(line => new PurchaseSupplierReturnInvoiceOfficialLine(line.LineId,
            Positive(line.Quantity), new PurchaseInvoiceAmounts(Number(line.Net), Number(line.Vat), Number(line.Withholding)))).ToArray());
    }

    private static PurchaseSupplierReturnInvoiceInstallment[]? Installments(IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>? allocations)
    {
        if (allocations is null) return null;
        if (allocations.Count == 0 || allocations.Any(item => item is null || item.OpenItemId == Guid.Empty || Number(item.Amount) <= 0m)
            || allocations.Select(item => item.OpenItemId).Distinct().Count() != allocations.Count) throw Invalid();
        return allocations.Select(item => new PurchaseSupplierReturnInvoiceInstallment(item.OpenItemId, Number(item.Amount))).ToArray();
    }

    private static decimal Positive(string? text) => Number(text) is > 0m and var value ? value : throw Invalid();

    private static decimal Number(string? text) => text is { Length: > 0 and <= 40 } && decimal.TryParse(text, NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out var value) && char.IsAsciiDigit(text[0]) && char.IsAsciiDigit(text[^1])
        && value <= PurchaseIncomingInvoice.MaximumStoredQuantity
        && decimal.Round(value, PurchaseIncomingInvoice.MaximumStoredScale) == value ? value : throw Invalid();

    private static long Version(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
        && text == value.ToString(CultureInfo.InvariantCulture) ? value : throw Invalid();

    private static PurchasingServiceException Map(PurchasingStoreException exception) => exception.Code switch
    {
        PurchasingStoreCodes.SameKeyPayloadMismatch => new(409, PurchasingProblemCodesV1.SameKeyPayloadMismatch),
        PurchasingStoreCodes.ConcurrentChange => new(409, PurchasingProblemCodesV1.ConcurrentChange),
        PurchasingStoreCodes.LineBusy => new(409, PurchasingProblemCodesV1.LineBusy),
        PurchasingStoreCodes.CompanyContextMismatch => Forbidden(),
        _ => Unavailable(exception),
    };

    private static string Outcome(PurchaseInvoiceFinanceAdmissionOutcomeV1 outcome) => outcome switch
    {
        PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused => "refused",
        PurchaseInvoiceFinanceAdmissionOutcomeV1.KeyConflict => "key_conflict",
        PurchaseInvoiceFinanceAdmissionOutcomeV1.Retry => "retry",
        _ => "unavailable",
    };

    private static PurchasingServiceException Invalid() => new(400, "validation_failed");
    private static PurchasingServiceException NotFound() => new(404, "not_found");
    private static PurchasingServiceException Forbidden() => new(403, "forbidden");
    private static PurchasingServiceException Unavailable(Exception? inner = null) => new(503, "service_unavailable", innerException: inner);

    private sealed record Scope(Guid Company, string Actor, string Permission, IReadOnlyCollection<string> Roles);
}

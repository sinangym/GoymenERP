using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// SAT-D538 (Soru 12): an approved credit ("vadeli") order converted to cash ("peşin") for its not yet shipped part, under its own
/// name of whoever may edit the order (SAT-D538 "siparişi düzenleyebilen kişi çevirir": <c>sales.orders.header.write</c>, the header and payment-terms edit; no name of its own). The user closure's ordering and refusal semantics, with these rules:
/// <list type="bullet">
/// <item><b>Reason required</b> (a blank reason is the domain's 422, never defaulted); <b>no way back</b> — a converted order is
/// the key's terminal 409 <see cref="SalesRuleCodes.CashConversionAlreadyRecorded"/>, and nothing undoes it.</item>
/// <item><b>"Araç yoldayken çevrilmez":</b> the Logistics owner's issued, not yet shipped loading instructions of the order
/// (the same read the risk remainder's shipment plan uses), read INSIDE the save; any open instruction is the key's terminal
/// 409 <see cref="SalesDraftProblemCodesV1.CashConversionVehicleInTransit"/>; an unreadable owner is 503 (not recorded), never
/// "no vehicle".</item>
/// <item><b>Effects are readings, not writes:</b> the payment gate treats a vehicle carrying a converted order as cash (the whole
/// vehicle — a mixed vehicle counts wholly as cash) and the risk remainder leaves a converted order's not yet shipped part out
/// (it does not fill the credit limit). Nothing of another module is written; no stock or money event.</item>
/// <item><b>Ordering</b>: fence → version shape → the key's replay → the store reads the draft → fence → the domain's own
/// preconditions → the vehicle reading (fence around it) → last fence → ONE save.</item>
/// </list>
/// </summary>
public sealed partial class SalesDraftService
{
    public async Task<SalesOrderDraftResponse> ConvertDraftToCashAsync(Guid draftId, SalesDraftCashConversionRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();

        var permission = bindings.CashConversionPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        if (!long.TryParse(request.ExpectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedVersion) || expectedVersion < 1)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        const string commandName = SalesDraftCommands.ConvertToCashV1;
        var requestHash = SalesDraftRequestHash.Compute(commandName, draftId, request);
        var envelope = Envelope(scope, metadata, permission!);
        await RequireVisibleDraftAsync(scope, permission, draftId, cancellationToken);
        var replay = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            // The same key, content and actor: the stored result again — the owner is not asked, nothing is converted twice.
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var audit = new SalesDraftStateAudit("sales.order-draft.converted-to-cash.v1", "ConvertToCash",
            "Onaylı vadeli satış siparişi sevk edilmemiş kısmı için peşine çevrildi (SAT-D538; gerekçe zorunlu, geri dönüş yok)");

        SalesDraftStateResult? result;
        try
        {
            result = await store.ConvertDraftToCashAsync(envelope, requestHash, commandName, draftId,
                (draft, now) => draft.ConvertToCash(expectedVersion, scope.ActorId, request.Reason, now), audit,
                async (draft, writeCancellationToken) =>
                {
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                    // The domain's own preconditions first: a stale, terminal, unapproved, converted or reason-less order asks no owner.
                    draft.RequireCashConvertible(expectedVersion, request.Reason);
                    // inceleme: an order already cash (the customer's working terms) is not converted; an unreadable answer
                    // stops the conversion (503), never read as credit. Not composed: the terms owner is absent and nothing is known.
                    if (cashTerms is { } termsSource)
                    {
                        SalesPaymentTermsV1 terms;
                        try
                        {
                            terms = await GuardedAsync(scope, permission, () => termsSource.ReadAsync(scope.CompanyId, draft.Header.PartyId,
                                draft.Header.CompanyAccountId, [draft.Id], writeCancellationToken), writeCancellationToken);
                        }
                        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
                        {
                            terms = SalesPaymentTermsV1.Unavailable;
                        }

                        if (terms == SalesPaymentTermsV1.Cash)
                        {
                            throw new AlreadyCash();
                        }

                        // Credit or not yet chosen: converting only makes the order stricter. Unreadable: never assumed.
                        if (terms is not (SalesPaymentTermsV1.Credit or SalesPaymentTermsV1.NotSelected))
                        {
                            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CashConversionTermsUnavailable);
                        }
                    }
                    var (planned, _) = await PlannedForRiskAsync(scope, permission, [draft], writeCancellationToken);
                    if (planned is null)
                    {
                        throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CashConversionVehicleStateUnavailable);
                    }

                    if (planned.TryGetValue(draft.Id, out var open) && open.Count > 0)
                    {
                        throw new VehicleInTransit();
                    }

                    // The last fence that can still prevent the write; none after the commit (ORG #321 P3-1).
                    scope = await RequireStillAsync(scope, permission, writeCancellationToken);
                }, cancellationToken,
                // inceleme / P2 (SAT-D550): the F-017 lock of every line of the order AND of its last approved revision in the save's transaction before the instruction reading (ordered, so two
                // Sales writers never interleave). It orders the conversion against every writer that holds the same line locks — a
                // definite shipment does; a loading instruction's ISSUE is ordered only once Logistics takes the same locks there
                //. Until then the reading is as fresh as the transaction, not race-free against an issue.
                async (connection, transaction, draft, lockCancellationToken) =>
                {
                    var binder = orderLineLocks ?? throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.CashConversionVehicleStateUnavailable);
                    var locks = binder.Bind(connection, transaction);
                    try
                    {
                        foreach (var lineId in draft.CashConversionLockLineIds)
                        {
                            await locks.AcquireAsync(lineId, lockCancellationToken);
                        }
                    }
                    catch (GoymenERP.BuildingBlocks.Concurrency.SalesOrderLineBusyException)
                    {
                        throw new SalesDraftServiceException(409, GoymenERP.BuildingBlocks.Concurrency.SalesOrderLineSerializationLockContractV1.BusyCode);
                    }
                });
        }
        catch (SalesVersionConflictException exception)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict,
                [new("expectedVersion", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.StateConflict or SalesRuleCodes.CashConversionAlreadyRecorded)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict,
                [new("state", exception.Code)]), cancellationToken, commandName, draftId);
        }
        catch (AlreadyCash)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409,
                SalesDraftProblemCodesV1.CashConversionAlreadyCash,
                [new("paymentTerms", SalesDraftProblemCodesV1.CashConversionAlreadyCash)]), cancellationToken, commandName, draftId);
        }
        catch (VehicleInTransit)
        {
            throw await TerminalAsync(scope, permission, envelope, requestHash, new SalesDraftTerminalRefusal(409,
                SalesDraftProblemCodesV1.CashConversionVehicleInTransit,
                [new("vehicle", SalesDraftProblemCodesV1.CashConversionVehicleInTransit)]), cancellationToken, commandName, draftId);
        }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.CashConversionReasonRequired or SalesRuleCodes.CashConversionReasonTooLong)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("reason", exception.Code)]);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, "validation_failed", [new("draft", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, permission, envelope, requestHash, commandName, cancellationToken);
            if (won is null)
            {
                throw Store(exception);
            }

            return await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (result is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        return Response(scope, result.Draft, result.Outcome == SalesDraftWriteOutcome.Replayed, result.OriginalCorrelationId,
            await DiscloseAsync(scope, cancellationToken));
    }

    /// <summary>SAT-D538: the recorded conversion to cash (or null) under the draft read; another company's draft is 404.</summary>
    public async Task<SalesOrderDraftCashConversionResponse> GetDraftCashConversionAsync(Guid draftId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireAsync(bindings.ReadPermission, cancellationToken);
        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        SalesOrderDraft? draft;
        try
        {
            draft = await GuardedAsync(scope, bindings.ReadPermission, () => FindVisibleDraftAsync(scope, draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (draft is null)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        return new SalesOrderDraftCashConversionResponse(draft.CashConversion is not { } facts
            ? null
            : new SalesDraftCashConversionV1(SalesDraftApiV1.RevisionText(facts.Revision), facts.ConvertedBy, facts.ConvertedAtUtc,
                facts.Reason));
    }

    private GoymenERP.BuildingBlocks.Concurrency.ISalesOrderLineSerializationLockBinderV1? orderLineLocks;

    /// <summary>inceleme: the host's F-017 line lock binder; absent, a relational conversion is 503 (never unserialized).</summary>
    public SalesDraftService WithOrderLineLocks(GoymenERP.BuildingBlocks.Concurrency.ISalesOrderLineSerializationLockBinderV1? binder)
    {
        orderLineLocks = binder;
        return this;
    }

    /// <summary>The Logistics owner answers an open loading instruction of the order: the key's terminal 409 (recorded, replayed).</summary>
    private sealed class VehicleInTransit : Exception;

    private sealed class AlreadyCash : Exception;
}

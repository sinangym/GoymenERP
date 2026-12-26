using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-079 / AG-108 — the bağlantı (SAT-D524, K-04). The K3 skeleton of <see cref="SalesContractService"/>: the operation's own name is
/// measured before anything is read, after every awaited read and right before the single save; the replay comes before any read;
/// one save writes the ledger, the appended revisions, the attempt and the audit event; a terminal refusal (stale version, exceeded
/// bağlantı) is recorded under the key and answered again on retry.
/// <list type="bullet">
/// <item><b>Record</b> (<c>sales.contracts.write</c>): the contract must be Active; the quantity is set once.</item>
/// <item><b>Bind / revise / withdraw</b> (<c>sales.contracts.write</c>): the order is read from the Sales order store (same module);
/// the line must be the contract customer's, open and in the bağlantı's unit; only the difference moves the remaining.</item>
/// <item><b>Release (iptal/kapama):</b> before every allocation command the allocations whose order was cancelled or whose line was
/// removed are released to 0, and those whose order/line is closed are released down to the definitely shipped quantity (read
/// from the delivery owner through <see cref="ISalesOrderDeliveryReadPortV1"/>; without the port a closed allocation is left as it
/// is, never guessed). The release is recorded in the same save under the caller's command.</item>
/// <item><b>Read</b> (<c>sales.contracts.read</c>): one commitment, and the "bağlantı kalan" report.</item>
/// </list>
/// Nothing here moves stock or money; the order itself is never written.
/// </summary>
public sealed class SalesContractCommitmentService(
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    ICorrelationContext correlation,
    ISalesContractCommitmentStore commitments,
    ISalesContractStore contracts,
    ISalesOrderDraftStore orders,
    TimeProvider timeProvider,
    ISalesOrderDeliveryReadPortV1? deliveries = null,
    ISalesShipmentRequestStore? shipmentRequests = null,
    ISalesOrderAllocationReadPortV1? orderAllocations = null,
    ISalesShippedQuantityConversionPortV1? shippedConversion = null,
    ISalesOrderCustomerReturnReadPortV1? customerReturns = null) : ISalesContractCommitmentService
{
    private const string WritePermission = SalesPermissionManifestV1.ContractsWrite;
    private const string ReadPermission = SalesPermissionManifestV1.ContractsRead;

    private static readonly SalesDraftStateAudit RecordedAudit =
        new("sales.contract.commitment-recorded.v1", "RecordContractCommitment", "Bağlantı miktarı kaydedildi");

    private static readonly SalesDraftStateAudit BoundAudit =
        new("sales.contract.allocation-bound.v1", "BindContractAllocation", "Sipariş satırı bağlantıya bağlandı");

    private static readonly SalesDraftStateAudit RevisedAudit =
        new("sales.contract.allocation-revised.v1", "ReviseContractAllocation", "Bağlantı tahsisinin yeni sürümü kaydedildi");

    private static readonly SalesDraftStateAudit WithdrawnAudit =
        new("sales.contract.allocation-withdrawn.v1", "WithdrawContractAllocation", "Bağlantı tahsisi geri çekildi");

    private const string ReleaseCancelled = "Sipariş iptal edildi ya da satır kaldırıldı; tahsis serbest bırakıldı.";
    private const string ReleaseClosed = "Sipariş ya da satır kapandı; sevk edilmeyen tahsis serbest bırakıldı.";

    public async Task<SalesContractCommitmentCommandResult> RecordCommitmentAsync(Guid contractId,
        RecordSalesContractCommitmentRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(WritePermission, cancellationToken);
        var quantity = ParseQuantity(request.Quantity);
        var requestHash = SalesContractCommitmentHash.Compute(SalesContractCommitmentCommands.RecordV1, contractId, null,
            new { request.UnitId, request.Quantity });
        var envelope = Envelope(scope, metadata);
        await RequireVisibleContractAsync(scope, WritePermission, contractId, cancellationToken);
        var replay = await FindReplayAsync(scope, envelope, requestHash, SalesContractCommitmentCommands.RecordV1, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (contractId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var contract = await StoreAsync(scope, WritePermission, () => contracts.FindContractAsync(contractId, cancellationToken),
            cancellationToken) ?? throw new SalesDraftServiceException(404, "not_found");
        var existing = await StoreAsync(scope, WritePermission, () => commitments.FindCommitmentAsync(contractId, cancellationToken),
            cancellationToken);
        if (existing is not null)
        {
            throw new SalesDraftServiceException(409, SalesContractCommitmentProblemCodesV1.AlreadyRecorded,
                [new("contractId", SalesContractCommitmentProblemCodesV1.AlreadyRecorded)]);
        }

        SalesContractCommitment commitment;
        try
        {
            commitment = SalesContractCommitment.Create(contract, request.UnitId, quantity, scope.ActorId, timeProvider.GetUtcNow());
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            throw new SalesDraftServiceException(409, SalesDraftProblemCodesV1.StateConflict, [new("state", exception.Code)]);
        }
        catch (SalesRuleException exception)
        {
            throw new SalesDraftServiceException(422, exception.Code, [new("quantity", exception.Code)]);
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        await RequireStillAsync(scope, WritePermission, cancellationToken);
        SalesContractCommitmentStoreResult stored;
        try
        {
            stored = await commitments.StoreCommitmentAsync(envelope, requestHash, commitment, RecordedAudit, cancellationToken);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, envelope, requestHash, SalesContractCommitmentCommands.RecordV1, cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return await ResultAsync(scope, stored, cancellationToken);
    }

    public Task<SalesContractCommitmentCommandResult> BindAllocationAsync(Guid contractId,
        BindSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var allocationId = Guid.NewGuid();
        var quantity = ParseQuantity(request.Quantity);
        return ChangeAsync(contractId, null, SalesContractCommitmentCommands.BindV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.OrderId, request.OrderLineId, request.Quantity }, metadata, request.OrderId,
            (commitment, line, _, actor, version, now) =>
                commitment.Bind(version, allocationId, line ?? throw NotFoundLine(), quantity, actor, now),
            request.OrderLineId, BoundAudit, cancellationToken);
    }

    public Task<SalesContractCommitmentCommandResult> ReviseAllocationAsync(Guid contractId, Guid allocationId,
        ReviseSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var quantity = ParseQuantity(request.Quantity);
        return ChangeAsync(contractId, allocationId, SalesContractCommitmentCommands.ReviseV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.Quantity, request.Reason }, metadata, null,
            (commitment, line, _, actor, version, now) =>
                commitment.Revise(version, allocationId, line ?? throw NotFoundLine(), quantity, actor, request.Reason, now),
            null, RevisedAudit, cancellationToken);
    }

    public Task<SalesContractCommitmentCommandResult> WithdrawAllocationAsync(Guid contractId, Guid allocationId,
        WithdrawSalesContractAllocationRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeAsync(contractId, allocationId, SalesContractCommitmentCommands.WithdrawV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.Reason }, metadata, null,
            // Review P3: the floor the service read for the line (shipped + open requests), never 0 for an unread order.
            (commitment, _, floor, actor, version, now) =>
                commitment.Withdraw(version, allocationId, actor, request.Reason, now, floor),
            null, WithdrawnAudit, cancellationToken);
    }

    // ---- R6: bağlantı increase (commercial revision proposal) ----------------------------------------------------------------

    private static readonly SalesDraftStateAudit IncreaseProposedAudit =
        new("sales.contract.commitment-increase-proposed.v1", "ProposeContractCommitmentIncrease", "Bağlantı artış önerisi kaydedildi");

    private static readonly SalesDraftStateAudit IncreaseApprovedAudit =
        new("sales.contract.commitment-increase-approved.v1", "ApproveContractCommitmentIncrease", "Bağlantı artışı onaylandı");

    private static readonly SalesDraftStateAudit IncreaseRejectedAudit =
        new("sales.contract.commitment-increase-rejected.v1", "RejectContractCommitmentIncrease", "Bağlantı artışı reddedildi");

    /// <summary>R6: propose raising the bağlantı (under <c>sales.contracts.write</c>); the ceiling stays until the approval.</summary>
    public Task<SalesContractCommitmentCommandResult> ProposeIncreaseAsync(Guid contractId,
        ProposeSalesContractCommitmentIncreaseRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var proposalId = Guid.NewGuid();
        var quantity = ParseQuantity(request.Quantity);
        return IncreaseAsync(contractId, null, WritePermission, SalesContractCommitmentCommands.ProposeIncreaseV1, request.ExpectedVersion,
            new { request.ExpectedVersion, request.Quantity, request.Reason }, metadata,
            (commitment, actor, version, now) => commitment.ProposeIncrease(version, proposalId, quantity, actor, request.Reason, now),
            IncreaseProposedAudit, cancellationToken);
    }

    /// <summary>
    /// R6: approve the pending increase under <see cref="SalesContractCommitmentApiV1.IncreaseApprovePermission"/>, a
    /// registered name no role holds yet (NEEDS-SINAN: which role of the sales approval chain decides it), so the command answers
    /// 403 until it is granted (no role is guessed).
    /// </summary>
    public Task<SalesContractCommitmentCommandResult> ApproveIncreaseAsync(Guid contractId, Guid proposalId,
        SalesDraftStateCommandRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        SalesContractIncreaseApprovalFacts? facts = null;
        return IncreaseAsync(contractId, proposalId, SalesContractCommitmentApiV1.IncreaseApprovePermission,
            SalesContractCommitmentCommands.ApproveIncreaseV1, request.ExpectedVersion, new { request.ExpectedVersion }, metadata,
            (commitment, actor, version, now) => commitment.ApproveIncrease(version, proposalId, actor,
                facts ?? throw new InvalidOperationException("Artış onayı yeniden kontrol olguları olmadan verilmez."), now),
            IncreaseApprovedAudit, cancellationToken,
            async (scope, token) => facts = await IncreaseApprovalFactsAsync(scope, contractId, token));
    }

    /// <summary>
    /// R6: the approval's re-check, read under the fence right before the save — the contract's commercial terms in force today,
    /// the net definite shipment of the bound lines (Logistics) and the active allocations on them (Inventory). Any owner that is
    /// absent or cannot answer refuses the approval with 409 <c>sales_contract_increase_recheck_unavailable</c> naming what could not
    /// be read (not recorded: a later retry may read it). Nothing is guessed.
    /// </summary>
    private async Task<SalesContractIncreaseApprovalFacts> IncreaseApprovalFactsAsync(Scope scope, Guid contractId,
        CancellationToken cancellationToken)
    {
        var permission = scope.Permission;
        var contract = await StoreAsync(scope, permission, () => contracts.FindContractAsync(contractId, cancellationToken),
            cancellationToken) ?? throw new SalesDraftServiceException(404, "not_found");
        var commitment = await StoreAsync(scope, permission, () => commitments.FindCommitmentAsync(contractId, cancellationToken),
            cancellationToken) ?? throw new SalesDraftServiceException(409, SalesContractCommitmentProblemCodesV1.Missing,
                [new("contractId", SalesContractCommitmentProblemCodesV1.Missing)]);
        DateOnly today;
        try
        {
            today = SalesBusinessDay.DateOf(timeProvider.GetUtcNow());
        }
        catch (SalesBusinessDayUnavailableException)
        {
            throw Unavailable("businessDate");
        }

        // R8: the RAW per-line facts (never the display's capped S): the current line quantity (Sales order) and the net definite
        // shipment of the line (Logistics). Any line that cannot be read refuses the approval.
        var boundFacts = new List<SalesContractBoundLineFacts>();
        var boundAllocations = commitment.Allocations.Where(item => item.Quantity > 0m).ToArray();
        if (boundAllocations.Length > 0)
        {
            if (deliveries is null)
            {
                throw Unavailable("shippedQuantity");
            }

            IReadOnlyList<SalesOrderDeliveryReadAnswerV1> answers;
            try
            {
                answers = await ReadDeliveriesInBatchesAsync(deliveries, [.. boundAllocations.Select(item => item.OrderId).Distinct()],
                    scope.CompanyId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                await RequireStillAsync(scope, permission, cancellationToken);
                throw Unavailable("shippedQuantity");
            }

            await RequireStillAsync(scope, permission, cancellationToken);
            if (answers.Any(answer => answer.CompanyId != scope.CompanyId))
            {
                throw Unavailable("shippedQuantity");
            }

            // A4 / S29: a shipment in another unit counts only through a verified conversion; unknown or malformed refuses.
            IReadOnlyDictionary<Guid, decimal?> shippedByLine;
            try
            {
                shippedByLine = await SalesShippedInUnit.SumAsync(scope.CompanyId, answers,
                    boundAllocations.Select(item => item.OrderLineId).Distinct().ToDictionary(line => line, _ => commitment.UnitId),
                    shippedConversion, cancellationToken);
            }
            catch (SalesShippedAnswerInvalidException)
            {
                await RequireStillAsync(scope, permission, cancellationToken);
                throw Unavailable("shippedQuantity");
            }

            await RequireStillAsync(scope, permission, cancellationToken);
            foreach (var allocation in boundAllocations)
            {
                var draft = await StoreAsync(scope, permission, () => orders.FindDraftAsync(allocation.OrderId, cancellationToken),
                    cancellationToken) ?? throw Unavailable("orderLine");
                var line = draft.AllLines.FirstOrDefault(item => item.Id == allocation.OrderLineId) ?? throw Unavailable("orderLine");
                var shippedRaw = shippedByLine[allocation.OrderLineId] ?? throw Unavailable("shippedQuantity");
                boundFacts.Add(new SalesContractBoundLineFacts(allocation.OrderLineId, line.Quantity.Value, allocation.Quantity,
                    shippedRaw));
            }
        }

        var bound = commitment.Allocations.Where(item => item.Quantity > 0m).ToArray();
        var allocationCount = 0;
        if (bound.Length > 0)
        {
            if (orderAllocations is null)
            {
                throw Unavailable("allocations");
            }

            try
            {
                foreach (var orderId in bound.Select(item => item.OrderId).Distinct())
                {
                    var answer = await orderAllocations.ReadOrderAllocationsAsync(orderId, cancellationToken);
                    if (answer.CompanyId != scope.CompanyId || answer.OrderId != orderId)
                    {
                        throw Unavailable("allocations");
                    }

                    allocationCount += answer.Lines.Where(line => bound.Any(item => item.OrderLineId == line.OrderLineId))
                        .Sum(line => line.ActiveCount);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SalesDraftServiceException)
            {
                throw;
            }
            catch (Exception)
            {
                await RequireStillAsync(scope, permission, cancellationToken);
                throw Unavailable("allocations");
            }

            await RequireStillAsync(scope, permission, cancellationToken);
        }

        return new SalesContractIncreaseApprovalFacts(contract.IsInEffectOn(today), boundFacts, allocationCount);
    }

    private static SalesDraftServiceException Unavailable(string what) =>
        new(409, SalesContractCommitmentProblemCodesV1.IncreaseRecheckUnavailable,
            [new(what, SalesContractCommitmentProblemCodesV1.IncreaseRecheckUnavailable)]);

    public Task<SalesContractCommitmentCommandResult> RejectIncreaseAsync(Guid contractId, Guid proposalId,
        SalesDraftStateCommandRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return IncreaseAsync(contractId, proposalId, SalesContractCommitmentApiV1.IncreaseApprovePermission,
            SalesContractCommitmentCommands.RejectIncreaseV1, request.ExpectedVersion, new { request.ExpectedVersion, request.Reason },
            metadata, (commitment, actor, version, now) => commitment.RejectIncrease(version, proposalId, actor, request.Reason, now),
            IncreaseRejectedAudit, cancellationToken);
    }

    private async Task<SalesContractCommitmentCommandResult> IncreaseAsync(Guid contractId, Guid? proposalId, string permission,
        string commandName, string expectedVersionText, object canonical, SalesCommandMetadata metadata,
        Func<SalesContractCommitment, string, long, DateTimeOffset, SalesContractIncreaseProposal> change, SalesDraftStateAudit audit,
        CancellationToken cancellationToken, Func<Scope, CancellationToken, Task>? recheck = null)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(permission, cancellationToken);
        long expectedVersion;
        try
        {
            expectedVersion = SalesContractCommitmentJson.ParseVersion(expectedVersionText);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        var requestHash = SalesContractCommitmentHash.Compute(commandName, contractId, proposalId, canonical);
        var envelope = new SalesDraftWriteEnvelope(scope.ActorId, permission, scope.RoleCodes, metadata.CorrelationId,
            metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);
        await RequireVisibleContractAsync(scope, permission, contractId, cancellationToken);
        var replay = await StoreAsync(scope, permission,
            () => commitments.FindCommitmentReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (contractId == Guid.Empty || proposalId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        if (recheck is not null)
        {
            // R6: the approval's owner reads come after the replay and before the last fence (fail-closed, not recorded).
            await recheck(scope, cancellationToken);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        SalesContractCommitmentStoreResult? result;
        try
        {
            result = await commitments.ChangeCommitmentAsync(envelope, requestHash, commandName, contractId,
                (commitment, now) => change(commitment, scope.ActorId, expectedVersion, now), audit, null, cancellationToken);
        }
        catch (SalesVersionConflictException exception)
        {
            return await TerminalAsync(scope, envelope, requestHash, commandName, contractId,
                new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ContractSelfDecision)
        {
            // Maker≠checker (R6): the proposer decides their own increase; recorded so the same key stays refused.
            return await TerminalAsync(scope, envelope, requestHash, commandName, contractId,
                new SalesDraftTerminalRefusal(409, SalesContractProblemCodesV1.SelfDecision, [new("actor", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.StateConflict)
        {
            return await TerminalAsync(scope, envelope, requestHash, commandName, contractId,
                new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.StateConflict, [new("state", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ContractAllocationNotFound)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
        catch (SalesRuleException exception)
        {
            throw SalesCommitmentRuleAnswers.Of(exception, Field(exception.Code));
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await StoreAsync(scope, permission,
                () => commitments.FindCommitmentReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new SalesDraftServiceException(409, SalesContractCommitmentProblemCodesV1.Missing,
                [new("contractId", SalesContractCommitmentProblemCodesV1.Missing)])
            : await ResultAsync(scope, result, cancellationToken);
    }

    public async Task<SalesContractCommitmentView> GetCommitmentAsync(Guid contractId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        if (contractId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // AG-006 (D, 22 Dec 2026): the commitment of a contract the caller may not see is answered like a missing one; the read
        // never widens the contract visibility.
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var contract = await StoreAsync(scope, ReadPermission, () => contracts.FindContractAsync(contractId, cancellationToken),
            cancellationToken);
        if (contract is null || !visibility.Sees(contract.CreatedBy))
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var commitment = await StoreAsync(scope, ReadPermission, () => commitments.FindCommitmentAsync(contractId, cancellationToken),
            cancellationToken) ?? throw new SalesDraftServiceException(404, "not_found");
        return View(commitment, contract.ContractNo, await FiguresAsync(scope, ReadPermission, commitment, cancellationToken));
    }

    public async Task<SalesContractCommitmentListResponse> GetRemainingReportAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        // AG-006 (D, 22 Dec 2026): the report goes back to the caller, so it lists only the commitments of the contracts the caller
        // may see (the caller's own record visibility, never a wider one); a hidden contract's commitment is left out entirely —
        // its number, customer and quantities never appear.
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        var items = await StoreAsync(scope, ReadPermission,
            () => commitments.ListCommitmentsAsync(SalesContractCommitmentApiV1.MaximumListed, cancellationToken), cancellationToken);
        var numbers = new Dictionary<Guid, int>();
        foreach (var contract in await StoreAsync(scope, ReadPermission,
                     () => contracts.ListContractsAsync(SalesContractApiV1.MaximumListed, visibility, cancellationToken), cancellationToken))
        {
            numbers[contract.Id] = contract.ContractNo;
        }

        if (await RecordVisibilityAsync(scope, cancellationToken) != visibility)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        // The report's numbers are the same as the commitment read's (the same View and the same figures; no second calculation).
        var views = new List<SalesContractCommitmentView>(items.Count);
        foreach (var item in items)
        {
            if (!numbers.TryGetValue(item.ContractId, out var no))
            {
                continue;
            }

            views.Add(View(item, no, await FiguresAsync(scope, ReadPermission, item, cancellationToken)));
        }

        return new SalesContractCommitmentListResponse(views);
    }

    private async Task<SalesContractCommitmentCommandResult> ChangeAsync(Guid contractId, Guid? allocationId, string commandName,
        string expectedVersionText, object canonical, SalesCommandMetadata metadata, Guid? orderId,
        Func<SalesContractCommitment, SalesContractBindableLine?, decimal, string, long, DateTimeOffset, SalesContractAllocationRevision> change,
        Guid? orderLineId, SalesDraftStateAudit audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(WritePermission, cancellationToken);
        long expectedVersion;
        try
        {
            expectedVersion = SalesContractCommitmentJson.ParseVersion(expectedVersionText);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("expectedVersion", "validation_failed")]);
        }

        var requestHash = SalesContractCommitmentHash.Compute(commandName, contractId, allocationId, canonical);
        var envelope = Envelope(scope, metadata);
        await RequireVisibleContractAsync(scope, WritePermission, contractId, cancellationToken);
        var replay = await FindReplayAsync(scope, envelope, requestHash, commandName, cancellationToken);
        if (replay is not null)
        {
            return await ReplayedAsync(scope, replay, cancellationToken);
        }

        if (contractId == Guid.Empty || allocationId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        // The current commitment tells which orders to read (the target line and every allocation that may need a release); the
        // store re-reads it under the version token, so a change in between is the save's concurrent change.
        var current = await StoreAsync(scope, WritePermission, () => commitments.FindCommitmentAsync(contractId, cancellationToken),
            cancellationToken) ?? throw new SalesDraftServiceException(409, SalesContractCommitmentProblemCodesV1.Missing,
                [new("contractId", SalesContractCommitmentProblemCodesV1.Missing)]);
        if (orderId is { } namedOrder)
        {
            // AG-006: an order the actor may not see is no order to bind, answered like a missing one before any of its facts is read.
            var asked = await StoreAsync(scope, WritePermission, () => orders.FindDraftAsync(namedOrder, cancellationToken),
                cancellationToken);
            if (asked is null || !SalesRecordOwnersV1.SeesOrder(await RecordVisibilityAsync(scope, cancellationToken), asked.CreatedBy,
                    asked.Header.SalesOwnerUserId))
            {
                throw new SalesDraftServiceException(404, "not_found");
            }
        }

        var existingAllocation = allocationId is { } named ? current.Current(named) : null;
        var targetOrderId = orderId ?? existingAllocation?.OrderId;
        var targetLineId = orderLineId ?? existingAllocation?.OrderLineId;
        var orderIdList = current.Allocations.Where(item => item.Quantity > 0m).Select(item => item.OrderId).ToList();
        if (targetOrderId is { } targetOrder)
        {
            orderIdList.Add(targetOrder);
        }

        var orderIds = orderIdList.Distinct().ToArray();
        if (orderIds.Length > SalesContractCommitmentApiV1.MaximumOrdersChecked)
        {
            throw new SalesDraftServiceException(503, "service_unavailable");
        }

        var drafts = new Dictionary<Guid, SalesOrderDraft>();
        foreach (var readOrderId in orderIds)
        {
            if (await StoreAsync(scope, WritePermission, () => orders.FindDraftAsync(readOrderId, cancellationToken), cancellationToken)
                is { } draft)
            {
                drafts[readOrderId] = draft;
            }
        }

        var releases = await ReleasesAsync(scope, current, drafts, cancellationToken);
        SalesContractBindableLine? target = targetOrderId is { } o && targetLineId is { } l && drafts.TryGetValue(o, out var d)
            ? SalesContractBindableLine.Of(d, l)
            : null;

        // S16 / S29: the target line is measured against its floor (shipped + open shipment requests); the
        // store re-reads its request ledger under the sales order line lock in the same transaction. S30: releases follow
        // AG-079 and are not measured.
        var measured = new List<(Guid OrderId, Guid OrderLineId)>();
        if (targetOrderId is { } fencedOrder && targetLineId is { } fencedLine)
        {
            measured.Add((fencedOrder, fencedLine));
        }

        var open = await OpenRequestsAsync(scope, measured, current.UnitId, cancellationToken);
        var (targetFloor, targetShipped, _) = targetLineId is { } floorLine && open.TryGetValue(floorLine, out var floorFacts)
            ? floorFacts : (0m, 0m, null);
        if (target is not null)
        {
            target = target with { ShareFloor = targetFloor, ShippedQuantity = targetShipped };
        }

        // S30 decision: AG-079 — a cancelled order or removed line releases to 0, a closed order/line keeps
        // what was actually shipped (ReleasesAsync); the share floor does not hold a release back.
        IReadOnlyList<SalesShipmentRequestLedgerFence> requestFences =
            [.. open.Select(item => new SalesShipmentRequestLedgerFence(item.Key, item.Value.LedgerVersion))];

        await RequireStillAsync(scope, WritePermission, cancellationToken);
        SalesContractCommitmentStoreResult? result;
        try
        {
            result = await commitments.ChangeCommitmentAsync(envelope, requestHash, commandName, contractId, (commitment, now) =>
            {
                foreach (var (releaseId, kept, reason) in releases)
                {
                    commitment.Release(releaseId, kept, scope.ActorId, reason, now);
                }

                change(commitment, target, targetFloor, scope.ActorId, expectedVersion, now);
            }, audit, TargetFence(targetOrderId, drafts), cancellationToken, requestFences);
        }
        catch (SalesVersionConflictException exception)
        {
            return await TerminalAsync(scope, envelope, requestHash, commandName, contractId,
                new SalesDraftTerminalRefusal(409, SalesDraftProblemCodesV1.VersionConflict, [new("expectedVersion", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ContractCommitmentExceeded)
        {
            // K-04: the excess needs a separate commercial revision; recorded so the same key answers the same refusal.
            return await TerminalAsync(scope, envelope, requestHash, commandName, contractId,
                new SalesDraftTerminalRefusal(422, SalesContractCommitmentProblemCodesV1.Exceeded, [new("quantity", exception.Code)]),
                cancellationToken);
        }
        catch (SalesRuleException exception) when (exception.Code is SalesRuleCodes.StateConflict
                                                       or SalesRuleCodes.ContractCommitmentLineAlreadyBound)
        {
            throw new SalesDraftServiceException(409,
                exception.Code == SalesRuleCodes.StateConflict ? SalesDraftProblemCodesV1.StateConflict : exception.Code,
                [new("orderLineId", exception.Code)]);
        }
        catch (SalesRuleException exception) when (exception.Code == SalesRuleCodes.ContractAllocationNotFound)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
        catch (SalesRuleException exception)
        {
            throw SalesCommitmentRuleAnswers.Of(exception, Field(exception.Code));
        }
        catch (ArgumentException)
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await FindReplayAsync(scope, envelope, requestHash, commandName, cancellationToken);
            return won is null ? throw Store(exception) : await ReplayedAsync(scope, won, cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        return result is null
            ? throw new SalesDraftServiceException(409, SalesContractCommitmentProblemCodesV1.Missing,
                [new("contractId", SalesContractCommitmentProblemCodesV1.Missing)])
            : await ResultAsync(scope, result, cancellationToken);
    }

    /// <summary>
    /// AG-079 "iptal/kapama kalanını geri açar": the releases the current allocations need. Cancelled order, removed line, or an
    /// order that no longer exists here → 0. Closed order or closed line → the definitely shipped quantity of the line (never more
    /// than the allocation); without the delivery owner's port nothing is released for it (no guess).
    /// </summary>
    /// <summary>
    /// S16 + S29 decision with rule (e): each measured line's
    /// FLOOR — what is shipped plus the open shipment requests (<see cref="SalesShipmentRequestLedger.Floor"/>) — and its request ledger version
    /// (null = no ledger). The delivery owner's shipped totals are always read for the measured lines: an owner that is not
    /// composed or cannot answer refuses the change (503, fail-closed — never an assumed zero).
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, (decimal Floor, decimal Shipped, long? LedgerVersion)>> OpenRequestsAsync(Scope scope,
        IReadOnlyList<(Guid OrderId, Guid OrderLineId)> lines, Guid unitId, CancellationToken cancellationToken)
    {
        var ledgers = new Dictionary<Guid, (Guid OrderId, SalesShipmentRequestLedger? Ledger)>();
        foreach (var (orderId, lineId) in lines.Distinct())
        {
            var ledger = shipmentRequests is null ? null : await StoreAsync(scope, WritePermission,
                () => shipmentRequests.FindShipmentRequestsAsync(lineId, cancellationToken), cancellationToken);
            ledgers[lineId] = (orderId, ledger);
        }

        var shipped = new Dictionary<Guid, SalesLineShipped>();
        if (ledgers.Count > 0)
        {
            if (deliveries is null)
            {
                throw new SalesDraftServiceException(503, "service_unavailable");
            }

            var answers = await GuardedAsync(scope, WritePermission,
                () => ReadDeliveriesInBatchesAsync(deliveries, [.. ledgers.Values.Select(item => item.OrderId).Distinct()],
                    scope.CompanyId, cancellationToken), cancellationToken);
            // A4 / S29: a shipment in another unit counts through a verified conversion; unknown → the share change waits (503).
            var totals = await ShippedInUnitAsync(scope, WritePermission, answers,
                ledgers.Keys.ToDictionary(line => line, _ => unitId), cancellationToken);
            foreach (var (line, total) in totals)
            {
                shipped[line] = total ?? throw new SalesDraftServiceException(503, "service_unavailable");
            }
        }

        // SAT-D561 returns: what came back (approved) no longer holds the share, so an authorised person can release exactly that part.
        var returned = await ReturnedAsync(scope, WritePermission, [.. ledgers.Select(item => (item.Value.OrderId, item.Key))], unitId,
            required: true, cancellationToken);
        return ledgers.ToDictionary(item => item.Key, item => (
            // S29 recorded link: shipped + every request's part not shipped for it (the ledger's single measure).
            Math.Max(0m, SalesShipmentRequestLedger.FloorOf(item.Value.Ledger, shipped.TryGetValue(item.Key, out var line) ? line : 0m)
                - (returned?.GetValueOrDefault(item.Key) ?? 0m)),
            shipped.TryGetValue(item.Key, out var total) ? total.Total : 0m,
            item.Value.Ledger is { } stored ? (long?)stored.Version : null));
    }

    /// <summary>
    /// SAT-D561 returns: the approved physical customer returns of the lines in the bağlantı's unit (Logistics' own total; a return on its
    /// way, in quarantine or rejected is not counted). Null when they are not known: no owner composed, unreadable, malformed, or in a
    /// unit without a verified conversion; <paramref name="required"/> refuses an owner that could not answer (503) instead.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, decimal>?> ReturnedAsync(Scope scope, string permission,
        IReadOnlyList<(Guid OrderId, Guid OrderLineId)> lines, Guid unitId, bool required, CancellationToken cancellationToken)
    {
        if (customerReturns is null || lines.Count == 0)
        {
            return null;
        }

        IReadOnlyDictionary<Guid, decimal>? result = null;
        try
        {
            var answers = new List<SalesOrderDeliveryReadAnswerV1>();
            foreach (var orderId in lines.Select(line => line.OrderId).Distinct())
            {
                var answer = await customerReturns.ReadApprovedReturnsAsync(orderId, cancellationToken);
                if (answer is null || answer.SalesOrderId != orderId || answer.Lines is null) throw new SalesShippedAnswerInvalidException();
                // The shipped total's own measure (one unit rule): the returned total read as an owner's quantity of the line.
                answers.Add(new(answer.CompanyId, orderId, [.. answer.Lines.Select(line => new SalesOrderLineDeliveryV1(line.SalesOrderLineId, line.UnitId, line.ApprovedReturnedQuantity, 0m))]));
            }

            var totals = await SalesShippedInUnit.SumAsync(scope.CompanyId, answers, lines.Select(line => line.OrderLineId).Distinct()
                .ToDictionary(line => line, _ => unitId), shippedConversion, cancellationToken);
            if (totals.Values.All(total => total is not null)) result = totals.ToDictionary(total => total.Key, total => total.Value!.Value);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result = null;
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return result ?? (required ? throw new SalesDraftServiceException(503, "service_unavailable") : null);
    }

    private async Task<IReadOnlyList<(Guid AllocationId, decimal Kept, string Reason)>> ReleasesAsync(Scope scope,
        SalesContractCommitment commitment, IReadOnlyDictionary<Guid, SalesOrderDraft> drafts, CancellationToken cancellationToken)
    {
        var releases = new List<(Guid, decimal, string)>();
        var closed = new List<SalesContractAllocationRevision>();
        foreach (var allocation in commitment.Allocations.Where(item => item.Quantity > 0m))
        {
            if (!drafts.TryGetValue(allocation.OrderId, out var draft))
            {
                continue;
            }

            var line = draft.AllLines.FirstOrDefault(item => item.Id == allocation.OrderLineId);
            if (draft.State == SalesDraftState.Cancelled || line is null || line.IsRemoved)
            {
                releases.Add((allocation.AllocationId, 0m, ReleaseCancelled));
            }
            else if (draft.State == SalesDraftState.Closed || draft.IsLineClosed(line.Id))
            {
                closed.Add(allocation);
            }
        }

        if (closed.Count == 0 || deliveries is null)
        {
            return releases;
        }

        var answers = await GuardedAsync(scope, WritePermission,
            () => ReadDeliveriesInBatchesAsync(deliveries, [.. closed.Select(item => item.OrderId).Distinct()], scope.CompanyId,
                cancellationToken),
            cancellationToken);
        // A4 / S29: a shipment in another unit counts through a verified conversion; unknown → this release waits (left as is).
        var totals = await ShippedInUnitAsync(scope, WritePermission, answers,
            closed.Select(item => item.OrderLineId).Distinct().ToDictionary(line => line, _ => commitment.UnitId), cancellationToken);
        foreach (var allocation in closed)
        {
            if (totals[allocation.OrderLineId]?.Total is { } shipped)
            {
                releases.Add((allocation.AllocationId, Math.Min(allocation.Quantity, shipped), ReleaseClosed));
            }
        }

        return releases;
    }

    /// <summary>
    /// A4 / S29: the owner's shipped totals of <paramref name="lines"/> in the given units (null = a shipment in another unit
    /// without a verified conversion). A malformed answer refuses (503 reference_provider_invalid); the fence is measured after.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, SalesLineShipped?>> ShippedInUnitAsync(Scope scope, string permission,
        IReadOnlyList<SalesOrderDeliveryReadAnswerV1> answers, IReadOnlyDictionary<Guid, Guid> lines, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, SalesLineShipped?> totals;
        try
        {
            totals = await SalesShippedInUnit.SumLinkedAsync(scope.CompanyId, answers, lines, shippedConversion, cancellationToken);
        }
        catch (SalesShippedAnswerInvalidException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.ReferenceProviderInvalid);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return totals;
    }

    private static string Field(string code) => code switch
    {
        SalesRuleCodes.ContractCommitmentCustomerMismatch => "orderId",
        SalesRuleCodes.UnitMismatch => "orderLineId",
        SalesRuleCodes.ContractReasonRequired or SalesRuleCodes.ContractReasonTooLong => "reason",
        _ => "quantity",
    };

    private static SalesRuleException NotFoundLine() =>
        new(SalesRuleCodes.ContractAllocationNotFound, "Sipariş satırı bulunamadı.");

    private static decimal ParseQuantity(string text)
    {
        try
        {
            return SalesContractJson.ParseDecimal(text, positive: true);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SalesDraftServiceException(400, "validation_failed", [new("quantity", "validation_failed")]);
        }
    }

    /// <summary>
    /// AG-110 decision: "bağlantı kalanı" is never shown alone. T = committed, Ü = approved net product
    /// determination (the bound total), S = net definite shipment of the bound lines (each line's shipped quantity, never above its
    /// allocation; the delivery owner's answer). Shown: T−Ü (product undetermined), Ü−S (determined, not shipped), T−S (not
    /// shipped). Open shipment requests are a separate figure and are never subtracted again. S unknown → the S figures are null.
    /// </summary>
    internal static SalesContractCommitmentView View(SalesContractCommitment item, int contractNo, CommitmentFigures figures) => new(
        item.ContractId,
        contractNo,
        item.PartyId,
        item.CompanyAccountId,
        item.UnitId,
        SalesContractCommitmentJson.Text(item.CommittedQuantity),
        SalesContractCommitmentJson.Text(item.AllocatedQuantity),
        SalesContractCommitmentJson.Text(item.Remaining),
        figures.Shipped is { } shipped ? SalesContractCommitmentJson.Text(shipped) : null,
        figures.Shipped is { } s1 ? SalesContractCommitmentJson.Text(item.AllocatedQuantity - s1) : null,
        figures.Shipped is { } s2 ? SalesContractCommitmentJson.Text(item.CommittedQuantity - s2) : null,
        figures.OpenRequests is { } open ? SalesContractCommitmentJson.Text(open) : null,
        item.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
        item.CreatedBy,
        item.CreatedAtUtc,
        [.. item.Allocations.Select(allocation => new SalesContractAllocationView(
            allocation.AllocationId,
            allocation.OrderId,
            allocation.OrderLineId,
            allocation.ProductId,
            allocation.Revision,
            SalesContractCommitmentJson.Text(allocation.Quantity),
            allocation.Quantity > 0m,
            [.. item.Revisions.Where(revision => revision.AllocationId == allocation.AllocationId)
                .Select(revision => new SalesContractAllocationRevisionView(revision.Revision,
                    SalesContractCommitmentJson.Text(revision.Quantity), SalesContractCommitmentJson.Text(revision.Delta),
                    revision.Change.ToString(), revision.ProductId, revision.RecordedBy, revision.RecordedAtUtc, revision.Reason))]))],
        [.. item.IncreaseProposals.Select(proposal => new SalesContractIncreaseProposalView(proposal.ProposalId, proposal.ProposalNo,
            SalesContractCommitmentJson.Text(proposal.FromQuantity), SalesContractCommitmentJson.Text(proposal.ToQuantity),
            proposal.State.ToString(), proposal.ProposedBy, proposal.ProposedAtUtc, proposal.Reason, proposal.DecidedBy,
            proposal.DecidedAtUtc, proposal.DecisionReason))],
        // AG-049: the four buckets (server-computed; the screen never recomputes them).
        SalesQuantityBuckets.Of(item.CommittedQuantity, figures.BucketLines
            ?? [.. item.Allocations.Where(allocation => allocation.Quantity > 0m)
                .Select(allocation => new SalesQuantityBucketLine(allocation.Quantity, null, null))]));

    /// <summary>
    /// S (net definite shipment of the bound lines, each capped at its allocation) and the open shipment requests of the bound lines,
    /// read from their owners under the fence. An owner that is absent or cannot answer leaves its figure null (never zero).
    /// </summary>
    private async Task<CommitmentFigures> FiguresAsync(Scope scope, string permission, SalesContractCommitment commitment,
        CancellationToken cancellationToken)
    {
        var active = commitment.Allocations.Where(item => item.Quantity > 0m).ToArray();
        if (active.Length == 0)
        {
            return new CommitmentFigures(0m, 0m, []);
        }

        var shippedByLine = new Dictionary<Guid, SalesLineShipped>();
        decimal? shipped = null;
        if (deliveries is not null)
        {
            try
            {
                // A4 / S29: a shipment in another unit counts through a verified conversion; unknown or malformed → S is null.
                var totals = await SalesShippedInUnit.SumLinkedAsync(scope.CompanyId, await ReadDeliveriesInBatchesAsync(deliveries,
                        [.. active.Select(item => item.OrderId).Distinct()], scope.CompanyId, cancellationToken),
                    active.Select(item => item.OrderLineId).Distinct().ToDictionary(line => line, _ => commitment.UnitId),
                    shippedConversion, cancellationToken);
                if (totals.Values.All(total => total is not null))
                {
                    foreach (var (line, total) in totals)
                    {
                        shippedByLine[line] = total!.Value;
                    }

                    shipped = active.Sum(item => Math.Min(item.Quantity,
                        shippedByLine.TryGetValue(item.OrderLineId, out var line) ? line.Total : 0m));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                shipped = null;
            }

            await RequireStillAsync(scope, permission, cancellationToken);
        }

        var returned = shipped is null ? null : await ReturnedAsync(scope, permission,
            [.. active.Select(item => (item.OrderId, item.OrderLineId))], commitment.UnitId, required: false, cancellationToken);
        decimal? openRequests = null;
        // AG-049: each bound share with its line's ACTUAL shipped total and open request parts (the buckets' own reading; the
        // capped S above stays the AG-110 figure). Unknown shipped or no request owner → the line is unknown (never 0).
        var bucketLines = active.Select(item => new SalesQuantityBucketLine(item.Quantity, null, null)).ToList();
        if (shipmentRequests is not null && shipped is not null)
        {
            var open = 0m;
            bucketLines.Clear();
            foreach (var allocation in active)
            {
                var ledger = await StoreAsync(scope, permission,
                    () => shipmentRequests.FindShipmentRequestsAsync(allocation.OrderLineId, cancellationToken), cancellationToken);
                var onLine = shippedByLine.TryGetValue(allocation.OrderLineId, out var line) ? line : 0m;
                var lineOpen = ledger?.OpenQuantity(onLine) ?? 0m;
                open += lineOpen;
                bucketLines.Add(new SalesQuantityBucketLine(allocation.Quantity, Math.Max(0m, onLine.Total), lineOpen,
                    returned?.GetValueOrDefault(allocation.OrderLineId)));
            }

            openRequests = open;
        }

        return new CommitmentFigures(shipped, openRequests, bucketLines);
    }

    /// <summary>
    /// R9 (5): the delivery owner's answers for <paramref name="orderIds"/> read in groups of at most
    /// <see cref="ISalesOrderDeliveryReadPortV1.MaximumBatchSize"/> (the port's per-call bound; the business bound
    /// <see cref="SalesContractCommitmentApiV1.MaximumOrdersChecked"/> is not raised). EVERY group is verified: every answer is of
    /// <paramref name="companyId"/> and of an asked order, and every asked order has exactly one answer — an order the owner holds
    /// nothing for answers an EMPTY list, which is valid; a MISSING answer is not. Any failure in any group (the last one
    /// included) throws, so the caller makes no partial approval or release.
    /// </summary>
    public static async Task<IReadOnlyList<SalesOrderDeliveryReadAnswerV1>> ReadDeliveriesInBatchesAsync(
        ISalesOrderDeliveryReadPortV1 port, IReadOnlyCollection<Guid> orderIds, Guid companyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(orderIds);
        var distinct = orderIds.Distinct().ToArray();
        var answers = new List<SalesOrderDeliveryReadAnswerV1>(distinct.Length);
        foreach (var batch in distinct.Chunk(ISalesOrderDeliveryReadPortV1.MaximumBatchSize))
        {
            var read = await port.ReadOrdersDeliveriesAsync(batch, cancellationToken);
            if (read is null || read.Any(answer => answer is null || answer.CompanyId != companyId || answer.Lines is null)
                || read.Count != batch.Length
                || read.Select(answer => answer.OrderId).Distinct().Count() != batch.Length
                || batch.Any(orderId => read.All(answer => answer.OrderId != orderId)))
            {
                throw new InvalidOperationException("Teslim sahibinin bir grup cevabı eksik, fazla ya da başka şirketin.");
            }

            answers.AddRange(read);
        }

        return answers;
    }

    /// <summary>S and the open shipment requests of one commitment; null = the owner did not answer.</summary>
    internal sealed record CommitmentFigures(decimal? Shipped, decimal? OpenRequests,
        IReadOnlyList<SalesQuantityBucketLine>? BucketLines = null);

    // ---- replay ---------------------------------------------------------------------------------------------------------------

    private SalesDraftWriteEnvelope Envelope(Scope scope, SalesCommandMetadata metadata) =>
        new(scope.ActorId, WritePermission, scope.RoleCodes, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey,
            correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent);

    private Task<SalesContractCommitmentReplay?> FindReplayAsync(Scope scope, SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken) =>
        StoreAsync(scope, WritePermission,
            () => commitments.FindCommitmentReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);

    private async Task<SalesContractCommitmentCommandResult> ReplayedAsync(Scope scope, SalesContractCommitmentReplay replay,
        CancellationToken cancellationToken, string? permission = null)
    {
        var fence = permission ?? scope.Permission;
        if (replay.Refusal is { } refusal)
        {
            throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors, isReplay: true,
                originalCorrelationId: replay.OriginalCorrelationId);
        }

        var commitment = replay.Commitment!;
        var contract = await StoreAsync(scope, fence,
            () => contracts.FindContractAsync(commitment.ContractId, cancellationToken), cancellationToken);
        return new SalesContractCommitmentCommandResult(View(commitment, contract?.ContractNo ?? 0,
            await FiguresAsync(scope, fence, commitment, cancellationToken)), true,
            replay.OriginalCorrelationId);
    }

    private async Task<SalesContractCommitmentCommandResult> TerminalAsync(Scope scope, SalesDraftWriteEnvelope envelope,
        string requestHash, string commandName, Guid contractId, SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken)
    {
        await RequireStillAsync(scope, envelope.PermissionCode, cancellationToken);
        try
        {
            await commitments.RecordCommitmentRefusalAsync(envelope, requestHash, commandName, contractId, refusal, cancellationToken);
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            var won = await StoreAsync(scope, envelope.PermissionCode,
                () => commitments.FindCommitmentReplayAsync(envelope, requestHash, commandName, cancellationToken), cancellationToken);
            if (won is not null)
            {
                return await ReplayedAsync(scope, won, cancellationToken, envelope.PermissionCode);
            }
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        throw new SalesDraftServiceException(refusal.Status, refusal.Code, refusal.Errors);
    }

    private async Task<SalesContractCommitmentCommandResult> ResultAsync(Scope scope, SalesContractCommitmentStoreResult stored,
        CancellationToken cancellationToken)
    {
        var fence = scope.Permission;
        var contract = await StoreAsync(scope, fence,
            () => contracts.FindContractAsync(stored.Commitment.ContractId, cancellationToken), cancellationToken);
        return new(View(stored.Commitment, contract?.ContractNo ?? 0,
                await FiguresAsync(scope, fence, stored.Commitment, cancellationToken)),
            stored.Outcome == SalesDraftWriteOutcome.Replayed,
            stored.OriginalCorrelationId);
    }

    // ---- fences -------------------------------------------------------------------------------------------------------------

    private async Task<Scope> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            throw new SalesDraftServiceException(401, "unauthenticated");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        if (!ErpPermissions.IsKnown(permission))
        {
            throw new SalesDraftServiceException(503, SalesDraftProblemCodesV1.PermissionUnregistered);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var measured = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!measured.IsGranted || !measured.IsCompanyWide || !Matches(companyId, actorId))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }

        return new Scope(companyId, actorId, [.. measured.RoleCodes.Order(StringComparer.Ordinal)], permission);
    }

    private async Task RequireStillAsync(Scope scope, string permission, CancellationToken cancellationToken)
    {
        var current = await RequireAsync(permission, cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }

    /// <summary>AG-006: the "all sales records" name, the same as the contract service's (not catalogued yet: not activated).</summary>
    internal string RecordsAllReadPermission { get; init; } = SalesDraftServiceBindings.ProposedRecordsAllRead;

    /// <summary>AG-006: the caller's record visibility under the same "all sales records" name as the contract service.</summary>
    private async Task<RecordVisibilityV1> RecordVisibilityAsync(Scope scope, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, scope.CompanyId,
            scope.ActorId, cancellationToken);
        return Matches(scope.CompanyId, scope.ActorId) ? visibility : throw new SalesDraftServiceException(403, "forbidden");
    }

    /// <summary>
    /// AG-006: the command gate, before the key's replay, the version and the commitment. A hidden contract is answered like a
    /// missing one; an actor who sees all is never asked further.
    /// </summary>
    private async Task RequireVisibleContractAsync(Scope scope, string permission, Guid contractId, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return;
        }

        var contract = contractId == Guid.Empty ? null
            : await StoreAsync(scope, permission, () => contracts.FindContractAsync(contractId, cancellationToken), cancellationToken);
        if (contract is null || !visibility.Sees(contract.CreatedBy))
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
    }

    private bool Matches(Guid companyId, string actorId) =>
        currentUser.IsAuthenticated
        && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && companyContext.IsResolved
        && companyContext.CompanyId == companyId
        && currentUser.CanAccessCompany(companyId);

    private async Task<T> GuardedAsync<T>(Scope scope, string permission, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        T result;
        try
        {
            result = await read();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, "service_unavailable");
        }

        cancellationToken.ThrowIfCancellationRequested();
        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    private async Task<T> StoreAsync<T>(Scope scope, string permission, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        T result;
        try
        {
            result = await read();
        }
        catch (SalesDraftStoreException exception)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw Store(exception);
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return result;
    }

    private static SalesDraftServiceException Store(SalesDraftStoreException exception) => exception.Code switch
    {
        SalesDraftStoreCodes.SameKeyPayloadMismatch => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.SameKeyPayloadMismatch, innerException: exception),
        SalesDraftStoreCodes.ConcurrentChange => new SalesDraftServiceException(409, SalesDraftProblemCodesV1.ConcurrentChange, innerException: exception),
        SalesDraftStoreCodes.CompanyContextMismatch => new SalesDraftServiceException(403, "forbidden", innerException: exception),
        SalesDraftStoreCodes.ValueDoesNotFit => new SalesDraftServiceException(422, "validation_failed", [new("commitment", exception.Code)], innerException: exception),
        _ => new SalesDraftServiceException(503, "service_unavailable", innerException: exception),
    };

    /// <summary>The fenced actor and the operation's own permission (every later fence of the call measures the same name).</summary>
    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes, string Permission);

    /// <summary>
    /// R11 (finding 2): the order version the target line's hold was read at, carried into the save as the order row's concurrency
    /// condition (null when the command names no order line that was read).
    /// </summary>
    public static SalesOrderVersionFence? TargetFence(Guid? targetOrderId, IReadOnlyDictionary<Guid, SalesOrderDraft> drafts)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        return targetOrderId is { } orderId && drafts.TryGetValue(orderId, out var draft)
            ? new SalesOrderVersionFence(orderId, draft.Version)
            : null;
    }
}

using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.CustomerReceipts;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerGoodsReceiptCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>
/// URT-D38 (AG-042): records a customer goods receipt, undoes one of its lines, and reads receipts.
/// Authority is measured fresh and company-wide before anything is read, after every owner answer and inside the store's
/// transaction. The owner must be an active customer of the company, the location an active internal one, and every product
/// stockable at the card version the form read. A same-key replay is answered before those owners are asked again. A refusal
/// writes nothing and does not use the key up.
/// </summary>
internal sealed class InventoryCustomerGoodsReceiptService(
    InventoryStore store,
    ICompanyContext company,
    ICurrentUser user,
    IErpAuthorityRevalidationService authority,
    TimeProvider timeProvider,
    IInventoryLocationStatusPort? locations = null,
    IInventoryProductStockPort? products = null,
    IInventoryOpeningOwnerAccountPortV1? owners = null,
    IInventoryStockOwnerDisplaySourceV1? ownerDisplay = null) : IInventoryCustomerGoodsReceiptServiceV1
{
    private const int MaximumIdentityLength = 128;
    private const int MaximumReasonLength = 1000;

    private static readonly string[] ReadPermissions = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];

    public async Task<InventoryCustomerGoodsReceiptResultV1> RecordAsync(RecordInventoryCustomerGoodsReceiptV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string[] permission = [InventoryPermissionManifestV1.CustomerGoodsReceiptRecord];
        var scope = await RequireAsync(permission, cancellationToken);
        var metadata = Metadata(transport, scope, permission[0]);
        var keyHash = InventoryStore.GenealogyHash(metadata.IdempotencyKey);
        var payloadHash = InventoryStore.GenealogyPayloadHash(request);
        var prior = await store.FindCustomerReceiptReplayAsync(InventoryCustomerGoodsReceiptApiV1.RecordCommand, keyHash,
            payloadHash, scope.ActorId, cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);
        if (prior is null)
        {
            var receipt = Parse(request, scope.CompanyId);
            var proof = await RequireOwnerAsync(request.OwnerPartyId, request.OwnerCompanyAccountId, scope, permission, cancellationToken);
            await RequireLocationAsync(receipt.LocationId, scope, permission, cancellationToken);
            var names = await RequireProductsAsync(request, scope, permission, cancellationToken);
            prior = await store.RecordCustomerGoodsReceiptAsync(receipt, request.OwnerCompanyAccountId, proof, names, keyHash,
                payloadHash, metadata, token => RequireStillAsync(scope, permission, token), cancellationToken);
        }

        return await ResultAsync(prior, request.ReceiptId, metadata, scope, cancellationToken);
    }

    public async Task<InventoryCustomerGoodsReceiptResultV1> ReverseLineAsync(Guid receiptId, Guid lineId,
        ReverseInventoryCustomerGoodsReceiptLineV1 request, InventoryCommandMetadata transport,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string[] permission = [InventoryPermissionManifestV1.CustomerGoodsReceiptReverse];
        var scope = await RequireAsync(permission, cancellationToken);
        var metadata = Metadata(transport, scope, permission[0]);
        if (receiptId == Guid.Empty || lineId == Guid.Empty)
        {
            throw Error(404, Codes.NotFound);
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaximumReasonLength)
        {
            throw Validation("reason", Codes.ValidationFailed);
        }

        if (string.IsNullOrEmpty(request.ExpectedLabelVersion) || !request.ExpectedLabelVersion.All(char.IsAsciiDigit)
            || !long.TryParse(request.ExpectedLabelVersion, out var version) || version < 1)
        {
            throw Validation("expectedLabelVersion", Codes.ValidationFailed);
        }

        var prior = await store.ReverseCustomerGoodsReceiptLineAsync(receiptId, lineId, version, reason,
            InventoryStore.GenealogyHash(metadata.IdempotencyKey),
            InventoryStore.GenealogyPayloadHash(new { receiptId, lineId, expectedLabelVersion = version, reason }), metadata,
            token => RequireStillAsync(scope, permission, token), cancellationToken);
        return await ResultAsync(prior, receiptId, metadata, scope, cancellationToken);
    }

    public async Task<InventoryCustomerGoodsReceiptViewV1> ReadAsync(Guid receiptId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermissions, cancellationToken);
        var view = await store.ReadCustomerGoodsReceiptAsync(receiptId, cancellationToken);
        await RequireStillAsync(scope, ReadPermissions, cancellationToken);
        if (view is null)
        {
            throw Error(404, Codes.NotFound);
        }

        var named = await NamedAsync(view, scope, cancellationToken);
        await RequireStillAsync(scope, ReadPermissions, cancellationToken);
        return named;
    }

    public async Task<InventoryCustomerGoodsReceiptListV1> ListAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermissions, cancellationToken);
        var list = await store.ListCustomerGoodsReceiptsAsync(cancellationToken);
        await RequireStillAsync(scope, ReadPermissions, cancellationToken);
        var names = await OwnerNamesAsync(scope, [.. list.Items.Select(item => item.OwnerPartyId).Distinct()], cancellationToken);
        await RequireStillAsync(scope, ReadPermissions, cancellationToken);
        return list with
        {
            Items = [.. list.Items.Select(item => names.TryGetValue(item.OwnerPartyId, out var owner)
                ? item with { OwnerCode = owner.Code, OwnerName = owner.Name } : item)],
        };
    }

    /// <summary>
    /// Records goods that wait for their document or weighing. Nothing is stocked: only the waiting record, its command and its
    /// audit event are written, under the same grant as the receipt that later completes it.
    /// </summary>
    public async Task<InventoryCustomerGoodsArrivalResultV1> RecordArrivalAsync(RecordInventoryCustomerGoodsArrivalV1 request,
        InventoryCommandMetadata transport, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string[] permission = [InventoryPermissionManifestV1.CustomerGoodsReceiptRecord];
        var scope = await RequireAsync(permission, cancellationToken);
        var metadata = Metadata(transport, scope, permission[0]);
        var keyHash = InventoryStore.GenealogyHash(metadata.IdempotencyKey);
        var payloadHash = InventoryStore.GenealogyPayloadHash(request);
        var prior = await store.FindCustomerReceiptReplayAsync(InventoryCustomerGoodsReceiptApiV1.RecordArrivalCommand, keyHash,
            payloadHash, scope.ActorId, cancellationToken);
        await RequireStillAsync(scope, permission, cancellationToken);
        if (prior is null)
        {
            var arrival = ParseArrival(request, scope.CompanyId);
            var proof = await RequireOwnerAsync(request.OwnerPartyId, request.OwnerCompanyAccountId, scope, permission, cancellationToken);
            await RequireLocationAsync(arrival.LocationId, scope, permission, cancellationToken);
            prior = await store.RecordCustomerGoodsArrivalAsync(arrival, request.OwnerCompanyAccountId, proof, keyHash, payloadHash,
                metadata, token => RequireStillAsync(scope, permission, token), cancellationToken);
        }

        var view = await store.ReadCustomerGoodsArrivalAsync(prior?.ReceiptId ?? request.ArrivalId, cancellationToken)
            ?? throw Error(503, Codes.Unavailable);
        var names = await OwnerNamesAsync(scope, [view.OwnerPartyId], cancellationToken);
        return new InventoryCustomerGoodsArrivalResultV1(Named(view, names), prior is not null,
            prior?.OriginalCorrelationId ?? metadata.CorrelationId);
    }

    public async Task<InventoryCustomerGoodsArrivalListV1> ListArrivalsAsync(CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermissions, cancellationToken);
        var list = await store.ListCustomerGoodsArrivalsAsync(cancellationToken);
        await RequireStillAsync(scope, ReadPermissions, cancellationToken);
        var names = await OwnerNamesAsync(scope, [.. list.Items.Select(item => item.OwnerPartyId).Distinct()], cancellationToken);
        await RequireStillAsync(scope, ReadPermissions, cancellationToken);
        return list with { Items = [.. list.Items.Select(item => Named(item, names))] };
    }

    private static InventoryCustomerGoodsArrivalViewV1 Named(InventoryCustomerGoodsArrivalViewV1 view,
        IReadOnlyDictionary<Guid, (string Code, string Name)> names) =>
        names.TryGetValue(view.OwnerPartyId, out var owner) ? view with { OwnerCode = owner.Code, OwnerName = owner.Name } : view;

    private CustomerGoodsArrival ParseArrival(RecordInventoryCustomerGoodsArrivalV1 request, Guid companyId)
    {
        if (request.OwnerCompanyAccountId == Guid.Empty)
        {
            throw Validation("ownerCompanyAccountId", Codes.ValidationFailed);
        }

        if (request.ArrivedAtUtc > timeProvider.GetUtcNow())
        {
            throw Validation("arrivedAtUtc", Codes.ValidationFailed);
        }

        Kilograms? declared = null;
        if (request.DeclaredKg is not null)
        {
            declared = InventoryStore.TryQuantity(request.DeclaredKg, out var quantity)
                ? quantity : throw Validation("declaredKg", Codes.ValidationFailed);
        }

        try
        {
            return new CustomerGoodsArrival(request.ArrivalId, companyId, request.OwnerPartyId, request.LocationId,
                request.ArrivedAtUtc, request.TemporaryReference, request.DocumentMissing, request.WeighingMissing,
                request.ResponsiblePerson, declared, request.Note);
        }
        catch (InventoryRuleException exception)
        {
            throw Error(400, InventoryRuleCodes.InvalidCustomerReceipt, [new("arrival", exception.Code)]);
        }
    }

    /// <summary>The committed receipt as it stands now, for a first answer and for a replay alike.</summary>
    private async Task<InventoryCustomerGoodsReceiptResultV1> ResultAsync(InventoryStore.CustomerReceiptReplay? replay,
        Guid receiptId, InventoryCommandMetadata metadata, Scope scope, CancellationToken cancellationToken)
    {
        var view = await store.ReadCustomerGoodsReceiptAsync(replay?.ReceiptId ?? receiptId, cancellationToken)
            ?? throw Error(503, Codes.Unavailable);
        return new InventoryCustomerGoodsReceiptResultV1(await NamedAsync(view, scope, cancellationToken), replay is not null,
            replay?.OriginalCorrelationId ?? metadata.CorrelationId);
    }

    /// <summary>The request as the domain's receipt; every refused line is named and no owner is asked before.</summary>
    private CustomerGoodsReceipt Parse(RecordInventoryCustomerGoodsReceiptV1 request, Guid companyId)
    {
        if (request.OwnerCompanyAccountId == Guid.Empty)
        {
            throw Validation("ownerCompanyAccountId", Codes.ValidationFailed);
        }

        if (AiReadToolSupportV1.BusinessDay(timeProvider.GetUtcNow()) is not { } today)
        {
            throw Error(503, Codes.Unavailable);
        }

        if (request.ReceivedOn > today)
        {
            throw Validation("receivedOn", Codes.ValidationFailed);
        }

        CustomerGoodsReceiptEvidence evidence;
        try
        {
            evidence = new CustomerGoodsReceiptEvidence(request.DocumentNumber, request.DocumentDate, request.WeighingTicketNumber);
        }
        catch (InventoryRuleException exception)
        {
            throw Error(400, exception.Code, [new(exception.Code switch
            {
                InventoryRuleCodes.CustomerReceiptDocumentRequired => "documentNumber",
                InventoryRuleCodes.CustomerReceiptWeighingRequired => "weighingTicketNumber",
                _ => "evidence",
            }, exception.Code)]);
        }

        var issues = new List<InventoryFieldIssueV1>();
        var lines = new List<CustomerGoodsReceiptLine>();
        for (var index = 0; index < (request.Lines?.Count ?? 0); index++)
        {
            var line = request.Lines![index];
            var prefix = $"lines[{index}]";
            if (line is null)
            {
                issues.Add(new(prefix, Codes.ValidationFailed));
                continue;
            }

            if (string.IsNullOrWhiteSpace(line.ProductVersion) || line.ProductVersion.Length > MaximumIdentityLength)
            {
                issues.Add(new($"{prefix}.productVersion", Codes.ValidationFailed));
            }

            if (!InventoryStore.TryQuantity(line.QuantityKg, out var quantity))
            {
                issues.Add(new($"{prefix}.quantityKg", Codes.ValidationFailed));
                continue;
            }

            if (line.PieceCount is <= 0)
            {
                issues.Add(new($"{prefix}.pieceCount", Codes.ValidationFailed));
                continue;
            }

            try
            {
                var lot = new MaterialLot(Guid.NewGuid(), companyId, line.ProductId, line.HeatNumber, line.CoilNumber);
                lines.Add(new CustomerGoodsReceiptLine(Guid.NewGuid(), lot,
                    new MaterialLabel(Guid.NewGuid(), companyId, line.LabelCode, line.ProductId, lot.Id, line.ProductVersion,
                        heatNumber: line.HeatNumber, coilNumber: line.CoilNumber),
                    quantity, line.PieceCount is { } pieces ? PieceCount.Positive(pieces) : null));
            }
            catch (InventoryRuleException)
            {
                issues.Add(new(prefix, Codes.ValidationFailed));
            }
        }

        if (issues.Count > 0)
        {
            throw Error(400, Codes.ValidationFailed, issues);
        }

        try
        {
            return new CustomerGoodsReceipt(request.ReceiptId, companyId, request.OwnerPartyId, request.LocationId,
                request.ReceivedOn, evidence, request.Note, lines, request.ArrivalId);
        }
        catch (InventoryRuleException exception)
        {
            throw Error(400, InventoryRuleCodes.InvalidCustomerReceipt, [new("receipt", exception.Code)]);
        }
    }

    private async Task<InventoryOpeningOwnerProofV1> RequireOwnerAsync(Guid ownerPartyId, Guid ownerCompanyAccountId, Scope scope,
        string[] permission, CancellationToken cancellationToken)
    {
        var answer = await AskAsync(() => owners?.GetAuthorizedAsync(ownerPartyId, ownerCompanyAccountId, cancellationToken),
            InventoryOpeningCodesV1.OwnerAccountUnavailable, scope, permission, cancellationToken);
        switch (answer.Outcome)
        {
            case InventoryOpeningOwnerAccountOutcomeV1.Denied:
                throw Error(403, Codes.Forbidden);
            case InventoryOpeningOwnerAccountOutcomeV1.Found or InventoryOpeningOwnerAccountOutcomeV1.NotFound:
                break;
            default:
                throw Error(503, InventoryOpeningCodesV1.OwnerAccountUnavailable);
        }

        var account = answer.Outcome == InventoryOpeningOwnerAccountOutcomeV1.Found ? answer.Account : null;
        return account is not null && account.PartyId == ownerPartyId
            && account.CompanyPartyAccountId == ownerCompanyAccountId && account.CompanyId == scope.CompanyId
            && account.PartyIsActive && account.AccountIsActive && account.HasCustomerRole
            && !string.IsNullOrWhiteSpace(account.PartyVersion) && !string.IsNullOrWhiteSpace(account.AccountVersion)
                ? new InventoryOpeningOwnerProofV1(account.CompanyPartyAccountId, account.PartyVersion, account.AccountVersion)
                : throw Error(422, Codes.OwnerIneligible, [new("ownerPartyId", Codes.OwnerIneligible)]);
    }

    private async Task RequireLocationAsync(Guid locationId, Scope scope, string[] permission, CancellationToken cancellationToken)
    {
        var status = await AskAsync(() => locations?.ReadAsync(scope.CompanyId, locationId, cancellationToken),
            InventoryOpeningCodesV1.LocationUnavailable, scope, permission, cancellationToken);
        var refusal = status switch
        {
            InventoryLocationStatus.Active => null,
            InventoryLocationStatus.NotFound => Codes.LocationNotFound,
            InventoryLocationStatus.Inactive => Codes.LocationInactive,
            InventoryLocationStatus.External => Codes.LocationExternal,
            _ => throw Error(503, InventoryOpeningCodesV1.LocationUnavailable),
        };
        if (refusal is not null)
        {
            throw Error(422, refusal, [new("locationId", refusal)]);
        }
    }

    private async Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> RequireProductsAsync(
        RecordInventoryCustomerGoodsReceiptV1 request, Scope scope, string[] permission, CancellationToken cancellationToken)
    {
        var answers = new Dictionary<(Guid, string), InventoryProductStockAnswer>();
        var names = new Dictionary<Guid, (string, string)>();
        var issues = new List<InventoryFieldIssueV1>();
        var uncounted = new List<InventoryFieldIssueV1>();
        for (var index = 0; index < request.Lines.Count; index++)
        {
            var line = request.Lines[index];
            if (!answers.TryGetValue((line.ProductId, line.ProductVersion), out var answer))
            {
                answer = await AskAsync(() => products?.EvaluateAsync(line.ProductId, line.ProductVersion, request.ReceivedOn, cancellationToken),
                    InventoryOpeningCodesV1.ProductEligibilityUnavailable, scope, permission, cancellationToken);
                answers[(line.ProductId, line.ProductVersion)] = answer;
            }

            if (!answer.IsEligible)
            {
                issues.AddRange(answer.Issues.Count == 0
                    ? [new($"lines[{index}].productId", Codes.ProductIneligible)]
                    : answer.Issues.Select(issue => new InventoryFieldIssueV1($"lines[{index}].{issue.Field}", issue.Code)));
            }
            else if (string.IsNullOrWhiteSpace(answer.ProductCode) || string.IsNullOrWhiteSpace(answer.ProductName))
            {
                throw Error(503, InventoryOpeningCodesV1.ProductEligibilityUnavailable);
            }
            else
            {
                names[line.ProductId] = (answer.ProductCode, answer.ProductName);
                // AG-020: a family counted in pieces is received with its count; it is never derived from the kilograms.
                if (answer.TracksPieces && line.PieceCount is null)
                {
                    uncounted.Add(new($"lines[{index}].pieceCount", InventoryOpeningCodesV1.PieceCountRequired));
                }
            }
        }

        if (issues.Count > 0)
        {
            throw Error(422, Codes.ProductIneligible, issues);
        }

        return uncounted.Count == 0 ? names : throw Error(400, Codes.ValidationFailed, uncounted);
    }

    /// <summary>One owner answer between two authority measurements; an owner that is missing or fails is 503, never a guess.</summary>
    private async Task<T> AskAsync<T>(Func<Task<T>?> ask, string unavailable, Scope scope, string[] permission,
        CancellationToken cancellationToken)
    {
        T answer;
        try
        {
            answer = await (ask() ?? throw Error(503, unavailable));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw exception switch
            {
                InventoryOpeningServiceException { Status: 401 or 403 } => Error(403, Codes.Forbidden),
                InventoryCustomerGoodsReceiptException known => known,
                _ => new InventoryCustomerGoodsReceiptException(503, unavailable, innerException: exception),
            };
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return answer;
    }

    private async Task<InventoryCustomerGoodsReceiptViewV1> NamedAsync(InventoryCustomerGoodsReceiptViewV1 view, Scope scope,
        CancellationToken cancellationToken) =>
        (await OwnerNamesAsync(scope, [view.OwnerPartyId], cancellationToken)).TryGetValue(view.OwnerPartyId, out var owner)
            ? view with { OwnerCode = owner.Code, OwnerName = owner.Name } : view;

    /// <summary>Cari's names of the owners already on an authorized receipt. A name that cannot be read stays absent; it never fails the receipt.</summary>
    private async Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> OwnerNamesAsync(Scope scope,
        IReadOnlyList<Guid> ownerIds, CancellationToken cancellationToken)
    {
        if (ownerDisplay is null || ownerIds.Count == 0)
        {
            return new Dictionary<Guid, (string, string)>();
        }

        try
        {
            var answer = await ownerDisplay.GetAuthorizedBatchAsync(
                new InventoryStockOwnerDisplayBatchRequestV1(scope.CompanyId, scope.ActorId, ownerIds), cancellationToken);
            return answer.Outcome == InventoryStockOwnerDisplayBatchOutcomeV1.Found
                ? answer.Items.Where(item => ownerIds.Contains(item.PartyId)).DistinctBy(item => item.PartyId)
                    .ToDictionary(item => item.PartyId, item => (item.Code, item.LegalName))
                : new Dictionary<Guid, (string, string)>();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new Dictionary<Guid, (string, string)>();
        }
    }

    private static InventoryCommandMetadata Metadata(InventoryCommandMetadata transport, Scope scope, string permission)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (!string.IsNullOrEmpty(transport.ActorId) && !string.Equals(transport.ActorId, scope.ActorId, StringComparison.Ordinal))
        {
            throw Error(403, Codes.Forbidden);
        }

        foreach (var (field, value) in new[] { ("idempotencyKey", transport.IdempotencyKey), ("correlationId", transport.CorrelationId) })
        {
            if (string.IsNullOrWhiteSpace(value) || value != value.Trim() || value.Length > MaximumIdentityLength || value.Any(char.IsControl))
            {
                throw Validation(field, Codes.ValidationFailed);
            }
        }

        return transport with { ActorId = scope.ActorId, PermissionCode = permission, RoleCodes = scope.RoleCodes };
    }

    private async Task<Scope> RequireAsync(string[] permissions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
        {
            throw Error(401, Codes.Unauthenticated);
        }

        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
        {
            throw Error(403, Codes.Forbidden);
        }

        if (permissions.Any(permission => !ErpPermissions.IsKnown(permission)))
        {
            throw Error(503, Codes.PermissionUnregistered);
        }

        var scope = new Scope(company.CompanyId, user.UserId, []);
        return scope with { RoleCodes = await MeasureAsync(scope, permissions, cancellationToken) };
    }

    private Task RequireStillAsync(Scope scope, string[] permissions, CancellationToken cancellationToken) =>
        MeasureAsync(scope, permissions, cancellationToken);

    private async Task<IReadOnlyCollection<string>> MeasureAsync(Scope scope, string[] permissions, CancellationToken cancellationToken)
    {
        var roles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var permission in permissions)
        {
            var measured = Matches(scope)
                ? await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken)
                : throw Error(403, Codes.Forbidden);
            if (!measured.IsGranted || !measured.IsCompanyWide || !Matches(scope))
            {
                throw Error(403, Codes.Forbidden);
            }

            roles.UnionWith(measured.RoleCodes);
        }

        return roles;
    }

    private bool Matches(Scope scope) => user.IsAuthenticated && string.Equals(user.UserId, scope.ActorId, StringComparison.Ordinal)
        && company.IsResolved && company.CompanyId == scope.CompanyId && user.CanAccessCompany(scope.CompanyId);

    private static InventoryCustomerGoodsReceiptException Validation(string field, string code) =>
        Error(400, Codes.ValidationFailed, [new(field, code)]);

    private static InventoryCustomerGoodsReceiptException Error(int status, string code,
        IReadOnlyList<InventoryFieldIssueV1>? issues = null) => new(status, code, issues);

    private sealed record Scope(Guid CompanyId, string ActorId, IReadOnlyCollection<string> RoleCodes);
}

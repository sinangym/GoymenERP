using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Idempotency.Infrastructure.Executions;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.ProductRuntime;

/// <summary>
/// Z-01 (KIM-D152/D153): the global card purpose profile. One person proposes (op 8), another decides (op 9); each reads only
/// its own explicit assignment. Product, canonical global Audit and the global Idempotency terminal share one serializable
/// transaction, exactly like the SAT-D422 classification runtime. The card purpose is only a default suggestion for Purchasing;
/// the account is chosen by the purchase line's purpose and Accounting's mapping, never here.
/// </summary>
public sealed class ProductPurposeProfileRuntime(ProductRuntimeOptions options, ProductDbContext db,
    ICompanyContext company, ICurrentUser user, IGroupSharedMasterAuthorizationService authority,
    IGroupSharedCommandReplayResolver replay, IServiceScopeFactory scopes, ICorrelationContext correlation,
    IProductCommandAttemptObserver observer) : IProductPurposeProfileServiceV1, IProductPurchasePurposeReadPortV1,
    IProductPurposeMappingReadServiceV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int MaximumBulkRead = 500;

    public async Task<ProductPurposeProfileViewV1> GetAsync(Guid productId, CancellationToken token = default)
    {
        RequireEnabled(); var identity = RequireIdentity();
        if (productId == Guid.Empty) throw new ProductPurposeProfileException(400, ProductPurposeProfileCodesV1.InvalidRequest);
        var before = GroupSharedMasterReadContext.FromServerDecision(await authority.GetSnapshotAsync(
            GroupSharedMasterKind.Product, GroupSharedMasterOperation.Read, token));
        RequireIdentity(identity); RequireReadIdentity(before, identity);
        ProductPurposeProfileViewV1? result;
        try { result = await ProductPurposeProfileParticipant.ReadViewAsync(db, identity.CompanyId, productId, token); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { await ReauthorizeReadAsync(before, identity, token); throw Unavailable(); }
        await ReauthorizeReadAsync(before, identity, token);
        return result ?? throw new ProductPurposeProfileException(404, ProductPurposeProfileCodesV1.NotFound);
    }

    /// <summary>V6 2.3: the producible cards under global Product Read, re-authorized after the read like the card read.</summary>
    public async Task<ProductPurposeMappingPageV1> ListProducibleAsync(string? after, int limit, CancellationToken token = default)
    {
        RequireEnabled(); var identity = RequireIdentity();
        if (limit is < 1 or > ProductPurposeMappingContractsV1.MaximumPageSize
            || after is not null && (after.Length == 0 || after.Length > MaximumCodeCursorLength || after != after.Trim() || after.Any(char.IsControl)))
            throw new ProductPurposeProfileException(400, ProductPurposeProfileCodesV1.InvalidRequest);
        var before = GroupSharedMasterReadContext.FromServerDecision(await authority.GetSnapshotAsync(
            GroupSharedMasterKind.Product, GroupSharedMasterOperation.Read, token));
        RequireIdentity(identity); RequireReadIdentity(before, identity);
        ProductPurposeMappingPageV1 result;
        try { result = await ProductPurposeProfileParticipant.ReadProducibleAsync(db, identity.CompanyId, after, limit, token); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { await ReauthorizeReadAsync(before, identity, token); throw Unavailable(); }
        await ReauthorizeReadAsync(before, identity, token);
        return result;
    }

    /// <summary>A cursor is a stored card code; nothing longer can match.</summary>
    public const int MaximumCodeCursorLength = 64;

    async Task<ProductPurchasePurposeReadV1> IProductPurchasePurposeReadPortV1.ReadAsync(Guid companyId,
        IReadOnlyCollection<Guid> productIds, CancellationToken token)
    {
        var identity = RequireIdentity();
        if (companyId != identity.CompanyId) throw new UnauthorizedAccessException();
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count > MaximumBulkRead || productIds.Any(x => x == Guid.Empty)) throw new ArgumentException("Invalid bulk purpose read.");
        if (!options.IsEnabled) return new(ProductPurchasePurposeReadOutcomeV1.Unavailable, []);
        try
        {
            var ids = productIds.Distinct().ToArray();
            var products = await db.Products.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(token);
            var latest = await db.PurposeProfiles.AsNoTracking().Where(x => ids.Contains(x.ProductId))
                .GroupBy(x => x.ProductId).Select(g => g.OrderByDescending(x => x.Version).First()).ToListAsync(token);
            RequireIdentity(identity);
            var byProduct = latest.ToDictionary(x => x.ProductId);
            return new(ProductPurchasePurposeReadOutcomeV1.Found, products.OrderBy(x => x.Id).Select(x =>
            {
                byProduct.TryGetValue(x.Id, out var row);
                // The one derivation from the card's own roles; the default purpose never selects a line's purpose by itself.
                var purpose = row is null ? (ProductDefaultPurchasePurposeV1?)null : (ProductDefaultPurchasePurposeV1)row.DefaultPurchasePurpose;
                var allowed = ProductPurchaseClassesV1.Allowed(ProductPurposeProfileParticipant.Roles(x), row?.BoughtForResale == true);
                // Only an APPROVED profile may default a line's class (a card nobody reviewed never sends goods to 150 by itself).
                return new ProductPurchasePurposeItemV1(x.Id, x.Version.ToString(CultureInfo.InvariantCulture), purpose, allowed,
                    row is null ? null : ProductPurchaseClassesV1.Default(allowed, purpose));
            }).ToArray());
        }
        catch (OperationCanceledException) { throw; }
        catch (UnauthorizedAccessException) { throw; }
        catch { RequireIdentity(identity); return new(ProductPurchasePurposeReadOutcomeV1.Unavailable, []); }
    }

    public async Task<ProductPurposeProfileMutationV1> ProposeAsync(Guid productId, ProposeProductPurposeProfileV1 request,
        ProductPurposeProfileCommandMetadataV1 metadata, CancellationToken token = default)
    {
        const GroupSharedMasterOperation operation = GroupSharedMasterOperation.ProposePurposeProfile;
        RequireEnabled(); var identity = RequireIdentity();
        var initial = await CurrentAuthorityAsync(operation, null, identity, token);
        ProductPurposeProfileV1? profile = request?.Roles is null ? null
            : new(request.Roles, request.BoughtForResale, request.CustomerGoodsProcessing, request.DefaultPurchasePurpose, request.WorkCenters);
        if (request is null || metadata is null || productId == Guid.Empty || request.ProposalId == Guid.Empty
            || !TryVersion(request.ExpectedProductVersion, 1, out var productVersion)
            || !TryVersion(request.ExpectedProfileVersion, 0, out var profileVersion) || profileVersion == long.MaxValue
            || !Canonical(request.Reason, ProductPurposeProfileContractsV1.MaximumReasonLength) || !ValidMetadata(metadata, identity))
        { await CurrentAuthorityAsync(operation, initial, identity, token); throw new ProductPurposeProfileException(400, ProductPurposeProfileCodesV1.InvalidRequest); }
        if (ProductPurposeProfileRulesV1.Validate(profile) is { } rule)
        { await CurrentAuthorityAsync(operation, initial, identity, token); throw new ProductPurposeProfileException(rule.StatusCode, rule.Code); }
        var requestHash = Hash(JsonSerializer.SerializeToUtf8Bytes(new { productId, request.ProposalId, request.ExpectedProductVersion,
            request.ExpectedProfileVersion, request.Roles, request.BoughtForResale, request.CustomerGoodsProcessing, request.DefaultPurchasePurpose,
            WorkCenters = request.WorkCenters.OrderBy(x => x.CompanyId).ThenBy(x => x.WorkCenterId).ToArray(), request.Reason }, Json));
        return await ExecuteAsync(operation, initial, identity, productId, profileVersion, request.Reason, metadata, requestHash,
            (owner, t) => owner.StageProposalAsync(productId, request.ProposalId, productVersion, profileVersion, profile!,
                request.Reason, metadata.CorrelationId, t), token);
    }

    public async Task<ProductPurposeProfileMutationV1> DecideAsync(Guid productId, Guid proposalId, DecideProductPurposeProfileV1 request,
        ProductPurposeProfileCommandMetadataV1 metadata, CancellationToken token = default)
    {
        const GroupSharedMasterOperation operation = GroupSharedMasterOperation.DecidePurposeProfile;
        RequireEnabled(); var identity = RequireIdentity();
        var initial = await CurrentAuthorityAsync(operation, null, identity, token);
        if (request is null || metadata is null || productId == Guid.Empty || proposalId == Guid.Empty || !Enum.IsDefined(request.Decision)
            || !Canonical(request.Reason, ProductPurposeProfileContractsV1.MaximumReasonLength) || !ValidMetadata(metadata, identity))
        { await CurrentAuthorityAsync(operation, initial, identity, token); throw new ProductPurposeProfileException(400, ProductPurposeProfileCodesV1.InvalidRequest); }
        var requestHash = Hash(JsonSerializer.SerializeToUtf8Bytes(new { productId, proposalId, request.Decision, request.Reason }, Json));
        return await ExecuteAsync(operation, initial, identity, productId, 0, request.Reason, metadata, requestHash,
            (owner, t) => owner.StageDecisionAsync(productId, proposalId, request.Decision, request.Reason, metadata.CorrelationId, t), token);
    }

    private async Task<ProductPurposeProfileMutationV1> ExecuteAsync(GroupSharedMasterOperation operation, GroupSharedMasterCommandContext initial,
        Identity identity, Guid productId, long expectedVersion, string reason, ProductPurposeProfileCommandMetadataV1 metadata, string requestHash,
        Func<ProductPurposeProfileParticipant, CancellationToken, Task<ProductPurposeProfileStageV1>> stage, CancellationToken token)
    {
        var keyHash = Hash(Encoding.UTF8.GetBytes(metadata.IdempotencyKey));
        for (var attempt = 0; attempt <= options.MaximumAttempts; attempt++)
        {
            var resolved = await replay.ResolveAsync(operation, keyHash, requestHash, token);
            RequireIdentity(identity); RequireSameAuthority(initial, resolved.Context);
            if (resolved.Kind == GroupSharedCommandReplayKind.Conflict)
                throw new ProductPurposeProfileException(409, ProductPurposeProfileCodesV1.IdempotencyConflict);
            if (resolved.Kind == GroupSharedCommandReplayKind.MatchingReplay)
            {
                var stored = Decode(resolved.Terminal!, identity.CompanyId, productId);
                await CurrentAuthorityAsync(operation, initial, identity, token);
                if (stored.StatusCode >= 400)
                {
                    await using var noteScope = scopes.CreateAsyncScope();
                    noteScope.ServiceProvider.GetRequiredService<IRefusedAttemptRecorderV1>().NoteReplayedRefusal(RefusalClass(stored.StatusCode));
                }
                return Answer(stored, true, resolved.Terminal!.OriginalCorrelationId);
            }
            if (attempt >= options.MaximumAttempts) throw Unavailable();
            var current = await CurrentAuthorityAsync(operation, initial, identity, token);
            await using var connection = new SqlConnection(options.ConnectionString); await connection.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(identity.CompanyId);
            var commitStarted = false;
            try
            {
                await using var owner = await ProductPurposeProfileParticipant.EnlistAsync(connection, transaction, current, token);
                await using var audit = await GroupSharedAuditSession.EnlistAsync(scope.ServiceProvider.GetRequiredService<AuditDbContext>(),
                    connection, transaction, current, token);
                await using var terminal = await GroupSharedCommandTerminalSession.EnlistAsync(connection, transaction, current, keyHash, requestHash, token);
                var staged = await stage(owner, token);
                await observer.ObserveAsync(ProductCommandAttemptStage.ProductFlushed, current, token);
                if (staged.Changed)
                    audit.Enqueue(new GroupSharedAuditEventDraft(current, productId, staged.EventType!, staged.ProductVersionBefore,
                        staged.ProductVersionAfter,
                        staged.BeforeJson!, staged.AfterJson!, reason,
                        metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId,
                        metadata.IdempotencyKey, AuditAiInvolvement.None, null));
                var response = new TerminalResponse(staged.StatusCode, staged.Code, staged.View);
                terminal.Stage(GroupSharedCommandTerminal.Create(GroupSharedCommandBinding.Create(current, keyHash, requestHash),
                    staged.StatusCode, JsonSerializer.Serialize(response, Json), metadata.CorrelationId, 1));
                var fresh = await CurrentAuthorityAsync(operation, current, identity, token);
                var refusalAuditFlushed = staged.StatusCode < 400;
                if (staged.Changed)
                {
                    await audit.FlushAsync(fresh, token);
                    await observer.ObserveAsync(ProductCommandAttemptStage.AuditFlushed, current, token);
                }
                else if (staged.StatusCode >= 400)
                {
                    var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
                    if (writer.HasPendingDrafts) throw new InvalidOperationException("Refusal audit requires a clean owner collector.");
                    var propose = operation == GroupSharedMasterOperation.ProposePurposeProfile;
                    scope.ServiceProvider.GetRequiredService<IRefusedAttemptRecorderV1>().Record(new RefusedAttemptV1
                    {
                        CompanyId = identity.CompanyId,
                        CommandName = propose ? ProductPurposeProfileContractsV1.ProposeCommandName : ProductPurposeProfileContractsV1.DecideCommandName,
                        Operation = propose ? "ProposePurposeProfile" : "DecidePurposeProfile", TargetType = "Product.Product",
                        TargetId = productId.ToString("D"), ExpectedVersion = expectedVersion, ActorType = AuditActorTypes.User,
                        ActorId = metadata.ActorId, PermissionCode = propose ? "product.purpose-profiles.propose" : "product.purpose-profiles.decide",
                        RoleCodes = ProductMasterAssignment.AcceptedRoleCodes, HttpStatus = staged.StatusCode, ProblemCode = staged.Code!,
                        RefusalClass = RefusalClass(staged.StatusCode), CorrelationId = metadata.CorrelationId, CausationId = metadata.CausationId,
                        SourceChannel = metadata.SourceChannel, IdempotencyKey = metadata.IdempotencyKey,
                    });
                    await writer.WritePendingAsync(transaction, token); refusalAuditFlushed = true;
                    await observer.ObserveAsync(ProductCommandAttemptStage.AuditFlushed, current, token);
                }
                await terminal.FlushAsync(fresh, token);
                await observer.ObserveAsync(ProductCommandAttemptStage.TerminalFlushed, current, token);
                await observer.ObserveAsync(ProductCommandAttemptStage.BeforeCommit, current, token);
                await CurrentAuthorityAsync(operation, current, identity, token);
                if (staged.Changed && !audit.IsFlushed || !refusalAuditFlushed || !terminal.IsFlushed)
                    throw new InvalidOperationException("The purpose profile owners have not all flushed.");
                commitStarted = true; await transaction.CommitAsync(token);
                return Answer(response, false, metadata.CorrelationId);
            }
            catch (ProductPurposeProfileException exception) when (commitStarted && exception.StatusCode is 404 or 409 or 422) { throw; }
            catch (Exception exception)
            {
                var rolledBack = false;
                try { await transaction.RollbackAsync(CancellationToken.None); rolledBack = true; }
                catch (Exception cleanup) when (cleanup is SqlException or InvalidOperationException) { }
                if (exception is OperationCanceledException && token.IsCancellationRequested) throw;
                await CurrentAuthorityAsync(operation, current, identity, token);
                if (rolledBack && !commitStarted && exception is GroupSharedCommandTerminalAlreadyExistsException) continue;
                // A concurrent second proposal (one-pending unique index) or a serializable deadlock lost the race: 409, not 503.
                if (rolledBack && !commitStarted && Concurrent(exception) is { } lost)
                    throw new ProductPurposeProfileException(409, operation == GroupSharedMasterOperation.ProposePurposeProfile
                        && lost is 2601 or 2627 ? ProductPurposeProfileCodesV1.PendingExists : ProductPurposeProfileCodesV1.VersionConflict);
                throw Unavailable();
            }
        }
        throw Unavailable();
    }

    private static int? Concurrent(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is SqlException { Number: 2601 or 2627 or 1205 or 3960 } sql) return sql.Number;
        return null;
    }

    private static string RefusalClass(int status) => status == 409 ? RefusedAttemptClassesV1.Concurrency : RefusedAttemptClassesV1.BusinessRule;

    private bool ValidMetadata(ProductPurposeProfileCommandMetadataV1 metadata, Identity identity) =>
        metadata.CompanyId == identity.CompanyId && metadata.ActorId == identity.ActorId.ToString("D")
        && !string.IsNullOrEmpty(metadata.IdempotencyKey) && metadata.IdempotencyKey.Length <= 128
        && metadata.IdempotencyKey.All(c => c is >= (char)33 and <= (char)126 && c != ',')
        && Canonical(metadata.CorrelationId, 128) && (metadata.CausationId is null || Canonical(metadata.CausationId, 128))
        && metadata.SourceChannel is ("Web" or "Mobile" or "Import" or "Integration" or "AiAssisted" or "System")
        && (metadata.ClientIpAddress is null || Canonical(metadata.ClientIpAddress, 64))
        && (metadata.UserAgent is null || Canonical(metadata.UserAgent, 512))
        && correlation.IsResolved && metadata.CorrelationId == correlation.CorrelationId && metadata.CausationId == correlation.CausationId
        && metadata.SourceChannel == correlation.SourceChannel && metadata.ClientIpAddress == correlation.ClientIpAddress
        && metadata.UserAgent == correlation.UserAgent;

    private static readonly IReadOnlyDictionary<int, string[]> AllowedRefusals = new Dictionary<int, string[]>
    {
        [404] = [ProductPurposeProfileCodesV1.NotFound, ProductPurposeProfileCodesV1.ProposalNotFound],
        [409] = [ProductPurposeProfileCodesV1.VersionConflict, ProductPurposeProfileCodesV1.PendingExists, ProductPurposeProfileCodesV1.AlreadyDecided,
            ProductPurposeProfileCodesV1.SelfDecision, ProductPurposeProfileCodesV1.CardIsDraft],
        [422] = [ProductPurposeProfileCodesV1.DerivedRole, ProductPurposeProfileCodesV1.WorkCentersNotSupported],
    };

    private static TerminalResponse Decode(GroupSharedCommandTerminal terminal, Guid companyId, Guid productId)
    {
        if (terminal.SchemaVersion != 1 || terminal.StatusCode is not (200 or 201 or 404 or 409 or 422)) throw Unavailable();
        var result = JsonSerializer.Deserialize<TerminalResponse>(terminal.ResponseJson, Json) ?? throw Unavailable();
        if (result.StatusCode != terminal.StatusCode) throw Unavailable();
        if (result.StatusCode is 200 or 201)
        {
            if (result.Code is not null || result.View is not { } view || view.CompanyId != companyId || view.ProductId != productId
                || view.SourceVersion != ProductPurposeProfileContractsV1.SourceVersion) throw Unavailable();
        }
        else if (result.View is not null || result.Code is null || !AllowedRefusals[result.StatusCode].Contains(result.Code)) throw Unavailable();
        return result;
    }

    private static ProductPurposeProfileMutationV1 Answer(TerminalResponse result, bool isReplay, string originalCorrelation)
    {
        if (result.StatusCode >= 400) throw new ProductPurposeProfileException(result.StatusCode, result.Code!, isReplay, originalCorrelation);
        return new(result.View!, isReplay, originalCorrelation);
    }

    private async Task<GroupSharedMasterCommandContext> CurrentAuthorityAsync(GroupSharedMasterOperation operation,
        GroupSharedMasterCommandContext? expected, Identity identity, CancellationToken token)
    {
        RequireIdentity(identity);
        var result = GroupSharedMasterCommandContext.FromServerDecision(await authority.GetSnapshotAsync(GroupSharedMasterKind.Product,
            operation, token), operation);
        RequireIdentity(identity);
        if (result.LocalActorId != identity.ActorId || result.OriginCompanyId != identity.CompanyId) throw new UnauthorizedAccessException();
        if (expected is not null) RequireSameAuthority(expected, result);
        return result;
    }

    private async Task ReauthorizeReadAsync(GroupSharedMasterReadContext expected, Identity identity, CancellationToken token)
    {
        var current = GroupSharedMasterReadContext.FromServerDecision(await authority.GetSnapshotAsync(GroupSharedMasterKind.Product,
            GroupSharedMasterOperation.Read, token));
        RequireIdentity(identity); RequireReadIdentity(current, identity);
        if (current.AuthorityRevision != expected.AuthorityRevision) throw new UnauthorizedAccessException();
    }

    private static void RequireReadIdentity(GroupSharedMasterReadContext context, Identity identity)
    { if (context.LocalActorId != identity.ActorId || context.OriginCompanyId != identity.CompanyId) throw new UnauthorizedAccessException(); }

    private static void RequireSameAuthority(GroupSharedMasterCommandContext expected, GroupSharedMasterCommandContext current)
    {
        if (expected.LocalActorId != current.LocalActorId || expected.OriginCompanyId != current.OriginCompanyId
            || expected.Operation != current.Operation || expected.AuthorityRevision != current.AuthorityRevision) throw new UnauthorizedAccessException();
    }

    private Identity RequireIdentity(Identity? expected = null)
    {
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.IsAuthenticated
            || !Guid.TryParseExact(user.UserId, "D", out var actor) || actor == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
            throw new UnauthorizedAccessException();
        var actual = new Identity(company.CompanyId, actor);
        if (expected is not null && actual != expected) throw new UnauthorizedAccessException();
        return actual;
    }

    private void RequireEnabled() { if (!options.IsEnabled) throw Unavailable(); }
    private static bool TryVersion(string? value, long minimum, out long version) => long.TryParse(value, NumberStyles.None,
        CultureInfo.InvariantCulture, out version) && version >= minimum && version.ToString(CultureInfo.InvariantCulture) == value;
    private static bool Canonical(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum
        && value == value.Trim() && !value.Any(char.IsControl);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static ProductPurposeProfileException Unavailable() => new(503, ProductPurposeProfileCodesV1.Unavailable);
    private sealed record Identity(Guid CompanyId, Guid ActorId);
    [System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
    private sealed record TerminalResponse(int StatusCode, string? Code, ProductPurposeProfileViewV1? View);
}

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

public sealed record ProductPurposeProfileStageV1(int StatusCode, string? Code, ProductPurposeProfileViewV1? View,
    bool Changed, string? EventType, string? BeforeJson, string? AfterJson, long ProductVersionBefore = 0, long ProductVersionAfter = 0);

/// <summary>
/// Z-01: writes only Product's purpose proposal/decision rows in the host's serializable transaction. Audit, the global
/// terminal and the commit belong to the host. The proposer can never decide (checked here and by the database).
/// </summary>
public sealed class ProductPurposeProfileParticipant : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ProductDbContext db;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly GroupSharedMasterCommandContext authority;
    private readonly List<object> staged = [];
    private bool attempted, disposed;

    private ProductPurposeProfileParticipant(ProductDbContext db, DbConnection connection, DbTransaction transaction,
        GroupSharedMasterCommandContext authority)
    { this.db = db; this.connection = connection; this.transaction = transaction; this.authority = authority; }

    public static async Task<ProductPurposeProfileParticipant> EnlistAsync(DbConnection connection, DbTransaction transaction,
        GroupSharedMasterCommandContext authority, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(connection); ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(authority); token.ThrowIfCancellationRequested();
        if (authority.Operation is not (GroupSharedMasterOperation.ProposePurposeProfile or GroupSharedMasterOperation.DecidePurposeProfile))
            throw new UnauthorizedAccessException();
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || transaction.IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("Purpose profile changes require the host's serializable transaction.");
        var db = new ProductDbContext(new DbContextOptionsBuilder<ProductDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false).Options);
        try
        {
            await db.Database.UseTransactionAsync(transaction, token);
            return new(db, connection, transaction, authority);
        }
        catch { await db.DisposeAsync(); throw; }
    }

    public async Task<ProductPurposeProfileStageV1> StageProposalAsync(Guid productId, Guid proposalId, long expectedProductVersion,
        long expectedProfileVersion, ProductPurposeProfileV1 profile, string reason, string correlationId, CancellationToken token = default)
    {
        Begin(GroupSharedMasterOperation.ProposePurposeProfile, token);
        if (productId == Guid.Empty || proposalId == Guid.Empty || expectedProductVersion < 1 || expectedProfileVersion < 0
            || ProductPurposeProfileRulesV1.Validate(profile) is not null
            || !Canonical(reason, ProductPurposeProfileContractsV1.MaximumReasonLength) || !Canonical(correlationId, 128))
            throw new ArgumentException("Invalid purpose profile proposal.");
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(x => x.Id == productId, token);
        if (product is null) return Refused(404, ProductPurposeProfileCodesV1.NotFound);
        var before = await ReadViewAsync(db, authority.OriginCompanyId, productId, token)
            ?? throw new InvalidOperationException("The card disappeared inside the serializable read.");
        if (before.IsDraft) return Refused(409, ProductPurposeProfileCodesV1.CardIsDraft);
        if (before.ProductVersion != Text(expectedProductVersion) || before.ProfileVersion != Text(expectedProfileVersion))
            return Refused(409, ProductPurposeProfileCodesV1.VersionConflict);
        if (before.Pending is not null) return Refused(409, ProductPurposeProfileCodesV1.PendingExists);
        if (ChangesDerivedRole(product, profile.Roles)) return Refused(422, ProductPurposeProfileCodesV1.DerivedRole);
        if (!SameCenters(before.WorkCenters, profile.WorkCenters)) return Refused(422, ProductPurposeProfileCodesV1.WorkCentersNotSupported);
        var now = TimeProvider.System.GetUtcNow();
        Add(new ProductPurposeProposalRow
        {
            ProposalId = proposalId, ProductId = productId, ExpectedProfileVersion = expectedProfileVersion,
            RecordedProductVersion = expectedProductVersion, Purchasable = profile.Roles.Purchasable!.Value,
            Sellable = profile.Roles.Sellable!.Value, ProductionInput = profile.Roles.ProductionInput!.Value,
            ProductionOutput = profile.Roles.ProductionOutput!.Value, BoughtForResale = profile.BoughtForResale,
            CustomerGoodsProcessing = profile.CustomerGoodsProcessing,
            DefaultPurchasePurpose = (int)profile.DefaultPurchasePurpose, Status = ProductPurposeProposalStatus.Pending,
            ProposedInCompanyId = authority.OriginCompanyId, ProposedBy = authority.LocalActorId,
            ProposalAuthorityRevision = authority.AuthorityRevision, Reason = reason, ProposalCorrelationId = correlationId,
            ProposedAtUtc = now,
        });
        foreach (var center in profile.WorkCenters)
            Add(new ProductPurposeProposalWorkCenterRow { ProposalId = proposalId, CompanyId = center.CompanyId, WorkCenterId = center.WorkCenterId });
        await db.FlushPurposeEnlistedAsync(this, token);
        var after = await ReadViewAsync(db, authority.OriginCompanyId, productId, token)
            ?? throw new InvalidOperationException("The staged proposal is not readable.");
        return new(201, null, after, true, ProductPurposeProfileContractsV1.ProposedEventType,
            JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), expectedProductVersion, expectedProductVersion);
    }

    public async Task<ProductPurposeProfileStageV1> StageDecisionAsync(Guid productId, Guid proposalId, ProductPurposeDecisionKindV1 decision,
        string reason, string correlationId, CancellationToken token = default)
    {
        Begin(GroupSharedMasterOperation.DecidePurposeProfile, token);
        if (productId == Guid.Empty || proposalId == Guid.Empty || !Enum.IsDefined(decision)
            || !Canonical(reason, ProductPurposeProfileContractsV1.MaximumReasonLength) || !Canonical(correlationId, 128))
            throw new ArgumentException("Invalid purpose profile decision.");
        var before = await ReadViewAsync(db, authority.OriginCompanyId, productId, token);
        if (before is null) return Refused(404, ProductPurposeProfileCodesV1.NotFound);
        var proposal = await db.PurposeProposals.SingleOrDefaultAsync(x => x.ProposalId == proposalId && x.ProductId == productId, token);
        if (proposal is null) return Refused(404, ProductPurposeProfileCodesV1.ProposalNotFound);
        if (proposal.Status != ProductPurposeProposalStatus.Pending) return Refused(409, ProductPurposeProfileCodesV1.AlreadyDecided);
        // Preparer != approver (also a database check). 409 like the module's other two-person decisions.
        if (proposal.ProposedBy == authority.LocalActorId) return Refused(409, ProductPurposeProfileCodesV1.SelfDecision);
        // B/D (26 Dec): only an APPROVAL needs the versions the proposal was made against. A REJECTION changes nothing on the
        // card, so it passes on a stale proposal too (authority, two people and the reason still hold); otherwise a card
        // changed after a proposal could never be decided or proposed again.
        var stale = before.ProductVersion != Text(proposal.RecordedProductVersion) || before.ProfileVersion != Text(proposal.ExpectedProfileVersion);
        if (decision == ProductPurposeDecisionKindV1.Approve && stale) return Refused(409, ProductPurposeProfileCodesV1.VersionConflict);
        // The audit and the history read the card's CURRENT version (a stale rejection records it unchanged before and after).
        var currentProductVersion = long.Parse(before.ProductVersion, System.Globalization.CultureInfo.InvariantCulture);
        var productVersion = currentProductVersion;
        var now = TimeProvider.System.GetUtcNow();
        proposal.Status = decision == ProductPurposeDecisionKindV1.Approve ? ProductPurposeProposalStatus.Approved : ProductPurposeProposalStatus.Rejected;
        proposal.DecidedBy = authority.LocalActorId; proposal.DecidedInCompanyId = authority.OriginCompanyId;
        proposal.DecisionAuthorityRevision = authority.AuthorityRevision; proposal.DecisionReason = reason;
        proposal.DecisionCorrelationId = correlationId; proposal.DecidedAtUtc = now;
        staged.Add(proposal);
        if (decision == ProductPurposeDecisionKindV1.Approve)
        {
            var product = await db.Products.SingleAsync(x => x.Id == productId, token);
            if (ChangesDerivedRole(product, Roles(proposal))) { db.ChangeTracker.Clear(); return Refused(422, ProductPurposeProfileCodesV1.DerivedRole); }
            // Roles change only the card from now on: stored orders, work orders and stock keep their own copies (no rewrite here).
            if (product.ApplyPurposeRoles(proposal.Purchasable, proposal.Sellable, proposal.ProductionInput, proposal.ProductionOutput, now))
            {
                staged.Add(product);
                productVersion = product.Version;
            }
            var version = checked(proposal.ExpectedProfileVersion + 1);
            Add(new ProductPurposeProfileRow
            {
                ProductId = productId, Version = version, RecordedProductVersion = productVersion, ProposalId = proposalId,
                BoughtForResale = proposal.BoughtForResale, CustomerGoodsProcessing = proposal.CustomerGoodsProcessing,
                DefaultPurchasePurpose = proposal.DefaultPurchasePurpose,
                OriginCompanyId = authority.OriginCompanyId, ActorId = authority.LocalActorId, AuthorityRevision = authority.AuthorityRevision,
                Reason = proposal.Reason, CorrelationId = correlationId, RecordedAtUtc = now,
            });
            var centers = await db.PurposeProposalWorkCenters.AsNoTracking().Where(x => x.ProposalId == proposalId).ToListAsync(token);
            foreach (var center in centers)
                Add(new ProductPurposeWorkCenterRow { ProductId = productId, Version = version, CompanyId = center.CompanyId, WorkCenterId = center.WorkCenterId });
        }
        await db.FlushPurposeEnlistedAsync(this, token);
        var after = await ReadViewAsync(db, authority.OriginCompanyId, productId, token)
            ?? throw new InvalidOperationException("The decided profile is not readable.");
        return new(200, null, after, true, decision == ProductPurposeDecisionKindV1.Approve
                ? ProductPurposeProfileContractsV1.ApprovedEventType : ProductPurposeProfileContractsV1.RejectedEventType,
            JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), currentProductVersion, productVersion);
    }

    /// <summary>One read of the card (roles, lifecycle, version), its latest profile and its one pending proposal. Null = no such card.</summary>
    public static async Task<ProductPurposeProfileViewV1?> ReadViewAsync(ProductDbContext db, Guid companyId, Guid productId, CancellationToken token)
    {
        if (companyId == Guid.Empty || productId == Guid.Empty) throw new ArgumentException("Purpose profile read needs exact identities.");
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(x => x.Id == productId, token);
        if (product is null) return null;
        var current = await db.PurposeProfiles.AsNoTracking().Where(x => x.ProductId == productId)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        var currentCenters = current is null ? [] : await db.PurposeWorkCenters.AsNoTracking()
            .Where(x => x.ProductId == productId && x.Version == current.Version)
            .OrderBy(x => x.CompanyId).ThenBy(x => x.WorkCenterId).Select(x => new ProductPurposeWorkCenterV1(x.CompanyId, x.WorkCenterId)).ToListAsync(token);
        var pending = await db.PurposeProposals.AsNoTracking()
            .Where(x => x.ProductId == productId && x.Status == ProductPurposeProposalStatus.Pending).SingleOrDefaultAsync(token);
        var pendingCenters = pending is null ? [] : await db.PurposeProposalWorkCenters.AsNoTracking()
            .Where(x => x.ProposalId == pending.ProposalId)
            .OrderBy(x => x.CompanyId).ThenBy(x => x.WorkCenterId).Select(x => new ProductPurposeWorkCenterV1(x.CompanyId, x.WorkCenterId)).ToListAsync(token);
        return View(companyId, product, current, currentCenters, pending, pendingCenters);
    }

    /// <summary>
    /// The bulk mapping list (V6 2.3): producible cards (ProductionOutput true, draft or active) after <paramref name="after"/>
    /// in ordinal code order, each with its latest profile, that version's work centers and the one pending proposal.
    /// </summary>
    public static async Task<ProductPurposeMappingPageV1> ReadProducibleAsync(ProductDbContext db, Guid companyId, string? after,
        int limit, CancellationToken token)
    {
        if (companyId == Guid.Empty || limit is < 1 or > ProductPurposeMappingContractsV1.MaximumPageSize)
            throw new ArgumentException("Purpose mapping read needs a company and a bounded page.");
        var inactive = (int)Domain.Products.ProductLifecycle.Inactive;
        var query = db.Products.AsNoTracking().Where(x => x.ProductionOutputValue == true && x.Lifecycle != inactive);
        if (after is not null) query = query.Where(x => string.Compare(x.Code, after) > 0);
        var page = await query.OrderBy(x => x.Code).Take(limit + 1).ToListAsync(token);
        var more = page.Count > limit;
        if (more) page.RemoveAt(page.Count - 1);
        var ids = page.Select(x => x.Id).ToArray();
        var latest = ids.Length == 0 ? [] : await db.PurposeProfiles.AsNoTracking().Where(x => ids.Contains(x.ProductId))
            .GroupBy(x => x.ProductId).Select(g => g.OrderByDescending(x => x.Version).First()).ToListAsync(token);
        var centers = ids.Length == 0 ? [] : await db.PurposeWorkCenters.AsNoTracking().Where(x => ids.Contains(x.ProductId)).ToListAsync(token);
        var pending = ids.Length == 0 ? [] : await db.PurposeProposals.AsNoTracking()
            .Where(x => ids.Contains(x.ProductId) && x.Status == ProductPurposeProposalStatus.Pending).ToListAsync(token);
        var pendingIds = pending.Select(x => x.ProposalId).ToArray();
        var pendingCenters = pendingIds.Length == 0 ? [] : await db.PurposeProposalWorkCenters.AsNoTracking()
            .Where(x => pendingIds.Contains(x.ProposalId)).ToListAsync(token);
        var profileBy = latest.ToDictionary(x => x.ProductId);
        var pendingBy = pending.ToDictionary(x => x.ProductId);
        var rows = page.Select(product =>
        {
            profileBy.TryGetValue(product.Id, out var current);
            if (current is not null && current.DefaultPurchasePurpose is not (1 or 2 or 3))
                throw new InvalidOperationException("Stored purpose profile evidence is invalid.");
            var own = current is null ? [] : centers.Where(x => x.ProductId == product.Id && x.Version == current.Version)
                .OrderBy(x => x.CompanyId).ThenBy(x => x.WorkCenterId).Select(x => new ProductPurposeWorkCenterV1(x.CompanyId, x.WorkCenterId)).ToArray();
            var purpose = current is null ? (ProductDefaultPurchasePurposeV1?)null : (ProductDefaultPurchasePurposeV1)current.DefaultPurchasePurpose;
            var roles = Roles(product);
            return new ProductPurposeMappingRowV1(product.Id, product.Code, product.Name, Text(product.Version),
                product.Lifecycle == (int)Domain.Products.ProductLifecycle.Draft, roles, Text(current?.Version ?? 0),
                current?.BoughtForResale, current?.CustomerGoodsProcessing, purpose, own,
                ProductPurchaseClassesV1.Allowed(roles, current?.BoughtForResale == true),
                pendingBy.TryGetValue(product.Id, out var proposal) ? ProposalView(proposal, pendingCenters
                    .Where(x => x.ProposalId == proposal.ProposalId).OrderBy(x => x.CompanyId).ThenBy(x => x.WorkCenterId)
                    .Select(x => new ProductPurposeWorkCenterV1(x.CompanyId, x.WorkCenterId)).ToArray()) : null,
                ProductPurposeMappingRulesV1.Missing(purpose, own.Length));
        }).ToArray();
        return new(companyId, rows, more ? page[^1].Code : null, ProductPurposeMappingContractsV1.SourceVersion);
    }

    public static ProductPurposeRolesV1 Roles(ProductRow product) =>
        new(product.PurchasableValue, product.SellableValue, product.ProductionInputValue, product.ProductionOutputValue);

    public static ProductPurposeProfileViewV1 View(Guid companyId, ProductRow product, ProductPurposeProfileRow? current,
        IReadOnlyList<ProductPurposeWorkCenterV1> currentCenters, ProductPurposeProposalRow? pending, IReadOnlyList<ProductPurposeWorkCenterV1> pendingCenters)
    {
        if (current is not null && current.DefaultPurchasePurpose is not (1 or 2 or 3)
            || pending is not null && pending.DefaultPurchasePurpose is not (1 or 2 or 3))
            throw new InvalidOperationException("Stored purpose profile evidence is invalid.");
        var roles = Roles(product);
        var derived = new List<string>(4);
        if (product.PurchasableProvenance == (int)Domain.Products.ProductRoleProvenance.Derived) derived.Add("purchasable");
        if (product.SellableProvenance == (int)Domain.Products.ProductRoleProvenance.Derived) derived.Add("sellable");
        if (product.ProductionInputProvenance == (int)Domain.Products.ProductRoleProvenance.Derived) derived.Add("productionInput");
        if (product.ProductionOutputProvenance == (int)Domain.Products.ProductRoleProvenance.Derived) derived.Add("productionOutput");
        return new(companyId, product.Id, Text(product.Version), product.Lifecycle == (int)Domain.Products.ProductLifecycle.Draft,
            roles, derived, Text(current?.Version ?? 0), current?.BoughtForResale, current?.CustomerGoodsProcessing,
            current is null ? null : (ProductDefaultPurchasePurposeV1)current.DefaultPurchasePurpose, currentCenters,
            ProductPurchaseClassesV1.Allowed(roles, current?.BoughtForResale == true), current?.RecordedAtUtc,
            pending is null ? null : ProposalView(pending, pendingCenters),
            ProductPurposeProfileContractsV1.SourceVersion);
    }

    private static ProductPurposeProposalViewV1 ProposalView(ProductPurposeProposalRow pending, IReadOnlyList<ProductPurposeWorkCenterV1> centers)
    {
        if (pending.DefaultPurchasePurpose is not (1 or 2 or 3)) throw new InvalidOperationException("Stored purpose profile evidence is invalid.");
        return new(pending.ProposalId, (ProductPurposeProposalStatusV1)pending.Status, Text(pending.ExpectedProfileVersion),
            new ProductPurposeProfileV1(Roles(pending), pending.BoughtForResale, pending.CustomerGoodsProcessing,
                (ProductDefaultPurchasePurposeV1)pending.DefaultPurchasePurpose, centers),
            pending.ProposedBy, pending.ProposedInCompanyId, pending.Reason, pending.ProposedAtUtc, pending.DecidedBy,
            pending.DecisionReason, pending.DecidedAtUtc);
    }

    private static ProductPurposeRolesV1 Roles(ProductPurposeProposalRow proposal) =>
        new(proposal.Purchasable, proposal.Sellable, proposal.ProductionInput, proposal.ProductionOutput);

    private static bool ChangesDerivedRole(ProductRow product, ProductPurposeRolesV1 wanted) =>
        Changes(product.PurchasableProvenance, product.PurchasableValue, wanted.Purchasable)
        || Changes(product.SellableProvenance, product.SellableValue, wanted.Sellable)
        || Changes(product.ProductionInputProvenance, product.ProductionInputValue, wanted.ProductionInput)
        || Changes(product.ProductionOutputProvenance, product.ProductionOutputValue, wanted.ProductionOutput);

    private static bool Changes(int provenance, bool? value, bool? wanted) =>
        provenance == (int)Domain.Products.ProductRoleProvenance.Derived && value != wanted;

    private static bool SameCenters(IReadOnlyList<ProductPurposeWorkCenterV1> stored, IReadOnlyList<ProductPurposeWorkCenterV1> wanted) =>
        stored.Count == wanted.Count && stored.ToHashSet().SetEquals(wanted);

    internal void ValidateFlush(ProductDbContext candidate)
    {
        EnsureActive();
        var changes = db.ChangeTracker.Entries().Where(x => x.State is not (EntityState.Unchanged or EntityState.Detached)).ToArray();
        if (!ReferenceEquals(candidate, db) || staged.Count == 0 || changes.Length != staged.Count
            || changes.Any(x => !staged.Any(s => ReferenceEquals(s, x.Entity)))
            || changes.Any(x => x.Entity is ProductPurposeProposalRow or ProductRow ? x.State is not (EntityState.Added or EntityState.Modified) : x.State != EntityState.Added)
            || changes.Any(x => x.Entity is ProductRow && x.State != EntityState.Modified)
            || changes.Count(x => x.Entity is ProductRow) > 1
            || changes.Any(x => x.Entity is not (ProductPurposeProposalRow or ProductPurposeProposalWorkCenterRow or ProductPurposeProfileRow
                or ProductPurposeWorkCenterRow or ProductRow)))
            throw new InvalidOperationException("Only the enrolled purpose profile rows may be flushed.");
    }

    private void Begin(GroupSharedMasterOperation operation, CancellationToken token)
    {
        EnsureActive(); token.ThrowIfCancellationRequested();
        if (authority.Operation != operation) throw new UnauthorizedAccessException();
        if (attempted) throw new InvalidOperationException("One purpose profile attempt may stage only once.");
        attempted = true;
    }

    private void Add<T>(T row) where T : class { db.Add(row); staged.Add(row); }
    private static ProductPurposeProfileStageV1 Refused(int status, string code) => new(status, code, null, false, null, null, null);
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static bool Canonical(string? text, int maximum) => !string.IsNullOrWhiteSpace(text)
        && text.Length <= maximum && text == text.Trim() && !text.Any(char.IsControl);

    private void EnsureActive()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || db.Database.CurrentTransaction is not { } current || !ReferenceEquals(current.GetDbTransaction(), transaction))
            throw new InvalidOperationException("Purpose profile transaction is no longer active.");
    }

    public async ValueTask DisposeAsync() { if (disposed) return; disposed = true; await db.DisposeAsync(); }
}

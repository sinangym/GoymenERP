using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;

/// <summary>
/// The Manufacturing store of the server-resolved company (MFG-5). Every write is one save: the
/// plan or order change, the facts it adds, the new version and its audit event commit together or
/// not at all.
/// <list type="bullet">
/// <item><b>Company:</b> a record of any other company than the resolved context is refused before
/// anything is read (<see cref="ManufacturingStoreCodes.CompanyContextMismatch"/>); every read runs
/// under the tenant filter.</item>
/// <item><b>Rules:</b> the domain decides. A plan or order is rebuilt from its stored facts through
/// the same methods that recorded them, then the requested change is applied to it: the version
/// fence, fact identity, roll binding, return bound, latest WIP reading and the MFG-4 close rule
/// all hold against stored data exactly as in memory.</item>
/// <item><b>Replay (R3):</b> a plan, order or fact id is its idempotency identity. The same id with
/// the same canonical content (masses normalised, times in UTC) is a replay with no second effect
/// and no version change; with another content it is refused.</item>
/// <item><b>Race:</b> every change bumps the plan's or order's version (a concurrency token), so two
/// writers that read the same order cannot both commit; the loser gets
/// <see cref="ManufacturingStoreCodes.ConcurrentChange"/>, nothing of it is stored, and it may retry.</item>
/// <item><b>Audit:</b> ADR-009 envelope from <see cref="ManufacturingCommandMetadata"/>, in the same save.</item>
/// </list>
/// </summary>
public sealed partial class ManufacturingStore(
    ManufacturingDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider,
    IAuditTransactionWriterV1? decisionAuditWriter = null,
    IManufacturingShiftSourceV1? shiftSource = null,
    ISalesOrderLineSerializationLockBinderV1? salesLineLocks = null)
    : IManufacturingPlanStore, IManufacturingPlanListStore, IManufacturingPlanRevisionStore, IManufacturingOrderStore,
        IManufacturingCommandLog, IManufacturingPlanLifecycleStore, IManufacturingPlanSalesOrderLinkStore, IManufacturingPlanDueDateStore,
        IManufacturingClosedOrderListStore, IManufacturingOrderDueDateStore
{
    private const string PlanEntityType = "Manufacturing.ProductionPlan";
    private const string OrderEntityType = "Manufacturing.ProductionOrder";
    private const int ActorMaximumLength = 128;
    // The list page bound, as Sales' draft list (#257): a default the caller may keep and a maximum it cannot pass.
    private const int DefaultPageSize = 50;
    private const int MaximumPageSize = 100;
    // The exclusive bound of a decimal(18,3) column (15 integer digits): every such column — the masses and the
    // plan's band widths alike — refuses a value at or above it before the save (FİNANS #342 INFO-3: a neutral name).
    private const decimal Decimal18Scale3Limit = 1_000_000_000_000_000m;

    // The exclusive bound of a decimal(18,6) column (12 integer digits): a captured parameter value beyond it is refused.
    private const decimal Decimal18Scale6Limit = 1_000_000_000_000m;

    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    /// <summary>Üretim U2-d: the preparer is the server actor id; one longer than its column is refused, never cut.</summary>
    private static void RequirePreparerFits(string preparedBy)
    {
        if (preparedBy.Length > ProductionPlan.PreparedByMaximumLength)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Planı hazırlayan kimliği kayıt alanına sığmıyor.");
        }
    }

    public async Task<ManufacturingWriteOutcome> SavePlanAsync(ProductionPlan plan, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        RequireMetadata(metadata);
        RequireCompany(plan.CompanyId);
        if (plan.Status != PlanStatus.Draft)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanNotDraft,
                "Yalnız taslak plan kaydedilir; onay ayrı bir yazmadır.");
        }

        RequireFits(plan.Inputs.Select(input => input.PlannedMass).Concat(plan.Target is { } t ? [t.Mass] : [])
            .Concat(plan.Spec?.WindingTargetKg is { } winding ? [winding] : []));
        RequireTechnicalSnapshotFits(plan.Inputs);
        // A band width is a decimal(18,3) millimetre: beyond the column it is refused, never cut.
        if (plan.Spec is { } widths && widths.Lines.Any(line => line.BandWidthMm >= Decimal18Scale3Limit))
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Bant eni kayıt sütununa sığmıyor.");
        }
        if (plan.CutToLengthSpec is { } cutSpec
            && cutSpec.Lines.Any(line => line.LengthMm >= Decimal18Scale3Limit))
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Kesim boyu kayıt sütununa sığmıyor.");
        }

        // U2-a: the net usable width is a decimal(18,3) millimetre, the plan-entered line speed a decimal(18,6) value.
        if (plan.Spec?.NetUsableWidthMm >= Decimal18Scale3Limit)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Net kullanılabilir en kayıt sütununa sığmıyor.");
        }

        RequireLineSpeedFits(plan.LineSpeedMetresPerMinute);
        RequireProcessSpecFits(plan.ProcessSpec);
        var payloadHash = PlanHash(plan);
        var existing = await dbContext.Plans.AsNoTracking().SingleOrDefaultAsync(row => row.Id == plan.Id, cancellationToken);
        if (existing is not null)
        {
            if (!string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw Refused(ManufacturingStoreCodes.PlanIdConflict, "Aynı plan kimliği farklı içerikle verildi.");
            }

            // U2-d: a replay keeps the first save's preparer (a plan stored before U2-d has none).
            if (existing.CreatedBy is { } storedPreparer)
            {
                plan.RecordPreparer(storedPreparer);
            }

            return ManufacturingWriteOutcome.Replayed;
        }

        // U2-d (URT-D2): the actor who saves the plan prepared its first version.
        var preparedBy = metadata.ActorId.Trim();
        RequirePreparerFits(preparedBy);
        plan.RecordPreparer(preparedBy);
        var now = timeProvider.GetUtcNow();
        dbContext.Plans.Add(WithProcessSpec(new PlanRow
        {
            Id = plan.Id,
            CompanyId = plan.CompanyId,
            WorkCenterId = plan.WorkCenterId,
            Process = (int)plan.Process,
            Status = (int)plan.Status,
            TargetBasis = plan.Target is null ? null : (int)plan.Target.Basis,
            TargetKg = plan.Target?.Mass.Value,
            WindingTargetKg = plan.Spec?.WindingTargetKg?.Value,
            NetUsableWidthMm = plan.Spec?.NetUsableWidthMm,
            LineSpeedMetresPerMinute = plan.LineSpeedMetresPerMinute,
            Version = plan.Version,
            PayloadHash = payloadHash,
            CreatedBy = preparedBy,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        }, plan.ProcessSpec));
        var sequence = 0;
        foreach (var input in plan.Inputs)
        {
            var row = new PlanInputRow
            {
                CompanyId = plan.CompanyId,
                PlanId = plan.Id,
                ParentRollId = input.ParentRollId,
                Sequence = ++sequence,
                PlannedKg = input.PlannedMass.Value,
                ExpectedLabelVersion = input.ExpectedLabelVersion,
            };
            CaptureTechnicalSnapshot(row, input.TechnicalSnapshot);
            CaptureCommercialContext(row, input.CommercialContext);
            dbContext.PlanInputs.Add(row);
        }

        // MFG-6: the slitting spec is plan content, stored in the same save.
        var lineSequence = 0;
        foreach (var line in plan.Spec?.Lines ?? Array.Empty<SlitLine>())
        {
            dbContext.PlanSlitLines.Add(new PlanSlitLineRow
            {
                CompanyId = plan.CompanyId,
                PlanId = plan.Id,
                Sequence = ++lineSequence,
                BandWidthMm = line.BandWidthMm,
                BandCount = line.Count,
            });
        }

        var cutOrdinal = 0;
        foreach (var line in plan.CutToLengthSpec?.Lines ?? Array.Empty<CutToLengthLine>())
        {
            dbContext.PlanCutLines.Add(new PlanCutLineRow
            {
                CompanyId = plan.CompanyId,
                PlanId = plan.Id,
                LineId = line.LineId,
                Ordinal = ++cutOrdinal,
                Sequence = line.Sequence,
                LengthMm = line.LengthMm,
                Count = line.Count,
            });
        }

        Audit(metadata, plan.CompanyId, PlanEntityType, plan.Id, "manufacturing.plan.created.v1", "Create",
            versionBefore: null, versionAfter: plan.Version, before: "{}", after: PlanAudit(plan), "Üretim planı kaydı");
        Complete(metadata, companyId: plan.CompanyId, plan);
        await SaveAsync(cancellationToken);
        return ManufacturingWriteOutcome.Recorded;
    }

    public Task<ProductionPlan> ApprovePlanAsync(Guid planId, long expectedVersion, Guid approvedByUserId,
        DateTimeOffset approvedAt, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        ApprovePlanAsync(planId, expectedVersion, approvedByUserId, approvedAt, parameterSnapshot: null, metadata,
            cancellationToken);

    /// <summary>
    /// Üretim U1-b: the approval with its captured Settings parameter profile, in ONE save: the plan's status and
    /// version, the snapshot header and values, the audit event and the command answer. The slitting gate runs on the
    /// Product dimensions the plan captured and the profile (<see cref="SlittingPlanParameters.FromCaptured"/>).
    /// </summary>
    public Task<ProductionPlan> ApprovePlanAsync(Guid planId, long expectedVersion, Guid approvedByUserId,
        DateTimeOffset approvedAt, PlanParameterSnapshotV1? parameterSnapshot, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        ApprovePlanAsync(planId, expectedVersion, approvedByUserId, approvedAt, parameterSnapshot, labelUsable: null,
            metadata, cancellationToken);

    /// <summary>
    /// Üretim U2-a: the approval with Inventory's current label answer per parent roll (the slitting gate's
    /// <c>labelState</c>) beside the captured profile. The plan-entered line speed replaces the profile's value in the
    /// stored snapshot (source <c>Plan</c>, URT-D9).
    /// </summary>
    public async Task<ProductionPlan> ApprovePlanAsync(Guid planId, long expectedVersion, Guid approvedByUserId,
        DateTimeOffset approvedAt, PlanParameterSnapshotV1? parameterSnapshot, IReadOnlyDictionary<Guid, bool>? labelUsable,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Plans.SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(row, cancellationToken);
        var before = PlanAudit(plan);
        var versionBefore = plan.Version;
        RequireSnapshotFits(parameterSnapshot);

        // The domain decides: the version fence first, then "only a draft is approved", then the slitting gate.
        plan.Approve(expectedVersion, approvedByUserId, approvedAt,
            SlittingPlanParameters.FromCaptured(plan.Inputs, parameterSnapshot, labelUsable), parameterSnapshot);
        await RequireSalesCancellationDecidedAsync(planId, cancellationToken);

        row.Status = (int)plan.Status;
        row.ApprovedByUserId = plan.ApprovedByUserId;
        row.ApprovedAtUtc = plan.ApprovedAtUtc;
        row.Version = plan.Version;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        // U2-a: the plan's own capture (with a plan-entered value replacing the profile's) is what is stored.
        parameterSnapshot = plan.ParameterSnapshot;
        // U2-b1: the plan's own values join the capture after the domain's approval; they must fit decimal(18,6) too.
        RequireSnapshotFits(parameterSnapshot);
        if (parameterSnapshot is not null)
        {
            dbContext.PlanParameterSnapshots.Add(new PlanParameterSnapshotRow
            {
                CompanyId = companyId,
                PlanId = plan.Id,
                ProfileId = parameterSnapshot.ProfileId,
                ProfileVersion = parameterSnapshot.ProfileVersion,
                Source = parameterSnapshot.Source,
                Process = (int)parameterSnapshot.Process,
                ProfileWorkCenterId = parameterSnapshot.WorkCenterId,
                EffectiveFrom = parameterSnapshot.EffectiveFrom,
                EffectiveThrough = parameterSnapshot.EffectiveThrough,
                SelectedForDate = parameterSnapshot.SelectedForDate,
                CapturedAtUtc = plan.ApprovedAtUtc!.Value,
            });
            foreach (var value in parameterSnapshot.Values)
            {
                dbContext.PlanParameterSnapshotValues.Add(new PlanParameterSnapshotValueRow
                {
                    CompanyId = companyId,
                    PlanId = plan.Id,
                    ParameterKey = value.Key,
                    Unit = value.Unit,
                    NumericValue = value.Number,
                    ChoiceValue = value.Choice,
                    ValueSource = value.Source,
                });
            }
        }

        Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.approved.v1", "Approve",
            versionBefore, plan.Version, before, ApprovalAudit(plan, parameterSnapshot), "Üretim planı onayı");
        Complete(metadata, companyId, plan);
        await SaveAsync(cancellationToken);
        return plan;
    }

    public async Task<ProductionPlan?> FindPlanAsync(Guid planId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.Plans.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken);
        return row is null ? null : await RestorePlanAsync(row, cancellationToken);
    }

    /// <summary>
    /// One page of this company's plans from the plan rows and their planned inputs (MFG-PLAN-LIST), the order
    /// list's pattern: no plan is rebuilt and nothing is computed. The ordering is the stored createdAtUtc and
    /// id, so a page is stable while plans are added; an approval changes neither, so a plan never moves pages.
    /// </summary>
    public async Task<ManufacturingPlanPage> ListPlansAsync(int pageSize, string? cursor, PlanStatus? status,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (pageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize,
                $"Sayfa boyutu 1–{MaximumPageSize} olmalıdır (varsayılan {DefaultPageSize}).");
        }

        var query = dbContext.Plans.AsNoTracking();
        if (status is { } requested)
        {
            if (!Enum.IsDefined(requested))
            {
                throw new ArgumentOutOfRangeException(nameof(status), requested, "Tanımsız plan durumu.");
            }

            var statusValue = (int)requested;
            query = query.Where(row => row.Status == statusValue);
        }
        else
        {
            // U2-a: without a status the list is the active plans; a Cancelled plan is listed only when asked for.
            const int cancelled = (int)PlanStatus.Cancelled;
            query = query.Where(row => row.Status != cancelled);
        }

        if (cursor is not null)
        {
            var (createdAtUtc, id) = ListCursor.Decode(cursor, companyId, ListCursor.PlanOrdering);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc
                || (row.CreatedAtUtc == createdAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        if (page.Count == 0)
        {
            return new ManufacturingPlanPage([], null);
        }

        var ids = page.Select(row => row.Id).ToArray();
        var inputs = await dbContext.PlanInputs.AsNoTracking()
            .Where(input => ids.Contains(input.PlanId))
            .GroupBy(input => input.PlanId)
            .Select(group => new { PlanId = group.Key, Count = group.Count(), PlannedKg = group.Sum(input => input.PlannedKg) })
            .ToListAsync(cancellationToken);

        // MFG-PLAN-EDIT: a revised plan lists its CURRENT content — the newest revision its row's version covers — not
        // the content it was created with. A revision committed after the row was read is not this page's (its produced
        // version is above the row's); the next read shows it with its own version.
        var allRevisionHeaders = await dbContext.PlanRevisions.AsNoTracking()
            .Where(revision => ids.Contains(revision.PlanId))
            .ToListAsync(cancellationToken);
        var revisionHeaders = allRevisionHeaders
            .Where(revision => page.Any(row => row.Id == revision.PlanId && revision.PlanVersion <= row.Version))
            .ToList();
        var revised = revisionHeaders.Select(revision => revision.PlanId).Distinct().ToArray();
        // The same grouped sum as the creation inputs above (an empty id set reads nothing).
        var revisionInputs = await dbContext.PlanRevisionInputs.AsNoTracking()
            .Where(input => revised.Contains(input.PlanId))
            .GroupBy(input => new { input.PlanId, input.RevisionNo })
            .Select(group => new
            {
                group.Key.PlanId,
                group.Key.RevisionNo,
                Count = group.Count(),
                PlannedKg = group.Sum(input => input.PlannedKg),
            })
            .ToListAsync(cancellationToken);

        var edgeTrims = await ReadEdgeTrimPlansAsync(ids, cancellationToken);
        var summaries = new List<ManufacturingPlanSummary>(page.Count);
        foreach (var row in page)
        {
            var revisionNo = revisionHeaders.Where(revision => revision.PlanId == row.Id)
                .Select(revision => revision.RevisionNo).DefaultIfEmpty(0).Max();
            var (workCenterId, targetBasis, targetKg) = (row.WorkCenterId, row.TargetBasis, row.TargetKg);
            int count;
            decimal plannedKg;
            if (revisionNo == 0)
            {
                // A plan always has at least one planned input; without one the row is not summarised.
                var planned = inputs.SingleOrDefault(input => input.PlanId == row.Id)
                    ?? throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                        "Kayıtlı planın planlanan girdisi yok.");
                (count, plannedKg) = (planned.Count, planned.PlannedKg);
            }
            else
            {
                var header = revisionHeaders.SingleOrDefault(revision =>
                        revision.PlanId == row.Id && revision.RevisionNo == revisionNo)
                    ?? throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                        "Kayıtlı planın sürümünün saydığı revizyon yok.");
                var planned = revisionInputs.SingleOrDefault(input =>
                        input.PlanId == row.Id && input.RevisionNo == revisionNo)
                    ?? throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                        "Kayıtlı plan revizyonunun planlanan girdisi yok.");
                (workCenterId, targetBasis, targetKg) = (header.WorkCenterId, header.TargetBasis, header.TargetKg);
                (count, plannedKg) = (planned.Count, planned.PlannedKg);
            }

            summaries.Add(new ManufacturingPlanSummary(row.Id, row.CompanyId, workCenterId,
                (ManufacturingProcess)row.Process, (PlanStatus)row.Status, row.Version, count,
                new Kilograms(plannedKg), (TargetBasis?)targetBasis,
                targetKg is { } target ? new Kilograms(target) : null, row.CreatedAtUtc, row.ApprovedByUserId,
                row.ApprovedAtUtc, row.CancelledAtUtc, edgeTrims.Contains(row.Id)));
        }

        var last = page.LastOrDefault();
        return new ManufacturingPlanPage(summaries,
            hasMore && last is not null
                ? ListCursor.Encode(companyId, last.CreatedAtUtc, last.Id, ListCursor.PlanOrdering)
                : null);
    }

    /// <summary>
    /// MFG-PLAN-EDIT: one Draft revision in one save — the revision and its complete inputs (append-only), the plan
    /// row's new version and update time, the audit event (<c>manufacturing.plan.revised.v1</c>, before and after, the
    /// user's reason) and the command record — or nothing. The domain decides on the plan rebuilt from storage (the
    /// version fence, only a Draft, no slitting spec, the process fixed, the input rules, a real change). Fail-closed
    /// beyond the domain: a plan that has opened an order has a downstream effect and is refused as not a draft, even
    /// against a stored record that says Draft. Two writers that read the same version cannot both commit: the plan
    /// row's concurrency token and the revision key refuse the loser (<see cref="ManufacturingStoreCodes.ConcurrentChange"/>).
    /// </summary>
    public async Task<ProductionPlan> RevisePlanAsync(Guid planId, long expectedVersion, Guid workCenterId,
        ManufacturingProcess workCenterProcess, IReadOnlyList<PlannedInput> inputs, ProductionTarget? target,
        string reason, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        await RevisePlanWithCutLinesAsync(planId, expectedVersion, workCenterId, workCenterProcess, inputs, target,
            cutToLengthSpec: null, reason, metadata, cancellationToken);

    public Task<ProductionPlan> RevisePlanWithCutLinesAsync(Guid planId, long expectedVersion, Guid workCenterId,
        ManufacturingProcess workCenterProcess, IReadOnlyList<PlannedInput> inputs, ProductionTarget? target,
        CutToLengthSpec? cutToLengthSpec, string reason, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        RevisePlanContentAsync(planId, expectedVersion, workCenterId, workCenterProcess, inputs, target, cutToLengthSpec,
            lineSpeedMetresPerMinute: null, reason, metadata, cancellationToken);

    /// <summary>
    /// Üretim U2-a: the revision with the plan-entered line speed (URT-D9), stored on the revision row. U2-b1: the same
    /// for the plan-entered process spec.
    /// </summary>
    public async Task<ProductionPlan> RevisePlanContentAsync(Guid planId, long expectedVersion, Guid workCenterId,
        ManufacturingProcess workCenterProcess, IReadOnlyList<PlannedInput> inputs, ProductionTarget? target,
        CutToLengthSpec? cutToLengthSpec, decimal? lineSpeedMetresPerMinute, string reason,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default,
        PlanProcessSpec? processSpec = null)
    {
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(inputs);
        var companyId = RequireResolvedCompany();
        var trimmedReason = reason?.Trim();
        if (string.IsNullOrEmpty(trimmedReason))
        {
            throw new ArgumentException("Plan düzenlemesi bir gerekçe ister.", nameof(reason));
        }

        if (trimmedReason.Length > ManufacturingStoreCodes.PlanRevisionReasonMaximumLength)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Düzenleme gerekçesi kayıt alanına sığmıyor.");
        }

        if (inputs.Any(input => input?.ExpectedLabelVersion is null))
        {
            throw new ArgumentException("Düzenlenen planın her ana rulosu doğrulanmış etiket sürümünü taşır.", nameof(inputs));
        }

        RequireFits(inputs.Select(input => input.PlannedMass).Concat(target is { } declared ? [declared.Mass] : []));
        RequireTechnicalSnapshotFits(inputs);
        if (cutToLengthSpec is { } cutSpec && cutSpec.Lines.Any(line => line.LengthMm >= Decimal18Scale3Limit))
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Kesim boyu kayıt sütununa sığmıyor.");
        }

        RequireLineSpeedFits(lineSpeedMetresPerMinute);
        RequireProcessSpecFits(processSpec);
        var revisedBy = metadata.ActorId.Trim();
        RequirePreparerFits(revisedBy);
        var row = await dbContext.Plans.SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(row, cancellationToken);
        var before = PlanAudit(plan);
        var versionBefore = plan.Version;

        // The domain decides: the version fence first, then "only a draft", the spec, the process, the inputs.
        plan.Revise(expectedVersion, workCenterId, workCenterProcess, inputs, target, cutToLengthSpec,
            lineSpeedMetresPerMinute, processSpec);
        // U2-d (URT-D2): the reviser prepared the plan's new version; the approval and the rejection refuse that user.
        plan.RecordPreparer(revisedBy);

        if (await dbContext.Orders.AsNoTracking().AnyAsync(order => order.PlanId == planId
                && order.Status != (int)OrderStatus.Cancelled, cancellationToken))
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanNotDraft,
                "Emir açmış plan düzenlenmez; aşağı akış etkisi vardır.");
        }

        var now = timeProvider.GetUtcNow();
        var revisionNo = plan.RevisionCount;
        dbContext.PlanRevisions.Add(WithProcessSpec(new PlanRevisionRow
        {
            CompanyId = companyId,
            PlanId = plan.Id,
            RevisionNo = revisionNo,
            WorkCenterId = plan.WorkCenterId,
            TargetBasis = plan.Target is null ? null : (int)plan.Target.Basis,
            TargetKg = plan.Target?.Mass.Value,
            LineSpeedMetresPerMinute = plan.LineSpeedMetresPerMinute,
            Reason = trimmedReason,
            PlanVersion = plan.Version,
            RevisedBy = revisedBy,
            RevisedAtUtc = now,
            CorrelationId = metadata.CorrelationId.Trim(),
        }, plan.ProcessSpec));
        var sequence = 0;
        foreach (var input in plan.Inputs)
        {
            var inputRow = new PlanRevisionInputRow
            {
                CompanyId = companyId,
                PlanId = plan.Id,
                RevisionNo = revisionNo,
                ParentRollId = input.ParentRollId,
                Sequence = ++sequence,
                PlannedKg = input.PlannedMass.Value,
                ExpectedLabelVersion = input.ExpectedLabelVersion!.Value,
            };
            CaptureTechnicalSnapshot(inputRow, input.TechnicalSnapshot);
            CaptureCommercialContext(inputRow, input.CommercialContext);
            dbContext.PlanRevisionInputs.Add(inputRow);
        }

        var cutOrdinal = 0;
        foreach (var line in plan.CutToLengthSpec?.Lines ?? Array.Empty<CutToLengthLine>())
        {
            dbContext.PlanRevisionCutLines.Add(new PlanRevisionCutLineRow
            {
                CompanyId = companyId,
                PlanId = plan.Id,
                RevisionNo = revisionNo,
                LineId = line.LineId,
                Ordinal = ++cutOrdinal,
                Sequence = line.Sequence,
                LengthMm = line.LengthMm,
                Count = line.Count,
            });
        }

        row.Version = plan.Version;
        row.UpdatedAtUtc = now;
        Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.revised.v1", "Update",
            versionBefore, plan.Version, before, PlanAudit(plan), trimmedReason);
        Complete(metadata, companyId, plan);
        await SaveAsync(cancellationToken);
        return plan;
    }

    /// <summary>
    /// Üretim U2-a (URT-D2, API-10): the rejection of a Draft in one save — the rejection row (append-only), the plan
    /// row's new version and update time, the audit event (<c>manufacturing.plan.rejected.v1</c>, before and after, the
    /// reason) and the command record — or nothing. The domain decides on the plan rebuilt from storage.
    /// </summary>
    public async Task<ProductionPlan> RejectPlanAsync(Guid planId, long expectedVersion, Guid rejectedByUserId,
        DateTimeOffset rejectedAt, string reason, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Plans.SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(row, cancellationToken);
        await FencePlanRejectionAsync(cancellationToken);
        var before = PlanAudit(plan);
        var versionBefore = plan.Version;

        // The domain decides: the version fence, not cancelled, only a Draft, a reason.
        plan.Reject(expectedVersion, rejectedByUserId, rejectedAt, reason);
        var rejection = plan.Rejections[^1];

        dbContext.PlanRejections.Add(new PlanRejectionRow
        {
            CompanyId = companyId,
            PlanId = plan.Id,
            RejectionNo = rejection.Number,
            Reason = rejection.Reason,
            PlanVersion = rejection.PlanVersion,
            RejectedByUserId = rejection.RejectedByUserId,
            RejectedAtUtc = rejection.RejectedAtUtc,
            CorrelationId = metadata.CorrelationId.Trim(),
        });
        row.Version = plan.Version;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.rejected.v1", "Reject",
            versionBefore, plan.Version, before, PlanAudit(plan), rejection.Reason);
        Complete(metadata, companyId, plan);
        await FencePlanRejectionAsync(cancellationToken);
        await SaveAsync(cancellationToken);
        if (planRejectionFence is not null && metadata.Completion is not null) planRejectionReceiptSaved = true;
        await FencePlanRejectionAsync(cancellationToken);
        return plan;
    }

    /// <summary>
    /// Üretim U2-a (API-11): the cancellation of a Draft, or of an approved plan with no order, in one save — the plan
    /// row's status, cancellation columns, version and update time, the audit event (<c>manufacturing.plan.cancelled.v1</c>)
    /// and the command record — or nothing. The plan is kept; nothing is deleted. An order created concurrently moves no
    /// plan column, so the domain's check reads the order the rebuilt plan carries.
    /// </summary>
    public async Task<ProductionPlan> CancelPlanAsync(Guid planId, long expectedVersion, Guid cancelledByUserId,
        DateTimeOffset cancelledAt, string reason, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Plans.SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(row, cancellationToken);
        var before = PlanAudit(plan);
        var versionBefore = plan.Version;

        // The domain decides: the version fence, not already cancelled, no order, a reason.
        plan.Cancel(expectedVersion, cancelledByUserId, cancelledAt, reason);
        var cancellation = plan.Cancellation!;
        await SettleSalesCancellationAsync(planId, ManufacturingSalesCancellationDecisionV1.Released, metadata, cancellationToken);

        row.Status = (int)plan.Status;
        row.CancelledByUserId = cancellation.CancelledByUserId;
        row.CancelledAtUtc = cancellation.CancelledAtUtc;
        row.CancellationReason = cancellation.Reason;
        row.Version = plan.Version;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.cancelled.v1", "Cancel",
            versionBefore, plan.Version, before, PlanAudit(plan), cancellation.Reason);
        Complete(metadata, companyId, plan);
        await SaveAsync(cancellationToken);
        return plan;
    }

    /// <summary>
    /// Üretim U2-b / API-16 (SAT-D219): links the plan to an approved sales order line, moves or removes the link, in one
    /// save — the plan row's link columns, link revision and update time, the audit event
    /// (<c>manufacturing.plan.sales-order-linked.v1</c>) and the command record — or nothing. The plan's version does not
    /// move; a concurrent write to the row is refused by its row version. The plan's order status is read here so the
    /// domain refuses a change under a closed order.
    /// </summary>
    public async Task<ProductionPlan> ChangeSalesOrderLinkAsync(Guid planId, long expectedVersion,
        long expectedLinkRevision, PlanSalesOrderLink? link, ManufacturingCommandMetadata metadata,
        Func<CancellationToken, Task>? requireLineStillApproved = null, CancellationToken cancellationToken = default)
    {
        if (link is null || requireLineStillApproved is null)
            return await SaveSalesOrderLinkAsync(planId, expectedVersion, expectedLinkRevision, link, metadata, cancellationToken);
        // URT-D113: cancelling the order takes the same lock before it looks for linked plans. Whoever is second sees what the first one did.
        var locks = salesLineLocks ?? throw new InvalidOperationException("Satış satırı kilidi olmadan plan bağlanmaz.");
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await locks.Bind(dbContext.Database.GetDbConnection(), transaction.GetDbTransaction()).AcquireAsync(link.SalesOrderLineId, cancellationToken);
        }
        catch (SalesOrderLineBusyException exception)
        {
            throw Refused(ManufacturingStoreCodes.ConcurrentChange, "Satış sipariş satırı başka bir işlemde; plan bağlanmadı.", exception);
        }

        await requireLineStillApproved(cancellationToken);
        var changed = await SaveSalesOrderLinkAsync(planId, expectedVersion, expectedLinkRevision, link, metadata, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }

    private async Task<ProductionPlan> SaveSalesOrderLinkAsync(Guid planId, long expectedVersion,
        long expectedLinkRevision, PlanSalesOrderLink? link, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Plans.SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(row, cancellationToken);
        var orderClosed = plan.OrderId is { } orderId
            && await dbContext.Orders.AsNoTracking()
                .AnyAsync(order => order.Id == orderId && order.Status == (int)OrderStatus.Closed, cancellationToken);
        var before = SalesOrderLinkAudit(plan);
        var revisionBefore = plan.SalesOrderLinkRevision;

        // The domain decides: the version fence, not cancelled, the link revision, the order, a change, the party.
        plan.ChangeSalesOrderLink(expectedVersion, expectedLinkRevision, link, orderClosed);
        await SettleSalesCancellationAsync(planId, link is null ? ManufacturingSalesCancellationDecisionV1.KeptForStock
            : ManufacturingSalesCancellationDecisionV1.Transferred, metadata, cancellationToken);

        var current = plan.SalesOrderLink;
        row.SalesOrderId = current?.SalesOrderId;
        row.SalesOrderLineId = current?.SalesOrderLineId;
        row.SalesCustomerPartyId = current?.CustomerPartyId;
        row.SalesCustomerAccountId = current?.CustomerAccountId;
        row.SalesProductId = current?.ProductId;
        row.SalesOrderLineRevision = current?.LineRevision;
        row.SalesOrderLinkedBy = current?.LinkedBy;
        row.SalesOrderLinkedAtUtc = current?.LinkedAtUtc;
        row.SalesOrderLinkRevision = plan.SalesOrderLinkRevision;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.sales-order-linked.v1",
            current is null ? "Unlink" : "Link", revisionBefore, plan.SalesOrderLinkRevision, before,
            SalesOrderLinkAudit(plan), current is null ? "Satış siparişi bağı kaldırıldı" : "Satış siparişi satırına bağlandı");
        Complete(metadata, companyId, plan);
        await SaveAsync(cancellationToken);
        return plan;
    }

    /// <summary>
    /// Üretim F-010a (URT-D29): enters, changes or removes the plan's hand-entered termin in one save — the plan row's termin
    /// column, termin revision and update time, the audit event (<c>manufacturing.plan.due-date-changed.v1</c>) and the
    /// command record — or nothing. The plan's version does not move; a concurrent write to the row is refused by its row
    /// version. The plan's order status is read here so the domain refuses a change under a closed order. URT-D66: the
    /// caller's <paramref name="businessToday"/> (the Istanbul business day of the server's clock) refuses a past day.
    /// </summary>
    public async Task<ProductionPlan> ChangeDueDateAsync(Guid planId, long expectedVersion, long expectedDueDateRevision,
        DateOnly? dueDate, DateOnly businessToday, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Plans.SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(row, cancellationToken);
        var orderClosed = plan.OrderId is { } orderId
            && await dbContext.Orders.AsNoTracking()
                .AnyAsync(order => order.Id == orderId && order.Status == (int)OrderStatus.Closed, cancellationToken);
        var before = DueDateAudit(plan);
        var revisionBefore = plan.DueDateRevision;

        // The domain decides: the version fence, not cancelled, the termin revision, the order, a change, not removed from
        // an approved plan, not before the business day.
        plan.ChangeDueDate(expectedVersion, expectedDueDateRevision, dueDate, orderClosed, businessToday);

        row.RequestedDueDate = plan.RequestedDueDate;
        row.DueDateRevision = plan.DueDateRevision;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, PlanEntityType, plan.Id, "manufacturing.plan.due-date-changed.v1",
            plan.RequestedDueDate is null ? "ClearDueDate" : "SetDueDate", revisionBefore, plan.DueDateRevision, before,
            DueDateAudit(plan), plan.RequestedDueDate is null ? "Termin kaldırıldı" : "Termin elle girildi");
        Complete(metadata, companyId, plan);
        await SaveAsync(cancellationToken);
        return plan;
    }

    /// <summary>
    /// URT-D66 (3): changes the order's termin on the order alone in one save — the order row's termin column, termin
    /// revision and update time, the audit event (<c>manufacturing.order.due-date-changed.v1</c>) and the command record —
    /// or nothing. The plan's termin never moves with it (URT-D66 (4)); the plan's termin is read only for the answer's
    /// "differs from the plan" flag. The order's version does not move; a concurrent write to the row (a fact, a close or
    /// another termin change) is refused by its row version.
    /// </summary>
    public async Task<ProductionOrder> ChangeOrderDueDateAsync(Guid orderId, long expectedDueDateRevision, DateOnly dueDate,
        DateOnly businessToday, ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Orders.SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.OrderNotFound, "Bu şirketin böyle bir emri yok.");
        var order = await RestoreOrderAsync(row, cancellationToken);
        var before = OrderDueDateAudit(order);
        var revisionBefore = order.DueDateRevision;

        // The domain decides: the termin revision, an open order, a change, not before the business day.
        order.ChangeDueDate(expectedDueDateRevision, dueDate, businessToday);

        row.DueDate = order.DueDate;
        row.DueDateRevision = order.DueDateRevision;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, OrderEntityType, order.Id, "manufacturing.order.due-date-changed.v1", "SetDueDate",
            revisionBefore, order.DueDateRevision, before, OrderDueDateAudit(order), "Emir termini değiştirildi");
        Complete(metadata, companyId, order);
        await SaveAsync(cancellationToken);
        return order;
    }

    private static string OrderDueDateAudit(ProductionOrder order) => JsonSerializer.Serialize(new
    {
        order.Id,
        order.PlanId,
        order.Version,
        dueDateRevision = order.DueDateRevision,
        dueDate = order.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        planDueDate = order.PlanDueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    }, Json);

    private static string DueDateAudit(ProductionPlan plan) => JsonSerializer.Serialize(new
    {
        plan.Id,
        plan.Version,
        dueDateRevision = plan.DueDateRevision,
        requestedDueDate = plan.RequestedDueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    }, Json);

    private static string SalesOrderLinkAudit(ProductionPlan plan) => JsonSerializer.Serialize(new
    {
        plan.Id,
        plan.Version,
        salesOrderLinkRevision = plan.SalesOrderLinkRevision,
        salesOrderLink = plan.SalesOrderLink,
    }, Json);

    /// <summary>
    /// MFG-PLAN-EDIT: the plan's history — revision 0 from the plan's own rows as created, then every revision its row's
    /// version counts, each with its complete inputs. Null when the company has no such plan.
    /// </summary>
    public async Task<IReadOnlyList<ManufacturingPlanRevision>?> ListPlanRevisionsAsync(Guid planId,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.Plans.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == planId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var created = await dbContext.PlanInputs.AsNoTracking()
            .Where(input => input.PlanId == row.Id)
            .OrderBy(input => input.Sequence)
            .ToListAsync(cancellationToken);
        var createdCutLines = await dbContext.PlanCutLines.AsNoTracking()
            .Where(line => line.PlanId == row.Id)
            .OrderBy(line => line.Ordinal)
            .ToListAsync(cancellationToken);
        var (headers, revisionInputs, revisionCutLines) = await ReadRevisionsAsync(row, cancellationToken);
        var history = new List<ManufacturingPlanRevision>(headers.Count + 1)
        {
            new ManufacturingPlanRevision(0, 1, row.WorkCenterId,
                [.. created.Select(input => new PlannedInput(input.ParentRollId, new Kilograms(input.PlannedKg),
                    input.ExpectedLabelVersion, RestoreTechnicalSnapshot(input), RestoreCommercialContext(input)))],
                Target(row.TargetBasis, row.TargetKg), Reason: null, RevisedBy: null, row.CreatedAtUtc,
                CutSpec(createdCutLines), row.LineSpeedMetresPerMinute, RestoreProcessSpec(row)),
        };
        history.AddRange(headers.Select(header => new ManufacturingPlanRevision(header.RevisionNo, header.PlanVersion,
            header.WorkCenterId,
            [.. revisionInputs.Where(input => input.RevisionNo == header.RevisionNo)
                .Select(input => new PlannedInput(input.ParentRollId, new Kilograms(input.PlannedKg),
                    input.ExpectedLabelVersion, RestoreTechnicalSnapshot(input), RestoreCommercialContext(input)))],
            Target(header.TargetBasis, header.TargetKg), header.Reason, header.RevisedBy, header.RevisedAtUtc,
            CutRevisionSpec(revisionCutLines.Where(line => line.RevisionNo == header.RevisionNo)),
            header.LineSpeedMetresPerMinute, RestoreProcessSpec(header))));
        return history;
    }

    public async Task<ManufacturingWriteOutcome> CreateOrderAsync(Guid orderId, Guid planId,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var existing = await dbContext.Orders.AsNoTracking().SingleOrDefaultAsync(row => row.Id == orderId, cancellationToken);
        if (existing is not null)
        {
            return existing.PlanId == planId
                ? ManufacturingWriteOutcome.Replayed
                : throw Refused(ManufacturingStoreCodes.OrderIdConflict, "Aynı emir kimliği başka bir plan için verildi.");
        }

        // U2-a: the plan row is tracked and its update time touched in the order's save, so a cancellation racing this
        // order (which reads the plan's orders before it commits) loses on the plan row's concurrency token, and the
        // reverse: a cancelled plan never carries an order.
        var planRow = await dbContext.Plans.SingleOrDefaultAsync(row => row.Id == planId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.PlanNotFound, "Bu şirketin böyle bir planı yok.");
        var plan = await RestorePlanAsync(planRow, cancellationToken);

        // The domain decides: only an approved plan becomes an order, and (U2-a, URT-D1) only one order per plan — the
        // rebuilt plan carries the order it already opened. Racing writers meet the unique (company, plan) index.
        // URT-D70: and a plan whose termin is before the server's Istanbul business day opens no order (the user moves the
        // termin forward first). The command service answered 503 already when the host cannot resolve the zone.
        var order = ProductionOrder.FromApprovedPlan(orderId, plan,
            ManufacturingBusinessDay.DateOf(timeProvider.GetUtcNow()));
        await RequireSalesCancellationDecidedAsync(planId, cancellationToken);

        // U3-a (URT-D21, B-01): an input allocated at the plan's approval enters the order at the label version Inventory
        // returned with the allocation, so the order's first input issue revalidates the label Inventory last moved.
        // F-009 D5: a plan re-approved after an order cancel holds one allocation generation per approval; only the latest
        // (the highest plan version) is the one the new order uses.
        var allocatedVersions = await LatestPlanAllocations(planId)
            .ToDictionaryAsync(allocation => allocation.ParentRollId, allocation => allocation.LabelVersionAfter,
                cancellationToken);
        if (allocatedVersions.Count > 0)
        {
            order = ProductionOrder.Restore(order.Id, order.PlanId, order.CompanyId, order.WorkCenterId, order.Process,
                order.Target,
                order.PlannedInputs.Select(input => new PlannedInput(input.ParentRollId, input.PlannedMass,
                    allocatedVersions.TryGetValue(input.ParentRollId, out var allocated)
                        ? allocated
                        : input.ExpectedLabelVersion,
                    input.TechnicalSnapshot, input.CommercialContext)),
                [], [], [], [], null, null, order.Version, null, null,
                plannedOutputLines: order.PlannedOutputLines,
                dueDate: order.DueDate, dueDateRevision: order.DueDateRevision, planDueDate: order.PlanDueDate);
        }

        var now = timeProvider.GetUtcNow();
        planRow.UpdatedAtUtc = now;
        dbContext.Orders.Add(new OrderRow
        {
            Id = order.Id,
            CompanyId = order.CompanyId,
            PlanId = order.PlanId,
            WorkCenterId = order.WorkCenterId,
            Process = (int)order.Process,
            Status = (int)order.Status,
            TargetBasis = order.Target is null ? null : (int)order.Target.Basis,
            TargetKg = order.Target?.Mass.Value,
            Version = order.Version,
            // URT-D66 (3): the plan's termin, copied once when the order opens.
            DueDate = order.DueDate,
            DueDateRevision = order.DueDateRevision,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        var sequence = 0;
        foreach (var input in order.PlannedInputs)
        {
            var inputRow = new OrderInputRow
            {
                CompanyId = order.CompanyId,
                OrderId = order.Id,
                ParentRollId = input.ParentRollId,
                Sequence = ++sequence,
                PlannedKg = input.PlannedMass.Value,
                ExpectedLabelVersion = input.ExpectedLabelVersion,
            };
            CaptureCommercialContext(inputRow, input.CommercialContext);
            dbContext.OrderInputs.Add(inputRow);
        }

        Audit(metadata, companyId, OrderEntityType, order.Id, "manufacturing.order.created.v1", "Create",
            versionBefore: null, versionAfter: order.Version, before: "{}",
            after: JsonSerializer.Serialize(new
            {
                order.Id,
                order.PlanId,
                order.WorkCenterId,
                rolls = order.PlannedInputs.Count,
                dueDate = order.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                inputs = order.PlannedInputs.Select(input => new
                {
                    input.ParentRollId,
                    kg = input.PlannedMass.Value,
                    input.ExpectedLabelVersion,
                    commercial = input.CommercialContext,
                }),
            }, Json),
            "Üretim emri kaydı");
        Complete(metadata, companyId, order);
        await SaveAsync(cancellationToken);
        return ManufacturingWriteOutcome.Recorded;
    }

    /// <summary>
    /// Üretim U3-a (URT-D21, B-01): records the allocations Inventory wrote for the plan's inputs. It is called by the
    /// allocation host inside the plan approval's transaction, after the approval's own save; the rows are append-only.
    /// </summary>
    public async Task RecordPlanInputAllocationsAsync(Guid planId, long planVersion,
        IReadOnlyList<ManufacturingPlanInputAllocationV1> allocations, DateTimeOffset allocatedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        var companyId = RequireResolvedCompany();
        if (planId == Guid.Empty || planVersion < 2 || allocations.Count == 0
            || allocations.Any(allocation => allocation is null || allocation.ParentRollId == Guid.Empty
                || allocation.AllocationId == Guid.Empty || allocation.LabelVersionAfter < 1
                || allocation.AllocatedKg.Value <= 0m)
            || allocations.Select(allocation => allocation.ParentRollId).Distinct().Count() != allocations.Count
            || allocations.Select(allocation => allocation.AllocationId).Distinct().Count() != allocations.Count)
        {
            throw new ArgumentException("Plan girdi tahsisleri eksik ya da tekrarlı.", nameof(allocations));
        }

        foreach (var allocation in allocations)
        {
            dbContext.PlanInputAllocations.Add(new PlanInputAllocationRow
            {
                CompanyId = companyId,
                PlanId = planId,
                ParentRollId = allocation.ParentRollId,
                AllocationId = allocation.AllocationId,
                LabelVersionAfter = allocation.LabelVersionAfter,
                AllocatedKg = allocation.AllocatedKg.Value,
                PlanVersion = planVersion,
                AllocatedAtUtc = allocatedAt.ToUniversalTime(),
            });
        }

        await SaveAsync(cancellationToken);
    }

    /// <summary>
    /// F-009 D5 (URT-D34/D35): the plan's latest allocation generation — the rows written with the plan's highest
    /// approval or re-approval version. A plan approved once has one generation, as before.
    /// </summary>
    private IQueryable<PlanInputAllocationRow> LatestPlanAllocations(Guid planId) =>
        dbContext.PlanInputAllocations.AsNoTracking()
            .Where(allocation => allocation.PlanId == planId
                && allocation.PlanVersion == dbContext.PlanInputAllocations
                    .Where(candidate => candidate.PlanId == planId)
                    .Max(candidate => candidate.PlanVersion));

    /// <summary>Üretim U3-a: the allocation Manufacturing recorded for one plan input, or null when none was written.</summary>
    public async Task<ManufacturingPlanInputAllocationV1?> FindPlanInputAllocationAsync(Guid planId, Guid parentRollId,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await LatestPlanAllocations(planId).SingleOrDefaultAsync(
            allocation => allocation.ParentRollId == parentRollId, cancellationToken);
        return row is null
            ? null
            : new ManufacturingPlanInputAllocationV1(row.ParentRollId, row.AllocationId, row.LabelVersionAfter,
                new Kilograms(row.AllocatedKg));
    }

    public Task<ManufacturingWriteOutcome> IssueInputAsync(Guid orderId, long expectedVersion, Guid issueId,
        Guid parentRollId, Kilograms mass, DateTimeOffset issuedAt, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        RecordFactAsync(orderId, FactKind.InputIssue, issueId, parentRollId, mass, issuedAt, outputClass: null, metadata,
            order =>
            {
                var fact = order.IssueInput(expectedVersion, issueId, parentRollId, mass, issuedAt);
                return (fact.IssuedAtUtc, (CostStatus?)null);
            },
            "manufacturing.input.issued.v1", cancellationToken);

    public Task<ManufacturingWriteOutcome> ReturnUnusedInputAsync(Guid orderId, long expectedVersion, Guid returnId,
        Guid parentRollId, Kilograms mass, DateTimeOffset returnedAt, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        RecordFactAsync(orderId, FactKind.InputReturn, returnId, parentRollId, mass, returnedAt, outputClass: null, metadata,
            order =>
            {
                var fact = order.ReturnUnusedInput(expectedVersion, returnId, parentRollId, mass, returnedAt);
                return (fact.ReturnedAtUtc, (CostStatus?)null);
            },
            "manufacturing.input.returned.v1", cancellationToken);

    public Task<ManufacturingWriteOutcome> DeclareOutputAsync(Guid orderId, long expectedVersion, Guid outputId,
        Guid parentRollId, OutputClass outputClass, Kilograms mass, DateTimeOffset declaredAt,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        DeclareOutputAsync(orderId, expectedVersion, outputId, parentRollId, outputClass, mass, declaredAt,
            outputLine: null, metadata, cancellationToken);

    /// <summary>
    /// F-009 D2 (URT-D30): an output declaration bound to <paramref name="outputLine"/>, one of the order's plan output
    /// lines (or the class line). The domain refuses a line outside the plan; a null line stores the declaration
    /// without a line, as before D2, and keeps the stored payload hash of such a declaration unchanged.
    /// </summary>
    public Task<ManufacturingWriteOutcome> DeclareOutputAsync(Guid orderId, long expectedVersion, Guid outputId,
        Guid parentRollId, OutputClass outputClass, Kilograms mass, DateTimeOffset declaredAt,
        PlanOutputLineReference? outputLine, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        DeclareOutputAsync(orderId, expectedVersion, outputId, parentRollId, outputClass, mass, declaredAt, outputLine,
            pieces: null, metadata, cancellationToken);

    /// <summary>
    /// AK-7 (URT-D112): an output declaration with the piece count and the captured theoretical kg per piece of a counted
    /// output. A null <paramref name="pieces"/> stores an uncounted declaration exactly as before AK-7 (same payload hash).
    /// </summary>
    public Task<ManufacturingWriteOutcome> DeclareOutputAsync(Guid orderId, long expectedVersion, Guid outputId,
        Guid parentRollId, OutputClass outputClass, Kilograms mass, DateTimeOffset declaredAt,
        PlanOutputLineReference? outputLine, OutputPieces? pieces, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default, decimal? widthMm = null) =>
        RecordFactAsync(orderId, FactKind.OutputDeclaration, outputId, parentRollId, mass, declaredAt, outputClass, metadata,
            order =>
            {
                var fact = order.DeclareOutput(expectedVersion, outputId, parentRollId, outputClass, mass, declaredAt,
                    outputLine, pieces, widthMm);
                return (fact.DeclaredAtUtc, (CostStatus?)fact.Cost.Status);
            },
            "manufacturing.output.declared.v1", cancellationToken, outputLine, pieces, widthMm);

    /// <summary>
    /// F-009 D2 (URT-D28, R6): records an output reversal — a new fact linked to the output declaration, which itself
    /// never changes. The same reversal id with the same content again is a replay (answered before the version fence,
    /// version unchanged); the same id with other content is <see cref="ManufacturingStoreCodes.FactIdConflict"/>. The
    /// domain decides the rest (closed order, unknown output, a declaration without a plan output line, the declared
    /// mass bound). The order row's version moves with the reversal, so racing corrections of one order meet its
    /// concurrency token. F-009 D3 (URT-S2): the correction endpoint calls this through the return/output host, in
    /// the same transaction as Inventory's output reversal movement; the stock movement of a correction is Inventory's.
    /// </summary>
    public Task<ManufacturingWriteOutcome> ReverseOutputAsync(Guid orderId, long expectedVersion, Guid reversalId,
        Guid outputId, Kilograms mass, string reason, DateTimeOffset reversedAt, ManufacturingCommandMetadata metadata,
        CancellationToken cancellationToken = default) =>
        ReverseOutputAsync(orderId, expectedVersion, reversalId, outputId, mass, pieces: null, reason, reversedAt, metadata,
            cancellationToken);

    /// <summary>
    /// AK-7 (URT-D112): a reversal that also names the pieces taken back from a counted declaration (zero allowed). A null
    /// <paramref name="pieces"/> is a reversal of an uncounted declaration, stored and hashed exactly as before AK-7.
    /// </summary>
    public async Task<ManufacturingWriteOutcome> ReverseOutputAsync(Guid orderId, long expectedVersion, Guid reversalId,
        Guid outputId, Kilograms mass, PieceCount? pieces, string reason, DateTimeOffset reversedAt,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reason);
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        RequireFits([mass]);

        var payloadHash = OutputReversalHash(orderId, outputId, mass, reversedAt, reason, pieces);
        var existing = await dbContext.OutputReversals.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == reversalId, cancellationToken);
        if (existing is not null)
        {
            return string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal)
                ? ManufacturingWriteOutcome.Replayed
                : throw Refused(ManufacturingStoreCodes.FactIdConflict, "Aynı olgu kimliği farklı içerikle verildi.");
        }

        var row = await dbContext.Orders.SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.OrderNotFound, "Bu şirketin böyle bir emri yok.");
        var order = await RestoreOrderAsync(row, cancellationToken);
        var versionBefore = order.Version;

        // The domain decides; nothing below runs for a refused reversal.
        var reversal = order.ReverseOutput(expectedVersion, reversalId, outputId, mass, reason, reversedAt, pieces);
        var declaration = order.Outputs.Single(output => output.OutputId == outputId);

        var now = timeProvider.GetUtcNow();
        dbContext.OutputReversals.Add(new OutputReversalRow
        {
            CompanyId = companyId,
            Id = reversal.ReversalId,
            OrderId = orderId,
            OutputKind = (int)FactKind.OutputDeclaration,
            OutputId = outputId,
            ParentRollId = declaration.ParentRollId,
            MassKg = reversal.Mass.Value,
            PieceCount = reversal.Pieces?.Value,
            Reason = reversal.Reason,
            OccurredAtUtc = reversal.ReversedAtUtc,
            PayloadHash = payloadHash,
            RecordedAtUtc = now,
            RecordedBy = metadata.ActorId.Trim(),
            CorrelationId = metadata.CorrelationId.Trim(),
        });
        row.Version = order.Version;
        row.UpdatedAtUtc = now;
        Audit(metadata, companyId, OrderEntityType, orderId, "manufacturing.output.reversed.v1", "Reverse",
            versionBefore, order.Version,
            before: reversal.Pieces is { } takenPieces
                ? JsonSerializer.Serialize(new
                {
                    outputId,
                    netMassKg = (order.NetMassOf(outputId) + reversal.Mass).Value,
                    netPieceCount = order.NetPiecesOf(outputId)!.Value.Value + takenPieces.Value,
                }, Json)
                : JsonSerializer.Serialize(new { outputId, netMassKg = (order.NetMassOf(outputId) + reversal.Mass).Value },
                    Json),
            after: JsonSerializer.Serialize(new
            {
                reversalId,
                outputId,
                parentRollId = declaration.ParentRollId,
                outputClass = declaration.Class.ToString(),
                massKg = reversal.Mass.Value,
                netMassKg = order.NetMassOf(outputId).Value,
                pieceCount = reversal.Pieces?.Value,
                netPieceCount = order.NetPiecesOf(outputId)?.Value,
                occurredAtUtc = reversal.ReversedAtUtc,
                reason = reversal.Reason,
                payloadHash,
            }, Json),
            "Üretim çıktı düzeltmesi (ters olgu)");
        Complete(metadata, companyId, order);
        await SaveAsync(cancellationToken);
        return ManufacturingWriteOutcome.Recorded;
    }

    public Task<ManufacturingWriteOutcome> RecordWorkInProgressAsync(Guid orderId, long expectedVersion,
        Guid measurementId, Guid parentRollId, Kilograms mass, DateTimeOffset measuredAt,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        RecordFactAsync(orderId, FactKind.WipMeasurement, measurementId, parentRollId, mass, measuredAt, outputClass: null,
            metadata,
            order =>
            {
                var fact = order.RecordWorkInProgress(expectedVersion, measurementId, parentRollId, mass, measuredAt);
                return (fact.MeasuredAtUtc, (CostStatus?)null);
            },
            "manufacturing.wip.measured.v1", cancellationToken);

    public async Task CloseOrderAsync(Guid orderId, long expectedVersion, Guid closedByUserId, DateTimeOffset closedAt,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Orders.SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.OrderNotFound, "Bu şirketin böyle bir emri yok.");
        var order = await RestoreOrderAsync(row, cancellationToken);
        var versionBefore = order.Version;

        // The domain decides (MFG-4): each roll on its own; remaining WIP stays; any unexplained
        // difference refuses the close.
        order.Close(expectedVersion, closedByUserId, closedAt);
        await SettleSalesCancellationAsync(order.PlanId, ManufacturingSalesCancellationDecisionV1.Released, metadata, cancellationToken);

        row.Status = (int)order.Status;
        row.ClosedByUserId = order.ClosedByUserId;
        row.ClosedAtUtc = order.ClosedAtUtc;
        row.Version = order.Version;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, OrderEntityType, order.Id, "manufacturing.order.closed.v1", "Close",
            versionBefore, order.Version, before: JsonSerializer.Serialize(new { status = "Open" }, Json),
            after: JsonSerializer.Serialize(new
            {
                status = "Closed",
                balances = order.PlannedInputs.Select(input => order.BalanceOf(input.ParentRollId)).Select(balance => new
                {
                    balance.ParentRollId,
                    issued = balance.Issued.Value,
                    returned = balance.Returned.Value,
                    workInProgress = balance.WorkInProgress.Value,
                    unexplained = balance.Unexplained,
                }),
            }, Json),
            "Üretim emri kapanışı");
        // ADR-011 §6: the close's command record commits with the close itself and its audit event.
        Complete(metadata, companyId, order);
        await SaveAsync(cancellationToken);
    }

    public async Task CloseOrderWithPolicyAsync(Guid orderId, long expectedVersion, Guid closedByUserId,
        DateTimeOffset closedAt, ClosureTolerancePolicySnapshotV1 policy,
        ClosureExceptionApprovalV1? exceptionApproval,
        ManufacturingPersistenceAuthorityFenceV1 persistenceAuthority,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(persistenceAuthority);
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        var row = await dbContext.Orders.SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.OrderNotFound, "Bu şirketin böyle bir emri yok.");
        var order = await RestoreOrderAsync(row, cancellationToken);
        var versionBefore = order.Version;

        // The application-level checks protect the reads. This final fresh fence runs after all stored facts have
        // been rebuilt and before the domain object or EF change tracker is changed, leaving no order, decision,
        // audit or command effect when either the captured context or a required permission has gone away.
        if (!await persistenceAuthority.RevalidateAsync(companyId, closedByUserId, cancellationToken))
        {
            throw Refused(ManufacturingStoreCodes.AuthorityDenied,
                "Üretim emri kapanış yetkisi kalıcılık sınırında doğrulanamadı; hiçbir şey kaydedilmedi.");
        }

        order.CloseWithPolicy(expectedVersion, closedByUserId, closedAt, policy, exceptionApproval);
        await SettleSalesCancellationAsync(order.PlanId, ManufacturingSalesCancellationDecisionV1.Released, metadata, cancellationToken);

        dbContext.OrderClosureDecisions.Add(new OrderClosureDecisionRow
        {
            CompanyId = companyId,
            OrderId = order.Id,
            OrderVersion = versionBefore,
            PolicyId = policy.PolicyId,
            PolicyVersion = policy.PolicyVersion,
            Process = (int)policy.Process,
            MaximumFirePercent = Canonical(policy.MaximumFirePercent),
            IsActive = policy.IsActive,
            EffectiveFrom = policy.EffectiveFrom,
            EffectiveThrough = policy.EffectiveThrough,
            SelectedForDate = policy.SelectedForDate,
            ApprovedByUserId = exceptionApproval?.ApprovedByUserId,
            ApprovalReason = exceptionApproval?.Reason,
            ApprovalOrderVersion = exceptionApproval?.OrderVersion,
            ApprovalPolicyId = exceptionApproval?.PolicyId,
            ApprovalPolicyVersion = exceptionApproval?.PolicyVersion,
            ApprovedAtUtc = exceptionApproval?.ApprovedAtUtc,
            PolicySource = policy.Source,
            PolicyWorkCenterId = policy.WorkCenterId,
            MassBalanceDifferenceTolerancePercent = policy.MassBalanceDifferenceTolerancePercent is { } massBalance
                ? Canonical(massBalance)
                : null,
        });

        row.Status = (int)order.Status;
        row.ClosedByUserId = order.ClosedByUserId;
        row.ClosedAtUtc = order.ClosedAtUtc;
        row.Version = order.Version;
        row.UpdatedAtUtc = timeProvider.GetUtcNow();
        Audit(metadata, companyId, OrderEntityType, order.Id, "manufacturing.order.closed.v2", "CloseWithPolicy",
            versionBefore, order.Version, before: JsonSerializer.Serialize(new { status = "Open" }, Json),
            after: JsonSerializer.Serialize(new
            {
                status = "Closed",
                tolerance = new
                {
                    policy.PolicyId,
                    policy.PolicyVersion,
                    process = policy.Process.ToString(),
                    maximumFirePercent = Canonical(policy.MaximumFirePercent),
                    massBalanceDifferenceTolerancePercent = policy.MassBalanceDifferenceTolerancePercent is { } percent
                        ? Canonical(percent)
                        : null,
                    source = policy.Source,
                    workCenterId = policy.WorkCenterId,
                    policy.IsActive,
                    policy.EffectiveFrom,
                    policy.EffectiveThrough,
                    policy.SelectedForDate,
                },
                exceptionApproval = exceptionApproval is null ? null : new
                {
                    exceptionApproval.ApprovedByUserId,
                    exceptionApproval.Reason,
                    exceptionApproval.OrderVersion,
                    exceptionApproval.PolicyId,
                    exceptionApproval.PolicyVersion,
                    exceptionApproval.ApprovedAtUtc,
                },
                balances = order.PlannedInputs.Select(input => order.BalanceOf(input.ParentRollId)).Select(balance => new
                {
                    balance.ParentRollId,
                    issued = balance.Issued.Value,
                    returned = balance.Returned.Value,
                    fire = balance.OutputOf(OutputClass.Scrap).Value
                        + balance.OutputOf(OutputClass.ProcessLoss).Value,
                    netIssued = balance.NetIssued.Value,
                    workInProgress = balance.WorkInProgress.Value,
                    unexplained = balance.Unexplained,
                }),
            }, Json),
            exceptionApproval?.Reason ?? "Üretim emri tolerans profiliyle kapanışı");
        Complete(metadata, companyId, order);
        await SaveAsync(cancellationToken);
    }

    /// <summary>
    /// One page of this company's orders from the order rows and their input snapshot: no fact is
    /// read and no balance is computed (a balance is the order read's answer, roll by roll). The
    /// ordering is the stored createdAtUtc and id, so a page is stable while orders are added.
    /// </summary>
    public async Task<ManufacturingOrderPage> ListOrdersAsync(int pageSize, string? cursor, OrderStatus? status,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (pageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize,
                $"Sayfa boyutu 1–{MaximumPageSize} olmalıdır (varsayılan {DefaultPageSize}).");
        }

        var query = dbContext.Orders.AsNoTracking();
        if (status is { } requested)
        {
            if (!Enum.IsDefined(requested))
            {
                throw new ArgumentOutOfRangeException(nameof(status), requested, "Tanımsız emir durumu.");
            }

            var statusValue = (int)requested;
            query = query.Where(row => row.Status == statusValue);
        }

        if (cursor is not null)
        {
            var (createdAtUtc, id) = ListCursor.Decode(cursor, companyId);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc
                || (row.CreatedAtUtc == createdAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        if (page.Count == 0)
        {
            return new ManufacturingOrderPage([], null);
        }

        var ids = page.Select(row => row.Id).ToArray();
        var inputs = await dbContext.OrderInputs.AsNoTracking()
            .Where(input => ids.Contains(input.OrderId))
            .GroupBy(input => input.OrderId)
            .Select(group => new { OrderId = group.Key, Count = group.Count(), PlannedKg = group.Sum(input => input.PlannedKg) })
            .ToListAsync(cancellationToken);

        var edgeTrims = await ReadEdgeTrimPlansAsync(page.Select(row => row.PlanId).ToArray(), cancellationToken);
        var summaries = new List<ManufacturingOrderSummary>(page.Count);
        foreach (var row in page)
        {
            var snapshot = inputs.SingleOrDefault(input => input.OrderId == row.Id);
            if (snapshot is null)
            {
                // An order always has its own input snapshot; without one the row is not summarised.
                throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                    "Kayıtlı emrin planlanan girdi anlık görüntüsü yok.");
            }

            summaries.Add(new ManufacturingOrderSummary(row.Id, row.CompanyId, row.PlanId, row.WorkCenterId,
                (ManufacturingProcess)row.Process, (OrderStatus)row.Status, row.Version, snapshot.Count,
                new Kilograms(snapshot.PlannedKg), (TargetBasis?)row.TargetBasis,
                row.TargetKg is { } targetKg ? new Kilograms(targetKg) : null, row.CreatedAtUtc, row.ClosedByUserId,
                row.ClosedAtUtc, edgeTrims.Contains(row.PlanId)));
        }

        var last = page.LastOrDefault();
        return new ManufacturingOrderPage(summaries,
            hasMore && last is not null ? ListCursor.Encode(companyId, last.CreatedAtUtc, last.Id) : null);
    }

    /// <summary>
    /// URT-D42 (3): one page of this company's closed orders, the latest close first (the stored closedAtUtc and id), each
    /// rebuilt from its stored facts through the order read's own <see cref="RestoreOrder"/>, so a close stored under an
    /// earlier rule replays unchanged. It writes nothing. A closed order takes no further write: every fact and close path
    /// refuses a closed order and the order version is a concurrency token, so the facts read after the page's rows are
    /// exactly the ones committed with or before each close and no re-read is needed. A stored order that does not
    /// rebuild is refused (<see cref="ManufacturingRuleCodes.StoredRecordInvalid"/>), never skipped.
    /// </summary>
    public async Task<ManufacturingClosedOrderPage> ListClosedOrdersAsync(int pageSize, string? cursor,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (pageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize,
                $"Sayfa boyutu 1–{MaximumPageSize} olmalıdır (varsayılan {DefaultPageSize}).");
        }

        const int closed = (int)OrderStatus.Closed;
        var query = dbContext.Orders.AsNoTracking().Where(row => row.Status == closed && row.ClosedAtUtc != null);
        if (cursor is not null)
        {
            var (closedAtUtc, id) = ListCursor.Decode(cursor, companyId, ListCursor.ClosedOrdering);
            query = query.Where(row => row.ClosedAtUtc < closedAtUtc
                || (row.ClosedAtUtc == closedAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.ClosedAtUtc).ThenByDescending(row => row.Id)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > pageSize;
        var page = hasMore ? rows.Take(pageSize).ToList() : rows;
        if (page.Count == 0)
        {
            return new ManufacturingClosedOrderPage([], null);
        }

        // The single order read's three reads (inputs, facts, closure decision), once for the whole page.
        var ids = page.Select(row => row.Id).ToArray();
        var inputs = await dbContext.OrderInputs.AsNoTracking()
            .Where(input => ids.Contains(input.OrderId))
            .ToListAsync(cancellationToken);
        var facts = await dbContext.Facts.AsNoTracking()
            .Where(fact => ids.Contains(fact.OrderId))
            .ToListAsync(cancellationToken);
        var decisions = await dbContext.OrderClosureDecisions.AsNoTracking()
            .Where(decision => ids.Contains(decision.OrderId))
            .ToListAsync(cancellationToken);
        var reopenings = await dbContext.OrderReopenings.AsNoTracking()
            .Where(reopening => ids.Contains(reopening.OrderId)).ToListAsync(cancellationToken);
        // F-009 D2: the reversals recorded before each close and the plan output lines their declarations bind to.
        var reversals = await dbContext.OutputReversals.AsNoTracking()
            .Where(reversal => ids.Contains(reversal.OrderId))
            .ToListAsync(cancellationToken);
        var outputLines = await ReadPlanOutputLinesAsync(page.Select(row => row.PlanId).Distinct().ToArray(),
            cancellationToken);
        var planDueDates = await ReadPlanDueDatesAsync(page.Select(row => row.PlanId).Distinct().ToArray(),
            cancellationToken);

        var orders = new List<ProductionOrder>(page.Count);
        foreach (var row in page)
        {
            var orderInputs = inputs.Where(input => input.OrderId == row.Id).OrderBy(input => input.Sequence).ToList();
            var orderFacts = facts.Where(fact => fact.OrderId == row.Id).ToList();
            orders.Add(RestoreOrder(row, orderInputs, kind => orderFacts.Where(fact => fact.Kind == (int)kind),
                decisions.SingleOrDefault(decision => decision.OrderId == row.Id && decision.OrderVersion == row.Version - 1),
                reversals.Where(reversal => reversal.OrderId == row.Id).ToList(),
                outputLines.GetValueOrDefault(row.PlanId),
                planDueDates.GetValueOrDefault(row.PlanId), reopenings.Where(reopening => reopening.OrderId == row.Id).ToArray()));
        }

        var last = page[^1];
        return new ManufacturingClosedOrderPage(orders,
            hasMore && last.ClosedAtUtc is { } lastClosedAtUtc
                ? ListCursor.Encode(companyId, lastClosedAtUtc, last.Id, ListCursor.ClosedOrdering)
                : null);
    }

    public async Task<ProductionOrder?> FindOrderAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        // A read that meets a write committing between the order row and its facts reads again.
        for (var attempt = 1; ; attempt++)
        {
            var row = await dbContext.Orders.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken);
            if (row is null)
            {
                return null;
            }

            try
            {
                return await RestoreOrderAsync(row, cancellationToken);
            }
            catch (ManufacturingStoreException exception)
                when (exception.Code == ManufacturingStoreCodes.ConcurrentChange && attempt < 3)
            {
            }
        }
    }

    private async Task<ManufacturingWriteOutcome> RecordFactAsync(Guid orderId, FactKind kind, Guid factId,
        Guid parentRollId, Kilograms mass, DateTimeOffset occurredAt, OutputClass? outputClass,
        ManufacturingCommandMetadata metadata, Func<ProductionOrder, (DateTimeOffset OccurredAtUtc, CostStatus? Cost)> apply,
        string eventType, CancellationToken cancellationToken, PlanOutputLineReference? outputLine = null,
        OutputPieces? pieces = null, decimal? widthMm = null)
    {
        RequireMetadata(metadata);
        var companyId = RequireResolvedCompany();
        RequireFits([mass]);
        if (widthMm >= Decimal18Scale3Limit)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Ölçülen en kayıt sütununa sığmıyor.");
        }

        // A replay is recognised before the version fence: the same fact again is answered even
        // after the order has moved on, and never changes the version.
        var kindValue = (int)kind;
        var payloadHash = FactHash(kind, orderId, parentRollId, mass, occurredAt, outputClass, outputLine, pieces, widthMm);
        var existing = await dbContext.Facts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Kind == kindValue && row.Id == factId, cancellationToken);
        if (existing is not null)
        {
            return string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal)
                ? ManufacturingWriteOutcome.Replayed
                : throw Refused(ManufacturingStoreCodes.FactIdConflict, "Aynı olgu kimliği farklı içerikle verildi.");
        }

        var row = await dbContext.Orders.SingleOrDefaultAsync(candidate => candidate.Id == orderId, cancellationToken)
            ?? throw Refused(ManufacturingStoreCodes.OrderNotFound, "Bu şirketin böyle bir emri yok.");
        var order = await RestoreOrderAsync(row, cancellationToken);
        var versionBefore = order.Version;

        // The domain decides; nothing below runs for a refused fact.
        var (occurredAtUtc, cost) = apply(order);
        await RequireStartAllowedAsync(row, cancellationToken);

        var shift = shiftSource is null ? null : await shiftSource.FindAsync(companyId, row.WorkCenterId, occurredAtUtc, cancellationToken);
        var now = timeProvider.GetUtcNow();
        dbContext.Facts.Add(new FactRow
        {
            CompanyId = companyId,
            Kind = kindValue,
            Id = factId,
            OrderId = orderId,
            ParentRollId = parentRollId,
            MassKg = mass.Value,
            OccurredAtUtc = occurredAtUtc,
            OutputClass = outputClass is null ? null : (int)outputClass.Value,
            CostStatus = cost is null ? null : (int)cost.Value,
            OutputLineKind = outputLine is null ? null : (int)outputLine.Kind,
            OutputLineSequence = outputLine?.SlitLineSequence,
            OutputLineId = outputLine?.CutLineId,
            OutputPieceCount = pieces?.Count.Value,
            OutputTheoreticalKgPerPiece = pieces?.Theoretical?.KilogramsPerPiece,
            OutputTheoreticalKgPerPieceSource = pieces?.Theoretical?.SourceVersion,
            OutputWidthMm = widthMm,
            ShiftDay = shift?.Day,
            ShiftStart = shift?.Start,
            ShiftEnd = shift?.End,
            ShiftCalendarVersion = shift?.CalendarVersion,
            PayloadHash = payloadHash,
            RecordedAtUtc = now,
            RecordedBy = metadata.ActorId.Trim(),
            CorrelationId = metadata.CorrelationId.Trim(),
        });
        row.Version = order.Version;
        row.UpdatedAtUtc = now;
        Audit(metadata, companyId, OrderEntityType, orderId, eventType, "Record", versionBefore, order.Version,
            before: "{}",
            after: JsonSerializer.Serialize(new
            {
                kind = kind.ToString(),
                factId,
                parentRollId,
                massKg = mass.Value,
                occurredAtUtc,
                outputClass = outputClass?.ToString(),
                cost = cost?.ToString(),
                outputLine = outputLine is null
                    ? null
                    : new { kind = outputLine.Kind.ToString(), outputLine.SlitLineSequence, outputLine.CutLineId },
                pieces = pieces is null
                    ? null
                    : new
                    {
                        pieceCount = pieces.Count.Value,
                        theoreticalKgPerPiece = pieces.Theoretical?.KilogramsPerPiece,
                        theoreticalSource = pieces.Theoretical?.SourceVersion,
                        deviationCalculable = pieces.Theoretical is not null,
                    },
                widthMm,
                payloadHash,
            }, Json),
            "Üretim gerçekleşme olgusu");
        Complete(metadata, companyId, order);
        await SaveAsync(cancellationToken);
        return ManufacturingWriteOutcome.Recorded;
    }

    public async Task<ManufacturingCommandRecord?> FindCommandAsync(string commandName, string idempotencyKeyHash,
        CancellationToken cancellationToken = default)
    {
        await FencePlanRejectionAsync(cancellationToken);
        RequireResolvedCompany();
        var row = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(
            candidate => candidate.CommandName == commandName && candidate.IdempotencyKeyHash == idempotencyKeyHash,
            cancellationToken);
        await FencePlanRejectionAsync(cancellationToken);
        if (planRejectionFence is not null && row is not null
            && commandName == ManufacturingCommandNames.RejectPlan) planRejectionReceiptSaved = true;
        return row is null
            ? null
            : new ManufacturingCommandRecord(row.CommandName, row.IdempotencyKeyHash, row.ActorId, row.RequestHash,
                row.ResultJson, row.OriginalCorrelationId);
    }

    public async Task RecordCommandAsync(ManufacturingCommandRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await FencePlanRejectionAsync(cancellationToken);
        AddCommand(RequireResolvedCompany(), record);
        await SaveAsync(cancellationToken);
        if (planRejectionFence is not null && record.CommandName == ManufacturingCommandNames.RejectPlan)
            planRejectionReceiptSaved = true;
        await FencePlanRejectionAsync(cancellationToken);
    }

    /// <summary>
    /// ADR-011 §6: the completed command's record joins the business change and its audit event in
    /// the same save. Without a completion (a caller outside the HTTP surface) nothing is added.
    /// </summary>
    private void Complete(ManufacturingCommandMetadata metadata, Guid companyId, object result)
    {
        queueMutationMetadata = metadata;
        if (metadata.Completion is { } completion)
        {
            var record = completion(result);
            if (planRejectionFence is not null && record.CommandName != ManufacturingCommandNames.RejectPlan)
                throw new InvalidOperationException("A rejection transaction accepts only its native command receipt.");
            AddCommand(companyId, record);
        }
    }

    private void AddCommand(Guid companyId, ManufacturingCommandRecord record) =>
        dbContext.Commands.Add(new CommandRow
        {
            CompanyId = companyId,
            CommandName = record.CommandName,
            IdempotencyKeyHash = record.IdempotencyKeyHash,
            ActorId = record.ActorId,
            RequestHash = record.RequestHash,
            ResultJson = record.ResultJson,
            OriginalCorrelationId = record.OriginalCorrelationId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });

    private async Task<ProductionPlan> RestorePlanAsync(PlanRow row, CancellationToken cancellationToken)
    {
        var inputs = await dbContext.PlanInputs.AsNoTracking()
            .Where(input => input.PlanId == row.Id)
            .OrderBy(input => input.Sequence)
            .ToListAsync(cancellationToken);
        var lines = await dbContext.PlanSlitLines.AsNoTracking()
            .Where(line => line.PlanId == row.Id)
            .OrderBy(line => line.Sequence)
            .ToListAsync(cancellationToken);
        var cutLines = await dbContext.PlanCutLines.AsNoTracking()
            .Where(line => line.PlanId == row.Id)
            .OrderBy(line => line.Ordinal)
            .ToListAsync(cancellationToken);
        var (headers, revisionInputs, revisionCutLines) = await ReadRevisionsAsync(row, cancellationToken);
        var parameterSnapshot = await RestoreParameterSnapshotAsync(row, cancellationToken);
        // U2-a: the rejections the row's version covers (each names the version it produced), the order the plan opened
        // (one per plan, URT-D1) and the cancellation on the row.
        var rejections = await dbContext.PlanRejections.AsNoTracking()
            .Where(rejection => rejection.PlanId == row.Id && rejection.PlanVersion <= row.Version)
            .OrderBy(rejection => rejection.RejectionNo)
            .ToListAsync(cancellationToken);
        // F-009 D5: a cancelled order no longer belongs to the plan; it released the plan at the version it names.
        const int cancelledOrder = (int)OrderStatus.Cancelled;
        var orderIds = await dbContext.Orders.AsNoTracking()
            .Where(order => order.PlanId == row.Id && order.Status != cancelledOrder)
            .Select(order => order.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        var releases = await dbContext.Orders.AsNoTracking()
            .Where(order => order.PlanId == row.Id && order.Status == cancelledOrder
                && order.PlanVersionAfterCancel <= row.Version)
            .Select(order => new { order.Id, order.PlanVersionAfterCancel })
            .ToListAsync(cancellationToken);
        var reapprovals = await dbContext.PlanReapprovals.AsNoTracking()
            .Where(reapproval => reapproval.PlanId == row.Id && reapproval.PlanVersion <= row.Version)
            .OrderBy(reapproval => reapproval.ReapprovalNo)
            .ToListAsync(cancellationToken);
        if (orderIds.Count > 1)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı planın birden fazla emri var; bir plandan tek emir açılır.");
        }

        var cancellation = row.CancelledByUserId is { } cancelledBy && row.CancelledAtUtc is { } cancelledAt
                                                                     && row.CancellationReason is { } cancellationReason
            ? new PlanCancellation(cancellationReason, cancelledBy, cancelledAt)
            : null;
        if (cancellation is null && (row.CancelledByUserId is not null || row.CancelledAtUtc is not null
                                     || row.CancellationReason is not null))
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı plan iptali iptal edeni, anı ve gerekçeyi birlikte taşımalı.");
        }

        // MFG-PLAN-EDIT: the revisions are replayed through the domain's own rule, in their order, before the approval.
        var plan = ProductionPlan.Restore(row.Id, row.CompanyId, row.WorkCenterId, (ManufacturingProcess)row.Process,
            inputs.Select(input => new PlannedInput(input.ParentRollId, new Kilograms(input.PlannedKg),
                input.ExpectedLabelVersion, RestoreTechnicalSnapshot(input), RestoreCommercialContext(input))),
            Target(row.TargetBasis, row.TargetKg), row.ApprovedByUserId, row.ApprovedAtUtc, row.Version,
            Spec(lines, row.WindingTargetKg, row.NetUsableWidthMm),
            headers.Select(header => new PlanRevisionContent(header.WorkCenterId,
                [.. revisionInputs.Where(input => input.RevisionNo == header.RevisionNo)
                    .Select(input => new PlannedInput(input.ParentRollId, new Kilograms(input.PlannedKg),
                        input.ExpectedLabelVersion, RestoreTechnicalSnapshot(input), RestoreCommercialContext(input)))],
                Target(header.TargetBasis, header.TargetKg),
                CutRevisionSpec(revisionCutLines.Where(line => line.RevisionNo == header.RevisionNo)),
                header.LineSpeedMetresPerMinute, header.PlanVersion, RestoreProcessSpec(header))),
            CutSpec(cutLines),
            parameterSnapshot,
            row.LineSpeedMetresPerMinute,
            rejections.Select(rejection => new PlanRejection(rejection.RejectionNo, rejection.Reason,
                rejection.RejectedByUserId, rejection.RejectedAtUtc, rejection.PlanVersion)),
            cancellation,
            orderIds.Count == 1 ? orderIds[0] : null,
            RestoreProcessSpec(row),
            // U2-d (URT-D2): the current version's preparer is its last reviser, else the actor who saved the plan.
            headers.Count > 0 ? headers.MaxBy(header => header.RevisionNo)!.RevisedBy : row.CreatedBy,
            RestoreSalesOrderLink(row),
            row.SalesOrderLinkRevision,
            row.RequestedDueDate,
            row.DueDateRevision,
            releases.Select(release => new PlanOrderRelease(release.Id, release.PlanVersionAfterCancel ?? 0)),
            reapprovals.Select(reapproval => new PlanReapproval(reapproval.ReapprovalNo, reapproval.ReapprovedByUserId,
                reapproval.ReapprovedAtUtc, reapproval.PlanVersion)));
        if ((PlanStatus)row.Status != plan.Status)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı plan durumu planın kendi adımlarıyla uyuşmuyor.");
        }

        return plan;
    }

    /// <summary>U2-b / API-16: the stored sales order link (all eight columns, or none — the check constraint holds it).</summary>
    private static PlanSalesOrderLink? RestoreSalesOrderLink(PlanRow row)
    {
        if (row.SalesOrderId is { } orderId && row.SalesOrderLineId is { } lineId
            && row.SalesCustomerPartyId is { } partyId && row.SalesCustomerAccountId is { } accountId
            && row.SalesProductId is { } productId && row.SalesOrderLineRevision is { } lineRevision
            && row.SalesOrderLinkedBy is { } linkedBy && row.SalesOrderLinkedAtUtc is { } linkedAt)
        {
            return new PlanSalesOrderLink(orderId, lineId, partyId, accountId, productId, lineRevision, linkedBy, linkedAt);
        }

        if (row.SalesOrderId is not null || row.SalesOrderLineId is not null || row.SalesCustomerPartyId is not null
            || row.SalesCustomerAccountId is not null || row.SalesProductId is not null
            || row.SalesOrderLineRevision is not null || row.SalesOrderLinkedBy is not null
            || row.SalesOrderLinkedAtUtc is not null)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı satış siparişi bağı eksik.");
        }

        return null;
    }

    /// <summary>
    /// Üretim U1-b: the parameter profile captured at the plan's approval, or null. A stored snapshot the domain refuses
    /// (no values, a malformed version, a value of neither shape) is refused, never repaired.
    /// </summary>
    private async Task<PlanParameterSnapshotV1?> RestoreParameterSnapshotAsync(PlanRow row,
        CancellationToken cancellationToken)
    {
        var header = await dbContext.PlanParameterSnapshots.AsNoTracking()
            .SingleOrDefaultAsync(snapshot => snapshot.PlanId == row.Id, cancellationToken);
        if (header is null)
        {
            return null;
        }

        var values = await dbContext.PlanParameterSnapshotValues.AsNoTracking()
            .Where(value => value.PlanId == row.Id)
            .ToListAsync(cancellationToken);
        try
        {
            return new PlanParameterSnapshotV1(header.ProfileId, header.ProfileVersion, header.Source,
                (ManufacturingProcess)header.Process, header.ProfileWorkCenterId, header.EffectiveFrom,
                header.EffectiveThrough, header.SelectedForDate,
                values.Select(value => new PlanParameterValueV1(value.ParameterKey, value.Unit, value.NumericValue,
                    value.ChoiceValue, value.ValueSource)));
        }
        catch (ArgumentException)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı plan parametre snapshot'ı geçersiz.");
        }
    }

    /// <summary>
    /// The revisions the row's version covers — each names the plan version it produced (U2-a: rejections step the
    /// version too, so the row's version no longer counts revisions alone) — with their complete inputs, oldest first.
    /// Read under RCSI, the row fixes the snapshot: a revision committed after it (its produced version is above the
    /// row's) is not this read's, so a plan never pairs one version with another version's content. Numbered 1..n
    /// without a gap, or the stored plan is refused, never repaired.
    /// </summary>
    private async Task<(IReadOnlyList<PlanRevisionRow> Headers, IReadOnlyList<PlanRevisionInputRow> Inputs,
        IReadOnlyList<PlanRevisionCutLineRow> CutLines)> ReadRevisionsAsync(
        PlanRow row, CancellationToken cancellationToken)
    {
        if (row.Version <= 1)
        {
            return ([], [], []);
        }

        var headers = await dbContext.PlanRevisions.AsNoTracking()
            .Where(revision => revision.PlanId == row.Id && revision.PlanVersion <= row.Version)
            .OrderBy(revision => revision.RevisionNo)
            .ToListAsync(cancellationToken);
        var count = headers.Count;
        if (count == 0)
        {
            return ([], [], []);
        }

        if (!headers.Select(header => header.RevisionNo).SequenceEqual(Enumerable.Range(1, count)))
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı planın sürümünün saydığı revizyonlar eksiksiz değil.");
        }

        var inputs = await dbContext.PlanRevisionInputs.AsNoTracking()
            .Where(input => input.PlanId == row.Id && input.RevisionNo <= count)
            .OrderBy(input => input.RevisionNo).ThenBy(input => input.Sequence)
            .ToListAsync(cancellationToken);
        var cutLines = await dbContext.PlanRevisionCutLines.AsNoTracking()
            .Where(line => line.PlanId == row.Id && line.RevisionNo <= count)
            .OrderBy(line => line.RevisionNo).ThenBy(line => line.Ordinal)
            .ToListAsync(cancellationToken);
        return (headers, inputs, cutLines);
    }

    private async Task<ProductionOrder> RestoreOrderAsync(OrderRow row, CancellationToken cancellationToken)
    {
        var inputs = await dbContext.OrderInputs.AsNoTracking()
            .Where(input => input.OrderId == row.Id)
            .OrderBy(input => input.Sequence)
            .ToListAsync(cancellationToken);
        var facts = await dbContext.Facts.AsNoTracking()
            .Where(fact => fact.OrderId == row.Id)
            .ToListAsync(cancellationToken);
        var closureDecision = await dbContext.OrderClosureDecisions.AsNoTracking()
            .SingleOrDefaultAsync(decision => decision.OrderId == row.Id && row.Status == (int)OrderStatus.Closed
                && decision.OrderVersion == row.Version - 1, cancellationToken);
        var reopenings = await dbContext.OrderReopenings.AsNoTracking()
            .Where(reopening => reopening.OrderId == row.Id).ToListAsync(cancellationToken);
        var reversals = await dbContext.OutputReversals.AsNoTracking()
            .Where(reversal => reversal.OrderId == row.Id)
            .ToListAsync(cancellationToken);
        var outputLines = await ReadPlanOutputLinesAsync([row.PlanId], cancellationToken);
        var planDueDates = await ReadPlanDueDatesAsync([row.PlanId], cancellationToken);
        IEnumerable<FactRow> Of(FactKind kind) => facts.Where(fact => fact.Kind == (int)kind);

        try
        {
            return RestoreOrder(row, inputs, Of, closureDecision, reversals,
                outputLines.GetValueOrDefault(row.PlanId),
                planDueDates.GetValueOrDefault(row.PlanId), reopenings);
        }
        catch (ManufacturingRuleException exception) when (exception.Code == ManufacturingRuleCodes.StoredRecordInvalid)
        {
            // Under read-committed snapshot each statement reads its own committed state: a writer
            // that commits between the order row and its facts leaves facts newer than the row's
            // version. That is a concurrent change, not a broken record; only an unchanged order
            // that still fails to rebuild is invalid.
            var current = await dbContext.Orders.AsNoTracking()
                .Where(candidate => candidate.Id == row.Id)
                .Select(candidate => (long?)candidate.Version)
                .SingleOrDefaultAsync(cancellationToken);
            if (current != row.Version)
            {
                throw Refused(ManufacturingStoreCodes.ConcurrentChange,
                    "Emir okunurken başka bir yazma kaydedildi; hiçbir şey kaydedilmedi.", exception);
            }

            throw;
        }
    }

    /// <summary>
    /// URT-D66 (4): the plans' termins, read only as the reference of an order's "differs from the plan" flag. A plan
    /// without a termin is absent from the answer.
    /// </summary>
    private async Task<Dictionary<Guid, DateOnly?>> ReadPlanDueDatesAsync(Guid[] planIds,
        CancellationToken cancellationToken) =>
        await dbContext.Plans.AsNoTracking()
            .Where(plan => planIds.Contains(plan.Id) && plan.RequestedDueDate != null)
            .Select(plan => new { plan.Id, plan.RequestedDueDate })
            .ToDictionaryAsync(plan => plan.Id, plan => plan.RequestedDueDate, cancellationToken);

    private static ProductionOrder RestoreOrder(OrderRow row, IReadOnlyList<OrderInputRow> inputs,
        Func<FactKind, IEnumerable<FactRow>> Of, OrderClosureDecisionRow? closureDecision,
        IReadOnlyList<OutputReversalRow> reversals, PlannedOutputs? planned,
        DateOnly? planDueDate, IReadOnlyList<OrderReopeningRow>? reopenings = null)
    {
        var (policy, approval) = RestoreClosureDecision(closureDecision);
        if (reversals.Any(reversal => reversal.OutputKind != (int)FactKind.OutputDeclaration))
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı çıktı düzeltmesi bir çıktı beyanına bağlı değil.");
        }

        return
        ProductionOrder.Restore(
            row.Id, row.PlanId, row.CompanyId, row.WorkCenterId, (ManufacturingProcess)row.Process,
            Target(row.TargetBasis, row.TargetKg),
            inputs.Select(input => new PlannedInput(input.ParentRollId, new Kilograms(input.PlannedKg),
                input.ExpectedLabelVersion, technicalSnapshot: null,
                commercialContext: RestoreCommercialContext(input))),
            Of(FactKind.InputIssue).Select(fact => new InputIssue(fact.Id, fact.ParentRollId, new Kilograms(fact.MassKg),
                fact.OccurredAtUtc)),
            Of(FactKind.InputReturn).Select(fact => new InputReturn(fact.Id, fact.ParentRollId, new Kilograms(fact.MassKg),
                fact.OccurredAtUtc)),
            Of(FactKind.OutputDeclaration).Select(fact => new OutputDeclaration(fact.Id, fact.ParentRollId,
                (OutputClass)(fact.OutputClass ?? 0), new Kilograms(fact.MassKg), fact.OccurredAtUtc, Cost(fact.CostStatus),
                OutputLine(fact), StoredPieces(fact), fact.OutputWidthMm)),
            Of(FactKind.WipMeasurement).Select(fact => new WipMeasurement(fact.Id, fact.ParentRollId, new Kilograms(fact.MassKg),
                fact.OccurredAtUtc)),
            row.ClosedByUserId, row.ClosedAtUtc, row.Version, policy, approval,
            planned?.Lines ?? [],
            reversals.Select(reversal => new OutputReversal(reversal.Id, reversal.OutputId, new Kilograms(reversal.MassKg),
                reversal.Reason, reversal.OccurredAtUtc, StoredPieceCount(reversal.PieceCount))),
            row.DueDate, row.DueDateRevision, planDueDate,
            row.CancelledByUserId, row.CancelledAtUtc, row.CancellationReason,
            reopenings?.Select(reopening => new ProductionOrderReopeningV1(reopening.ClosedOrderVersion,
                reopening.ClosedByUserId, reopening.ClosedAtUtc, reopening.ReopenedOrderVersion,
                reopening.ReopenedByUserId, reopening.ReopenedAtUtc, reopening.Reason)),
            planned?.Slitting);
    }

    /// <summary>
    /// F-009 D2: the plan output line a stored fact is bound to, or null for a fact stored without one (every fact
    /// before D2, and every fact that is not an output). A column combination no reference produces is a stored-record
    /// refusal, never repaired.
    /// </summary>
    /// <summary>
    /// AK-7 (URT-D112): the pieces of a stored counted output, or null for an uncounted one. The figure and its source are
    /// both absent when the card gave no kg per piece. Columns that do not come together, or a value the domain refuses, are a stored-record refusal, never repaired.
    /// </summary>
    private static OutputPieces? StoredPieces(FactRow fact)
    {
        if (fact.OutputPieceCount is null && fact.OutputTheoreticalKgPerPiece is null
            && fact.OutputTheoreticalKgPerPieceSource is null)
        {
            return null;
        }

        try
        {
            var theoretical = (fact.OutputTheoreticalKgPerPiece, fact.OutputTheoreticalKgPerPieceSource) switch
            {
                (null, null) => null,
                ({ } kilogramsPerPiece, { } source) => new OutputTheoreticalKilogramsPerPiece(kilogramsPerPiece, source),
                _ => throw new ArgumentException("Teorik kg/adet ve kaynağı birlikte kaydedilir."),
            };
            if (fact.OutputPieceCount is not { } count)
            {
                throw new ArgumentException("Teorik kg/adet yalnız adetle birlikte kaydedilir.");
            }

            return new OutputPieces(new PieceCount(count), theoretical);
        }
        catch (ArgumentException exception)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı çıktının adet bilgisi geçerli değil: " + exception.Message);
        }
    }

    private static PieceCount? StoredPieceCount(int? value)
    {
        try
        {
            return value is { } count ? new PieceCount(count) : null;
        }
        catch (ArgumentException exception)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı çıktı düzeltmesinin adedi geçerli değil: " + exception.Message);
        }
    }

    private static PlanOutputLineReference? OutputLine(FactRow fact)
    {
        if (fact.OutputLineKind is not { } kind)
        {
            return fact.OutputLineSequence is null && fact.OutputLineId is null
                ? null
                : throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                    "Kayıtlı çıktının plan çıktı satırı referansı eksik.");
        }

        try
        {
            return PlanOutputLineReference.FromStored((PlanOutputLineKind)kind, fact.OutputLineSequence, fact.OutputLineId);
        }
        catch (ArgumentException exception)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı çıktının plan çıktı satırı referansı geçerli değil: " + exception.Message);
        }
    }

    /// <summary>
    /// F-009 D2 (URT-D30): each plan's output lines as the order sees them — its slit lines by 1-based position, then
    /// its cut lines by id, taken from the latest revision when the plan was revised (a plan is revised only as a
    /// draft, so every revision precedes its order) and from the plan as created otherwise. A plan with neither spec
    /// has no line; its outputs bind to their class line.
    /// </summary>
    private sealed record PlannedOutputs(IReadOnlyList<PlanOutputLineReference> Lines, PlannedSlittingV1? Slitting);

    /// <summary>URT-D124: which of these plans cut one narrower roll out of each parent roll.</summary>
    private async Task<HashSet<Guid>> ReadEdgeTrimPlansAsync(IReadOnlyCollection<Guid> planIds, CancellationToken cancellationToken) =>
        (await dbContext.PlanSlitLines.AsNoTracking()
            .Where(line => planIds.Contains(line.PlanId))
            .Select(line => new { line.PlanId, line.BandCount })
            .ToListAsync(cancellationToken))
        .GroupBy(line => line.PlanId)
        .Where(lines => SlittingSpec.IsEdgeTrimOf(lines.Count(), lines.First().BandCount))
        .Select(lines => lines.Key)
        .ToHashSet();

    private async Task<IReadOnlyDictionary<Guid, PlannedOutputs>> ReadPlanOutputLinesAsync(
        Guid[] planIds, CancellationToken cancellationToken)
    {
        var slitLines = await dbContext.PlanSlitLines.AsNoTracking()
            .Where(line => planIds.Contains(line.PlanId))
            .OrderBy(line => line.Sequence)
            .Select(line => new { line.PlanId, line.BandWidthMm, line.BandCount })
            .ToListAsync(cancellationToken);
        var createdCutLines = await dbContext.PlanCutLines.AsNoTracking()
            .Where(line => planIds.Contains(line.PlanId))
            .Select(line => new { line.PlanId, line.LineId, line.Ordinal })
            .ToListAsync(cancellationToken);
        var revisions = await dbContext.PlanRevisions.AsNoTracking()
            .Where(revision => planIds.Contains(revision.PlanId))
            .Select(revision => new { revision.PlanId, revision.RevisionNo })
            .ToListAsync(cancellationToken);
        var revisionCutLines = await dbContext.PlanRevisionCutLines.AsNoTracking()
            .Where(line => planIds.Contains(line.PlanId))
            .Select(line => new { line.PlanId, line.RevisionNo, line.LineId, line.Ordinal })
            .ToListAsync(cancellationToken);

        // URT-D124: the parent widths matter only where the plan names band widths; a later revision's capture wins.
        var slitPlanIds = slitLines.Select(line => line.PlanId).Distinct().ToArray();
        var widths = slitPlanIds.Length == 0
            ? []
            : (await dbContext.PlanInputs.AsNoTracking()
                .Where(input => slitPlanIds.Contains(input.PlanId) && input.TechnicalWidthMm != null)
                .Select(input => new { input.PlanId, RevisionNo = 0, input.ParentRollId, input.TechnicalWidthMm })
                .ToListAsync(cancellationToken))
            .Concat(await dbContext.PlanRevisionInputs.AsNoTracking()
                .Where(input => slitPlanIds.Contains(input.PlanId) && input.TechnicalWidthMm != null)
                .Select(input => new { input.PlanId, input.RevisionNo, input.ParentRollId, input.TechnicalWidthMm })
                .ToListAsync(cancellationToken))
            .ToList();

        var result = new Dictionary<Guid, PlannedOutputs>();
        foreach (var planId in planIds)
        {
            var lines = new List<PlanOutputLineReference>();
            var slits = slitLines.Where(line => line.PlanId == planId)
                .Select(line => new SlitLine(line.BandWidthMm, line.BandCount)).ToList();
            lines.AddRange(Enumerable.Range(1, slits.Count).Select(PlanOutputLineReference.ForSlitLine));
            var latestRevision = revisions.Where(revision => revision.PlanId == planId)
                .Select(revision => (int?)revision.RevisionNo)
                .Max();
            var cutLineIds = latestRevision is { } revisionNo
                ? revisionCutLines.Where(line => line.PlanId == planId && line.RevisionNo == revisionNo)
                    .OrderBy(line => line.Ordinal).Select(line => line.LineId)
                : createdCutLines.Where(line => line.PlanId == planId)
                    .OrderBy(line => line.Ordinal).Select(line => line.LineId);
            lines.AddRange(cutLineIds.Select(PlanOutputLineReference.ForCutLine));
            result[planId] = new PlannedOutputs(lines.AsReadOnly(), slits.Count == 0
                ? null
                : new PlannedSlittingV1(slits, widths.Where(width => width.PlanId == planId)
                    .GroupBy(width => width.ParentRollId)
                    .ToDictionary(group => group.Key, group => group.MaxBy(width => width.RevisionNo)!.TechnicalWidthMm!.Value)));
        }

        return result;
    }

    private static (ClosureTolerancePolicySnapshotV1? Policy, ClosureExceptionApprovalV1? Approval)
        RestoreClosureDecision(OrderClosureDecisionRow? row)
    {
        if (row is null)
        {
            return (null, null);
        }

        try
        {
            if (!decimal.TryParse(row.MaximumFirePercent, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var maximumFirePercent))
            {
                throw new ArgumentException("Kayıtlı tolerans yüzdesi decimal değildir.");
            }

            decimal? massBalance = null;
            if (row.MassBalanceDifferenceTolerancePercent is { } massBalanceText)
            {
                if (!decimal.TryParse(massBalanceText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                        out var parsed))
                {
                    throw new ArgumentException("Kayıtlı kütle dengesi yüzdesi decimal değildir.");
                }

                massBalance = parsed;
            }

            var policy = new ClosureTolerancePolicySnapshotV1(
                row.CompanyId, row.PolicyId, row.PolicyVersion, (ManufacturingProcess)row.Process,
                maximumFirePercent, row.IsActive, row.EffectiveFrom, row.EffectiveThrough, row.SelectedForDate,
                massBalance, row.PolicySource ?? ClosureTolerancePolicySnapshotV1.SettingsSource, row.PolicyWorkCenterId);
            var approval = row.ApprovedByUserId is not Guid approvedBy
                ? null
                : ClosureExceptionApprovalV1.Create(
                    row.CompanyId, row.OrderId, approvedBy, row.ApprovalReason!,
                    row.ApprovalOrderVersion ?? 0, row.ApprovalPolicyId ?? Guid.Empty,
                    row.ApprovalPolicyVersion ?? -1, row.ApprovedAtUtc ?? default);
            return (policy, approval);
        }
        catch (ArgumentException)
        {
            throw new ManufacturingRuleException(
                ManufacturingRuleCodes.StoredRecordInvalid, "Kayıtlı kapanış kararı geçersiz.");
        }
    }

    /// <summary>
    /// A plan has a slitting spec exactly when it has slit lines; a winding target without lines is a
    /// stored record the domain cannot have produced, and is refused, not repaired.
    /// </summary>
    private static SlittingSpec? Spec(IReadOnlyList<PlanSlitLineRow> lines, decimal? windingTargetKg,
        decimal? netUsableWidthMm)
    {
        if (lines.Count == 0)
        {
            return windingTargetKg is null && netUsableWidthMm is null
                ? null
                : throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                    "Kayıtlı sarım hedefi ya da net en dilme satırı olmadan var olamaz.");
        }

        return new SlittingSpec(lines.Select(line => new SlitLine(line.BandWidthMm, line.BandCount)),
            windingTargetKg is { } target ? new Kilograms(target) : null, netUsableWidthMm);
    }

    private static CutToLengthSpec? CutSpec(IReadOnlyList<PlanCutLineRow> lines) => lines.Count == 0
        ? null
        : new CutToLengthSpec(lines.Select(line =>
            new CutToLengthLine(line.LineId, line.Sequence, line.LengthMm, line.Count)));

    private static CutToLengthSpec? CutRevisionSpec(IEnumerable<PlanRevisionCutLineRow> lines)
    {
        var materialized = lines.ToArray();
        return materialized.Length == 0
            ? null
            : new CutToLengthSpec(materialized.Select(line =>
                new CutToLengthLine(line.LineId, line.Sequence, line.LengthMm, line.Count)));
    }

    private static ProductionTarget? Target(int? basis, decimal? kilograms) =>
        basis is null && kilograms is null
            ? null
            : new ProductionTarget((TargetBasis)(basis ?? 0), new Kilograms(kilograms ?? 0m));

    private static CostResult Cost(int? status) => (CostStatus?)status switch
    {
        CostStatus.NotCalculated => CostResult.NotCalculated,
        CostStatus.WaitingPolicy => CostResult.WaitingPolicy,
        // A known cost cannot be built in this slice; a stored one is not what the domain wrote.
        _ => throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
            "Kayıtlı çıktının maliyet durumu bu dilimde üretilemez."),
    };

    /// <summary>
    /// The canonical content of a plan: company, work center, process, target and inputs in their
    /// order; masses normalised so 5.00 kg and 5 kg are one content.
    /// </summary>
    internal static string PlanHash(ProductionPlan plan)
    {
        var builder = new StringBuilder("manufacturing.plan.v1|");
        builder.Append(plan.CompanyId.ToString("D")).Append('|')
            .Append(plan.WorkCenterId.ToString("D")).Append('|')
            .Append((int)plan.Process).Append('|')
            .Append(plan.Target is null ? "-" : $"{(int)plan.Target.Basis}:{Canonical(plan.Target.Mass.Value)}").Append('|');
        foreach (var input in plan.Inputs)
        {
            builder.Append(input.ParentRollId.ToString("D")).Append(':').Append(Canonical(input.PlannedMass.Value));
            if (input.ExpectedLabelVersion is { } expectedLabelVersion)
            {
                builder.Append('@').Append(expectedLabelVersion.ToString(CultureInfo.InvariantCulture));
            }

            if (input.TechnicalSnapshot is { } technical)
            {
                // A versioned extension: legacy inputs append nothing, preserving their exact historical hash bytes.
                builder.Append("#technical.v1|");
                AppendToken(builder, technical.ProductId.ToString("D"));
                AppendToken(builder, technical.ProductVersion);
                AppendToken(builder, technical.FamilyId.ToString("D"));
                AppendToken(builder, technical.FamilyCode);
                AppendToken(builder, technical.FamilySourceRevision);
                AppendToken(builder, technical.TemplateId.ToString("D"));
                AppendToken(builder, technical.TemplateVersion);
                AppendToken(builder, technical.TemplateCode);
                AppendToken(builder, technical.TemplateSourceRevision);
                AppendToken(builder, technical.KilogramUnitCompanyId.ToString("D"));
                AppendToken(builder, technical.KilogramUnitId.ToString("D"));
                AppendToken(builder, technical.KilogramUnitCode);
                AppendToken(builder, technical.KilogramProfileId.ToString("D"));
                AppendToken(builder, technical.KilogramProfileVersion);
                AppendToken(builder, technical.EffectiveOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                AppendToken(builder, Canonical(technical.ThicknessMm));
                AppendToken(builder, Canonical(technical.WidthMm));
            }

            if (input.CommercialContext is { } commercial)
            {
                // A versioned extension: legacy/company-owned inputs append nothing, preserving their exact hashes.
                builder.Append("#commercial.v1|");
                AppendToken(builder, commercial.PartyId.ToString("D"));
                AppendToken(builder, commercial.CompanyPartyAccountId.ToString("D"));
                AppendToken(builder, commercial.PartyVersion);
                AppendToken(builder, commercial.AccountVersion);
            }

            builder.Append(';');
        }

        // MFG-6: only a plan WITH a slitting spec extends the canonical content, so every plan stored before
        // it keeps its hash (and its replay identity) unchanged.
        if (plan.Spec is { } spec)
        {
            builder.Append("|slitting.v1|")
                .Append(spec.WindingTargetKg is { } winding ? Canonical(winding.Value) : "-").Append('|');
            foreach (var line in spec.Lines)
            {
                builder.Append(Canonical(line.BandWidthMm)).Append('x')
                    .Append(line.Count.ToString(CultureInfo.InvariantCulture)).Append(';');
            }

            // U2-a: only a spec WITH a net usable width extends the bytes, so every spec stored before keeps its hash.
            if (spec.NetUsableWidthMm is { } netWidth)
            {
                builder.Append("|net-width.v1|").Append(Canonical(netWidth));
            }
        }


        // Only plans carrying cut lines extend the historical hash bytes. Explicit sequence and list order are content.
        if (plan.CutToLengthSpec is { } cutSpec)
        {
            builder.Append("|cut-to-length.v1|");
            foreach (var line in cutSpec.Lines)
            {
                builder.Append(line.LineId.ToString("D")).Append(':')
                    .Append(line.Sequence.ToString(CultureInfo.InvariantCulture)).Append(':')
                    .Append(Canonical(line.LengthMm)).Append('x')
                    .Append(line.Count.ToString(CultureInfo.InvariantCulture)).Append(';');
            }
        }

        // U2-a (URT-D9): only a plan WITH a plan-entered line speed extends the historical hash bytes.
        if (plan.LineSpeedMetresPerMinute is { } lineSpeed)
        {
            builder.Append("|line-speed.v1|").Append(Canonical(lineSpeed));
        }

        // U2-b1: only a plan WITH a process spec extends the historical hash bytes.
        if (plan.ProcessSpec is { } processSpec)
        {
            builder.Append("|process-spec.v1|")
                .Append(processSpec.PackageCount?.ToString(CultureInfo.InvariantCulture)).Append(';')
                .Append(processSpec.PiecesPerPackage?.ToString(CultureInfo.InvariantCulture)).Append(';')
                .Append(processSpec.PieceLengthMm is { } pieceLength ? Canonical(pieceLength) : null).Append(';')
                .Append(processSpec.UnitKg is { } unitKg ? Canonical(unitKg) : null).Append(';')
                .Append(processSpec.PerimeterMm is { } perimeter ? Canonical(perimeter) : null).Append(';')
                .Append(processSpec.TargetThicknessMm is { } thickness ? Canonical(thickness) : null).Append(';')
                .Append(processSpec.PaintDescription is { } paint ? Convert.ToBase64String(Encoding.UTF8.GetBytes(paint)) : null)
                .Append(';')
                .Append(processSpec.PaintColorCode is { } color ? Convert.ToBase64String(Encoding.UTF8.GetBytes(color)) : null);
        }

        if (plan.ProcessSpec?.PaintSelection is { } paintSelection)
            builder.Append("|paint-selection.v1|").Append(JsonSerializer.Serialize(paintSelection, Json));

        return Hash(builder.ToString());
    }

    /// <summary>
    /// The canonical content of a fact: kind, order, parent roll, normalised mass, the instant in
    /// UTC and, for an output, its class. F-009 D2: an output bound to a plan output line appends the line; a fact
    /// without a line keeps exactly the content (and so the stored hash and its replay) it had before D2.
    /// </summary>
    internal static string FactHash(FactKind kind, Guid orderId, Guid parentRollId, Kilograms mass, DateTimeOffset occurredAt,
        OutputClass? outputClass, PlanOutputLineReference? outputLine = null, OutputPieces? pieces = null, decimal? widthMm = null)
    {
        var parts = new List<string>
        {
            "manufacturing.fact.v1",
            ((int)kind).ToString(CultureInfo.InvariantCulture),
            orderId.ToString("D"),
            parentRollId.ToString("D"),
            Canonical(mass.Value),
            occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            outputClass is null ? "-" : ((int)outputClass.Value).ToString(CultureInfo.InvariantCulture),
        };
        if (outputLine is not null)
        {
            parts.Add("line");
            parts.Add(((int)outputLine.Kind).ToString(CultureInfo.InvariantCulture));
            parts.Add(outputLine.SlitLineSequence is { } sequence ? sequence.ToString(CultureInfo.InvariantCulture) : "-");
            parts.Add(outputLine.CutLineId is { } lineId ? lineId.ToString("D") : "-");
        }

        // AK-7: an uncounted output keeps the hash it had before pieces existed.
        if (pieces is not null)
        {
            parts.Add("pieces");
            parts.Add(pieces.Count.Value.ToString(CultureInfo.InvariantCulture));
            parts.Add(pieces.Theoretical is { } figure ? Canonical(figure.KilogramsPerPiece) : "-");
            parts.Add(pieces.Theoretical?.SourceVersion ?? "-");
        }

        // URT-D124: an output nobody measured keeps the hash it had before widths existed.
        if (widthMm is { } width)
        {
            parts.Add("width");
            parts.Add(Canonical(width));
        }

        return Hash(string.Join('|', parts));
    }

    /// <summary>
    /// F-009 D2: the canonical content of an output reversal: order, reversed output, normalised mass, the instant in
    /// UTC and the trimmed reason (length-prefixed, so no reason text can shift another field).
    /// </summary>
    internal static string OutputReversalHash(Guid orderId, Guid outputId, Kilograms mass, DateTimeOffset reversedAt,
        string reason, PieceCount? pieces = null)
    {
        var builder = new StringBuilder();
        AppendToken(builder, "manufacturing.output-reversal.v1");
        AppendToken(builder, orderId.ToString("D"));
        AppendToken(builder, outputId.ToString("D"));
        AppendToken(builder, Canonical(mass.Value));
        AppendToken(builder, reversedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        AppendToken(builder, reason.Trim());
        // AK-7: a reversal of an uncounted output keeps the hash it had before pieces existed.
        if (pieces is { } count)
        {
            AppendToken(builder, "pieces");
            AppendToken(builder, count.Value.ToString(CultureInfo.InvariantCulture));
        }

        return Hash(builder.ToString());
    }

    private static string Canonical(decimal value) =>
        (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    private static void AppendToken(StringBuilder builder, string value) =>
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('|');

    private static void CaptureTechnicalSnapshot(IPlanTechnicalSnapshotRow row,
        PlanTechnicalParameterSnapshotV1? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        row.TechnicalProductId = snapshot.ProductId;
        row.TechnicalProductVersion = snapshot.ProductVersion;
        row.TechnicalFamilyId = snapshot.FamilyId;
        row.TechnicalFamilyCode = snapshot.FamilyCode;
        row.TechnicalFamilySourceRevision = snapshot.FamilySourceRevision;
        row.TechnicalTemplateId = snapshot.TemplateId;
        row.TechnicalTemplateVersion = snapshot.TemplateVersion;
        row.TechnicalTemplateCode = snapshot.TemplateCode;
        row.TechnicalTemplateSourceRevision = snapshot.TemplateSourceRevision;
        row.TechnicalKilogramUnitCompanyId = snapshot.KilogramUnitCompanyId;
        row.TechnicalKilogramUnitId = snapshot.KilogramUnitId;
        row.TechnicalKilogramUnitCode = snapshot.KilogramUnitCode;
        row.TechnicalKilogramProfileId = snapshot.KilogramProfileId;
        row.TechnicalKilogramProfileVersion = snapshot.KilogramProfileVersion;
        row.TechnicalEffectiveOn = snapshot.EffectiveOn;
        row.TechnicalThicknessMm = snapshot.ThicknessMm;
        row.TechnicalWidthMm = snapshot.WidthMm;
        row.TechnicalLengthMm = snapshot.LengthMm;
    }

    private static PlanTechnicalParameterSnapshotV1? RestoreTechnicalSnapshot(IPlanTechnicalSnapshotRow row)
    {
        var values = new object?[]
        {
            row.TechnicalProductId, row.TechnicalProductVersion, row.TechnicalFamilyId, row.TechnicalFamilyCode,
            row.TechnicalFamilySourceRevision, row.TechnicalTemplateId, row.TechnicalTemplateVersion,
            row.TechnicalTemplateCode, row.TechnicalTemplateSourceRevision, row.TechnicalKilogramUnitCompanyId,
            row.TechnicalKilogramUnitId, row.TechnicalKilogramUnitCode, row.TechnicalKilogramProfileId,
            row.TechnicalKilogramProfileVersion, row.TechnicalEffectiveOn, row.TechnicalThicknessMm,
            row.TechnicalWidthMm,
        };
        if (values.All(value => value is null) && row.TechnicalLengthMm is null)
        {
            return null;
        }

        if (values.Any(value => value is null))
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı plan girdisinin teknik snapshot'ı eksik.");
        }

        try
        {
            return new PlanTechnicalParameterSnapshotV1(
                row.TechnicalProductId!.Value,
                row.TechnicalProductVersion!,
                row.TechnicalFamilyId!.Value,
                row.TechnicalFamilyCode!,
                row.TechnicalFamilySourceRevision!,
                row.TechnicalTemplateId!.Value,
                row.TechnicalTemplateVersion!,
                row.TechnicalTemplateCode!,
                row.TechnicalTemplateSourceRevision!,
                row.TechnicalKilogramUnitCompanyId!.Value,
                row.TechnicalKilogramUnitId!.Value,
                row.TechnicalKilogramUnitCode!,
                row.TechnicalKilogramProfileId!.Value,
                row.TechnicalKilogramProfileVersion!,
                row.TechnicalEffectiveOn!.Value,
                row.TechnicalThicknessMm!.Value,
                row.TechnicalWidthMm!.Value,
                row.TechnicalLengthMm);
        }
        catch (ArgumentException exception)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                $"Kayıtlı plan girdisinin teknik snapshot'ı geçersiz ({exception.ParamName}).");
        }
    }

    private static void CaptureCommercialContext(IPlanCommercialContextRow row,
        PlanCommercialContextSnapshotV1? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        row.CommercialPartyId = snapshot.PartyId;
        row.CommercialCompanyPartyAccountId = snapshot.CompanyPartyAccountId;
        row.CommercialPartyVersion = snapshot.PartyVersion;
        row.CommercialAccountVersion = snapshot.AccountVersion;
    }

    private static PlanCommercialContextSnapshotV1? RestoreCommercialContext(IPlanCommercialContextRow row)
    {
        var values = new object?[]
        {
            row.CommercialPartyId,
            row.CommercialCompanyPartyAccountId,
            row.CommercialPartyVersion,
            row.CommercialAccountVersion,
        };
        if (values.All(value => value is null))
        {
            return null;
        }

        if (values.Any(value => value is null))
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı üretim girdisinin ticari bağlamı eksik.");
        }

        try
        {
            return new PlanCommercialContextSnapshotV1(
                row.CommercialPartyId!.Value,
                row.CommercialCompanyPartyAccountId!.Value,
                row.CommercialPartyVersion!,
                row.CommercialAccountVersion!);
        }
        catch (ArgumentException exception)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                $"Kayıtlı üretim girdisinin ticari bağlamı geçersiz ({exception.ParamName}).");
        }
    }

    private static string Hash(string canonical) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

    /// <summary>
    /// The approval's after-state: the plan audit as before and, when a parameter profile was captured (U1-b), the
    /// profile identity, source, window and values beside it.
    /// </summary>
    private static string ApprovalAudit(ProductionPlan plan, PlanParameterSnapshotV1? snapshot) => snapshot is null
        ? PlanAudit(plan)
        : JsonSerializer.Serialize(new
        {
            plan = JsonSerializer.Deserialize<JsonElement>(PlanAudit(plan)),
            parameterProfile = new
            {
                snapshot.ProfileId,
                snapshot.ProfileVersion,
                snapshot.Source,
                snapshot.WorkCenterId,
                snapshot.EffectiveFrom,
                snapshot.EffectiveThrough,
                snapshot.SelectedForDate,
                values = snapshot.Values.Select(value => new { value.Key, value.Unit, value.Number, value.Choice, value.Source }),
            },
        }, Json);

    /// <summary>
    /// The plan's audit state. Üretim U2-a: a plan that carries a plan-entered value (net usable width, line speed), a
    /// rejection or a cancellation adds them beside the earlier shape; every other plan keeps that shape exactly.
    /// </summary>
    private static string PlanAudit(ProductionPlan plan)
    {
        var core = PlanAuditCore(plan);
        if (plan.Spec?.NetUsableWidthMm is null && plan.LineSpeedMetresPerMinute is null && plan.Rejections.Count == 0
            && plan.Cancellation is null && plan.Status != PlanStatus.Cancelled && plan.ProcessSpec is null)
        {
            return core;
        }

        var extended = JsonSerializer.Serialize(new
        {
            plan = JsonSerializer.Deserialize<JsonElement>(core),
            status = plan.Status.ToString(),
            netUsableWidthMm = plan.Spec?.NetUsableWidthMm,
            lineSpeedMetresPerMinute = plan.LineSpeedMetresPerMinute,
            rejections = plan.Rejections.Select(rejection => new
            {
                rejection.Number,
                rejection.Reason,
                rejection.RejectedByUserId,
                rejection.RejectedAtUtc,
                rejection.PlanVersion,
            }),
            cancellation = plan.Cancellation,
        }, Json);
        if (plan.ProcessSpec is not { } processSpec)
        {
            return extended;
        }

        // U2-b1: a plan with a process spec adds it beside the U2-a shape.
        var node = JsonNode.Parse(extended)!.AsObject();
        node["processSpec"] = JsonSerializer.SerializeToNode(processSpec, Json);
        return node.ToJsonString();
    }

    private static string PlanAuditCore(ProductionPlan plan) => plan.Spec is { } spec
        // MFG-6: a plan with a slitting spec carries it in its audit; a plan without one keeps the MFG-5 shape.
        ? JsonSerializer.Serialize(new
        {
            plan.Id,
            plan.WorkCenterId,
            process = plan.Process.ToString(),
            status = plan.Status.ToString(),
            target = plan.Target is null ? null : new { basis = plan.Target.Basis.ToString(), kg = plan.Target.Mass.Value },
            inputs = plan.Inputs.Select(input => new
            {
                input.ParentRollId,
                kg = input.PlannedMass.Value,
                input.ExpectedLabelVersion,
                technical = input.TechnicalSnapshot,
                commercial = input.CommercialContext,
            }),
            slitting = new
            {
                lines = spec.Lines.Select(line => new { bandWidthMm = line.BandWidthMm, count = line.Count }),
                windingTargetKg = spec.WindingTargetKg?.Value,
            },
            plan.ApprovedByUserId,
            plan.ApprovedAtUtc,
        }, Json)
        : plan.CutToLengthSpec is { } cutSpec
        ? JsonSerializer.Serialize(new
        {
            plan.Id,
            plan.WorkCenterId,
            process = plan.Process.ToString(),
            status = plan.Status.ToString(),
            target = plan.Target is null ? null : new { basis = plan.Target.Basis.ToString(), kg = plan.Target.Mass.Value },
            inputs = plan.Inputs.Select(input => new
            {
                input.ParentRollId,
                kg = input.PlannedMass.Value,
                input.ExpectedLabelVersion,
                technical = input.TechnicalSnapshot,
                commercial = input.CommercialContext,
            }),
            cutToLength = new
            {
                lines = cutSpec.Lines.Select(line => new
                    { line.LineId, line.Sequence, line.LengthMm, line.Count }),
            },
            plan.ApprovedByUserId,
            plan.ApprovedAtUtc,
        }, Json)
        : JsonSerializer.Serialize(new
    {
        plan.Id,
        plan.WorkCenterId,
        process = plan.Process.ToString(),
        status = plan.Status.ToString(),
        target = plan.Target is null ? null : new { basis = plan.Target.Basis.ToString(), kg = plan.Target.Mass.Value },
        inputs = plan.Inputs.Select(input => new
        {
            input.ParentRollId,
            kg = input.PlannedMass.Value,
            input.ExpectedLabelVersion,
            technical = input.TechnicalSnapshot,
            commercial = input.CommercialContext,
        }),
        plan.ApprovedByUserId,
        plan.ApprovedAtUtc,
    }, Json);

    private Task SaveAsync(CancellationToken cancellationToken) => SaveWithManualQueuesAsync(cancellationToken);

    private async Task PersistChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw Refused(ManufacturingStoreCodes.ConcurrentChange,
                "Aynı plan ya da emir başka bir yazmayla değişti; hiçbir şey kaydedilmedi.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException sql)
        {
            // A unique key lost to another writer, or a plan naming a work center that is not this
            // company's (the composite foreign key, 547). Anything else stays the database's error.
            // U2-a (URT-D1): the unique (company, plan) order index lost to another writer is the plan's own rule.
            if (sql.Number is 2601 or 2627
                && sql.Message.Contains("IX_Orders_CompanyId_PlanId", StringComparison.Ordinal))
            {
                throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanOrderExists,
                    "Onaylı plan emrini zaten açtı; bir plandan tek emir açılır.");
            }

            // URT-S13: the unique (company, year, month) scrap price index lost to another writer is the month's own rule.
            if (sql.Number is 2601 or 2627
                && sql.Message.Contains(ManufacturingDbContext.MonthlyScrapPriceVersionIndex, StringComparison.Ordinal))
            {
                throw new ManufacturingRuleException(ManufacturingRuleCodes.ScrapPriceAlreadyRecorded,
                    "Bu ayın hurda fiyatı zaten girildi; girilmiş ay değiştirilmez.");
            }

            // URT-S21 (URT-D62): an output label code another writer took first is the code's own conflict; it is never
            // renamed. A generated number another writer took first stays the concurrent change below (read and retry).
            if (sql.Number is 2601 or 2627
                && sql.Message.Contains(ManufacturingDbContext.OutputLabelCodeCodeIndex, StringComparison.Ordinal))
            {
                throw Refused(ManufacturingStoreCodes.OutputLabelCodeConflict,
                    "Bu çıktı etiket kodu şirkette başka bir çıktıya verildi; hiçbir şey kaydedilmedi.", exception);
            }

            var code = sql.Number switch
            {
                1205 or 1222 or 2601 or 2627 => ManufacturingStoreCodes.ConcurrentChange,
                547 when sql.Message.Contains("FK_Plans_WorkCenters_CompanyId_WorkCenterId", StringComparison.Ordinal)
                    || sql.Message.Contains("FK_PlanRevisions_WorkCenters_CompanyId_WorkCenterId", StringComparison.Ordinal)
                    => ManufacturingStoreCodes.WorkCenterNotFound,
                _ => null,
            };
            if (code is null)
            {
                throw;
            }

            throw Refused(code, code == ManufacturingStoreCodes.WorkCenterNotFound
                ? "Plan bu şirketin bir iş merkezine bağlı değil; hiçbir şey kaydedilmedi."
                : "Kalıcı tekillik kuralı başka bir yazmanın lehine sonuçlandı; hiçbir şey kaydedilmedi.", exception);
        }
    }

    private void Audit(ManufacturingCommandMetadata metadata, Guid companyId, string entityType, Guid entityId,
        string eventType, string operation, long? versionBefore, long? versionAfter, string before, string after,
        string reason)
    {
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            eventType,
            entityType,
            entityId.ToString("D"),
            operation,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            metadata.ActorId,
            metadata.PermissionCode,
            metadata.RoleCodes,
            before,
            after,
            reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));
    }

    private void RequireCompany(Guid companyId)
    {
        if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            throw Refused(ManufacturingStoreCodes.CompanyContextMismatch, "Kayıt aktif şirket bağlamının şirketine ait değil.");
        }
    }

    private Guid RequireResolvedCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw Refused(ManufacturingStoreCodes.CompanyContextMismatch, "Aktif şirket bağlamı olmadan üretim kaydı okunmaz.");
        }

        return companyContext.CompanyId;
    }

    private static void RequireMetadata(ManufacturingCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(metadata.ActorId) || string.IsNullOrWhiteSpace(metadata.PermissionCode)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel) || metadata.RoleCodes is null)
        {
            throw new ArgumentException("Üretim yazması aktör, izin, correlation, idempotency ve kanal bilgisi ister.", nameof(metadata));
        }

        if (metadata.ActorId.Trim().Length > ActorMaximumLength || metadata.CorrelationId.Trim().Length > ActorMaximumLength)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Aktör ya da correlation değeri kayıt alanına sığmıyor.");
        }
    }

    private static void RequireFits(IEnumerable<Kilograms> masses)
    {
        // Not a production policy: the stored column is decimal(18,3). Kilograms already refuse a
        // fourth decimal (Ö2); a mass with more integer digits than the column holds is refused,
        // never cut by the database.
        if (masses.Any(mass => mass.Value >= Decimal18Scale3Limit))
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Kütle kayıt alanına sığmıyor; kesilmez, reddedilir.");
        }
    }

    /// <summary>A captured parameter value is stored as decimal(18,6); beyond the column it is refused, never cut.</summary>
    private static void RequireSnapshotFits(PlanParameterSnapshotV1? snapshot)
    {
        if (snapshot is not null && snapshot.Values.Any(value =>
                value.Number is { } number && (number >= Decimal18Scale6Limit || number <= -Decimal18Scale6Limit
                    || decimal.Round(number, 6) != number)))
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Parametre değeri kayıt sütununa sığmıyor.");
        }
    }

    /// <summary>U2-a: the plan-entered line speed is a decimal(18,6) value; beyond the column it is refused, never cut.</summary>
    private static void RequireLineSpeedFits(decimal? lineSpeed)
    {
        if (lineSpeed >= Decimal18Scale6Limit)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Hat hızı kayıt sütununa sığmıyor.");
        }
    }

    /// <summary>
    /// U2-b1: the process spec's measures are decimal(18,3) millimetres and a decimal(18,4) unit kg, its texts within their
    /// columns; beyond them it is refused, never cut. Each value is also captured at approval into a decimal(18,6)
    /// snapshot column, so the smaller of the two limits applies.
    /// </summary>
    private static void RequireProcessSpecFits(PlanProcessSpec? spec)
    {
        if (spec is null)
        {
            return;
        }

        // Decimal18Scale6Limit (10^12) is below both column limits.
        if (spec.PieceLengthMm >= Decimal18Scale6Limit || spec.PerimeterMm >= Decimal18Scale6Limit
            || spec.TargetThicknessMm >= Decimal18Scale6Limit || spec.UnitKg >= Decimal18Scale6Limit)
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit, "Süreç ayrıntısı değeri kayıt sütununa sığmıyor.");
        }
    }

    private static TRow WithProcessSpec<TRow>(TRow row, PlanProcessSpec? spec)
        where TRow : IPlanProcessSpecColumns
    {
        row.PackageCount = spec?.PackageCount;
        row.PiecesPerPackage = spec?.PiecesPerPackage;
        row.PieceLengthMm = spec?.PieceLengthMm;
        row.UnitKg = spec?.UnitKg;
        row.PerimeterMm = spec?.PerimeterMm;
        row.TargetThicknessMm = spec?.TargetThicknessMm;
        row.PaintDescription = spec?.PaintDescription;
        row.PaintColorCode = spec?.PaintColorCode;
        row.PaintSelectionJson = spec?.PaintSelection is { } selection ? JsonSerializer.Serialize(selection, Json) : null;
        return row;
    }

    /// <summary>U2-b1: the stored process spec, or null when no column is set; a stored value the rules refuse is invalid.</summary>
    private static PlanProcessSpec? RestoreProcessSpec(IPlanProcessSpecColumns row)
    {
        if (row.PackageCount is null && row.PiecesPerPackage is null && row.PieceLengthMm is null && row.UnitKg is null
            && row.PerimeterMm is null && row.TargetThicknessMm is null && row.PaintDescription is null
            && row.PaintColorCode is null && row.PaintSelectionJson is null)
        {
            return null;
        }

        try
        {
            return new PlanProcessSpec(row.PackageCount, row.PiecesPerPackage, row.PieceLengthMm, row.UnitKg,
                row.PerimeterMm, row.TargetThicknessMm, row.PaintDescription, row.PaintColorCode,
                row.PaintSelectionJson is { } paintJson ? JsonSerializer.Deserialize<PlanPaintSelectionV1>(paintJson, Json)
                    ?? throw new ArgumentException("Boya kaynak kanıtı okunamadı.") : null);
        }
        catch (Exception exception) when (exception is ArgumentException or JsonException)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.StoredRecordInvalid,
                "Kayıtlı süreç ayrıntısı planın kurallarını karşılamıyor.");
        }
    }

    private static void RequireTechnicalSnapshotFits(IEnumerable<PlannedInput> inputs)
    {
        // Persistence capacity, not a production tolerance: both immutable dimensions use
        // decimal(18,3). Refuse before any read or tracked mutation, and never truncate.
        if (inputs.Select(input => input.TechnicalSnapshot)
            .Where(snapshot => snapshot is not null)
            .Any(snapshot => snapshot!.ThicknessMm >= Decimal18Scale3Limit
                || snapshot.WidthMm >= Decimal18Scale3Limit))
        {
            throw Refused(ManufacturingStoreCodes.ValueDoesNotFit,
                "Teknik ölçü kayıt alanına sığmıyor; kesilmez, reddedilir.");
        }
    }

    private static ManufacturingStoreException Refused(string code, string message, Exception? inner = null) =>
        new ManufacturingStoreException(code, message, inner);

    /// <summary>
    /// The opaque order-list cursor, as Sales' draft cursor (#257): the last row's ordering key,
    /// bound to the company that read it and to this ordering. A malformed cursor, another company's
    /// or another ordering's is <see cref="ManufacturingStoreCodes.ListCursorInvalid"/> — never a
    /// silent restart at the first page.
    /// </summary>
    internal static class ListCursor
    {
        /// <summary>The order list's ordering, unchanged since MFG-ORD: every order cursor already issued stays valid.</summary>
        internal const string Ordering = "createdAtUtc desc, id desc";

        /// <summary>
        /// The plan list's ordering (MFG-PLAN-LIST). The same keys over another table, so it is named apart: a plan
        /// cursor is refused by the order list and an order cursor by the plan list, never read as the other's page.
        /// </summary>
        internal const string PlanOrdering = "plans: createdAtUtc desc, id desc";

        /// <summary>
        /// The closed-order list's ordering (URT-D42 (3) report): the stored close moment and id. Named apart like the
        /// plan list's, so an order-list or plan-list cursor is refused by it and its cursor by them.
        /// </summary>
        internal const string ClosedOrdering = "closed orders: closedAtUtc desc, id desc";

        public static string Encode(Guid companyId, DateTimeOffset createdAtUtc, Guid id) =>
            Encode(companyId, createdAtUtc, id, Ordering);

        public static string Encode(Guid companyId, DateTimeOffset createdAtUtc, Guid id, string ordering) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new Payload(companyId, ordering, createdAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), id), Json)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static (DateTimeOffset CreatedAtUtc, Guid Id) Decode(string cursor, Guid companyId) =>
            Decode(cursor, companyId, Ordering);

        public static (DateTimeOffset CreatedAtUtc, Guid Id) Decode(string cursor, Guid companyId, string ordering)
        {
            Payload? payload;
            try
            {
                var padded = cursor.Replace('-', '+').Replace('_', '/');
                padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
                payload = JsonSerializer.Deserialize<Payload>(Encoding.UTF8.GetString(Convert.FromBase64String(padded)), Json);
            }
            catch (Exception exception) when (exception is FormatException or JsonException or DecoderFallbackException)
            {
                throw Refused(ManufacturingStoreCodes.ListCursorInvalid, "Liste imleci çözülemedi.", exception);
            }

            if (payload is null || payload.Company != companyId
                || !string.Equals(payload.Ordering, ordering, StringComparison.Ordinal) || payload.Id == Guid.Empty
                || !DateTimeOffset.TryParseExact(payload.CreatedAtUtc, "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var createdAtUtc))
            {
                throw Refused(ManufacturingStoreCodes.ListCursorInvalid,
                    "Liste imleci bu şirketin ve bu sıralamanın imleci değil.");
            }

            return (createdAtUtc, payload.Id);
        }

        private sealed record Payload(Guid Company, string Ordering, string CreatedAtUtc, Guid Id);
    }
}

using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M3 (YOL-D64; #1189 7871442056, 7884088731): one switch per company × reconciliation group (cari, banka, kasa,
/// stok) and the automatic-stop setting on the shared K3 record path (permission
/// <see cref="SettingsTransitionPermissionsV1.StopManage"/> measured and re-measured, expected version, Idempotency-Key
/// replay, mandatory reason, one audit event per change, insert-only rows). Groups are independent: each has its own key,
/// version sequence and command name. The automatic stop is the only write without a person: while the setting is
/// recorded ON, a report dated the company's business day and read by a holder of the stop name records one "stopped"
/// version per DIFFERENT group as <see cref="ISettingsTransitionAutoStopV1.AutomaticActorId"/> with the evidence.
/// </summary>
internal sealed partial class SettingsCompanyPolicyAdministration : ISettingsTransitionControlAdministrationV1,
    ISettingsTransitionAutoStopV1
{
    private const string TransitionEntityType = "Settings.TransitionControl";

    private static readonly IReadOnlyDictionary<string, KeySpec> TransitionGroups = TransitionGroupsV1.All.ToDictionary(
        group => group,
        group =>
        {
            var slug = group.ToLowerInvariant();
            return new KeySpec(TransitionGroupsV1.Key(group)!, SettingsTransitionPermissionsV1.StopManage,
                $"settings.transition-group-{slug}.record.v1", "settings.transition-group.recorded.v1", TransitionEntityType,
                "Mutabakat grubu yazma durumu (açık/durduruldu) sürümü kaydedildi");
        },
        StringComparer.Ordinal);

    private static readonly KeySpec TransitionAutoStop = new(CompanyPolicyKeysV1.TransitionAutoStopOnDifference,
        SettingsTransitionPermissionsV1.StopManage, "settings.transition-auto-stop.record.v1",
        "settings.transition-auto-stop.recorded.v1", TransitionEntityType, "Otomatik durdurma ayarı sürümü kaydedildi");

    public async Task<TransitionControlViewV1> GetTransitionControlAsync(CancellationToken cancellationToken = default)
    {
        var (company, auto) = await ReadHistoryAsync(TransitionAutoStop, cancellationToken);
        var groups = new List<TransitionGroupViewV1>(TransitionGroupsV1.All.Count);
        foreach (var group in TransitionGroupsV1.All)
        {
            var (groupCompany, rows) = await ReadHistoryAsync(TransitionGroups[group], cancellationToken);
            if (groupCompany != company || rows.Any(row => row.BooleanValue is null))
                throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            var state = State(rows.FirstOrDefault());
            groups.Add(new TransitionGroupViewV1(group, state, state != TransitionGroupStateV1.Stopped,
                Text(rows.FirstOrDefault()?.Version ?? 0), TransitionVersions(rows)));
        }

        if (auto.Any(row => row.BooleanValue is null))
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
        return new TransitionControlViewV1(company, groups, auto.FirstOrDefault()?.BooleanValue == true,
            Text(auto.FirstOrDefault()?.Version ?? 0), TransitionVersions(auto));
    }

    public Task<CompanyPolicyCommandResultV1> RecordTransitionGroupAsync(string group, RecordTransitionGroupRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        if (group is null || !TransitionGroups.TryGetValue(group, out var spec))
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.RequestInvalid);
        // No record is "open": starting an unrecorded group is the value in force (a no-op, no version recorded).
        return request.Active is not { } active
            ? RecordAsync(spec, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid("\"Grubun yazma işlemleri açık\" seçimi (evet/hayır) zorunludur."), null, cancellationToken)
            : RecordAsync(spec, request.ExpectedVersion, request.Reason, metadata, null,
                new Change(new { Group = group, Active = active }, row => (row?.BooleanValue ?? true) == active, null,
                    row => row.BooleanValue = active,
                    row => new { Group = group, Active = active, PreviousActive = row?.BooleanValue }),
                cancellationToken);
    }

    public Task<CompanyPolicyCommandResultV1> RecordTransitionAutoStopAsync(RecordTransitionAutoStopRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        return request.Enabled is not { } enabled
            ? RecordAsync(TransitionAutoStop, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid("\"Otomatik durdurma açık\" seçimi (evet/hayır) zorunludur."), null, cancellationToken)
            : RecordAsync(TransitionAutoStop, request.ExpectedVersion, request.Reason, metadata, null,
                new Change(new { Enabled = enabled }, row => (row?.BooleanValue ?? false) == enabled, null,
                    row => row.BooleanValue = enabled, row => new { Enabled = enabled, PreviousEnabled = row?.BooleanValue }),
                cancellationToken);
    }

    public async Task<IReadOnlyList<string>> OnReconciliationDifferenceAsync(TransitionReconciliationDifferenceV1 difference,
        string correlationId, string? causationActorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(difference);
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || difference.CompanyId != companyContext.CompanyId)
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
        if (difference.DifferentGroups is not { Count: > 0 } different
            || different.Any(group => group is null || !TransitionGroups.ContainsKey(group))
            || string.IsNullOrWhiteSpace(difference.EvidenceSourceId)
            || string.IsNullOrWhiteSpace(difference.EvidenceSourceVersion) || string.IsNullOrWhiteSpace(correlationId))
            throw new ArgumentException("Otomatik durdurma için bilinen fark grubu ve kanıt zorunludur.", nameof(difference));
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        var companyId = difference.CompanyId;
        var stopped = new List<string>();
        try
        {
            var setting = await ReadAsync(() => CompanyPolicyReads.LatestAsync(database, TransitionAutoStop.Key, cancellationToken));
            if (setting is not null && setting.BooleanValue is null)
                throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            if (setting?.BooleanValue != true) return stopped;
            // Review P2-4 / B P2-2: only today's report (the company's business day) can stop today's writes; a past or
            // future report records nothing.
            if (difference.AsOf != SettingsBusinessDate.Today(timeProvider)) return stopped;
            // Review B (1), option (a): the automatic stop stays automatic (#1189 7871442056: "otomatik durdurma ayarı"), but
            // only a reader who may stop groups by hand triggers it; a reader without settings.transition-stop.manage
            // (company-wide, measured fresh) records nothing.
            if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)
                || !string.Equals(currentUser.UserId, causationActorId, StringComparison.Ordinal)
                || !currentUser.CanAccessCompany(companyId))
                return stopped;
            var scope = await revalidation.RevalidatePermissionScopeAsync(SettingsTransitionPermissionsV1.StopManage, companyId,
                cancellationToken);
            if (scope is not { IsGranted: true, IsCompanyWide: true }) return stopped;

            foreach (var group in TransitionGroupsV1.All.Where(group => different.Contains(group, StringComparer.Ordinal)))
            {
                if (await StopGroupAutomaticallyAsync(TransitionGroups[group], group, companyId, difference, correlationId,
                        causationActorId, cancellationToken))
                {
                    stopped.Add(group);
                }
            }

            return stopped;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException
            and not ArgumentException)
        {
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        }
        finally
        {
            auditWriter.DiscardPending();
            database.ChangeTracker.Clear();
        }
    }

    /// <summary>One group, one save (row + System audit); one retry covers a concurrent manual change of the same switch.</summary>
    private async Task<bool> StopGroupAutomaticallyAsync(KeySpec spec, string group, Guid companyId,
        TransitionReconciliationDifferenceV1 difference, string correlationId, string? causationActorId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var current = await ReadAsync(() => CompanyPolicyReads.LatestAsync(database, spec.Key, cancellationToken));
            if (current is not null && current.BooleanValue is null)
                throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            if (current?.BooleanValue == false) return false;

            var before = current?.Version ?? 0;
            var version = checked(before + 1);
            var reason = string.Create(CultureInfo.InvariantCulture,
                $"Otomatik durdurma: {difference.AsOf:yyyy-MM-dd} tarihli mizan ↔ alt defter mutabakatında {group} grubunda fark; kanıt {difference.EvidenceSourceId} {difference.EvidenceSourceVersion}.");
            var subject = string.Create(CultureInfo.InvariantCulture, $"{companyId:D}:{spec.Key}");
            database.CompanyPolicyVersions.Add(new CompanyPolicyVersionRow
            {
                CompanyId = companyId,
                PolicyKey = spec.Key,
                Version = version,
                BooleanValue = false,
                RecordedAtUtc = timeProvider.GetUtcNow(),
                RecordedBy = ISettingsTransitionAutoStopV1.AutomaticActorId,
                Reason = reason,
            });
            auditEvents.Enqueue(new AuditEventDraft(companyId, spec.RecordedEvent, TransitionEntityType, subject,
                "AutoStop", before == 0 ? null : before, version, AuditActorTypes.System,
                ISettingsTransitionAutoStopV1.AutomaticActorId, ISettingsTransitionAutoStopV1.AutomaticActorId, [], "{}",
                AfterJson(new
                {
                    CompanyId = companyId,
                    PolicyKey = spec.Key,
                    Version = version,
                    Change = new { Group = group, Active = false, PreviousActive = current?.BooleanValue },
                    difference.AsOf,
                    difference.EvidenceSourceId,
                    difference.EvidenceSourceVersion,
                    ObservedBy = causationActorId,
                }, reason),
                "Mutabakat grubu otomatik durdurma ayarıyla durduruldu; gerekçe ve kanıt kayıt içeriğindedir",
                ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null, SourceChannels.System, null, null,
                correlationId, null, string.Create(CultureInfo.InvariantCulture, $"transition-auto-stop:{companyId:D}:{spec.Key}:{version}")));

            var conflict = false;
            await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
            {
                await auditWriter!.WritePendingAsync(transaction.GetDbTransaction(), cancellationToken);
                // The version primary key is the only fence a concurrent switch change can hit; the loop re-reads.
                try { await database.SaveChangesAsync(cancellationToken); }
                catch (DbUpdateException) { conflict = true; }
                if (conflict) await transaction.RollbackAsync(CancellationToken.None);
                else await transaction.CommitAsync(cancellationToken);
            }

            auditWriter.DiscardPending();
            database.ChangeTracker.Clear();
            if (!conflict)
            {
                logger.LogWarning(
                    "Reconciliation group stopped automatically by a difference. CompanyId={CompanyId} Group={Group} Version={Version} CorrelationId={CorrelationId}",
                    companyId, group, version, correlationId);
                return true;
            }
        }

        throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
    }

    private static TransitionGroupStateV1 State(CompanyPolicyVersionRow? latest) => latest?.BooleanValue switch
    {
        null => TransitionGroupStateV1.NotRecorded,
        true => TransitionGroupStateV1.Active,
        false => TransitionGroupStateV1.Stopped,
    };

    private static TransitionSwitchVersionViewV1[] TransitionVersions(CompanyPolicyVersionRow[] rows) =>
        rows.Select(row => new TransitionSwitchVersionViewV1(Text(row.Version), row.BooleanValue!.Value, row.RecordedBy,
            row.RecordedAtUtc, row.Reason)).ToArray();
}

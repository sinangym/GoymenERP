using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// FNS-D298: the first setup and the recovery of the approval duties. One person starts it, another independent one approves it; until
/// then nothing is in force from it. Both are closed for good once a permanent version whose general duty's person can act exists.
/// </summary>
internal sealed partial class SettingsExchangeRateAdministration
{
    private const string StartDutiesSetupCommandName = "settings.exchange-rate.approval-duties-setup-start.v1";
    private const string DecideDutiesSetupCommandName = "settings.exchange-rate.approval-duties-setup-decide.v1";
    private const string DutiesSetupEntityType = "Settings.ExchangeRateDutiesSetup";
    private const string DutiesSetupSubject = "approval-duties-setup";

    public async Task<ExchangeRateDutiesSetupViewV1> ReadDutiesSetupAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        var (mayStart, mayDecide) = await RequireSetupReaderAsync(companyId, cancellationToken);
        var duties = await ReadDutiesAsync(cancellationToken);
        var openKind = await OpenSetupKindAsync(companyId, duties, cancellationToken);
        var pending = await WaitingSetupAsync(null, cancellationToken);
        var people = pending is null || personDirectory is null ? [] : await personDirectory.NamesAsync(companyId, currentUser.UserId!,
            [.. new[] { pending.FinanceApproverUserId, pending.GeneralApproverUserId, pending.SecondManagerUserId }
                .Concat(Guid.TryParse(pending.StartedBy, out var starter) ? [starter] : []).Distinct()], cancellationToken);
        await RequireStillAsync(mayStart ? SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart
            : SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove, companyId, cancellationToken);
        return new ExchangeRateDutiesSetupViewV1(companyId, Text(duties.Latest?.Version ?? 0), openKind, pending is null ? null : SetupView(pending),
            mayStart && openKind is not null && pending is null,
            mayDecide && pending is not null && pending.Kind == openKind && pending.BaseVersion == (duties.Latest?.Version ?? 0)
                && MayApprove(currentUser.UserId, pending),
            mayDecide && pending is not null, people);
    }

    public async Task<SalesDiscountLimitPersonListV1> SearchDutiesSetupPeopleAsync(string? query, int? limit,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        var (mayStart, _) = await RequireSetupReaderAsync(companyId, cancellationToken);
        return await SearchPeopleAsync(mayStart ? SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart
            : SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove, companyId, query, limit, cancellationToken);
    }

    public async Task<ExchangeRateCommandResultV1> StartDutiesSetupAsync(StartExchangeRateDutiesSetupRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart;
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(permission, companyId, cancellationToken);
        if (!TryParseVersion(request.ExpectedVersion, out var expectedVersion)
            || request.FinanceApproverUserId is not { } finance || finance == Guid.Empty
            || request.GeneralApproverUserId is not { } general || general == Guid.Empty
            || request.SecondManagerUserId is not { } second || second == Guid.Empty)
        {
            return Unstored(Invalid("Beklenen sürüm ile Finans Müdürü, Genel Müdür ve haber verilecek ikinci yönetici görevlerinin kişileri zorunludur."),
                metadata);
        }

        if (ReasonRefusal(request.Reason, out var reason) is { } reasonRefusal)
        {
            return Unstored(reasonRefusal, metadata);
        }

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            ExpectedVersion = expectedVersion, Finance = finance, General = general, Second = second, Reason = reason,
        });
        if (await FindExecutionAsync(StartDutiesSetupCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("start-duties-setup", metadata, DutiesSetupSubject, Replay(existing, requestHash, metadata));
        }

        var duties = await ReadDutiesAsync(cancellationToken);
        var openKind = await OpenSetupKindAsync(companyId, duties, cancellationToken);
        var refusal = (duties.Latest?.Version ?? 0) != expectedVersion ? DutiesConflict()
            : openKind is null ? SetupNotOpen()
            : await WaitingSetupAsync(null, cancellationToken) is not null ? Problem(409, ExchangeRateProblemCodesV1.DutiesSetupPending,
                "Karar bekleyen bir kurulum var.", "Önce bekleyen kurulum onaylanmalı veya reddedilmelidir.")
            : !ExchangeRateDutiesSetupRuleV1.MayStart(metadata.ActorId, finance, general) ? Problem(422,
                ExchangeRateProblemCodesV1.DutiesSelfAppointment, "Kendinize onay görevi veremezsiniz.",
                "Kurulumu başlatan kişi kendisini Finans Müdürü veya Genel Müdür görevine yazamaz.")
            : await PeopleRefusalAsync(companyId, metadata.ActorId, [finance, general, second], cancellationToken);
        if (refusal is not null)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("start-duties-setup", metadata, DutiesSetupSubject,
                await StoreRefusalAsync(StartDutiesSetupCommandName, refusal, keyHash, requestHash, metadata, cancellationToken));
        }

        var row = new ExchangeRateDutiesSetupRow
        {
            CompanyId = companyId, Id = Guid.NewGuid(), Kind = openKind!, BaseVersion = expectedVersion, FinanceApproverUserId = finance,
            GeneralApproverUserId = general, SecondManagerUserId = second, StartedBy = metadata.ActorId, StartedAtUtc = timeProvider.GetUtcNow(),
            Reason = reason,
        };
        database.ExchangeRateDutiesSetups.Add(row);
        Audit(companyId, "settings.exchange-rate.approval-duties-setup-started.v1", row.Id.ToString("D"), "StartExchangeRateDutiesSetup",
            null, null, permission, scope, duties.Permanent is null ? null : DutiesView(duties.Permanent), SetupView(row), reason, metadata,
            DutiesSetupEntityType);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return Done("start-duties-setup", metadata, DutiesSetupSubject,
            await SaveChangeAsync(StartDutiesSetupCommandName, NoContent(), keyHash, requestHash, metadata, cancellationToken));
    }

    public async Task<ExchangeRateCommandResultV1> DecideDutiesSetupAsync(DecideExchangeRateDutiesSetupRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove;
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(permission, companyId, cancellationToken);
        var approved = request.Decision == ExchangeRateApprovalStatesV1.Approved;
        if (!TryParseVersion(request.ExpectedVersion, out var expectedVersion) || request.SetupId is not { } setupId || setupId == Guid.Empty
            || !(approved || request.Decision == ExchangeRateApprovalStatesV1.Rejected))
        {
            return Unstored(Invalid("Beklenen sürüm, kurulum kaydı ve karar (Approved veya Rejected) zorunludur."), metadata);
        }

        if (ReasonRefusal(request.Reason, out var reason) is { } reasonRefusal
            && !(approved && reasonRefusal.Code == ExchangeRateProblemCodesV1.ReasonRequired))
        {
            return Unstored(reasonRefusal, metadata);
        }

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            ExpectedVersion = expectedVersion, SetupId = setupId, request.Decision, Reason = reason,
        });
        if (await FindExecutionAsync(DecideDutiesSetupCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("decide-duties-setup", metadata, DutiesSetupSubject, Replay(existing, requestHash, metadata));
        }

        var duties = await ReadDutiesAsync(cancellationToken);
        var latest = duties.Latest?.Version ?? 0;
        var row = await WaitingSetupAsync(setupId, cancellationToken);
        var refusal = latest != expectedVersion ? DutiesConflict()
            : row is null ? Problem(409, ExchangeRateProblemCodesV1.DutiesSetupNotPending, "Kurulum karar beklemiyor.",
                "Bu kurulum kararlaştırılmış veya bulunamadı; güncel hâlini okuyun.")
            : !approved ? null
            : !MayApprove(metadata.ActorId, row) ? Problem(422, ExchangeRateProblemCodesV1.DutiesSetupNotIndependent, "Bu kurulumu siz onaylayamazsınız.",
                "Kurulumu, başlatan ve içinde görev verilen kişiler dışında biri onaylar.")
            : row.BaseVersion != latest || await OpenSetupKindAsync(companyId, duties, cancellationToken) != row.Kind ? SetupNotOpen()
            : await PeopleRefusalAsync(companyId, metadata.ActorId, [row.FinanceApproverUserId, row.GeneralApproverUserId, row.SecondManagerUserId],
                cancellationToken);
        if (refusal is not null)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("decide-duties-setup", metadata, DutiesSetupSubject,
                await StoreRefusalAsync(DecideDutiesSetupCommandName, refusal, keyHash, requestHash, metadata, cancellationToken));
        }

        var now = timeProvider.GetUtcNow();
        row!.Decision = request.Decision;
        row.DecidedBy = metadata.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = reason.Length == 0 ? null : reason;
        ExchangeRateApprovalDutiesRow? opened = null;
        if (approved)
        {
            opened = new ExchangeRateApprovalDutiesRow
            {
                CompanyId = companyId, Version = checked(latest + 1), FinanceApproverUserId = row.FinanceApproverUserId,
                GeneralApproverUserId = row.GeneralApproverUserId, SecondManagerUserId = row.SecondManagerUserId, PublishedBy = metadata.ActorId,
                PublishedAtUtc = now, Reason = row.Reason, ProposedBy = row.StartedBy,
            };
            await AddDutiesAsync(opened, cancellationToken);
        }

        Audit(companyId, approved ? "settings.exchange-rate.approval-duties-setup-approved.v1" : "settings.exchange-rate.approval-duties-setup-rejected.v1",
            row.Id.ToString("D"), approved ? "ApproveExchangeRateDutiesSetup" : "RejectExchangeRateDutiesSetup", latest == 0 ? null : latest,
            opened?.Version, permission, scope, duties.Permanent is null ? null : DutiesView(duties.Permanent),
            new { Setup = SetupView(row), row.Decision, Duties = opened is null ? null : DutiesView(opened) }, reason, metadata, DutiesSetupEntityType);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return Done("decide-duties-setup", metadata, DutiesSetupSubject,
            await SaveChangeAsync(DecideDutiesSetupCommandName, NoContent(), keyHash, requestHash, metadata, cancellationToken));
    }

    /// <summary>Either setup name reads the setup's state; neither reads the duties' own history.</summary>
    private async Task<(bool MayStart, bool MayDecide)> RequireSetupReaderAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (!currentUser.CanAccessCompany(companyId))
        {
            throw new UnauthorizedAccessException();
        }

        var start = await authorization.GetPermissionScopeAsync(SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart, companyId, cancellationToken);
        var approve = await authorization.GetPermissionScopeAsync(SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupApprove, companyId, cancellationToken);
        var answer = (start is { IsGranted: true, IsCompanyWide: true }, approve is { IsGranted: true, IsCompanyWide: true });
        return answer is (false, false) ? throw new UnauthorizedAccessException() : answer;
    }

    /// <summary>An account whose state cannot be read is a 503: a recovery never opens on a guess.</summary>
    private async Task<string?> OpenSetupKindAsync(Guid companyId, ExchangeRateApprovalDuties duties, CancellationToken cancellationToken)
    {
        if (duties.Permanent is not { } permanent)
        {
            return ExchangeRateDutiesSetupRuleV1.OpenKind(duties.Latest?.Version ?? 0, permanentGeneralAccountClosed: false);
        }

        var directory = personDirectory ?? throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        var closed = await directory.IsAccountClosedAsync(companyId, currentUser.UserId!, permanent.GeneralApproverUserId, cancellationToken)
            ?? throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        return ExchangeRateDutiesSetupRuleV1.OpenKind(duties.Latest!.Version, closed);
    }

    private async Task<ExchangeRateDutiesSetupRow?> WaitingSetupAsync(Guid? setupId, CancellationToken cancellationToken)
    {
        try
        {
            return await database.ExchangeRateDutiesSetups.SingleOrDefaultAsync(row => row.Decision == null && (setupId == null || row.Id == setupId),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        }
    }

    private async Task<ExchangeRateCommandAnswerV1?> PeopleRefusalAsync(Guid companyId, string actorId, IReadOnlyList<Guid> people,
        CancellationToken cancellationToken) => await AllActiveAsync(companyId, actorId, people, cancellationToken) ? null
        : Problem(422, ExchangeRateProblemCodesV1.ApprovalPersonNotActive, "Kişi etkin değil.",
            "Görev verilen kişilerin hepsi bu şirkette etkin kullanıcı olmalıdır.");

    private static bool MayApprove(string? actorId, ExchangeRateDutiesSetupRow row) => ExchangeRateDutiesSetupRuleV1.MayApprove(actorId,
        row.StartedBy, row.FinanceApproverUserId, row.GeneralApproverUserId, row.SecondManagerUserId);

    private static ExchangeRateCommandAnswerV1 DutiesConflict() => Problem(409, ExchangeRateProblemCodesV1.VersionConflict, "Kayıt değişmiş.",
        "Görev kaydı siz açtıktan sonra değişti; güncel hâlini okuyup yeniden deneyin.");

    private static ExchangeRateCommandAnswerV1 SetupNotOpen() => Problem(422, ExchangeRateProblemCodesV1.DutiesSetupNotOpen, "Kurulum yolu kapalı.",
        "Görevler tanımlıdır ve Genel Müdür görevindeki kişinin hesabı açıktır; değişikliği o kişi yapar. İzin veya geçici yokluk için geçici görevlendirme kullanılır.");

    private static ExchangeRateDutiesSetupPendingViewV1 SetupView(ExchangeRateDutiesSetupRow row) => new(row.Id, row.Kind,
        row.FinanceApproverUserId, row.GeneralApproverUserId, row.SecondManagerUserId, row.StartedBy, row.StartedAtUtc, row.Reason);
}

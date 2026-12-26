using System.Globalization;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// The independent second approval of a manual rate (user decision of 23 December 2026) and the duties it is given under.
/// <list type="bullet">
/// <item><b>Decision</b>: only the latest undecided manual rate of a day and currency; only the person
/// <see cref="ExchangeRateApprovalRuleV1"/> names from the duties as published now. It is one immutable row next to the record and moves
/// the day's version, so a correction, a second decision or a re-import that ran in parallel loses with a 409.</item>
/// <item><b>Duties</b>: people, published as immutable versions; a publication moves the version of every day with a waiting rate. Nothing is seeded and no role name is known here.</item>
/// </list>
/// </summary>
internal sealed partial class SettingsExchangeRateAdministration
{
    private const string DutiesEntityType = "Settings.ExchangeRateApprovalDuties";
    private const string DecideCommandName = "settings.exchange-rate.decide.v1";
    private const string PublishDutiesCommandName = "settings.exchange-rate.publish-approval-duties.v1";

    public async Task<ExchangeRateCommandResultV1> DecideAsync(DateOnly date, DecideExchangeRateRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.Approve;
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(permission, companyId, cancellationToken);
        if (!TryParseVersion(request.ExpectedVersion, out var expectedVersion)
            || request.RecordId is not { } recordId || recordId == Guid.Empty
            || !ExchangeRateApprovalStatesV1.IsDecision(request.Decision))
        {
            return Unstored(Invalid("Beklenen sürüm, kur kaydı ve \"Approved\" (onay) veya \"Rejected\" (ret) kararı zorunludur."), metadata);
        }

        var approved = request.Decision == ExchangeRateApprovalStatesV1.Approved;
        if (ReasonRefusal(request.Reason, out var reason) is { } reasonRefusal
            && !(approved && reasonRefusal.Code == ExchangeRateProblemCodesV1.ReasonRequired))
        {
            return Unstored(reasonRefusal, metadata);
        }

        var subject = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            Date = date, ExpectedVersion = expectedVersion, RecordId = recordId, request.Decision, Reason = reason,
        });
        if (await FindExecutionAsync(DecideCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("decide", metadata, subject, Replay(existing, requestHash, metadata));
        }

        var rows = await ReadForCommandAsync(date, date, cancellationToken);
        var duties = await ReadDutiesAsync(cancellationToken);
        var header = rows.Days.SingleOrDefault(day => day.Date == date);
        if (rows.Records.SingleOrDefault(row => row.Id == recordId) is { Kind: ExchangeRateRecordKindsV1.HalfDay } mark)
        {
            return await DecideHalfDayAsync(date, mark, request.Decision!, reason, expectedVersion, rows, duties, scope, subject, keyHash,
                requestHash, metadata, cancellationToken);
        }

        var pending = rows.PendingManualRates(date).Where(entry => entry.Value.Record.Id == recordId)
            .Select(entry => (Currency: entry.Key, entry.Value.Record, entry.Value.Rate)).ToArray();
        var approver = pending.Length != 1 ? null
            : duties.Approver(rows, date, pending[0].Currency, pending[0].Record);
        var refusal = (header?.Version ?? 0) != expectedVersion ? VersionConflict()
            : approver is null ? Problem(409, ExchangeRateProblemCodesV1.ApprovalNotPending, "Kur onay beklemiyor.",
                "Bu kur kaydı karara bağlanmış veya yerine daha yeni bir kur girilmiş; güncel hâlini okuyun.")
            : rows.BulletinState(date) != ExchangeRateBulletinStatesV1.Published ? Problem(422,
                ExchangeRateProblemCodesV1.DayNotPublished, "Bu günün kuru onaylanamaz.",
                "Elle kur yalnız TCMB'nin bülten yayımladığı bir günde kullanılır; günün bülteni şu anda doğrulanmış değil.")
            : ApproverRefusal(approver, metadata.ActorId);
        if (refusal is not null)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("decide", metadata, subject,
                await StoreRefusalAsync(DecideCommandName, refusal, keyHash, requestHash, metadata, cancellationToken));
        }

        var (currencyCode, record, rate) = pending[0];
        var previous = CurrentValue(rows, date, currencyCode);
        var now = timeProvider.GetUtcNow();
        var versionBefore = header!.Version;
        header.Version = checked(header.Version + 1);
        header.UpdatedAtUtc = now;
        header.UpdatedBy = metadata.ActorId;
        database.ExchangeRateApprovals.Add(new ExchangeRateApprovalRow
        {
            CompanyId = companyId, RecordId = record.Id, Date = date, CurrencyCode = currencyCode, Decision = request.Decision!,
            Duty = approver!.Duty!, DutiesVersion = duties.Current!.Version, ChangedBy = record.RecordedBy, DecidedBy = metadata.ActorId,
            DecidedAtUtc = now, Reason = reason.Length == 0 ? null : reason, NewRate = rate, PreviousRate = previous?.Rate,
            PreviousProvenance = previous?.Provenance, PreviousRecordId = previous?.RecordId,
        });
        Audit(companyId, approved ? "settings.exchange-rate.approved.v1" : "settings.exchange-rate.rejected.v1", subject,
            approved ? "ApproveExchangeRate" : "RejectExchangeRate", versionBefore, header.Version, permission, scope,
            new { Date = date, CurrencyCode = currencyCode, SellingRate = previous is null ? null : Text(previous.Rate),
                previous?.Provenance, previous?.RecordId },
            new { Date = date, CurrencyCode = currencyCode, SellingRate = Text(rate), RecordId = record.Id, record.RecordVersion,
                record.RecordedBy, EntryReason = record.Reason, request.Decision, approver.Duty, DutiesVersion = duties.Current.Version },
            reason, metadata);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return Done("decide", metadata, subject,
            await SaveChangeAsync(DecideCommandName, NoContent(), keyHash, requestHash, metadata, cancellationToken,
                duties.Latest!.Version));
    }

    public async Task<ExchangeRateApprovalDutiesViewV1> ReadApprovalDutiesAsync(CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesManage;
        var companyId = RequireContextCompany();
        await RequireAsync(permission, companyId, cancellationToken);
        var duties = await ReadDutiesAsync(cancellationToken);
        IReadOnlyList<Guid>? withoutPermission = duties.Current is not { } current ? []
            : personDirectory is null ? null
            : await personDirectory.WithoutPermissionAsync(companyId, SettingsExchangeRatePermissionManifestV1.Approve,
                [.. new[] { current.FinanceApproverUserId, current.GeneralApproverUserId }.Distinct()], cancellationToken);
        var mayPublish = ExchangeRateApprovalDutyPublisherRuleV1.MayPublish(currentUser.UserId, duties.Permanent?.GeneralApproverUserId);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return new ExchangeRateApprovalDutiesViewV1(companyId, Text(duties.Latest?.Version ?? 0),
            duties.Current is null ? null : DutiesView(duties.Current), [.. duties.Versions.Select(DutiesView)], withoutPermission, mayPublish);
    }

    public async Task<ExchangeRateCommandResultV1> PublishApprovalDutiesAsync(PublishExchangeRateApprovalDutiesRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesManage;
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

        const string subject = "approval-duties";
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            ExpectedVersion = expectedVersion, Finance = finance, General = general, Second = second, Reason = reason,
            request.TemporaryUntil,
        });
        if (await FindExecutionAsync(PublishDutiesCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("publish-approval-duties", metadata, subject, Replay(existing, requestHash, metadata));
        }

        var duties = await ReadDutiesAsync(cancellationToken);
        var current = duties.Current;
        var refusal = (duties.Latest?.Version ?? 0) != expectedVersion
            ? Problem(409, ExchangeRateProblemCodesV1.VersionConflict, "Kayıt değişmiş.", "Görev kaydı siz açtıktan sonra değişti; güncel hâlini okuyup yeniden deneyin.")
            : !ExchangeRateApprovalDutyPublisherRuleV1.MayPublish(metadata.ActorId, duties.Permanent?.GeneralApproverUserId)
                ? Problem(422, ExchangeRateProblemCodesV1.DutiesPublisherNotEligible, "Görevleri siz değiştiremezsiniz.",
                    "Kur onay görevlerini yalnız kalıcı Genel Müdür görevindeki kişi değiştirir. Henüz hiç görev kaydı yoksa ilk kurulum başlatılır ve farklı bir kişi onaylar.")
            : ExchangeRateApprovalDutyPublisherRuleV1.TakesFinanceDuty(metadata.ActorId, duties.Permanent?.FinanceApproverUserId, finance)
                ? Problem(422, ExchangeRateProblemCodesV1.DutiesSelfAppointment, "Kendinize yeni onay görevi veremezsiniz.",
                    "Görevleri yayımlayan kişi kendisini Finans Müdürü görevine yazamaz.")
            : request.TemporaryUntil is { } until && (duties.Permanent is null || until < SettingsBusinessDate.Today(timeProvider))
                ? Problem(422, ExchangeRateProblemCodesV1.DutiesTemporaryInvalid, "Geçici görevlendirme geçersiz.",
                    "Geçici görevlendirme için kalıcı bir görev kaydı ve bugün veya sonrası bir son gün gerekir.")
            : await AllActiveAsync(companyId, metadata.ActorId, [finance, general, second], cancellationToken) ? null
            : Problem(422, ExchangeRateProblemCodesV1.ApprovalPersonNotActive, "Kişi etkin değil.",
                "Görev verilen kişilerin hepsi bu şirkette etkin kullanıcı olmalıdır.");
        var unchanged = refusal is null && current is not null && current.FinanceApproverUserId == finance
            && current.GeneralApproverUserId == general && current.SecondManagerUserId == second
            && current.TemporaryUntil == request.TemporaryUntil;
        if (refusal is not null || unchanged)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("publish-approval-duties", metadata, subject, await StoreRefusalAsync(PublishDutiesCommandName,
                refusal ?? NoContent(), keyHash, requestHash, metadata, cancellationToken));
        }

        var row = new ExchangeRateApprovalDutiesRow
        {
            CompanyId = companyId, Version = checked(expectedVersion + 1), FinanceApproverUserId = finance,
            GeneralApproverUserId = general, SecondManagerUserId = second, PublishedBy = metadata.ActorId,
            PublishedAtUtc = timeProvider.GetUtcNow(), Reason = reason, TemporaryUntil = request.TemporaryUntil,
        };
        await AddDutiesAsync(row, cancellationToken);
        Audit(companyId, "settings.exchange-rate.approval-duties-published.v1", companyId.ToString("D"), "PublishExchangeRateApprovalDuties",
            current?.Version, row.Version, permission, scope, current is null ? null : DutiesView(current), DutiesView(row), reason, metadata,
            DutiesEntityType);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return Done("publish-approval-duties", metadata, subject,
            await SaveChangeAsync(PublishDutiesCommandName, NoContent(), keyHash, requestHash, metadata, cancellationToken));
    }

    private async Task AddDutiesAsync(ExchangeRateApprovalDutiesRow row, CancellationToken cancellationToken)
    {
        database.ExchangeRateApprovalDuties.Add(row);
        // A decision that read the duties before this publication must not be written after it: every day with a waiting rate or mark
        // moves its version in this save, so that decision loses with a 409 and is taken again under the new duties.
        var waiting = (await ExchangeRateRows.ReadUndecidedDaysAsync(database, cancellationToken)).Select(day => day.Date).ToArray();
        foreach (var day in await database.ExchangeRateDays.Where(day => waiting.Contains(day.Date)).ToListAsync(cancellationToken))
        {
            day.Version = checked(day.Version + 1);
            day.UpdatedAtUtc = row.PublishedAtUtc;
            day.UpdatedBy = row.PublishedBy;
        }
    }

    public async Task<SalesDiscountLimitPersonListV1> SearchApprovalPeopleAsync(string? query, int? limit,
        CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.ApprovalDutiesManage;
        var companyId = RequireContextCompany();
        await RequireAsync(permission, companyId, cancellationToken);
        return await SearchPeopleAsync(permission, companyId, query, limit, cancellationToken);
    }

    private async Task<SalesDiscountLimitPersonListV1> SearchPeopleAsync(string permission, Guid companyId, string? query, int? limit,
        CancellationToken cancellationToken)
    {
        var trimmed = query?.Trim();
        var size = limit ?? SalesDiscountLimitInputLimitsV1.PeopleSearchDefaultLimit;
        if (trimmed is { Length: > SalesDiscountLimitInputLimitsV1.PeopleSearchMaximumQueryLength }
            || size is < 1 or > SalesDiscountLimitInputLimitsV1.PeopleSearchMaximumLimit)
        {
            throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.RequestInvalid);
        }

        var directory = personDirectory ?? throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        var answer = await directory.SearchActiveAsync(companyId, currentUser.UserId!, string.IsNullOrEmpty(trimmed) ? null : trimmed,
            size, cancellationToken);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return answer switch
        {
            { Outcome: SettingsPersonDirectoryOutcomeV1.Found, Items: { } items } => new SalesDiscountLimitPersonListV1(items, answer.HasMore),
            { Outcome: SettingsPersonDirectoryOutcomeV1.Denied } => throw new UnauthorizedAccessException(),
            _ => throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable),
        };
    }

    private async Task<bool> AllActiveAsync(Guid companyId, string actorId, IReadOnlyList<Guid> people, CancellationToken cancellationToken)
    {
        var directory = personDirectory ?? throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        foreach (var person in people.Distinct())
        {
            if (!await IsActiveAsync(directory, companyId, actorId, person, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>An unavailable owner is a 503 and a refusal a 403; neither is ever read as "not active".</summary>
    internal static async Task<bool> IsActiveAsync(ISettingsPersonDirectoryV1 directory, Guid companyId, string actorId, Guid person,
        CancellationToken cancellationToken)
    {
        var answer = await directory.GetActiveCompaniesAsync(companyId, actorId, person, [companyId], cancellationToken);
        return answer switch
        {
            { Outcome: SettingsPersonDirectoryOutcomeV1.Found, ActiveCompanyIds: { } active } => active.Contains(companyId),
            { Outcome: SettingsPersonDirectoryOutcomeV1.Denied } => throw new UnauthorizedAccessException(),
            _ => throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable),
        };
    }

    private async Task<ExchangeRateApprovalDuties> ReadDutiesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ExchangeRateApprovalDuties.ReadAsync(database, timeProvider, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        }
    }

    private static ExchangeRateCommandAnswerV1? ApproverRefusal(ExchangeRateApproverV1 approver, string actorId) => approver.Situation switch
    {
        ExchangeRateApprovalSituationsV1.DutiesNotDefined => Problem(422, ExchangeRateProblemCodesV1.ApprovalDutiesNotDefined,
            "Onay görevleri tanımlı değil.", "Kur onay görevleri Ayarlar'da yayımlanmadan elle girilen kur onaylanamaz ve kullanılmaz."),
        ExchangeRateApprovalSituationsV1.NoIndependentApprover => Problem(422, ExchangeRateProblemCodesV1.NoIndependentApprover,
            "Bağımsız onaycı yok.", "Onay görevindeki kişilerin hepsi bu kuru veya onay beklerken görev kaydını değiştirmiş; kur kullanılmaz."),
        _ when !ExchangeRateApprovalRuleV1.IsPerson(actorId, approver.UserId!.Value) => Problem(422,
            ExchangeRateProblemCodesV1.ApproverNotEligible, "Bu kuru siz onaylayamazsınız.",
            approver.Duty == ExchangeRateApprovalDutyNamesV1.Finance
                ? "Bu kurun ikinci onayını Finans Müdürü görevindeki kişi verir; kuru veya görev kaydını değiştiren kişi onaylayamaz."
                : "Kuru Finans Müdürü görevindeki kişi değiştirdiği (veya onay beklerken görev kaydını yayımladığı) için onayı Genel Müdür görevindeki kişi verir."),
        _ => null,
    };

    private IReadOnlyList<ExchangeRatePendingApprovalViewV1> PendingViews(ExchangeRateRows rows, DateOnly date,
        ExchangeRateApprovalDuties duties) => rows.PendingManualRates(date)
        .OrderBy(entry => entry.Key, StringComparer.Ordinal)
        .Select(entry =>
        {
            var approver = duties.Approver(rows, date, entry.Key, entry.Value.Record);
            var inForce = CurrentValue(rows, date, entry.Key);
            var record = entry.Value.Record;
            return new ExchangeRatePendingApprovalViewV1(record.Id, entry.Key, Text(entry.Value.Rate),
                inForce is null ? null : Text(inForce.Rate), inForce?.Provenance, record.RecordedBy, record.RecordedAtUtc, record.Reason,
                approver.Situation, approver.Duty,
                approver.UserId is { } person && ExchangeRateApprovalRuleV1.IsPerson(currentUser.UserId, person));
        })
        .ToArray();

    private static ExchangeRateApprovalViewV1? ApprovalView(ExchangeRateApprovalRow? row) => row is null ? null
        : new ExchangeRateApprovalViewV1(row.Decision, row.Duty, Text(row.DutiesVersion), row.DecidedBy, row.DecidedAtUtc, row.Reason,
            row.PreviousRate is { } previous ? Text(previous) : null, row.PreviousProvenance);

    private static ExchangeRateApprovalDutiesVersionViewV1 DutiesView(ExchangeRateApprovalDutiesRow row) =>
        new(Text(row.Version), row.FinanceApproverUserId, row.GeneralApproverUserId, row.SecondManagerUserId, row.PublishedBy,
            row.PublishedAtUtc, row.Reason, row.TemporaryUntil, row.ProposedBy);
}

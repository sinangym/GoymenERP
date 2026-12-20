using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Organization.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// İP-15 / FNS-D146, FNS-D152, FNS-D153 (YOL-D72; Sinan #1189 7871291061 "basit demirbaş kartı"): the company's fixed asset
/// cards. Module placement (Organization, next to the locations a card stands in) is an implementation detail (reversible;
/// coordinator, 19 Dec).
/// <list type="bullet">
/// <item><b>Nothing is chosen here</b>: no depreciation, book value, invoice link or ledger field (YOL-D3; the acquisition date
/// and amount are optional per Sinan #1189 7874116494, the invoice link comes after go-live); nothing is seeded; the number is the next of the company (FNS-D153; format
/// ASSUMPTION-IP15-FA-1).</item>
/// <item><b>Company-scoped</b>: rows carry the server-resolved company in their key, under the company query filter and the
/// context write guard; a card's location is an active location of the same company (also a composite foreign key); a class
/// is asked from the Settings list through <see cref="IOrganizationFixedAssetClassSourceV1"/> (fail closed).</item>
/// <item><b>Authority</b>: <see cref="OrganizationFixedAssetPermissionManifestV1.Manage"/>, company-wide, measured first and
/// re-measured before every save; granted to no role here (human gate).</item>
/// <item><b>Every command</b>: one person, a mandatory reason, one Idempotency-Key (stored terminal answer replays; another
/// body is 409), the expected version for a new version, correlation/causation and one audit event per real change. Nothing
/// is deleted: a card no longer in use is recorded as Disposed (FNS-D146 "elden çıkarılmış").</item>
/// </list>
/// </summary>
internal sealed class OrganizationFixedAssetService(
    OrganizationDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorizationService authorization,
    IErpAuthorityRevalidationService revalidation,
    IAuditEventCollector auditEvents,
    IOrganizationFixedAssetClassSourceV1 classes,
    IOrganizationFixedAssetMoneySourceV1 money,
    TimeProvider timeProvider,
    ILogger<OrganizationFixedAssetService> logger) : IOrganizationFixedAssetServiceV1
{
    private const int CommandExecutionSchemaVersion = 1;
    private const int NumberAttempts = 3;
    private const string EntityType = "Organization.FixedAsset";
    private const string CreateCommandName = "organization.fixed-asset.create.v1";
    private const string RecordCommandName = "organization.fixed-asset.record.v1";
    private const string CreatedEvent = "organization.fixed-asset.created.v1";
    private const string RecordedEvent = "organization.fixed-asset.recorded.v1";
    private const string Permission = OrganizationFixedAssetPermissionManifestV1.Manage;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<OrganizationFixedAssetListViewV1> ListAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        await RequireAsync(Permission, companyId, cancellationToken);
        var snapshots = await ReadAsync(() => LoadAsync(cancellationToken));
        var locationIds = snapshots.Select(snapshot => Latest(snapshot).LocationId).Distinct().ToArray();
        var locations = await ReadAsync(() => dbContext.Locations.AsNoTracking()
            .Where(location => locationIds.Contains(location.Id))
            .Select(location => new { location.Id, location.Code, location.Name })
            .ToDictionaryAsync(location => location.Id, cancellationToken));
        await RequireStillAsync(Permission, companyId, cancellationToken);
        return new OrganizationFixedAssetListViewV1(snapshots.Select(snapshot =>
        {
            var latest = Latest(snapshot);
            var location = locations.GetValueOrDefault(latest.LocationId) ?? throw new OrganizationFixedAssetUnavailableException();
            return new OrganizationFixedAssetViewV1(snapshot.Card.Id, snapshot.Card.Number, latest.Name, latest.LocationId,
                location.Code, location.Name, latest.ClassId, latest.Custodian, latest.SerialNumber, latest.MikroCode, latest.Status,
                latest.AcquiredOn, latest.AcquisitionAmountText, latest.AcquisitionCurrencyId, latest.AcquisitionCurrencyCode, Text(latest.Version),
                latest.RecordedBy, latest.RecordedAtUtc);
        }).ToArray());
    }

    public async Task<OrganizationFixedAssetChoicesViewV1> GetChoicesAsync(CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        await RequireAsync(Permission, companyId, cancellationToken);
        var locations = await ReadAsync(() => dbContext.Locations.AsNoTracking()
            .Where(location => location.IsActive)
            .OrderBy(location => location.Code)
            .Select(location => new OrganizationFixedAssetChoiceV1(location.Id, location.Code, location.Name))
            .ToArrayAsync(cancellationToken));
        IReadOnlyList<OrganizationFixedAssetChoiceV1>? active;
        try
        {
            active = await classes.ListActiveAsync(companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException)
        {
            active = null;
        }

        await RequireStillAsync(Permission, companyId, cancellationToken);
        return new OrganizationFixedAssetChoicesViewV1(locations, active is not null, active ?? [], money.Currencies);
    }

    public async Task<OrganizationFixedAssetCommandResultV1> CreateAsync(CreateOrganizationFixedAssetRequestV1 request,
        OrganizationFixedAssetCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(Permission, companyId, cancellationToken);
        if (Shape(request.Name, request.LocationId, request.ClassId, request.Custodian, request.SerialNumber, request.MikroCode,
                OrganizationFixedAssetStatusesV1.InUse, request.Reason, request.AcquiredOn, request.AcquisitionAmount,
                request.AcquisitionCurrencyId, out var card) is { } refusal)
        {
            return Unstored(refusal, metadata);
        }

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(card);
        if (await FindExecutionAsync(CreateCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("create", metadata, null, Replay(existing, requestHash, metadata));
        }

        if (await ReferenceRefusalAsync(companyId, card, cancellationToken) is { } referenceRefusal)
        {
            return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, referenceRefusal, keyHash,
                requestHash, metadata, Permission, companyId, cancellationToken));
        }

        var (moneyRefusal, profile) = await ResolveMoneyAsync(companyId, card, null, cancellationToken);
        if (moneyRefusal is not null)
        {
            // Not stored under the key: the answer depends on Settings, which may be authored or readable on a retry.
            return Done("create", metadata, null, Unstored(moneyRefusal, metadata));
        }

        for (var attempt = 1; ; attempt++)
        {
            var last = await ReadAsync(() => dbContext.FixedAssets.AsNoTracking()
                .Select(row => (int?)row.Sequence).MaxAsync(cancellationToken));
            var sequence = (last ?? 0) + 1;
            if (sequence > OrganizationFixedAssetNumberingV1.MaximumSequence)
            {
                return Done("create", metadata, null, await StoreRefusalAsync(CreateCommandName, Answers.NumberExhausted(),
                    keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
            }

            var now = timeProvider.GetUtcNow();
            var row = new FixedAssetRow
            {
                CompanyId = companyId,
                Id = Guid.NewGuid(),
                Sequence = sequence,
                Number = OrganizationFixedAssetNumberingV1.Format(sequence),
                CreatedAtUtc = now,
                CreatedBy = metadata.ActorId,
            };
            var version = card.ToRow(companyId, row.Id, 1, now, metadata.ActorId, profile);
            dbContext.FixedAssets.Add(row);
            dbContext.FixedAssetVersions.Add(version);
            Audit(CreatedEvent, "Create", companyId, row.Id, null, 1, scope, "{}", Image(row, version), card.Reason,
                "Demirbaş kartı açıldı; gerekçe kayıt içeriğindedir", metadata);
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            AddExecution(CreateCommandName, Answers.NoContent(), keyHash, requestHash, metadata);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return Done("create", metadata, row.Id,
                    new OrganizationFixedAssetCommandResultV1(Answers.NoContent(), false, metadata.CorrelationId));
            }
            catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
            {
                // Another card took the number, or a same-key request won: replay the winner, else take the next number.
                dbContext.ChangeTracker.Clear();
                if (await FindExecutionAsync(CreateCommandName, keyHash, cancellationToken) is { } winner)
                {
                    await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
                    return Done("create", metadata, null, Replay(winner, requestHash, metadata));
                }

                if (attempt >= NumberAttempts)
                {
                    throw new OrganizationFixedAssetUnavailableException();
                }
            }
            catch (Exception exception) when (exception is DbUpdateException or SqlException
                or InvalidOperationException { InnerException: DbUpdateException or SqlException })
            {
                dbContext.ChangeTracker.Clear();
                throw new OrganizationFixedAssetUnavailableException();
            }
        }
    }

    public async Task<OrganizationFixedAssetCommandResultV1> RecordAsync(Guid fixedAssetId,
        RecordOrganizationFixedAssetRequestV1 request, OrganizationFixedAssetCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(Permission, companyId, cancellationToken);
        if (fixedAssetId == Guid.Empty)
        {
            return Unstored(Answers.Invalid("Demirbaş kimliği zorunludur."), metadata);
        }

        if (!TryParseVersion(request.ExpectedVersion, 1, out var expectedVersion))
        {
            return Unstored(Answers.Invalid("Beklenen sürüm (pozitif tam sayı metni) zorunludur."), metadata);
        }

        if (Shape(request.Name, request.LocationId, request.ClassId, request.Custodian, request.SerialNumber, request.MikroCode,
                request.Status, request.Reason, request.AcquiredOn, request.AcquisitionAmount, request.AcquisitionCurrencyId,
                out var card) is { } refusal)
        {
            return Unstored(refusal, metadata);
        }

        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new { FixedAssetId = fixedAssetId, ExpectedVersion = expectedVersion, Card = card });
        if (await FindExecutionAsync(RecordCommandName, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
            return Done("record", metadata, fixedAssetId, Replay(existing, requestHash, metadata));
        }

        var snapshot = await ReadAsync(() => LoadOneAsync(fixedAssetId, cancellationToken));
        if (snapshot is null)
        {
            return Done("record", metadata, fixedAssetId, await StoreRefusalAsync(RecordCommandName, Answers.NotFound(),
                keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
        }

        var current = Latest(snapshot);
        if (current.Version != expectedVersion)
        {
            return Done("record", metadata, fixedAssetId, await StoreRefusalAsync(RecordCommandName, Answers.VersionConflict(),
                keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
        }

        if (card.SameAs(current))
        {
            return Done("record", metadata, fixedAssetId, await StoreRefusalAsync(RecordCommandName, Answers.NoContent(),
                keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
        }

        // An unchanged location or class stays valid on its own card (it may have been deactivated meanwhile); only a new
        // reference is checked.
        var changedReferences = card with
        {
            LocationId = card.LocationId == current.LocationId ? null : card.LocationId,
            ClassId = card.ClassId == current.ClassId ? null : card.ClassId,
        };
        if (await ReferenceRefusalAsync(companyId, changedReferences, cancellationToken) is { } referenceRefusal)
        {
            return Done("record", metadata, fixedAssetId, await StoreRefusalAsync(RecordCommandName, referenceRefusal,
                keyHash, requestHash, metadata, Permission, companyId, cancellationToken));
        }

        var (moneyRefusal, profile) = await ResolveMoneyAsync(companyId, card, current, cancellationToken);
        if (moneyRefusal is not null)
        {
            // Not stored under the key: the answer depends on Settings, which may be authored or readable on a retry.
            return Done("record", metadata, fixedAssetId, Unstored(moneyRefusal, metadata));
        }

        var next = card.ToRow(companyId, fixedAssetId, checked(current.Version + 1), timeProvider.GetUtcNow(), metadata.ActorId,
            profile);
        dbContext.FixedAssetVersions.Add(next);
        Audit(RecordedEvent, "RecordVersion", companyId, fixedAssetId, current.Version, next.Version, scope,
            JsonSerializer.Serialize(Image(snapshot.Card, current), Json), Image(snapshot.Card, next), card.Reason,
            "Demirbaş kartının yeni sürümü kaydedildi; gerekçe kayıt içeriğindedir", metadata);
        await RequireStillAsync(Permission, companyId, metadata, cancellationToken);
        return Done("record", metadata, fixedAssetId, await SaveChangeAsync(RecordCommandName, Answers.NoContent(), keyHash,
            requestHash, metadata, Answers.VersionConflict(), Permission, companyId, cancellationToken));
    }

    /// <summary>The card's input in normalized form (trimmed; empty optional text is null), as it is hashed and stored.</summary>
    private sealed record CardInput(
        string Name,
        Guid? LocationId,
        Guid? ClassId,
        string? Custodian,
        string? SerialNumber,
        string? MikroCode,
        string Status,
        string Reason,
        DateOnly? AcquiredOn,
        string? AcquisitionAmount,
        Guid? AcquisitionCurrencyId)
    {
        public FixedAssetVersionRow ToRow(Guid companyId, Guid fixedAssetId, long version, DateTimeOffset now, string actor,
            OrganizationFixedAssetMoneyProfileV1? profile) => new FixedAssetVersionRow
        {
            AcquiredOn = AcquiredOn,
            AcquisitionAmountText = AcquisitionAmount,
            AcquisitionCurrencyId = AcquisitionAmount is null ? null : AcquisitionCurrencyId,
            AcquisitionCurrencyCode = AcquisitionAmount is null ? null : profile!.CurrencyCode,
            MoneyProfileId = AcquisitionAmount is null ? null : profile!.ProfileId,
            MoneyProfileVersion = AcquisitionAmount is null ? null : profile!.Version,
            CompanyId = companyId,
            FixedAssetId = fixedAssetId,
            Version = version,
            Name = Name,
            LocationId = LocationId!.Value,
            ClassId = ClassId,
            Custodian = Custodian,
            SerialNumber = SerialNumber,
            MikroCode = MikroCode,
            Status = Status,
            RecordedAtUtc = now,
            RecordedBy = actor,
            Reason = Reason,
        };

        public bool SameAs(FixedAssetVersionRow row) =>
            string.Equals(Name, row.Name, StringComparison.Ordinal) && LocationId == row.LocationId && ClassId == row.ClassId
            && string.Equals(Custodian, row.Custodian, StringComparison.Ordinal)
            && string.Equals(SerialNumber, row.SerialNumber, StringComparison.Ordinal)
            && string.Equals(MikroCode, row.MikroCode, StringComparison.Ordinal)
            && string.Equals(Status, row.Status, StringComparison.Ordinal)
            && AcquiredOn == row.AcquiredOn
            && string.Equals(AcquisitionAmount, row.AcquisitionAmountText, StringComparison.Ordinal)
            && (AcquisitionAmount is null || AcquisitionCurrencyId == row.AcquisitionCurrencyId);
    }

    private static OrganizationFixedAssetCommandAnswerV1? Shape(string? name, Guid? locationId, Guid? classId, string? custodian,
        string? serialNumber, string? mikroCode, string? status, string? reason, DateOnly? acquiredOn, string? acquisitionAmount,
        Guid? acquisitionCurrencyId, out CardInput card)
    {
        card = null!;
        string? amountText = null;
        if (acquisitionAmount is not null || acquisitionCurrencyId is not null)
        {
            if (acquisitionAmount is null || acquisitionCurrencyId is not { } currency || currency == Guid.Empty)
            {
                return Answers.Invalid("Alış tutarı ve para birimi birlikte verilir; ikisi de boş bırakılabilir.");
            }

            if (acquiredOn is null)
            {
                return Answers.Invalid("Alış tutarı verildiğinde alış tarihi de zorunludur.");
            }

            if (!TryAmount(acquisitionAmount, out amountText))
            {
                return Answers.Invalid("Alış tutarı sıfırdan büyük, işaretsiz ve noktalı ondalık bir sayı metni olmalıdır.");
            }
        }

        if (!TryText(name, OrganizationFixedAssetInputLimitsV1.NameMaximumLength, required: true, out var normalizedName))
        {
            return Answers.Invalid($"Ad zorunludur: 1-{Text(OrganizationFixedAssetInputLimitsV1.NameMaximumLength)} karakter, kontrol karakteri içermez.");
        }

        if (locationId is not { } location || location == Guid.Empty)
        {
            return Answers.Invalid("Konum (locationId) zorunludur.");
        }

        if (classId == Guid.Empty)
        {
            return Answers.Invalid("Sınıf kimliği boş olamaz; sınıf yoksa alan gönderilmez.");
        }

        if (!TryText(custodian, OrganizationFixedAssetInputLimitsV1.CustodianMaximumLength, required: false, out var normalizedCustodian)
            || !TryText(serialNumber, OrganizationFixedAssetInputLimitsV1.SerialNumberMaximumLength, required: false, out var normalizedSerial)
            || !TryText(mikroCode, OrganizationFixedAssetInputLimitsV1.MikroCodeMaximumLength, required: false, out var normalizedMikro))
        {
            return Answers.Invalid("Zimmetli kişi, seri no ve Mikro kodu isteğe bağlıdır; verilirse sınırı aşmaz ve kontrol karakteri içermez.");
        }

        if (!OrganizationFixedAssetStatusesV1.IsStatus(status))
        {
            return Answers.Invalid("Durum \"InUse\", \"Faulty\" veya \"Disposed\" olmalıdır.");
        }

        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0)
        {
            return Answers.Problem(400, OrganizationFixedAssetProblemCodesV1.ReasonRequired, "Gerekçe gerekli.",
                "Bu değişiklik için gerekçe zorunludur.");
        }

        if (trimmedReason.Length > OrganizationFixedAssetInputLimitsV1.ReasonMaximumLength)
        {
            return Answers.Invalid($"Gerekçe en fazla {Text(OrganizationFixedAssetInputLimitsV1.ReasonMaximumLength)} karakter olabilir.");
        }

        card = new CardInput(normalizedName!, location, classId, normalizedCustodian, normalizedSerial, normalizedMikro, status!,
            trimmedReason, acquiredOn, amountText, amountText is null ? null : acquisitionCurrencyId);
        return null;
    }

    /// <summary>A positive plain decimal text ("1250.50"); normalized without trailing zeros ("1250.5"). Never rounded.</summary>
    private static bool TryAmount(string text, out string? normalized)
    {
        normalized = null;
        if (text.Length is 0 or > OrganizationFixedAssetAcquisitionV1.AmountMaximumLength
            || !System.Text.RegularExpressions.Regex.IsMatch(text, "^[0-9]+(\\.[0-9]+)?$")
            || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || value <= 0m)
        {
            return false;
        }

        normalized = (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        // decimal keeps at most 28-29 significant digits and TryParse rounds beyond that silently; the amount is never
        // rounded, so the parsed value must spell exactly the input (leading integer and trailing fraction zeros aside).
        return string.Equals(normalized, Canonical(text), StringComparison.Ordinal);
    }

    private static string Canonical(string text)
    {
        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var integer = (dot < 0 ? text : text[..dot]).TrimStart('0');
        var fraction = dot < 0 ? string.Empty : text[(dot + 1)..].TrimEnd('0');
        integer = integer.Length == 0 ? "0" : integer;
        return fraction.Length == 0 ? integer : $"{integer}.{fraction}";
    }

    /// <summary>
    /// The money profile an amount is exact at. No amount: nothing to resolve. An amount, currency and date unchanged on the
    /// card keep the stored snapshot; anything new is asked from Settings (fail closed) and must fit its scale exactly.
    /// </summary>
    private async Task<(OrganizationFixedAssetCommandAnswerV1? Refusal, OrganizationFixedAssetMoneyProfileV1? Profile)> ResolveMoneyAsync(
        Guid companyId, CardInput card, FixedAssetVersionRow? current, CancellationToken cancellationToken)
    {
        if (card.AcquisitionAmount is null)
        {
            return (null, null);
        }

        if (current is { AcquisitionAmountText: { } storedAmount, AcquisitionCurrencyId: { } storedCurrency,
                AcquisitionCurrencyCode: { } storedCode, MoneyProfileId: { } storedProfile, MoneyProfileVersion: { } storedVersion }
            && string.Equals(storedAmount, card.AcquisitionAmount, StringComparison.Ordinal)
            && storedCurrency == card.AcquisitionCurrencyId && current.AcquiredOn == card.AcquiredOn)
        {
            return (null, new OrganizationFixedAssetMoneyProfileV1(storedCurrency, storedCode, 0, storedProfile, storedVersion));
        }

        // Settings answers "not authored yet" and "cannot be read" with the same code (the owner's convention), so both are
        // one refusal that is NOT stored under the command key (K3-REVIEW-A P2-1): a retry with the same key is decided
        // again once the profile is authored or Settings is readable. An unexpected failure is 503 (key not consumed).
        OrganizationFixedAssetMoneyLookupV1 lookup;
        try
        {
            lookup = await money.GetAsync(companyId, card.AcquisitionCurrencyId!.Value, card.AcquiredOn!.Value, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException)
        {
            throw new OrganizationFixedAssetUnavailableException();
        }

        if (lookup is not { Outcome: OrganizationFixedAssetMoneyOutcomeV1.Found, Profile: { } profile }
            || profile.CurrencyId != card.AcquisitionCurrencyId)
        {
            return (Answers.MoneyProfileUnavailable(), null);
        }

        var amount = decimal.Parse(card.AcquisitionAmount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return Money.TryOf(amount, profile.CurrencyId, profile.Scale, out _)
            ? (null, profile)
            : (Answers.Invalid($"Alış tutarı bu para biriminde en fazla {Text(profile.Scale)} ondalık taşıyabilir; yuvarlanmaz."), null);
    }

    private static bool TryText(string? value, int maximumLength, bool required, out string? normalized)
    {
        normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (normalized is null)
        {
            return !required;
        }

        return normalized.Length <= maximumLength && !normalized.Any(char.IsControl);
    }

    /// <summary>A new location must be an active location of the company; a new class an active Settings class (fail closed).</summary>
    private async Task<OrganizationFixedAssetCommandAnswerV1?> ReferenceRefusalAsync(Guid companyId, CardInput card,
        CancellationToken cancellationToken)
    {
        if (card.LocationId is { } locationId)
        {
            var active = await ReadAsync(() => dbContext.Locations.AsNoTracking()
                .Where(location => location.Id == locationId)
                .Select(location => (bool?)location.IsActive)
                .SingleOrDefaultAsync(cancellationToken));
            if (active is not true)
            {
                return Answers.LocationInvalid();
            }
        }

        if (card.ClassId is { } classId)
        {
            OrganizationFixedAssetClassOutcomeV1 outcome;
            try
            {
                outcome = await classes.GetAsync(companyId, classId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException)
            {
                outcome = OrganizationFixedAssetClassOutcomeV1.Unavailable;
            }

            switch (outcome)
            {
                case OrganizationFixedAssetClassOutcomeV1.Found:
                    break;
                case OrganizationFixedAssetClassOutcomeV1.Unavailable:
                    throw new OrganizationFixedAssetUnavailableException();
                default:
                    return Answers.ClassInvalid();
            }
        }

        return null;
    }

    private async Task<FixedAssetSnapshot[]> LoadAsync(CancellationToken cancellationToken)
    {
        var cards = await dbContext.FixedAssets.AsNoTracking().ToArrayAsync(cancellationToken);
        if (cards.Length == 0)
        {
            return [];
        }

        var versions = await dbContext.FixedAssetVersions.AsNoTracking().ToArrayAsync(cancellationToken);
        var latest = versions.GroupBy(version => version.FixedAssetId)
            .ToDictionary(group => group.Key, group => group.MaxBy(version => version.Version)!);
        return cards.OrderBy(card => card.Sequence)
            .Select(card => new FixedAssetSnapshot(card, latest.GetValueOrDefault(card.Id)))
            .ToArray();
    }

    private async Task<FixedAssetSnapshot?> LoadOneAsync(Guid fixedAssetId, CancellationToken cancellationToken)
    {
        var card = await dbContext.FixedAssets.AsNoTracking().SingleOrDefaultAsync(row => row.Id == fixedAssetId, cancellationToken);
        if (card is null)
        {
            return null;
        }

        var latest = await dbContext.FixedAssetVersions.AsNoTracking()
            .Where(version => version.FixedAssetId == fixedAssetId)
            .OrderByDescending(version => version.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return new FixedAssetSnapshot(card, latest);
    }

    private static object Image(FixedAssetRow card, FixedAssetVersionRow version) => new
    {
        card.Id,
        card.Number,
        version.Version,
        version.Name,
        version.LocationId,
        version.ClassId,
        version.Custodian,
        version.SerialNumber,
        version.MikroCode,
        version.Status,
        version.AcquiredOn,
        version.AcquisitionAmountText,
        version.AcquisitionCurrencyId,
        version.MoneyProfileId,
        version.MoneyProfileVersion,
    };

    /// <summary>The latest version of a stored card; one without a well-formed version is malformed data (503).</summary>
    private static FixedAssetVersionRow Latest(FixedAssetSnapshot snapshot) =>
        snapshot.Latest is { Version: > 0 } latest && OrganizationFixedAssetStatusesV1.IsStatus(latest.Status)
            && !string.IsNullOrWhiteSpace(latest.Name)
            ? latest
            : throw new OrganizationFixedAssetUnavailableException();

    private Guid RequireContextCompany()
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw new UnauthorizedAccessException();
        }

        return companyContext.CompanyId;
    }

    private async Task<PermissionScope> RequireAsync(string permission, Guid companyId, CancellationToken cancellationToken)
    {
        if (!currentUser.CanAccessCompany(companyId))
        {
            throw new UnauthorizedAccessException();
        }

        var scope = await authorization.GetPermissionScopeAsync(permission, companyId, cancellationToken);
        return scope is { IsGranted: true, IsCompanyWide: true } ? scope : throw new UnauthorizedAccessException();
    }

    /// <summary>The same measurement, fresh from the authority rows (a grant revoked meanwhile is seen).</summary>
    private async Task RequireStillAsync(string permission, Guid companyId, CancellationToken cancellationToken)
    {
        if (!currentUser.CanAccessCompany(companyId))
        {
            throw new UnauthorizedAccessException();
        }

        var scope = await revalidation.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (scope is not { IsGranted: true, IsCompanyWide: true })
        {
            throw new UnauthorizedAccessException();
        }
    }

    private async Task RequireStillAsync(string permission, Guid companyId, OrganizationFixedAssetCommandMetadataV1 metadata,
        CancellationToken cancellationToken)
    {
        RequireCommandContext();
        await RequireStillAsync(permission, companyId, cancellationToken);
        RequireCommandContext();

        void RequireCommandContext()
        {
            if (!currentUser.IsAuthenticated || !companyContext.IsResolved || companyContext.CompanyId != companyId
                || metadata.CompanyId != companyId
                || !currentUser.CanAccessCompany(companyId)
                || !string.Equals(currentUser.UserId, metadata.ActorId, StringComparison.Ordinal))
                throw new UnauthorizedAccessException();
        }
    }

    /// <summary>A read of the store; an unreadable store is <c>settings_provider_unavailable</c> (503), never a 500.</summary>
    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OrganizationFixedAssetUnavailableException)
        {
            throw new OrganizationFixedAssetUnavailableException();
        }
    }

    private void ValidateMetadata(OrganizationFixedAssetCommandMetadataV1 metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!companyContext.IsResolved || metadata.CompanyId != companyContext.CompanyId
            || !string.Equals(metadata.ActorId, currentUser.UserId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel)
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey))
        {
            throw new InvalidOperationException("Demirbaş komut bağlamı geçersiz.");
        }
    }

    private Task<CommandExecution?> FindExecutionAsync(string commandName, string keyHash,
        CancellationToken cancellationToken) =>
        ReadAsync(() => dbContext.CommandExecutions.AsNoTracking()
            .SingleOrDefaultAsync(execution => execution.CommandName == commandName && execution.IdempotencyKeyHash == keyHash,
                cancellationToken));

    private static OrganizationFixedAssetCommandResultV1 Replay(CommandExecution execution, string requestHash,
        OrganizationFixedAssetCommandMetadataV1 metadata)
    {
        if (!string.Equals(execution.ActorId, metadata.ActorId, StringComparison.Ordinal)
            || !string.Equals(execution.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new OrganizationFixedAssetCommandResultV1(Answers.Problem(409,
                    OrganizationFixedAssetProblemCodesV1.IdempotencyConflict,
                    "İşlem anahtarı kullanılmış.", "Bu Idempotency-Key başka bir istekle kullanıldı."),
                false, metadata.CorrelationId);
        }

        var answer = JsonSerializer.Deserialize<OrganizationFixedAssetCommandAnswerV1>(execution.ResponseJson, Json);
        if (answer is null || answer.StatusCode != execution.HttpStatusCode
            || !string.Equals(Outcome(answer), execution.Outcome, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Kalıcı idempotency sonucu demirbaş komut sözleşmesiyle uyumsuz.");
        }

        return new OrganizationFixedAssetCommandResultV1(answer, true, execution.OriginalCorrelationId);
    }

    private void AddExecution(string commandName, OrganizationFixedAssetCommandAnswerV1 answer, string keyHash,
        string requestHash, OrganizationFixedAssetCommandMetadataV1 metadata) =>
        dbContext.CommandExecutions.Add(CommandExecution.Complete(new CommandExecutionData(
            Guid.NewGuid(),
            metadata.CompanyId,
            commandName,
            keyHash,
            requestHash,
            metadata.ActorId,
            Outcome(answer),
            answer.StatusCode,
            JsonSerializer.Serialize(answer, Json),
            metadata.CorrelationId,
            timeProvider.GetUtcNow(),
            CommandExecutionSchemaVersion)));

    /// <summary>Stores a refusal or no-op (no business change) as the key's terminal answer; a same-key winner replays.</summary>
    private async Task<OrganizationFixedAssetCommandResultV1> StoreRefusalAsync(string commandName,
        OrganizationFixedAssetCommandAnswerV1 answer, string keyHash, string requestHash, OrganizationFixedAssetCommandMetadataV1 metadata,
        string permission, Guid companyId, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await RequireStillAsync(permission, companyId, metadata, cancellationToken);
        AddExecution(commandName, answer, keyHash, requestHash, metadata);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return new OrganizationFixedAssetCommandResultV1(answer, false, metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            var winner = await FindExecutionAsync(commandName, keyHash, cancellationToken);
            await RequireStillAsync(permission, companyId, metadata, cancellationToken);
            if (winner is null)
            {
                throw new OrganizationFixedAssetUnavailableException();
            }

            return Replay(winner, requestHash, metadata);
        }
        catch (Exception exception) when (exception is DbUpdateException or SqlException
            or InvalidOperationException { InnerException: DbUpdateException or SqlException })
        {
            // Infrastructure failures do not decide a business conflict or consume the command key.
            dbContext.ChangeTracker.Clear();
            throw new OrganizationFixedAssetUnavailableException();
        }
    }

    /// <summary>
    /// Saves the change with its terminal answer and audit in one unit. A lost race (the code's unique index or the version
    /// primary key) re-reads: a same-key winner replays, otherwise <paramref name="onConflict"/> is stored as the key's answer.
    /// </summary>
    private async Task<OrganizationFixedAssetCommandResultV1> SaveChangeAsync(string commandName,
        OrganizationFixedAssetCommandAnswerV1 answer, string keyHash, string requestHash, OrganizationFixedAssetCommandMetadataV1 metadata,
        OrganizationFixedAssetCommandAnswerV1 onConflict, string permission, Guid companyId, CancellationToken cancellationToken)
    {
        AddExecution(commandName, answer, keyHash, requestHash, metadata);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return new OrganizationFixedAssetCommandResultV1(answer, false, metadata.CorrelationId);
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            var winner = await FindExecutionAsync(commandName, keyHash, cancellationToken);
            await RequireStillAsync(permission, companyId, metadata, cancellationToken);
            if (winner is not null)
            {
                return Replay(winner, requestHash, metadata);
            }

            return await StoreRefusalAsync(commandName, onConflict, keyHash, requestHash, metadata,
                permission, companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateException or SqlException
            or InvalidOperationException { InnerException: DbUpdateException or SqlException })
        {
            // Infrastructure failures do not decide a business conflict or consume the command key.
            dbContext.ChangeTracker.Clear();
            throw new OrganizationFixedAssetUnavailableException();
        }
    }

    private static string Outcome(OrganizationFixedAssetCommandAnswerV1 answer) => answer.Code ?? answer.StatusCode switch
    {
        204 => "Succeeded",
        _ => "Refused",
    };

    /// <summary>
    /// One audit event under the company: the entry as the entity, the previous version in the before-image, the new version
    /// and the person's whole reason in the after-image (<c>reason</c>), a fixed description in the reason column.
    /// </summary>
    private void Audit(string eventName, string action, Guid companyId, Guid entryId, long? versionBefore, long versionAfter,
        PermissionScope scope, string beforeJson, object after, string reason, string description,
        OrganizationFixedAssetCommandMetadataV1 metadata) =>
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            eventName,
            EntityType,
            entryId.ToString("D"),
            action,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            metadata.ActorId,
            Permission,
            scope.RoleCodes,
            beforeJson,
            AfterJson(after, reason),
            description,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));

    private static string AfterJson(object after, string reason)
    {
        var node = JsonSerializer.SerializeToNode(after, Json)!.AsObject();
        node["reason"] = reason;
        return node.ToJsonString(Json);
    }

    private OrganizationFixedAssetCommandResultV1 Done(string command, OrganizationFixedAssetCommandMetadataV1 metadata,
        Guid? fixedAssetId, OrganizationFixedAssetCommandResultV1 result)
    {
        logger.LogInformation(
            "Organization fixed asset command completed. Command={Command} CompanyId={CompanyId} FixedAssetId={FixedAssetId} ActorId={ActorId} CorrelationId={CorrelationId} Status={Status} Code={Code} IsReplay={IsReplay}",
            command, metadata.CompanyId, fixedAssetId, metadata.ActorId, metadata.CorrelationId,
            result.Answer.StatusCode, result.Answer.Code, result.IsReplay);
        return result;
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A version as decimal text: digits only, no sign, no leading zero (other than "0"), within Int64.</summary>
    private static bool TryParseVersion(string? text, long minimum, out long version)
    {
        version = 0;
        return !string.IsNullOrEmpty(text) && text.All(char.IsAsciiDigit) && (text.Length == 1 || text[0] != '0')
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= minimum;
    }


    private static OrganizationFixedAssetCommandResultV1 Unstored(OrganizationFixedAssetCommandAnswerV1 answer,
        OrganizationFixedAssetCommandMetadataV1 metadata) =>
        new OrganizationFixedAssetCommandResultV1(answer, false, metadata.CorrelationId);

    private static class Answers
    {
        public static OrganizationFixedAssetCommandAnswerV1 NoContent() =>
            new OrganizationFixedAssetCommandAnswerV1(204, null, "Kaydedildi.", "Değişiklik kaydedildi.");

        public static OrganizationFixedAssetCommandAnswerV1 Invalid(string detail) =>
            Problem(400, OrganizationFixedAssetProblemCodesV1.RequestInvalid, "İstek geçersiz.", detail);

        public static OrganizationFixedAssetCommandAnswerV1 NotFound() =>
            Problem(404, OrganizationFixedAssetProblemCodesV1.NotFound, "Demirbaş bulunamadı.", "Bu şirkette böyle bir demirbaş kartı yok.");

        public static OrganizationFixedAssetCommandAnswerV1 LocationInvalid() =>
            Problem(409, OrganizationFixedAssetProblemCodesV1.LocationInvalid, "Konum geçersiz.",
                "Konum bu şirketin aktif bir lokasyonu olmalıdır.");

        public static OrganizationFixedAssetCommandAnswerV1 ClassInvalid() =>
            Problem(409, OrganizationFixedAssetProblemCodesV1.ClassInvalid, "Sınıf geçersiz.",
                "Sınıf bu şirketin demirbaş sınıfları listesinde aktif bir kayıt olmalıdır.");

        public static OrganizationFixedAssetCommandAnswerV1 MoneyProfileUnavailable() =>
            Problem(409, OrganizationFixedAssetProblemCodesV1.MoneyProfileUnavailable, "Para profili kullanılamıyor.",
                "Bu para birimi ve tarih için demirbaş alış tutarı para profili Ayarlar'da tanımlı değil ya da şu anda okunamıyor; tutarı boş bırakın, profili tanımlatın veya biraz sonra tekrar deneyin.");

        public static OrganizationFixedAssetCommandAnswerV1 NumberExhausted() =>
            Problem(409, OrganizationFixedAssetProblemCodesV1.NumberExhausted, "Numara aralığı doldu.",
                "Bu şirketin demirbaş numara aralığı doldu; numara biçimi değişikliği gerekir.");

        public static OrganizationFixedAssetCommandAnswerV1 VersionConflict() =>
            Problem(409, OrganizationFixedAssetProblemCodesV1.VersionConflict, "Kart değişmiş.",
                "Kart siz açtıktan sonra değişti; güncel hâlini okuyup yeniden deneyin.");

        public static OrganizationFixedAssetCommandAnswerV1 Problem(int status, string code, string title, string detail) =>
            new OrganizationFixedAssetCommandAnswerV1(status, code, title, detail);
    }
}

using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// Peşin müşteri kuralı, Adım 1 (SENTETIK onay kaydı 22 Aralık 2026, proje; proje 22 Aralık
/// düzeltmeleri): <c>sales.cash-shipment-weighing-difference-cap</c> — the monetary upper bound of the weighbridge difference
/// of a cash (Peşin) customer's shipment, in TL, per company, applied to the shipment total including VAT. Versioned and
/// audited in its own insert-only table (the <c>CompanyPolicyVersions</c> registry has no money column), following the
/// order-approval amount threshold's pattern: decimal amount and scale as written, source kind, decision reference, reason.
/// Management is under the existing <c>settings.sales-approval-thresholds.manage</c> (proje, 22 December; no new
/// permission name, no role grant) with that setting's one-person record. The decided starting value is 10.000 TL; it is
/// recorded as the first version by the authorized person — without a record the provider answers version 0, which is not
/// permissive.
/// </summary>
internal sealed partial class SettingsSalesPolicyAdministration
{
    private const string CapPermission = SettingsSalesPolicyPermissionManifestV1.ApprovalThresholdManage;
    private const string CapEntityType = "Settings.CashShipmentWeighingDifferenceCap";

    /// <summary>The TL money profile the cap's scale is checked against (the Sales order amounts' operation).</summary>
    private const string CapMoneyOperation = ThresholdMoneyOperation;

    public async Task<CashShipmentWeighingDifferenceCapViewV1> GetCashShipmentWeighingDifferenceCapAsync(
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireContextCompany();
        await RequireAsync(CapPermission, companyId, cancellationToken);
        var rows = await ReadAsync(() => database.CashShipmentWeighingDifferenceCapVersions.AsNoTracking()
            .OrderBy(row => row.Version).ToArrayAsync(cancellationToken));
        await RequireStillAsync(CapPermission, companyId, cancellationToken);
        return new CashShipmentWeighingDifferenceCapViewV1(companyId, SettingsCurrencyIdentitiesV1.TurkishLira,
            Text(rows.Length == 0 ? 0 : rows[^1].Version),
            [.. rows.Select(row => new CashShipmentWeighingDifferenceCapVersionViewV1(Text(row.Version),
                SalesPolicyTimelineV1.FormatAmount(row.CapAmount, row.CapAmountScale), row.SourceKind, row.DecisionReference,
                row.RecordedBy, row.RecordedAtUtc, row.Reason))]);
    }

    public async Task<SalesPolicyCommandResultV1> RecordCashShipmentWeighingDifferenceCapAsync(
        RecordCashShipmentWeighingDifferenceCapRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateMetadata(metadata);
        var companyId = RequireContextCompany();
        var scope = await RequireAsync(CapPermission, companyId, cancellationToken);
        if (!TryParseVersion(request.ExpectedVersion, 0, out var expectedVersion))
        {
            return Unstored(Answers.Invalid("Beklenen sürüm (\"0\" veya pozitif tam sayı metni) zorunludur."), metadata);
        }

        if (!SalesPolicyTimelineV1.TryParseAmount(request.Amount, out var amount, out var scale))
        {
            return Unstored(Answers.Invalid(
                $"Kantar farkı üst sınırı 0'dan büyük, başında sıfır olmayan, en çok {SalesPolicyInputLimitsV1.AmountMaximumIntegerDigits} tam ve {SalesPolicyInputLimitsV1.AmountMaximumScale} ondalık basamaklı TL tutar metnidir."),
                metadata);
        }

        if (ReasonRefusal(request.Reason, out var reason) is { } reasonRefusal)
        {
            return Unstored(reasonRefusal, metadata);
        }

        var decisionReference = string.IsNullOrWhiteSpace(request.DecisionReference) ? null : request.DecisionReference.Trim();
        if (decisionReference is { Length: > SalesPolicyInputLimitsV1.DecisionReferenceMaximumLength })
        {
            return Unstored(Answers.Invalid(
                $"Karar referansı en çok {SalesPolicyInputLimitsV1.DecisionReferenceMaximumLength} karakterdir."), metadata);
        }

        var amountText = SalesPolicyTimelineV1.FormatAmount(amount, scale);
        var subject = companyId.ToString("D");
        var keyHash = IdempotencyHash.ComputeKey(metadata.IdempotencyKey);
        var requestHash = IdempotencyHash.ComputePayload(new
        {
            Policy = CashShipmentWeighingDifferenceCapV1.PolicyKey,
            ExpectedVersion = expectedVersion,
            Amount = amountText,
            Reason = reason,
            DecisionReference = decisionReference,
        });
        if (await FindExecutionAsync(CashShipmentWeighingDifferenceCapV1.RecordCommand, keyHash, cancellationToken) is { } existing)
        {
            await RequireStillAsync(CapPermission, companyId, cancellationToken);
            return Done("cash-shipment-cap-record", metadata, subject, Replay(existing, requestHash, metadata));
        }

        var (rows, moneyRows) = await ReadAsync(async () => (
            await database.CashShipmentWeighingDifferenceCapVersions.AsNoTracking().OrderBy(row => row.Version)
                .ToArrayAsync(cancellationToken),
            await MoneyProfileReads.LoadAsync(database, SettingsCurrencyIdentitiesV1.TurkishLira, CapMoneyOperation,
                cancellationToken)));
        var latest = rows.Length == 0 ? null : rows[^1];
        var latestVersion = latest?.Version ?? 0;
        var today = SettingsBusinessDate.Today(timeProvider);
        var profile = ThresholdMoneyProfile(companyId, SettingsCurrencyIdentitiesV1.TurkishLira, moneyRows, today);
        var refusal = latestVersion != expectedVersion ? Answers.VersionConflict()
            : profile is null || !profile.IsActive ? Answers.CurrencyNotServed()
            : scale > profile.Scale ? Answers.AmountScaleExceeded(profile.Scale)
            : null;
        if (refusal is not null)
        {
            await RequireStillAsync(CapPermission, companyId, cancellationToken);
            return Done("cash-shipment-cap-record", metadata, subject, await StoreRefusalAsync(
                CashShipmentWeighingDifferenceCapV1.RecordCommand, refusal, keyHash, requestHash, metadata, cancellationToken));
        }

        if (latest is not null && latest.CapAmount == amount && latest.CapAmountScale == scale)
        {
            // The same value again changes nothing: a stored no-op answer, no version and no audit event.
            await RequireStillAsync(CapPermission, companyId, cancellationToken);
            return Done("cash-shipment-cap-record", metadata, subject, await StoreRefusalAsync(
                CashShipmentWeighingDifferenceCapV1.RecordCommand, Answers.NoContent(), keyHash, requestHash, metadata,
                cancellationToken));
        }

        var version = checked(latestVersion + 1);
        var row = new CashShipmentWeighingDifferenceCapVersionRow
        {
            CompanyId = companyId,
            Version = version,
            CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
            CapAmount = amount,
            CapAmountScale = checked((byte)scale),
            SourceKind = SalesPolicySourceKindsV1.UserMaintained,
            DecisionReference = decisionReference,
            RecordedAtUtc = timeProvider.GetUtcNow(),
            RecordedBy = metadata.ActorId,
            Reason = reason,
        };
        database.CashShipmentWeighingDifferenceCapVersions.Add(row);
        Audit(CapPermission, companyId, CashShipmentWeighingDifferenceCapV1.RecordedEvent, CapEntityType, subject,
            "RecordVersion", latestVersion == 0 ? null : latestVersion, version, scope, new
            {
                CompanyId = companyId,
                Policy = CashShipmentWeighingDifferenceCapV1.PolicyKey,
                row.Version,
                row.CurrencyId,
                Amount = amountText,
                PreviousAmount = latest is null ? null : SalesPolicyTimelineV1.FormatAmount(latest.CapAmount, latest.CapAmountScale),
                row.SourceKind,
                row.DecisionReference,
            }, reason, metadata);
        await RequireStillAsync(CapPermission, companyId, cancellationToken);
        return Done("cash-shipment-cap-record", metadata, subject, await SaveChangeAsync(
            CashShipmentWeighingDifferenceCapV1.RecordCommand, Answers.NoContent(), keyHash, requestHash, metadata,
            Answers.VersionConflict(), cancellationToken));
    }
}

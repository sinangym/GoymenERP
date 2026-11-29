using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>Existing master owners plus actual document witnesses. V2 uses the explicitly declared business day;
/// v1 retains its legacy semantic-proof path. No order, admission, approval, stock or financial event is manufactured.</summary>
public sealed class PurchaseUnorderedAcceptancePrerequisitesV1(ICompanyContext company,
    IPurchaseUnorderedSupplierPortV1 parties, ISettingsPrerequisiteProvider profiles, ISettingsReferenceListReaderV1 references,
    PurchaseUnitVerifier units, IPurchaseUnorderedProductEligibilityPortV1? products = null,
    IPurchaseUnorderedAcceptanceEvidenceReadV1? evidence = null,
    IPurchaseUnorderedAcceptanceDocumentReadV1? documents = null) : IPurchaseUnorderedAcceptancePrerequisitesV1
{
    public async Task ValidateAsync(Guid companyId, RecordPurchaseUnorderedAcceptanceV1 request,
        Func<CancellationToken, Task> requireStill, CancellationToken token) =>
        await ValidateCoreAsync(companyId, request, null, requireStill, token);

    public async Task ValidateOccurrenceAsync(Guid companyId, RecordPurchaseUnorderedAcceptanceV2 request,
        Func<CancellationToken, Task> requireStill, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!PurchaseUnorderedAcceptanceOwnerContractV1.Valid(request)) throw Failure(400);
        await ValidateCoreAsync(companyId, request.Occurrence, request.BusinessDate, requireStill, token);
    }

    private async Task ValidateCoreAsync(Guid companyId, RecordPurchaseUnorderedAcceptanceV1 request,
        DateOnly? declaredBusinessDate, Func<CancellationToken, Task> requireStill, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(requireStill);
        var frozen = PurchaseUnorderedAcceptanceOwnerContractV1.Freeze(request);
        await Fence();
        if (!PurchaseUnorderedAcceptanceOwnerContractV1.Valid(frozen)) throw Failure(400);
        DateOnly day;
        if (declaredBusinessDate is { } declared)
        {
            if (documents is null) throw Failure(503);
            // The Purchasing command records the person's declaration. Documents proves only its attached immutable files.
            foreach (var expected in frozen.ControlEvidence.Prepend(frozen.Evidence))
            {
                var document = await Read(() => documents.ReadAsync(companyId, expected, _ => Fence(), token));
                if (document is null || !Enum.IsDefined(document.Outcome)
                    || document.Outcome != PurchaseUnorderedAcceptanceEvidenceOutcomeV1.Found && document.Facts is not null) throw Failure(503);
                if (document.Outcome != PurchaseUnorderedAcceptanceEvidenceOutcomeV1.Found)
                    throw Failure(document.Outcome == PurchaseUnorderedAcceptanceEvidenceOutcomeV1.Denied ? 403
                        : document.Outcome == PurchaseUnorderedAcceptanceEvidenceOutcomeV1.NotFound ? 404 : 503);
                if (document.Facts is not { } facts || facts.CompanyId != companyId || facts.DocumentId != expected.DocumentId
                    || facts.DocumentVersion != expected.DocumentVersion
                    || !string.Equals(facts.Sha256, expected.Sha256, StringComparison.OrdinalIgnoreCase)) throw Failure(503);
            }
            day = declared;
        }
        else
        {
            if (evidence is null) throw Failure(503);
            var source = await Read(() => evidence.ReadAsync(companyId, frozen, _ => Fence(), token), answer =>
                answer?.Facts is not { } facts ? answer! : answer with { Facts = facts with
                { ControlEvidence = facts.ControlEvidence is null ? null! : Array.AsReadOnly(facts.ControlEvidence.ToArray()) } });
            if (source is null || !Enum.IsDefined(source.Outcome) || source.Outcome != PurchaseUnorderedAcceptanceEvidenceOutcomeV1.Found && source.Facts is not null)
                throw Failure(503);
            if (source.Outcome != PurchaseUnorderedAcceptanceEvidenceOutcomeV1.Found)
                throw Failure(source.Outcome == PurchaseUnorderedAcceptanceEvidenceOutcomeV1.Denied ? 403
                    : source.Outcome == PurchaseUnorderedAcceptanceEvidenceOutcomeV1.NotFound ? 404 : 503);
            if (source.Facts is not { BusinessDate: { } evidencedDay } proof || proof.CompanyId != companyId
                || proof.AcceptanceId != frozen.AcceptanceId || proof.AcceptanceLineId != frozen.AcceptanceLineId
                || proof.SupplierPartyId != frozen.SupplierPartyId || proof.CompanyAccountId != frozen.CompanyAccountId
                || proof.Subject != frozen.Subject || proof.UnitId != frozen.UnitId || proof.AcceptedQuantity != frozen.AcceptedQuantity
                || proof.OccurredAtUtc != frozen.OccurredAtUtc || proof.OccurredAtUtc.Offset != TimeSpan.Zero
                || !SameEvidence(proof.Evidence, frozen.Evidence) || proof.ControlEvidence is null
                || proof.ControlEvidence.Count != frozen.ControlEvidence.Count
                || proof.ControlEvidence.Where((value, index) => !SameEvidence(value, frozen.ControlEvidence[index])).Any()) throw Failure(503);
            day = evidencedDay;
        }

        var supplier = await Read(() => parties.GetAuthorizedAsync(frozen.SupplierPartyId, frozen.CompanyAccountId, token));
        if (supplier is null || !Enum.IsDefined(supplier.Outcome)) throw Failure(503);
        if (supplier.Outcome != PurchasingPartyAccountOutcomeV1.Found)
            throw Failure(supplier.Outcome == PurchasingPartyAccountOutcomeV1.Denied ? 403
                : supplier.Outcome == PurchasingPartyAccountOutcomeV1.NotFound ? 404 : 503);
        if (supplier.Account is not { } account || account.CompanyId != companyId || account.PartyId != frozen.SupplierPartyId
            || account.CompanyAccountId != frozen.CompanyAccountId) throw Failure(503);
        if (!account.PartyIsActive || !account.AccountIsActive || !account.AccountHasSupplierRole) throw Failure(422);
        if (account.PartyVersion != frozen.ExpectedPartyVersion || account.AccountVersion != frozen.ExpectedAccountVersion) throw Failure(409);

        if (frozen.Subject is PurchaseUnorderedGoodsSubjectV1 goods)
        {
            if (products is null) throw Failure(503);
            var product = await Read(() => products.EvaluateAsync(new(goods.ProductId, goods.ProductVersion, frozen.UnitId, day), token),
                answer => answer is null ? null! : answer with { Errors = answer.Errors is null ? null! : Array.AsReadOnly(answer.Errors.ToArray()) });
            if (product is null || !Enum.IsDefined(product.Outcome)) throw Failure(503);
            if (product.Outcome == ProductPurchaseEligibilityOutcomeV1.Denied) throw Failure(403);
            if (product.Outcome == ProductPurchaseEligibilityOutcomeV1.Unavailable) throw Failure(503);
            if (product.Outcome == ProductPurchaseEligibilityOutcomeV1.Refused)
            {
                if (product.Errors is not { Count: > 0 } || product.Errors.Any(x => x is null || string.IsNullOrWhiteSpace(x.Field) || string.IsNullOrWhiteSpace(x.Code))) throw Failure(503);
                throw Failure(product.Errors.Any(x => x.Code == "version_conflict") ? 409 : 422);
            }
            if (product.ProductVersion != goods.ProductVersion || product.Errors is not { Count: 0 }) throw Failure(503);
            _ = PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(frozen.AcceptedQuantity, false, out var quantity);
            // Keep the existing goods kg/piece policy and scale; never reinterpret another unit as kg.
            var verified = await Read(() => units.VerifyAsync(companyId, frozen.UnitId, quantity, day, token));
            if (verified?.Unit is { } unit)
            {
                if (unit.ProfileId != frozen.UnitProfile.ProfileId || unit.ProfileVersion != Text(frozen.UnitProfile.Version)) throw Failure(409);
            }
            else if (declaredBusinessDate is not null && verified?.Code == PurchaseUnitCodes.UnitUnsupported
                && frozen.UnitId != SettingsUnitIdentitiesV1.Kilogram && frozen.UnitId != SettingsUnitIdentitiesV1.Piece)
            {
                // URN-D27: only this declared NOPO occurrence may use Product's approved stockable base-unit proof.
                // The ordered steel verifier and its QuantityUnit/KG semantics are unchanged.
                var baseAnswer = await Read(() => products.EvaluateBaseUnitAsync(new(goods.ProductId, goods.ProductVersion, frozen.UnitId, day), token),
                    answer => answer is null ? null! : answer with { Errors = answer.Errors is null ? null! : Array.AsReadOnly(answer.Errors.ToArray()) });
                if (baseAnswer is null || !Enum.IsDefined(baseAnswer.Outcome) || baseAnswer.Errors is null) throw Failure(503);
                if (baseAnswer.Outcome == ProductPurchaseEligibilityOutcomeV1.Denied) throw Failure(403);
                if (baseAnswer.Outcome == ProductPurchaseEligibilityOutcomeV1.Unavailable) throw Failure(503);
                if (baseAnswer.Outcome == ProductPurchaseEligibilityOutcomeV1.Refused)
                {
                    if (baseAnswer.Proof is not null || baseAnswer.Errors.Count == 0 || baseAnswer.Errors.Any(x => x is null
                        || string.IsNullOrWhiteSpace(x.Field) || string.IsNullOrWhiteSpace(x.Code))) throw Failure(503);
                    throw Failure(baseAnswer.Errors.Any(x => x.Code == "version_conflict") ? 409 : 422);
                }
                if (baseAnswer.Proof is not { } proof || baseAnswer.Errors.Count != 0 || proof.CompanyId != companyId
                    || proof.ProductId != goods.ProductId || proof.ProductVersion != goods.ProductVersion || proof.UnitId != frozen.UnitId
                    || proof.EffectiveOn != day || proof.IsKilogram || proof.QuantityScale is < 0 or > UnitProfileInputLimitsV1.MaximumScale)
                    throw Failure(503);
                if (proof.UnitProfileId != frozen.UnitProfile.ProfileId || proof.UnitProfileVersion != frozen.UnitProfile.Version) throw Failure(409);
                var actual = await Read(() => profiles.GetUnitProfileAsync(frozen.UnitId, day, token));
                if (actual is null || actual.CompanyId != companyId || actual.UnitId != frozen.UnitId || actual.Profile is null
                    || actual.Profile.ProfileId == Guid.Empty || actual.Profile.Version < 1 || actual.IsKilogram
                    || actual.Scale is < 0 or > UnitProfileInputLimitsV1.MaximumScale || string.IsNullOrWhiteSpace(actual.UnitCode)
                    || string.IsNullOrWhiteSpace(actual.DimensionCode)) throw Failure(503);
                if (!actual.IsActive || actual.EffectiveFrom > day || actual.EffectiveThrough is { } until && until < day) throw Failure(422);
                if (actual.Profile != frozen.UnitProfile) throw Failure(409);
                if (actual.Scale != proof.QuantityScale) throw Failure(503);
                if (decimal.Round(quantity, actual.Scale) != quantity) throw Failure(422);
            }
            else throw Failure(verified?.Code == "settings_access_denied" ? 403
                : verified?.Code is "settings_provider_unavailable" or "settings_profile_invalid" ? 503 : 422);
        }
        else if (frozen.Subject is PurchaseUnorderedServiceSubjectV1 service)
        {
            var lookup = await Read(() => references.GetAsync(companyId, SettingsReferenceListKindV1.ServiceType, service.ServiceTypeId, token));
            if (lookup is null || !Enum.IsDefined(lookup.Outcome) || lookup.Outcome == SettingsReferenceListLookupOutcomeV1.Unavailable) throw Failure(503);
            if (lookup.Outcome != SettingsReferenceListLookupOutcomeV1.Found || lookup.Entry is not { Active: true } entry) throw Failure(422);
            if (entry.Id != service.ServiceTypeId) throw Failure(503);
            if (Text(entry.Version) != service.ServiceTypeVersion) throw Failure(409);
            var unit = await Read(() => profiles.GetUnitProfileAsync(frozen.UnitId, day, token));
            if (unit is null || unit.CompanyId != companyId || unit.UnitId != frozen.UnitId || unit.Profile is not { ProfileId: var profileId, Version: > 0 }
                || profileId == Guid.Empty || unit.Scale is < 0 or > 6 || string.IsNullOrWhiteSpace(unit.UnitCode)
                || !unit.IsActive || unit.EffectiveFrom > day || unit.EffectiveThrough is { } through && through < day) throw Failure(503);
            if (unit.Profile != frozen.UnitProfile) throw Failure(409);
            _ = PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(frozen.AcceptedQuantity, false, out var quantity);
            if (decimal.Round(quantity, unit.IsKilogram ? Math.Min(3, unit.Scale) : unit.Scale) != quantity) throw Failure(422);
        }
        else throw Failure(400);
        await Fence();

        async Task Fence()
        {
            token.ThrowIfCancellationRequested();
            if (!Current()) throw Failure(403);
            await requireStill(token); token.ThrowIfCancellationRequested();
            if (!Current()) throw Failure(403);
        }
        bool Current() => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId;
        async Task<T> Read<T>(Func<Task<T>> read, Func<T, T>? capture = null)
        {
            await Fence(); T result;
            try { result = await read(); if (capture is not null) result = capture(result); }
            catch (OperationCanceledException) { throw; }
            catch (SettingsPrerequisiteException error) { await Fence(); throw Failure(error.Code == "settings_access_denied" ? 403 : 503); }
            catch (PurchasingServiceException) { await Fence(); throw; }
            catch { await Fence(); throw Failure(503); }
            await Fence(); return result;
        }
    }

    private static bool SameEvidence(PurchaseAcceptanceDocumentEvidenceV1? left, PurchaseAcceptanceDocumentEvidenceV1 right) =>
        left is not null && left.DocumentId == right.DocumentId && left.DocumentVersion == right.DocumentVersion
        && string.Equals(left.Sha256, right.Sha256, StringComparison.OrdinalIgnoreCase) && left.SourceLineId == right.SourceLineId;
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static PurchasingServiceException Failure(int status) => new(status,
        status == 403 ? "forbidden" : status == 404 ? "not_found" : status == 409 ? PurchasingProblemCodesV1.VersionConflict
            : status == 422 ? "validation_failed" : status == 400 ? "validation_failed" : "service_unavailable");
}

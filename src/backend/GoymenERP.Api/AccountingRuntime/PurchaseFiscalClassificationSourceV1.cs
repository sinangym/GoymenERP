using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>Read-only CLASSIFY-MIN source adaptation over actual Purchasing history and Settings. No producer account
/// choice, new permission or grant. This is whole invoice-line quantity, not a live unallocated stock-share assertion.</summary>
public sealed class PurchaseFiscalClassificationSourceV1(IPurchasingIncomingInvoiceStoreV1 invoices,
    ISettingsPrerequisiteProvider settings, ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority, IAccountingFiscalClassificationPostingStateReaderV1? postings = null, IAccountingFiscalCorrectionPendingSourceReadV1? corrections = null) : IAccountingFiscalClassificationSourceReaderV1, IAccountingFiscalCorrectionDecisionSourceReaderV1
{
    public async Task<IReadOnlyList<AccountingFiscalClassificationSourceV1>?> ReadLinesAsync(Guid companyId, Guid sourceId,
        CancellationToken cancellationToken = default)
    {
        if (!TryActor(companyId, out var actor) || !await Allowed(companyId, actor, cancellationToken)) return null;
        var snapshot = await invoices.FindIncomingInvoiceAsync(sourceId, cancellationToken);
        if (!await Allowed(companyId, actor, cancellationToken) || snapshot is null
            || snapshot.CompanyId != companyId || snapshot.Id != sourceId) return null;
        var invoice = snapshot.Restore();
        if (invoice.Status is not (PurchaseIncomingInvoiceStatus.FinancePending or PurchaseIncomingInvoiceStatus.FinanceAccepted)
            || invoice.FinalizedVersion is not > 0 || invoice.FinalizedVersion > invoice.Version) return null;
        var lines = invoice.Lines.Where(x => x.ProductId != Guid.Empty
            && x.LinePurpose is AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale).ToArray();
        var result = new List<AccountingFiscalClassificationSourceV1>();
        foreach (var line in lines)
        {
            var source = await ReadAsync(companyId, sourceId, line.Id, cancellationToken);
            if (source is null || source.FinalizedVersion != invoice.FinalizedVersion) return null;
            result.Add(source);
        }
        var fresh = await invoices.FindIncomingInvoiceAsync(sourceId, cancellationToken);
        if (!await Allowed(companyId, actor, cancellationToken) || fresh is null || fresh.CompanyId != companyId
            || fresh.Id != sourceId || fresh.Restore().Version != invoice.Version) return null;
        return result.AsReadOnly();
    }

    public Task<AccountingFiscalClassificationSourceV1?> ReadAsync(Guid companyId, Guid sourceId, Guid sourceLineId, CancellationToken cancellationToken = default) =>
        ReadCoreAsync(companyId, sourceId, sourceLineId, false, cancellationToken);
    private async Task<AccountingFiscalClassificationSourceV1?> ReadCoreAsync(Guid companyId, Guid sourceId, Guid sourceLineId, bool correctionDecision, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || sourceId == Guid.Empty || sourceLineId == Guid.Empty
            || !TryActor(companyId, out var actor) || !await Allowed(companyId, actor, cancellationToken, correctionDecision)) return null;
        try
        {
            var snapshot = await invoices.FindIncomingInvoiceAsync(sourceId, cancellationToken);
            if (!await Allowed(companyId, actor, cancellationToken, correctionDecision)) return null;
            if (snapshot is null || snapshot.CompanyId != companyId || snapshot.Id != sourceId) return null;
            // Restore validates the actual recorded/matched/finalized state sequence; a client status flag is insufficient.
            var invoice = snapshot.Restore();
            if (invoice.Status is not (PurchaseIncomingInvoiceStatus.FinancePending or PurchaseIncomingInvoiceStatus.FinanceAccepted)
                || invoice.FinalizedVersion is not > 0 || invoice.FinalizedVersion > invoice.Version) return null;
            var candidates = invoice.Lines.Where(x => x.Id == sourceLineId).ToArray();
            if (candidates.Length != 1) return null;
            var line = candidates[0];
            if (line.ProductId == Guid.Empty || line.UnitId == Guid.Empty || line.Quantity <= 0m
                || line.LinePurpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale)) return null;
            var proof = PurchaseIncomingInvoiceFinalizationV1.FiscalQuantityProof(invoice, line.Id);
            if (proof is null || proof.SourceLineId != line.Id || proof.ProductId != line.ProductId || proof.UnitId != line.UnitId
                || proof.Quantity != line.Quantity || invoice.AdmissionId is not { } admissionId || postings is null) return null;
            var posting = await postings.ReadAsync(companyId, invoice.Id, invoice.FinalizedVersion.Value, admissionId, cancellationToken);
            if (!await Allowed(companyId, actor, cancellationToken, correctionDecision)) return null;
            if (posting is null || posting.CompanyId != companyId || posting.InvoiceId != invoice.Id
                || posting.FinalizedVersion != invoice.FinalizedVersion || posting.SourceDocumentId != admissionId
                || posting.AdmissionVersion < 1 || posting.State is not ("AdmissionWaiting" or "AwaitingPosting" or "Posted")
                || posting.State == "Posted" && (posting.JournalId is null || posting.JournalId != posting.VoucherId)
                || posting.State == "AwaitingPosting" && (posting.VoucherId is null || posting.VoucherVersion is not > 0)) return null;
            var date = invoice.Source.InvoiceDate;
            var profile = await settings.GetUnitProfileAsync(line.UnitId, date, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!await Allowed(companyId, actor, cancellationToken, correctionDecision)) return null;
            if (profile is null || profile.CompanyId != companyId || profile.UnitId != line.UnitId || !profile.IsActive
                || profile.Profile is not { Version: > 0 } version || version.ProfileId == Guid.Empty
                || version.ProfileId != proof.UnitProfileId || version.Version != proof.UnitProfileVersion || profile.Scale != proof.QuantityScale
                || profile.Scale is < 0 or > 28 || profile.IsKilogram && profile.Scale > UnitProfileInputLimitsV1.KilogramMaximumScale
                || profile.EffectiveFrom > date
                || profile.EffectiveThrough is { } through && through < date
                || decimal.Round(line.Quantity, profile.Scale) != line.Quantity) return null;
            return new(companyId, sourceId, sourceLineId, invoice.Version.ToString(CultureInfo.InvariantCulture), line.UnitId,
                proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale, line.Quantity, date, line.ItemType, line.LinePurpose,
                admissionId, invoice.FinalizedVersion, posting,
                new(proof.SourceLineId, proof.ProductId, proof.UnitId, proof.Quantity, proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale), line.LineNo, invoice.Source.OfficialNumber);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return null; }
    }

    public async Task<AccountingFiscalClassificationSourceV1?> ReadForPendingCorrectionAsync(Guid companyId, Guid proposalId, CancellationToken token = default)
    {
        if (corrections is null || !TryActor(companyId, out var actor) || !await Allowed(companyId, actor, token, true)) return null;
        var before = await corrections.ReadPendingSourceAsync(companyId, proposalId, token);
        if (!await Allowed(companyId, actor, token, true) || before is null || before.CompanyId != companyId || before.ProposalId != proposalId) return null;
        var source = await ReadCoreAsync(companyId, before.SourceId, before.SourceLineId, true, token);
        var after = await corrections.ReadPendingSourceAsync(companyId, proposalId, token);
        if (!await Allowed(companyId, actor, token, true) || after != before || source is null || source.SourceVersion != before.ExpectedSourceVersion
            || source.SourceId != before.SourceId || source.SourceLineId != before.SourceLineId || source.PostingState?.State != "Posted") return null;
        return source;
    }

    private bool TryActor(Guid companyId, out Guid actor)
    {
        actor = Guid.Empty;
        return company.IsResolved && company.CompanyId == companyId && user.IsAuthenticated
            && Guid.TryParse(user.UserId, out actor) && actor != Guid.Empty && user.CanAccessCompany(companyId);
    }
    private async Task<bool> Allowed(Guid companyId, Guid actor, CancellationToken token, bool correctionDecision = false)
    {
        if (!TryActor(companyId, out var current) || current != actor) return false;
        var grant = await authority.RevalidatePermissionScopeAsync(correctionDecision ? AccountingFiscalCorrectionRulesV1.ApprovePermission : AccountingPostingAccountMappingPermissionNamesV1.Read, companyId, token);
        token.ThrowIfCancellationRequested();
        if (!correctionDecision && grant is not { IsGranted: true, IsCompanyWide: true })
            grant = await authority.RevalidatePermissionScopeAsync(AccountingFiscalClassificationPermissionNamesV1.Manage, companyId, token);
        token.ThrowIfCancellationRequested();
        return grant is { IsGranted: true, IsCompanyWide: true } && TryActor(companyId, out current) && current == actor;
    }
}

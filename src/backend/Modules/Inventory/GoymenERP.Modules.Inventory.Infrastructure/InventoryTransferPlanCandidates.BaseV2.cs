using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;

namespace GoymenERP.Modules.Inventory.Infrastructure;

internal sealed record InventoryTransferPlanCandidateRecordV2(InventoryLabelPhysicalRecordV2 Physical, bool HasActiveAllocation);
internal sealed record InventoryTransferPlanCandidateWindowV2(IReadOnlyList<InventoryTransferPlanCandidateRecordV2> Records, bool HasMore);
internal interface IInventoryTransferPlanCandidateReaderV2
{
    Task<InventoryTransferPlanCandidateWindowV2> SearchBaseAsync(Guid companyId, string? query, int limit, CancellationToken token);
}

internal sealed partial class InventoryTransferPlanCandidates
{
    public async Task<InventoryTransferPlanCandidatesV2> SearchBaseAsync(string? query, int limit = 25, CancellationToken token = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        var actor = user.UserId;
        try
        {
            await CandidateFenceAsync(companyId, actor, token);
            var q = query?.Trim();
            if (q?.Length > MaterialLabel.MaximumCodeLength || q?.Any(char.IsControl) == true || limit is < 1 or > 100)
                throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
            q = string.IsNullOrWhiteSpace(q) ? null : q;
            if (baseSource is null) throw Unavailable();
            var window = await baseSource.SearchBaseAsync(companyId, q, limit, token);
            await CandidateFenceAsync(companyId, actor, token);
            if (window.Records is null || window.Records.Count > limit || window.HasMore && window.Records.Count != limit
                || window.Records.Select(record => record.Physical.Label.Id).Distinct().Count() != window.Records.Count) throw Unavailable();
            var items = window.Records.Select(record =>
            {
                var physical = InventoryLabelDetailService.PhysicalView(record.Physical, companyId, record.Physical.Label.Id);
                if (physical.QuantityKind != "BaseUnit" || physical.UnitProfileId is null || physical.UnitProfileVersion is null
                    || physical.QuantityScale is null || physical.PhysicalQuantity == "0") throw Unavailable();
                return new InventoryTransferPlanCandidateV2(physical, record.HasActiveAllocation);
            }).ToArray();
            await CandidateFenceAsync(companyId, actor, token);
            return new(companyId, q, limit, items, window.HasMore);
        }
        catch (OperationCanceledException) { throw; }
        catch (InventoryTransferException) { throw; }
        catch (InventoryLabelDetailException error)
        {
            await CandidateFenceAsync(companyId, actor, token);
            throw error.StatusCode == 409 ? new InventoryTransferException(409, InventoryTransferCodesV1.LabelVersionConflict) : Unavailable();
        }
        catch { await CandidateFenceAsync(companyId, actor, token); throw Unavailable(); }
    }

    private async Task CandidateFenceAsync(Guid companyId, string? actor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Same();
        PermissionScope scope;
        try { scope = await authority.RevalidatePermissionScopeAsync(InventoryPermissionManifestV1.StockTransferWrite, companyId, token); }
        catch (OperationCanceledException) { throw; }
        catch { Same(); throw Unavailable(); }
        Same();
        if (!scope.IsGranted || !scope.IsCompanyWide) throw new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden);
        void Same()
        {
            token.ThrowIfCancellationRequested();
            if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId || !user.IsAuthenticated
                || string.IsNullOrWhiteSpace(actor) || user.UserId != actor || !user.CanAccessCompany(companyId))
                throw new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden);
        }
    }
}

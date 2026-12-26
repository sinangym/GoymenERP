using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// What Inventory still waits for in a range of days, both ends included. Inventory counts its own records; Accounting reads none of its tables.
/// </summary>
public interface IAccountingInventoryPeriodWaitReadPortV1
{
    /// <summary>Null means the numbers cannot be read now. It is never answered as zero.</summary>
    Task<AccountingInventoryPeriodWaitsV1?> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}

/// <param name="InvoicesAwaitingDifference">Purchase invoices dated in the range whose price difference is not settled, because goods are still on the way.</param>
/// <param name="ReceiptsWithoutClass">Goods receipts of the range for which no stock class was chosen.</param>
public sealed record AccountingInventoryPeriodWaitsV1(Guid CompanyId, DateOnly From, DateOnly To, int InvoicesAwaitingDifference, int ReceiptsWithoutClass);

/// <summary>What is still waiting in a period, told before it is closed. Information only: it stops nothing. Null is "could not be read".</summary>
/// <param name="DocumentsWithoutVoucher">Documents of the period that wait for their voucher; those Mikro makes are not counted.</param>
/// <param name="DocumentsWithoutDay">Waiting documents whose day cannot be read; they may belong to this period.</param>
/// <param name="VouchersAwaitingApproval">Prepared source vouchers of the period that nobody approved; those Mikro makes are not counted.</param>
/// <param name="DraftsAwaitingApproval">Vouchers a person prepared for a day of the period that are neither approved nor rejected.</param>
/// <param name="CostsAwaitingVoucher">Stock costs of the period without a posted voucher; those Mikro makes are not counted. Null when one of them cannot be read.</param>
public sealed record AccountingPeriodWaitsViewV1(Guid CompanyId, Guid PeriodId, DateOnly StartsOn, DateOnly EndsOn, int DocumentsWithoutVoucher,
    int DocumentsWithoutDay, int VouchersAwaitingApproval, int? InvoicesAwaitingDifference, int? ReceiptsWithoutClass,
    int DraftsAwaitingApproval, int? CostsAwaitingVoucher);

public interface IAccountingPeriodWaitsStoreV1
{
    /// <summary>Null when the company has no such period.</summary>
    Task<AccountingPeriodWaitsViewV1?> ReadAsync(Guid periodId, CancellationToken cancellationToken = default);
}

public static class AccountingPeriodWaitsRulesV1
{
    private static readonly JsonSerializerOptions CostJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    /// <summary>The day a held document belongs to; null when its content does not say it.</summary>
    public static DateOnly? Day(string documentKind, string? heldJson, Guid companyId, Guid sourceDocumentId)
    {
        if (AccountingStockEventHoldV1.IsKind(documentKind)) return AccountingStockEventHoldV1.Day(heldJson, companyId, sourceDocumentId);
        var day = documentKind == AccountingWaitingInventoryCostV1.DocumentKind
            ? AccountingWaitingInventoryCostV1.Thaw(heldJson, companyId) is { } sale ? AccountingCostComparisonRulesV1.Day(sale.OccurredAtUtc) : default
            : AccountingWaitingSourceDocumentV1.Thaw(heldJson, companyId, sourceDocumentId)?.DocumentDate ?? default;
        return day == default ? null : day;
    }

    /// <summary>The day the voucher of a stored cost proposal falls on: the prepared one, else the invoice's. Null when its content does not say it.</summary>
    public static DateOnly? CostDay(string? viewJson, Guid companyId, Guid proposalId)
    {
        try
        {
            var view = string.IsNullOrWhiteSpace(viewJson) ? null : JsonSerializer.Deserialize<AccountingInventoryCostProposalV1>(viewJson, CostJson);
            var day = view is null || view.CompanyId != companyId || view.ProposalId != proposalId ? default : view.Preparation?.AccountingDate ?? view.InvoiceDate;
            return day == default ? null : day;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An answer for another company or other days, or a negative count, is not an answer.</summary>
    public static AccountingInventoryPeriodWaitsV1? Trusted(AccountingInventoryPeriodWaitsV1? answer, Guid companyId, DateOnly from, DateOnly to) =>
        answer is { InvoicesAwaitingDifference: >= 0, ReceiptsWithoutClass: >= 0 } && answer.CompanyId == companyId && answer.From == from && answer.To == to ? answer : null;
}

public sealed class AccountingPeriodWaitsServiceV1(IAccountingPeriodWaitsStoreV1 store, IErpAuthorityRevalidationService authority,
    ICompanyContext company, ICurrentUser user)
{
    public async Task<AccountingApiResult<AccountingPeriodWaitsViewV1>> ReadAsync(Guid periodId, CancellationToken cancellationToken = default)
    {
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        var actor = user.UserId;
        if (!await Allowed()) return new(AccountingApiStatus.Denied, null, false, null);
        var view = await store.ReadAsync(periodId, cancellationToken);
        if (!await Allowed() || view is not null && view.CompanyId != companyId) return new(AccountingApiStatus.Denied, null, false, null);
        return view is null ? new(AccountingApiStatus.NotFound, null, false, null) : new(AccountingApiStatus.Ok, view, false, null);

        bool Current() => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId
            && user.IsAuthenticated && actor is not null && user.UserId == actor && user.CanAccessCompany(companyId);
        async Task<bool> Allowed()
        {
            if (!Current()) return false;
            var result = await authority.RevalidatePermissionScopeAsync(AccountingPermissionManifestV1.PeriodsRead, companyId, cancellationToken);
            return Current() && result.IsGranted && result.IsCompanyWide;
        }
    }
}

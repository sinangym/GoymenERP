namespace GoymenERP.Modules.Accounting.Application;

public sealed record AccountingFiscalClassificationWorkspaceShareV1(string Purpose, string Quantity);
public sealed record AccountingFiscalClassificationWorkspaceLineV1(Guid SourceId, Guid SourceLineId, string SourceVersion,
    string AdmissionVersion, string ClassificationVersion, Guid UnitId, Guid UnitProfileId, string UnitProfileVersion,
    int QuantityScale, string SourceQuantity, string State, IReadOnlyList<AccountingFiscalClassificationWorkspaceShareV1> Shares,
    string? SourceInvoiceNumber = null, int? SourceLineNumber = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Guid? VoucherId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? VoucherVersion = null);
public sealed record AccountingFiscalClassificationWorkspaceV1(Guid CompanyId,
    IReadOnlyList<AccountingFiscalClassificationWorkspaceLineV1> Lines, int? NextOffset);

public sealed partial class AccountingFiscalClassificationServiceV1
{
    public async Task<AccountingApiResult<AccountingFiscalClassificationWorkspaceV1>> WorkspaceAsync(int offset, CancellationToken token = default)
    {
        if (offset is < 0 or > 10000) return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.IsAuthenticated
            || !Guid.TryParse(user.UserId, out var actor) || actor == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
            return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);
        var captured = company.CompanyId; var actorId = user.UserId;
        async Task Fence(CancellationToken ct)
        {
            var grant = await authority.RevalidatePermissionScopeAsync(AccountingFiscalClassificationPermissionNamesV1.Manage, captured, ct);
            ct.ThrowIfCancellationRequested();
            if (grant is not { IsGranted: true, IsCompanyWide: true } || !company.IsResolved || company.CompanyId != captured
                || !user.IsAuthenticated || user.UserId != actorId || !user.CanAccessCompany(captured)) throw new Denied();
        }
        try
        {
            await Fence(token);
            var result = await store.WorkspaceAsync(offset, Fence, token);
            await Fence(token);
            if (result.CompanyId != captured) return new(AccountingApiStatus.Unavailable, null, false, null);
            return new(AccountingApiStatus.Ok, result, false, null);
        }
        catch (Denied) { return new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied); }
        catch (Exception error) when (error is not OperationCanceledException)
        { return new(AccountingApiStatus.Unavailable, null, false, null); }
    }
}

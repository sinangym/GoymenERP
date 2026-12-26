using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>FNS-D51/KIM-D49: Finance consumes the existing company's ExpenseType list; no seed, copy or fallback.</summary>
public sealed class SettingsFinanceExpenseItemCatalog(ICompanyContext company, ICurrentUser user,
    ISettingsReferenceListReaderV1? references = null) : IFinanceExpenseItemCatalog
{
    public IReadOnlyList<ExpenseItemView> Items => throw new InvalidOperationException("The owner expense catalog requires an asynchronous scoped read.");

    public async Task<ReadResult<ExpenseItemCatalogView>> ReadAsync(FinanceContext context, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context); token.ThrowIfCancellationRequested();
        var actor = context.ActorId;
        if (!Same()) return new(ReadOutcome.Denied, null);
        if (references is null) return new(ReadOutcome.Unavailable, null);
        SettingsReferenceListV1? answer;
        try { answer = await references.ListAsync(context.CompanyId, SettingsReferenceListKindV1.ExpenseType, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (SettingsPrerequisiteException error)
        {
            token.ThrowIfCancellationRequested();
            return new(!Same() || error.Code == SettingsReferenceListProblemCodesV1.AccessDenied ? ReadOutcome.Denied : ReadOutcome.Unavailable, null);
        }
        catch
        {
            token.ThrowIfCancellationRequested();
            return new(Same() ? ReadOutcome.Unavailable : ReadOutcome.Denied, null);
        }
        token.ThrowIfCancellationRequested();
        if (!Same()) return new(ReadOutcome.Denied, null);
        // Snapshot external collections before any consumer's later asynchronous authority check can mutate them.
        var entries = answer?.Entries?.ToArray();
        if (answer is null || answer.CompanyId != context.CompanyId || answer.Kind != SettingsReferenceListKindV1.ExpenseType
            || !answer.Enabled || entries is null || entries.Any(x => x is null || x.Id == Guid.Empty || x.Version <= 0
                || !ReferenceListRulesV1.IsCode(x.Code) || !ReferenceListRulesV1.IsStoredName(x.Name)
                || (x.Purpose is not null && !SettingsReferenceListPurposesV1.IsKnown(x.Purpose)))
            || entries.Count(x => x.Purpose == SettingsReferenceListPurposesV1.CardStatementPayment) > 1
            || entries.Select(x => x.Id).Distinct().Count() != entries.Length
            || entries.Select(x => x.Code).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            return new(ReadOutcome.Unavailable, null);
        var items = entries.Where(x => x.Active).Select(x => new ExpenseItemView(x.Id, x.Code)
        {
            DisplayName = x.Name, IsCardStatementPayment = x.Purpose == SettingsReferenceListPurposesV1.CardStatementPayment,
        }).ToArray();
        token.ThrowIfCancellationRequested();
        return Same() ? new(ReadOutcome.Found, new(context.CompanyId, Array.AsReadOnly(items))) : new(ReadOutcome.Denied, null);

        bool Same() => company.IsResolved && company.CompanyId != Guid.Empty && company.CompanyId == context.CompanyId
            && user.IsAuthenticated && !string.IsNullOrWhiteSpace(actor) && user.UserId == actor && user.CanAccessCompany(context.CompanyId);
    }
}

using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

public sealed partial class SalesDraftService
{
    /// <summary>YOL-D23 as Sinan settled it on 2026-12-02 (PR #1210, Issue #1189; Sinan 5750987986 point 2): only the
    /// immutable preparer is excluded and needs another approver. A submitter or contributor holding the approve name
    /// decides. The detail's IsOwnDecisionRestricted is this same fact for every persona (proje kuralı: the
    /// server refuses every preparer's approve/reject, so the screen must not offer them to anyone who prepared the order).</summary>
    private static bool IsPreparer(Scope scope,SalesOrderDraft draft) => IsOwn(scope,draft);
}

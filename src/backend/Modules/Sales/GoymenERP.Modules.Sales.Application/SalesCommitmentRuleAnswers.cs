using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// A6 (K3 review p2-a/p2-b, 20 Dec 2026): the one answer of a domain rule refusal on the bağlantı and shipment request commands, so
/// no code reaches the wire that the routes do not declare.
/// <list type="bullet">
/// <item>A reason that is missing or too long, too many revisions and a duplicate id are input faults: 422 <c>validation_failed</c>
/// on the field (the revision withdrawal's shape), never a raw rule code.</item>
/// <item>A line of another company (<see cref="SalesRuleCodes.SnapshotCompanyMismatch"/>) cannot be read under the company filter: it
/// is an integrity fault, answered as the code-less 503, never a 422 on <c>quantity</c>.</item>
/// <item>Every other rule keeps its declared 422 code on its field.</item>
/// </list>
/// </summary>
internal static class SalesCommitmentRuleAnswers
{
    public static SalesDraftServiceException Of(SalesRuleException exception, string field) => exception.Code switch
    {
        SalesRuleCodes.SnapshotCompanyMismatch => new SalesDraftServiceException(503, "service_unavailable"),
        SalesRuleCodes.ContractReasonRequired or SalesRuleCodes.ContractReasonTooLong =>
            new SalesDraftServiceException(422, "validation_failed", [new("reason", exception.Code)]),
        SalesRuleCodes.TooManyLines or SalesRuleCodes.DuplicateLineId =>
            new SalesDraftServiceException(422, "validation_failed", [new(field, exception.Code)]),
        _ => new SalesDraftServiceException(422, exception.Code, [new(field, exception.Code)]),
    };
}

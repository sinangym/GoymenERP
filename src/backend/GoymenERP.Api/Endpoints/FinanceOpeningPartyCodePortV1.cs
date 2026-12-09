using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// YOL-D76: adapts Cari's opening code resolver to Finance's opening seam. The Cari owner measures its own read authority
/// (<c>counterparty.parties.read</c>) before and after the read; Finance owns whether an account is eligible for a limit.
/// A Cari refusal is 403 and any other owner fault 503 (<c>credit_limit_opening_batch_owner_unavailable</c>); codes are
/// passed in chunks the owner accepts.
/// </summary>
public sealed class FinanceOpeningPartyCodePortV1(ICounterpartyOpeningPartyCodeResolverV1 resolver) : IFinanceOpeningPartyCodePortV1
{
    public async Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var answers = new List<FinanceOpeningPartyCodeV1>();
        foreach (var chunk in codes.Distinct(StringComparer.Ordinal).Chunk(CounterpartyOpeningPartyCodeV1.MaximumCodes))
        {
            IReadOnlyList<CounterpartyOpeningPartyCodeV1> resolved;
            try
            {
                resolved = await resolver.ResolveAsync(chunk, cancellationToken);
            }
            catch (UnauthorizedAccessException exception)
            {
                throw new FinanceCreditLimitOpeningBatchException(403, "forbidden", innerException: exception);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable,
                    innerException: exception);
            }

            foreach (var answer in resolved)
            {
                var match = answer.MatchedBy switch
                {
                    CounterpartyOpeningPartyCodeV1.MatchedByPartyCode => FinanceOpeningPartyCodeMatchV1.PartyCode,
                    CounterpartyOpeningPartyCodeV1.MatchedBySalesIntegrationCode => FinanceOpeningPartyCodeMatchV1.SalesCode,
                    CounterpartyOpeningPartyCodeV1.MatchedByPurchaseIntegrationCode => FinanceOpeningPartyCodeMatchV1.PurchaseCode,
                    _ => throw new FinanceCreditLimitOpeningBatchException(503, FinanceCreditLimitOpeningBatchCodesV1.OwnerUnavailable),
                };
                answers.Add(new FinanceOpeningPartyCodeV1(answer.Code, match, answer.PartyId, answer.PartyCode, answer.LegalName,
                    answer.PartyIsActive, answer.CompanyAccountId, answer.AccountIsActive,
                    answer.Roles.Contains(CounterpartyOpeningPartyCodeV1.CustomerRole, StringComparer.Ordinal),
                    answer.Roles.Contains(CounterpartyOpeningPartyCodeV1.SupplierRole, StringComparer.Ordinal)));
            }
        }

        return answers;
    }
}

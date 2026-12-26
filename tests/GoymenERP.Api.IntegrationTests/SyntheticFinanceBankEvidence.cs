using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SENTETIK: explicit trusted-fixture evidence, never a production issuer or bank API adapter.</summary>
internal sealed class SyntheticFinanceBankEvidence : IFinanceBankTransactionEvidenceV1
{
    public Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context,
        FinanceBankTransactionRequestV1 request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<FinanceVerifiedBankTransactionV1?>(context.CompanyId == request.CompanyId
            ? new(request, $"SENTETIK-BANK-{request.SourceKind}-{request.SourceId:D}-{request.BankAccountId:D}", request.SourceId, "1", ConfirmedBy: "SENTETIK-bank-confirmer") : null);
    }
}

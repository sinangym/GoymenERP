using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Unknown_bank_evidence_over_HTTP_preserves_draft_and_attempt_then_same_key_verified_retry_and_replay_are_single()
    {
        var evidence = new ControlledBankEvidence();
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>(); services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>(); services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceBankTransactionEvidenceV1>(); services.AddSingleton<IFinanceBankTransactionEvidenceV1>(evidence);
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead,
            FinancePermissionNames.AmountRead, FinancePermissionNames.Record, "finance.bank-account.read");
        using var client = run.Client(Proposer, CompanyA);
        using var saved = await client.SendAsync(Post(FinanceEndpoints.DraftsPath, "bank-proof-draft",
            Guid.NewGuid().ToString("N"), Save(bank, Party, draftId: null, expectedVersion: null)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
        var sourceId = source.GetProperty("id").GetGuid();
        var request = new RecordRequest(sourceId, source.GetProperty("version").GetString()!);
        var path = $"{FinanceEndpoints.ManualReceiptsPath}/{sourceId:D}/record";
        var correlation = Guid.NewGuid().ToString("N");
        using (var unavailable = await client.SendAsync(Post(path, "bank-proof-record", correlation, request)))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT Stage FROM finance.ReceiptDrafts WHERE Id=@id", ("@id", sourceId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE SourceId=@id", ("@id", sourceId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", sourceId)));
        evidence.Available = true;
        using (var accepted = await client.SendAsync(Post(path, "bank-proof-record", correlation, request)))
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        evidence.Available = false;
        using (var replay = await client.SendAsync(Post(path, "bank-proof-record", Guid.NewGuid().ToString("N"), request)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode); AssertReplayOf(replay, correlation);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE SourceId=@id", ("@id", sourceId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", sourceId)));
    }

    private sealed class ControlledBankEvidence : IFinanceBankTransactionEvidenceV1
    {
        public bool Available { get; set; }
        private readonly SyntheticFinanceBankEvidence synthetic = new();
        public Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context,
            FinanceBankTransactionRequestV1 request, CancellationToken token) => Available
                ? synthetic.ReadVerifiedAsync(context, request, token) : Task.FromResult<FinanceVerifiedBankTransactionV1?>(null);
    }
}

using System.Net;
using System.Text.Json;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-078: the accounts were mapped while the admission gate was closed, so nothing offered the waiting 1,000 cash receipt. A person
    /// with the draft permission offers it again: closed gate 503, then one draft; the same key answers it again and a new key finds nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_waiting_document_is_offered_again_by_a_permitted_person_and_makes_one_draft()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var gate = run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue;
        await DeliverMovementAsync(run, "receipt", "Cash", MovementCash, "1000.00");
        gate.InboxAdmissionEnabled = false;
        await ActivateMovementMappingAsync(run);
        var document = await run.ScalarAsync<Guid>("SELECT SourceDocumentId FROM accounting.SourceDocumentAdmissions WHERE Status = 1");
        var key = Key("waiting-retry");

        Assert.Equal(HttpStatusCode.Forbidden, (await RetryAsync(Checker, document, key)).Status);
        await run.GrantAsync(Preparer, NormalJournalPermissionNamesV1.DraftCreate);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await RetryAsync(Preparer, document, key)).Status);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));

        gate.InboxAdmissionEnabled = true;
        var first = await RetryAsync(Preparer, document, key);
        var again = await RetryAsync(Preparer, document, key);
        Assert.Equal((HttpStatusCode.OK, false, HttpStatusCode.OK, true), (first.Status, first.Replayed, again.Status, again.Replayed));
        Assert.Equal(first.Body, again.Body);
        using var answer = JsonDocument.Parse(first.Body);
        Assert.Equal("drafted", answer.RootElement.GetProperty("outcome").GetString());
        Assert.Equal(await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts"),
            answer.RootElement.GetProperty("voucherDraftId").GetGuid());

        Assert.Equal(HttpStatusCode.Conflict, (await RetryAsync(Preparer, Guid.NewGuid(), key)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await RetryAsync(Preparer, document, Key("waiting-retry"))).Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));

        async Task<(HttpStatusCode Status, bool Replayed, string Body)> RetryAsync(string user, Guid id, string idempotencyKey)
        {
            using var client = run.Client(user);
            using var request = Command(HttpMethod.Post, $"/api/v1/accounting/source-vouchers/waiting/{id}/retry", idempotencyKey);
            using var response = await client.SendAsync(request);
            return (response.StatusCode, response.Headers.Contains("Idempotency-Replayed"), await response.Content.ReadAsStringAsync());
        }
    }
}

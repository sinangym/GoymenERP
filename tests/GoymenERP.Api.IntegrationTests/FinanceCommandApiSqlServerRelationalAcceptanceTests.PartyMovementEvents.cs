using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-078 over HTTP and real SQL (SENTETIK data only): a recorded bank receipt, its approved reversal and a recorded bank
/// payment each write exactly one party movement event in the same save as their money event; a replay of the same key
/// writes none; the outbox's unique key refuses a second event for the same fact. The receipt event names the receipt's
/// own id, the same id the request-time Accounting reader resolves, so the two paths name one source.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Party_receipt_reversal_and_payment_publish_one_outbox_event_each_in_their_own_save_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, FinancePermissionNames.ReversePropose, "finance.bank-account.read");
        await run.GrantAsync(Approver, CompanyA,
            FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead, FinancePermissionNames.ReverseApprove);
        // FNS-D237: a third person proposes the receipt reversal, so recorder, reversal preparer and approver all differ.
        await run.GrantAsync(TestUsers.GroupAdmin, CompanyA, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.ReversePropose);
        using var reverser = run.Client(TestUsers.GroupAdmin, CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        Guid receiptId;
        string receiptVersion;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-ag078-receipt-save",
                   Guid.NewGuid().ToString("N"), Save(bank, Party, draftId: null, expectedVersion: null))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
            receiptId = source.GetProperty("id").GetGuid();
            receiptVersion = source.GetProperty("version").GetString()!;
        }
        var record = new RecordRequest(receiptId, receiptVersion);
        foreach (var attempt in new[] { "first", "replay" })
        {
            using var recorded = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{receiptId:D}/record",
                "SENTETIK-ag078-receipt-record", Guid.NewGuid().ToString("N"), record));
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
            receiptVersion = (await Json(recorded)).GetProperty("resource").GetProperty("source").GetProperty("version").GetString()!;
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.MoneyEvents WHERE SourceId = @s AND Kind = 1", ("@s", receiptId)));
        var receiptEvent = await SingleEventAsync(run, FinancePartyMovementEventsV1.PartyReceiptRecorded, receiptId);
        Assert.Equal(receiptId, receiptEvent.GetProperty("sourceId").GetGuid());
        Assert.Equal(receiptVersion, receiptEvent.GetProperty("sourceVersion").GetString());
        Assert.Equal("receipt", receiptEvent.GetProperty("sourceKind").GetString());
        Assert.Equal("Bank", receiptEvent.GetProperty("treasury").GetProperty("kind").GetString());
        Assert.Equal(bank, receiptEvent.GetProperty("treasury").GetProperty("accountId").GetGuid());
        Assert.Equal("NotApplicable", receiptEvent.GetProperty("tlEquivalent").GetProperty("state").GetString());
        Assert.Equal(receiptEvent.GetProperty("money").GetProperty("amount").GetString(),
            receiptEvent.GetProperty("tlEquivalent").GetProperty("amount").GetString());

        // The request-time reader resolves a receipt by this id (FinanceManualReceiptNormalJournalSourceProviderV1); the event
        // names the same id and version, so both paths point at one source and Accounting can keep one draft for it.
        using (var detail = await maker.GetAsync($"{FinanceEndpoints.ManualReceiptsPath}/{receiptId:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            var source = (await Json(detail)).GetProperty("source");
            Assert.Equal(receiptEvent.GetProperty("sourceId").GetGuid(), source.GetProperty("id").GetGuid());
            Assert.Equal(receiptEvent.GetProperty("sourceVersion").GetString(), source.GetProperty("version").GetString());
        }

        // The outbox key refuses a second event for the same fact even outside the command path.
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "INSERT INTO finance.OutboxMessages (Id, CompanyId, AggregateId, AggregateVersion, EventType, SchemaVersion, "
            + "PayloadJson, OccurredAtUtc, CorrelationId) SELECT NEWID(), CompanyId, AggregateId, AggregateVersion, EventType, "
            + "SchemaVersion, PayloadJson, OccurredAtUtc, CorrelationId FROM finance.OutboxMessages WHERE AggregateId = @s; "
            + "SELECT 0", ("@s", receiptId)));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });

        Guid proposalId;
        string proposalVersion;
        using (var proposed = await reverser.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{receiptId:D}/reversal-proposals",
                   "SENTETIK-ag078-reversal-propose", Guid.NewGuid().ToString("N"),
                   new ProposeReversalRequest(receiptId, receiptVersion, new DateOnly(2026, 9, 19), "SENTETIK-yanlis-tahsilat"))))
        {
            Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
            var resource = (await Json(proposed)).GetProperty("resource");
            proposalId = resource.GetProperty("id").GetGuid();
            proposalVersion = resource.GetProperty("version").GetString()!;
        }
        foreach (var attempt in new[] { "first", "replay" })
        {
            using var approved = await checker.SendAsync(Post($"{FinanceEndpoints.ReversalProposalsPath}/{proposalId:D}/approval",
                "SENTETIK-ag078-reversal-approve", Guid.NewGuid().ToString("N"), new ApproveReversalRequest(proposalId, proposalVersion)));
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        }
        var reversalSourceId = await run.ScalarAsync<Guid>(
            "SELECT SourceId FROM finance.MoneyEvents WHERE Kind = 2 AND SourceId <> @s AND PartyId = @p AND CompanyId = @c",
            ("@s", receiptId), ("@p", Party), ("@c", CompanyA));
        var reversalEvent = await SingleEventAsync(run, FinancePartyMovementEventsV1.PartyReceiptReversed, reversalSourceId);
        Assert.Equal(receiptId, reversalEvent.GetProperty("reversesSourceId").GetGuid());
        Assert.Equal(receiptVersion, reversalEvent.GetProperty("reversesSourceVersion").GetString());
        Assert.Equal("2026-09-19", reversalEvent.GetProperty("economicDay").GetString());
        // FNS-D237: the receipt's recorder (A), the reversal's proposer (B) and its approver (C) are carried apart.
        var people = await run.ScalarAsync<string>("SELECT CONCAT(d.RecordedBy COLLATE Latin1_General_100_BIN2, '|', p.ProposedBy COLLATE Latin1_General_100_BIN2, '|', p.DecidedBy COLLATE Latin1_General_100_BIN2) FROM finance.ReversalProposals p "
            + "JOIN finance.ReceiptDrafts d ON d.Id = p.OriginalSourceId WHERE p.OriginalSourceId = @s", ("@s", receiptId));
        var expected = people.Split('|');
        Assert.Equal(3, expected.Distinct().Count());
        Assert.Equal((expected[0], expected[1], expected[2]), (reversalEvent.GetProperty("reversesRecordedBy").GetString(),
            reversalEvent.GetProperty("preparedBy").GetString(), reversalEvent.GetProperty("recordedBy").GetString()));
        Assert.False(reversalEvent.TryGetProperty("reversesPreparedBy", out _)); // The recorder also prepared the receipt.

        Guid paymentId;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-ag078-payment-save",
                   Guid.NewGuid().ToString("N"), PaymentSave(bank, linkedDocument: null))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            paymentId = (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }
        using (var approved = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentId:D}/approval",
                   "SENTETIK-ag078-payment-approve", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(paymentId, "1"))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        }
        foreach (var attempt in new[] { "first", "replay" })
        {
            using var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentId:D}/record",
                "SENTETIK-ag078-payment-record", Guid.NewGuid().ToString("N"),
                new RecordManualBankPaymentRequest(paymentId, "2", BankResultConfirmed: true)));
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p", ("@p", paymentId)));
        var paymentEvent = await SingleEventAsync(run, FinancePartyMovementEventsV1.PartyPaymentRecorded, paymentId);
        Assert.Equal(("payment", "3"), (paymentEvent.GetProperty("sourceKind").GetString(),
            paymentEvent.GetProperty("sourceVersion").GetString()));
        Assert.Equal(JsonValueKind.Null, paymentEvent.GetProperty("reversesSourceId").ValueKind);
        // inceleme (FNS-D150/D166): the recording command itself froze the advance part on the payment — a supplier
        // payment without an invoice is all advance — and the event carries the same purpose and part. Nothing set it by hand.
        Assert.Equal((1, "1000.00"), (await run.ScalarAsync<int>(
                "SELECT Purpose FROM finance.ManualBankPayments WHERE Id = @p AND Version = 3", ("@p", paymentId)),
            await run.ScalarAsync<string>("SELECT AdvanceAmountText FROM finance.ManualBankPayments WHERE Id = @p", ("@p", paymentId))));
        Assert.Equal((FinancePartyMovementPurposesV1.SupplierAdvance, "1000.00"),
            (paymentEvent.GetProperty("purpose").GetString(), paymentEvent.GetProperty("advanceAmount").GetString()));

        // AG-078 (c): the TL equivalent port answers from the published event's own money, by its type, id and version.
        await using (var database = run.Context(CompanyA))
        {
            var context = new FinanceContext(CompanyA, "SENTETIK-accounting-reader", "SENTETIK-ag078-tl", null);
            var port = new FinancePartyMovementTlReadPortV1(database, new SyntheticAmountAuthority(PermissionDecision.Allowed));
            var found = await port.ReadAsync(context, new FinancePartyMovementTlRequestV1(
                FinancePartyMovementEventsV1.PartyReceiptRecorded, receiptId, receiptVersion), CancellationToken.None);
            Assert.Equal(FinancePartyMovementTlReadOutcomeV1.Found, found.Outcome);
            Assert.Equal(new FinancePartyMovementTlEquivalentV1(FinancePartyMovementTlStateV1.NotApplicable,
                receiptEvent.GetProperty("money").GetProperty("amount").GetString()), found.TlEquivalent);
            Assert.Equal(FinancePartyMovementTlReadOutcomeV1.NotFound, (await port.ReadAsync(context,
                new FinancePartyMovementTlRequestV1(FinancePartyMovementEventsV1.PartyReceiptRecorded, receiptId, "99"),
                CancellationToken.None)).Outcome);
            var denied = new FinancePartyMovementTlReadPortV1(database, new SyntheticAmountAuthority(PermissionDecision.Denied));
            Assert.Equal(new FinancePartyMovementTlReadResultV1(FinancePartyMovementTlReadOutcomeV1.Denied, null),
                await denied.ReadAsync(context, new FinancePartyMovementTlRequestV1(
                    FinancePartyMovementEventsV1.PartyPaymentRecorded, paymentId, "3"), CancellationToken.None));
        }

        // Every party movement event of this run sits next to its own money event: three facts, three events.
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE CompanyId = @c AND EventType LIKE 'finance.party-%'",
            ("@c", CompanyA)));
    }

    private sealed class SyntheticAmountAuthority(PermissionDecision decision) : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(decision);
    }

    private static async Task<JsonElement> SingleEventAsync(Run run, string eventType, Guid aggregateId)
    {
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = @t AND AggregateId = @a",
            ("@t", eventType), ("@a", aggregateId)));
        var payload = await run.ScalarAsync<string>(
            "SELECT PayloadJson FROM finance.OutboxMessages WHERE EventType = @t AND AggregateId = @a",
            ("@t", eventType), ("@a", aggregateId));
        using var json = JsonDocument.Parse(payload);
        return json.RootElement.Clone();
    }
}

using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// E-35 (FNS-D206, FNS-D207, FNS-D209, FNS-D210, FNS-D211) over HTTP and real SQL: the cash receipt (kasa tahsilat) reuses the
/// manual receipt routes. Its draft context is read with <c>treasuryKind=Cash</c>; it is recorded at once with its number from
/// the cash receipt series and waits; its recorder cannot approve it (403); another holder of
/// <c>finance.manual-receipt.approve</c> approves one receipt and rejects another, the rejection writing its own reversal in the
/// cash book and its rejection record. The grants are SENTETIK test inputs, not a production grant (FNS-D210 human gate).
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    /// <summary>FNS-D263: the open advances read asks the party master; a hidden party and a foreign account are 404.</summary>
    [SqlServerFact]
    public async Task Open_advances_of_a_party_the_reader_may_not_see_are_404_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
        });
        await run.GrantAsync(Proposer, CompanyA, FinancePermissionNames.DraftSave, FinancePermissionNames.AmountRead);
        using var cashier = run.Client(Proposer, CompanyA);
        async Task<HttpStatusCode> ReadAsync(string party, Guid account)
        {
            using var answer = await cashier.GetAsync($"{FinanceEndpoints.ManualReceiptsPath}/open-advances?{party}"
                + $"companyAccountId={account:D}&currencyId={Lira:D}");
            return answer.StatusCode;
        }
        Assert.Equal(HttpStatusCode.OK, await ReadAsync($"partyId={Party:D}&", PartyAccount));
        Assert.Equal(HttpStatusCode.NotFound, await ReadAsync($"partyId={Guid.NewGuid():D}&", PartyAccount));
        Assert.Equal(HttpStatusCode.NotFound, await ReadAsync($"partyId={Party:D}&", Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await ReadAsync($"partyId={UnavailableParty:D}&", PartyAccount));
        Assert.Equal(HttpStatusCode.BadRequest, await ReadAsync(string.Empty, PartyAccount));
    }

    [SqlServerFact]
    public async Task A_cash_receipt_is_recorded_then_approved_or_rejected_by_another_user_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            // The draft context also answers the party's label (DraftReadContextReader refuses a label-less party with 503
            // finance_party_source_invalid), so this test's party port carries one; SyntheticParties answers none.
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticLabelledParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var cash = Guid.NewGuid();
        await using (var context = run.Context(CompanyA))
        {
            context.CashAccounts.Add(new CashAccountRow
            {
                Id = cash, CompanyId = CompanyA, CurrencyId = Lira, DisplayName = "SENTETIK kasa", Status = 2, Version = 2,
                ProposedBy = "SENTETIK-cash-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "SENTETIK-cash-checker", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, FinancePermissionNames.ReceiptApprove, "finance.cash-account.read");
        await run.GrantAsync(Approver, CompanyA,
            FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead, FinancePermissionNames.ReceiptApprove);
        using var cashier = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        var contextPath = $"{FinanceEndpoints.DraftContextPath}?treasuryAccountId={cash:D}&partyId={Party:D}"
            + $"&companyAccountId={PartyAccount:D}&occurredOn=2026-09-18";
        using (var context = await cashier.GetAsync(contextPath + "&treasuryKind=Cash"))
        {
            Assert.Equal(HttpStatusCode.OK, context.StatusCode);
            var body = await Json(context);
            Assert.Equal("Cash", body.GetProperty("treasuryKind").GetString());
            Assert.Equal(cash, body.GetProperty("bankAccount").GetProperty("id").GetGuid());
            Assert.Equal(CashReceiptPartyCode, body.GetProperty("party").GetProperty("code").GetString());
        }
        using (var unknownKind = await cashier.GetAsync(contextPath + "&treasuryKind=cash"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknownKind.StatusCode);
        }

        var (approvedId, approvedVersion) = await RecordCashReceiptAsync(cashier, cash, "approve");
        var (rejectedId, rejectedVersion) = await RecordCashReceiptAsync(cashier, cash, "reject");

        using (var self = await cashier.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{approvedId:D}/cash-approval",
                   "SENTETIK-cash-receipt-self", Guid.NewGuid().ToString("N"), new ApproveCashReceiptRequest(approvedId, approvedVersion))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        }
        using (var approved = await checker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{approvedId:D}/cash-approval",
                   "SENTETIK-cash-receipt-approve", Guid.NewGuid().ToString("N"), new ApproveCashReceiptRequest(approvedId, approvedVersion))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Assert.Equal("Approved", (await Json(approved)).GetProperty("resource").GetProperty("cashApproval")
                .GetProperty("status").GetString());
        }
        // FNS-D214: the reversal is booked on the host's business day (Europe/Istanbul of the server clock); another day is 422.
        var businessDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        using (var backdated = await checker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{rejectedId:D}/cash-rejection",
                   "SENTETIK-cash-receipt-reject-backdated", Guid.NewGuid().ToString("N"),
                   new RejectCashReceiptRequest(rejectedId, rejectedVersion, new DateOnly(2026, 9, 18), "SENTETIK sayım farkı"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, backdated.StatusCode);
        }
        using (var rejected = await checker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{rejectedId:D}/cash-rejection",
                   "SENTETIK-cash-receipt-reject", Guid.NewGuid().ToString("N"),
                   new RejectCashReceiptRequest(rejectedId, rejectedVersion, businessDay, "SENTETIK sayım farkı"))))
        {
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var resource = (await Json(rejected)).GetProperty("resource");
            Assert.Equal("Rejected", resource.GetProperty("cashApproval").GetProperty("status").GetString());
            Assert.NotEqual(JsonValueKind.Null, resource.GetProperty("reversalSourceId").ValueKind);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptRejections WHERE OriginalSourceId = @o AND RecordedBy <> RejectedBy",
            ("@o", rejectedId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.MoneyEvents WHERE TreasuryKind = 1 AND TreasuryAccountId = @c AND Kind = 2",
            ("@c", cash)));
        // AG-078: each cash receipt published one receipt event in cash on its own day; the rejection one counter event in the
        // same cash account on the rejection's business day, naming the receipt at the version it reversed. Nothing else.
        foreach (var id in new[] { approvedId, rejectedId })
        {
            Assert.Equal(1, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId = @id AND EventType = 'finance.party-receipt.recorded.v1'"
                + " AND JSON_VALUE(PayloadJson, '$.treasury.kind') = 'Cash' AND JSON_VALUE(PayloadJson, '$.treasury.accountId') = @c"
                + " AND JSON_VALUE(PayloadJson, '$.economicDay') = '2026-09-18'", ("@id", id), ("@c", cash.ToString("D"))));
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutboxMessages m JOIN finance.ReceiptRejections r ON r.ReversalSourceId = m.AggregateId"
            + " WHERE r.OriginalSourceId = @o AND m.EventType = 'finance.party-receipt.reversed.v1'"
            + " AND JSON_VALUE(m.PayloadJson, '$.treasury.kind') = 'Cash' AND JSON_VALUE(m.PayloadJson, '$.treasury.accountId') = @c"
            + " AND JSON_VALUE(m.PayloadJson, '$.economicDay') = @day AND JSON_VALUE(m.PayloadJson, '$.reversesSourceId') = @o"
            + " AND JSON_VALUE(m.PayloadJson, '$.reversesSourceVersion') = @v",
            ("@o", rejectedId.ToString("D")), ("@c", cash.ToString("D")), ("@day", businessDay.ToString("yyyy-MM-dd")), ("@v", rejectedVersion)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE 'finance.party-receipt.%'"));

        Assert.Equal(1, await run.ScalarAsync<int>(
            // ApprovedBy is BIN2 and RecordedBy has the database collation: compared as CK_ReceiptDrafts_Approval does.
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @a AND ApprovalStatus = 2 "
            + "AND ApprovedBy COLLATE Latin1_General_100_BIN2 <> RecordedBy COLLATE Latin1_General_100_BIN2",
            ("@a", approvedId)));
    }

    private static async Task<(Guid Id, string Version)> RecordCashReceiptAsync(HttpClient client, Guid cash, string key)
    {
        Guid id;
        string version;
        using (var saved = await client.SendAsync(Post(FinanceEndpoints.DraftsPath, $"SENTETIK-cash-receipt-{key}-save",
                   Guid.NewGuid().ToString("N"), CashReceiptSave(cash))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
            Assert.Equal("Cash", source.GetProperty("treasuryKind").GetString());
            id = source.GetProperty("id").GetGuid();
            version = source.GetProperty("version").GetString()!;
        }

        using var recorded = await client.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{id:D}/record",
            $"SENTETIK-cash-receipt-{key}-record", Guid.NewGuid().ToString("N"), new RecordRequest(id, version)));
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        var resource = (await Json(recorded)).GetProperty("resource");
        Assert.StartsWith("KTA-2026-", resource.GetProperty("documentNumber").GetProperty("number").GetString());
        Assert.Equal("Pending", resource.GetProperty("cashApproval").GetProperty("status").GetString());
        return (id, resource.GetProperty("source").GetProperty("version").GetString()!);
    }

    private const string CashReceiptPartyCode = "SNT-E35";

    /// <summary>
    /// SENTETIK: the one active party account of company A, with the label the draft context needs (code, legal name and
    /// both versions, as the Counterparty owner answers them). Every other party or company is not found.
    /// </summary>
    private sealed class SyntheticLabelledParties : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == PartyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found, new PartyAccountEligibility(Party, PartyAccount,
                    CompanyA, IsActive: true,
                    new DraftPartyLabel(Party, PartyAccount, CashReceiptPartyCode, "SENTETIK Kasa Carisi A.Ş.", null, "1", "1"),
                    IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    private static DraftSaveRequest CashReceiptSave(Guid cashAccount) =>
        new(null, null, new ReceiptPreparation(Party, PartyAccount, cashAccount, new MoneyText("1000.00", Lira),
            new ProfileReference(ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.ProfileId.ToString("D"),
                ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new DateOnly(2026, 9, 18), null, null, null, TreasuryKind: FinanceTreasuryAccountKindV1.Cash));
}

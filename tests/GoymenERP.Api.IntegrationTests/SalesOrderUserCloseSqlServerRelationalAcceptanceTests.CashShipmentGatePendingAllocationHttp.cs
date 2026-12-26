using System.Net;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Birleşim: the allocation of a pending cash receipt to the cash shipment's OWN invoice goes
/// through Finance's REAL allocation endpoint (FinanceAllocationPolicy, POST /api/v1/finance/allocations), and the second person's
/// decision through the REAL cash receipt approval / rejection endpoints (maker = the recorder, checker = another user). kural
/// rules: unapproved cash opens no shipment and the same collection is never used twice. Approved P1 360 000 covers V1 (invoice I1
/// 360 000); a pending P2 360 000 allocated to I1 closes nothing: V2 holds. While allocated, P2 cannot be rejected (FNS-D212) and
/// V2 still holds. P2's approval closes I1 once: V2 is covered and V3 holds. On a second customer the allocation is released and
/// P2 rejected: V2 holds, I1 never closed. The grants are SENTETIK test inputs; the period rule and the cash balance guard are
/// synthetic (their owners are not the subject).
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_gate_a_pending_cash_receipt_allocated_over_http_to_the_shipped_invoice_opens_nothing_until_approved_and_never_after_rejection()
    {
        await using var run = await Run.StartAsync(readySeam: true, configure: services =>
        {
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, PendingAllocationOpenPeriod>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, PendingAllocationSufficientBalance>();
        });
        var subject = await run.GrantAsync(TestUsers.CompanyA, CompanyA,
            FinancePermissionNames.AllocationWrite, FinancePermissionNames.AllocationRead, FinancePermissionNames.DraftRead,
            FinancePermissionNames.AmountRead, FinancePermissionNames.ReceiptApprove);
        using var client = run.Client(subject, CompanyA);

        // A: allocated, rejection refused while allocated, then approved by the checker.
        var a = await ShippedInvoiceWithPendingCashAsync(run, "pending-http-a");
        var allocationA = await AllocateOverHttpAsync(run, client, a.Pending, a.Item, "pending-http-a");
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval),
            await ResultAsync(run, Vehicle(a.Order, "12000")));
        using (var refused = await client.SendAsync(Rejection(a.Pending, await ReceiptVersionAsync(run, a.Pending), "pending-http-a")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @id AND ApprovalStatus = 1", ("@id", a.Pending)));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval),
            await ResultAsync(run, Vehicle(a.Order, "12000")));
        Assert.Equal(1, await CashUsesAsync(run));

        using (var approved = await client.SendAsync(FinancePost($"{FinanceEndpoints.ManualReceiptsPath}/{a.Pending:D}/cash-approval",
                   "SENTETIK-pending-http-a-approve", new ApproveCashReceiptRequest(a.Pending, await ReceiptVersionAsync(run, a.Pending)))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @id AND ApprovalStatus = 2 "
            + "AND ApprovedBy COLLATE Latin1_General_100_BIN2 <> RecordedBy COLLATE Latin1_General_100_BIN2",
            ("@id", a.Pending)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Allocations WHERE Id = @id AND Status = 1", ("@id", allocationA)));
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(a.Order, "12000"))).Result);
        Assert.NotEqual(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(a.Order, "12000"))).Result);
        Assert.Equal(2, await CashUsesAsync(run));

        // B: allocated, released, rejected by the checker — the invoice is never closed by P2.
        var b = await ShippedInvoiceWithPendingCashAsync(run, "pending-http-b");
        var allocationB = await AllocateOverHttpAsync(run, client, b.Pending, b.Item, "pending-http-b");
        var allocationVersion = (await run.ScalarAsync<long>("SELECT Version FROM finance.Allocations WHERE Id = @id", ("@id", allocationB)))
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        using (var released = await client.SendAsync(FinancePost($"{FinanceEndpoints.AllocationsPath}/{allocationB:D}/release",
                   "SENTETIK-pending-http-b-release", new ReleaseFinanceAllocationRequest(allocationB, allocationVersion,
                       await ItemVersionAsync(run, b.Item), "SENTETIK eşleme geri alındı"))))
        {
            Assert.Equal(HttpStatusCode.OK, released.StatusCode);
        }
        using (var rejected = await client.SendAsync(Rejection(b.Pending, await ReceiptVersionAsync(run, b.Pending), "pending-http-b")))
        {
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @id AND ApprovalStatus = 3", ("@id", b.Pending)));
        Assert.NotEqual(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, Vehicle(b.Order, "12000"))).Result);
        Assert.Equal(3, await CashUsesAsync(run));
    }

    /// <summary>A cash customer whose approved 360 000 covered V1 (invoiced, I1 360 000 due in 30 days) and a pending 360 000.</summary>
    private static async Task<(SalesOrderDraft Order, Guid Item, Guid Pending)> ShippedInvoiceWithPendingCashAsync(Run run, string key)
    {
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "36000", "25", key);
        await CashReceipt(run, order, "360000.00");
        var first = Vehicle(order, "12000");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, first)).Result);
        var invoice = await CashInvoice(run, order, order.Lines[0].Id, first.ShipmentId, $"{key}-inv");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        // The item carries kuruş so that the allocation amount (the receipt's scale) fits its scale (FinanceAllocationPolicy).
        var item = await CashOpenItem(run, order, "360000.00", today.AddDays(30), invoice);
        var pending = await CashReceipt(run, order, "360000.00", pendingCash: true);
        return (order, item, pending);
    }

    private static async Task<Guid> AllocateOverHttpAsync(Run run, HttpClient client, Guid receipt, Guid item, string key)
    {
        var id = Guid.NewGuid();
        using var created = await client.SendAsync(FinancePost(FinanceEndpoints.AllocationsPath, $"SENTETIK-{key}-allocate",
            new CreateFinanceAllocationRequest(id, receipt, await ReceiptVersionAsync(run, receipt), item, await ItemVersionAsync(run, item),
                "360000.00", "SENTETIK onaysız kasa eşleme")));
        Assert.True(created.StatusCode == HttpStatusCode.OK, $"{(int)created.StatusCode}: {await created.Content.ReadAsStringAsync()}");
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Allocations WHERE Id = @id AND SourceId = @s AND OpenItemId = @i AND Status = 1",
            ("@id", id), ("@s", receipt), ("@i", item)));
        return id;
    }

    private static HttpRequestMessage Rejection(Guid receipt, string version, string key)
    {
        var businessDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);
        return FinancePost($"{FinanceEndpoints.ManualReceiptsPath}/{receipt:D}/cash-rejection", $"SENTETIK-{key}-reject",
            new RejectCashReceiptRequest(receipt, version, businessDay, "SENTETIK sayım farkı"));
    }

    private static async Task<string> ReceiptVersionAsync(Run run, Guid receipt) =>
        (await run.ScalarAsync<long>("SELECT Version FROM finance.ReceiptDrafts WHERE Id = @id", ("@id", receipt)))
        .ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<string> ItemVersionAsync(Run run, Guid item) =>
        (await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @id", ("@id", item)))
        .ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static HttpRequestMessage FinancePost<T>(string path, string key, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, FinanceJson.CreateOptions()), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-Id", Guid.NewGuid().ToString("N"));
        return request;
    }

    /// <summary>SENTETIK: every record day is open (the Accounting period owner is not the subject here).</summary>
    private sealed class PendingAllocationOpenPeriod : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    /// <summary>SENTETIK: the cash book covers the rejection's own reversal (FNS-D214 is not the subject here).</summary>
    private sealed class PendingAllocationSufficientBalance : IFinanceTreasuryBalanceGuard
    {
        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) =>
            Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Sufficient, null));

        public Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, DateOnly day, CancellationToken cancellationToken) =>
            Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Sufficient, null));
    }
}

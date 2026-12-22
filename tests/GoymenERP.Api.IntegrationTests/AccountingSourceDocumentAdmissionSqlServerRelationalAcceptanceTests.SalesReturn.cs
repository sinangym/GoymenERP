using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-067: a finalised customer return over the real admission store, mapping store and voucher approval (SENTETIK facts).</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Customer_returns_get_one_mirrored_draft_each_on_return_accounts_and_leave_the_original_voucher_unchanged()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.ConfigureMappingAsync(customerReturn: true);
        var sale = await run.AdmitAsync(CompanyA, Request(CompanyA));
        Assert.Equal(1440m, await Amount(run, sale, Receivable120, AccountingSourceDocumentSidesV1.Debit));
        Assert.Equal(1200m, await Amount(run, sale, Revenue600, AccountingSourceDocumentSidesV1.Credit));
        Assert.Equal(240m, await Amount(run, sale, VatOutput391, AccountingSourceDocumentSidesV1.Credit));

        // Partial return, delivered twice at the same time and once more later: one draft of 100 + 20.
        var partial = CustomerReturn(CompanyA, 1, 100m, 20m);
        var racing = await Task.WhenAll(run.AdmitAsync(CompanyA, partial), run.AdmitAsync(CompanyA, partial));
        Assert.All(racing, answer => Assert.NotEqual(AccountingSourceDocumentAdmissionOutcomeV1.Refused, answer.Outcome));
        var admitted = await run.AdmitAsync(CompanyA, partial);
        Assert.True(admitted.IsReplay);
        Assert.Equal(120m, await Amount(run, admitted, Receivable120, AccountingSourceDocumentSidesV1.Credit));
        Assert.Equal(100m, await Amount(run, admitted, Export601, AccountingSourceDocumentSidesV1.Debit));
        Assert.Equal(20m, await Amount(run, admitted, VatInput191, AccountingSourceDocumentSidesV1.Debit));
        Assert.Equal(new Counts(2, 2, 7, 2), await run.CountsAsync(CompanyA));

        // The rest of the invoice and a foreign-currency return booked in TL at its own rate are documents of their own.
        var rest = await run.AdmitAsync(CompanyA, CustomerReturn(CompanyA, 2, 1100m, 220m));
        Assert.Equal(1320m, await Amount(run, rest, Receivable120, AccountingSourceDocumentSidesV1.Credit));
        var foreign = await run.AdmitAsync(CompanyA, CustomerReturn(CompanyA, 3, 100m, 20m, rate: 40m));
        Assert.Equal(4800m, await Amount(run, foreign, Receivable120, AccountingSourceDocumentSidesV1.Credit));
        Assert.Equal(new Counts(4, 4, 13, 4), await run.CountsAsync(CompanyA));

        // Another person's approval posts the return once and does not touch the original draft.
        await OpenVoucherPeriod(run);
        var posted = await ApproveVoucher(run, admitted.VoucherDraftId!.Value, _ => Task.CompletedTask);
        Assert.Equal("Posted", posted.Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(120m, await run.ScalarAsync<decimal>(
            "SELECT Credit FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a", ("@c", CompanyA), ("@a", Receivable120)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId = @c AND Id = @i",
            ("@c", CompanyA), ("@i", sale.VoucherDraftId!.Value)));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));
    }

    [SqlServerFact]
    public async Task A_customer_return_without_its_own_mapping_rows_waits_and_never_uses_the_general_sales_accounts()
    {
        await using var run = await Run.StartAsync(withMapping: true);

        var waiting = await run.AdmitAsync(CompanyA, CustomerReturn(CompanyA, 1, 100m, 20m));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, waiting.Reason);
        Assert.True(waiting.Retryable);
        Assert.Equal(new Counts(1, 0, 0, 1), await run.CountsAsync(CompanyA));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyB));
    }

    [SqlServerFact]
    public async Task Customer_returns_with_an_undecided_total_difference_or_without_lines_wait_and_added_lines_yield_one_draft()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.ConfigureMappingAsync(customerReturn: true);

        var drift = CustomerReturn(CompanyA, 1, 100m, 20m) with { DocumentTotals = new("100", "20", "0", "119.99"), FunctionalTotals = new("100", "20", "0", "119.99") };
        foreach (var _ in new[] { 1, 2 })
        {
            var waiting = await run.AdmitAsync(CompanyA, drift);
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnTotalDifferencePending, waiting.Reason);
            Assert.True(waiting.Retryable);
        }

        Assert.Equal(new Counts(1, 0, 0, 2), await run.CountsAsync(CompanyA));

        var complete = CustomerReturn(CompanyA, 2, 100m, 20m);
        var withoutLines = await run.AdmitAsync(CompanyA, complete with { Lines = [] });
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending, withoutLines.Reason);
        Assert.True(withoutLines.Retryable);
        Assert.Equal(new Counts(2, 0, 0, 3), await run.CountsAsync(CompanyA));

        var racing = await Task.WhenAll(run.AdmitAsync(CompanyA, complete), run.AdmitAsync(CompanyA, complete));
        Assert.Contains(racing, answer => answer.Outcome == AccountingSourceDocumentAdmissionOutcomeV1.Admitted);
        Assert.True((await run.AdmitAsync(CompanyA, complete)).IsReplay);
        Assert.Equal(new Counts(2, 1, 3, 4), await run.CountsAsync(CompanyA));
    }

    [SqlServerFact]
    public async Task A_customer_return_with_a_negative_rounding_residue_waits_without_a_draft_and_stays_retryable()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.ConfigureMappingAsync(customerReturn: true);

        foreach (var _ in new[] { 1, 2 })
        {
            var waiting = await run.AdmitAsync(CompanyA, CustomerReturn(CompanyA, 1, 100m, -0.01m));
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnResiduePending, waiting.Reason);
            Assert.True(waiting.Retryable);
        }

        Assert.Equal(new Counts(1, 0, 0, 2), await run.CountsAsync(CompanyA));
    }

    [SqlServerFact]
    public async Task Normal_scrap_and_export_returns_use_their_own_accounts_and_an_unknown_export_or_type_waits()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.ConfigureMappingAsync(customerReturn: true, separateScrapAndExport: true);

        var number = 0;
        foreach (var (itemType, isExport, account) in new (string, bool, Guid)[]
                 { ("Steel", false, Export601), ("Scrap", false, Inventory150), ("Steel", true, Expense770) })
        {
            var answer = await run.AdmitAsync(CompanyA, CustomerReturn(CompanyA, ++number, 100m, 20m, itemType: itemType, isExport: isExport));
            Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, answer.Outcome);
            Assert.Equal(100m, await Amount(run, answer, account, AccountingSourceDocumentSidesV1.Debit));
        }

        foreach (var (itemType, isExport, reason) in new (string?, bool?, string)[]
                 {
                     ("Steel", null, AccountingSourceDocumentAdmissionReasonsV1.ExportUnknownPending),
                     (null, false, AccountingSourceDocumentAdmissionReasonsV1.MappingPending),
                 })
        {
            var waiting = await run.AdmitAsync(CompanyA, CustomerReturn(CompanyA, ++number, 100m, 20m, itemType: itemType, isExport: isExport));
            Assert.Equal((reason, true), (waiting.Reason, waiting.Retryable));
        }

        // The same rule on the sale itself; an unknown sale leaves no draft, a stated one books its own account.
        var sale = Request(CompanyA);
        sale = sale with { Lines = sale.Lines.Select(line => line with { IsExport = null }).ToArray() };
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ExportUnknownPending, (await run.AdmitAsync(CompanyA, sale)).Reason);
        Assert.Equal(new Counts(6, 3, 9, 6), await run.CountsAsync(CompanyA));
        var other = Guid.NewGuid();
        var export = await run.AdmitAsync(CompanyA, sale with
        {
            SourceDocumentId = other, InvoiceId = other,
            IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(other, sale.FinalizedVersion),
            Lines = sale.Lines.Select(line => line with { IsExport = true }).ToArray(),
        });
        Assert.Equal(1200m, await Amount(run, export, Payable320, AccountingSourceDocumentSidesV1.Credit));
    }

    [SqlServerFact]
    public async Task A_withheld_sale_and_return_wait_for_the_counter_account_and_then_book_the_full_vat_once()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await run.ConfigureMappingAsync(customerReturn: true);
        var sale = Request(CompanyA) with
        {
            DocumentTotals = new("1000", "200", "100", "1100"), FunctionalTotals = new("1000", "200", "100", "1100"),
            Lines = [new(1, null, null, null, "20", "1000", "200", "100")],
        };
        var returned = CustomerReturn(CompanyA, 1, 100m, 20m);
        returned = returned with
        {
            DocumentTotals = new("100", "20", "10", "110"), FunctionalTotals = new("100", "20", "10", "110"),
            Lines = [returned.Lines[0] with { Withholding = "10" }],
        };

        foreach (var document in new[] { sale, returned })
        {
            var waiting = await run.AdmitAsync(CompanyA, document);
            Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.WithholdingCounterPending, true), (waiting.Reason, waiting.Retryable));
        }

        Assert.Equal(new Counts(2, 0, 0, 2), await run.CountsAsync(CompanyA));
        Assert.Equal([sale.SourceDocumentId, returned.SourceDocumentId], (await Waiting(run, CompanyA)).Select(item => item.SourceDocumentId));
        Assert.All(await Waiting(run, CompanyA), item =>
            Assert.Equal((AccountingSourceDocumentAdmissionReasonsV1.WithholdingCounterPending, 1), (item.ReasonCode, item.AttemptCount)));
        Assert.Empty(await Waiting(run, CompanyB));
        await run.ConfigureMappingAsync(customerReturn: true, withholdingCounter: true, previousVersion: 1);

        var booked = await run.AdmitAsync(CompanyA, sale);
        Assert.True((await run.AdmitAsync(CompanyA, sale)).IsReplay);
        var mirrored = await run.AdmitAsync(CompanyA, returned);
        const int debit = AccountingSourceDocumentSidesV1.Debit, credit = AccountingSourceDocumentSidesV1.Credit;
        Assert.Equal([1100m, 100m, 1000m, 200m], new[]
        {
            await Amount(run, booked, Receivable120, debit), await Amount(run, booked, Withholding360, debit),
            await Amount(run, booked, Revenue600, credit), await Amount(run, booked, VatOutput391, credit),
        });
        Assert.Equal([110m, 10m, 100m, 20m], new[]
        {
            await Amount(run, mirrored, Receivable120, credit), await Amount(run, mirrored, Withholding360, credit),
            await Amount(run, mirrored, Export601, debit), await Amount(run, mirrored, VatInput191, debit),
        });
        Assert.Equal(new Counts(2, 2, 8, 4), await run.CountsAsync(CompanyA));
        Assert.Empty(await Waiting(run, CompanyA));
    }

    [SqlServerFact]
    public async Task The_mapping_set_the_accountant_enters_on_the_screen_turns_a_waiting_withheld_sale_into_one_voucher()
    {
        // The same file is what the screen test proves the page sends.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md")))
        {
            root = root.Parent;
        }

        var rows = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root!.FullName, "src", "frontend", "goymen-erp-web", "src",
            "accounting", "postingMappingFullSet.fixture.json")))!.AsArray();
        foreach (var row in rows.Select(node => node!.AsObject()))
        {
            row["accountId"] = Account(row["account"]!.GetValue<string>());
            row.Remove("account");
        }

        await using var run = await Run.StartAsync(withMapping: false);
        var sale = Request(CompanyA) with
        {
            DocumentTotals = new("1000", "200", "100", "1100"), FunctionalTotals = new("1000", "200", "100", "1100"),
            Lines = [new(1, "Steel", null, null, "20", "1000", "200", "100")],
        };
        Assert.True((await run.AdmitAsync(CompanyA, sale)).Retryable);
        Assert.Single(await Waiting(run, CompanyA));

        await run.GrantAsync(Preparer, AccountingPostingAccountMappingPermissionNamesV1.Prepare, AccountingPostingAccountMappingPermissionNamesV1.Activate);
        await run.GrantAsync(Checker, AccountingPostingAccountMappingPermissionNamesV1.Activate);
        using var maker = run.Client(Preparer);
        using var checker = run.Client(Checker);
        using (var prepared = await SendAsync(maker, MappingsPath, new { expectedLatestMappingVersion = 0, effectiveFrom = "2026-11-01", rows }))
        {
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        }

        var activation = new { expectedVersion = 1, expectedActiveMappingVersion = 0 };
        using (var own = await SendAsync(maker, $"{MappingsPath}/1/activation", activation))
        {
            Assert.NotEqual(HttpStatusCode.OK, own.StatusCode);
        }

        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Refused, (await run.AdmitAsync(CompanyA, sale)).Outcome);
        using (var activated = await SendAsync(checker, $"{MappingsPath}/1/activation", activation))
        {
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        }

        var booked = await run.AdmitAsync(CompanyA, sale);
        Assert.True((await run.AdmitAsync(CompanyA, sale)).IsReplay);
        const int debit = AccountingSourceDocumentSidesV1.Debit, credit = AccountingSourceDocumentSidesV1.Credit;
        Assert.Equal([1100m, 100m, 1000m, 200m], new[]
        {
            await Amount(run, booked, Receivable120, debit), await Amount(run, booked, Withholding360, debit),
            await Amount(run, booked, Revenue600, credit), await Amount(run, booked, VatOutput391, credit),
        });
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Empty(await Waiting(run, CompanyA));

        // A version that names export cannot be activated, so an ordinary sale is still booked on the active one.
        var exportRow = rows[1]!.DeepClone();
        exportRow["isExport"] = true;
        rows.Add(exportRow);
        using (var prepared = await SendAsync(maker, MappingsPath, new { expectedLatestMappingVersion = 1, effectiveFrom = "2026-11-01", rows }))
        {
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        }

        using (var refused = await SendAsync(checker, $"{MappingsPath}/2/activation", new { expectedVersion = 1, expectedActiveMappingVersion = 1 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingPostingAccountMappingCodesV1.ExportScenarioNotPublished, await refused.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        var next = Guid.NewGuid();
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await run.AdmitAsync(CompanyA, sale with
        {
            SourceDocumentId = next, InvoiceId = next, IdempotencyKey = AccountingSourceDocumentKindsV1.SalesInvoiceKey(next, sale.FinalizedVersion),
        })).Outcome);

        static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object body)
        {
            using var request = Command(HttpMethod.Post, path, Key("screen-set"));
            request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }
    }

    [SqlServerFact]
    public async Task The_host_delivers_a_finalised_sales_return_to_one_draft_and_retries_it_while_the_mapping_is_missing()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
        }

        await PublishSalesAsync(run, 1, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, 1, 100m, 20m));

        // Called by hand: the host starts no dispatcher.
        Assert.Empty(run.Factory.Services.GetServices<IHostedService>().OfType<WorkOutboxDispatcherHostedService>());
        var dispatcher = SalesDispatcher(run);

        // The host's admission switch is a second gate, closed by default: the source is held, so nothing is attempted or stored.
        var closed = await dispatcher.RunOnceAsync(default);
        Assert.Equal((0, 0, 0), (closed.Delivered, closed.Retrying, closed.Poisoned));
        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyA));
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;

        await Task.Delay(50); // past the 1 ms backoff
        var waiting = await dispatcher.RunOnceAsync(default);
        // Accounting holds the waiting return itself, so the delivery is complete and later events are not held back.
        Assert.Equal((1, 0, 0), (waiting.Delivered, waiting.Retrying, waiting.Poisoned));
        Assert.Equal(new Counts(1, 0, 0, 1), await run.CountsAsync(CompanyA));

        // The activation offers the held return again; the event is never delivered a second time.
        await run.ConfigureMappingAsync(customerReturn: true);
        Assert.Equal(0, (await dispatcher.RunOnceAsync(default)).Delivered);
        Assert.Equal(new Counts(1, 1, 3, 2), await run.CountsAsync(CompanyA));
        Assert.Equal(120m, await run.ScalarAsync<decimal>("SELECT SUM(Amount) FROM accounting.SourceDocumentVoucherDraftLines "
            + "WHERE CompanyId = @c AND AccountId = @a AND Side = 2", ("@c", CompanyA), ("@a", Receivable120)));
    }

    /// <summary>
    /// AG-067: a return event without lines is held, the sales invoice behind it is booked in the same round, and the return's lines then
    /// make exactly one draft.
    /// </summary>
    [SqlServerFact]
    public async Task A_return_without_lines_is_held_and_the_sales_invoice_behind_it_is_booked_in_the_same_round()
    {
        await using var run = await Run.StartAsync(withMapping: false);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
        }

        await run.ConfigureMappingAsync(customerReturn: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await PublishSalesAsync(run, 1, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, 1, 100m, 20m, withLines: false));
        await PublishSalesAsync(run, 2, AccountingSalesInvoiceFinalizedInboxV1.EventType, SalesInvoicePayload());
        var dispatcher = SalesDispatcher(run);

        var round = await dispatcher.RunOnceAsync(default);
        // The third delivery is the stock cost consumer's: this synthetic sale has no shipment to take a cost from.
        Assert.Equal((2, 0, 1), (round.Delivered, round.Retrying, round.Poisoned));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.OutboxDeliveries WHERE Status = 3 AND ConsumerName = @n",
            ("@n", AccountingInventoryCostInboxV1.ConsumerName)));
        Assert.Equal(new Counts(2, 1, 3, 2), await run.CountsAsync(CompanyA));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId = @c AND Status = 1 "
            + "AND DocumentKind = N'sales-return-invoice' AND ReasonCode = N'return_lines_pending' AND RequestJson IS NOT NULL", ("@c", CompanyA)));

        foreach (var sequence in new[] { 3, 4 })
        {
            await PublishSalesAsync(run, sequence, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, CustomerReturnPayload(CompanyA, 1, 100m, 20m));
            Assert.Equal(1, (await dispatcher.RunOnceAsync(default)).Delivered);
            Assert.Equal(new Counts(2, 2, 6, 3), await run.CountsAsync(CompanyA));
        }
    }

    private static WorkOutboxDispatcher SalesDispatcher(Run run)
    {
        var backoff = TimeSpan.FromMilliseconds(1);
        return new(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                Enabled = false, BatchSize = 10, MaxAttempts = 5, InitialBackoff = backoff, MaxBackoff = backoff, PollInterval = backoff,
            }), TimeProvider.System, NullLogger<WorkOutboxDispatcher>.Instance);
    }

    private static async Task PublishSalesAsync(Run run, int sequence, string eventType, string payload)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
        sales.OutboxMessages.Add(new SalesOutboxRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, EventType = eventType, SchemaVersion = 1,
            SourceOperation = "SENTETIK", AggregateType = "SENTETIK", AggregateId = Guid.NewGuid(), AggregateVersion = 1, Sequence = sequence,
            PayloadJson = payload, OccurredAtUtc = DateTimeOffset.UtcNow, CorrelationId = "SENTETIK-ag-067-host", RecordedAtUtc = DateTimeOffset.UtcNow,
        });
        await sales.SaveChangesAsync();
    }

    private static string SalesInvoicePayload() => JsonSerializer.Serialize(new
    {
        invoiceId = Guid.Parse("e0670000-0000-4000-8000-0000000000f1"), documentNo = "SENTETIK-SATIS-1", version = 1,
        admissionId = Guid.Parse("e0670000-0000-4000-8000-0000000000f2"), partyId = Guid.Parse("e0420000-0000-4000-8000-000000000004"),
        companyAccountId = Guid.Parse("e0670000-0000-4000-8000-0000000000f3"), currencyId = Guid.Parse("e0420000-0000-4000-8000-000000000005"),
        rate = (decimal?)null, payable = 120m, companyId = CompanyA, businessDate = DocumentDate, net = 100m, vat = 20m, withholding = 0m,
        invoiceDate = DocumentDate, finalizedBy = "e0420000-0000-4000-8000-000000000003",
        lines = new[] { new { lineNo = 1, itemType = "Goods", buyerSituation = "Normal", vatPercent = 20m, net = 100m, vat = 20m, withholding = 0m } },
    });

    private static async Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> Waiting(Run run, Guid company)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
        return await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListWaitingAsync();
    }

    private static Task<decimal> Amount(Run run, AccountingSourceDocumentAdmissionAnswerV1 answer, Guid account, int side) =>
        run.ScalarAsync<decimal>("SELECT SUM(Amount) FROM accounting.SourceDocumentVoucherDraftLines "
            + "WHERE CompanyId = @c AND DraftId = @d AND AccountId = @a AND Side = @s",
            ("@c", CompanyA), ("@d", answer.VoucherDraftId!.Value), ("@a", account), ("@s", side));

    /// <summary>The admission offer the real consumer decodes from one Sales return event.</summary>
    private static AccountingSourceDocumentAdmissionRequestV1 CustomerReturn(Guid companyId, int number, decimal net, decimal vat,
        decimal? rate = null, string? itemType = null, bool? isExport = null)
    {
        var context = new CompanyContext();
        context.Set(companyId);
        return AccountingSalesReturnInvoiceFinalizedInboxConsumer.Read(new WorkInboxEventV1(
            AccountingSalesReturnInvoiceFinalizedInboxV1.SourceName, Guid.NewGuid(), companyId,
            AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, AccountingSalesReturnInvoiceFinalizedInboxV1.Version,
            CustomerReturnPayload(companyId, number, net, vat, rate, itemType, isExport), DateTimeOffset.UtcNow, "SENTETIK-ag-067", null), context);
    }

    private static string CustomerReturnPayload(Guid companyId, int number, decimal net, decimal vat,
        decimal? rate = null, string? itemType = null, bool? isExport = null, bool withLines = true)
    {
        decimal? Functional(decimal value) => rate is { } factor ? value * factor : null;
        return JsonSerializer.Serialize(new
        {
            customerReturnId = Guid.Parse($"e0670000-0000-4000-8000-{number:D12}"), companyId, version = 1,
            originalInvoiceId = Invoice, customerDocumentNo = $"SENTETIK-IADE-{number}", customerDocumentDate = DocumentDate,
            partyId = Guid.Parse("e0420000-0000-4000-8000-000000000004"),
            currencyId = Guid.Parse("e0420000-0000-4000-8000-000000000005"), rate,
            net, vat, withholding = 0m, lineTotal = net + vat,
            functionalNet = Functional(net), functionalVat = Functional(vat), functionalWithholding = Functional(0m),
            functionalLineTotal = Functional(net + vat), finalizedBy = "e0420000-0000-4000-8000-000000000003",
            lines = !withLines ? null : new[]
            {
                new
                {
                    lineNo = 1, vatPercent = 20m, net, vat, withholding = 0m, functionalNet = Functional(net),
                    functionalVat = Functional(vat), functionalWithholding = Functional(0m), itemType, isExport,
                },
            },
        });
    }
}

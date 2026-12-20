using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using GoymenERP.Api.SettingsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-08 / M3 (#1189 7884088731): the single write guard on a minimal host whose endpoints carry real operation names —
/// a stopped group refuses only its own commands (423 naming the group); other groups, invoices and the ledger stay open; a
/// command of two groups is refused while either is stopped; another company is untouched; an unreadable switch refuses only
/// a mapped write (a 503 without the guard's code; the real host's problem writer adds its generic one); the Onaylarım
/// reject follows its direct reject endpoint's groups, read from the body and fail closed; the same Idempotency-Key is
/// refused while stopped without reaching the handler and reaches it unchanged after the restart. A real-host fact checks
/// the one table against the application's endpoints.
/// </summary>
public sealed class TransitionWriteStopMiddlewareTests
{
    private const string BankOnly = "DecideFinanceCreditMovementV1";
    private const string BankAndParty = "RecordFinanceManualBankPaymentV1";
    private const string CashAndParty = "ApproveFinanceCashReceiptV1";
    private const string PartyOnly = "ApproveFinancePartyOffsetV1";
    private const string StockReceipt = "RecordPurchaseGoodsReceiptV1";
    private const string SalesInvoice = "CreateSalesInvoiceV1";
    private const string LedgerVoucher = "ApproveAccountingNormalJournalDraftV1";
    private static readonly string[] Operations = [BankOnly, BankAndParty, CashAndParty, PartyOnly, StockReceipt, SalesInvoice, LedgerVoucher];
    private static readonly Dictionary<string, string> Segments = new(StringComparer.Ordinal)
    {
        [BankOnly] = "finance", [BankAndParty] = "finance", [CashAndParty] = "finance", [PartyOnly] = "finance",
        [StockReceipt] = "purchasing", [SalesInvoice] = "sales", [LedgerVoucher] = "accounting",
    };
    private const string Unauthorized = "SENTETIK-no-module-right";
    private static readonly Guid CompanyA = Guid.Parse("7a000000-0000-4000-8000-0000000000a1");
    private static readonly Guid CompanyB = Guid.Parse("7a000000-0000-4000-8000-0000000000b2");
    private static readonly Guid Unavailable = Guid.Parse("7a000000-0000-4000-8000-0000000000d4");
    private static readonly Guid Invalid = Guid.Parse("7a000000-0000-4000-8000-0000000000e5");
    private static readonly Guid Denied = Guid.Parse("7a000000-0000-4000-8000-0000000000f6");

    [Fact]
    public async Task A_stopped_bank_refuses_only_bank_commands_and_keeps_stock_invoices_and_the_ledger_open()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Bank);

        await AssertStoppedAsync(await host.SendAsync(BankOnly, CompanyA), [TransitionGroupsV1.Bank]);
        await AssertStoppedAsync(await host.SendAsync(BankAndParty, CompanyA), [TransitionGroupsV1.Bank]);
        foreach (var open in new[] { CashAndParty, PartyOnly, StockReceipt, SalesInvoice, LedgerVoucher })
            await AssertWroteAsync(await host.SendAsync(open, CompanyA), open);
        foreach (var operation in Operations)
            await AssertReadAsync(await host.SendAsync(operation, CompanyA, HttpMethod.Get));
        await AssertWroteAsync(await host.SendAsync(BankOnly, CompanyB), "company B");
        Assert.DoesNotContain(host.Handled, handled => handled.StartsWith(BankOnly + "|" + CompanyA, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stopped_stock_refuses_stock_receipts_and_keeps_bank_open_and_both_stopped_refuse_both()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        await AssertStoppedAsync(await host.SendAsync(StockReceipt, CompanyA), [TransitionGroupsV1.Stock]);
        await AssertWroteAsync(await host.SendAsync(BankOnly, CompanyA), "bank while stock stopped");
        await AssertWroteAsync(await host.SendAsync(SalesInvoice, CompanyA), "invoice while stock stopped");

        host.Switches.Stop(CompanyA, TransitionGroupsV1.Bank);
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Party);
        await AssertStoppedAsync(await host.SendAsync(StockReceipt, CompanyA), [TransitionGroupsV1.Stock]);
        await AssertStoppedAsync(await host.SendAsync(BankAndParty, CompanyA), [TransitionGroupsV1.Party, TransitionGroupsV1.Bank]);
        await AssertWroteAsync(await host.SendAsync(LedgerVoucher, CompanyA), "ledger");

        host.Switches.Start(CompanyA, TransitionGroupsV1.Bank);
        host.Switches.Start(CompanyA, TransitionGroupsV1.Stock);
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA), "stock after restart");
        await AssertWroteAsync(await host.SendAsync(BankOnly, CompanyA), "bank after restart");
        // A command of two groups stays refused while either is stopped.
        await AssertStoppedAsync(await host.SendAsync(BankAndParty, CompanyA), [TransitionGroupsV1.Party]);
        await AssertStoppedAsync(await host.SendAsync(CashAndParty, CompanyA), [TransitionGroupsV1.Party]);
    }

    [Fact]
    public async Task The_same_key_is_refused_while_stopped_without_reaching_the_module_and_reaches_it_unchanged_after_restart()
    {
        await using var host = await StartAsync();
        const string key = "SENTETIK-transition-replay";
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA, key: key), "first");
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        await AssertStoppedAsync(await host.SendAsync(StockReceipt, CompanyA, key: key), [TransitionGroupsV1.Stock]);
        host.Switches.Start(CompanyA, TransitionGroupsV1.Stock);
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA, key: key), "after restart");
        Assert.Equal(2, host.Handled.Count(handled => handled == $"{StockReceipt}|{CompanyA}|{key}"));
    }

    [Fact]
    public async Task The_Onaylarim_decision_follows_its_kind_approve_and_reject_alike_and_a_ledgerless_kind_stays_open()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        foreach (var approve in new[] { true, false })
        {
            // A Decide… owner endpoint carries both directions: the Onaylarım reject keeps its groups too.
            await AssertStoppedAsync(await host.DecideAsync("inventory.stock-count.v1", CompanyA, approve), [TransitionGroupsV1.Stock]);
            await AssertWroteAsync(await host.DecideAsync("finance.credit-movement.v1", CompanyA, approve), "bank kind while stock stopped");
            await AssertWroteAsync(await host.DecideAsync("sales.order-draft.v1", CompanyA, approve), "commercial kind");
            await AssertWroteAsync(await host.DecideAsync("unknown.kind.v1", CompanyA, approve), "unknown kind reaches the owner refusal");
        }

        host.Switches.Stop(CompanyA, TransitionGroupsV1.Cash);
        await AssertStoppedAsync(await host.DecideAsync("finance.cash-receipt.v1", CompanyA, false), [TransitionGroupsV1.Cash]);
        await AssertStoppedAsync(await host.DecideAsync("finance.manual-bank-payment.v1", CompanyA, true), [TransitionGroupsV1.Cash]);
        await AssertWroteAsync(await host.DecideAsync("inventory.stock-count.v1", CompanyB, true), "company B");
    }

    [Fact]
    public async Task An_Onaylarim_reject_that_writes_no_balance_is_as_open_as_its_direct_reject_and_an_unreadable_direction_fails_closed()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Party);
        const string batch = "purchasing.goods-receipt-batch.v1";
        await AssertStoppedAsync(await host.DecideAsync(batch, CompanyA, true), [TransitionGroupsV1.Stock]);
        var reject = DecisionBody(false);
        await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, reject), "goods receipt batch reject");
        // The endpoint reads the same, whole body after the guard read it.
        Assert.Contains($"decision|{batch}|{reject}", host.Handled);
        foreach (var kind in new[] { "finance.manual-receipt-reversal.v1", "finance.opening-balance.v1", "finance.opening-balance-reversal.v1",
                     "finance.manual-bank-payment-reversal.v1" })
        {
            await AssertStoppedAsync(await host.DecideAsync(kind, CompanyA, true), [TransitionGroupsV1.Party]);
            await AssertWroteAsync(await host.DecideAsync(kind, CompanyA, false), kind + " reject");
        }

        await AssertWroteAsync(await host.DecideAsync("logistics.customer-return.v1", CompanyA, false), "customer return reject");
        await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, "{\"Approve\":false,\"expectedVersion\":\"1\"}"), "case-insensitive");

        // Fail closed: anything but exactly one literal false approve takes the approve groups.
        foreach (var body in new[]
                 {
                     "{\"approve\":false,\"approve\":true}", "{\"approve\":false,\"Approve\":false}", "{\"approve\":\"false\"}",
                     "{\"approve\":0}", "{\"approve\":null}", "{\"expectedVersion\":\"1\"}", "[{\"approve\":false}]", "{\"approve\":false",
                     "{\"approve\":false} trailing", "{\"approve\":false /* c */}", "",
                     "{\"approve\":false,\"reason\":\"" + new string('x', TransitionWriteStopMiddleware.DecisionBodyLimitBytes) + "\"}",
                 })
        {
            await AssertStoppedAsync(await host.DecideAsync(batch, CompanyA, body), [TransitionGroupsV1.Stock]);
        }

        await AssertStoppedAsync(await host.DecideAsync(batch, CompanyA, reject, "text/plain"), [TransitionGroupsV1.Stock]);
        Assert.Equal(1, host.Handled.Count(handled => handled.StartsWith($"decision|{batch}|", StringComparison.Ordinal)
            && handled != $"decision|{batch}|{reject}"));
    }

    [Fact]
    public void Every_Onaylarim_reject_is_refused_by_exactly_the_groups_of_its_direct_reject_endpoint()
    {
        var kinds = TransitionGroupWriteMapV1.WorkDecisionKinds;
        var rejects = TransitionGroupWriteMapV1.WorkDecisionRejectEndpoints;
        Assert.Equal(kinds.Keys.Order(StringComparer.Ordinal), rejects.Keys.Order(StringComparer.Ordinal));
        foreach (var (kind, endpoint) in rejects)
        {
            var reject = TransitionGroupWriteMapV1.GroupsOf(TransitionGroupWriteMapV1.WorkDecisionOperation, kind,
                TransitionDecisionDirectionV1.Reject);
            var approve = TransitionGroupWriteMapV1.GroupsOf(TransitionGroupWriteMapV1.WorkDecisionOperation, kind,
                TransitionDecisionDirectionV1.Approve);
            Assert.Equal(kinds[kind], approve);
            Assert.Equal(kinds[kind], TransitionGroupWriteMapV1.GroupsOf(TransitionGroupWriteMapV1.WorkDecisionOperation, kind));
            if (endpoint is null)
            {
                Assert.Equal(approve, reject);
                continue;
            }

            Assert.True(TransitionGroupWriteMapV1.Commands.ContainsKey(endpoint) || TransitionGroupWriteMapV1.NotStopped.ContainsKey(endpoint),
                endpoint);
            Assert.Equal(TransitionGroupWriteMapV1.GroupsOf(endpoint), reject);
            Assert.All(reject, group => Assert.Contains(group, approve));
        }

        // Pinned: the rejects that write no reconciled balance are open on both paths; the ones that book a reversal are not.
        var expected = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["finance.manual-bank-payment.v1"] = [TransitionGroupsV1.Bank, TransitionGroupsV1.Cash, TransitionGroupsV1.Party],
            ["finance.manual-bank-payment-reversal.v1"] = [],
            ["finance.manual-receipt-reversal.v1"] = [],
            ["finance.cash-receipt.v1"] = [TransitionGroupsV1.Party, TransitionGroupsV1.Cash],
            ["finance.credit-movement.v1"] = [TransitionGroupsV1.Bank],
            ["finance.expense-payment.v1"] = [TransitionGroupsV1.Bank, TransitionGroupsV1.Cash],
            ["finance.recorded-expense-payment.v1"] = [TransitionGroupsV1.Bank, TransitionGroupsV1.Cash],
            ["finance.opening-balance.v1"] = [],
            ["finance.opening-balance-reversal.v1"] = [],
            ["inventory.stock-count.v1"] = [TransitionGroupsV1.Stock],
            ["inventory.stock-scrap.v1"] = [TransitionGroupsV1.Stock],
            ["inventory.transfer-loss.v1"] = [TransitionGroupsV1.Stock],
            ["inventory.transfer-overage.v1"] = [TransitionGroupsV1.Stock],
            ["inventory.opening-cost.v1"] = [TransitionGroupsV1.Stock],
            ["logistics.customer-return.v1"] = [],
            ["purchasing.goods-receipt-batch.v1"] = [],
            ["finance.cash-exchange-book-value.v1"] = [TransitionGroupsV1.Bank, TransitionGroupsV1.Cash],
            ["purchasing.supplier-return-cost-exception.v1"] = [],
        };
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), kinds.Keys.Order(StringComparer.Ordinal));
        Assert.All(expected, entry => Assert.Equal(entry.Value, TransitionGroupWriteMapV1.GroupsOf(
            TransitionGroupWriteMapV1.WorkDecisionOperation, entry.Key, TransitionDecisionDirectionV1.Reject).ToArray()));
        Assert.All(expected, entry => Assert.Equal(entry.Value.Length != kinds[entry.Key].Count,
            TransitionGroupWriteMapV1.RejectDiffers(TransitionGroupWriteMapV1.WorkDecisionOperation, entry.Key)));
        Assert.False(TransitionGroupWriteMapV1.RejectDiffers("RejectPurchaseGoodsReceiptBatchV1", "purchasing.goods-receipt-batch.v1"));
    }

    [Fact]
    public void The_decision_direction_is_a_reject_only_for_exactly_one_literal_false_approve()
    {
        static TransitionDecisionDirectionV1 Of(string body) =>
            TransitionWriteStopMiddleware.DecisionDirectionOf(System.Text.Encoding.UTF8.GetBytes(body));
        Assert.Equal(TransitionDecisionDirectionV1.Reject, Of("{\"expectedVersion\":\"1\",\"approve\":false,\"reason\":\"r\"}"));
        Assert.Equal(TransitionDecisionDirectionV1.Reject, Of("{\"APPROVE\":false}"));
        Assert.Equal(TransitionDecisionDirectionV1.Reject, Of("{\"appr\\u006fve\":false}"));
        Assert.Equal(TransitionDecisionDirectionV1.Approve, Of("{\"approve\":true}"));
        // Review B P3-3: a leading UTF-8 BOM is skipped as the endpoint's stream deserializer skips it; only one, only leading.
        Assert.Equal(TransitionDecisionDirectionV1.Reject, Of("\uFEFF{\"approve\":false}"));
        Assert.Equal(TransitionDecisionDirectionV1.Approve, Of("\uFEFF{\"approve\":true}"));
        Assert.Equal(TransitionDecisionDirectionV1.Unknown, Of("\uFEFF\uFEFF{\"approve\":false}"));
        Assert.Equal(TransitionDecisionDirectionV1.Unknown, Of("{\"approve\":false}\uFEFF"));
        foreach (var unknown in new[] { "{\"approve\":false,\"APPROVE\":false}", "{\"approve\":\"false\"}", "{}", "null", "false",
                     "{\"nested\":{\"approve\":false}}", "{\"approve\":false", "\u0000" })
            Assert.Equal(TransitionDecisionDirectionV1.Unknown, Of(unknown));
    }

    [Fact]
    public async Task A_caller_without_any_right_in_the_owning_module_gets_403_before_learning_a_group_is_stopped()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Bank);
        using (var forbidden = await host.SendAsync(BankOnly, CompanyA, user: Unauthorized))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            var body = await forbidden.Content.ReadAsStringAsync();
            Assert.DoesNotContain(TransitionProblemCodesV1.GroupStopped, body, StringComparison.Ordinal);
            Assert.DoesNotContain("Bank", body, StringComparison.Ordinal);
        }

        // An open group never asks: the owner's own fence answers.
        await AssertWroteAsync(await host.SendAsync(StockReceipt, CompanyA, user: Unauthorized), "open group");
        Assert.DoesNotContain(host.Handled, handled => handled.StartsWith(BankOnly + "|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unreadable_or_refused_switch_read_fails_closed_for_grouped_writes_only_and_a_missing_company_passes()
    {
        await using var host = await StartAsync();
        foreach (var company in new[] { Unavailable, Invalid, Denied })
        {
            using var refused = await host.SendAsync(BankOnly, company);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            using (var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()))
                Assert.False(body.RootElement.TryGetProperty("code", out _));
            await AssertWroteAsync(await host.SendAsync(SalesInvoice, company), "unmapped");
            await AssertReadAsync(await host.SendAsync(BankOnly, company, HttpMethod.Get));
        }

        await AssertWroteAsync(await host.SendAsync(BankOnly, null), "no company");
    }

    [Fact]
    public async Task Every_write_of_the_host_and_every_decision_kind_is_grouped_or_listed_as_not_stopped_with_a_reason()
    {
        var map = TransitionGroupWriteMapV1.Commands;
        Assert.All(map.Concat(TransitionGroupWriteMapV1.WorkDecisionKinds), entry =>
        {
            Assert.NotEmpty(entry.Value);
            Assert.All(entry.Value, group => Assert.Contains(group, TransitionGroupsV1.All));
            Assert.Equal(entry.Value.Count, entry.Value.Distinct(StringComparer.Ordinal).Count());
        });
        Assert.All(TransitionGroupsV1.All, group =>
        {
            Assert.Contains(map, entry => entry.Value.Contains(group));
            Assert.Contains(TransitionGroupWriteMapV1.WorkDecisionKinds, entry => entry.Value.Contains(group));
        });
        Assert.Empty(map.Keys.Intersect(TransitionGroupWriteMapV1.NotStopped.Keys));
        Assert.Empty(TransitionGroupWriteMapV1.WorkDecisionKinds.Keys.Intersect(TransitionGroupWriteMapV1.NotStoppedWorkDecisionKinds.Keys));
        Assert.All(TransitionGroupWriteMapV1.NotStopped.Values.Concat(TransitionGroupWriteMapV1.NotStoppedWorkDecisionKinds.Values)
            .Concat(TransitionGroupWriteMapV1.NotStoppedModules.Values), reason => Assert.False(string.IsNullOrWhiteSpace(reason)));

        // Every decision kind of the host is classified exactly once (a new kind is red until it is placed).
        Assert.Equal(
            GoymenERP.Api.WorkRuntime.WorkDecisionHostV1.Kinds.Order(StringComparer.Ordinal),
            TransitionGroupWriteMapV1.WorkDecisionKinds.Keys.Concat(TransitionGroupWriteMapV1.NotStoppedWorkDecisionKinds.Keys)
                .Order(StringComparer.Ordinal));

        await using var factory = new GoymenErpApiFactory();
        _ = factory.Server;
        var writes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { } methods
                && methods.Any(method => !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method)))
            .ToArray();
        var unclassified = new List<string>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in writes)
        {
            var route = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
            if (name is not null) names.Add(name);
            var segments = route.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var module = segments.Length >= 3 && segments[0] == "api" ? segments[2] : segments.FirstOrDefault() ?? string.Empty;
            var classified = name == TransitionGroupWriteMapV1.WorkDecisionOperation
                || name is not null && (map.ContainsKey(name) || TransitionGroupWriteMapV1.NotStopped.ContainsKey(name))
                || name != TransitionGroupWriteMapV1.WorkDecisionOperation && TransitionGroupWriteMapV1.NotStoppedModules.ContainsKey(module)
                || segments[0] != "api";
            if (!classified) unclassified.Add($"{name ?? "(no name)"} {route}");
        }

        Assert.True(unclassified.Count == 0, "Unclassified writes (group them or list them as not stopped with a reason): "
            + string.Join("; ", unclassified));
        // The two tables name only real writes, and a V2 of a grouped V1 is grouped too.
        Assert.All(map.Keys.Concat(TransitionGroupWriteMapV1.NotStopped.Keys), name => Assert.Contains(name, names));
        Assert.All(names.Where(name => name.EndsWith("V2", StringComparison.Ordinal) && map.ContainsKey(name[..^2] + "V1")),
            name => Assert.True(map.ContainsKey(name), name));
        foreach (var open in new[]
                 {
                     "CreateSalesInvoiceV1", "CreatePurchaseOrderV1", "RecordInventoryStockCountV1", "ClassifyInventoryLabelV1",
                     "ApproveLoadingInstructionDispatchNoteV1", "RecordLoadingInstructionWeighingV1", "ConfirmFinanceBankStatementMatchV1",
                     "ApproveAccountingNormalJournalDraftV1", "CreateAccountingSubledgerControlAccountV1",
                     "RecordSettingsTransitionGroupV1", "RecordSettingsTransitionAutoStopV1",
                 })
        {
            Assert.Empty(TransitionGroupWriteMapV1.GroupsOf(open));
        }
    }

    /// <summary>
    /// Seçenek kartı kararı (NEEDS-SINAN #1189 7885736810, 20 Aralık 2026 ~15.15 UTC M1–M3; M4 ~17.40 UTC): every newly grouped
    /// write is refused with 423 naming exactly its group while that group is stopped, reaches its owner while only another
    /// group is stopped, and reaches it again after the restart. The kinds follow their owner: a cash exchange book value
    /// decision (approve and reject in one Decide… endpoint) is Bank and Cash both ways (a leg may be either account kind); a
    /// supplier return cost exception approval is Stock and its rejection (status only) stays open; a customer return
    /// finalisation is Stock and Party as decided, and so is the purchase invoice finalisation (M3 applied: its outbox consumer
    /// writes the average cost pool); the dispatch note, weighing difference, official sales invoice and
    /// official invoice import kinds stay open (record or status only).
    /// </summary>
    [Fact]
    public async Task The_newly_grouped_invoice_value_and_cost_writes_are_refused_only_while_their_own_group_is_stopped()
    {
        string[] party = [TransitionGroupsV1.Party], stock = [TransitionGroupsV1.Stock];
        var newlyGrouped = new Dictionary<string, (string Segment, string[] Groups)>(StringComparer.Ordinal)
        {
            ["FinalizeSalesInvoiceV1"] = ("sales", party),
            // M3 applied: its outbox consumer writes the Inventory average cost pool, so Stock as well as Party.
            ["FinalizePurchaseIncomingInvoiceV1"] = ("purchasing", [TransitionGroupsV1.Stock, TransitionGroupsV1.Party]),
            ["FinalizeSalesSubcontractServiceInvoiceV1"] = ("sales", party),
            ["ApplyFinanceOfficialInvoiceImportV1"] = ("finance", party),
            ["CompleteFinanceRealizedExchangeDifferencesV1"] = ("finance", party),
            ["DecideFinanceCashExchangeBookValueV1"] = ("finance", [TransitionGroupsV1.Bank, TransitionGroupsV1.Cash]),
            ["ApprovePurchaseSupplierReturnCostExceptionV1"] = ("purchasing", stock),
            ["RecognizeManufacturingOrderCostV1"] = ("manufacturing", stock),
            ["DeclareManufacturingProcessLossV1"] = ("manufacturing", stock),
            ["CloseManufacturingOrderV1"] = ("manufacturing", stock),
            ["ReopenManufacturingOrderV1"] = ("manufacturing", stock),
            ["FinalizeSalesCustomerReturnV1"] = ("sales", [TransitionGroupsV1.Stock, TransitionGroupsV1.Party]),
        };
        Assert.All(newlyGrouped, entry => Assert.Equal(entry.Value.Groups, TransitionGroupWriteMapV1.GroupsOf(entry.Key).ToArray()));
        // The endpoints that write no balance or value stay open (the coordinator's follow-up of the 15.15 decision).
        foreach (var open in new[]
                 {
                     "RecordSalesInvoiceOfficialCancellationV1", "RecordSalesSubcontractInvoiceOfficialCancellationV1",
                     "ApproveFinanceOfficialInvoiceImportBatchV1", "RecordFinanceOfficialSalesInvoiceV1", "ApproveFinanceOfficialSalesInvoiceV1",
                     "RecordPurchaseAdditionalCostV1", "AcceptPurchaseServiceV1", "RecordPurchaseUnorderedAcceptanceV2",
                     "RecordManufacturingOrderNonKgInputV1", "RecordManufacturingWorkInProgressV1",
                 })
        {
            Assert.Equal(TransitionGroupWriteMapV1.NoBalance, TransitionGroupWriteMapV1.NotStopped[open]);
        }

        Assert.DoesNotContain(TransitionGroupWriteMapV1.Pending, TransitionGroupWriteMapV1.NotStopped.Values);
        Assert.DoesNotContain(TransitionGroupWriteMapV1.Pending, TransitionGroupWriteMapV1.NotStoppedWorkDecisionKinds.Values);
        await using var host = await StartAsync(newlyGrouped.ToDictionary(entry => entry.Key, entry => entry.Value.Segment,
            StringComparer.Ordinal));
        foreach (var group in TransitionGroupsV1.All)
        {
            host.Switches.Stop(CompanyA, group);
            foreach (var (operation, (_, own)) in newlyGrouped)
            {
                if (own.Contains(group)) await AssertStoppedAsync(await host.SendAsync(operation, CompanyA), [group]);
                else await AssertWroteAsync(await host.SendAsync(operation, CompanyA), $"{operation} while {group} stopped");
                await AssertReadAsync(await host.SendAsync(operation, CompanyA, HttpMethod.Get));
            }

            foreach (var approve in new[] { true, false })
            {
                var cashKind = await host.DecideAsync("finance.cash-exchange-book-value.v1", CompanyA, approve);
                if (group is TransitionGroupsV1.Bank or TransitionGroupsV1.Cash) await AssertStoppedAsync(cashKind, [group]);
                else await AssertWroteAsync(cashKind, "cash exchange book value kind");
                var returnKind = await host.DecideAsync("purchasing.supplier-return-cost-exception.v1", CompanyA, approve);
                if (group == TransitionGroupsV1.Stock && approve) await AssertStoppedAsync(returnKind, [TransitionGroupsV1.Stock]);
                else await AssertWroteAsync(returnKind, "supplier return cost exception kind");
                foreach (var openKind in new[]
                         {
                             "logistics.dispatch-note.v1", "logistics.weighing-difference.v1", "finance.official-sales-invoice.v1",
                             "finance.official-invoice-import.v1",
                         })
                {
                    await AssertWroteAsync(await host.DecideAsync(openKind, CompanyA, approve), openKind);
                }
            }

            await AssertWroteAsync(await host.SendAsync("FinalizeSalesInvoiceV1", CompanyB), "company B");
            host.Switches.Start(CompanyA, group);
        }

        // Both groups of the customer return and of the purchase invoice stopped: refused naming both (in the groups' order).
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Party);
        foreach (var both in new[] { "FinalizeSalesCustomerReturnV1", "FinalizePurchaseIncomingInvoiceV1" })
            await AssertStoppedAsync(await host.SendAsync(both, CompanyA), [TransitionGroupsV1.Party, TransitionGroupsV1.Stock]);
        host.Switches.Start(CompanyA, TransitionGroupsV1.Stock);
        host.Switches.Start(CompanyA, TransitionGroupsV1.Party);

        foreach (var operation in newlyGrouped.Keys)
            await AssertWroteAsync(await host.SendAsync(operation, CompanyA), operation + " after restart");
        // Each reached its owner once per stop of a group not its own and once after the last restart.
        Assert.All(newlyGrouped, entry => Assert.Equal(TransitionGroupsV1.All.Count - entry.Value.Groups.Length + 1,
            host.Handled.Count(handled => handled.StartsWith($"{entry.Key}|{CompanyA}|", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task The_decision_body_is_read_only_when_one_of_its_kinds_approve_or_reject_groups_is_stopped()
    {
        await using var host = await StartAsync();
        const string batch = "purchasing.goods-receipt-batch.v1";
        // Review A P3-1: nothing stopped — neither direction's body is buffered or read by the guard.
        foreach (var approve in new[] { true, false })
            await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, approve), "open batch");
        // Party is not a group of this kind: still not read.
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Party);
        await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, false), "batch while only party stopped");
        Assert.Equal([false, false, false], host.Buffered.ToArray());

        // Its approve group stopped: the body is read (buffered) and the reject goes through with the whole body.
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, false), "reject while stock stopped");
        Assert.Equal([false, false, false, true], host.Buffered.ToArray());
    }

    [Fact]
    public async Task A_BOM_prefixed_reject_is_read_as_a_reject_and_an_unreadable_switch_still_lets_a_balanceless_reject_through()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        const string batch = "purchasing.goods-receipt-batch.v1";
        static ByteArrayContent Bom(string json)
        {
            var content = new ByteArrayContent([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(json)]);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            return content;
        }

        // Review B P3-3: the endpoint's stream deserializer skips a BOM, so the guard does too — a BOM reject is a reject.
        await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, Bom(DecisionBody(false))), "BOM reject");
        await AssertStoppedAsync(await host.DecideAsync(batch, CompanyA, Bom(DecisionBody(true))), [TransitionGroupsV1.Stock]);
        // The endpoint got the whole body (its reader, like the real stream deserializer, drops the BOM).
        Assert.Equal([$"decision|{batch}|{DecisionBody(false)}"], host.Handled.ToArray());

        // Switches unreadable: the reject that writes no balance stays open, its approve fails closed with the platform 503.
        await AssertWroteAsync(await host.DecideAsync(batch, Unavailable, false), "reject while switches unreadable");
        using var refused = await host.DecideAsync(batch, Unavailable, true);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
    }

    [Fact]
    public async Task A_chunked_decision_body_without_Content_Length_is_read_alike_and_over_64_KiB_takes_the_approve_groups()
    {
        await using var host = await StartAsync();
        host.Switches.Stop(CompanyA, TransitionGroupsV1.Stock);
        const string batch = "purchasing.goods-receipt-batch.v1";
        await AssertWroteAsync(await host.DecideAsync(batch, CompanyA, new ChunkedContent(DecisionBody(false))), "small chunked reject");
        Assert.Equal([(long?)null], host.Lengths.ToArray());
        // Review A P3-2: no Content-Length announces the size; the guard stops reading after 64 KiB + 1 and fails closed.
        var large = "{\"approve\":false,\"reason\":\"" + new string('x', TransitionWriteStopMiddleware.DecisionBodyLimitBytes) + "\"}";
        await AssertStoppedAsync(await host.DecideAsync(batch, CompanyA, new ChunkedContent(large)), [TransitionGroupsV1.Stock]);
        Assert.Equal(1, host.Handled.Count(handled => handled.StartsWith($"decision|{batch}|", StringComparison.Ordinal)));
    }

    /// <summary>A JSON body with no computable length, so it is sent without Content-Length (chunked).</summary>
    private sealed class ChunkedContent : HttpContent
    {
        private readonly byte[] bytes;

        public ChunkedContent(string json)
        {
            bytes = System.Text.Encoding.UTF8.GetBytes(json);
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            stream.WriteAsync(bytes, 0, bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static string DecisionBody(bool approve) =>
        "{\"expectedVersion\":\"1\",\"approve\":" + (approve ? "true" : "false") + ",\"reason\":\"SENTETIK karar\"}";

    private static async Task AssertStoppedAsync(HttpResponseMessage response, string[] groups)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Locked, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(TransitionProblemCodesV1.GroupStopped, body.RootElement.GetProperty("code").GetString());
            Assert.Equal(groups, body.RootElement.GetProperty("groups").EnumerateArray().Select(group => group.GetString()).ToArray());
            TransitionStopSqlSupport.AssertMatchesStoppedSchema(body.RootElement);
        }
    }

    private static async Task AssertWroteAsync(HttpResponseMessage response, string because)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, because);
            Assert.Equal("wrote", await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task AssertReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("read", await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task<Host> StartAsync(IReadOnlyDictionary<string, string>? extra = null)
    {
        var segments = new Dictionary<string, string>(Segments, StringComparer.Ordinal);
        foreach (var (operation, segment) in extra ?? new Dictionary<string, string>()) segments[operation] = segment;
        var switches = new FakeSwitches();
        var handled = new ConcurrentQueue<string>();
        var buffered = new ConcurrentQueue<bool>();
        var lengths = new ConcurrentQueue<long?>();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddProblemDetails();
        builder.Services.AddScoped<CompanyContext>();
        builder.Services.AddScoped<ICompanyContext>(provider => provider.GetRequiredService<CompanyContext>());
        builder.Services.AddSingleton<ISettingsTransitionGroupProviderV1>(switches);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<GoymenERP.BuildingBlocks.Security.IErpAuthorizationService, FakeAuthorization>();
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers.TryGetValue("X-Company-Id", out var company))
                context.RequestServices.GetRequiredService<CompanyContext>().Set(Guid.Parse(company.ToString()));
            await next(context);
        });
        app.UseRouting();
        app.UseMiddleware<TransitionWriteStopMiddleware>();
        foreach (var operation in segments.Keys)
        {
            var path = $"/api/v1/{segments[operation]}/{operation}";
            app.MapPost(path, (HttpContext context) =>
            {
                handled.Enqueue($"{operation}|{context.Request.Headers["X-Company-Id"]}|{context.Request.Headers["Idempotency-Key"]}");
                return Results.Text("wrote");
            }).WithName(operation);
            app.MapGet(path, () => Results.Text("read")).WithName(operation + "Read");
        }

        app.MapPost("/api/v1/work/decisions/{kind}/{id:guid}", async (string kind, HttpContext context) =>
        {
            buffered.Enqueue(context.Request.Body.CanSeek);
            lengths.Enqueue(context.Request.ContentLength);
            using var reader = new StreamReader(context.Request.Body);
            handled.Enqueue($"decision|{kind}|{await reader.ReadToEndAsync()}");
            return Results.Text("wrote");
        }).WithName(TransitionGroupWriteMapV1.WorkDecisionOperation);

        await app.StartAsync();
        return new Host(app, switches, handled, segments, buffered, lengths);
    }

    private sealed class Host(WebApplication app, FakeSwitches switches, ConcurrentQueue<string> handled,
        IReadOnlyDictionary<string, string> segments, ConcurrentQueue<bool> buffered, ConcurrentQueue<long?> lengths) : IAsyncDisposable
    {
        public FakeSwitches Switches => switches;
        public IReadOnlyCollection<string> Handled => handled;

        /// <summary>Per decision that reached the endpoint: whether its body had been made seekable (buffered by the guard).</summary>
        public IReadOnlyCollection<bool> Buffered => buffered;

        /// <summary>Per decision that reached the endpoint: its Content-Length (null when sent chunked).</summary>
        public IReadOnlyCollection<long?> Lengths => lengths;

        public Task<HttpResponseMessage> SendAsync(string operation, Guid? company, HttpMethod? method = null, string? key = null,
            string? user = null)
        {
            var request = new HttpRequestMessage(method ?? HttpMethod.Post, $"/api/v1/{segments[operation]}/{operation}");
            return SendAsync(request, company, key, user);
        }

        public Task<HttpResponseMessage> DecideAsync(string kind, Guid company, bool approve) =>
            DecideAsync(kind, company, DecisionBody(approve));

        public Task<HttpResponseMessage> DecideAsync(string kind, Guid company, string body, string mediaType = "application/json") =>
            SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/v1/work/decisions/{kind}/{Guid.NewGuid():D}")
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType),
            }, company, null, null);

        public Task<HttpResponseMessage> DecideAsync(string kind, Guid company, HttpContent content) =>
            SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/v1/work/decisions/{kind}/{Guid.NewGuid():D}") { Content = content },
                company, null, null);

        private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Guid? company, string? key, string? user)
        {
            request.Headers.Add("Idempotency-Key", key ?? "SENTETIK-transition-" + Guid.NewGuid().ToString("N"));
            if (company is { } id) request.Headers.Add("X-Company-Id", id.ToString("D"));
            if (user is not null) request.Headers.Add("X-Test-User", user);
            return app.GetTestClient().SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    /// <summary>Grants every asked name except to the SENTETIK caller without any module right.</summary>
    private sealed class FakeAuthorization(IHttpContextAccessor accessor) : GoymenERP.BuildingBlocks.Security.IErpAuthorizationService
    {
        public Task<GoymenERP.BuildingBlocks.Security.AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId,
            IReadOnlyCollection<string> permissions, CancellationToken cancellationToken = default)
        {
            var granted = accessor.HttpContext?.Request.Headers["X-Test-User"].ToString() != Unauthorized;
            return Task.FromResult(new GoymenERP.BuildingBlocks.Security.AuthorizationSnapshot("SENTETIK", new HashSet<Guid> { companyId },
                permissions.ToDictionary(name => name, _ => granted
                    ? new GoymenERP.BuildingBlocks.Security.PermissionScope(true, true, new HashSet<string>(["SENTETIK"]),
                        new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                    : GoymenERP.BuildingBlocks.Security.PermissionScope.Denied)));
        }

        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<GoymenERP.BuildingBlocks.Security.PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeSwitches : ISettingsTransitionGroupProviderV1
    {
        private readonly ConcurrentDictionary<(Guid, string), bool> stopped = new();

        public void Stop(Guid company, string group) => stopped[(company, group)] = true;

        public void Start(Guid company, string group) => stopped[(company, group)] = false;

        public Task<SettingsTransitionGroupsV1> GetGroupsAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            if (companyId == Unavailable) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
            if (companyId == Invalid) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            if (companyId == Denied) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
            return Task.FromResult(new SettingsTransitionGroupsV1(companyId, TransitionGroupsV1.All.Select(group =>
                stopped.TryGetValue((companyId, group), out var value)
                    ? new SettingsTransitionGroupStateV1(group, value ? TransitionGroupStateV1.Stopped : TransitionGroupStateV1.Active, 1)
                    : new SettingsTransitionGroupStateV1(group, TransitionGroupStateV1.NotRecorded, 0)).ToArray()));
        }
    }
}

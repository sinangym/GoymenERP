using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// İP-08 / M3 (YOL-D64; SINAN-CEVAP #1189 7884088731): the ONE table of which write commands belong to which reconciliation
/// group. A stop covers only its group: e.g. a stopped Bank closes the bank movement commands below and nothing else; the
/// other groups, the ledger (accounting) and the commercial documents (orders, invoices) stay open.
/// <para>
/// A command that moves two groups' balances is listed under both (e.g. a bank collection from a customer is Bank and
/// Party); it is refused while EITHER group is stopped. Where the endpoint alone cannot tell a bank from a cash account (the
/// account kind is in the body) the command is listed under every kind it can move. Commands that move no reconciled
/// balance (drafts, proposals, master data, limits, allocations) and commands whose effect was not established from the
/// code (see the module README's "Belirsiz" list) are not listed: they stay open.
/// </para>
/// </summary>
public static class TransitionGroupWriteMapV1
{
    private const string P = TransitionGroupsV1.Party;
    private const string B = TransitionGroupsV1.Bank;
    private const string C = TransitionGroupsV1.Cash;
    private const string S = TransitionGroupsV1.Stock;

    /// <summary>operationId (the endpoint name) → the groups whose stop refuses it.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Commands { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            // Bank / cash movements (Finance treasury ledger: payments, receipts, transfers, credit, expenses).
            ["RecordFinanceManualBankPaymentV1"] = [B, P],
            ["ApproveFinanceManualBankPaymentV1"] = [B, P],
            ["ApproveFinanceManualBankPaymentReversalV1"] = [B, P],
            ["RecordFinanceManualReceiptV1"] = [P, B, C],
            ["ApproveFinanceManualReceiptReversalV1"] = [P, B, C],
            ["ApproveFinanceCashReceiptV1"] = [P, C],
            ["RejectFinanceCashReceiptV1"] = [P, C],
            ["CommitFinanceCashTransferV1"] = [B, C],
            ["DecideFinanceCreditMovementV1"] = [B],
            ["ApproveFinanceExpensePaymentV1"] = [B, C],
            ["RecordFinanceExpensePaymentV1"] = [B, C],
            ["ApproveFinanceRecordedExpensePaymentV1"] = [B, C],
            ["RejectFinanceRecordedExpensePaymentV1"] = [B, C],
            ["CollectFinanceCustomerInstrumentV1"] = [B],
            ["PayFinanceGivenInstrumentV1"] = [B],
            // Openings (the opening movements feed both the party and the treasury ledger).
            ["ApproveFinanceOpeningBalanceV1"] = [P, B, C],
            ["ApproveFinanceOpeningBalanceReversalV1"] = [P, B, C],
            ["DecideFinanceOpenItemOpeningBatchV1"] = [P],
            ["DecideFinanceInstrumentOpeningBatchV1"] = [P],
            ["ReverseFinanceInstrumentOpeningLinesV1"] = [P],
            // Party (cari) debit/credit: offsets, balance transfers, instruments, and an invoice's separate finance admission.
            ["ApproveFinancePartyOffsetV1"] = [P],
            ["ApproveFinancePartyOffsetReversalV1"] = [P],
            ["RecordFinancePartyBalanceTransferV1"] = [P],
            ["ReceiveFinanceCustomerInstrumentV1"] = [P],
            ["EndorseFinanceCustomerInstrumentV1"] = [P],
            ["ChangeFinanceCustomerInstrumentStatusV1"] = [P],
            ["SettleFinanceCustomerInstrumentEndorsementsV1"] = [P],
            ["IssueFinanceGivenInstrumentV1"] = [P],
            ["ChangeFinanceGivenInstrumentStatusV1"] = [P],
            ["ResendSalesInvoiceFinanceAdmissionV1"] = [P],
            ["RetrySalesOfficialInvoiceCancellationFinanceV1"] = [P],
            ["ResendFinanceSalesSubcontractServiceInvoiceV1"] = [P],
            ["RetryPurchaseIncomingInvoiceFinanceAdmissionV1"] = [P],
            // Stock movements (Inventory stock movement kinds: receipt, issue, return, count, scrap, transfer legs).
            ["RecordInventoryLabelTransformationV1"] = [S],
            ["DecideInventoryOpeningBatchV1"] = [S],
            ["DecideInventoryOpeningCostV1"] = [S],
            ["RecordInventoryOpeningCountV1"] = [S],
            ["DecideInventoryStockCountV1"] = [S],
            ["DecideInventoryStockScrapV1"] = [S],
            ["DispatchInventoryTransferV1"] = [S],
            ["CancelInventoryTransferDispatchV1"] = [S],
            ["ReceiveInventoryTransferLineV1"] = [S],
            ["DecideInventoryTransferLossV1"] = [S],
            ["DecideInventoryTransferOverageV1"] = [S],
            ["ReverseInventoryTransferV1"] = [S],
            ["RecordPurchaseGoodsReceiptV1"] = [S],
            ["ApprovePurchaseGoodsReceiptBatchV1"] = [S],
            ["ReversePurchaseGoodsReceiptV1"] = [S],
            ["ReversePurchaseGoodsReceiptsV1"] = [S],
            ["RecordPurchaseUnorderedPhysicalReceiptV1"] = [S],
            ["CreatePurchaseSupplierReturnV1"] = [S],
            ["RecordLoadingInstructionShipmentV1"] = [S],
            ["RecordLoadingInstructionDeliveryV1"] = [S],
            ["ShipLogisticsSubcontractDeliveryV1"] = [S],
            ["ApproveLogisticsCustomerReturnV1"] = [S],
            ["IssueManufacturingInputV1"] = [S],
            ["ReturnManufacturingInputV1"] = [S],
            ["DeclareManufacturingOutputV1"] = [S],
            ["CorrectManufacturingOutputV1"] = [S],
        };

    /// <summary>The groups of an endpoint name, or an empty list (the endpoint is never refused by a stop).</summary>
    public static IReadOnlyList<string> GroupsOf(string? operationId) =>
        operationId is not null && Commands.TryGetValue(operationId, out var groups) ? groups : [];
}

/// <summary>
/// İP-08 / M3: the single write guard. It runs after authentication, the company context and endpoint authorization (so an
/// unauthenticated or forbidden caller learns nothing about the switches) and before the handler.
/// <list type="bullet">
/// <item>An endpoint not in <see cref="TransitionGroupWriteMapV1"/>, a read, or no company context: continues unchanged.</item>
/// <item>None of the endpoint's groups stopped (not recorded or recorded open): continues unchanged.</item>
/// <item>One of its groups stopped: 423 <c>transition_group_stopped</c> with the stopped group(s) in <c>groups</c>. Nothing
/// reaches the module, so nothing is recorded and the Idempotency-Key is not consumed: a key whose command already
/// succeeded is refused too (its replay answers again after the group is restarted; the original record is untouched).</item>
/// <item>Switches unreadable (Settings unavailable or a stored row of the wrong shape): code-less 503 for a mapped write only
/// (fail closed: a stop cannot be ruled out). Reads and unmapped writes are not touched.</item>
/// </list>
/// </summary>
public sealed class TransitionWriteStopMiddleware(RequestDelegate next, ILogger<TransitionWriteStopMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext httpContext, ICompanyContext companyContext)
    {
        var endpoint = httpContext.GetEndpoint();
        var groups = endpoint is not null && IsWrite(httpContext.Request.Method)
            ? TransitionGroupWriteMapV1.GroupsOf(endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)
            : [];
        if (groups.Count == 0 || !companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            await next(httpContext);
            return;
        }

        var provider = httpContext.RequestServices.GetService<ISettingsTransitionGroupProviderV1>();
        SettingsTransitionGroupsV1 state;
        try
        {
            state = provider is null
                ? throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable)
                : await provider.GetGroupsAsync(companyContext.CompanyId, httpContext.RequestAborted);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == CompanyPolicyProblemCodesV1.AccessDenied)
        {
            await next(httpContext);
            return;
        }
        catch (SettingsPrerequisiteException exception)
        {
            logger.LogWarning(
                "Reconciliation group switches unreadable; guarded write refused with 503. CompanyId={CompanyId} Path={Path} Code={Code}",
                companyContext.CompanyId, httpContext.Request.Path.Value, exception.Code);
            httpContext.Response.Headers.CacheControl = "private, no-store";
            await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(httpContext);
            return;
        }

        var stopped = state.StoppedAmong(groups);
        if (stopped.Count == 0)
        {
            await next(httpContext);
            return;
        }

        logger.LogInformation(
            "Guarded write refused: reconciliation group stopped. CompanyId={CompanyId} Groups={Groups} Path={Path} Method={Method}",
            companyContext.CompanyId, string.Join(',', stopped), httpContext.Request.Path.Value, httpContext.Request.Method);
        httpContext.Response.Headers.CacheControl = "private, no-store";
        await Results.Problem(
                title: "Mutabakat grubu durduruldu.",
                detail: $"Bu şirkette {string.Join(", ", stopped.Select(Label))} grubunda ERP'de kayıt girişi durduruldu; bu kayıt Mikro'da sürer. "
                    + "Diğer gruplar ve okuma ekranları açıktır. Grup yeniden başlatılınca aynı istek tekrar gönderilebilir.",
                statusCode: StatusCodes.Status423Locked,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = TransitionProblemCodesV1.GroupStopped,
                    ["groups"] = stopped,
                })
            .ExecuteAsync(httpContext);
    }

    private static bool IsWrite(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    private static string Label(string group) => group switch
    {
        TransitionGroupsV1.Party => "cari",
        TransitionGroupsV1.Bank => "banka",
        TransitionGroupsV1.Cash => "kasa",
        TransitionGroupsV1.Stock => "stok",
        _ => group,
    };
}

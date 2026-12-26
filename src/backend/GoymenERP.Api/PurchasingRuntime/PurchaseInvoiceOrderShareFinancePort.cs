using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// FNS-D277: Finance's order share question, answered from Purchasing's own read. Translation only: Purchasing's proved part becomes
/// the verified share and the unassigned part names no order, so nothing divided by a ratio reaches Finance as certain. A failed,
/// foreign or inconsistent answer is Unavailable, never an empty share or a zero return.
/// </summary>
public sealed class PurchaseInvoiceOrderShareFinancePort(IPurchaseInvoiceOrderShareReadPortV1 shares) : IFinanceInvoiceOrderSharePortV1
{
    public async Task<FinanceInvoiceOrderShareAnswerV1> ReadAsync(Guid companyId, Guid invoiceId, CancellationToken cancellationToken)
    {
        PurchaseInvoiceOrderShareAnswerV1 answer;
        try
        {
            answer = await shares.ReadAsync(companyId, invoiceId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return FinanceInvoiceOrderShareAnswerV1.Unavailable(invoiceId);
        }

        return answer switch
        {
            { Outcome: PurchaseInvoiceOrderShareOutcomeV1.NotFound } => new(FinanceInvoiceOrderShareOutcomeV1.NotFound, invoiceId),
            { Outcome: PurchaseInvoiceOrderShareOutcomeV1.NotFinal } => new(FinanceInvoiceOrderShareOutcomeV1.NotFinal, invoiceId),
            { Outcome: PurchaseInvoiceOrderShareOutcomeV1.Found, Orders: { } orders } when Consistent(answer, orders, invoiceId) => new(
                FinanceInvoiceOrderShareOutcomeV1.Found, invoiceId, answer.CurrencyId, Text(answer.Payable),
                [.. orders.Select(order => new FinanceInvoiceOrderShareV1(order.PurchaseOrderId, Text(order.PayAmount), Text(order.ReturnedAmount)))],
                Text(answer.UnprovenReturnedAmount), [.. answer.ReturnInvoiceIds]),
            _ => FinanceInvoiceOrderShareAnswerV1.Unavailable(invoiceId),
        };
    }

    /// <summary>What Purchasing's contract promises; an answer that breaks it is not certain for any order.</summary>
    private static bool Consistent(PurchaseInvoiceOrderShareAnswerV1 answer, IReadOnlyList<PurchaseInvoiceOrderShareV1> orders, Guid invoiceId) =>
        answer.InvoiceId == invoiceId && answer.CurrencyId != Guid.Empty && answer.Unassigned >= 0m && answer.UnprovenReturnedAmount >= 0m
        && orders.All(order => order.PurchaseOrderId != Guid.Empty && order.PayAmount >= 0m && order.ReturnedAmount >= 0m)
        && orders.Select(order => order.PurchaseOrderId).Distinct().Count() == orders.Count
        && orders.Sum(order => order.PayAmount) + answer.Unassigned == answer.Payable;

    private static string Text(decimal amount) => amount.ToString("0.############################", CultureInfo.InvariantCulture);
}

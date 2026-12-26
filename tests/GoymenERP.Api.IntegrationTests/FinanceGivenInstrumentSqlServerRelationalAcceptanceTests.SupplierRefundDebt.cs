using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D253 / FNS-D289 over real SQL (SENTETIK): own cheques to a supplier that still owes a refund.</summary>
public sealed partial class FinanceGivenInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D253_a_cheque_pays_the_debt_of_a_supplier_that_owes_a_refund_but_is_no_advance_to_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        await run.SeedPayableAsync(owners, "1500.00");
        await run.ScalarAsync<int>("INSERT INTO finance.CustomerReturnCredits (Id, CompanyId, SourceKind, DocumentId, DocumentVersion, OriginalInvoiceId, "
            + "OriginalInvoiceVersion, PartyId, CompanyAccountId, CurrencyId, AmountText, AppliedAmountText, AdvanceAmountText, BusinessDate, "
            + "IdempotencyKeyHash, PayloadHash, ActorId, ResultJson, CorrelationId, AcceptedAtUtc) VALUES (NEWID(), @c, "
            + "'official.supplier-return-invoice.v1', NEWID(), '1', NEWID(), '1', @p, @a, @cur, '10.00', '0.00', '10.00', '2026-09-01', "
            + "REPLICATE('a', 64), REPLICATE('b', 64), N'SENTETIK', N'{}', N'SENTETIK', SYSDATETIMEOFFSET()); SELECT 1;",
            ("@c", CompanyA), ("@p", owners.Party), ("@a", owners.Account), ("@cur", Currency));

        async Task<(CommandOutcome, string?)> IssueAsync(string serial, string amount, FinanceOutgoingPurposeV1 purpose)
        {
            await using var scope = run.Instruments(owners, correlation: $"debt-{serial}");
            var result = await scope.Service.IssueAsync(scope.Context, Key($"debt-{serial}"), Issue(owners) with
            {
                SerialNumber = $"SENTETIK-{serial}", Money = new MoneyText(amount, Currency), Purpose = purpose,
            }, CancellationToken.None);
            return (result.Outcome, result.Issues.FirstOrDefault()?.Code);
        }

        var refused = (CommandOutcome.ValidationFailed, (string?)FinanceSupplierRefundDebtCodesV1.InstrumentAdvance);
        Assert.Equal(refused, await IssueAsync("avans", "1.00", FinanceOutgoingPurposeV1.SupplierAdvance));
        Assert.Equal(refused, await IssueAsync("fazla", "1500.01", FinanceOutgoingPurposeV1.SupplierPayment));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await IssueAsync("borc", "1500.00", FinanceOutgoingPurposeV1.SupplierPayment));
        // The first cheque already uses the debt: nothing is left for a second one.
        Assert.Equal(refused, await IssueAsync("ikinci", "0.01", FinanceOutgoingPurposeV1.SupplierPayment));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstruments"));
    }
}

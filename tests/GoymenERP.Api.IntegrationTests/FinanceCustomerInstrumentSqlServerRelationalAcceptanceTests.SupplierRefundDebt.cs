using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D253 / FNS-D289 over real SQL (SENTETIK): a customer cheque endorsed to a supplier that still owes a refund.</summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D253_nothing_is_endorsed_as_an_advance_to_a_supplier_that_owes_a_refund()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var supplier = (Party: Guid.NewGuid(), Account: Guid.NewGuid());
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));
        await run.ScalarAsync<int>("INSERT INTO finance.CustomerReturnCredits (Id, CompanyId, SourceKind, DocumentId, DocumentVersion, OriginalInvoiceId, "
            + "OriginalInvoiceVersion, PartyId, CompanyAccountId, CurrencyId, AmountText, AppliedAmountText, AdvanceAmountText, BusinessDate, "
            + "IdempotencyKeyHash, PayloadHash, ActorId, ResultJson, CorrelationId, AcceptedAtUtc) VALUES (NEWID(), @c, "
            + "'official.supplier-return-invoice.v1', NEWID(), '1', NEWID(), '1', @p, @a, @cur, '10.00', '0.00', '10.00', '2026-09-01', "
            + "REPLICATE('a', 64), REPLICATE('b', 64), N'SENTETIK', N'{}', N'SENTETIK', SYSDATETIMEOFFSET()); SELECT 1;",
            ("@c", CompanyA), ("@p", supplier.Party), ("@a", supplier.Account), ("@cur", Currency));

        async Task<(CommandOutcome, string?)> EndorseAsync(string key, FinanceOutgoingPurposeV1 purpose)
        {
            await using var scope = run.Instruments(CompanyA, owners);
            var result = await scope.Service.EndorseAsync(scope.Context, Key(key), new CustomerInstrumentEndorseRequest(instrument.Id, "1",
                supplier.Party, supplier.Account, new DateOnly(2026, 9, 26), "SENTETIK ciro", Purpose: purpose), CancellationToken.None);
            return (result.Outcome, result.Issues.FirstOrDefault()?.Code);
        }

        var refused = (CommandOutcome.ValidationFailed, (string?)FinanceSupplierRefundDebtCodesV1.InstrumentAdvance);
        Assert.Equal(refused, await EndorseAsync("debt-advance", FinanceOutgoingPurposeV1.SupplierAdvance));
        // The company owes this supplier no invoice, so the whole cheque would be an advance whatever it is called.
        Assert.Equal(refused, await EndorseAsync("debt-payment", FinanceOutgoingPurposeV1.SupplierPayment));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT [Status] FROM finance.CustomerInstruments WHERE Id=@id", ("@id", instrument.Id)));
        await run.ScalarAsync<int>("DELETE FROM finance.CustomerReturnCredits; SELECT 1;");
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await EndorseAsync("debt-none", FinanceOutgoingPurposeV1.SupplierAdvance));
    }
}

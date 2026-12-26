using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D276 on a REAL SQL Server with the REAL host: a customer cheque endorsed to a supplier whose collection
/// the endorsee VERIFIED with a document is the customer's money for the cash cover (peşin shipment gate) and the refundable
/// measure alike — one shared balance (<see cref="FinanceVerifiedEndorsement"/>). Without the document it is nothing. A cash
/// shipment and a refund racing on it use it exactly once (the customer-account lock). Revoking the settlement removes the
/// unused right: a pending refund is refused at its record re-check and a new shipment holds. SYNTHETIC rows written as their
/// owners write them; TL amounts.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cash_verified_endorsement_is_one_shared_balance_for_shipment_and_refund_and_its_revocation_stops_both_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);

        // Unverified: a settlement without a document is no money — the refund of 0.01 is refused, the shipment holds.
        var (party0, account0) = await CashCustomer(run);
        var order0 = await CashOrder(run, party0, account0, "1", "3333.33", "ciro-unverified");
        await SettledEndorsementAsync(run, order0, "4000.00", verified: false);
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await RefundAsync(run, order0, "0.01"))!.Value.Issue.Code);
        Assert.Equal(SalesShipmentPaymentResultV1.Hold, (await CashStageAsync(run, Vehicle(order0, "1"))).Result);

        // Verified 4 000 (unallocated): a 4 000 refund and a 4 000 vehicle at once — exactly one uses it.
        var (party1, account1) = await CashCustomer(run);
        var order1 = await CashOrder(run, party1, account1, "1", "3333.33", "ciro-race");
        await SettledEndorsementAsync(run, order1, "4000.00", verified: true);
        var refundTask = RefundAsync(run, order1, "4000.00");
        var shipTask = CashStageAsync(run, Vehicle(order1, "1"));
        await Task.WhenAll(refundTask, shipTask);
        var refunded = (await refundTask) is null;
        var shipped = (await shipTask).Result == SalesShipmentPaymentResultV1.Covered;
        Assert.True(refunded ^ shipped, $"refunded={refunded} shipped={shipped}");
        Assert.Equal(4000m, await UsedAsync(run, account1) + await RefundedAsync(run, account1));

        // Verified 4 000; a 1 000 refund request is reserved (draft) while the right stands; the settlement is then revoked:
        // the refund's record re-check (its own transaction, the same measure) is refused, and a new shipment holds.
        var (party2, account2) = await CashCustomer(run);
        var order2 = await CashOrder(run, party2, account2, "1", "3333.33", "ciro-revoke");
        var instrument = await SettledEndorsementAsync(run, order2, "4000.00", verified: true);
        Assert.Null(await ReserveAsync(run, order2, "1000.00"));
        await RevokeAsync(run, instrument);
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await RefundAsync(run, order2, "1000.00"))!.Value.Issue.Code);
        Assert.Equal(SalesShipmentPaymentResultV1.Hold, (await CashStageAsync(run, Vehicle(order2, "1"))).Result);
        Assert.Equal((0m, 0m), (await UsedAsync(run, account2), await RefundedAsync(run, account2)));
    }

    /// <summary>
    /// 52729 side effect kept: a cash refund is only for money that really came into the till
    /// or the bank. A 1 000 invoice closed by a party offset (mahsup, no money moved) and then returned in full: the 1 000 return
    /// advance gives NO cash refund right (0.01 is refused), but it stays the customer's credit — the Sales risk / limit balance
    /// deductions still show 1 000 (usable against the next invoice).
    /// </summary>
    [SqlServerFact]
    public async Task Cash_return_of_an_invoice_closed_by_offset_gives_no_cash_refund_and_the_customer_credit_of_1000_stands_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CashCustomer(run);
        var order = await CashOrder(run, party, account, "1", "3333.33", "mahsup-iade");
        var today = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(DateTimeOffset.UtcNow);
        var invoice = Guid.NewGuid();
        var receivable = await CashOpenItem(run, order, "1000", today.AddDays(30), invoice);
        var payable = await CashOpenItem(run, order, "1000", today.AddDays(30), payable: true);
        // Mahsup: the 1 000 invoice netted with a 1 000 supplier payable — both go to zero, no money moves.
        foreach (var item in new[] { receivable, payable })
        {
            await run.ScalarAsync<int>("UPDATE finance.OpenItems SET OutstandingAmountText = '0', Status = @closed, Version = Version + 1 "
                + "WHERE Id = @id; SELECT 1", ("@id", item), ("@closed", FinanceOpenItemStatuses.Closed));
        }

        // The full return finds nothing open: a 1 000 advance.
        await CashReturnCreditAsync(run, order, invoice, "1000");

        // No cash refund right (nothing came into the till or the bank) ...
        Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, (await RefundAsync(run, order, "0.01"))!.Value.Issue.Code);
        Assert.Equal(0m, await RefundedAsync(run, account));
        // ... but the customer's credit of 1 000 stands (the limit's balance deductions; no refund on the debt side).
        Assert.Equal((1000m, 0m), await LimitAsync(run, order));
    }

    /// <summary>
    /// A customer cheque endorsed to a supplier and settled — with the verifying document on the settlement step or, for
    /// <paramref name="verified"/> false, without it (a settlement recorded before FNS-D276) — as the portfolio writes it.
    /// </summary>
    private static async Task<Guid> SettledEndorsementAsync(Run run, SalesOrderDraft order, string amount, bool verified)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(new AuditEventCollector(), company)).Options, company);
        var id = Guid.NewGuid(); var at = TimeProvider.System.GetUtcNow();
        var endorsee = (Party: Guid.NewGuid(), Account: Guid.NewGuid());
        db.CustomerInstruments.Add(new CustomerInstrumentRow
        {
            Id = id, CompanyId = CompanyA, Version = 3, Kind = (int)CustomerInstrumentKind.Cheque,
            Status = (int)CustomerInstrumentStatus.EndorsementSettled, PartyId = order.Header.PartyId,
            CompanyAccountId = order.Header.CompanyAccountId, SerialNumber = $"SENTETIK-CIRO-{id:N}"[..30], Drawer = "SENTETIK Keşideci",
            BankName = "SENTETIK Banka", DueOn = Day, ReceivedOn = Day.AddDays(-30), StatusChangedOn = Day, CurrencyId = CashCurrency,
            AmountText = amount, ProfileId = "SENTETIK", ProfileVersion = "1", ReceivedBy = run.Actor, ReceivedAtUtc = at,
            UpdatedBy = run.Actor, UpdatedAtUtc = at, EndorseePartyId = endorsee.Party, EndorseeCompanyAccountId = endorsee.Account,
        });
        db.CustomerInstrumentMovements.AddRange(
            Step(1, null, CustomerInstrumentStatus.InPortfolio, Day.AddDays(-30)),
            Step(2, CustomerInstrumentStatus.InPortfolio, CustomerInstrumentStatus.Endorsed, Day.AddDays(-20)),
            Step(3, CustomerInstrumentStatus.Endorsed, CustomerInstrumentStatus.EndorsementSettled, Day));
        var endorsement = db.CustomerInstrumentMovements.Local.Single(step => step.Version == 2);
        endorsement.EndorseePartyId = endorsee.Party;
        endorsement.EndorseeCompanyAccountId = endorsee.Account;
        if (verified)
        {
            var settlement = db.CustomerInstrumentMovements.Local.Single(step => step.Version == 3);
            settlement.EvidenceKind = (int)CustomerInstrumentSettlementEvidenceKind.BankStatementLine;
            settlement.EvidenceReference = $"SENTETIK-EKSTRE-{id:N}";
            settlement.EvidenceReferenceKey = CustomerInstrumentSettlementEvidenceRules.ReferenceKey(
                CustomerInstrumentSettlementEvidenceKind.BankStatementLine, settlement.EvidenceReference);
            settlement.EvidenceDocumentOn = Day;
        }

        await db.SaveChangesAsync();
        return id;

        CustomerInstrumentMovementRow Step(long version, CustomerInstrumentStatus? from, CustomerInstrumentStatus to, DateOnly on) => new()
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = id, Version = version, FromStatus = (int?)from, ToStatus = (int)to,
            OccurredOn = on, RecordedBy = run.Actor, RecordedAtUtc = at, CorrelationId = run.Correlation,
        };
    }

    /// <summary>The revoked settlement's facts as the portfolio writes them (status, the party step naming the endorsee).</summary>
    private static async Task RevokeAsync(Run run, Guid instrument) =>
        await run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstruments SET [Status] = 4, Version = 4 WHERE Id = @i; "
            + "INSERT INTO finance.CustomerInstrumentMovements (Id, CompanyId, InstrumentId, Version, FromStatus, ToStatus, OccurredOn, "
            + "EndorseePartyId, EndorseeCompanyAccountId, Note, RecordedBy, RecordedAtUtc, CorrelationId) "
            + "SELECT NEWID(), CompanyId, Id, 4, 8, 4, StatusChangedOn, EndorseePartyId, EndorseeCompanyAccountId, N'SENTETIK karşılıksız', "
            + "N'SENTETIK', SYSUTCDATETIME(), N'SENTETIK' FROM finance.CustomerInstruments WHERE Id = @i; SELECT 1", ("@i", instrument));
}

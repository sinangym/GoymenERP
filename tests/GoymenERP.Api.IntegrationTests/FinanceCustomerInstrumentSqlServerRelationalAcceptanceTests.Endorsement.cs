using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f1a (SINAN-CEVAP 7555933914 items 1 and 2) against a REAL SQL Server: an endorsement to a supplier is one save — the
/// instrument, ONE movement naming the endorsee and the command record — read back by the party ledger as the customer's
/// credit and the supplier's debit (no money event, no receipt source); the dishonour after it re-opens both once; a race of
/// two endorsements or two dishonours leaves one party step; the database's own checks refuse an endorsee on a non-party
/// step, a second endorsement step and an endorsement to the instrument's own account; the Sales risk port reads it as
/// documentary risk outside its covering part; and AddCustomerInstrumentEndorsement's Down refuses (52572) while an
/// endorsement exists. Owner ports, the open period and the permissions are SENTETIK test inputs.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_endorsement_closes_both_sides_in_one_save_and_its_dishonour_reopens_both_exactly_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var supplier = (Party: Guid.NewGuid(), Account: Guid.NewGuid());
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));
        var endorse = new CustomerInstrumentEndorseRequest(instrument.Id, "1", supplier.Party, supplier.Account,
            new DateOnly(2026, 9, 26), "SENTETIK ciro", Purpose: FinanceOutgoingPurposeV1.SupplierPayment);

        CustomerInstrumentCommandResult endorsed;
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            endorsed = await scope.Service.EndorseAsync(scope.Context, Key("endorse"), endorse, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, CustomerInstrumentStatus.Endorsed), (endorsed.Outcome, endorsed.Resource!.Status));
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var replay = await scope.Service.EndorseAsync(scope.Context, Key("endorse"), endorse, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true), (replay.Outcome, replay.IsReplay));
            Assert.Equal(CommandOutcome.VersionConflict,
                (await scope.Service.EndorseAsync(scope.Context, Key("endorse-stale"), endorse, CancellationToken.None)).Outcome);
        }

        Assert.Equal(7, await run.ScalarAsync<int>("SELECT [Status] FROM finance.CustomerInstruments WHERE Id=@id", ("@id", instrument.Id)));
        Assert.Equal(supplier.Account, await run.ScalarAsync<Guid>(
            "SELECT EndorseeCompanyAccountId FROM finance.CustomerInstruments WHERE Id=@id", ("@id", instrument.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE EndorseePartyId=@party AND FromStatus=1 AND ToStatus=7",
            ("@party", supplier.Party)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptDrafts"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Commands WHERE CommandName=@command", ("@command", CustomerInstrumentService.EndorseCommand)));

        // The party ledgers, through their real SQL translation: one row on each side.
        var customer = await LedgerAsync(run, owners.Party, owners.Account);
        Assert.Equal((PartyLedgerEntryKind.CustomerInstrumentEndorsement, PartyLedgerSide.Credit, "1000.00"),
            (Assert.Single(customer.Entries).Kind, customer.Entries[0].Side, customer.Entries[0].Amount.Money!.Amount));
        var given = await LedgerAsync(run, supplier.Party, supplier.Account);
        Assert.Equal((PartyLedgerEntryKind.EndorsedInstrumentToSupplier, PartyLedgerSide.Debit),
            (Assert.Single(given.Entries).Kind, given.Entries[0].Side));
        var risk = await RiskAsync(run, owners);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRisk!.Amounts);
        Assert.Empty(risk.DocumentaryRiskCovering!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.BalanceDeductions!.Amounts);

        // The database refuses what the service never writes: the endorsee changed to the instrument's own account, an
        // endorsee on a non-party step, and a second endorsement step of the instrument.
        var ownAccount = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstruments SET EndorseeCompanyAccountId = CompanyAccountId WHERE Id=@id; SELECT 1",
            ("@id", instrument.Id)));
        Assert.Equal(547, ownAccount.Number);
        var nonParty = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>("""
            INSERT INTO finance.CustomerInstrumentMovements (Id, CompanyId, InstrumentId, Version, FromStatus, ToStatus, OccurredOn,
                EndorseePartyId, EndorseeCompanyAccountId, RecordedBy, RecordedAtUtc, CorrelationId)
            VALUES (NEWID(), @company, @id, 9, 7, 8, '2026-10-20', @party, @account, 'SENTETIK', SYSUTCDATETIME(), 'SENTETIK');
            SELECT 1
            """, ("@company", CompanyA), ("@id", instrument.Id), ("@party", supplier.Party), ("@account", supplier.Account)));
        Assert.Equal(547, nonParty.Number);
        var second = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>("""
            INSERT INTO finance.CustomerInstrumentMovements (Id, CompanyId, InstrumentId, Version, FromStatus, ToStatus, OccurredOn,
                EndorseePartyId, EndorseeCompanyAccountId, RecordedBy, RecordedAtUtc, CorrelationId)
            VALUES (NEWID(), @company, @id, 9, 1, 7, '2026-10-20', @party, @account, 'SENTETIK', SYSUTCDATETIME(), 'SENTETIK');
            SELECT 1
            """, ("@company", CompanyA), ("@id", instrument.Id), ("@party", supplier.Party), ("@account", supplier.Account)));
        Assert.Contains(second.Number, new[] { 2601, 2627 });

        // Two dishonours at once (different actors and keys): one re-opens both sides, the other loses.
        async Task<CustomerInstrumentCommandResult> BounceAsync(string key, string actor)
        {
            await using var scope = run.Instruments(CompanyA, owners, actor: actor);
            return await scope.Service.ChangeStatusAsync(scope.Context, Key(key), new CustomerInstrumentStatusChangeRequest(
                instrument.Id, "2", CustomerInstrumentTransition.Dishonour, new DateOnly(2026, 10, 20), null, null),
                CancellationToken.None);
        }

        var bounces = await Task.WhenAll(Task.Run(() => BounceAsync("bounce-a", "SENTETIK-a")),
            Task.Run(() => BounceAsync("bounce-b", "SENTETIK-b")));
        Assert.Single(bounces, result => result.Outcome == CommandOutcome.Succeeded);
        Assert.Single(bounces, result => result.Outcome == CommandOutcome.VersionConflict);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE FromStatus=7 AND ToStatus=4 AND EndorseePartyId=@party",
            ("@party", supplier.Party)));
        Assert.Equal(supplier.Account, await run.ScalarAsync<Guid>(
            "SELECT EndorseeCompanyAccountId FROM finance.CustomerInstruments WHERE Id=@id AND [Status]=4", ("@id", instrument.Id)));

        customer = await LedgerAsync(run, owners.Party, owners.Account);
        Assert.Equal([PartyLedgerEntryKind.CustomerInstrumentEndorsement, PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal],
            customer.Entries.Select(entry => entry.Kind));
        // No invoice is seeded here: credit 1000 then debit 1000 — the receivable is back where it was before the endorsement.
        Assert.Equal((PartyLedgerBalanceSide.Zero, "0.00"), (customer.ClosingBalance.Side, customer.ClosingBalance.Amount.Money!.Amount));
        Assert.Equal(("1000.00", "1000.00"), (customer.DebitTotal.Money!.Amount, customer.CreditTotal.Money!.Amount));
        given = await LedgerAsync(run, supplier.Party, supplier.Account);
        Assert.Equal([PartyLedgerEntryKind.EndorsedInstrumentToSupplier, PartyLedgerEntryKind.EndorsedInstrumentToSupplierReversal],
            given.Entries.Select(entry => entry.Kind));
        Assert.Equal(PartyLedgerBalanceSide.Zero, given.ClosingBalance.Side);
        risk = await RiskAsync(run, owners);
        // SINAN-CEVAP 7697199223 item 3 ("Açık alacakla sınırla"): the bounced cheque has no item of its own and the account has
        // no open receivable (no invoice is seeded), so it counts 0 — documentary and covering alike (no status step).
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], risk.DocumentaryRisk!.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], risk.DocumentaryRiskCovering!.Amounts);
        Assert.Equal(CustomerInstrumentStatus.Bounced, (CustomerInstrumentStatus)await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.CustomerInstruments WHERE Id=@id", ("@id", instrument.Id)));
        Assert.Empty(risk.BalanceDeductions!.Amounts);
    }

    [SqlServerFact]
    public async Task Two_endorsements_of_one_instrument_at_once_write_one_party_step()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));

        async Task<CustomerInstrumentCommandResult> EndorseAsync(string key, string actor, Guid supplierAccount)
        {
            await using var scope = run.Instruments(CompanyA, owners, actor: actor);
            return await scope.Service.EndorseAsync(scope.Context, Key(key), new CustomerInstrumentEndorseRequest(instrument.Id, "1",
                Guid.NewGuid(), supplierAccount, new DateOnly(2026, 9, 26), null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment), CancellationToken.None);
        }

        var results = await Task.WhenAll(Task.Run(() => EndorseAsync("race-a", "SENTETIK-a", Guid.NewGuid())),
            Task.Run(() => EndorseAsync("race-b", "SENTETIK-b", Guid.NewGuid())));
        Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
        Assert.Single(results, result => result.Outcome == CommandOutcome.VersionConflict);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE EndorseePartyId IS NOT NULL"));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM finance.CustomerInstruments"));
    }

    /// <summary>P2-f1a forward fix: the rollback never drops an endorsement (a closed receivable and a closed supplier debt).</summary>
    [SqlServerFact]
    public async Task The_endorsement_migrations_Down_passes_with_only_unendorsed_instruments_and_refuses_while_an_endorsement_exists()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));
        var guard = Assert.IsType<SqlOperation>(new AddCustomerInstrumentEndorsement().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.EndorseAsync(scope.Context, Key("endorse"),
                new CustomerInstrumentEndorseRequest(instrument.Id, "1", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 9, 26),
                    null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment), CancellationToken.None)).Outcome);
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52572, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE [Status] = 7"));
    }

    /// <summary>
    /// SINAN-CEVAP 7568133617 item 3 through real SQL: the endorsee is a dual-role account with an open supplier invoice of
    /// 1000; the endorsement closed that debt, so the risk port no longer deducts it; the dishonour re-opens it.
    /// </summary>
    [SqlServerFact]
    public async Task An_endorsement_to_a_dual_role_account_takes_its_closed_supplier_debt_out_of_the_risk_deductions()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var supplier = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var instrument = await run.ReceiveAsync(owners, Receive(owners));
        await SeedSupplierInvoiceAsync(run, supplier, "1000.00");
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], (await RiskAsync(run, supplier)).BalanceDeductions!.Amounts);

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.EndorseAsync(scope.Context, Key("endorse"),
                new CustomerInstrumentEndorseRequest(instrument.Id, "1", supplier.Party, supplier.Account,
                    new DateOnly(2026, 9, 26), null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment), CancellationToken.None)).Outcome);
        }

        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], (await RiskAsync(run, supplier)).BalanceDeductions!.Amounts);

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.ChangeStatusAsync(scope.Context, Key("bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Outcome);
        }

        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], (await RiskAsync(run, supplier)).BalanceDeductions!.Amounts);
    }

    /// <summary>SENTETIK: one open supplier invoice installment (payable) of the account, as the risk port deducts it.</summary>
    private static async Task SeedSupplierInvoiceAsync(Run run, Owners account, string amount)
    {
        await using var db = run.Context(account.Company);
        var batchId = Guid.NewGuid();
        const string kind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
        db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
        {
            Id = batchId, CompanyId = account.Company, SourceKind = kind, SourceVersion = "synthetic-v1",
            SourceChecksum = new string('e', 64),
            IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            PayloadHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            ActorId = "synthetic-finance-open-item-fixture", ResultJson = "{}",
            CorrelationId = "synthetic-finance-open-item-fixture", AdmittedAtUtc = DateTimeOffset.UtcNow,
        });
        db.OpenItems.Add(new FinanceOpenItemRow
        {
            Direction = FinanceOpenItemDirectionCodes.Payable,
            Id = Guid.NewGuid(), CompanyId = account.Company, SourceKind = kind,
            SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
            SourceBatchId = batchId, SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('e', 64),
            PartyId = account.Party, CompanyAccountId = account.Account, CurrencyId = Currency,
            OriginalAmountText = amount, OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1,
            CreatedBy = "synthetic-finance-open-item-fixture", CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedBy = "synthetic-finance-open-item-fixture", UpdatedAtUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<PartyLedgerCurrency> LedgerAsync(Run run, Guid party, Guid account)
    {
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        var ledger = new PartyLedgerService(db, company, new FixedCurrentUser(run.Actor, CompanyA), new SyntheticPermissions());
        var result = await ledger.ReadAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "SENTETIK-ledger", null),
            new PartyLedgerRequest(party, account, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), CancellationToken.None);
        Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
        var summary = await ledger.SummarizeAuthorizedAsync(new FinanceContext(CompanyA, run.Actor, "SENTETIK-summary", null),
            new PartyBalanceRequest(party, account), CancellationToken.None);
        var currency = Assert.Single(result.Ledger!.Currencies);
        Assert.Equal(currency.ClosingBalance, Assert.Single(summary.Balance!.Currencies).Balance);
        return currency;
    }

    private static async Task<SalesPartyRiskReadAnswerV1> RiskAsync(Run run, Owners owners)
    {
        await using var db = run.Context(CompanyA);
        var company = new CompanyContext();
        company.Set(CompanyA);
        return await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(owners.Party, owners.Account);
    }

    /// <summary>SENTETIK: every active company account of the company other than the customer's is an active supplier.</summary>
    private sealed class SyntheticSupplier(Owners owners) : IFinancePartyAccountPortV2
    {
        public Task<ReadResult<PartyAccountEligibilityV2>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken)
        {
            var roles = companyAccountId == owners.Account ? FinancePartyAccountRoles.Customer : FinancePartyAccountRoles.Supplier;
            return Task.FromResult(context.CompanyId != owners.Company
                ? new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.NotFound, null)
                : new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Found, new PartyAccountEligibilityV2(
                    partyId, companyAccountId, context.CompanyId, IsActive: true, IsPartyActive: true, roles,
                    new DraftPartyLabel(partyId, companyAccountId, "SNT-320", "SENTETIK Tedarikçi A.Ş.", null, "1", "1"),
                    FinanceSupplierIbanRules.Classify(roles, FinanceSupplierIbanSourceAnswer.Unavailable))));
        }
    }
}

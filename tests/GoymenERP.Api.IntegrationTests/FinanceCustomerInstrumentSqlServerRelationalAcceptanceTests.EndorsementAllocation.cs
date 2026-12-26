using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application.Contracts;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-f1c (SINAN-CEVAP 7568133617 items 1 and 2) against a REAL SQL Server: an endorsement allocation is one save — the
/// allocation, the instrument's allocation state, the invoice item, the command record and the audit — and the invoice
/// reads Settled through the owner settlement port; the dishonour of the endorsed instrument reverses it in its own save
/// (Released, kind Dishonour, with its own date; the item re-opens; the dated replay is FinanceOpenItemReadServiceTests');
/// an allocation and the dishonour interleaved in the read window never both commit (deterministic probes, both orders); an invoice
/// cancellation releases it; the overdue endorsed instruments are settled in bulk one command each; and
/// AddCustomerInstrumentAllocations' Down refuses (52573) while an allocation exists. SENTETIK owner ports and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly EndorsementAllocatedOn = new(2026, 9, 28);

    [SqlServerFact]
    public async Task An_endorsement_allocation_settles_the_invoice_in_one_save_and_the_dishonour_reverses_it_exactly_once()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var item = invoice.Installments[0].OpenItemId;
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, (await run.SettlementAsync(invoice.InvoiceId)).Status);

        var allocate = new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "1000.00",
            "SENTETIK ciro dağıtımı", EndorsementAllocatedOn);
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            var created = await scope.Service.CreateAsync(scope.Context, Key("allocate"), allocate, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, "1000.00"), (created.Outcome, created.Resource!.Amount.Money!.Amount));
            Assert.True((await scope.Service.CreateAsync(scope.Context, Key("allocate"), allocate, CancellationToken.None)).IsReplay);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 1"));
        Assert.Equal("0.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.CustomerInstrumentAllocationStates WHERE InstrumentId = @i", ("@i", instrument.Id)));
        Assert.Equal((2, "0.00", 2L), (
            await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i", ("@i", item)),
            await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item)),
            await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @i", ("@i", item))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.Commands WHERE CommandName = @c",
            ("@c", CustomerInstrumentAllocationService.CreateCommandName)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.customer-instrument.allocation.created.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Settled, (await run.SettlementAsync(invoice.InvoiceId)).Status);
        var risk = await RiskAsync(run, owners);
        Assert.Empty(risk.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 0m)], risk.BalanceDeductions!.Amounts);

        // The database refuses what the service never writes: a release fact on an active allocation, a release dated
        // before the allocation, and a second change of a released one is the guard's (the service path's) refusal.
        var activeRelease = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentAllocations SET ReleaseKind = 1 WHERE InstrumentId = @i; SELECT 1",
            ("@i", instrument.Id)));
        Assert.Contains("CK_CustomerInstrumentAllocations_Release", activeRelease.Message, StringComparison.Ordinal);
        var early = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerInstrumentAllocations SET [Status] = 2, Version = 2, ReleaseKind = 1, ReleasedBy = N'x', "
            + "ReleasedAtUtc = SYSUTCDATETIME(), ReleaseReason = N'x', ReleaseEconomicDate = '2026-09-01' WHERE InstrumentId = @i; SELECT 1",
            ("@i", instrument.Id)));
        Assert.Contains("CK_CustomerInstrumentAllocations_Release", early.Message, StringComparison.Ordinal);

        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var bounced = await scope.Service.ChangeStatusAsync(scope.Context, Key("bounce"),
                new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                    new DateOnly(2026, 10, 20), null, null), CancellationToken.None);
            Assert.Equal(CustomerInstrumentStatus.Bounced, bounced.Resource!.Status);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 2 AND ReleaseKind = 2 "
            + "AND ReleaseEconomicDate = '2026-10-20' AND Version = 2"));
        Assert.Equal((1, "1000.00", 3L), (
            await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i", ("@i", item)),
            await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item)),
            await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @i", ("@i", item))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.customer-instrument.allocation.released.v1'"));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.Open, (await run.SettlementAsync(invoice.InvoiceId)).Status);
        risk = await RiskAsync(run, owners);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], risk.DocumentaryRiskCovering!.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);
        var customer = await LedgerAsync(run, owners.Party, owners.Account);
        Assert.Equal((PartyLedgerBalanceSide.Debit, "1000.00"), (customer.ClosingBalance.Side, customer.ClosingBalance.Amount.Money!.Amount));
    }

    /// <summary>
    /// #1292 review A P1-1, deterministic: the other command runs to its end inside the first one's read window — right
    /// after its state-row read (both orderings) or, for the allocation, right after its instrument read — so the two
    /// interleave exactly where the fence must hold. Whatever the interleaving, exactly one side commits and a dishonoured
    /// instrument never keeps an active allocation (the item's outstanding amount agrees with the active allocations).
    /// </summary>
    [SqlServerFact]
    public async Task An_endorsement_allocation_and_the_endorsed_dishonour_interleaved_in_the_read_window_never_both_commit()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cases = new[]
        {
            (Serial: "SENTETIK-RACE-A1", AllocationFirst: true, Table: "[CustomerInstrumentAllocationStates]", Prior: false),
            (Serial: "SENTETIK-RACE-A2", AllocationFirst: true, Table: "[CustomerInstruments]", Prior: false),
            (Serial: "SENTETIK-RACE-A3", AllocationFirst: true, Table: "[CustomerInstruments]", Prior: true),
            (Serial: "SENTETIK-RACE-B1", AllocationFirst: false, Table: "[CustomerInstrumentAllocationStates]", Prior: false),
            (Serial: "SENTETIK-RACE-B2", AllocationFirst: false, Table: "[CustomerInstrumentAllocationStates]", Prior: true),
        };
        foreach (var race in cases)
        {
            var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners, race.Serial, seedBank: false);
            var item = invoice.Installments[0].OpenItemId;
            var itemVersion = "1";
            if (race.Prior)
            {
                await using var scope = run.EndorsementAllocations(CompanyA);
                Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key($"{race.Serial}-prior"),
                    new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "100.00",
                        "SENTETIK", EndorsementAllocatedOn), CancellationToken.None)).Outcome);
                itemVersion = "2";
            }

            CommandOutcome allocation = default, dishonour = default;
            async Task AllocateAsync(IInterceptor? probe)
            {
                await using var scope = run.EndorsementAllocations(CompanyA, "SENTETIK-allocator", probe);
                allocation = (await scope.Service.CreateAsync(scope.Context, Key($"{race.Serial}-allocate"),
                    new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, itemVersion, "600.00",
                        "SENTETIK", EndorsementAllocatedOn), CancellationToken.None)).Outcome;
            }

            async Task BounceAsync(IInterceptor? probe)
            {
                await using var scope = run.Instruments(CompanyA, owners, actor: "SENTETIK-clerk", probe: probe);
                dishonour = (await scope.Service.ChangeStatusAsync(scope.Context, Key($"{race.Serial}-bounce"),
                    new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                        new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Outcome;
            }

            var probe = new ReadWindowProbe(race.Table, race.AllocationFirst ? () => BounceAsync(null) : () => AllocateAsync(null));
            if (race.AllocationFirst)
            {
                await AllocateAsync(probe);
            }
            else
            {
                await BounceAsync(probe);
            }

            Assert.True(probe.Fired, $"{race.Serial}: the other command did not run inside the read window");

            // Exactly one side commits; the loser is refused (never a silent success of both).
            Assert.True((allocation == CommandOutcome.Succeeded) ^ (dishonour == CommandOutcome.Succeeded),
                $"{race.Serial}: allocation={allocation} dishonour={dishonour}");
            var status = await run.ScalarAsync<int>("SELECT [Status] FROM finance.CustomerInstruments WHERE Id = @i",
                ("@i", instrument.Id));
            var active = await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE InstrumentId = @i AND [Status] = 1",
                ("@i", instrument.Id));
            var outstanding = await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i",
                ("@i", item));
            if (dishonour == CommandOutcome.Succeeded)
            {
                Assert.Equal((4, 0, "1000.00"), (status, active, outstanding));
            }
            else
            {
                Assert.Equal(7, status);
                Assert.Equal(race.Prior ? 2 : 1, active);
                Assert.Equal(race.Prior ? "300.00" : "400.00", outstanding);
            }
        }
    }

    /// <summary>
    /// SENTETIK race probe: when the first reader over <paramref name="table"/> closes (its rows are read, no lock is held),
    /// the other command runs to its end on its own connection before this command continues.
    /// </summary>
    private sealed class ReadWindowProbe(string table, Func<Task> other) : DbCommandInterceptor
    {
        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(DbCommand command,
            DataReaderClosingEventData eventData, InterceptionResult result)
        {
            if (!Fired && command.CommandText.Contains(table, StringComparison.Ordinal)
                && command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                Fired = true;
                await other();
            }

            return result;
        }
    }

    [SqlServerFact]
    public async Task An_invoice_cancellation_releases_its_endorsement_allocation_and_the_endorsement_becomes_unallocated_again()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var item = invoice.Installments[0].OpenItemId;
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "400.00", "SENTETIK",
                    EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        var cancellation = new FinanceInvoiceOpenItemCancellationV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales,
            invoice.InvoiceId, invoice.InvoiceVersion, "SENTETIK fatura iptali", EconomicDate: new DateOnly(2026, 10, 5));
        var warned = await run.CancelSalesInvoiceAsync(cancellation);
        Assert.Equal((CommandOutcome.ValidationFailed, "finance_invoice_cancellation_has_allocations"),
            (warned.Outcome, warned.Issues.Single().Code));
        var cancelled = await run.CancelSalesInvoiceAsync(cancellation with
        {
            CancellationId = Guid.NewGuid(), ReleaseActiveAllocations = true,
        });
        Assert.Equal(CommandOutcome.Succeeded, cancelled.Outcome);

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 2 AND ReleaseKind = 3 "
            + "AND ReleaseCancellationId IS NOT NULL AND ReleaseEconomicDate = '2026-10-05'"));
        Assert.Equal("1000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.CustomerInstrumentAllocationStates WHERE InstrumentId = @i", ("@i", instrument.Id)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i", ("@i", item)));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.OfficiallyReversed, (await run.SettlementAsync(invoice.InvoiceId)).Status);
        // The endorsement is whole customer credit again (the invoice it closed is gone).
        Assert.Equal([new SalesPartyRiskAmountV1(Currency, 1000m)], (await RiskAsync(run, owners)).BalanceDeductions!.Amounts);
    }

    [SqlServerFact]
    public async Task Overdue_endorsed_instruments_are_settled_in_bulk_one_command_record_and_audit_each()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var endorsed = new List<CustomerInstrumentView>();
        foreach (var serial in new[] { "SENTETIK-BULK-1", "SENTETIK-BULK-2" })
        {
            var instrument = await run.ReceiveAsync(owners, Receive(owners) with { SerialNumber = serial });
            await using var scope = run.Instruments(CompanyA, owners);
            var result = await scope.Service.EndorseAsync(scope.Context, Key($"endorse-{serial}"),
                new CustomerInstrumentEndorseRequest(instrument.Id, "1", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 9, 26), null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment),
                CancellationToken.None);
            endorsed.Add(result.Resource!);
        }

        var asOf = endorsed.Max(row => row.DueOn).AddDays(1);
        await using (var scope = run.Instruments(CompanyA, owners))
        {
            var overdue = (await scope.Service.OverdueEndorsementsAuthorizedAsync(scope.Context,
                new CustomerInstrumentOverdueEndorsementRequest(asOf, null, null), CancellationToken.None)).Resource!;
            Assert.Equal(endorsed.Select(row => row.Id).Order(), overdue.Items.Select(row => row.Id).Order());
            var settled = await scope.Service.SettleEndorsementsAsync(scope.Context, Key("bulk"),
                new CustomerInstrumentBulkSettleRequest(asOf, [.. overdue.Items.Select(row => new CustomerInstrumentSettlementItem(
                    row.Id, row.Version, SettlementEvidence($"SENTETIK-BULK-{row.SerialNumber}", asOf)))], null),
                CancellationToken.None);
            Assert.All(settled.Items, item => Assert.Equal(CommandOutcome.Succeeded, item.Outcome));
            Assert.Empty((await scope.Service.OverdueEndorsementsAuthorizedAsync(scope.Context,
                new CustomerInstrumentOverdueEndorsementRequest(asOf, null, null), CancellationToken.None)).Resource!.Items);
        }

        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE [Status] = 8"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Commands WHERE CommandName = @c AND IdempotencyKeyHash IS NOT NULL",
            ("@c", CustomerInstrumentService.BulkSettleItemCommand)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.customer-instrument.status-changed.v1' "
            + "AND Operation = N'SettleEndorsement'"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentMovements WHERE FromStatus = 7 AND ToStatus = 8 AND EndorseePartyId IS NULL"));
    }

    /// <summary>P2-f1c forward fix: the rollback never drops an endorsement allocation (a closed or re-opened invoice item).</summary>
    [SqlServerFact]
    public async Task The_endorsement_allocation_migrations_Down_passes_with_no_allocation_and_refuses_while_one_exists()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var guard = Assert.IsType<SqlOperation>(new AddCustomerInstrumentAllocations().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));

        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", invoice.Installments[0].OpenItemId,
                    "1", "100.00", "SENTETIK", EndorsementAllocatedOn), CancellationToken.None)).Outcome);
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52573, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations"));
    }

    /// <summary>SENTETIK: an admitted sales invoice of 1000 for the customer and one of its cheques endorsed to a supplier.</summary>
    private static async Task<(FinanceInvoiceOpenItemAdmissionV1 Invoice, CustomerInstrumentView Instrument)> EndorsedInvoiceAsync(
        Run run, Owners owners, string? serial = null, bool seedBank = true)
    {
        if (seedBank)
        {
            await run.SeedApprovedBankAccountAsync(owners);
        }

        var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, Guid.NewGuid(),
            "invoice:v4", owners.Party, owners.Account, Currency, null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2026, 10, 15), "1000.00", null)],
            EconomicDate: new DateOnly(2026, 9, 21));
        await run.AdmitSalesInvoiceAsync(owners, invoice);
        var instrument = await run.ReceiveAsync(owners, serial is null ? Receive(owners) : Receive(owners) with { SerialNumber = serial });
        await using var scope = run.Instruments(CompanyA, owners);
        var endorsed = await scope.Service.EndorseAsync(scope.Context, Key($"endorse-{instrument.Id:N}"),
            new CustomerInstrumentEndorseRequest(instrument.Id, "1", Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 9, 26), null, Purpose: FinanceOutgoingPurposeV1.SupplierPayment),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, endorsed.Outcome);
        return (invoice, endorsed.Resource!);
    }
}

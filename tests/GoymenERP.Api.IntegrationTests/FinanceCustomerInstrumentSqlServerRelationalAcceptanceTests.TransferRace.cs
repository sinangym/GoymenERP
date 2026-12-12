using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// #1306 review follow-ups (P2-f1d) against a REAL SQL Server: a balance transfer and an endorsement allocation or the
/// endorsed dishonour interleaved in the read window never both commit (deterministic probes, the
/// <see cref="ReadWindowProbe"/> of P2-f1c); an invoice cancellation releases a cross-currency endorsement allocation with its
/// exchange difference, and a beneficiary's allocation (explicitly released back to the beneficiary first, then released by
/// the cancellation). SENTETIK owner ports, rates and permissions.
/// </summary>
public sealed partial class FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_balance_transfer_and_an_endorsement_allocation_or_its_dishonour_interleaved_in_the_read_window_never_both_commit()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var cases = new[]
        {
            (Serial: "SENTETIK-TRANSFER-A1", TransferFirst: true, Other: "allocate"),
            (Serial: "SENTETIK-TRANSFER-A2", TransferFirst: true, Other: "bounce"),
            (Serial: "SENTETIK-TRANSFER-B1", TransferFirst: false, Other: "allocate"),
            (Serial: "SENTETIK-TRANSFER-B2", TransferFirst: false, Other: "bounce"),
        };
        foreach (var race in cases)
        {
            var transferOwners = Owners.For(CompanyA) with { Bank = owners.Bank };
            var (invoice, instrument) = await EndorsedInvoiceAsync(run, transferOwners, race.Serial, seedBank: false);
            var item = invoice.Installments[0].OpenItemId;
            var owner = new FinancePartyBalanceTransferOwnerProofV1(CompanyA, transferOwners.Party, transferOwners.Account, "2", "2",
                "SENTETIK-P", "SENTETIK eski", Guid.NewGuid(), Guid.NewGuid(), "1", "1", "SENTETIK-S", "SENTETIK yeni",
                FinancePartyBalanceTransferLinkKindV1.Succession, new DateOnly(2026, 9, 30), "SENTETIK hukuki dayanak",
                DateTimeOffset.UnixEpoch);
            var selection = new FinancePartyBalanceTransferSelectionV1(transferOwners.Party, transferOwners.Account,
                owner.SuccessorPartyId, owner.SuccessorAccountId);
            string snapshot;
            await using (var scope = run.Transfers(CompanyA, owner))
            {
                var preview = await scope.Service.PreviewAuthorizedAsync(scope.Context, selection, CancellationToken.None);
                Assert.Equal((ReadOutcome.Found, 1), (preview.Outcome, preview.Preview!.EndorsementCount));
                snapshot = preview.Preview.SnapshotVersion;
            }

            CommandOutcome transfer = default, other = default;
            async Task TransferAsync(IInterceptor? probe)
            {
                await using var scope = run.Transfers(CompanyA, owner, probe);
                transfer = (await scope.Service.RecordAsync(scope.Context, Key($"{race.Serial}-transfer"),
                    new RecordFinancePartyBalanceTransferV1(Guid.NewGuid(), selection, snapshot, new DateOnly(2026, 10, 1),
                        "SENTETIK hukuki devir", new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(), 1, new string('b', 64))),
                    CancellationToken.None)).Outcome;
            }

            async Task OtherAsync(IInterceptor? probe)
            {
                if (race.Other == "allocate")
                {
                    await using var scope = run.EndorsementAllocations(CompanyA, "SENTETIK-allocator", probe);
                    other = (await scope.Service.CreateAsync(scope.Context, Key($"{race.Serial}-allocate"),
                        new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "600.00",
                            "SENTETIK", EndorsementAllocatedOn), CancellationToken.None)).Outcome;
                }
                else
                {
                    await using var scope = run.Instruments(CompanyA, transferOwners, actor: "SENTETIK-clerk", probe: probe);
                    other = (await scope.Service.ChangeStatusAsync(scope.Context, Key($"{race.Serial}-bounce"),
                        new CustomerInstrumentStatusChangeRequest(instrument.Id, "2", CustomerInstrumentTransition.Dishonour,
                            new DateOnly(2026, 10, 20), null, null), CancellationToken.None)).Outcome;
                }
            }

            // The probe fires when the first command closes its read of the endorsement's allocation state (the race fence).
            var probe = new ReadWindowProbe("[CustomerInstrumentAllocationStates]",
                race.TransferFirst ? () => OtherAsync(null) : () => TransferAsync(null));
            if (race.TransferFirst) await TransferAsync(probe);
            else await OtherAsync(probe);

            Assert.True(probe.Fired, $"{race.Serial}: the other command did not run inside the read window");
            // Never both. The transfer reads its snapshot inside its serializable treasury transaction, so a command forced to
            // run to its end inside that window cannot write until the transfer finishes; the probe makes the two wait on each
            // other and both give up (Unavailable) — refused, never a double effect. The other way round exactly one commits.
            Assert.False(transfer == CommandOutcome.Succeeded && other == CommandOutcome.Succeeded,
                $"{race.Serial}: transfer={transfer} {race.Other}={other}");
            if (!race.TransferFirst)
            {
                Assert.True((transfer == CommandOutcome.Succeeded) ^ (other == CommandOutcome.Succeeded),
                    $"{race.Serial}: transfer={transfer} {race.Other}={other}");
            }

            var assignments = await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.PartyBalanceAssignments WHERE Kind = 4 AND SourceId = @i", ("@i", instrument.Id));
            var active = await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE InstrumentId = @i AND [Status] = 1",
                ("@i", instrument.Id));
            var status = await run.ScalarAsync<int>("SELECT [Status] FROM finance.CustomerInstruments WHERE Id = @i", ("@i", instrument.Id));
            if (transfer == CommandOutcome.Succeeded)
            {
                // The whole unallocated credit moved; nothing was allocated or dishonoured by the loser.
                Assert.Equal((1, 0, 7), (assignments, active, status));
            }
            else if (other != CommandOutcome.Succeeded)
            {
                // Neither committed: nothing moved.
                Assert.Equal((0, 0, 7), (assignments, active, status));
            }
            else if (race.Other == "allocate")
            {
                Assert.Equal((0, 1, 7), (assignments, active, status));
            }
            else
            {
                Assert.Equal((0, 0, 4), (assignments, active, status));
            }
        }
    }

    [SqlServerFact]
    public async Task An_invoice_cancellation_releases_a_cross_currency_endorsement_allocation_and_reverses_its_exchange_difference()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var tryCurrency = Guid.NewGuid();
        var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, Guid.NewGuid(),
            "invoice:v1", owners.Party, owners.Account, tryCurrency, null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2026, 10, 15), "30000.10", null)],
            EconomicDate: new DateOnly(2026, 9, 21));
        await run.AdmitSalesInvoiceAsync(owners, invoice);
        var instrument = await EndorseAsync(run, owners, "SENTETIK-FX-CANCEL");
        var item = invoice.Installments[0].OpenItemId;
        await using (var scope = run.EndorsementAllocations(CompanyA, rates: new SyntheticRates(tryCurrency, 30m)))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("fx-cancel-allocate"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "1", "1000.00",
                    "SENTETIK dövizli ciro dağıtımı", EndorsementAllocatedOn, AmountCurrencyId: Currency), CancellationToken.None)).Outcome);
        }

        var cancelled = await run.CancelSalesInvoiceAsync(new FinanceInvoiceOpenItemCancellationV1(Guid.NewGuid(),
            FinanceInvoiceProducerV1.Sales, invoice.InvoiceId, invoice.InvoiceVersion, "SENTETIK fatura iptali",
            EconomicDate: new DateOnly(2026, 10, 5)) with { ReleaseActiveAllocations = true });
        Assert.Equal(CommandOutcome.Succeeded, cancelled.Outcome);

        // The allocation is released by the cancellation (kind 3, both sides kept), the endorsement's credit is whole again
        // in its own currency, and the rounding exchange difference is reversed in the same save (append-only).
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 2 AND ReleaseKind = 3 "
            + "AND ItemAmountText = '30000.10' AND AmountText = '1000.00' AND ReleaseEconomicDate = '2026-10-05'"));
        Assert.Equal("1000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.CustomerInstrumentAllocationStates WHERE InstrumentId = @i", ("@i", instrument.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences r JOIN finance.RealizedExchangeDifferences o "
            + "ON o.Id = r.ReversesId WHERE r.EventKind = 2 AND r.SourceKind = 5 AND r.DifferenceText = o.DifferenceText"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpenItems WHERE Id = @i", ("@i", item)));
        Assert.Equal(FinanceSalesInvoiceSettlementStatusV1.OfficiallyReversed, (await run.SettlementAsync(invoice.InvoiceId)).Status);
    }

    [SqlServerFact]
    public async Task A_beneficiary_endorsement_allocation_is_released_explicitly_and_by_the_invoice_cancellation_back_to_the_beneficiary()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var (invoice, instrument) = await EndorsedInvoiceAsync(run, owners);
        var item = invoice.Installments[0].OpenItemId;
        var successorParty = Guid.NewGuid();
        var successorAccount = Guid.NewGuid();
        var owner = new FinancePartyBalanceTransferOwnerProofV1(CompanyA, owners.Party, owners.Account, "2", "2", "SENTETIK-P",
            "SENTETIK eski", successorParty, successorAccount, "1", "1", "SENTETIK-S", "SENTETIK yeni",
            FinancePartyBalanceTransferLinkKindV1.Succession, new DateOnly(2026, 9, 30), "SENTETIK hukuki dayanak",
            DateTimeOffset.UnixEpoch);
        var selection = new FinancePartyBalanceTransferSelectionV1(owners.Party, owners.Account, successorParty, successorAccount);
        await using (var scope = run.Transfers(CompanyA, owner))
        {
            var preview = await scope.Service.PreviewAuthorizedAsync(scope.Context, selection, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.RecordAsync(scope.Context, Key("transfer"),
                new RecordFinancePartyBalanceTransferV1(Guid.NewGuid(), selection, preview.Preview!.SnapshotVersion,
                    new DateOnly(2026, 10, 1), "SENTETIK hukuki devir",
                    new FinancePartyBalanceTransferEvidenceV1(Guid.NewGuid(), 1, new string('b', 64))), CancellationToken.None)).Outcome);
        }

        CustomerInstrumentAllocationView first;
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            var created = await scope.Service.CreateAsync(scope.Context, Key("beneficiary-300"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "2", "300.00", "SENTETIK",
                    new DateOnly(2026, 10, 2), AllocationPartyId: successorParty, AllocationAccountId: successorAccount),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, created.Outcome);
            first = created.Resource!;
        }

        Assert.Equal("700.00", await run.ScalarAsync<string>(
            "SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 4 AND SourceId = @i", ("@i", instrument.Id)));

        // The beneficiary releases its own allocation: the credit returns to the beneficiary's position, never the old account.
        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            var released = await scope.Service.ReleaseAsync(scope.Context, Key("beneficiary-release"),
                new ReleaseCustomerInstrumentAllocationRequest(first.Id, "1", "3", "SENTETIK yanlış dağıtım", new DateOnly(2026, 10, 3)),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        }

        Assert.Equal(("1000.00", "1000.00"), (
            await run.ScalarAsync<string>(
                "SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 4 AND SourceId = @i", ("@i", instrument.Id)),
            await run.ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @i", ("@i", item))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 2 AND ReleaseKind = 1 AND AllocationAccountId = @a",
            ("@a", successorAccount)));

        await using (var scope = run.EndorsementAllocations(CompanyA))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.CreateAsync(scope.Context, Key("beneficiary-600"),
                new CreateCustomerInstrumentAllocationRequest(Guid.NewGuid(), instrument.Id, "2", item, "4", "600.00", "SENTETIK",
                    new DateOnly(2026, 10, 4), AllocationPartyId: successorParty, AllocationAccountId: successorAccount),
                CancellationToken.None)).Outcome);
        }

        var cancelled = await run.CancelSalesInvoiceAsync(new FinanceInvoiceOpenItemCancellationV1(Guid.NewGuid(),
            FinanceInvoiceProducerV1.Sales, invoice.InvoiceId, invoice.InvoiceVersion, "SENTETIK fatura iptali",
            EconomicDate: new DateOnly(2026, 10, 5)) with { ReleaseActiveAllocations = true });
        Assert.Equal(CommandOutcome.Succeeded, cancelled.Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerInstrumentAllocations WHERE [Status] = 2 AND ReleaseKind = 3 AND AllocationAccountId = @a",
            ("@a", successorAccount)));
        Assert.Equal("1000.00", await run.ScalarAsync<string>(
            "SELECT AvailableAmountText FROM finance.PartyBalanceAssignments WHERE Kind = 4 AND SourceId = @i", ("@i", instrument.Id)));
        Assert.Equal("1000.00", await run.ScalarAsync<string>(
            "SELECT UnallocatedAmountText FROM finance.CustomerInstrumentAllocationStates WHERE InstrumentId = @i", ("@i", instrument.Id)));
    }
}

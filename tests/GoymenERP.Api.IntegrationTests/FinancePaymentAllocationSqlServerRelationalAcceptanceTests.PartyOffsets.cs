using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private const string OffsetApprover = "SENTETIK-offset-approver";
    private const string OffsetReverser = "SENTETIK-offset-reverser";

    [SqlServerFact]
    public async Task An_approved_party_offset_lowers_both_items_in_one_save_and_the_Down_refuses_while_it_exists()
    {
        // FX-F (FNS-D157, FNS-D144): actual Finance admission of a TRY sales invoice (receivable) and a TRY purchase invoice
        // (payable) of the same party account in SQL Server; the actual offset service proposes 400.00 and a second actor
        // approves. Both items go down once, with the receipts and two audit events; no money event and no allocation.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPartyOffsets().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");

        var day = new DateOnly(2026, 11, 1);
        var sale = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Sales, day, "1000.00");
        var purchase = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, day, "400.00");
        var receivable = sale.Installments[0].OpenItemId;
        var payable = purchase.Installments[0].OpenItemId;
        var request = new ProposeFinancePartyOffsetV1(Guid.NewGuid(), receivable, "1", payable, "1", "400.00",
            new DateOnly(2026, 11, 20), "SENTETIK ayni cari mahsup");

        var proposed = await run.OffsetAsync(Actor, service => service.ProposeAsync(run.OffsetContext(Actor),
            new CommandMetadata("fx-f-propose"), request, CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        var self = await run.OffsetAsync(Actor, service => service.ApproveAsync(run.OffsetContext(Actor),
            new CommandMetadata("fx-f-self"), request.OffsetId, new("1", null), CancellationToken.None));
        Assert.Equal((CommandOutcome.Denied, FinancePartyOffsetCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        var approved = await run.OffsetAsync(OffsetApprover, service => service.ApproveAsync(run.OffsetContext(OffsetApprover),
            new CommandMetadata("fx-f-approve"), request.OffsetId, new("1", null), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);

        Assert.Equal("600.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id AND Status = 1 AND Version = 2", ("@id", receivable)));
        Assert.Equal("0.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id AND Status = 2 AND Version = 2", ("@id", payable)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyOffsets WHERE Id = @id AND Status = 2 AND Version = 2 AND AmountText = '400.00' "
            + "AND ProposedBy = @proposer AND DecidedBy = @approver", ("@id", request.OffsetId), ("@proposer", Actor),
            ("@approver", OffsetApprover)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyOffsetCommands"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = 'Finance.PartyOffset' AND EntityId = @id",
            ("@id", request.OffsetId.ToString("D"))));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.Allocations) + (SELECT COUNT(*) FROM finance.PaymentAllocations) "
            + "+ (SELECT COUNT(*) FROM finance.MoneyEvents) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));

        // The dated owner read takes the offset on its own day.
        Assert.Equal("400.00",
            Assert.Single((await run.AsOfAsync(new DateOnly(2026, 11, 19))).Resource!.Items).OutstandingAmount.Money!.Amount);
        Assert.Equal("0.00",
            Assert.Single((await run.AsOfAsync(new DateOnly(2026, 11, 20))).Resource!.Items).OutstandingAmount.Money!.Amount);

        // The database admits no self-approval and no decision without its actor.
        var selfApproved = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.PartyOffsets SET DecidedBy = ProposedBy WHERE Id = @id; SELECT 1;", ("@id", request.OffsetId)));
        Assert.Contains("CK_PartyOffsets_Decision", selfApproved.Message, StringComparison.Ordinal);

        // An invoice with an offset is not cancelled behind it.
        var cancel = await run.CancelAsync("fx-f-cancel", sale, releaseActiveAllocations: true);
        Assert.Equal(CommandOutcome.ValidationFailed, cancel.Outcome);
        Assert.Contains(cancel.Issues, issue => issue.Code == FinancePartyOffsetCodesV1.OpenItemHasOffset);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52584, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyOffsets"));
    }

    [SqlServerFact]
    public async Task A_foreign_offset_records_both_legs_realized_differences_and_the_widened_check_Down_refuses_while_they_exist()
    {
        // FX-F1b (SINAN-CEVAP #1189 7578712468): actual admission of a USD sales invoice at 34.00 and a USD purchase invoice at
        // 36.00; the offset of 100.00 USD is approved on a day the synthetic TCMB rate is 35. Each leg records its own
        // realized difference (both gains of 100.00) in the approval's save; no money event.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new WidenRealizedExchangeSourcesForOffsets().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        var day = new DateOnly(2026, 11, 1);
        var receivable = (await run.AdmitForeignAsync(FinanceInvoiceProducerV1.Sales, "250.00", "34.00", "8500.00", day))
            .Installments[0].OpenItemId;
        var payable = (await run.AdmitForeignAsync(FinanceInvoiceProducerV1.Purchasing, "100.00", "36.00", "3600.00", day))
            .Installments[0].OpenItemId;
        var request = new ProposeFinancePartyOffsetV1(Guid.NewGuid(), receivable, "1", payable, "1", "100.00",
            new DateOnly(2026, 11, 20), "SENTETIK dovizli mahsup");
        Assert.Equal(CommandOutcome.Succeeded, (await run.OffsetAsync(Actor, service => service.ProposeAsync(run.OffsetContext(Actor),
            new CommandMetadata("fx-f1b-propose"), request, CancellationToken.None))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.OffsetAsync(OffsetApprover, service => service.ApproveAsync(
            run.OffsetContext(OffsetApprover), new CommandMetadata("fx-f1b-approve"), request.OffsetId, new("1", null),
            CancellationToken.None))).Outcome);

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND SourceKind = 3 AND OpenItemId = @item "
            + "AND BaseTryText = '3400.00' AND SettledTryText = '3500.00' AND Effect = 1 AND DifferenceText = '100.00' AND State = 1",
            ("@id", request.OffsetId), ("@item", receivable)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND SourceKind = 4 AND OpenItemId = @item "
            + "AND BaseTryText = '3600.00' AND SettledTryText = '3500.00' AND Effect = 1 AND DifferenceText = '100.00' AND State = 1",
            ("@id", request.OffsetId), ("@item", payable)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.MoneyEvents) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52585, refused.Number);
        // Review B (#1296) P3: an INSERT reaches the widened check (an UPDATE would stop at the immutability trigger first).
        // P2-f1d: source kind 5 is the endorsement allocation now (AddEndorsementAllocationFxAndTransfer); KK-1c: 6 is the card-closed
        // payable (AddCompanyCardPayableExchangeDifferences); 7 is unknown.
        var unknownSource = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "INSERT INTO finance.RealizedExchangeDifferences (Id, CompanyId, SourceKind, AllocationId, EventKind, OpenItemId, PartyId, "
            + "CompanyAccountId, CurrencyId, AmountText, State, InvoiceRateText, SettlementDay, CreatedBy, CreatedAtUtc) "
            + "SELECT NEWID(), CompanyId, 7, NEWID(), 1, OpenItemId, PartyId, CompanyAccountId, CurrencyId, AmountText, 3, NULL, SettlementDay, "
            + "CreatedBy, CreatedAtUtc FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND SourceKind = 3; SELECT 1;",
            ("@id", request.OffsetId)));
        Assert.Equal(547, unknownSource.Number);
        Assert.Contains("CK_RealizedExchangeDifferences_Shape", unknownSource.Message, StringComparison.Ordinal);
    }

    [SqlServerFact]
    public async Task A_reversed_foreign_offset_restores_both_items_reverses_each_legs_fact_and_the_Down_refuses_while_it_exists()
    {
        // FX-F3: an approved USD offset of 100.00 is reversed on a later day. Two reversal proposals racing store one (the
        // live-reversal index); a second actor approves it. Both items are restored once, each leg's realized difference gets
        // its reversing fact dated by the reversal day, the offset row is unchanged, and no money event is produced.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPartyOffsetReversals().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        var day = new DateOnly(2026, 11, 1);
        var receivable = (await run.AdmitForeignAsync(FinanceInvoiceProducerV1.Sales, "250.00", "34.00", "8500.00", day))
            .Installments[0].OpenItemId;
        var payable = (await run.AdmitForeignAsync(FinanceInvoiceProducerV1.Purchasing, "100.00", "36.00", "3600.00", day))
            .Installments[0].OpenItemId;
        var request = new ProposeFinancePartyOffsetV1(Guid.NewGuid(), receivable, "1", payable, "1", "100.00",
            new DateOnly(2026, 11, 20), "SENTETIK dovizli mahsup");
        Assert.Equal(CommandOutcome.Succeeded, (await run.OffsetAsync(Actor, service => service.ProposeAsync(run.OffsetContext(Actor),
            new CommandMetadata("fx-f3-propose"), request, CancellationToken.None))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.OffsetAsync(OffsetApprover, service => service.ApproveAsync(
            run.OffsetContext(OffsetApprover), new CommandMetadata("fx-f3-approve"), request.OffsetId, new("1", null),
            CancellationToken.None))).Outcome);

        var reversalDay = new DateOnly(2026, 11, 25);
        ProposeFinancePartyOffsetReversalV1 Reversal() => new(Guid.NewGuid(), "2", reversalDay, "SENTETIK ters kayit");
        var raced = await Task.WhenAll(
            run.OffsetAsync(OffsetReverser, service => service.ProposeReversalAsync(run.OffsetContext(OffsetReverser),
                new CommandMetadata("fx-f3-r1"), request.OffsetId, Reversal(), CancellationToken.None)),
            run.OffsetAsync(OffsetReverser, service => service.ProposeReversalAsync(run.OffsetContext(OffsetReverser),
                new CommandMetadata("fx-f3-r2"), request.OffsetId, Reversal(), CancellationToken.None)));
        var stored = Assert.Single(raced, result => result.Outcome == CommandOutcome.Succeeded).Reversal!;
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyOffsetReversals"));
        var approved = await run.OffsetAsync(OffsetApprover, service => service.ApproveReversalAsync(run.OffsetContext(OffsetApprover),
            new CommandMetadata("fx-f3-reverse"), request.OffsetId, stored.Id, new("1", null), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        // FNS-D237: the offset's approver and proposer, the reversal's proposer and approver, carried apart (user ids only).
        Assert.Equal($"{OffsetApprover}|{Actor}|{OffsetReverser}|{OffsetApprover}", await run.ScalarAsync<string>(
            "SELECT CONCAT(JSON_VALUE(PayloadJson, '$.reversesRecordedBy'), '|', JSON_VALUE(PayloadJson, '$.reversesPreparedBy'), '|', "
            + "JSON_VALUE(PayloadJson, '$.preparedBy'), '|', JSON_VALUE(PayloadJson, '$.recordedBy')) FROM finance.OutboxMessages "
            + "WHERE EventType = 'finance.party-offset.reversal-approved.v1' AND AggregateId = @id", ("@id", stored.Id)));

        Assert.Equal("250.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id AND Status = 1 AND Version = 3", ("@id", receivable)));
        Assert.Equal("100.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id AND Status = 1 AND Version = 3", ("@id", payable)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyOffsets WHERE Id = @id AND Status = 2 AND Version = 2", ("@id", request.OffsetId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences r JOIN finance.RealizedExchangeDifferences o "
            + "ON o.Id = r.ReversesId WHERE r.AllocationId = @id AND r.EventKind = 2 AND r.EconomicDate = '2026-11-25' "
            + "AND r.SourceKind = o.SourceKind AND r.DifferenceText = o.DifferenceText", ("@id", request.OffsetId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = 'Finance.PartyOffsetReversal' AND EntityId = @id",
            ("@id", stored.Id.ToString("D"))));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.MoneyEvents) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));
        Assert.Equal("0.00",
            Assert.Single((await run.AsOfAsync(new DateOnly(2026, 11, 24))).Resource!.Items).OutstandingAmount.Money!.Amount);
        Assert.Equal("100.00",
            Assert.Single((await run.AsOfAsync(reversalDay)).Resource!.Items).OutstandingAmount.Money!.Amount);

        // The database admits no second live reversal and no self-approval.
        var second = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "INSERT INTO finance.PartyOffsetReversals (Id, CompanyId, OffsetId, OccurredOn, Reason, Status, ProposedBy, ProposedAtUtc, Version) "
            + "SELECT NEWID(), CompanyId, OffsetId, OccurredOn, Reason, 1, ProposedBy, ProposedAtUtc, 1 FROM finance.PartyOffsetReversals; SELECT 1;"));
        Assert.Equal(2601, second.Number);
        var selfApproved = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.PartyOffsetReversals SET DecidedBy = ProposedBy; SELECT 1;"));
        Assert.Contains("CK_PartyOffsetReversals_Decision", selfApproved.Message, StringComparison.Ordinal);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52586, refused.Number);
    }

    [SqlServerFact]
    public async Task Two_proposals_racing_for_the_same_item_store_one()
    {
        await using var run = await Run.StartAsync();
        var day = new DateOnly(2026, 11, 1);
        var receivable = (await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Sales, day, "100.00")).Installments[0].OpenItemId;
        var payable = (await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, day, "100.00")).Installments[0].OpenItemId;
        ProposeFinancePartyOffsetV1 Request(string amount) => new(Guid.NewGuid(), receivable, "1", payable, "1", amount,
            new DateOnly(2026, 11, 2), "SENTETIK yaris");

        var results = await Task.WhenAll(
            run.OffsetAsync(Actor, service => service.ProposeAsync(run.OffsetContext(Actor), new CommandMetadata("race-1"),
                Request("10.00"), CancellationToken.None)),
            run.OffsetAsync(Actor, service => service.ProposeAsync(run.OffsetContext(Actor), new CommandMetadata("race-2"),
                Request("20.00"), CancellationToken.None)));

        Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyOffsets WHERE Status = 1"));
    }

    private sealed class OffsetOpenPeriod : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    private sealed class OffsetPermissions : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
            CancellationToken token) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(null);

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed partial class Run
    {
        public async Task<FinanceInvoiceOpenItemAdmissionV1> AdmitForeignAsync(FinanceInvoiceProducerV1 producer, string amount,
            string rate, string functional, DateOnly economicDate)
        {
            var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), producer, Guid.NewGuid(), "invoice-v1", Party, Account,
                FxDollar, rate, [new FinanceInvoiceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2026, 12, 1), amount, functional)],
                EconomicDate: economicDate);
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = SyntheticFinanceOpeningCutoffDate.Dated(new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticParty(), new SyntheticAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default));
            var result = await service.AdmitAsync(new FinanceContext(CompanyA, Actor, $"fx-f1b-{Guid.NewGuid():N}", null),
                new CommandMetadata($"fx-f1b-admit-{invoice.InvoiceId:N}"), invoice, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return invoice;
        }

        public FinanceContext OffsetContext(string actor) => new(CompanyA, actor, $"fx-f-{Guid.NewGuid():N}", null);

        public async Task<FinancePartyOffsetCommandResultV1> OffsetAsync(string actor,
            Func<FinancePartyOffsetServiceV1, Task<FinancePartyOffsetCommandResultV1>> call,
            IFinanceSupplierReturnPendingPortV1? supplierReturns = null)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var envelopes = new FinancePartyOffsetEnvelopes(
                new(FinancePartyOffsetPermissionsV1.Propose, ["SENTETIK-FINANCE"], "Web"),
                new(FinancePartyOffsetPermissionsV1.Approve, ["SENTETIK-FINANCE"], "Web"));
            var service = new FinancePartyOffsetServiceV1(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new OffsetPermissions(), new OffsetOpenPeriod(), new FxSqlRates(), collector, envelopes, TimeProvider.System,
                supplierReturns: supplierReturns);
            return await call(service);
        }
    }
}

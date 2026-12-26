using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiskQuantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Logistics.Domain.Quantities.LogisticsQuantityRefusals>;
using RiskQuantityUnit = GoymenERP.BuildingBlocks.Quantities.QuantityUnit;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// 2A over real SQL, the real cash receipt and
/// allocation commands and the host's real Sales shipment risk gate: a cash receipt still waiting for its second person
/// (FNS-D207) opens no shipment right. A customer at a full 100,000 limit with a 100,000 pending cash receipt stays held
/// while its party balance is already 0 (FNS-D207: the balance moves at once); the approval releases the shipment; a
/// rejection gives the balance back and keeps the shipment held. A pending receipt allocated to an invoice leaves that invoice
/// open in the risk (whole or in part) and its unallocated rest uncounted. An approval racing a gate read on another
/// connection is either seen or not — never half. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    private const string FullLimit = "100000.00";
    private static readonly DateTimeOffset RiskOrderAt = new(2026, 9, 21, 7, 0, 0, TimeSpan.Zero);
    // The local currency (TL): the order, the limit, the invoices and the cash are all in it, so the Sales risk needs no Settings
    // money profile or rate of its own (the gate is a system read without a user).
    private static readonly Guid Lira = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid RiskShipment = Guid.Parse("2a2a2a2a-0000-4000-8000-000000000001");

    [SqlServerFact]
    public async Task Pending_cash_at_a_full_limit_holds_the_shipment_with_a_zero_balance_and_its_approval_releases_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var order = await RiskFixtureAsync(run, owners, FullLimit);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00", Lira);
        // Without any payment the full limit holds the order (100,000 + the order > 100,000).
        Assert.Equal(SalesShipmentRiskResultV1.Over, (await RiskGateAsync(run, order)).Result);

        var receipt = await RecordCashReceiptAsync(run, owners, cash, FullLimit, OccurredOn, "2a-full-limit", currency: Lira);

        // FNS-D207: the party balance is 0 at once; 2A: the pending money gives no limit, so the shipment stays held.
        Assert.Equal((PartyLedgerBalanceSide.Zero, 0m), await PartyBalanceAsync(run, owners));
        var held = await RiskGateAsync(run, order);
        Assert.Equal((SalesShipmentRiskResultV1.Over, (SalesShipmentRiskHoldReasonV1?)SalesShipmentRiskHoldReasonV1.OverLimit),
            (held.Result, held.HoldReason));
        var risk = await RiskAnswerAsync(run, owners);
        Assert.Equal([new SalesPartyRiskAmountV1(Lira, 100000m)], risk.OpenReceivables.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);

        await DecideCashAsync(run, owners, receipt, approve: true, "2a-full-limit-approve");

        Assert.Equal(SalesShipmentRiskResultV1.Within, (await RiskGateAsync(run, order)).Result);
        Assert.Equal((PartyLedgerBalanceSide.Zero, 0m), await PartyBalanceAsync(run, owners));
    }

    [SqlServerFact]
    public async Task A_rejected_pending_cash_receipt_gives_the_balance_back_and_the_shipment_stays_held()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var order = await RiskFixtureAsync(run, owners, FullLimit);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00", Lira);
        var receipt = await RecordCashReceiptAsync(run, owners, cash, FullLimit, OccurredOn, "2a-reject", currency: Lira);
        Assert.Equal((PartyLedgerBalanceSide.Zero, 0m), await PartyBalanceAsync(run, owners));

        await DecideCashAsync(run, owners, receipt, approve: false, "2a-reject-decide");

        Assert.Equal((PartyLedgerBalanceSide.Debit, 100000m), await PartyBalanceAsync(run, owners));
        var held = await RiskGateAsync(run, order);
        Assert.Equal((SalesShipmentRiskResultV1.Over, (SalesShipmentRiskHoldReasonV1?)SalesShipmentRiskHoldReasonV1.OverLimit),
            (held.Result, held.HoldReason));
    }

    [SqlServerFact]
    public async Task A_pending_cash_receipt_allocated_to_the_invoice_leaves_the_invoice_open_in_the_risk_and_the_shipment_held()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var order = await RiskFixtureAsync(run, owners, FullLimit, invoices: false);
        var invoice = await run.CustomerInvoiceAsync(owners, FullLimit);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00", Lira);
        var receipt = await RecordCashReceiptAsync(run, owners, cash, FullLimit, OccurredOn, "2a-allocated", currency: Lira);

        await AllocateCashAsync(run, receipt, invoice, FullLimit, "2a-allocated-allocation");

        // The stored invoice is closed by the allocation; in the risk it is open again and the shipment stays held.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Status = 2", ("@id", invoice)));
        var risk = await RiskAnswerAsync(run, owners);
        Assert.Equal([new SalesPartyRiskAmountV1(Lira, 100000m)], risk.OpenReceivables.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);
        Assert.Equal(SalesShipmentRiskResultV1.Over, (await RiskGateAsync(run, order)).Result);

        await DecideCashAsync(run, owners, receipt, approve: true, "2a-allocated-approve");

        Assert.Empty((await RiskAnswerAsync(run, owners)).OpenReceivables.Amounts);
        Assert.Equal(SalesShipmentRiskResultV1.Within, (await RiskGateAsync(run, order)).Result);
    }

    [SqlServerFact]
    public async Task A_partly_allocated_pending_cash_receipt_keeps_the_allocated_40000_open_and_its_60000_rest_uncounted()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        // The full limit is taken by two invoices of 40,000 and 60,000.
        var order = await RiskFixtureAsync(run, owners, FullLimit, invoices: false);
        var first = await run.CustomerInvoiceAsync(owners, "40000.00");
        await run.CustomerInvoiceAsync(owners, "60000.00");
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00", Lira);
        var receipt = await RecordCashReceiptAsync(run, owners, cash, FullLimit, OccurredOn, "2a-partly", currency: Lira);

        await AllocateCashAsync(run, receipt, first, "40000.00", "2a-partly-allocation");

        var risk = await RiskAnswerAsync(run, owners);
        // 40,000 put back on the first invoice + 60,000 still open; the 60,000 left on the receipt is no deduction.
        Assert.Equal([new SalesPartyRiskAmountV1(Lira, 100000m)], risk.OpenReceivables.Amounts);
        Assert.Empty(risk.BalanceDeductions!.Amounts);
        Assert.Equal(SalesShipmentRiskResultV1.Over, (await RiskGateAsync(run, order)).Result);
        Assert.Equal((PartyLedgerBalanceSide.Zero, 0m), await PartyBalanceAsync(run, owners));

        await DecideCashAsync(run, owners, receipt, approve: true, "2a-partly-approve");

        var approved = await RiskAnswerAsync(run, owners);
        Assert.Equal([new SalesPartyRiskAmountV1(Lira, 60000m)], approved.OpenReceivables.Amounts);
        Assert.Equal([new SalesPartyRiskAmountV1(Lira, 60000m)], approved.BalanceDeductions!.Amounts);
        Assert.Equal(SalesShipmentRiskResultV1.Within, (await RiskGateAsync(run, order)).Result);
    }

    [SqlServerFact]
    public async Task An_approval_racing_the_shipment_gate_on_another_connection_is_either_seen_or_not_never_half()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        var order = await RiskFixtureAsync(run, owners, FullLimit);
        var cash = await SeedFundedCashAccountAsync(run, CompanyA, "100.00", Lira);
        var receipt = await RecordCashReceiptAsync(run, owners, cash, FullLimit, OccurredOn, "2a-race", currency: Lira);

        // Connection 1: the approval's one-row change is made and held uncommitted.
        await using var approver = new SqlConnection(run.Factory.DatabaseConnectionString);
        await approver.OpenAsync();
        await using var transaction = (SqlTransaction)await approver.BeginTransactionAsync();
        await using (var approve = new SqlCommand(
            "UPDATE finance.ReceiptDrafts SET ApprovalStatus = 2, ApprovedBy = @by, ApprovedAtUtc = SYSDATETIMEOFFSET(), "
            + "Version = Version + 1 WHERE Id = @id AND ApprovalStatus = 1", approver, transaction))
        {
            approve.Parameters.AddWithValue("@by", CashDecider);
            approve.Parameters.AddWithValue("@id", receipt.Source.Id);
            Assert.Equal(1, await approve.ExecuteNonQueryAsync());
        }

        // Connection 2 (the host's gate) reads while the approval is in flight; the approval commits during or after it.
        var during = RiskGateAsync(run, order);
        await Task.WhenAny(during, Task.Delay(TimeSpan.FromSeconds(2)));
        await transaction.CommitAsync();
        var seen = await during;

        // Either the approval is not seen yet (held, over the limit) or it is seen whole (within) — never unavailable or torn.
        Assert.Contains(seen.Result, new[] { SalesShipmentRiskResultV1.Over, SalesShipmentRiskResultV1.Within });
        Assert.Equal(seen.Result == SalesShipmentRiskResultV1.Over ? SalesShipmentRiskHoldReasonV1.OverLimit
            : (SalesShipmentRiskHoldReasonV1?)null, seen.HoldReason);
        Assert.Equal(SalesShipmentRiskResultV1.Within, (await RiskGateAsync(run, order)).Result);
    }

    /// <summary>
    /// The customer's approved credit limit (real one-step set), its approved priced Sales order (real Sales store) with its 7 kg
    /// on an issued, not yet shipped loading instruction (real Logistics store; SAT-D406: the shipment plan is the remainder,
    /// 7 kg x 100 + 20% VAT = 840) and, unless told otherwise, one admitted 100,000 invoice that fills the limit.
    /// </summary>
    private static async Task<Guid> RiskFixtureAsync(Run run, Owners owners, string limit, bool invoices = true)
    {
        await run.CreditLimitAsync(owners, limit);
        if (invoices) await run.CustomerInvoiceAsync(owners, limit);
        var order = await run.ApprovedRiskOrderAsync(owners);
        await run.IssuedRiskInstructionAsync(order);
        return order.Id;
    }

    private static async Task<SalesShipmentRiskGateReadV1> RiskGateAsync(Run run, Guid orderId)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<ISalesShipmentRiskGateReadPortV1>().GetAsync(orderId, RiskShipment);
    }

    private static async Task<SalesPartyRiskReadAnswerV1> RiskAnswerAsync(Run run, Owners owners)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        return await new FinanceSalesPartyRiskReadPortV1(db, company).ReadPartyRiskAsync(owners.Party, owners.Account);
    }

    /// <summary>The party balance over every recorded fact (the party ledger's own rule): its side and amount.</summary>
    private static async Task<(PartyLedgerBalanceSide? Side, decimal Amount)> PartyBalanceAsync(Run run, Owners owners)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var db = run.Context(CompanyA);
        var ledger = new PartyLedgerService(db, company, new FixedCurrentUser("SENTETIK-2a-reader", CompanyA), new SyntheticPermissions());
        var answer = await ledger.SummarizeAuthorizedAsync(new FinanceContext(CompanyA, "SENTETIK-2a-reader", $"2a-{Guid.NewGuid():N}", null),
            new PartyBalanceRequest(owners.Party, owners.Account), CancellationToken.None);
        Assert.Equal(PartyBalanceOutcome.Found, answer.Outcome);
        var balance = Assert.Single(answer.Balance!.Currencies).Balance;
        return (balance.Side, decimal.Parse(balance.Amount.Money!.Amount, CultureInfo.InvariantCulture));
    }

    private static async Task DecideCashAsync(Run run, Owners owners, SourceDetail receipt, bool approve, string key)
    {
        await using var decider = run.CashReceiptService(CompanyA, owners, CashDecider);
        var approvals = (ICashReceiptApprovalService)decider.Service;
        var current = (await run.ScalarAsync<long>("SELECT Version FROM finance.ReceiptDrafts WHERE Id = @id",
            ("@id", receipt.Source.Id))).ToString(CultureInfo.InvariantCulture);
        var result = approve
            ? await approvals.ApproveAsync(decider.Context, Key(key), new ApproveCashReceiptRequest(receipt.Source.Id, current),
                CancellationToken.None)
            : await approvals.RejectAsync(decider.Context, Key(key),
                new RejectCashReceiptRequest(receipt.Source.Id, current, RejectionDay, "SENTETIK sayım farkı"), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
    }

    /// <summary>The real F-03 allocation of the (pending) cash receipt to the invoice item.</summary>
    private static async Task AllocateCashAsync(Run run, SourceDetail receipt, Guid itemId, string amount, string key)
    {
        var sourceVersion = (await run.ScalarAsync<long>("SELECT Version FROM finance.ReceiptDrafts WHERE Id = @id",
            ("@id", receipt.Source.Id))).ToString(CultureInfo.InvariantCulture);
        var itemVersion = (await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @id", ("@id", itemId)))
            .ToString(CultureInfo.InvariantCulture);
        await using var allocation = run.AllocationService(CompanyA, run.Actor, new SyntheticPermissions());
        var answer = await allocation.Service.CreateAsync(allocation.Context, Key(key),
            new(Guid.NewGuid(), receipt.Source.Id, sourceVersion, itemId, itemVersion, amount, "SENTETIK onaysız kasa eşleme"),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, answer.Outcome);
    }

    /// <summary>SENTETIK: the test currency is the one money candidate Settings offers (a test input, not a policy).</summary>
    private sealed class SyntheticRiskCurrencies : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(Lira, "SYN", "Sentetik para")]);
    }

    /// <summary>SENTETIK: the customer and its account are active (a credit limit is set only on an active party).</summary>
    private sealed class SyntheticActiveParty(Owners owners) : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == owners.Party && companyAccountId == owners.Account && context.CompanyId == owners.Company
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(owners.Party, owners.Account, owners.Company, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    private sealed partial class Run
    {
        /// <summary>The customer's one approved credit limit in the test currency, through the real one-step set.</summary>
        public async Task CreditLimitAsync(Owners owners, string amount)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var audit = new AuditEventCollector();
            await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
            // Birlesim (Peşin Adım 1 + 2A): a credit limit is written only on a Credit (Vadeli) account (SAT-D526), so the
            // account is first recorded as Credit with the shared SENTETIK seed.
            await FinanceWorkingTermsTestSeed.CreditAsync(db, CompanyA, owners.Party, owners.Account);
            var owner = new FinancePartyCreditLimitService(db, company, new FixedCurrentUser(Actor, CompanyA), new SyntheticPermissions(),
                new SyntheticRiskCurrencies(), new SyntheticActiveParty(owners), audit,
                new(new("synthetic.limit.propose", [], "Web"), new("synthetic.limit.approve", [], "Web")), TimeProvider.System);
            var result = await owner.SetAsync(new FinanceContext(CompanyA, Actor, $"2a-limit-{Guid.NewGuid():N}", null),
                new CommandMetadata($"2a-limit-{Guid.NewGuid():N}"),
                new(owners.Party, owners.Account, Lira, amount, "0"), CancellationToken.None);
            Assert.True(result.Outcome == CommandOutcome.Succeeded,
                $"{result.Outcome}: {string.Join(", ", result.Issues.Select(issue => issue.Code))}");
        }

        /// <summary>An admitted official invoice installment of the customer (the risk's open receivable), due in the past.</summary>
        public async Task<Guid> CustomerInvoiceAsync(Owners owners, string amount)
        {
            await using var dbContext = Context(CompanyA);
            var batchId = Guid.NewGuid();
            dbContext.OpenItemSourceBatches.Add(SyntheticSourceBatch(CompanyA, batchId,
                FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment));
            var row = new FinanceOpenItemRow
            {
                Direction = FinanceOpenItemDirectionCodes.Receivable,
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
                SourceBatchId = batchId, SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
                PartyId = owners.Party, CompanyAccountId = owners.Account, CurrencyId = Lira,
                OriginalAmountText = amount, OutstandingAmountText = amount, DueOn = OccurredOn.AddDays(-10),
                Status = FinanceOpenItemStatuses.Open, Version = 1,
                CreatedBy = "SENTETIK-2a-invoice", CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedBy = "SENTETIK-2a-invoice", UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            dbContext.OpenItems.Add(row);
            await dbContext.SaveChangesAsync();
            return row.Id;
        }

        /// <summary>
        /// The customer's approved priced order (7 kg at 100 in the test currency, 20% VAT), its list-less price approved by a
        /// second person, submitted and approved (version 4), through the real Sales store.
        /// </summary>
        public async Task<SalesOrderDraft> ApprovedRiskOrderAsync(Owners owners)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var audit = new AuditEventCollector();
            await using var db = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SalesDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
            var store = new SalesStore(db, company, audit, TimeProvider.System);
            var kg = SettingsUnitIdentitiesV1.Kilogram;
            var productId = Guid.NewGuid();
            var lineId = Guid.NewGuid();
            var unitProfile = Guid.NewGuid();
            var day = OccurredOn;
            var unit = new UnitProfileSnapshot(CompanyA, kg, "kg", "weight", unitProfile, "1", true, 3, 3, true, day.AddDays(-1), null);
            var binding = new UnitBindingSnapshot(CompanyA, kg, unitProfile, "1");
            var product = new ProductSnapshot(productId, "7", "SYN-2A", "Sentetik 2A ürünü", day, binding, binding, binding);
            var tax = new SalesLineTaxSnapshot(productId, day, "Normal", "Steel", "Resolved", null, "Record", Guid.NewGuid(), 1, "Resolved",
                20m, "NotRequired", null, null, "NotApplied", null, "NotRequired", null, null, null, 0, "Normal", false);
            var stored = await store.StoreDraftAsync(SalesEnvelope("2a-order"), RiskHash("2a-order"), number =>
            {
                var order = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, number,
                    new(owners.Party, owners.Account, Lira, day, DueTerms: TestDueTerms.PointDue30),
                    new(CompanyA, Lira, SalesOrderDraft.MoneyOperation, Guid.NewGuid(), "1", day, true, day.AddDays(-1), null, 2),
                    RiskOrderAt);
                order.AddLine(order.Version, new(lineId, product, unit, "7", 7m, Commercial:
                    SalesOrderDraft.WithDiscountLimitCheck(new("100", kg, null), SalesDiscountLimit.Undefined, Actor, RiskOrderAt),
                    Tax: tax), RiskOrderAt);
                return order;
            });
            await store.ReviseDraftCommercialAsync(SalesEnvelope("2a-discount", "SYN-2a-manager"), RiskHash("2a-discount"),
                SalesDraftCommands.ApproveDiscountExceptionsV1, stored.Draft.Id, (order, now) =>
                {
                    order.ApproveDiscountExceptions(order.Version, [new(lineId, "SENTETIK fiyat")], "SYN-2a-manager", now);
                    return null;
                },
                new("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"), _ => Task.CompletedTask,
                default, SalesRiskCheckSqlServerRelationalAcceptanceTests.SecondShipmentReplayProjection);
            await store.UpdateDraftStateAsync(SalesEnvelope("2a-submit"), RiskHash("2a-submit"), SalesDraftCommands.SubmitV1,
                stored.Draft.Id, (order, now) => order.Submit(3, Actor, now), new("sales.order-draft.submitted.v1", "Submit", "SENTETIK"));
            var approved = await store.UpdateDraftStateAsync(SalesEnvelope("2a-approve", "SYN-2a-order-checker"), RiskHash("2a-approve"),
                SalesDraftCommands.ApproveV1, stored.Draft.Id, (order, now) => order.Approve(4, "SYN-2a-order-checker", now),
                new("sales.order-draft.approved.v1", "Approve", "SENTETIK"));
            Assert.Equal(InternalApprovalState.Approved, approved!.Draft.ApprovalState);
            return approved.Draft;
        }

        /// <summary>The order's one line planned on a loading instruction that is created and issued, not shipped.</summary>
        public async Task IssuedRiskInstructionAsync(SalesOrderDraft order)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var audit = new AuditEventCollector();
            await using var db = new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", LogisticsDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
            var store = new LogisticsStore(db, company, audit, TimeProvider.System);
            var line = Assert.Single(order.Lines);
            var stored = (await store.StoreInstructionAsync(LogisticsEnvelope("2a-instruction"), RiskHash("2a-instruction"), OccurredOn, () =>
            {
                var instruction = LoadingInstruction.Create(Guid.NewGuid(), CompanyA, order.Header.PartyId, order.Header.CompanyAccountId,
                    RiskOrderAt);
                instruction.AddLine(instruction.Version, Guid.NewGuid(), new SourceOrderLineRef(order.Id, line.Id, order.Revision),
                    line.Product.ProductId, SettingsUnitIdentitiesV1.Kilogram, null, RiskQuantity.Of(7m, RiskQuantityUnit.Kilogram), RiskOrderAt);
                return instruction;
            })).Instruction.Instruction;
            await store.MutateInstructionAsync(LogisticsEnvelope("2a-instruction-issue"), RiskHash("2a-instruction-issue"),
                LogisticsCommands.IssueV1, stored.Id, (instruction, now) => instruction.Issue(stored.Version, now),
                new LogisticsMutationAudit("logistics.loading-instruction.issued.v1", "Issue", "SENTETIK yayımlandı"));
        }

        private LogisticsWriteEnvelope LogisticsEnvelope(string key) =>
            new(Actor, "SENTETIK-logistics-permission", ["SENTETIK-LOGISTICS"], "SYN-" + key, null, key, "Web", "127.0.0.1", "SENTETIK-agent");

        private SalesDraftWriteEnvelope SalesEnvelope(string key, string? actor = null) =>
            new(actor ?? Actor, SalesPermissionManifestV1.InvoicesWrite, [], "SYN-" + key, null, key, "Web", null, null);

        private static string RiskHash(string seed) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
    }
}

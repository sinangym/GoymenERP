using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P1 (kural ~20.35 TSİ: "do not try only two of the same kind; try cash, bank, company card and offset
/// together; the total of all of them may not exceed the usable payable") over real SQL (SENTETIK): 480,000.00 purchase payable,
/// 42,000.00 return pending, so 438,000.00 usable. Each path — a cash or bank payment's record, a card paying the invoice, an
/// offset's approval — takes the same supplier account lock and reads the same usable amount, so started at the same moment
/// their successful total never exceeds 438,000.00. A card spend closes the payable at once and an unsettled bank payment waits
/// unallocated; each is counted once.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private const string CapApprover = "SENTETIK-cap-approver";
    private const string CapUsable = "438000.00";

    [SqlServerFact]
    public async Task P1_every_pair_of_cash_bank_card_and_offset_started_together_never_exceeds_the_payable_less_the_pending_return()
    {
        // 4 same-kind pairs and 6 mixed pairs, each on a fresh store and each reaching the money side (two offsets or two card
        // spends use two different payable installments). Each alone fits (230,000.00 ≤ 438,000.00); both together would not
        // (460,000.00), so exactly one passes.
        var lines = new List<string>();
        foreach (var (first, second) in new[]
                 {
                     ("cash", "cash"), ("bank", "bank"), ("card", "card"), ("offset", "offset"), ("cash", "bank"), ("cash", "card"),
                     ("cash", "offset"), ("bank", "card"), ("bank", "offset"), ("card", "offset"),
                 })
            lines.Add(await RacePairAsync(first, "230000.00", second, "230000.00", expectedPasses: 1));
        // The boundary, mixed: exactly 438,000.00 together → both pass; 438,000.01 together → one is refused.
        lines.Add(await RacePairAsync("bank", "219000.00", "card", "219000.00", expectedPasses: 2));
        lines.Add(await RacePairAsync("cash", "219000.00", "offset", "219000.01", expectedPasses: 1));
        WriteEvidence("p1-pairs", lines);
    }

    [SqlServerFact]
    public async Task P1_Sinans_figures_a_250000_bank_payment_and_a_188000_card_spend_together_pass_and_one_kurus_more_does_not()
    {
        // kural own figures (22 December 2026): 480,000.00 − 42,000.00 = 438,000.00 usable. 250,000.00 bank + 188,000.00 card is
        // exactly 438,000.00: both pass. 250,000.00 + 188,000.01: they cannot both pass. Three rounds each, in both start orders.
        // The bank payment's record uses this fixture's synthetic bank evidence; the real bank confirmation is not run here.
        var lines = new List<string>();
        for (var round = 1; round <= 3; round++)
        {
            lines.Add($"round {round}: " + await RacePairAsync("bank", "250000.00", "card", "188000.00", expectedPasses: 2));
            lines.Add($"round {round}: " + await RacePairAsync("card", "188000.00", "bank", "250000.00", expectedPasses: 2));
            lines.Add($"round {round}: " + await RacePairAsync("bank", "250000.00", "card", "188000.01", expectedPasses: 1));
            lines.Add($"round {round}: " + await RacePairAsync("card", "188000.01", "bank", "250000.00", expectedPasses: 1));
        }
        WriteEvidence("p1-sinan-figures", lines);
    }

    [SqlServerFact]
    public async Task P1_cash_card_and_offset_started_together_never_exceed_the_payable_less_the_pending_return()
    {
        await using var run = await Run.StartAsync();
        var cap = await SharedCap.StartAsync(run);
        // 3 × 200,000.00: exactly two fit (400,000.00 ≤ 438,000.00 < 600,000.00).
        var kinds = new[] { "cash", "card", "offset" };
        var prepared = new List<Func<Task<bool>>>();
        foreach (var kind in kinds) prepared.Add(await cap.PrepareAsync(kind, "200000.00"));
        var results = await Task.WhenAll(prepared.Select(step => step()));
        Assert.Equal(2, results.Count(x => x));
        await cap.AssertWithinAsync("cash+card+offset");
        WriteEvidence("p1-triple", [$"cash+card+offset 3×200000.00 runs=1 passed={string.Join(",", kinds.Where((_, i) => results[i]))}"]);
    }

    private static async Task<string> RacePairAsync(string first, string firstAmount, string second, string secondAmount,
        int expectedPasses)
    {
        await using var run = await Run.StartAsync();
        var cap = await SharedCap.StartAsync(run);
        var prepared = new[] { await cap.PrepareAsync(first, firstAmount), await cap.PrepareAsync(second, secondAmount) };
        var results = await Task.WhenAll(prepared.Select(step => step()));
        var label = $"{first}({firstAmount})+{second}({secondAmount})";
        Assert.True(expectedPasses == results.Count(x => x), $"{label}: {results.Count(x => x)} passed, expected {expectedPasses}");
        await cap.AssertWithinAsync(label);
        var winners = new[] { results[0] ? first + "#1" : null, results[1] ? second + "#2" : null }.Where(x => x is not null);
        return $"{label} runs=1 passed={string.Join(",", winners)}";
    }

    /// <summary>SENTETIK evidence lines (one per race) in the test run's temp folder; the assertions above are the proof.</summary>
    private static void WriteEvidence(string name, IEnumerable<string> lines) =>
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), $"goymen-{name}.txt"), lines);

    /// <summary>SENTETIK fixture over one <see cref="Run"/>: the payable, the pending return, the cash and bank accounts, a card.</summary>
    private sealed class SharedCap
    {
        private readonly Run run;
        private Guid[] payables = [];
        private Guid[] receivables = [];
        private int nextCardPayable;
        private int nextOffsetPayable = 1;
        private int nextReceivable;
        private Guid card;
        private Guid cash;
        private Guid bank;
        private CardPendingReturns pending = null!;
        private Guid invoiceId;
        private readonly Guid profile = Guid.NewGuid();
        public List<string> Refusals { get; } = [];

        private SharedCap(Run run) => this.run = run;

        public static async Task<SharedCap> StartAsync(Run run)
        {
            var cap = new SharedCap(run);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            // One 480,000.00 purchase invoice in two 240,000.00 installments (two payable items), 42,000.00 pending on it.
            var invoice = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, today.AddDays(-3), "240000.00", "240000.00");
            cap.pending = new CardPendingReturns(invoice.InvoiceId, "42000.00");
            cap.invoiceId = invoice.InvoiceId;
            cap.payables = [.. invoice.Installments.Select(x => x.OpenItemId)];
            var sales = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Sales, today.AddDays(-3), "240000.00", "240000.00");
            cap.receivables = [.. sales.Installments.Select(x => x.OpenItemId)];
            cap.card = await run.OpenCompanyCardAsync();
            cap.cash = Guid.NewGuid();
            cap.bank = Guid.NewGuid();
            await run.ScalarAsync<int>(
                "INSERT INTO finance.CashAccounts (Id, CompanyId, CurrencyId, DisplayName, Status, Version, ProposedBy, ProposedAtUtc, "
                + "DecidedBy, DecidedAtUtc, UpdatedAtUtc) VALUES (@id, @c, @cur, N'SENTETIK kasa', 2, 2, N'SENTETIK-p', "
                + "SYSDATETIMEOFFSET(), N'SENTETIK-a', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()); "
                + "INSERT INTO finance.BankAccounts (Id, CompanyId, CurrencyId, DisplayName, MoneyMovementEligible, Iban, Status, Version, "
                + "ProposedBy, ProposedAtUtc, ApprovedBy, ApprovedAtUtc, UpdatedAtUtc) VALUES (@b, @c, @cur, N'SENTETIK banka', 1, "
                + "N'TR330006100519786457841326', 2, 2, N'SENTETIK-p', SYSDATETIMEOFFSET(), N'SENTETIK-a', SYSDATETIMEOFFSET(), "
                + "SYSDATETIMEOFFSET()); SELECT 1;",
                ("@id", cap.cash), ("@b", cap.bank), ("@c", CompanyA), ("@cur", Lira));
            return cap;
        }

        /// <summary>Prepares one path up to its deciding step (sequentially) and returns that step, to be started together.</summary>
        public async Task<Func<Task<bool>>> PrepareAsync(string kind, string amount)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            switch (kind)
            {
                case "cash":
                case "bank":
                {
                    var id = await SeedApprovedPaymentAsync(kind == "cash", amount, today);
                    return async () =>
                    {
                        var result = await run.PaymentAsync(CapApprover, pending, profile, (payments, context) => payments.RecordAsync(context,
                            new CommandMetadata($"p1-record-{id:N}"), new RecordManualBankPaymentRequest(id, "2", BankResultConfirmed: true),
                            CancellationToken.None));
                        return result.Outcome == CommandOutcome.Succeeded;
                    };
                }
                case "card":
                {
                    // Card spends take installments from the first, offsets from the second, so a mixed pair uses two items.
                    var payable = payables[nextCardPayable++ % payables.Length];
                    var version = await run.ScalarAsync<long>("SELECT Version FROM finance.OpenItems WHERE Id = @id", ("@id", payable));
                    return async () => (await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context,
                        new CommandMetadata($"p1-card-{Guid.NewGuid():N}"), new RecordFinanceCompanyCardPayableSpendV1(Guid.NewGuid(), card,
                            today.AddDays(-1), amount, "SENTETIK-P1-KART", "SENTETIK-harcayan", payable,
                            version.ToString(System.Globalization.CultureInfo.InvariantCulture), null), CancellationToken.None),
                        pending)).Outcome == CommandOutcome.Succeeded;
                }
                case "offset":
                {
                    var payable = payables[Math.Max(0, nextOffsetPayable--)];
                    var receivable = receivables[nextReceivable++ % receivables.Length];
                    var versions = await run.ScalarAsync<string>(
                        "SELECT CONCAT((SELECT Version FROM finance.OpenItems WHERE Id = @r), '|', (SELECT Version FROM finance.OpenItems WHERE Id = @p))",
                        ("@r", receivable), ("@p", payable));
                    var request = new ProposeFinancePartyOffsetV1(Guid.NewGuid(), receivable, versions.Split('|')[0], payable,
                        versions.Split('|')[1], amount, today, "SENTETIK P1 mahsup");
                    var proposed = await run.OffsetAsync(Actor, service => service.ProposeAsync(run.OffsetContext(Actor),
                        new CommandMetadata($"p1-offset-{request.OffsetId:N}"), request, CancellationToken.None), pending);
                    // A second offset on the same payable waits behind the first proposal (the item is busy): that is its
                    // answer in the race, and it never reaches the money. Anything else is a fixture fault.
                    if (proposed.Outcome != CommandOutcome.Succeeded)
                    {
                        Refusals.Add($"offset-propose:{proposed.Code}");
                        return () => Task.FromResult(false);
                    }
                    return async () => (await run.OffsetAsync(CapApprover, service => service.ApproveAsync(run.OffsetContext(CapApprover),
                        new CommandMetadata($"p1-offset-ok-{request.OffsetId:N}"), request.OffsetId, new("1", null), CancellationToken.None),
                        pending)).Outcome == CommandOutcome.Succeeded;
                }
                case "advance":
                {
                    // AG-043: a recorded advance (it already uses the limit as an unsettled payment), linked to its order and
                    // proposed against the first installment; the deciding step is accounting's approval.
                    var id = await SeedApprovedPaymentAsync(false, amount, today);
                    var recorded = await run.PaymentAsync(CapApprover, pending, profile, (payments, context) => payments.RecordAsync(context,
                        new CommandMetadata($"p1-advance-record-{id:N}"), new RecordManualBankPaymentRequest(id, "2", BankResultConfirmed: true),
                        CancellationToken.None));
                    if (recorded.Outcome != CommandOutcome.Succeeded)
                    {
                        Refusals.Add($"advance-record:{recorded.Issues.FirstOrDefault()?.Code}");
                        return () => Task.FromResult(false);
                    }
                    var proposal = Guid.NewGuid();
                    var order = Guid.NewGuid();
                    run.OrderShares.Whole(invoiceId, Lira, order, "480000.00");
                    await run.ScalarAsync<int>(
                        "INSERT INTO finance.SupplierAdvanceLinks (CompanyId, PaymentId, PurchaseOrderId, PurchaseOrderVersion, PartyId, "
                        + "CompanyAccountId, CurrencyId, Version, LinkedBy, LinkedAtUtc) VALUES (@c, @p, @o, '1', @party, @account, @cur, 1, "
                        + "N'SENTETIK-linker', SYSDATETIMEOFFSET()); INSERT INTO finance.SupplierAdvanceOffsetProposals (Id, CompanyId, "
                        + "PaymentId, OpenItemId, InvoiceId, PurchaseOrderId, PartyId, CompanyAccountId, CurrencyId, ProposedAmountText, "
                        + "Status, ProposedBy, ProposedAtUtc, Version) VALUES (@id, @c, @p, @item, @invoice, @o, @party, @account, @cur, "
                        + "@amount, 1, N'SENTETIK-admitter', SYSDATETIMEOFFSET(), 1); SELECT 1;",
                        ("@id", proposal), ("@c", CompanyA), ("@p", id), ("@o", order), ("@party", Party), ("@account", Account),
                        ("@cur", Lira), ("@item", payables[0]), ("@invoice", invoiceId), ("@amount", amount));
                    return async () => (await run.AdvanceAsync(CapApprover, (service, context) => service.ApproveOffsetAsync(context,
                        new CommandMetadata($"p1-advance-{proposal:N}"), proposal, new DecideFinanceSupplierAdvanceOffsetV1("1"),
                        CancellationToken.None), pending)).Outcome == CommandOutcome.Succeeded;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>
        /// Everything that used the payable, counted once: recorded payments still unsettled, card spends that closed it and
        /// approved offsets — never more than 438,000.00.
        /// </summary>
        public async Task AssertWithinAsync(string label)
        {
            var used = await run.ScalarAsync<decimal>("""
                SELECT ISNULL((SELECT SUM(CAST(AmountText AS decimal(19, 2))) FROM finance.ManualBankPayments WHERE Status = 2), 0)
                     + ISNULL((SELECT SUM(CAST(AmountText AS decimal(19, 2))) FROM finance.CompanyCardSpends
                               WHERE Status = 1 AND PayableOpenItemId IS NOT NULL), 0)
                     + ISNULL((SELECT SUM(CAST(AmountText AS decimal(19, 2))) FROM finance.PartyOffsets WHERE Status = 2), 0)
                """);
            Assert.True(used <= decimal.Parse(CapUsable, System.Globalization.CultureInfo.InvariantCulture), $"{label}: used {used}");
            Assert.True(used > 0, $"{label}: at least one path must pass");
        }

        private async Task<Guid> SeedApprovedPaymentAsync(bool cashPayment, string amount, DateOnly today)
        {
            var id = Guid.NewGuid();
            await run.ScalarAsync<int>(
                "INSERT INTO finance.ManualBankPayments (Id, CompanyId, Version, PartyId, CompanyAccountId, TreasuryAccountId, CurrencyId, "
                + "AmountText, ProfileId, ProfileVersion, OccurredOn, Status, PreparedBy, PreparedAtUtc, ApprovedBy, ApprovedAtUtc, "
                + "BankResultConfirmed, Purpose, TreasuryKind) VALUES (@id, @c, 2, @party, @account, @treasury, @cur, @amount, @profile, '1', "
                + "@day, 1, N'SENTETIK-preparer', SYSDATETIMEOFFSET(), N'SENTETIK-approver', SYSDATETIMEOFFSET(), 0, @purpose, @kind); SELECT 1;",
                ("@id", id), ("@c", CompanyA), ("@party", Party), ("@account", Account), ("@treasury", cashPayment ? cash : bank),
                ("@cur", Lira), ("@amount", amount), ("@profile", profile.ToString("D")), ("@day", today.AddDays(-1).ToDateTime(TimeOnly.MinValue)),
                ("@purpose", (int)ManualBankPaymentPurpose.SupplierPayment), ("@kind", cashPayment ? TreasuryKinds.Cash : TreasuryKinds.Bank));
            return id;
        }
    }

    private sealed partial class Run
    {
        /// <summary>SENTETIK: the manual payment service over real SQL with synthetic owner ports (every port answers "eligible").</summary>
        public async Task<ManualBankPaymentCommandResult> PaymentAsync(string actor, IFinanceSupplierReturnPendingPortV1? supplierReturns,
            Guid profile, Func<IManualBankPaymentService, FinanceContext, Task<ManualBankPaymentCommandResult>> call)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new ManualBankPaymentService(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA), new OffsetPermissions(),
                new CapParties(), new CapDocuments(), new CapSettings(profile), new OffsetOpenPeriod(), collector,
                new ManualBankPaymentBinding(FinanceMoneyOperations.ManualBankPaymentV1),
                new ManualBankPaymentAuditEnvelopes(new(FinancePermissionNames.ManualBankPaymentDraftSave, ["SENTETIK-FINANCE"], "Web"),
                    new(FinancePermissionNames.ManualBankPaymentApprove, ["SENTETIK-FINANCE"], "Web"),
                    new(FinancePermissionNames.ManualBankPaymentRecord, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new CapBalance(), documentNumbers: new SyntheticFinanceRecordNumbers(),
                bankEvidence: new SyntheticFinanceBankEvidence(), supplierReturns: supplierReturns,
                purchaseOrders: new SyntheticOrders(OrderStates));
            return await call(service, new FinanceContext(CompanyA, actor, $"p1-{Guid.NewGuid():N}", null));
        }
    }

    private sealed class CapParties : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
            CancellationToken cancellationToken) => Task.FromResult(new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
            new PartyAccountEligibility(partyId, companyAccountId, context.CompanyId, true, IsPartyActive: true)));
    }

    private sealed class CapDocuments : IManualBankPaymentDocumentValidationPort
    {
        public Task<ManualBankPaymentDocumentValidationResult> ValidateAsync(FinanceContext context, Guid documentId,
            string expectedVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException("SENTETIK P1 payments carry no linked document.");
    }

    private sealed class CapSettings(Guid profile) : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(new MoneyProfileV1(CompanyA, currencyId, "TRY", operation,
            new ProfileVersionV1(profile, 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class CapBalance : IFinanceTreasuryBalanceGuard
    {
        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) =>
            Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Sufficient, null));
    }
}

using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The cash-cover read port (<see cref="IFinancePartyCashCoverReadV1"/>) over disposable real SQL with SENTETIK rows: the
/// collected money without Pending cash receipts, the overdue and undated debt, the per-invoice exclusion bounded by the
/// invoice's overdue rest, zeros without activity for an account without records (another company's included), null only
/// for a party ↔ account mismatch or an empty / other company, a reversal lowering the collected money, and a source version
/// that moves only when a row moves. The read writes nothing.
/// </summary>
public sealed class FinancePartyCashCoverSqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Try = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly DateOnly AsOf = new(2026, 12, 22);

    [SqlServerFact]
    public async Task An_approved_bank_receipt_is_collected_and_a_pending_cash_receipt_is_answered_apart_without_writes()
    {
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        await run.ReceiptAsync(account, "1000.00");
        await run.ReceiptAsync(account, "500", cashApproval: ReceiptApprovalStatuses.Pending);
        var before = await run.PersistentCountsAsync();

        var answer = await run.ReadAsync(account, []);

        Assert.NotNull(answer);
        Assert.Equal(("1000", "500", "0", "0"),
            (answer.CollectedAvailableText, answer.PendingCashAmountText, answer.OverdueDebtText, answer.NoDueDateDebtText));
        Assert.Equal((CompanyA, account.PartyId, account.AccountId, Try, AsOf),
            (answer.CompanyId, answer.PartyId, answer.CompanyAccountId, answer.CurrencyId, answer.AsOf));
        Assert.Equal(before, await run.PersistentCountsAsync());
    }

    [SqlServerFact]
    public async Task An_overdue_invoice_and_an_undated_item_make_the_overdue_debt_and_its_undated_part()
    {
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        await run.ItemAsync(account, Guid.NewGuid(), "800", "800", AsOf.AddDays(-5));
        await run.ItemAsync(account, Guid.NewGuid(), "200", "200", null);
        await run.ItemAsync(account, Guid.NewGuid(), "300", "300", AsOf.AddDays(3));

        var answer = await run.ReadAsync(account, []);

        Assert.NotNull(answer);
        Assert.Equal(("1000", "200"), (answer.OverdueDebtText, answer.NoDueDateDebtText));
    }

    [SqlServerFact]
    public async Task A_cash_use_excludes_at_most_the_invoices_rest_and_a_partly_paid_invoice_is_not_deducted_twice()
    {
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        var invoice = Guid.NewGuid();
        var item = await run.ItemAsync(account, invoice, "800", "800", AsOf.AddDays(-5));
        await run.ItemAsync(account, Guid.NewGuid(), "200", "200", null);

        var unpaid = await run.ReadAsync(account, [new(invoice, "800")]);
        Assert.NotNull(unpaid);
        Assert.Equal((invoice, "800", "0", true), Cover(Assert.Single(unpaid.CashUseInvoices)));
        Assert.Equal(("200", "200"), (unpaid.OverdueDebtText, unpaid.NoDueDateDebtText));

        // 300 of a 300 receipt is allocated to the invoice: its rest is 500, the receipt has nothing left unallocated.
        await run.AllocateAsync(account, item, "300", remaining: "500");
        var partly = await run.ReadAsync(account, [new(invoice, "800")]);

        Assert.NotNull(partly);
        Assert.Equal((invoice, "500", "300", true), Cover(Assert.Single(partly.CashUseInvoices)));
        Assert.Equal(("200", "200", "0"), (partly.OverdueDebtText, partly.NoDueDateDebtText, partly.CollectedAvailableText));
    }

    [SqlServerFact]
    public async Task A_returned_invoice_excludes_only_what_the_return_left_outstanding()
    {
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        var invoice = Guid.NewGuid();
        // F-019: an accepted return reduces the original item's outstanding amount; 600 of 1000 was returned.
        await run.ItemAsync(account, invoice, "1000", "400", AsOf.AddDays(-10));

        var answer = await run.ReadAsync(account, [new(invoice, "900")]);

        Assert.NotNull(answer);
        Assert.Equal((invoice, "400", "0", true), Cover(Assert.Single(answer.CashUseInvoices)));
        Assert.Equal("0", answer.OverdueDebtText);
    }

    [SqlServerFact]
    public async Task An_account_without_finance_records_answers_zeros_without_activity_and_an_active_one_with_activity()
    {
        // Contract v2: "no Finance activity" answers zeros, not null ("unreadable").
        await using var run = await Run.StartAsync();
        var quiet = run.NewAccount(CompanyA);
        var active = run.NewAccount(CompanyA);
        await run.ReceiptAsync(active, "10");
        var invoice = Guid.NewGuid();

        var none = await run.ReadAsync(quiet, [new(invoice, "50")]);
        var some = await run.ReadAsync(active, []);

        Assert.NotNull(none);
        Assert.False(none.HasFinanceActivity);
        Assert.Equal(("0", "0", "0", "0"),
            (none.CollectedAvailableText, none.PendingCashAmountText, none.OverdueDebtText, none.NoDueDateDebtText));
        Assert.Equal((invoice, "0", "0", false), Cover(Assert.Single(none.CashUseInvoices)));
        Assert.StartsWith("sha256:", none.SourceVersion, StringComparison.Ordinal);
        Assert.NotNull(some);
        Assert.True(some.HasFinanceActivity);
        Assert.Equal("10", some.CollectedAvailableText);
    }

    [SqlServerFact]
    public async Task Another_companys_account_answers_zeros_without_activity_and_a_mismatch_or_foreign_request_answers_null()
    {
        await using var run = await Run.StartAsync();
        var own = run.NewAccount(CompanyA);
        var foreign = run.NewAccount(CompanyB);
        await run.ReceiptAsync(own, "10");
        await run.ReceiptAsync(foreign, "20");
        await run.ItemAsync(foreign, Guid.NewGuid(), "70", "70", null);

        // CompanyB's account asked under CompanyA: no row is visible, so it looks inactive (cover 0); its 20 / 70 never show.
        var crossed = await run.ReadAsync(foreign with { CompanyId = CompanyA }, []);
        Assert.NotNull(crossed);
        Assert.False(crossed.HasFinanceActivity);
        Assert.Equal(("0", "0", "0", "0"),
            (crossed.CollectedAvailableText, crossed.PendingCashAmountText, crossed.OverdueDebtText, crossed.NoDueDateDebtText));
        var ownB = await run.ReadAsync(foreign, []);
        Assert.NotNull(ownB);
        Assert.True(ownB.HasFinanceActivity);
        Assert.Equal(("20", "70"), (ownB.CollectedAvailableText, ownB.OverdueDebtText));

        Assert.NotNull(await run.ReadAsync(own, []));
        // Null only: the account's records name another party, or the request's company is empty or not the resolved one.
        Assert.Null(await run.ReadAsync(own with { PartyId = Guid.NewGuid() }, []));
        Assert.Null(await run.ReadAsync(own, [], readAs: CompanyB));
        Assert.Null(await run.ReadAsync(own with { CompanyId = Guid.Empty }, [], readAs: CompanyA));
    }

    [SqlServerFact]
    public async Task An_approved_reversal_of_a_receipt_lowers_the_collected_money()
    {
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        var kept = await run.ReceiptAsync(account, "250");
        var reversed = await run.ReceiptAsync(account, "1000");
        var before = await run.ReadAsync(account, []);

        await run.ReverseAsync(account, reversed);
        var after = await run.ReadAsync(account, []);

        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.NotEqual(kept, reversed);
        Assert.Equal(("1250", "250"), (before.CollectedAvailableText, after.CollectedAvailableText));
        Assert.NotEqual(before.SourceVersion, after.SourceVersion);
    }

    [SqlServerFact]
    public async Task The_source_version_repeats_for_unchanged_rows_and_moves_with_a_new_receipt()
    {
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        await run.ReceiptAsync(account, "100");
        await run.ItemAsync(account, Guid.NewGuid(), "40", "40", AsOf.AddDays(-1));

        var first = await run.ReadAsync(account, []);
        var second = await run.ReadAsync(account, []);
        await run.ReceiptAsync(account, "1");
        var third = await run.ReadAsync(account, []);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.StartsWith("sha256:", first.SourceVersion, StringComparison.Ordinal);
        Assert.Equal(first.SourceVersion, second.SourceVersion);
        Assert.NotEqual(first.SourceVersion, third.SourceVersion);
        Assert.Equal(("100", "101"), (first.CollectedAvailableText, third.CollectedAvailableText));
    }

    [SqlServerFact]
    public async Task A_pending_cash_receipts_allocation_leaves_its_invoice_overdue_and_unpaid_until_the_receipt_is_approved()
    {
        // 2A: what a cash receipt still waiting for its second person allocated is no
        // payment of the invoice yet — the invoice stays in the overdue debt and the allocation is not in AllocatedAmount.
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        var paid = Guid.NewGuid();
        var partly = Guid.NewGuid();
        var paidItem = await run.ItemAsync(account, paid, "300", "300", AsOf.AddDays(-5));
        var partlyItem = await run.ItemAsync(account, partly, "800", "800", AsOf.AddDays(-5));
        var whole = await run.AllocateAsync(account, paidItem, "300", remaining: "0", ReceiptApprovalStatuses.Pending,
            FinanceOpenItemStatuses.Closed);
        var part = await run.AllocateAsync(account, partlyItem, "200", remaining: "600", ReceiptApprovalStatuses.Pending);

        var pending = await run.ReadAsync(account, [new(paid, "0"), new(partly, "0")]);
        Assert.NotNull(pending);
        Assert.Equal(("0", "500", "1100"), (pending.CollectedAvailableText, pending.PendingCashAmountText, pending.OverdueDebtText));
        Assert.Equal([(paid, "0", "0", true), (partly, "0", "0", true)], pending.CashUseInvoices.Select(Cover));

        await run.ApproveAsync(whole);
        await run.ApproveAsync(part);
        var approved = await run.ReadAsync(account, [new(paid, "0"), new(partly, "0")]);

        Assert.NotNull(approved);
        Assert.Equal(("0", "0", "600"), (approved.CollectedAvailableText, approved.PendingCashAmountText, approved.OverdueDebtText));
        Assert.Equal([(paid, "0", "300", true), (partly, "0", "200", true)], approved.CashUseInvoices.Select(Cover));
        Assert.NotEqual(pending.SourceVersion, approved.SourceVersion);
    }

    [SqlServerFact]
    public async Task A_pending_100000_cash_receipt_with_40000_allocated_is_all_pending_and_the_overdue_invoice_stays_unpaid()
    {
        // 2A → A2: 100,000 unapproved cash, 40,000 of it allocated to an overdue 40,000 invoice.
        await using var run = await Run.StartAsync();
        var account = run.NewAccount(CompanyA);
        var invoice = Guid.NewGuid();
        var item = await run.ItemAsync(account, invoice, "40000", "40000", AsOf.AddDays(-3));
        await run.PartlyAllocateAsync(account, item, receipt: "100000", allocated: "40000", ReceiptApprovalStatuses.Pending);

        var answer = await run.ReadAsync(account, [new(invoice, "40000")]);
        var unused = await run.ReadAsync(account, [new(invoice, "0")]);

        Assert.NotNull(answer);
        Assert.NotNull(unused);
        Assert.Equal(("0", "100000"), (answer.CollectedAvailableText, answer.PendingCashAmountText));
        // The invoice is overdue with its 40,000 as if the allocation had not been made; a cash use excludes from that rest.
        Assert.Equal("40000", unused.OverdueDebtText);
        Assert.Equal((invoice, "0", "0", true), Cover(Assert.Single(unused.CashUseInvoices)));
        Assert.Equal("0", answer.OverdueDebtText);
        Assert.Equal((invoice, "40000", "0", true), Cover(Assert.Single(answer.CashUseInvoices)));
    }

    private static (Guid, string, string, bool) Cover(FinanceCashUseInvoiceCoverV1 cover) =>
        (cover.SalesInvoiceId, cover.ExcludedFromOverdueText, cover.AllocatedAmountText, cover.InvoiceKnown);

    private sealed record Account(Guid CompanyId, Guid PartyId, Guid AccountId);

    private sealed class Run : IAsyncDisposable
    {
        private const string Actor = "SENTETIK-cash-cover-fixture";
        private readonly string baseConnectionString;
        private readonly Dictionary<Guid, Guid> batches = [];

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        private SqlServerRelationalApiFactory Factory { get; }

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString);
            var run = new Run(baseConnectionString, factory);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            await using var context = run.Context(CompanyA);
            await context.Database.MigrateAsync();
            return run;
        }

        public Account NewAccount(Guid companyId) => new(companyId, Guid.NewGuid(), Guid.NewGuid());

        public async Task<FinancePartyCashCoverV1?> ReadAsync(Account account, IReadOnlyList<FinanceCashUseInvoiceV1> uses,
            Guid? readAs = null)
        {
            var company = new CompanyContext();
            company.Set(readAs ?? account.CompanyId);
            await using var db = Context(company);
            IFinancePartyCashCoverReadV1 port = new FinancePartyCashCoverReadV1(db, company);
            return await port.ReadAsync(new FinancePartyCashCoverRequestV1(account.CompanyId, account.PartyId, account.AccountId,
                Try, AsOf, uses), CancellationToken.None);
        }

        /// <summary>A recorded receipt and its one money event; a cash one carries its FNS-D207 approval state.</summary>
        public async Task<Guid> ReceiptAsync(Account account, string amount, int? cashApproval = null)
        {
            await using var db = Context(account.CompanyId);
            var id = Guid.NewGuid();
            db.ReceiptDrafts.Add(Draft(account, id, amount, cashApproval));
            db.MoneyEvents.Add(new MoneyEventRow
            {
                Id = Guid.NewGuid(),
                CompanyId = account.CompanyId,
                SourceId = id,
                Kind = MoneyEventKinds.ManualBankReceiptRecorded,
                PartyId = account.PartyId,
                CompanyAccountId = account.AccountId,
                TreasuryAccountId = Guid.NewGuid(),
                CurrencyId = Try,
                AmountText = amount,
                ProfileId = Guid.NewGuid().ToString("D"),
                ProfileVersion = "1",
                OccurredOn = AsOf.AddDays(-1),
                RecordedAtUtc = DateTimeOffset.UtcNow,
                RecordedBy = Actor,
                CorrelationId = $"SENTETIK-{id:N}",
                TreasuryKind = cashApproval is null ? TreasuryKinds.Bank : TreasuryKinds.Cash,
            });
            await db.SaveChangesAsync();
            return id;
        }

        /// <summary>An admitted Sales invoice installment (F2a: SourceId is the Sales invoice id).</summary>
        public async Task<Guid> ItemAsync(Account account, Guid invoiceId, string original, string outstanding, DateOnly? dueOn)
        {
            await using var db = Context(account.CompanyId);
            var batchId = await BatchAsync(db, account.CompanyId);
            var id = Guid.NewGuid();
            db.OpenItems.Add(new FinanceOpenItemRow
            {
                Direction = FinanceOpenItemDirectionCodes.Receivable,
                Id = id,
                CompanyId = account.CompanyId,
                SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceId = invoiceId,
                SourceLineId = Guid.NewGuid(),
                SourceVersion = "1",
                SourceBatchId = batchId,
                SourceBatchVersion = "1",
                SourceBatchChecksum = new string('a', 64),
                PartyId = account.PartyId,
                CompanyAccountId = account.AccountId,
                CurrencyId = Try,
                OriginalAmountText = original,
                OutstandingAmountText = outstanding,
                DueOn = dueOn,
                Status = FinanceOpenItemStatuses.Open,
                Version = 1,
                CreatedBy = Actor,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedBy = Actor,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            return id;
        }

        /// <summary>A receipt wholly allocated to the item, the item's outstanding amount lowered in the same save.</summary>
        public async Task<Guid> AllocateAsync(Account account, Guid itemId, string amount, string remaining, int? cashApproval = null,
            int? itemStatus = null, string? receiptAmount = null)
        {
            await using var db = Context(account.CompanyId);
            var receiptId = Guid.NewGuid();
            var whole = receiptAmount ?? amount;
            var left = (decimal.Parse(whole, System.Globalization.CultureInfo.InvariantCulture)
                - decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            db.ReceiptDrafts.Add(Draft(account, receiptId, whole, cashApproval));
            db.MoneyEvents.Add(new MoneyEventRow
            {
                Id = Guid.NewGuid(),
                CompanyId = account.CompanyId,
                SourceId = receiptId,
                Kind = MoneyEventKinds.ManualBankReceiptRecorded,
                PartyId = account.PartyId,
                CompanyAccountId = account.AccountId,
                TreasuryAccountId = Guid.NewGuid(),
                CurrencyId = Try,
                AmountText = whole,
                ProfileId = Guid.NewGuid().ToString("D"),
                ProfileVersion = "1",
                OccurredOn = AsOf.AddDays(-1),
                RecordedAtUtc = DateTimeOffset.UtcNow,
                RecordedBy = Actor,
                CorrelationId = $"SENTETIK-{receiptId:N}",
                TreasuryKind = cashApproval is null ? TreasuryKinds.Bank : TreasuryKinds.Cash,
            });
            db.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow
            {
                CompanyId = account.CompanyId,
                SourceId = receiptId,
                CurrencyId = Try,
                OriginalAmountText = whole,
                UnallocatedAmountText = left,
                Version = 1,
                UpdatedBy = Actor,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            db.Allocations.Add(new FinanceAllocationRow
            {
                Id = Guid.NewGuid(),
                CompanyId = account.CompanyId,
                SourceId = receiptId,
                OpenItemId = itemId,
                CurrencyId = Try,
                AmountText = amount,
                Reason = "SENTETIK peşin kapsam eşleme",
                Status = FinanceAllocationStatuses.Active,
                Version = 1,
                CreatedBy = Actor,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            await ExecuteAsync(
                $"UPDATE finance.OpenItems SET OutstandingAmountText = '{remaining}', Version = Version + 1"
                + (itemStatus is { } status ? $", Status = {status}" : string.Empty) + $" WHERE Id = '{itemId}'");
            return receiptId;
        }

        /// <summary>A receipt of which <paramref name="allocated"/> is allocated to the item, closing the item's whole rest.</summary>
        public Task<Guid> PartlyAllocateAsync(Account account, Guid itemId, string receipt, string allocated, int? cashApproval) =>
            AllocateAsync(account, itemId, allocated, remaining: "0", cashApproval, FinanceOpenItemStatuses.Closed, receipt);

        /// <summary>FNS-D207: a second person approves the Pending cash receipt (one version step, as the decision saves it).</summary>
        public Task ApproveAsync(Guid receiptId) => ExecuteAsync(
            "UPDATE finance.ReceiptDrafts SET ApprovalStatus = 2, ApprovedBy = N'SENTETIK-cash-cover-checker', "
            + $"ApprovedAtUtc = SYSDATETIMEOFFSET(), Version = Version + 1 WHERE Id = '{receiptId}' AND ApprovalStatus = 1");

        /// <summary>An approved FIN-T06 reversal of the receipt, with its generated reversal source.</summary>
        public async Task ReverseAsync(Account account, Guid receiptId)
        {
            await using var db = Context(account.CompanyId);
            var reversalSourceId = Guid.NewGuid();
            db.ReceiptDrafts.Add(Draft(account, reversalSourceId, "1000", null));
            db.ReversalProposals.Add(new ReversalProposalRow
            {
                Id = Guid.NewGuid(),
                CompanyId = account.CompanyId,
                OriginalSourceId = receiptId,
                OccurredOn = AsOf,
                Reason = "SENTETIK ters kayıt",
                Status = ReversalProposalStatuses.Approved,
                ProposedBy = "SENTETIK-maker",
                ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "SENTETIK-checker",
                DecidedAtUtc = DateTimeOffset.UtcNow,
                ReversalSourceId = reversalSourceId,
                Version = 2,
            });
            await db.SaveChangesAsync();
        }

        public async Task<(long MoneyEvents, long OpenItems, long Allocations, long Commands, long Audit)> PersistentCountsAsync() => (
            await ScalarAsync("SELECT COUNT_BIG(*) FROM finance.MoneyEvents"),
            await ScalarAsync("SELECT COUNT_BIG(*) FROM finance.OpenItems"),
            await ScalarAsync("SELECT COUNT_BIG(*) FROM finance.Allocations"),
            await ScalarAsync("SELECT COUNT_BIG(*) FROM finance.Commands"),
            await ScalarAsync("SELECT COUNT_BIG(*) FROM audit.AuditEvents"));

        private static ReceiptDraftRow Draft(Account account, Guid id, string amount, int? cashApproval) => new()
        {
            Id = id,
            CompanyId = account.CompanyId,
            Version = 2,
            PartyId = account.PartyId,
            CompanyAccountId = account.AccountId,
            TreasuryAccountId = Guid.NewGuid(),
            CurrencyId = Try,
            AmountText = amount,
            ProfileId = Guid.NewGuid().ToString("D"),
            ProfileVersion = "1",
            OccurredOn = AsOf.AddDays(-1),
            ValueOn = AsOf.AddDays(-1),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            CreatedBy = Actor,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedBy = Actor,
            Stage = ReceiptStages.Recorded,
            RecordedAtUtc = DateTimeOffset.UtcNow,
            RecordedBy = Actor,
            TreasuryKind = cashApproval is null ? TreasuryKinds.Bank : TreasuryKinds.Cash,
            ApprovalStatus = cashApproval,
        };

        private async Task<Guid> BatchAsync(FinanceDbContext db, Guid companyId)
        {
            if (batches.TryGetValue(companyId, out var existing))
            {
                return existing;
            }

            var id = Guid.NewGuid();
            db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
            {
                Id = id,
                CompanyId = companyId,
                SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceVersion = "1",
                SourceChecksum = new string('a', 64),
                IdempotencyKeyHash = new string('b', 64),
                PayloadHash = new string('c', 64),
                ActorId = Actor,
                ResultJson = "{}",
                CorrelationId = $"SENTETIK-batch-{id:N}",
                AdmittedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            batches[companyId] = id;
            return id;
        }

        private FinanceDbContext Context(Guid companyId)
        {
            var company = new CompanyContext();
            company.Set(companyId);
            return Context(company);
        }

        private FinanceDbContext Context(ICompanyContext company) => new(
            new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .Options,
            company);

        private async Task ExecuteAsync(string sql)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        private async Task<long> ScalarAsync(string sql)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}

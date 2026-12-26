using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-078: three 1,000 bank receipts are taken back: one without a voucher, one with an open draft, one already posted. The receipts
    /// themselves are never held; each taking back is one waiting row that names the state of the receipt's own voucher, makes no
    /// voucher, survives a second delivery and a mapping activation, and is not shown to another company.
    /// </summary>
    [SqlServerFact]
    public async Task A_bank_receipt_taken_back_waits_in_sight_with_the_state_of_its_own_voucher()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        Guid none = Guid.NewGuid(), draft = Guid.NewGuid(), posted = Guid.NewGuid();
        foreach (var receipt in new[] { none, draft, posted })
        {
            await DeliverMovementAsync(run, "receipt", "Bank", MovementBank, "1000.00", source: receipt);
        }

        Assert.Equal(new Counts(0, 0, 0, 0), await run.CountsAsync(CompanyA));

        Guid preparer = Guid.NewGuid(), checker = Guid.NewGuid(), period = Guid.NewGuid();
        await LedgerAsync(run, async posting =>
        {
            await posting.ProposePeriodAsync(period, new(2026, 11, 1), new(2026, 11, 30), preparer, LedgerMetadata(preparer));
            await posting.ApprovePeriodAsync(period, 1, checker, LedgerMetadata(checker));
            return true;
        });
        await PrepareReceiptVoucherAsync(run, draft, preparer);
        var postedDraft = await PrepareReceiptVoucherAsync(run, posted, preparer);
        var journal = (await LedgerAsync(run, posting => posting.ApproveAndPostNormalDraftAsync(
            postedDraft, 1, period, checker, _ => Task.CompletedTask, LedgerMetadata(checker)))).PostedJournalId!.Value;

        var reversals = new Dictionary<Guid, Guid> { [none] = Guid.NewGuid(), [draft] = Guid.NewGuid(), [posted] = Guid.NewGuid() };
        foreach (var (receipt, reversal) in reversals)
        {
            await DeliverMovementAsync(run, "receipt", "Bank", MovementBank, "1000.00", source: reversal, reversed: true, reverses: receipt);
            await DeliverMovementAsync(run, "receipt", "Bank", MovementBank, "1000.00", source: reversal, reversed: true, reverses: receipt);
        }

        await ActivateMovementMappingAsync(run);

        await AssertStatesAsync(AccountingOriginalVoucherStatesV1.Posted);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE Status = 1"));
        Assert.Empty(await Waiting(run, CompanyB));

        // The accountant's own reversal of the posted voucher is told apart, so nobody is asked to reverse it twice.
        await LedgerAsync(run, posting => posting.ReverseAsync("SENTETIK-receipt-reversal", "1", journal, Guid.NewGuid(),
            new(new(2026, 11, 9), new(2026, 11, 9), null, LedgerAt), period, LedgerMetadata(checker)));
        await AssertStatesAsync(AccountingOriginalVoucherStatesV1.Reversed);

        async Task AssertStatesAsync(string postedState)
        {
            var rows = await Waiting(run, CompanyA);
            Assert.Equal(3, rows.Count);
            Assert.All(rows, row => Assert.Equal((AccountingSourceDocumentKindsV1.PartyBankReceipt, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending),
                (row.DocumentKind, row.ReasonCode)));
            Assert.Equal((AccountingOriginalVoucherStatesV1.None, AccountingOriginalVoucherStatesV1.Draft, postedState),
                (State(rows, none), State(rows, draft), State(rows, posted)));
        }

        string? State(IReadOnlyList<AccountingWaitingSourceDocumentViewV1> rows, Guid receipt) =>
            rows.Single(row => row.InvoiceId == reversals[receipt]).OriginalVoucher;
    }

    private static readonly DateTimeOffset LedgerAt = new(2026, 11, 8, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The 1,000 voucher a person prepares from the bank receipt itself, on the public draft path.</summary>
    private static async Task<Guid> PrepareReceiptVoucherAsync(Run run, Guid receipt, Guid preparer)
    {
        var accounts = Enumerable.Range(1, 2).Select(_ => new AccountRef(CompanyA, Guid.NewGuid())).ToArray();
        var approver = Guid.NewGuid();
        var mirror = new AccountPlanMirrorV1(CompanyA, "SENTETIK-receipt-plan", new string('a', 64), approver, LedgerAt,
            accounts.Select((account, index) => new AccountPlanMirrorRowV1(account, "SENTETIK-" + index, "SENTETIK account")).ToArray());
        var rule = new NormalJournalPostingRuleV1(mirror, "finance.bank-receipt", "1", approver, LedgerAt,
            [new("bank", PostingSide.Debit, accounts[0]), new("party", PostingSide.Credit, accounts[1])]);
        var id = Guid.NewGuid();
        var request = new PostingRequest("accounting.public-normal-journal.v1", id.ToString("D"), id, new(CompanyA, receipt, rule.PostingPurpose),
            rule.Version, SettingsCurrencyIdentitiesV1.TurkishLira, new(new(2026, 11, 8), new(2026, 11, 8), null, LedgerAt),
            [new("bank", accounts[0], PostingSide.Debit, 1000m), new("party", accounts[1], PostingSide.Credit, 1000m)]);
        var draft = NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, preparer, mirror, rule).Draft!;
        await LedgerAsync(run, async posting =>
        {
            await posting.CreateNormalDraftAsync(draft, _ => Task.CompletedTask, LedgerMetadata(preparer));
            return true;
        });
        return id;
    }

    private static async Task<T> LedgerAsync<T>(Run run, Func<AccountingStore, Task<T>> act)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var audit = new AuditEventCollector();
        await using var db = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        return await act(new AccountingStore(db, company, audit, TimeProvider.System,
            new AccountingAmountScaleVerifier(new AccountingSqlServerRelationalAcceptanceTests.SyntheticMoneyProfiles(CompanyA)), generalManagerLimits: SyntheticJournalGeneralManagerLimit.Limits(), generalManagerCurrencies: SyntheticJournalGeneralManagerLimit.Currencies()));
    }

    private static AccountingCommandMetadata LedgerMetadata(Guid actor) => new(actor.ToString("D"), "SENTETIK-accounting", [],
        "SENTETIK-receipt", null, Guid.NewGuid().ToString("D"), SourceChannels.Integration);
}

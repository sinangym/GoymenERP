using System.Globalization;
using System.Reflection;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// AG-078: a 1,000 cash-to-bank transfer is received from its event, has no rule while the accounts are not mapped, and then gets the
    /// exact accounts of the active mapping. A person prepares the voucher and another one approves it; the event again or a second draft
    /// makes no second journal. A 250.25 bank fee names no department and no VAT (FNS-D149), so it waits with every account mapped. The Finance reads are synthetic seams.
    /// </summary>
    [SqlServerFact]
    public async Task A_transfer_posts_one_journal_from_the_active_mapping_while_an_expense_payment_waits_for_its_department()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var user = new MovementPerson(Guid.NewGuid());
        Guid checker = Guid.NewGuid(), period = Guid.NewGuid(), item = Guid.NewGuid();
        var tl = SettingsCurrencyIdentitiesV1.TurkishLira;
        var profile = new ProfileReference("SENTETIK-profile", "1");
        var day = new DateOnly(2026, 11, 8);
        var fee = new ExpensePaymentView(Guid.NewGuid(), CompanyA, ExpensePaymentStatus.Recorded,
            new(ExpensePaymentSourceKind.Bank, MovementBank, item, new("250.25", tl), profile, day, null, null, "SENTETIK fee"),
            "SENTETIK-maker", LedgerAt, "SENTETIK-checker", LedgerAt, "SENTETIK-recorder", LedgerAt, true, "3");
        var transfer = new CashTransferView(Guid.NewGuid(), CompanyA,
            new(CashTransferKind.SameCurrency, CashTransferAccountKind.Cash, MovementCash, new("1000.00", tl), profile,
                CashTransferAccountKind.Bank, MovementBank, new("1000.00", tl), profile, null, day, null, null, "SENTETIK transfer"),
            Guid.NewGuid().ToString("D"), LedgerAt, true, "1");

        await AcceptAsync();
        Assert.Null(await SourceAsync(fee.Id));
        Assert.Null(await SourceAsync(transfer.Id));

        await ActivateMovementMappingAsync(run,
            new { purpose = "treasury", mappingKey = "cash", accountId = Export601, treasuryAccountId = MovementCash },
            new { purpose = "treasury", mappingKey = "bank", accountId = VatInput191, treasuryAccountId = MovementBank },
            new { purpose = "expense-item", mappingKey = "expense", accountId = Expense770, expenseItemId = item });
        await LedgerAsync(run, async posting =>
        {
            await posting.ProposePeriodAsync(period, new(2026, 11, 1), new(2026, 11, 30), user.Id, LedgerMetadata(user.Id));
            await posting.ApprovePeriodAsync(period, 1, checker, LedgerMetadata(checker));
            return true;
        });

        Assert.Null(await SourceAsync(fee.Id));
        await PostAsync(transfer.Id, "finance.cash-transfer", "1000.00");
        await AcceptAsync();
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceJournalSources"));

        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => PostAsync(transfer.Id, "finance.cash-transfer", "1000.00"));
        Assert.Equal(NormalJournalDraftStoreCodesV1.PostingConflict, refused.Code);

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE AccountId = @a", ("@a", Expense770)));
        Assert.Equal(-1000m, await NetAsync(Export601));
        Assert.Equal(1000m, await NetAsync(VatInput191));

        async Task AcceptAsync()
        {
            foreach (var (kind, source, payload) in new (string, Guid, Func<Guid, object>)[]
            {
                (NormalJournalSourceKindsV1.RecordedExpensePayment, fee.Id, id => new FinanceExpensePaymentRecordedV1(id, fee)),
                (NormalJournalSourceKindsV1.RecordedCashTransfer, transfer.Id, id => new FinanceCashTransferRecordedV1(id, transfer)),
            })
            {
                var id = new Guid([.. source.ToByteArray().Select(value => (byte)~value)]);
                await WithSourcesAsync(async (store, _) =>
                {
                    await store.AcceptAsync(new(FinanceJournalSourceInboxV1.SourceName, id, CompanyA, kind, 1,
                        JsonSerializer.Serialize(payload(id), FinanceJson.CreateOptions()), LedgerAt, "SENTETIK-prepared", null), default);
                    return true;
                });
            }
        }

        Task<NormalJournalDraftServerSourceV1?> SourceAsync(Guid source) => WithSourcesAsync((_, provider) => provider.ResolveAsync(CompanyA, source));

        async Task PostAsync(Guid source, string purpose, string amount)
        {
            var actual = Assert.IsType<NormalJournalDraftServerSourceV1>(await SourceAsync(source));
            Assert.Equal((purpose, amount, tl), (actual.Rule.PostingPurpose, actual.ExactSourceAmount, actual.CurrencyId));
            var id = Guid.NewGuid();
            var request = new PostingRequest("accounting.public-normal-journal.v1", id.ToString("D"), id, new(CompanyA, source, purpose),
                actual.Rule.Version, tl, new(day, day, null, LedgerAt), actual.Rule.Mappings.Select(line =>
                    new ProposedLine(line.MappingKey, line.Account, line.Side, decimal.Parse(amount, CultureInfo.InvariantCulture))).ToArray());
            var draft = NormalJournalDraftV1.Prepare(JournalKind.Original, request, 1, user.Id, actual.Rule.Mirror, actual.Rule).Draft!;
            await LedgerAsync(run, async posting =>
            {
                await posting.CreateNormalDraftAsync(draft, _ => Task.CompletedTask, LedgerMetadata(user.Id));
                return true;
            });
            await LedgerAsync(run, posting => posting.ApproveAndPostNormalDraftAsync(id, 1, period, checker, _ => Task.CompletedTask, LedgerMetadata(checker)));
        }

        async Task<T> WithSourcesAsync<T>(Func<FinanceJournalSourceStoreV1, INormalJournalDraftServerSourceProviderV1, Task<T>> act)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
            company.Set(CompanyA);
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK-prepared", null, SourceChannels.Web, null, null);
            var db = scope.ServiceProvider.GetRequiredService<AccountingDbContext>();
            var packages = new ApprovedNormalJournalSourceBindingCatalogV1([]);
            var noPackage = new NoPackageKind();
            var expenses = OwnerRead.Create<IExpensePaymentService>(new ReadResult<ExpensePaymentView>(ReadOutcome.Found, fee));
            var transfers = OwnerRead.Create<ICashTransferService>(new ReadResult<CashTransferView>(ReadOutcome.Found, transfer));
            var rules = new FinanceNormalJournalRuleResolverV1(db, packages, noPackage,
                scope.ServiceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>(), OwnerRead.Create<IManualReceiptService>(null),
                expenses, transfers, company, user, correlation);
            var provider = new FinanceFinancialMovementNormalJournalSourceProviderV1(rules, null!, expenses, transfers, rules,
                new AllowedFinanceReads(), company, user, correlation);
            return await act(new(db, company, rules, rules, scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(), TimeProvider.System), provider);
        }

        Task<decimal> NetAsync(Guid account) => run.ScalarAsync<decimal>("SELECT SUM(Debit - Credit) "
            + "FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a", ("@c", CompanyA), ("@a", account));
    }

    /// <summary>Answers only the authorized detail read of one Finance owner; every other call fails the test.</summary>
    public class OwnerRead : DispatchProxy
    {
        private object? answer;

        public static T Create<T>(object? answer) where T : class
        {
            var proxy = Create<T, OwnerRead>();
            ((OwnerRead)(object)proxy).answer = answer;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "DetailAuthorizedAsync" && answer is not null
                ? typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(answer.GetType()).Invoke(null, [answer])
                : throw new NotSupportedException(targetMethod?.Name);
    }

    private sealed class NoPackageKind : IApprovedNormalJournalSourceKindCatalogV1
    {
        public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class AllowedFinanceReads : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken cancellationToken) =>
            Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class MovementPerson(Guid id) : ICurrentUser
    {
        public Guid Id => id;
        public bool IsAuthenticated => true;
        public string UserId => id.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
    }
}

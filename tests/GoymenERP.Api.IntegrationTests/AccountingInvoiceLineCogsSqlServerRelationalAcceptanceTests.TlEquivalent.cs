using System.Reflection;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>kural at the two writers of a journal that do not go through the posting store. Every value is SENTETIK.</summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_correction_of_a_foreign_cost_journal_without_a_rate_is_refused_and_writes_nothing()
    {
        // FNS-D265: this fact proves what the approval does after the General Manager's decision (the later step 52697).
        using var fnsD265GeneralManager = AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
        await using var run = await Run.Start(); var source = run.Source.Facts; var period = await run.Period();
        var original = await run.PostComponent(source, period);
        // The posting store refuses such a journal today; the row is an old one.
        await run.Execute($"UPDATE accounting.Journals SET CurrencyId = '{SettingsCurrencyIdentitiesV1.UnitedStatesDollar:D}' WHERE Id = '{original:D}'");
        await using var scope = run.Open();
        var prepared = await scope.Store.PrepareAsync(source, Request(source, period), Maker, Fence, Metadata(Maker));
        Assert.Equal(AccountingStoreCodes.TlEquivalentMissing, (await Assert.ThrowsAsync<AccountingStoreException>(() =>
            scope.Store.ApproveAsync(source, prepared.ProposalId, 1, Checker, Fence, Metadata(Checker, true)))).Code);
        Assert.Equal((1, 0), (await run.Count("accounting.Journals"), await run.Count("accounting.InvoiceLineCogsRevisions")));

        // The cancellation writer reads its currency from evidence that is TL already, so it is asked directly.
        await using var other = run.Open(); var costs = Costs(other, new CostReader(source));
        var journal = await other.Db.Journals.AsNoTracking().SingleAsync(row => row.Id == original);
        var lines = await other.Db.JournalLines.AsNoTracking().Where(row => row.JournalId == original).OrderBy(row => row.LineNumber).ToListAsync();
        Journal Of(Guid currency) => Journal.Restore(Guid.NewGuid(), (JournalKind)journal.Kind, new(journal.CompanyId, journal.SourceId, journal.PostingPurpose), journal.PostingRuleVersion,
            currency, new(journal.TransactionDate, journal.AccountingDate, journal.ValueDate, journal.RecordedAtUtc),
            lines.Select(line => new JournalLine(new(line.CompanyId, line.AccountId), line.Debit, line.Credit)), journal.LinkedJournalId);
        var write = typeof(AccountingInventoryCostStoreV1).GetMethod("AddCancellationJournal", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var refused = Assert.IsType<AccountingStoreException>(Assert.Throws<TargetInvocationException>(() =>
            write.Invoke(costs, [Of(SettingsCurrencyIdentitiesV1.UnitedStatesDollar), period, Metadata(Checker)])).InnerException);
        Assert.Equal((AccountingStoreCodes.TlEquivalentMissing, false), (refused.Code, other.Db.ChangeTracker.HasChanges()));
        write.Invoke(costs, [Of(Currency), period, Metadata(Checker)]);
        Assert.True(other.Db.ChangeTracker.HasChanges());
    }
}

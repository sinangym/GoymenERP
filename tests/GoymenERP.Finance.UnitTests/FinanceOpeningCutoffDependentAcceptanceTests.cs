using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// YOL-D259: the opening lane's read of the admitted invoices a cut-off date would judge — admitted Sales and Purchasing
/// invoices with an open item that is not cancelled, their stored document date range (an undated one counted but not in the
/// range), and Known = false on any failure. SENTETIK rows only.
/// </summary>
public sealed class FinanceOpeningCutoffDependentAcceptanceTests
{
    private static readonly Guid Company = Guid.Parse("c0d25900-0000-4000-8000-000000000001");

    [Fact]
    public async Task Admitted_live_invoices_are_counted_with_the_range_of_their_stored_document_dates()
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        Admit(db, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, new DateOnly(2027, 1, 5), installments: 2);
        Admit(db, FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment, new DateOnly(2026, 12, 20));
        Admit(db, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, null);
        // Cancelled, and an opening item: not an admission a cut-off judges.
        Admit(db, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, new DateOnly(2026, 1, 1),
            status: FinanceOpenItemStatuses.Cancelled);
        Admit(db, FinanceOpenItemSourceKinds.OpeningReceivableInvoice, new DateOnly(2025, 1, 1));
        await db.SaveChangesAsync();

        var answer = await new FinanceOpeningCutoffDependentAcceptanceReadPort(db, company).ReadAsync(Company, null);

        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 3, new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 5)), answer);
    }

    [Fact]
    public async Task A_new_cutoff_counts_every_other_dated_record_on_or_before_it_and_no_opening_row()
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var cutoff = new DateOnly(2026, 12, 31);
        var port = new FinanceOpeningCutoffDependentAcceptanceReadPort(db, company);
        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 0, null, null), await port.ReadAsync(Company, cutoff));

        // An opening item is not counted; a customer-return item of the same day is; the official invoice stays in its own count.
        Item(db, FinanceOpenItemSourceKinds.OpeningReceivableInvoice, new DateOnly(2026, 11, 1), ledgerOn: new DateOnly(2026, 11, 30));
        Item(db, "SENTETIK.other.v1", new DateOnly(2026, 12, 12));
        Item(db, "SENTETIK.other.v1", new DateOnly(2027, 1, 1));
        Admit(db, FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, new DateOnly(2026, 12, 20));
        // Dated by the business day it was saved: 31 December 23:59 and 1 January 00:00 in Istanbul.
        Reversal(db, new DateTimeOffset(2026, 12, 31, 20, 59, 0, TimeSpan.Zero));
        Reversal(db, new DateTimeOffset(2026, 12, 31, 21, 0, 0, TimeSpan.Zero));
        await db.SaveChangesAsync();

        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 1, new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 20),
            2, new DateOnly(2026, 12, 12), LatestRecordOn: new DateOnly(2026, 12, 31)), await port.ReadAsync(Company, cutoff));
        Assert.Equal(0, (await port.ReadAsync(Company, new DateOnly(2026, 12, 11))).DatedRecords);
        Assert.Equal(0, (await port.ReadAsync(Company, null)).DatedRecords);
    }

    [Fact]
    public void Every_dated_row_type_names_a_stored_day_the_read_can_compare()
    {
        foreach (var (type, rule) in FinanceOpeningCutoffCatalog.Rules)
        {
            if (rule.Class != FinanceOpeningCutoffCatalog.RowClass.Dated) continue;
            Assert.True(typeof(IFinanceTenantRow).IsAssignableFrom(type), type.Name);
            var dates = rule.Today ? [rule.SavedAt!] : rule.Dates;
            Assert.NotEmpty(dates);
            Assert.All(dates, date =>
            {
                var property = type.GetProperty(date)!.PropertyType;
                Assert.Contains(Nullable.GetUnderlyingType(property) ?? property, new[] { typeof(DateOnly), typeof(DateTimeOffset) });
            });
        }
    }

    [Fact]
    public async Task Another_company_or_a_failed_read_is_not_known()
    {
        var company = new CompanyContext(); company.Set(Company);
        var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var port = new FinanceOpeningCutoffDependentAcceptanceReadPort(db, company);
        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(false, 0, null, null), await port.ReadAsync(Guid.NewGuid(), null));
        Assert.False((await port.ReadAsync(Guid.Empty, null)).Known);
        await db.DisposeAsync();
        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(false, 0, null, null), await port.ReadAsync(Company, new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public void The_finance_registration_provides_the_dependent_acceptance_port()
    {
        var services = new ServiceCollection();
        services.AddFinanceServices();
        Assert.Equal(typeof(FinanceOpeningCutoffDependentAcceptanceReadPort), Assert.Single(services,
            descriptor => descriptor.ServiceType == typeof(IFinanceOpeningCutoffDependentAcceptanceReadPortV1)).ImplementationType);
    }

    private static void Admit(FinanceDbContext db, string sourceKind, DateOnly? documentDate, int installments = 1,
        int status = FinanceOpenItemStatuses.Open)
    {
        var receipt = Guid.NewGuid();
        var invoice = Guid.NewGuid();
        db.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
        {
            Id = receipt, CompanyId = Company, SourceKind = sourceKind, SourceVersion = "1", SourceChecksum = new string('a', 64),
            IdempotencyKeyHash = new string('b', 64), PayloadHash = new string('c', 64), ActorId = "SENTETIK", ResultJson = "{}",
            CorrelationId = "SENTETIK", AdmittedAtUtc = DateTimeOffset.UnixEpoch, DocumentDate = documentDate,
        });
        for (var index = 0; index < installments; index++)
            db.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceKind = sourceKind, SourceId = invoice, SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = receipt, SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
                Direction = FinanceOpenItemDirectionCodes.Receivable, PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
                CurrencyId = Guid.NewGuid(), OriginalAmountText = "10.00", OutstandingAmountText = "10.00", Status = status, Version = 1,
            });
    }

    private static void Item(FinanceDbContext db, string sourceKind, DateOnly economicDate, DateOnly? ledgerOn = null) =>
        db.OpenItems.Add(new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, SourceKind = sourceKind, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
            SourceVersion = "1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
            Direction = FinanceOpenItemDirectionCodes.Receivable, PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
            CurrencyId = Guid.NewGuid(), OriginalAmountText = "10.00", OutstandingAmountText = "10.00",
            Status = FinanceOpenItemStatuses.Open, Version = 1, EconomicDate = economicDate, LedgerOn = ledgerOn, OpeningCutoffOn = ledgerOn,
        });

    private static void Reversal(FinanceDbContext db, DateTimeOffset recordedAtUtc) =>
        db.Set<FinancePeriodCarryReversalRow>().Add(new FinancePeriodCarryReversalRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, ClosureId = Guid.NewGuid(), VoucherId = Guid.NewGuid(), RecordedBy = Guid.NewGuid(),
            RecordedAtUtc = recordedAtUtc, Reason = "SENTETIK", SourceHash = new string('a', 64),
        });
}

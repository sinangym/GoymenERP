using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

public sealed class CreditMovementProposalPersistenceV1Tests
{
    [Fact]
    public void Credit_proposal_has_company_source_dedup_and_only_forward_fix_can_remove_received_facts()
    {
        using var db = Context();
        var model = db.GetService<IDesignTimeModel>().Model;
        var row = model.FindEntityType(typeof(CreditMovementProposalRow))!;
        Assert.Equal("accounting", row.GetSchema());
        Assert.Single(row.GetDeclaredQueryFilters());
        Assert.Contains(row.GetIndexes(), index => index.IsUnique && index.Properties.Select(x => x.Name).SequenceEqual(["CompanyId", "MovementId", "IsReversal"]));
        var migration = new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddCreditMovementProposals();
        Assert.Contains("THROW 51971", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
    }
    [Fact]
    public async Task Accepted_credit_source_cannot_be_edited_or_deleted_before_opening_a_database_connection()
    {
        using var db = Context();
        var row = new CreditMovementProposalRow { CompanyId = Company, Id = Guid.NewGuid(), MovementId = Guid.NewGuid(), SourceHash = new string('A', 64),
            SourceJson = "{}", MappingStatus = "MappingMissing", WaitingReasonsJson = "[]", ReceivedAtUtc = DateTimeOffset.UtcNow };
        db.Attach(row); row.SourceJson = "{\"changed\":true}";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear(); db.Attach(row); db.Remove(row);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
    [Theory]
    [InlineData("occurrence")] [InlineData("settled")] [InlineData("funding")]
    [InlineData("debt-id")] [InlineData("debt-version")]
    public async Task Non_cash_source_provider_rejects_carrier_not_proved_by_actual_finance_owner_before_mapping(string fault)
    {
        var source = CreditMovementProposalV1Tests.NonCash(fault.StartsWith("debt-", StringComparison.Ordinal) ? "NonCashRepayment" : "NonCashCompensation",
            "CompanyDirectDebit") with { CompanyId = Company };
        var actual = source.NonCashActual!;
        actual = fault switch
        {
            "occurrence" => actual with { OccurrenceReference = "SENTETIK other occurrence" },
            "settled" => actual with { PrincipalSettledAtCompensation = "40" },
            "funding" => actual with { Funding = "BankOwnFunds" },
            "debt-id" => actual with { OriginalDebt = actual.OriginalDebt! with { CompensationMovementId = Guid.NewGuid() } },
            _ => actual with { OriginalDebt = actual.OriginalDebt! with { ExpectedCompensationVersion = "3" } }
        };
        var company = new CompanyContext(); company.Set(Company);
        await using var db = ProviderContext(company); await SeedSource(db, source);
        var movements = new ActualMovement(source, actual); var mappings = new MissingBindings();
        var provider = new CreditMovementNormalJournalSourceProviderV1(db, company, new ReadUser(), new ReadCorrelation(),
            movements, mappings, new ReadPermission());
        Assert.Null(await provider.ResolveAsync(Company, source.EventId));
        Assert.Equal(1, movements.Reads); Assert.Equal(0, mappings.Reads);
    }
    [Fact]
    public async Task Genuine_non_cash_source_without_approved_mapping_stays_unavailable_for_journal_without_any_effect()
    {
        var source = CreditMovementProposalV1Tests.NonCash() with { CompanyId = Company };
        var company = new CompanyContext(); company.Set(Company);
        await using var db = ProviderContext(company); await SeedSource(db, source);
        var movements = new ActualMovement(source, source.NonCashActual!); var mappings = new MissingBindings();
        var provider = new CreditMovementNormalJournalSourceProviderV1(db, company, new ReadUser(), new ReadCorrelation(),
            movements, mappings, new ReadPermission());
        Assert.Null(await provider.ResolveAsync(Company, source.EventId));
        Assert.Equal(1, movements.Reads); Assert.Equal(1, mappings.Reads);
        Assert.Equal(NormalJournalSourceKindsV1.RecordedCreditMovement, mappings.SourceKind);
        Assert.Single(await db.CreditMovementProposals.AsNoTracking().ToListAsync()); Assert.False(db.ChangeTracker.HasChanges());
    }
    private static AccountingDbContext ProviderContext(CompanyContext company) => new(
        new DbContextOptionsBuilder<AccountingDbContext>().UseInMemoryDatabase("SENTETIK-credit-source-" + Guid.NewGuid()).Options, company);
    private static async Task SeedSource(AccountingDbContext db, CreditMovementSourceV1 source)
    {
        var json = JsonSerializer.Serialize(source, FinanceJson.CreateOptions());
        db.CreditMovementProposals.Add(new CreditMovementProposalRow { Id = source.EventId, CompanyId = Company,
            MovementId = source.MovementId, SourceJson = json, SourceHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json))),
            MappingStatus = "MappingMissing", WaitingReasonsJson = "[]", ReceivedAtUtc = DateTimeOffset.UnixEpoch });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    }
    // Controlled public Finance owner read only. No native command, SQL or real mapping acceptance is claimed.
    private sealed class ActualMovement(CreditMovementSourceV1 source, CreditMovementSourceNonCashActualV1 actual) : IFinanceCreditMovementServiceV1
    {
        public int Reads;
        public Task<ReadResult<CreditMovementPageV1>> ListAsync(FinanceContext context, Guid creditAccountId, CancellationToken cancellationToken)
        {
            Reads++; Assert.Equal(Company, context.CompanyId); Assert.Equal(source.CreditAccountId, creditAccountId);
            var json = JsonSerializer.Serialize(new { source.CreditAccountId, expectedCreditVersion = "1", source.Kind, source.SourceDocument,
                source.TransactionDate, source.AccountingDate, source.Components, source.BankEffect, replacesOpeningMovementId = (Guid?)null,
                expectedOpeningMovementVersion = (string?)null, source.Reason, nonCashActual = actual }, FinanceJson.CreateOptions());
            var request = JsonSerializer.Deserialize<CreditMovementProposeV1>(json, FinanceJson.CreateOptions())!;
            var view = new CreditMovementViewV1(source.MovementId, Company, "2", CreditMovementStatusV1.Approved, request,
                source.CurrencyId, false, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null, null, new(Guid.NewGuid(), 1, 2, "0.01"));
            return Task.FromResult(new ReadResult<CreditMovementPageV1>(ReadOutcome.Found, new(Company, [view])));
        }
        public Task<CreditMovementResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata, CreditMovementProposeV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<CreditMovementResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata, CreditMovementDecisionV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
    private sealed class MissingBindings : IApprovedNormalJournalSourceBindingCatalogV1
    {
        public int Reads; public string? SourceKind;
        public Task<NormalJournalPostingRuleV1?> ResolveAsync(Guid companyId, Guid sourceId, string sourceKind, string sourceVersion,
            string ownerProfileId, string ownerProfileVersion, Guid currencyId, CancellationToken cancellationToken = default)
        { Reads++; SourceKind = sourceKind; return Task.FromResult<NormalJournalPostingRuleV1?>(null); }
    }
    private sealed class ReadPermission : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }
    private sealed class ReadUser : ICurrentUser
    {
        public bool IsAuthenticated => true; public string UserId => "c0712000-0000-4000-8000-000000000002";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
    private sealed class ReadCorrelation : ICorrelationContext
    {
        public bool IsResolved => true; public string CorrelationId => "SENTETIK-credit-source"; public string? CausationId => null;
        public string SourceChannel => SourceChannels.System; public string? ClientIpAddress => null; public string? UserAgent => null;
        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) => throw new NotSupportedException();
    }
    private static readonly Guid Company = Guid.Parse("c0712000-0000-4000-8000-000000000001");
    private static AccountingDbContext Context()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<AccountingDbContext>().UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}

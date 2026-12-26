using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;
using GoymenERP.Modules.Reporting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK test doubles: in-memory Reporting store; owners, authority and audit are fakes.</summary>
internal sealed class ReportingHarness
{
    public static readonly Guid Company = Guid.Parse("c0000000-0000-4000-8000-000000000001");
    public static readonly Guid OtherCompany = Guid.Parse("c0000000-0000-4000-8000-000000000002");
    public static readonly DateTimeOffset Now = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly string name = "reporting-" + Guid.NewGuid().ToString("N");

    public CollectingAudit Audit { get; } = new();
    public FakeStockAging StockAging { get; } = new();
    public FakeRecall Recall { get; } = new();
    public FakeTrialBalance TrialBalance { get; } = new();
    public FakePartyAging PartyAging { get; } = new();
    public FakeIntercompany Intercompany { get; } = new();
    public FakeCustomerReturns CustomerReturns { get; } = new();
    public FakePartyBalances PartyBalances { get; } = new();
    public FakeReadyStock ReadyStock { get; } = new();
    public FakeShipments Shipments { get; } = new();
    public FakeDispatchDifference DispatchDifference { get; } = new();
    public Action? SavingExport { get; set; }
    public Action? SavedExport { get; set; }
    public bool CorrelationResolved { get; init; } = true;
    public ReportingNotConnectedSourcesV1 NotConnected { get; } = new();
    public FakeAuthority? LastAuthority { get; private set; }
    public FixedCompany? LastCompany { get; private set; }
    public FakeUser? LastUser { get; private set; }

    public ReportingServiceV1 Service(Guid actor, params string[] permissions) => Service(actor, Company, new FakeAuthority(permissions));

    public ReportingServiceV1 Service(Guid actor, Guid companyId, IErpAuthorityRevalidationService authority)
    {
        LastAuthority = authority as FakeAuthority;
        if (authority is FakeAuthority fake) fake.ActorId = actor.ToString("D");
        var company = new FixedCompany(companyId);
        var user = new FakeUser(actor, companyId);
        LastCompany = company; LastUser = user;
        return new ReportingServiceV1(Database(company), company, user, authority, StockAging, NotConnected, Recall,
            Intercompany, TrialBalance, PartyAging, CustomerReturns, PartyBalances, ReadyStock, Shipments, DispatchDifference, Audit, new FakeCorrelation(CorrelationResolved), new FixedTime());
    }

    public ReportingDbContext Database(ICompanyContext? company = null) => new(
        new DbContextOptionsBuilder<ReportingDbContext>().UseInMemoryDatabase(name)
            .AddInterceptors(new ExportSaveObserver(() => SavingExport?.Invoke(), () => SavedExport?.Invoke())).Options, company ?? new FixedCompany(Company));
}

// These callbacks observe the real EF save boundary; the unit store does not prove SQL rollback.
internal sealed class ExportSaveObserver(Action saving, Action saved) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<ReportingExportRow>().Any(x => x.State == EntityState.Added)) saving();
        return ValueTask.FromResult(result);
    }
    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<ReportingExportRow>().Any()) saved();
        return ValueTask.FromResult(result);
    }
}

internal sealed class FixedCompany(Guid companyId) : ICompanyContext
{
    public bool IsResolved => true;
    public Guid CompanyId { get; private set; } = companyId;
    public void Set(Guid value) => CompanyId = value;
}

internal sealed class FakeUser(Guid userId, Guid companyId) : ICurrentUser
{
    public bool Authenticated = true, Access = true;
    public string ActorId = userId.ToString("D");
    public bool IsAuthenticated => Authenticated;
    public string? UserId => ActorId;
    public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { companyId };
    public bool CanAccessCompany(Guid value) => Access && AllowedCompanyIds.Contains(value);
}

/// <summary>Grants exactly the listed permissions company-wide; <see cref="RevokeAfter"/> takes everything away after N measurements.</summary>
internal sealed class FakeAuthority(params string[] granted) : IErpAuthorityRevalidationService
{
    private readonly HashSet<string> permissions = new(granted, StringComparer.Ordinal);
    public int Calls { get; private set; }
    public List<string> AskedPermissions { get; } = [];
    public void Revoke(string permission) => permissions.Remove(permission);
    public int? RevokeAfter { get; set; }
    public string ActorId = string.Empty;
    public int BatchCalls;
    public Action<string>? BeforeSingle;
    public Action<IReadOnlyCollection<string>>? BeforeBatch;
    public Func<AuthorityRevalidationBatch?, AuthorityRevalidationBatch?>? TransformBatch;

    // An explicit synthetic coherent image: read all current grants together, never call the single-read method.
    public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> required,
        Guid companyId, CancellationToken cancellationToken = default)
    {
        BatchCalls++;
        BeforeBatch?.Invoke(required);
        Calls += required.Count; AskedPermissions.AddRange(required);
        var scopes = required.ToDictionary(permission => permission, permission =>
            permissions.Contains(permission) && !(RevokeAfter is { } limit && Calls > limit)
                ? new PermissionScope(true, true, new HashSet<string>(["ROLE-TEST"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied, StringComparer.Ordinal);
        AuthorityRevalidationBatch? image = new(companyId, ActorId,
            new AuthorizationSnapshot("SENTETIK-batch", new HashSet<Guid> { companyId }, scopes));
        return Task.FromResult(TransformBatch is null ? image : TransformBatch(image));
    }

    public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
    {
        BeforeSingle?.Invoke(permission);
        Calls++; AskedPermissions.Add(permission);
        if (RevokeAfter is { } limit && Calls > limit) return Task.FromResult(PermissionScope.Denied);
        return Task.FromResult(permissions.Contains(permission)
            ? new PermissionScope(true, true, new HashSet<string>(["ROLE-TEST"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(),
                new HashSet<Guid>())
            : PermissionScope.Denied);
    }
}

internal sealed class CollectingAudit : IAuditEventCollector
{
    public List<AuditEventDraft> Events { get; } = [];
    public void Enqueue(AuditEventDraft auditEvent) => Events.Add(auditEvent);
}

internal sealed class FakeCorrelation(bool resolved = true) : ICorrelationContext
{
    public bool IsResolved => resolved;
    public string CorrelationId => "corr-test";
    public string? CausationId => "cause-test";
    public string SourceChannel => "api";
    public string? ClientIpAddress => null;
    public string? UserAgent => null;
    public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) { }
}

internal sealed class FixedTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => ReportingHarness.Now;
}

internal sealed class FakeStockAging : IReportingStockAgingSourceV1
{
    public List<Guid> AskedCompanies { get; } = [];
    public Guid? AnswerAs { get; set; }
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<ReportingStockAgingSourceRowV1> Rows { get; } = [];
    public int BaseUnitPositionsNotAged { get; set; }
    public Action? AfterRead { get; set; }

    public Task<ReportingStockAgingSourcePageV1> ReadAsync(Guid companyId, int page, int pageSize, Guid? productId, Guid? locationId,
        CancellationToken cancellationToken = default)
    {
        AskedCompanies.Add(companyId);
        var slice = Rows.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        AfterRead?.Invoke();
        return Task.FromResult(new ReportingStockAgingSourcePageV1(Outcome, AnswerAs ?? companyId, slice, Rows.Count > page * pageSize,
            BaseUnitPositionsNotAged));
    }
}

internal sealed class FakeRecall : IReportingRecallSourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<ReportingRecallSourceRowV1> Rows { get; } = [];

    public Task<ReportingRecallSourceV1> ReadAsync(Guid companyId, Guid labelId, bool forward, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingRecallSourceV1(Outcome, companyId, Rows, false, [new("partyStatus", "Answered")]));
}

internal sealed class FakeTrialBalance : IReportingTrialBalanceSourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public Task<ReportingTrialBalanceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReportingTrialBalanceSourceV1(Outcome, companyId,
            [new(Guid.Parse("a1000000-0000-4000-8000-000000000001"), Guid.Parse("e1000000-0000-4000-8000-000000000001"), "100", "40", "Debit", "60")],
            "sha256:test"));
}

internal sealed class FakePartyAging : IReportingPartyAgingSourceV1
{
    public List<(Guid Company, bool Receivable)> Asked { get; } = [];
    public List<DateOnly> AskedAsOf { get; } = [];
    public bool HistoricalConnected { get; set; } = true;
    public bool WindowFull { get; set; }
    public Action<bool>? AfterRead { get; set; }
    public List<ReportingPartyAgingItemV1> Receivables { get; } = [];
    public List<ReportingPartyAgingItemV1> Payables { get; } = [];

    // These supplied fixture rows represent the requested historical owner image; no production
    // historical reconstruction is claimed by this in-memory Reporting test double.
    public Task<ReportingPartyAgingSourceV1> ReadAsOfAsync(Guid companyId, DateOnly asOf, bool receivable,
        CancellationToken cancellationToken = default)
    {
        AskedAsOf.Add(asOf);
        return HistoricalConnected ? ReadAsync(companyId, receivable, cancellationToken)
            : Task.FromResult(new ReportingPartyAgingSourceV1(ReportingSourceOutcomeV1.NotConnected, companyId, [], false));
    }

    public Task<ReportingPartyAgingSourceV1> ReadAsync(Guid companyId, bool receivable, CancellationToken cancellationToken = default)
    {
        Asked.Add((companyId, receivable));
        AfterRead?.Invoke(receivable);
        return Task.FromResult(new ReportingPartyAgingSourceV1(ReportingSourceOutcomeV1.Found, companyId,
            receivable ? Receivables : Payables, WindowFull));
    }
}

internal sealed class FakeIntercompany : IReportingIntercompanySourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.NotConnected;
    public Action? AfterRead;
    public List<ReportingIntercompanySourceRowV1> Rows { get; } = [];
    public Task<ReportingIntercompanySourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default)
    { AfterRead?.Invoke(); return Task.FromResult(new ReportingIntercompanySourcePageV1(Outcome, companyId, Rows, false)); }
}

internal sealed class FakeCustomerReturns : IReportingCustomerReturnSourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<(Guid Company, DateOnly From, DateOnly To, int Page, int PageSize)> Asked { get; } = [];
    public List<ReportingCustomerReturnSourceRowV1> Rows { get; } = [];
    public bool HasMore { get; set; }
    public Guid? AnswerAs { get; set; }

    public Task<ReportingCustomerReturnSourcePageV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        Asked.Add((companyId, from, to, page, pageSize));
        return Task.FromResult(new ReportingCustomerReturnSourcePageV1(Outcome, AnswerAs ?? companyId, Rows, HasMore));
    }
}

internal sealed class FakePartyBalances : IReportingPartyBalanceSourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<Guid> Asked { get; } = [];
    public List<ReportingPartyBalanceSourceRowV1> Rows { get; } = [];
    public bool WindowFull { get; set; }
    public Guid? AnswerAs { get; set; }
    public Action? AfterRead { get; set; }

    public Task<ReportingPartyBalanceSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        Asked.Add(companyId);
        AfterRead?.Invoke();
        return Task.FromResult(new ReportingPartyBalanceSourceV1(Outcome, AnswerAs ?? companyId, Rows, WindowFull));
    }
}

internal sealed class FakeReadyStock : IReportingReadyStockSourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<Guid> Asked { get; } = [];
    public List<ReportingReadyStockSourceLabelV1> Labels { get; } = [];
    public ReportingReadyStockTotalsV1? Totals { get; set; }
    public List<ReportingReadyStockSourceBaseUnitLabelV1> BaseUnitLabels { get; } = [];
    public List<ReportingReadyStockBaseUnitTotalsV1> BaseUnitTotals { get; set; } = [];
    public ReportingReadyStockTotalsV1? ThirdPartyTotals { get; set; } = new("0", "0", "0", "0", 0, 0, 0, 0, 0, 0);
    public List<ReportingReadyStockBaseUnitTotalsV1> ThirdPartyBaseUnitTotals { get; set; } = [];
    public bool TooManyLabels { get; set; }
    public Guid? AnswerAs { get; set; }

    public Task<ReportingReadyStockSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        Asked.Add(companyId);
        return Task.FromResult(new ReportingReadyStockSourceV1(Outcome, AnswerAs ?? companyId, Labels, Totals, BaseUnitLabels,
            BaseUnitTotals, ThirdPartyTotals, ThirdPartyBaseUnitTotals, TooManyLabels));
    }
}

/// <summary>YOL-D143: the dispatch matrix source — the named units always (SENTETIK ids), the facts as arranged.</summary>
internal sealed class FakeDispatchDifference : IReportingDispatchDifferenceSourceV1
{
    public static readonly Guid Kilogram = Guid.Parse("e5000000-0000-4000-8000-000000000001");
    public static readonly Guid Piece = Guid.Parse("e5000000-0000-4000-8000-000000000002");
    public static readonly Guid Metre = Guid.Parse("e5000000-0000-4000-8000-000000000003");
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<(Guid Company, DateOnly From, DateOnly To)> Asked { get; } = [];
    public List<ReportingDispatchDifferenceUnitV1> Units { get; } =
        [new(Kilogram, "kg", "Kilogram"), new(Piece, "adet", "Piece"), new(Metre, "m", "Metre")];
    public List<ReportingDispatchDifferenceFactV1> Facts { get; } = [];
    public bool TooManyLines { get; set; }
    public Guid? AnswerAs { get; set; }

    public Task<ReportingDispatchDifferenceSourceV1> ReadAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        Asked.Add((companyId, from, to));
        return Task.FromResult(new ReportingDispatchDifferenceSourceV1(Outcome, AnswerAs ?? companyId, Units, Facts, TooManyLines));
    }
}

internal sealed class FakeShipments : IReportingShipmentSourceV1
{
    public ReportingSourceOutcomeV1 Outcome { get; set; } = ReportingSourceOutcomeV1.Found;
    public List<Guid> Asked { get; } = [];
    public List<ReportingShipmentSourceLineV1> Lines { get; } = [];
    public bool TooManyLines { get; set; }
    public Guid? AnswerAs { get; set; }

    public Task<ReportingShipmentSourceV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        Asked.Add(companyId);
        return Task.FromResult(new ReportingShipmentSourceV1(Outcome, AnswerAs ?? companyId, Lines, TooManyLines));
    }
}

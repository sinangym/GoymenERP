using System.Reflection;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed class PurchaseFiscalClassificationSourceHostTests
{
    [Fact]
    public async Task Actual_restored_finalized_invoice_line_and_native_profile_are_the_only_preview_source()
    {
        var f = new Fixture();
        var source = await f.Read();
        Assert.NotNull(source);
        Assert.Equal((TestCompanyIds.CompanyA, f.Invoice.Id, f.Invoice.Lines[0].Id, "3", f.Invoice.Lines[0].UnitId, 10m),
            (source.CompanyId, source.SourceId, source.SourceLineId, source.SourceVersion, source.UnitId, source.SourceQuantity));
        Assert.Equal((f.Settings.Profile.Profile.ProfileId, 7L, 3, f.Invoice.Source.InvoiceDate, "material", "resale"),
            (source.UnitProfileId, source.UnitProfileVersion, source.QuantityScale, source.BusinessDate, source.ItemType, source.CurrentPurpose));
        Assert.Equal((f.Invoice.Lines[0].UnitId, f.Invoice.Source.InvoiceDate), f.Settings.Selection);
        Assert.All(f.Authority.Permissions, permission => Assert.Equal(AccountingPostingAccountMappingPermissionNamesV1.Read, permission));
        Assert.Equal(1, f.Owner.Calls);
        Assert.Equal(1, f.Settings.Calls);
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinancePending, f.Owner.Snapshot!.Restore().Status);
    }

    [Theory]
    [InlineData("inactive")] [InlineData("company")] [InlineData("unit")] [InlineData("profile")]
    [InlineData("version")] [InlineData("scale")] [InlineData("future")] [InlineData("expired")]
    public async Task Missing_or_inapplicable_unit_evidence_is_not_replaced_by_a_default(string fault)
    {
        var f = new Fixture();
        var p = f.Settings.Profile;
        f.Settings.Profile = fault switch
        {
            "inactive" => p with { IsActive = false },
            "company" => p with { CompanyId = TestCompanyIds.CompanyB },
            "unit" => p with { UnitId = Guid.NewGuid() },
            "profile" => p with { Profile = p.Profile with { ProfileId = Guid.Empty } },
            "version" => p with { Profile = p.Profile with { Version = 0 } },
            "scale" => p with { Scale = 29 },
            "future" => p with { EffectiveFrom = f.Invoice.Source.InvoiceDate.AddDays(1) },
            _ => p with { EffectiveThrough = f.Invoice.Source.InvoiceDate.AddDays(-1) },
        };
        Assert.Null(await f.Read());
    }

    [Theory]
    [InlineData("draft")] [InlineData("foreign")] [InlineData("fake-final-status")] [InlineData("missing")]
    public async Task An_invoice_must_have_real_same_company_finalization_history(string fault)
    {
        var f = new Fixture();
        f.Owner.Snapshot = fault switch
        {
            "draft" => PurchaseIncomingInvoiceSnapshot.Capture(Invoice(finalize: false)),
            "foreign" => f.Owner.Snapshot! with { CompanyId = TestCompanyIds.CompanyB },
            "fake-final-status" => f.Owner.Snapshot! with { FinalizedVersion = null },
            _ => null,
        };
        Assert.Null(await f.Host.ReadAsync(TestCompanyIds.CompanyA, f.Owner.Snapshot?.Id ?? f.Invoice.Id,
            f.Owner.Snapshot?.Lines[0].Id ?? f.Invoice.Lines[0].Id));
        Assert.Equal(0, f.Settings.Calls);
    }

    [Theory]
    [InlineData("denied")] [InlineData("scoped")] [InlineData("late-denied")]
    [InlineData("actor-drift")] [InlineData("company-drift")]
    public async Task Fresh_Accounting_read_authority_and_actual_context_are_required(string fault)
    {
        var f = new Fixture();
        if (fault == "denied") f.Authority.Granted = false;
        if (fault == "scoped") f.Authority.CompanyWide = false;
        if (fault == "late-denied") f.Owner.After = () => f.Authority.Granted = false;
        if (fault == "actor-drift") f.Owner.After = () => f.User.Actor = Guid.NewGuid().ToString();
        if (fault == "company-drift") f.Owner.After = () => f.Company.Set(TestCompanyIds.CompanyB);
        Assert.Null(await f.Read());
        Assert.Equal(fault is "denied" or "scoped" ? 0 : 1, f.Owner.Calls);
        Assert.Equal(0, f.Settings.Calls);
    }

    [Fact]
    public async Task Source_or_profile_failures_stay_closed_and_cancellation_is_preserved()
    {
        var f = new Fixture();
        f.Settings.Failure = new SettingsPrerequisiteException("synthetic_missing_profile");
        Assert.Null(await f.Read());
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Host.ReadAsync(TestCompanyIds.CompanyA,
            f.Invoice.Id, f.Invoice.Lines[0].Id, cancel.Token));
    }

    private static PurchaseIncomingInvoice Invoice(bool finalize = true)
    {
        var currency = Guid.NewGuid();
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), TestCompanyIds.CompanyA, Guid.NewGuid(), Guid.NewGuid(),
            currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-FISCAL", Guid.NewGuid(), new(2026, 11, 17)),
            new(100m, 20m, 0m), null,
            [new(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), 10m, "material", "resale", 20m, new(100m, 20m, 0m), null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 17), 120m, null)], "recorder", DateTimeOffset.UtcNow);
        if (finalize)
        {
            invoice.Match(1, [new(invoice.CompanyId, invoice.Lines[0].Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3,
                invoice.SupplierPartyId, invoice.CompanyAccountId, currency, invoice.Lines[0].UnitId, 10m, 100m, null, new(2026, 11, 15))],
                new(Guid.NewGuid(), 1, 0m, 0m), "matcher");
            invoice.Finalize(2, Guid.NewGuid(), "finalizer", DateTimeOffset.UtcNow);
        }
        return invoice;
    }
    private sealed class Fixture
    {
        public PurchaseIncomingInvoice Invoice { get; } = PurchaseFiscalClassificationSourceHostTests.Invoice();
        public AiReportingOtifToolTests.TestCompany Company { get; } = new();
        public AiReportingOtifToolTests.TestUser User { get; } = new();
        public ReadAuthority Authority { get; } = new();
        public IPurchasingIncomingInvoiceStoreV1 Store { get; } = DispatchProxy.Create<IPurchasingIncomingInvoiceStoreV1, InvoiceReaderProxy>();
        public InvoiceReaderProxy Owner => (InvoiceReaderProxy)Store;
        public UnitReader Settings { get; }
        public PurchaseFiscalClassificationSourceV1 Host { get; }
        public Fixture()
        {
            Owner.Snapshot = PurchaseIncomingInvoiceSnapshot.Capture(Invoice);
            Settings = new(new(Invoice.CompanyId, Invoice.Lines[0].UnitId, "kg", "mass", true, new(Guid.NewGuid(), 7),
                3, true, Invoice.Source.InvoiceDate.AddDays(-1), null));
            Host = new(Store, Settings, Company, User, Authority);
        }
        public Task<GoymenERP.Modules.Accounting.Application.Contracts.AccountingFiscalClassificationSourceV1?> Read() =>
            Host.ReadAsync(TestCompanyIds.CompanyA, Invoice.Id, Invoice.Lines[0].Id);
    }
    public class InvoiceReaderProxy : DispatchProxy
    {
        public PurchaseIncomingInvoiceSnapshot? Snapshot { get; set; }
        public int Calls { get; private set; }
        public Action? After { get; set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IPurchasingIncomingInvoiceStoreV1.FindIncomingInvoiceAsync))
                throw new NotSupportedException("Read-only source adapter must never write Purchasing.");
            Calls++;
            After?.Invoke();
            return Task.FromResult(Snapshot);
        }
    }
    private sealed class UnitReader(UnitProfileV1 profile) : ISettingsPrerequisiteProvider
    {
        public UnitProfileV1 Profile { get; set; } = profile;
        public Exception? Failure { get; set; }
        public (Guid Unit, DateOnly Date) Selection { get; private set; }
        public int Calls { get; private set; }
        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unit, DateOnly date, CancellationToken token = default)
        {
            Calls++; Selection = (unit, date);
            if (Failure is { } failure) throw failure;
            return Task.FromResult(Profile);
        }
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currency, string operation, DateOnly date, CancellationToken token = default) => throw new NotSupportedException();
        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurred, DateOnly? value, CancellationToken token = default) => throw new NotSupportedException();
    }
    private sealed class ReadAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted = true, CompanyWide = true;
        public List<string> Permissions { get; } = [];
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid company, CancellationToken token = default)
        {
            Permissions.Add(permission);
            return Task.FromResult(new PermissionScope(Granted, CompanyWide, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}

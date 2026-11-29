using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application.Contracts;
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
    private static readonly Guid ImportProfile = Guid.Parse("b0500000-0000-4000-8000-000000000001");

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

    [Fact]
    public async Task Workspace_enumerates_only_actual_native_invoice_line_identities()
    {
        var f = new Fixture();
        var lines = await f.Host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id);
        var line = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<AccountingFiscalClassificationSourceV1>>(lines));
        Assert.Equal(f.Invoice.Lines[0].Id, line.SourceLineId);
        Assert.Equal(f.Invoice.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), line.SourceVersion);
        Assert.Equal(3, f.Owner.Calls);
    }
    [Fact]
    public async Task Workspace_does_not_turn_unreadable_native_quantity_proof_into_an_empty_success()
    {
        var f = new Fixture();
        f.Settings.Profile = f.Settings.Profile with { IsActive = false };
        Assert.Null(await f.Host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id));
    }

    [Fact]
    public void Finalization_event_freezes_the_actual_import_profile_and_omits_the_bridge_on_legacy_sources()
    {
        var invoice = Invoice();
        var payload = PurchaseIncomingInvoiceFinalizationV1.Event(invoice);
        var proof = Assert.Single(payload.Lines!).QuantityProof;
        Assert.NotNull(proof);
        Assert.Equal((invoice.Lines[0].Id, invoice.Lines[0].ProductId, invoice.Lines[0].UnitId, 10m, ImportProfile, 7L, 3),
            (proof.SourceLineId, proof.ProductId, proof.UnitId, proof.Quantity, proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale));
        var snapshot = PurchaseIncomingInvoiceSnapshot.Capture(invoice);
        var legacy = (snapshot with { Source = snapshot.Source with { ImportProof = snapshot.Source.ImportProof! with { FiscalQuantityProofVersion = null } } }).Restore();
        var json = JsonSerializer.Serialize(PurchaseIncomingInvoiceFinalizationV1.Event(legacy), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("quantityProof", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("inactive")] [InlineData("company")] [InlineData("unit")] [InlineData("profile")]
    [InlineData("version")] [InlineData("changed-version")] [InlineData("scale")] [InlineData("future")] [InlineData("expired")]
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
            "changed-version" => p with { Profile = p.Profile with { Version = p.Profile.Version + 1 } },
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
    public async Task Narrow_manage_authority_can_read_the_native_classification_source_without_mapping_read()
    {
        var f = new Fixture(); f.Authority.OnlyPermission = AccountingFiscalClassificationPermissionNamesV1.Manage;
        Assert.NotNull(await f.Host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id));
        Assert.Contains(AccountingFiscalClassificationPermissionNamesV1.Manage, f.Authority.Permissions);
    }
    [Fact]
    public async Task Workspace_final_owner_release_does_not_accept_a_changed_native_invoice_or_late_permission_loss()
    {
        var f = new Fixture();
        f.Owner.After = () => { if (f.Owner.Calls == 3) f.Authority.Granted = false; };
        Assert.Null(await f.Host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id));
        Assert.Equal(3, f.Owner.Calls);
    }
    [Fact]
    public async Task A_native_finance_acknowledgement_advances_current_CAS_without_stranding_existing_classification()
    {
        var f = new Fixture(); var retained = Assert.IsType<AccountingFiscalClassificationSourceV1>(await f.Read());
        f.Invoice.AcknowledgeFinance(f.Invoice.Version, f.Invoice.AdmissionId!.Value, DateTimeOffset.UtcNow);
        f.Owner.Snapshot = PurchaseIncomingInvoiceSnapshot.Capture(f.Invoice);
        var current = Assert.IsType<AccountingFiscalClassificationSourceV1>(await f.Read());
        Assert.Equal("3", retained.SourceVersion); Assert.Equal("4", current.SourceVersion);
        Assert.Equal(retained.FinalizedVersion, current.FinalizedVersion);
        Assert.Equal(retained.QuantityProof, current.QuantityProof);
        Assert.True(AccountingFiscalClassificationSharesStoreV1.HasSameImmutableSource(retained, current));
        var lines = await f.Host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id);
        Assert.Equal("4", Assert.Single(lines!).SourceVersion); // Next write uses current owner CAS, not the retained receipt.
    }
    [Theory]
    [InlineData("company")] [InlineData("invoice")] [InlineData("line")] [InlineData("admission")]
    [InlineData("finalized")] [InlineData("quantity")] [InlineData("profile")] [InlineData("product-proof")]
    [InlineData("date")] [InlineData("purpose")] [InlineData("impossible-version")]
    public async Task Finance_acknowledgement_compatibility_does_not_relax_frozen_source_binding(string fault)
    {
        var f = new Fixture(); var retained = Assert.IsType<AccountingFiscalClassificationSourceV1>(await f.Read());
        var changed = fault switch
        {
            "company" => retained with { CompanyId = Guid.NewGuid() },
            "invoice" => retained with { SourceId = Guid.NewGuid() },
            "line" => retained with { SourceLineId = Guid.NewGuid() },
            "admission" => retained with { SourceDocumentId = Guid.NewGuid() },
            "finalized" => retained with { FinalizedVersion = retained.FinalizedVersion + 1 },
            "quantity" => retained with { SourceQuantity = retained.SourceQuantity + 1 },
            "profile" => retained with { UnitProfileVersion = retained.UnitProfileVersion + 1 },
            "product-proof" => retained with { QuantityProof = retained.QuantityProof! with { ProductId = Guid.NewGuid() } },
            "date" => retained with { BusinessDate = retained.BusinessDate.AddDays(1) },
            "purpose" => retained with { CurrentPurpose = "production-input" },
            _ => retained with { SourceVersion = "99" },
        };
        Assert.False(AccountingFiscalClassificationSharesStoreV1.HasSameImmutableSource(retained, changed));
    }

    [Fact]
    public async Task Workspace_rejects_a_native_invoice_version_change_between_enumeration_and_release()
    {
        var f = new Fixture();
        f.Owner.After = () =>
        {
            if (f.Owner.Calls != 3) return;
            f.Invoice.AcknowledgeFinance(f.Invoice.Version, f.Invoice.AdmissionId!.Value, DateTimeOffset.UtcNow);
            f.Owner.Snapshot = PurchaseIncomingInvoiceSnapshot.Capture(f.Invoice);
        };
        Assert.Null(await f.Host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id));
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

    [Fact]
    public async Task Correction_approver_reads_only_the_actual_pending_proposals_source_without_general_read_grants()
    {
        var f = new Fixture();
        f.Authority.OnlyPermission = AccountingFiscalCorrectionRulesV1.ApprovePermission;
        f.Posting.Source = f.Posting.Source! with { State = "Posted", JournalId = f.Posting.Source!.VoucherId };
        var proposal = Guid.NewGuid();
        var proof = new PendingCorrectionProof(new(TestCompanyIds.CompanyA, proposal, f.Invoice.Id, f.Invoice.Lines[0].Id, "3", new string('a', 64)));
        var host = new PurchaseFiscalClassificationSourceV1(f.Store, f.Settings, f.Company, f.User, f.Authority, f.Posting, proof);
        Assert.Null(await host.ReadAsync(TestCompanyIds.CompanyA, f.Invoice.Id, f.Invoice.Lines[0].Id));
        Assert.Null(await host.ReadLinesAsync(TestCompanyIds.CompanyA, f.Invoice.Id));
        var source = await host.ReadForPendingCorrectionAsync(TestCompanyIds.CompanyA, proposal);
        Assert.NotNull(source); Assert.Equal(f.Invoice.Lines[0].Id, source.SourceLineId);
        Assert.Equal(2, proof.Calls);
    }
    [Theory]
    [InlineData("missing")] [InlineData("foreign")] [InlineData("other-proposal")] [InlineData("changed")]
    [InlineData("stale-source")] [InlineData("late-denied")] [InlineData("not-posted")]
    public async Task Correction_approval_source_requires_retained_proposal_and_fresh_narrow_authority(string fault)
    {
        var f = new Fixture(); f.Authority.OnlyPermission = AccountingFiscalCorrectionRulesV1.ApprovePermission;
        f.Posting.Source = f.Posting.Source! with { State = "Posted", JournalId = f.Posting.Source!.VoucherId };
        var proposal = Guid.NewGuid();
        var proof = new PendingCorrectionProof(new(TestCompanyIds.CompanyA, proposal, f.Invoice.Id, f.Invoice.Lines[0].Id, "3", new string('a', 64)));
        if (fault == "missing") proof.Value = null;
        if (fault == "foreign") proof.Value = proof.Value! with { CompanyId = TestCompanyIds.CompanyB };
        if (fault == "other-proposal") proof.Value = proof.Value! with { ProposalId = Guid.NewGuid() };
        if (fault == "stale-source") proof.Value = proof.Value! with { ExpectedSourceVersion = "2" };
        if (fault == "changed") proof.After = () => proof.Value = proof.Value! with { PreparationVersion = new string('b',64) };
        if (fault == "late-denied") f.Owner.After = () => f.Authority.Granted = false;
        if (fault == "not-posted") f.Posting.Source = f.Posting.Source! with { State = "AwaitingPosting", JournalId = null };
        var host = new PurchaseFiscalClassificationSourceV1(f.Store, f.Settings, f.Company, f.User, f.Authority, f.Posting, proof);
        Assert.Null(await host.ReadForPendingCorrectionAsync(TestCompanyIds.CompanyA, proposal));
    }
    private sealed class PendingCorrectionProof(AccountingFiscalCorrectionPendingSourceProofV1 value) : IAccountingFiscalCorrectionPendingSourceReadV1
    {
        public AccountingFiscalCorrectionPendingSourceProofV1? Value { get; set; } = value;
        public Action? After { get; set; }
        public int Calls { get; private set; }
        public Task<AccountingFiscalCorrectionPendingSourceProofV1?> ReadPendingSourceAsync(Guid company, Guid proposal, CancellationToken token = default)
        { Calls++; var result = Value; After?.Invoke(); return Task.FromResult(result); }
    }

    [Fact]
    public void Correction_HTTP_parser_reads_the_frontends_exact_numeric_text_and_keeps_strict_unknown_member_rejection()
    {
        var options = Assert.IsType<JsonSerializerOptions>(typeof(GoymenERP.Api.Endpoints.AccountingEndpoints)
            .GetField("FiscalCorrectionJson",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null));
        Assert.True(options.NumberHandling.HasFlag(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString));
        var selection = JsonSerializer.Deserialize<AccountingFiscalCorrectionSelectionV1>(
            "{\"sourceId\":\"aaaaaaaa-0000-4000-8000-000000000001\",\"sourceLineId\":\"aaaaaaaa-0000-4000-8000-000000000002\",\"expectedSourceVersion\":\"9007199254740995\",\"quantity\":\"1.2500000000000000000000000001\",\"targetPurpose\":\"resale\"}", options)!;
        Assert.Equal(1.2500000000000000000000000001m,selection.Quantity);Assert.Equal("9007199254740995",selection.ExpectedSourceVersion);
        Assert.Null(selection.Origin);
        Assert.DoesNotContain("origin", JsonSerializer.Serialize(selection, options));
        var origin = new AccountingFiscalCorrectionOriginSelectionV1("9007199254740996", "production-input", new string('a',64));
        var boundJson = JsonSerializer.Serialize(selection with { Origin = origin }, options);
        Assert.Equal(origin, JsonSerializer.Deserialize<AccountingFiscalCorrectionSelectionV1>(boundJson, options)!.Origin);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AccountingFiscalCorrectionSelectionV1>(
            boundJson.Replace("\"purpose\":\"production-input\"", "\"purpose\":\"production-input\",\"amount\":\"99\""), options));
        var wire = new GoymenERP.Api.Endpoints.AccountingFiscalCorrectionOriginWireV1(origin, "7", "700.00000000000000000001", "2", "200");
        var encoded = JsonSerializer.SerializeToElement(wire, options);
        Assert.Equal(JsonValueKind.String, encoded.GetProperty("net").ValueKind);
        Assert.Equal("700.00000000000000000001", encoded.GetProperty("net").GetString());
        Assert.Equal("9007199254740996", encoded.GetProperty("selection").GetProperty("classificationVersion").GetString());
        var decision = JsonSerializer.Deserialize<DecideAccountingFiscalCorrectionV1>("{\"expectedVersion\":\"9007199254740995\",\"approve\":true,\"reason\":\"SENTETIK\"}",options)!;
        Assert.Equal(9007199254740995L,decision.ExpectedVersion);
        Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<DecideAccountingFiscalCorrectionV1>("{\"expectedVersion\":\"1\",\"approve\":true,\"reason\":\"SENTETIK\",\"amount\":\"99\"}",options));
    }
    // The SQL correction test borrows this same native Purchasing invoice/profile/authority fixture rather than
    // simulating a version string. Its posting state and pending proposal identity are actual Accounting owner reads.
    internal static (PurchaseIncomingInvoice Invoice, PurchaseFiscalClassificationSourceV1 Host, Action AcknowledgeFinance) CorrectionNativeSource(
        AccountingDbContext db, GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext company, Guid currency)
    {
        var f = new Fixture(currency);
        var host = new PurchaseFiscalClassificationSourceV1(f.Store,f.Settings,f.Company,f.User,f.Authority,
            new AccountingFiscalClassificationPostingStateReaderV1(db,company),new AccountingFiscalCorrectionPendingSourceReadV1(db,company));
        return (f.Invoice,host,()=>{f.Invoice.AcknowledgeFinance(f.Invoice.Version,f.Invoice.AdmissionId!.Value,DateTimeOffset.UtcNow);f.Owner.Snapshot=PurchaseIncomingInvoiceSnapshot.Capture(f.Invoice);});
    }
    private static PurchaseIncomingInvoice Invoice(bool finalize = true, Guid? currencyId = null)
    {
        var currency = currencyId ?? Guid.NewGuid();
        var lineId = Guid.NewGuid(); var product = Guid.NewGuid(); var unit = Guid.NewGuid();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var proof = new PurchaseInvoiceImportProof(Guid.NewGuid(), "purchase-invoice-file-reader.v1", "{}",
            JsonSerializer.Serialize(new[] { new { sourceLineId = "source-1", lineId, productId = product, unitId = unit } }, json),
            Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            JsonSerializer.Serialize(new[] { new { id = "source-1", unitId = unit, profile = new { profileId = ImportProfile, version = 7L }, scale = 3 } }, json), null, FiscalQuantityProofVersion: PurchaseInvoiceFiscalQuantityProofReaderV1.Version);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), TestCompanyIds.CompanyA, Guid.NewGuid(), Guid.NewGuid(),
            currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-FISCAL", Guid.NewGuid(), new(2026, 11, 17), proof),
            new(100m, 20m, 0m), null,
            [new(lineId, 1, product, unit, 10m, "material", "resale", 20m, new(100m, 20m, 0m), null)],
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
        public PurchaseIncomingInvoice Invoice { get; }
        public AiReportingOtifToolTests.TestCompany Company { get; } = new();
        public AiReportingOtifToolTests.TestUser User { get; } = new();
        public ReadAuthority Authority { get; } = new();
        public IPurchasingIncomingInvoiceStoreV1 Store { get; } = DispatchProxy.Create<IPurchasingIncomingInvoiceStoreV1, InvoiceReaderProxy>();
        public InvoiceReaderProxy Owner => (InvoiceReaderProxy)Store;
        public UnitReader Settings { get; }
        public PostingReader Posting { get; } = new();
        public PurchaseFiscalClassificationSourceV1 Host { get; }
        public Fixture(Guid? currency = null)
        {
            Invoice = PurchaseFiscalClassificationSourceHostTests.Invoice(currencyId: currency);
            Owner.Snapshot = PurchaseIncomingInvoiceSnapshot.Capture(Invoice);
            Settings = new(new(Invoice.CompanyId, Invoice.Lines[0].UnitId, "kg", "mass", true, new(ImportProfile, 7),
                3, true, Invoice.Source.InvoiceDate.AddDays(-1), null));
            Posting.Source = new(Invoice.CompanyId, Invoice.Id, Invoice.FinalizedVersion!.Value, Invoice.AdmissionId!.Value, 1, "AwaitingPosting", Guid.NewGuid(), 1, null);
            Host = new(Store, Settings, Company, User, Authority, Posting);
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
    private sealed class PostingReader : IAccountingFiscalClassificationPostingStateReaderV1
    {
        public AccountingFiscalClassificationPostingStateV1? Source { get; set; }
        public Task<AccountingFiscalClassificationPostingStateV1?> ReadAsync(Guid companyId, Guid invoiceId, long finalizedVersion,
            Guid sourceDocumentId, CancellationToken token = default) => Task.FromResult(Source);
    }

    [Theory]
    [InlineData("missing")] [InlineData("foreign")] [InlineData("version")] [InlineData("admission")] [InlineData("cancelled")] [InlineData("unknown")]
    public async Task Actual_admission_and_posting_owner_identity_must_match_the_finalized_invoice(string fault)
    {
        var f = new Fixture(); var state = f.Posting.Source!;
        f.Posting.Source = fault switch
        {
            "missing" => null, "foreign" => state with { CompanyId = TestCompanyIds.CompanyB },
            "version" => state with { FinalizedVersion = state.FinalizedVersion + 1 },
            "admission" => state with { SourceDocumentId = Guid.NewGuid() }, "unknown" => state with { State = "Unrecognized" },
            _ => state with { State = "Cancelled" },
        };
        Assert.Null(await f.Read()); Assert.Equal(0, f.Settings.Calls);
    }

    [Theory]
    [InlineData("legacy")] [InlineData("old-import")] [InlineData("malformed")] [InlineData("unit")] [InlineData("duplicate")]
    public async Task Historical_missing_or_invalid_frozen_profile_is_never_replaced_by_current_Settings(string fault)
    {
        var f = new Fixture(); var snapshot = f.Owner.Snapshot!; var proof = snapshot.Source.ImportProof!;
        f.Owner.Snapshot = snapshot with { Source = snapshot.Source with { ImportProof = fault switch
        {
            "legacy" => null, "old-import" => proof with { FiscalQuantityProofVersion = null }, "malformed" => proof with { UnitProfilesJson = "{" },
            "unit" => proof with { UnitProfilesJson = proof.UnitProfilesJson.Replace(snapshot.Lines[0].UnitId.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal) },
            _ => proof with { UnitProfilesJson = "[" + proof.UnitProfilesJson[1..^1] + "," + proof.UnitProfilesJson[1..^1] + "]" },
        } } };
        Assert.Null(await f.Read()); Assert.Equal(0, f.Settings.Calls);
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
        public string? OnlyPermission { get; set; }
        public List<string> Permissions { get; } = [];
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid company, CancellationToken token = default)
        {
            Permissions.Add(permission);
            return Task.FromResult(new PermissionScope(Granted && (OnlyPermission is null || permission == OnlyPermission), CompanyWide, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
}

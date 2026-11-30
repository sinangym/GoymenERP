using System.Reflection;
using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Native domain lifecycle snapshots behind the existing owner read interface, not SQL acceptance.
public sealed class AiPurchasingInvoiceStatusToolTests
{
    [Theory]
    [InlineData(PurchaseIncomingInvoiceStatus.Recorded)]
    [InlineData(PurchaseIncomingInvoiceStatus.Matched)]
    [InlineData(PurchaseIncomingInvoiceStatus.FinancePending)]
    [InlineData(PurchaseIncomingInvoiceStatus.FinanceAccepted)]
    public async Task Native_lifecycle_proof_uses_exact_versions_and_never_releases_invoice_amounts_or_free_text(PurchaseIncomingInvoiceStatus status)
    {
        var f = new Fixture(status);
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(f.Id, f.Owner.ReadId);
        Assert.Equal(AiDataClassV1.Confidential, result.Source!.DataClass);
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source.SourceVersion);
        Assert.Equal((PurchasingInvoiceStatusAiToolV1.TargetKind, f.Id), (result.Source.TargetKind, result.Source.TargetId));
        using var content = JsonDocument.Parse(result.ContentJson!);
        var root = content.RootElement;
        Assert.Equal(status.ToString(), root.GetProperty("status").GetString());
        Assert.Equal(f.Owner.Snapshot.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), root.GetProperty("version").GetString());
        Assert.Equal(new[] { "finalizedAtUtc", "finalizedVersion", "financeAcceptedAtUtc", "financeAdmissionId", "invoiceId", "sourceDocumentId", "sourceDocumentVersion", "sourceInvoiceDate", "status", "varianceApproved", "variancePolicyId", "variancePolicyVersion", "version" },
            root.EnumerateObject().Select(property => property.Name));
        foreach (var forbidden in new[] { "PRIVATE", "net", "vat", "payable", "amounts", "officialNumber", "supplierPartyId", "recordedBy", "matchedBy", "reason", "tolerance" })
            Assert.DoesNotContain(forbidden, result.ContentJson!, StringComparison.OrdinalIgnoreCase);
        if (status == PurchaseIncomingInvoiceStatus.Recorded) Assert.Equal(JsonValueKind.Null, root.GetProperty("variancePolicyVersion").ValueKind);
        if (status >= PurchaseIncomingInvoiceStatus.FinancePending) Assert.Equal(f.Owner.Snapshot.AdmissionId, root.GetProperty("financeAdmissionId").GetGuid());
    }

    [Theory]
    [InlineData("id")] [InlineData("company")] [InlineData("schema")] [InlineData("version")] [InlineData("status")]
    [InlineData("document")] [InlineData("policy")] [InlineData("pending-without-admission")] [InlineData("accepted-without-date")]
    public async Task Malformed_or_foreign_selected_owner_proof_does_not_ground_a_record(string fault)
    {
        var f = new Fixture(PurchaseIncomingInvoiceStatus.FinanceAccepted);
        f.Owner.Snapshot = fault switch
        {
            "id" => f.Owner.Snapshot with { Id = Guid.NewGuid() },
            "company" => f.Owner.Snapshot with { CompanyId = Guid.NewGuid() },
            "schema" => f.Owner.Snapshot with { SchemaVersion = 2 },
            "version" => f.Owner.Snapshot with { Version = 0 },
            "status" => f.Owner.Snapshot with { Status = (PurchaseIncomingInvoiceStatus)99 },
            "document" => f.Owner.Snapshot with { Source = f.Owner.Snapshot.Source with { DocumentId = Guid.Empty } },
            "policy" => f.Owner.Snapshot with { Policy = f.Owner.Snapshot.Policy! with { Version = 0 } },
            "pending-without-admission" => f.Owner.Snapshot with { AdmissionId = null },
            _ => f.Owner.Snapshot with { FinanceAcceptedAtUtc = null },
        };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.ContentJson); Assert.Null(result.Source);
    }

    [Theory]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.Read, false)]
    [InlineData(PurchasingPermissionManifestV1.OrdersPriceRead, false)]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.Read, true)]
    [InlineData(PurchasingPermissionManifestV1.OrdersPriceRead, true)]
    public async Task Both_native_permissions_are_required_before_and_after_the_owner_await(string permission, bool late)
    {
        var f = new Fixture();
        if (late) f.Owner.AfterRead = () => f.Authority.Revoke(permission); else f.Authority.Revoke(permission);
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.Source); Assert.Null(result.ContentJson);
        Assert.Equal(late ? 1 : 0, f.Owner.Calls);
    }

    [Theory]
    [InlineData("company")] [InlineData("actor")] [InlineData("permission-final")]
    public async Task Late_identity_or_release_authority_loss_is_not_relabelled_as_bad_source(string fault)
    {
        var f = new Fixture();
        if (fault == "permission-final") f.Authority.OnProbe = (_, count) => { if (count == 5) f.Authority.Revoke(PurchaseIncomingInvoicePermissionNamesV1.Read); };
        else f.Owner.AfterRead = () =>
        {
            f.Owner.Snapshot = f.Owner.Snapshot with { Version = 0 };
            if (fault == "company") f.Company.Set(Guid.NewGuid()); else f.User.Actor = "SENTETIK-other-actor";
        };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context with { CompanyId = TestCompanyIds.CompanyA, ActorId = f.Actor });
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.Source); Assert.Null(result.ContentJson);
    }

    [Fact]
    public async Task Last_price_authority_callback_cannot_retain_an_earlier_invoice_read_grant()
    {
        var f = new Fixture(); f.Authority.OnProbe = (permission, count) =>
        { if (permission == PurchasingPermissionManifestV1.OrdersPriceRead && count == 6) f.Authority.Revoke(PurchaseIncomingInvoicePermissionNamesV1.Read); };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Denied, result.Outcome); Assert.Null(result.Source); Assert.Null(result.ContentJson);
        Assert.Equal(1, f.Owner.Calls); Assert.Equal(6, f.Authority.Probes);
    }

    [Theory]
    [InlineData(403, AiToolOutcomeV1.Denied)] [InlineData(404, AiToolOutcomeV1.NotFound)]
    [InlineData(409, AiToolOutcomeV1.Conflict)] [InlineData(503, AiToolOutcomeV1.Unavailable)]
    public async Task Native_owner_refusal_has_no_list_or_document_fallback(int status, AiToolOutcomeV1 expected)
    {
        var f = new Fixture(); f.Owner.Failure = new PurchasingServiceException(status, "SENTETIK-native");
        Assert.Equal(expected, (await f.Tool.ReadAsync(new(f.Arguments), f.Context)).Outcome); Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"invoiceId\":null}")]
    [InlineData("{\"invoiceId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public async Task Missing_exact_id_never_opens_an_owner_or_company_window(string arguments)
    {
        var f = new Fixture(); Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Tool.ReadAsync(new(arguments), f.Context)).Outcome); Assert.Equal(0, f.Owner.Calls);
    }

    [Fact]
    public async Task Extra_or_duplicate_context_field_and_default_catalogue_are_closed()
    {
        var f = new Fixture();
        foreach (var args in new[] { f.Arguments.Insert(1, "\"companyId\":\"" + f.Company.CompanyId + "\","),
            f.Arguments.Insert(1, "\"invoiceId\":\"" + f.Id + "\",") })
            Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Tool.ReadAsync(new(args), f.Context)).Outcome);
        var options = new AiRuntimeOptions { AllowedTools = [] };
        Assert.Empty(new AiToolCatalog([f.Tool], Options.Create(options)).Descriptors);
        Assert.Equal(0, f.Owner.Calls);
        Assert.Equal(AiToolOutcomeV1.Unavailable, (await new PurchasingInvoiceStatusAiToolV1(null, f.Company, f.User, f.Authority, TimeProvider.System)
            .ReadAsync(new(f.Arguments), f.Context)).Outcome);
    }

    internal sealed class Fixture
    {
        internal readonly Guid Id = Guid.NewGuid();
        internal AiSalesLineMarginExplanationToolTests.MarginCompany Company = new();
        internal AiSalesLineMarginExplanationToolTests.MarginUser User;
        internal readonly Authority Authority = new();
        internal readonly IPurchaseIncomingInvoiceWorkflowV1 Service;
        internal readonly InvoiceOwner Owner;
        internal readonly PurchasingInvoiceStatusAiToolV1 Tool;
        internal readonly string Actor = "SENTETIK-current-actor";
        internal Fixture(PurchaseIncomingInvoiceStatus status = PurchaseIncomingInvoiceStatus.Matched, Guid? companyId = null)
        {
            Company.Set(companyId ?? TestCompanyIds.CompanyA); User = new(Company.CompanyId) { Actor = Actor }; Authority.ActorSource = () => User.Actor;
            Service = DispatchProxy.Create<IPurchaseIncomingInvoiceWorkflowV1, InvoiceOwner>(); Owner = (InvoiceOwner)Service;
            Owner.Snapshot = Snapshot(Id, Company.CompanyId, status); Tool = new(Service, Company, User, Authority, TimeProvider.System);
        }
        internal string Arguments => JsonSerializer.Serialize(new { invoiceId = Id });
        internal AiServerContextV1 Context => new(Company.CompanyId, User.Actor, "SENTETIK-session", "scope-1", "authority-1", "SENTETIK-correlation", null, null, null);
    }
    public class InvoiceOwner : DispatchProxy
    {
        internal PurchaseIncomingInvoiceSnapshot Snapshot = null!;
        internal Action? AfterRead; internal Exception? Failure; internal int Calls; internal Guid ReadId;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IPurchaseIncomingInvoiceWorkflowV1.ReadAsync)) throw new NotSupportedException("Only the existing exact native read is allowed.");
            ((CancellationToken)args![1]!).ThrowIfCancellationRequested(); Calls++; ReadId = (Guid)args[0]!;
            AfterRead?.Invoke(); return Failure is { } error ? Task.FromException<PurchaseIncomingInvoiceSnapshot>(error) : Task.FromResult(Snapshot);
        }
    }
    internal sealed class Authority : IErpAuthorityRevalidationService
    {
        private readonly HashSet<string> denied = [];
        internal Action<string, int>? OnProbe; internal int Probes;
        public Func<string>? ActorSource;
        internal void Revoke(string permission) => denied.Add(permission);
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            // Synthetic owner callbacks settle before this one synchronous authority image is captured.
            foreach (var permission in permissions) OnProbe?.Invoke(permission, ++Probes);
            return Task.FromResult<AuthorityRevalidationBatch?>(new(companyId, ActorSource?.Invoke() ?? string.Empty,
                new AuthorizationSnapshot("SENTETIK-coherent-owner-authority", new HashSet<Guid> { companyId },
                    permissions.ToDictionary(permission => permission, permission => denied.Contains(permission) ? PermissionScope.Denied
                        : new PermissionScope(true, true, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())))));
        }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested(); OnProbe?.Invoke(permission, ++Probes);
            return Task.FromResult(denied.Contains(permission) ? PermissionScope.Denied : new PermissionScope(true, true, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
    private static PurchaseIncomingInvoiceSnapshot Snapshot(Guid id, Guid company, PurchaseIncomingInvoiceStatus status)
    {
        var currency = Guid.NewGuid(); var unit = Guid.NewGuid(); var line = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        var invoice = PurchaseIncomingInvoice.Record(id, company, Guid.NewGuid(), Guid.NewGuid(), currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-PRIVATE-NUMBER", Guid.NewGuid(), new(2026, 11, 29)), new(100m, 20m, 0m), null,
            [new(line, 1, Guid.NewGuid(), unit, 10m, "material", "resale", 20m, new(100m, 20m, 0m), null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 29), 120m, null)], "SENTETIK-PRIVATE-PREPARER", at);
        if (status >= PurchaseIncomingInvoiceStatus.Matched) invoice.Match(invoice.Version,
            [new(company, line, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, invoice.SupplierPartyId, invoice.CompanyAccountId, currency, unit,
                10m, 100m, null, new(2026, 11, 28))], new(Guid.NewGuid(), 1, 0m, 0m), "SENTETIK-PRIVATE-MATCHER");
        if (status >= PurchaseIncomingInvoiceStatus.FinancePending) invoice.Finalize(invoice.Version, Guid.NewGuid(), "SENTETIK-PRIVATE-FINALIZER", at);
        if (status == PurchaseIncomingInvoiceStatus.FinanceAccepted) invoice.AcknowledgeFinance(invoice.Version, invoice.AdmissionId!.Value, at);
        return PurchaseIncomingInvoiceSnapshot.Capture(invoice);
    }
}

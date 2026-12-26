using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D344/SAT-D341 (AG-058-19): the published rate reaches the weighing record through the host adapter, and anything that is
/// not this company's published rate leaves the excess waiting for an approver. SENTETIK / NOT_ENV.
/// </summary>
public sealed class SettingsWeighingDifferencePolicyAdapterTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;

    [Theory]
    [InlineData("1004.999", "Recorded")]
    [InlineData("1005", "PendingApproval")]
    [InlineData("1005.001", "PendingApproval")]
    public async Task Below_the_published_rate_completes_and_exactly_at_it_waits(string scaleKg, string status)
    {
        var view = await WeighingRateHarness.RecordAsync(Company, new FixedSettings(Rate(Company, 0.5m)), Kg(scaleKg));

        Assert.Equal(status, view.Status);
        Assert.Equal(0.5m, view.ApprovalRatePercent);
        Assert.Equal("NotEvaluated", view.BandLevel);
        Assert.Null(view.WarningBandPercent);
        Assert.Null(view.ApprovalBandPercent);
        Assert.Null(view.BlockBandPercent);
    }

    [Fact]
    public async Task Without_a_publication_with_a_failed_read_or_with_another_companys_rate_every_excess_waits()
    {
        ISettingsWeighingDifferencePolicyProviderV1[] sources =
        [
            new FixedSettings(null),
            new FixedSettings(Rate(TestCompanyIds.CompanyB, 0.5m)),
            new BrokenSettings(new SettingsPrerequisiteException(WeighingDifferencePolicyCodesV1.ProviderUnavailable)),
            new BrokenSettings(new InvalidOperationException("SENTETIK")),
        ];
        foreach (var source in sources)
        {
            var view = await WeighingRateHarness.RecordAsync(Company, source, 1000.001m);
            Assert.Equal("PendingApproval", view.Status);
            Assert.Null(view.ApprovalRatePercent);
        }
    }

    [Fact]
    public async Task A_cancelled_read_is_never_turned_into_an_answer() =>
        await Assert.ThrowsAsync<OperationCanceledException>(() => WeighingRateHarness.RecordAsync(Company,
            new BrokenSettings(new OperationCanceledException()), 1001m));

    private static decimal Kg(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static SettingsWeighingDifferencePolicyV1 Rate(Guid company, decimal rate) => new(company, Guid.NewGuid(), 1, rate);

    private sealed class FixedSettings(SettingsWeighingDifferencePolicyV1? policy) : ISettingsWeighingDifferencePolicyProviderV1
    {
        public Task<SettingsWeighingDifferencePolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(policy);
    }

    private sealed class BrokenSettings(Exception failure) : ISettingsWeighingDifferencePolicyProviderV1
    {
        public Task<SettingsWeighingDifferencePolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromException<SettingsWeighingDifferencePolicyV1?>(failure);
    }
}

/// <summary>The real Logistics weighing service over the real adapter: a 1,000 kg note with no free stock left to cover an excess.</summary>
internal static class WeighingRateHarness
{
    private static readonly Guid Note = Guid.Parse("24400000-0000-4000-8000-000000000003");
    private static readonly Guid Product = Guid.Parse("24400000-0000-4000-8000-000000000005");

    public static async Task<WeighingDifferenceViewV1> RecordAsync(Guid company, ISettingsWeighingDifferencePolicyProviderV1 settings,
        decimal scaleKg)
    {
        var service = new LogisticsWeighingDifferenceService(new Scope(company), new Store(),
            new(LogisticsPermissionManifestV1.WeighingDifferencesRecord, LogisticsPermissionManifestV1.WeighingDifferencesApprove,
                LogisticsPermissionManifestV1.WeighingDifferencesRead),
            new SettingsWeighingDifferenceRateAdapter(settings, NullLogger<SettingsWeighingDifferenceRateAdapter>.Instance),
            new Stock(), new Correlation(), TimeProvider.System);
        var response = await service.RecordAsync(new RecordWeighingDifferenceV1(Guid.NewGuid(), Note, [new(Product, scaleKg)]),
            new LogisticsCommandMetadata($"rate-{Guid.NewGuid():N}", "corr", null, DateTimeOffset.UtcNow));
        return response.Record;
    }

    private sealed class Scope(Guid company) : ILogisticsWeighingDifferenceScopeV1
    {
        public Task<LogisticsWeighingDifferenceScopeV1> RequireAsync(string permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LogisticsWeighingDifferenceScopeV1(company, "SENTETIK", ["SENTETIK"]));

        public Task RequireStillAsync(LogisticsWeighingDifferenceScopeV1 scope, string permission,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Stock : ILogisticsWeighingDifferenceStockReadPortV1
    {
        public Task<LogisticsWeighingDifferenceStockReadV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> productIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LogisticsWeighingDifferenceStockReadV1(true, productIds.ToDictionary(id => id, _ => 0m)));

        // H merge: the entered-kg read (no weighing entered here).
        public Task<LogisticsWeighingDifferenceStockReadV1> ReadEnteredAsync(Guid companyId, IReadOnlyCollection<Guid> productIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LogisticsWeighingDifferenceStockReadV1(true, productIds.ToDictionary(id => id, _ => 0m)));
    }

    private sealed class Store : ILogisticsWeighingDifferenceStoreV1
    {
        public Task<WeighingDifferenceStoreResultV1?> FindReplayAsync(LogisticsWriteEnvelope envelope, string commandName,
            string requestHash, CancellationToken cancellationToken = default) =>
            Task.FromResult<WeighingDifferenceStoreResultV1?>(null);

        public Task<WeighingDifferenceSourceV1?> ReadSourceAsync(Guid dispatchNoteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<WeighingDifferenceSourceV1?>(new WeighingDifferenceSourceV1(dispatchNoteId, Guid.NewGuid(), true,
                [new WeighingDifferenceSourceLineV1(1, Guid.NewGuid(), Product, 1000m, true)], ["SENTETIK-shipper"], true));

        public async Task<WeighingDifferenceStoreResultV1> StoreAsync(LogisticsWriteEnvelope envelope, string requestHash,
            Modules.Logistics.Domain.WeighingDifferences.WeighingDifferenceRecord record, WeighingDifferenceSourceV1 expectedSource,
            Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default)
        {
            await beforeCommit(cancellationToken);
            return new(record, LogisticsWriteOutcome.Recorded, envelope.CorrelationId);
        }

        public Task<WeighingDifferenceStoreResultV1> MutateAsync(LogisticsWriteEnvelope envelope, string requestHash, string command,
            Guid recordId, Action<Modules.Logistics.Domain.WeighingDifferences.WeighingDifferenceRecord, DateTimeOffset> mutate,
            Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Modules.Logistics.Domain.WeighingDifferences.WeighingDifferenceRecord?> FindByDispatchNoteAsync(Guid dispatchNoteId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Correlation : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => "corr";
        public string? CausationId => null;
        public string SourceChannel => "Test";
        public string? ClientIpAddress => null;
        public string? UserAgent => null;
        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) { }
    }
}

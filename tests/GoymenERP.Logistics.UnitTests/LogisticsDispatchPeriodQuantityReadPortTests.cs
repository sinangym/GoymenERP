using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>
/// YOL-D143 / S-22, the Logistics side without a database: the module registers the report centre's period read of issued dispatch
/// notes, and an unresolved context or another company is Denied before any connection is opened (never an unscoped read, never an
/// empty "found"); a reversed or too long window is refused before any connection. What it reads on real rows — approved,
/// unreleased lines of a sale instruction (never a subcontract delivery's note) of the context company only, inclusive start and
/// exclusive end of the approval window — is proven on SQL Server
/// (<c>LogisticsInstructionSqlServerRelationalAcceptanceTests.DispatchPeriodQuantities</c>). SENTETIK / NOT_ENV.
/// </summary>
public sealed class LogisticsDispatchPeriodQuantityReadPortTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid CompanyB = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset From = new(2026, 11, 30, 21, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_logistics_module_registers_the_dispatch_period_read_as_a_scoped_owner_implementation()
    {
        var services = new ServiceCollection().AddLogisticsModule(new Settings("Server=unused.invalid;Database=unused;"));

        var port = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ILogisticsDispatchPeriodQuantityReadPortV1));
        Assert.Equal((ServiceLifetime.Scoped, typeof(LogisticsDispatchPeriodQuantityReadPort)), (port.Lifetime, port.ImplementationType));
    }

    [Fact]
    public async Task An_unresolved_context_or_another_company_is_denied_before_any_connection()
    {
        // The connection string points nowhere: reaching the database would be a SqlException, not this answer.
        await using (var unresolved = Context(null))
        {
            var answer = await new LogisticsDispatchPeriodQuantityReadPort(unresolved, new CompanyContext()).ReadAsync(CompanyA, From, From.AddDays(31));
            Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Denied, CompanyA, 0), (answer.Outcome, answer.CompanyId, answer.Lines.Count));
        }

        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var context = Context(company);
        var port = new LogisticsDispatchPeriodQuantityReadPort(context, company);
        var foreign = await port.ReadAsync(CompanyB, From, From.AddDays(31));
        Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Denied, CompanyB, 0), (foreign.Outcome, foreign.CompanyId, foreign.Lines.Count));
        var empty = await port.ReadAsync(Guid.Empty, From, From.AddDays(31));
        Assert.Equal(LogisticsDispatchPeriodQuantityOutcomeV1.Denied, empty.Outcome);
    }

    [Fact]
    public async Task The_customer_return_period_read_denies_an_unresolved_context_or_another_company_and_refuses_a_bad_window_before_any_connection()
    {
        // #1189 7874171352: the approved customer returns of a period, under the same company and window rules as the dispatch lines.
        await using (var unresolved = Context(null))
        {
            var answer = await new LogisticsDispatchPeriodQuantityReadPort(unresolved, new CompanyContext())
                .ReadApprovedCustomerReturnsAsync(CompanyA, From, From.AddDays(31));
            Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Denied, CompanyA, 0), (answer.Outcome, answer.CompanyId, answer.Lines.Count));
        }

        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var context = Context(company);
        var port = new LogisticsDispatchPeriodQuantityReadPort(context, company);
        var foreign = await port.ReadApprovedCustomerReturnsAsync(CompanyB, From, From.AddDays(31));
        Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Denied, CompanyB, 0), (foreign.Outcome, foreign.CompanyId, foreign.Lines.Count));
        Assert.Equal(LogisticsDispatchPeriodQuantityOutcomeV1.Denied, (await port.ReadApprovedCustomerReturnsAsync(Guid.Empty, From, From.AddDays(1))).Outcome);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ReadApprovedCustomerReturnsAsync(CompanyA, From, From));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.ReadApprovedCustomerReturnsAsync(CompanyA, From, From + LogisticsDispatchPeriodQuantityRulesV1.MaximumWindow + TimeSpan.FromTicks(1)));
    }

    [Fact]
    public async Task An_empty_reversed_or_too_long_window_is_refused_before_any_connection()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var context = Context(company);
        var port = new LogisticsDispatchPeriodQuantityReadPort(context, company);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ReadAsync(CompanyA, From, From));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => port.ReadAsync(CompanyA, From, From.AddTicks(-1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            port.ReadAsync(CompanyA, From, From + LogisticsDispatchPeriodQuantityRulesV1.MaximumWindow + TimeSpan.FromTicks(1)));
        // The bound covers a full 366-day business period with the time zone's offset on both ends.
        Assert.True(LogisticsDispatchPeriodQuantityRulesV1.MaximumWindow >= TimeSpan.FromDays(367));
    }

    /// <summary>The two host settings the module reads (no configuration package in this test project).</summary>
    private sealed class Settings(string connectionString) : IConfiguration
    {
        public string? this[string key]
        {
            get => key == "DB_CONNECTION_STRING" ? connectionString : null;
            set => throw new NotSupportedException();
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => throw new NotSupportedException();

        public IConfigurationSection GetSection(string key) => throw new NotSupportedException();
    }

    private static LogisticsDbContext Context(CompanyContext? company) =>
        new(new DbContextOptionsBuilder<LogisticsDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company ?? new CompanyContext());
}

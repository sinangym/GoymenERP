using System.Data;
using System.Data.Common;
using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Domain.Companies;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class IdentityAccessAssignmentSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// The #1214 B2 race made deterministic. The first opening is held inside its own transaction, at its Audit append.
    /// A second opening with the same key must queue behind that transaction before it reads or writes anything; it then
    /// reads the committed winner and replays it. Without the key lock the second attempt read the key, reached its own
    /// Audit append and was blocked only by the company insert; the deadlock that followed let the loser read under RCSI
    /// before the winner committed and answer 503.
    /// </summary>
    [SqlServerFact]
    public async Task A_same_key_company_opening_waits_for_the_first_transaction_and_replays_its_committed_answer()
    {
        var hold = new OpeningAuditHold();
        await WithDatabaseAsync(SyntheticCode("SETUP-ADMIN"), async factory =>
        {
            var actor = await EnsureUserAsync(factory, TestUsers.NoAssignment);
            await GrantSetupAuthorityFixtureAsync(factory, actor, CompanySetupGroupOperationV1.OpenCompany);
            var id = Guid.NewGuid();
            var prefix = Random.Shared.Next(100000000, 900000000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var vkn = Enumerable.Range(0, 10).Select(digit => prefix + digit).Single(CompanyVknCheckDigit.IsSatisfiedBy);
            var body = new OpenCompanyV1(id, "SYN-" + id.ToString("N"), "SENTETIK sirali acilis", vkn, "0", "SENTETIK ayni anahtar");
            using var a = CreateClient(factory, TestUsers.NoAssignment, TestCompanyIds.CompanyA);
            using var b = CreateClient(factory, TestUsers.NoAssignment, TestCompanyIds.CompanyB);
            var key = NewKey();
            hold.Armed = true;
            var first = PostAsync(a, "/api/v1/organization/companies", body, key, NewKey());
            await hold.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
            var second = PostAsync(b, "/api/v1/organization/companies", body, key, NewKey());
            try
            {
                await using var connection = new SqlConnection(
                    Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable));
                await connection.OpenAsync();
                for (var attempt = 0; ; attempt++)
                {
                    Assert.False(second.IsCompleted, "The same-key opening finished while the first one was still open.");
                    Assert.True(attempt < 1200, "The same-key opening never waited for the first one's transaction.");
                    await using var blocked = new SqlCommand(
                        "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @Holder", connection);
                    blocked.Parameters.AddWithValue("@Holder", hold.HolderSession);
                    if (Convert.ToInt32(await blocked.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) > 0) break;
                    await Task.Delay(25);
                }
                // Blocked before its own Audit append: the second attempt has not read the key or prepared a write.
                Assert.Equal(1, Volatile.Read(ref hold.Calls));
            }
            finally
            {
                hold.Release.TrySetResult();
            }

            using var one = await first; using var two = await second;
            Assert.Equal((HttpStatusCode.Created, false), (one.StatusCode, one.Headers.Contains("Idempotency-Replayed")));
            Assert.Equal((HttpStatusCode.Created, true), (two.StatusCode, two.Headers.Contains("Idempotency-Replayed")));
            Assert.Equal(1, Volatile.Read(ref hold.Calls));
            await using var check = factory.Services.CreateAsyncScope();
            check.ServiceProvider.GetRequiredService<ICompanyContext>().Set(id);
            var organization = check.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            Assert.Single(await organization.Companies.Where(company => company.Id == id).ToListAsync());
            Assert.Single(await organization.CompanySetupOutboxMessages.ToListAsync());
            Assert.Single(await organization.CompanyOpeningExecutions.Where(row => row.CompanyId == id).ToListAsync());
            Assert.Single(await check.ServiceProvider.GetRequiredService<AuditDbContext>().AuditEvents
                .Where(row => row.CompanyId == id && row.EventType == "organization.company.opened.v1").ToListAsync());
        }, services =>
        {
            var registration = services.Single(x => x.ServiceType == typeof(IAuditTransactionWriterV1));
            services.Remove(registration);
            services.AddScoped<IAuditTransactionWriterV1>(provider => new HeldOpeningAudit(
                (IAuditTransactionWriterV1)ActivatorUtilities.CreateInstance(provider, registration.ImplementationType!), hold));
        });
    }

    private sealed class OpeningAuditHold
    {
        public volatile bool Armed;
        public int Calls;
        public int HolderSession;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Holds the first armed Audit append inside its caller's open transaction until the test releases it.</summary>
    private sealed class HeldOpeningAudit(IAuditTransactionWriterV1 inner, OpeningAuditHold hold) : IAuditTransactionWriterV1
    {
        public bool HasPendingDrafts => inner.HasPendingDrafts;

        public async Task WritePendingAsync(IDbTransaction transaction, CancellationToken cancellationToken = default)
        {
            if (hold.Armed && Interlocked.Increment(ref hold.Calls) == 1)
            {
                await using (var session = ((DbConnection)transaction.Connection!).CreateCommand())
                {
                    session.Transaction = (DbTransaction)transaction;
                    session.CommandText = "SELECT @@SPID";
                    hold.HolderSession = Convert.ToInt32(await session.ExecuteScalarAsync(cancellationToken),
                        System.Globalization.CultureInfo.InvariantCulture);
                }
                hold.Entered.TrySetResult();
                await hold.Release.Task.WaitAsync(cancellationToken);
            }
            await inner.WritePendingAsync(transaction, cancellationToken);
        }

        public void DiscardPending() => inner.DiscardPending();
    }
}

using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D237 ("dokunan onaylayamaz", SENTETIK): a reversal names everyone else who saved the original's draft successfully —
/// not its preparer, not its recorder, not a refused save, not another document's save — in id order.
/// </summary>
public sealed class FinancePartyMovementRevisersTests
{
    [Fact]
    public async Task The_revisers_of_an_original_are_the_other_successful_draft_savers_in_id_order()
    {
        var companyId = Guid.Parse("c0800000-0000-4000-8000-000000000021");
        var company = new CompanyContext(); company.Set(companyId);
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var draft = Guid.NewGuid();
        void Save(string actor, string outcome, Guid? target = null) => db.Commands.Add(new FinanceCommandRow
        {
            CompanyId = companyId, CommandName = ReceiptDraftService.SaveDraftCommand,
            IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), ActorId = actor,
            PayloadHash = new string('a', 64), DraftId = target ?? draft, ResultJson = $$"""{"outcome":"{{outcome}}"}""",
            CorrelationId = "SENTETIK", RecordedAtUtc = DateTimeOffset.UnixEpoch,
        });
        Save("SENTETIK-preparer", "Succeeded");
        Save("SENTETIK-z-reviser", "Succeeded");
        Save("SENTETIK-b-reviser", "Succeeded");
        Save("SENTETIK-b-reviser", "Succeeded");
        Save("SENTETIK-refused", "ValidationFailed");
        Save("SENTETIK-recorder", "Succeeded");
        Save("SENTETIK-elsewhere", "Succeeded", Guid.NewGuid());
        await db.SaveChangesAsync();

        var revisers = await FinancePartyMovementOutboxV1.RevisersAsync(db, ReceiptDraftService.SaveDraftCommand, draft,
            payment: false, "SENTETIK-preparer", "SENTETIK-recorder", CancellationToken.None);

        Assert.Equal(["SENTETIK-b-reviser", "SENTETIK-z-reviser"], revisers);
    }
}

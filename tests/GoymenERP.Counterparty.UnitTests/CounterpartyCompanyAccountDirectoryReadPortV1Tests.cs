using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>
/// YOL-D143 (#1469 review P2-1): the Counterparty account directory port. <c>CompanyPartyAccounts</c> has no global query filter,
/// so the port's explicit company predicate is the only fence: another company's account (also of the same party) never appears,
/// a passive or movement-free account is listed like any other, the order is the account id, <c>limit + 1</c> answers
/// <c>HasMore</c>, and an unresolved company or an out-of-bound limit is refused before any read. SENTETIK / NOT_ENV.
/// </summary>
public sealed class CounterpartyCompanyAccountDirectoryReadPortV1Tests
{
    private static readonly Guid CompanyA = Guid.Parse("a1111111-1111-4111-8111-111111111111");
    private static readonly Guid CompanyB = Guid.Parse("b2222222-2222-4222-8222-222222222222");

    // The ids differ only in their last byte, so .NET and SQL Server order them the same way.
    private static readonly Guid AccountA1 = Guid.Parse("c0000000-0000-4000-8000-000000000001");
    private static readonly Guid AccountB2 = Guid.Parse("c0000000-0000-4000-8000-000000000002");
    private static readonly Guid AccountA3 = Guid.Parse("c0000000-0000-4000-8000-000000000003");
    private static readonly Guid AccountA4 = Guid.Parse("c0000000-0000-4000-8000-000000000004");
    private static readonly Guid AccountB5 = Guid.Parse("c0000000-0000-4000-8000-000000000005");

    private readonly string database = "counterparty-account-directory-" + Guid.NewGuid().ToString("N");
    private readonly Party shared = new(Guid.NewGuid(), PartyCode.Parse("CAR-000001"), PartyKind.LegalEntity,
        "SENTETIK Ortak Cari A.Ş.", "SENTETIK Ortak");
    private readonly Party passive = new(Guid.NewGuid(), PartyCode.Parse("CAR-000002"), PartyKind.LegalEntity,
        "SENTETIK Pasif Hesap Ltd.");
    private readonly Party onlyB = new(Guid.NewGuid(), PartyCode.Parse("CAR-000003"), PartyKind.LegalEntity,
        "SENTETIK Yalnız B Cari");

    [Fact]
    public async Task Each_company_lists_only_its_own_accounts_in_account_id_order_and_the_same_partys_other_account_never_crosses()
    {
        await SeedAsync();

        var a = await Port(Resolved(CompanyA)).ListAsync(10);
        var b = await Port(Resolved(CompanyB)).ListAsync(10);

        Assert.Equal((CompanyA, false), (a.CompanyId, a.HasMore));
        Assert.Equal(
            [
                new CounterpartyCompanyAccountDirectoryEntryV1(shared.Id, AccountA1, "CAR-000001", "SENTETIK Ortak Cari A.Ş.",
                    "SENTETIK Ortak"),
                new CounterpartyCompanyAccountDirectoryEntryV1(passive.Id, AccountA3, "CAR-000002", "SENTETIK Pasif Hesap Ltd.", null),
                new CounterpartyCompanyAccountDirectoryEntryV1(shared.Id, AccountA4, "CAR-000001", "SENTETIK Ortak Cari A.Ş.",
                    "SENTETIK Ortak"),
            ],
            a.Items);
        Assert.DoesNotContain(a.Items, item => item.CompanyAccountId == AccountB2 || item.CompanyAccountId == AccountB5);
        Assert.DoesNotContain(a.Items, item => item.PartyId == onlyB.Id);

        Assert.Equal((CompanyB, false), (b.CompanyId, b.HasMore));
        Assert.Equal([AccountB2, AccountB5], b.Items.Select(item => item.CompanyAccountId));
        Assert.Equal([shared.Id, onlyB.Id], b.Items.Select(item => item.PartyId));
        Assert.DoesNotContain(b.Items, item => item.CompanyAccountId == AccountA1 || item.CompanyAccountId == AccountA3
            || item.CompanyAccountId == AccountA4);
    }

    [Fact]
    public async Task A_passive_account_is_listed_like_an_active_one_with_its_partys_code_and_names()
    {
        await SeedAsync();
        await using (var context = Context(Resolved(CompanyA)))
        {
            Assert.False((await context.CompanyPartyAccounts.SingleAsync(account => account.Id == AccountA3)).IsActive);
        }

        var answer = await Port(Resolved(CompanyA)).ListAsync(10);

        var entry = Assert.Single(answer.Items, item => item.CompanyAccountId == AccountA3);
        Assert.Equal((passive.Id, "CAR-000002", "SENTETIK Pasif Hesap Ltd.", (string?)null),
            (entry.PartyId, entry.PartyCode, entry.LegalName, entry.TradeName));
    }

    [Fact]
    public async Task A_list_longer_than_the_limit_answers_the_first_accounts_by_id_with_HasMore_and_an_exact_fit_has_none()
    {
        await SeedAsync();

        var cut = await Port(Resolved(CompanyA)).ListAsync(2);
        var exact = await Port(Resolved(CompanyA)).ListAsync(3);
        var one = await Port(Resolved(CompanyB)).ListAsync(1);

        Assert.True(cut.HasMore);
        Assert.Equal([AccountA1, AccountA3], cut.Items.Select(item => item.CompanyAccountId));
        Assert.False(exact.HasMore);
        Assert.Equal([AccountA1, AccountA3, AccountA4], exact.Items.Select(item => item.CompanyAccountId));
        Assert.True(one.HasMore);
        Assert.Equal([AccountB2], one.Items.Select(item => item.CompanyAccountId));
    }

    [Fact]
    public async Task An_empty_company_answers_no_accounts_without_HasMore()
    {
        await SeedAsync();

        var answer = await Port(Resolved(Guid.Parse("d3333333-3333-4333-8333-333333333333"))).ListAsync(10);

        Assert.Empty(answer.Items);
        Assert.False(answer.HasMore);
    }

    [Fact]
    public async Task An_unresolved_or_empty_company_context_is_refused_before_any_read()
    {
        await SeedAsync();

        var unresolved = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Port(new CompanyContext()).ListAsync(10));
        var empty = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Port(new EmptyResolvedCompanyContext()).ListAsync(10));

        Assert.Contains("resolved company", unresolved.Message, StringComparison.Ordinal);
        Assert.Contains("resolved company", empty.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(ICounterpartyCompanyAccountDirectoryReadPortV1.MaximumLimit + 1)]
    public async Task A_limit_outside_the_technical_bound_is_refused(int limit)
    {
        await SeedAsync();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Port(Resolved(CompanyA)).ListAsync(limit));

        Assert.Contains("technical bound", refused.Message, StringComparison.Ordinal);
    }

    private async Task SeedAsync()
    {
        var passiveAccount = new CompanyPartyAccount(AccountA3, CompanyA, passive.Id, PartyRole.Supplier);
        passiveAccount.Deactivate();
        // Each company's accounts are written under its own context (the write guard); added out of id order, as the port orders
        // by account id. AccountA4 is a second, movement-free account of the same party.
        await using (var a = Context(Resolved(CompanyA)))
        {
            a.Parties.AddRange(shared, passive, onlyB);
            a.CompanyPartyAccounts.AddRange(
                new CompanyPartyAccount(AccountA4, CompanyA, shared.Id, PartyRole.Supplier),
                passiveAccount,
                new CompanyPartyAccount(AccountA1, CompanyA, shared.Id, PartyRole.Customer));
            await a.SaveChangesAsync();
        }

        await using var b = Context(Resolved(CompanyB));
        b.CompanyPartyAccounts.AddRange(
            new CompanyPartyAccount(AccountB5, CompanyB, onlyB.Id, PartyRole.Customer),
            new CompanyPartyAccount(AccountB2, CompanyB, shared.Id, PartyRole.Customer));
        await b.SaveChangesAsync();
    }

    private CounterpartyCompanyAccountDirectoryReadPortV1 Port(ICompanyContext company) => new(Context(company), company);

    private CounterpartyDbContext Context(ICompanyContext company) =>
        new(new DbContextOptionsBuilder<CounterpartyDbContext>().UseInMemoryDatabase(database).Options, company);

    private static CompanyContext Resolved(Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return context;
    }

    /// <summary>A malformed context that claims to be resolved with the empty id.</summary>
    private sealed class EmptyResolvedCompanyContext : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId => Guid.Empty;
        public void Set(Guid companyId) => throw new NotSupportedException();
    }
}

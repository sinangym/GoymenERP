using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class CounterpartyDocumentRoleTests
{
    [Theory]
    [InlineData(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, PartyRole.Customer, true)]
    [InlineData(CounterpartyDocumentRoleSourceV1.SalesInvoiceFinalizedWithoutOrder, PartyRole.Customer, true)]
    [InlineData(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, PartyRole.Supplier, false)]
    [InlineData(CounterpartyDocumentRoleSourceV1.PurchaseOrderApproved, PartyRole.Supplier, true)]
    [InlineData(CounterpartyDocumentRoleSourceV1.PurchaseInvoiceFinalizedWithoutOrder, PartyRole.Customer, false)]
    [InlineData(CounterpartyDocumentRoleSourceV1.TollingOrderApproved, PartyRole.Tolling | PartyRole.Customer, true)]
    [InlineData(CounterpartyDocumentRoleSourceV1.TollingOrderApproved, PartyRole.Tolling | PartyRole.Supplier, true)]
    [InlineData(CounterpartyDocumentRoleSourceV1.TollingOrderApproved, PartyRole.Tolling, false)]
    [InlineData(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, PartyRole.None, false)]
    public void Each_source_adds_only_its_direction_role(CounterpartyDocumentRoleSourceV1 source, PartyRole roles, bool allowed)
    {
        Assert.Equal(allowed, CounterpartyDocumentRoleV1.IsAllowed(source, roles));
    }

    [Fact]
    public void One_document_and_cari_is_one_key_and_never_names_the_approver()
    {
        var document = Guid.Parse("8a6f1d2e-0000-4000-8000-000000000010");
        var party = Guid.Parse("8a6f1d2e-0000-4000-8000-000000000020");
        var other = Guid.Parse("8a6f1d2e-0000-4000-8000-000000000030");
        string Key(CounterpartyDocumentRoleSourceV1 source, Guid cari, PartyRole roles) => CounterpartyDocumentRoleV1.IdempotencyKey(source, document, cari, roles);
        Assert.Equal(Key(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, party, PartyRole.Customer),
            Key(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, party, PartyRole.Customer));
        Assert.NotEqual(Key(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, party, PartyRole.Customer),
            Key(CounterpartyDocumentRoleSourceV1.PurchaseOrderApproved, party, PartyRole.Supplier));
        // A revision that moves the document to another cari is another key (the role is added there, never removed here).
        Assert.NotEqual(Key(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, party, PartyRole.Customer),
            Key(CounterpartyDocumentRoleSourceV1.SalesOrderApproved, other, PartyRole.Customer));
        Assert.True(Key(CounterpartyDocumentRoleSourceV1.TollingOrderApproved, party, PartyRole.Tolling | PartyRole.Customer).Length <= 128);
    }

    [Fact]
    public void Adding_never_removes_a_role_and_a_held_role_is_no_change()
    {
        var account = new CompanyPartyAccount(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), PartyRole.Supplier);
        var version = account.Version;
        Assert.True(account.AddRoles(PartyRole.Customer));
        Assert.Equal(PartyRole.Customer | PartyRole.Supplier, account.Roles);
        Assert.Equal(version + 1, account.Version);
        Assert.False(account.AddRoles(PartyRole.Customer));
        Assert.Equal(version + 1, account.Version);
    }
}

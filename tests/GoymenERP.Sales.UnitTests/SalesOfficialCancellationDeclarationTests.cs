using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Invoices;

namespace GoymenERP.Sales.UnitTests;

/// <summary>FNS-D254: an official cancellation is evidence only after two different people.</summary>
public sealed class SalesOfficialCancellationDeclarationTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Invoice = Guid.NewGuid();
    private static readonly string Ettn = Guid.NewGuid().ToString("D");
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Only_a_declaration_confirmed_by_another_person_is_cancellation_evidence()
    {
        var declaration = Entered();
        var port = new DeclaredSalesOfficialCancellationEvidenceReadPortV1(new Declarations(declaration));

        Assert.Equal(SalesOfficialCancellationEvidenceOutcomeV1.NotFound, (await Read(port)).Outcome);

        var self = Assert.Throws<SalesRuleException>(() => declaration.Confirm(1, "SENTETIK-first", Now));
        Assert.Equal(SalesRuleCodes.InvoiceSelfApproval, self.Code);
        Assert.Throws<SalesVersionConflictException>(() => declaration.Confirm(2, "SENTETIK-second", Now));
        declaration.Confirm(1, "SENTETIK-second", Now);

        var answer = await Read(port);
        Assert.Equal(SalesOfficialCancellationEvidenceOutcomeV1.Available, answer.Outcome);
        Assert.True(answer.Evidence!.IsValidFor(Company, Invoice, "SENTETIK-NO", Ettn));
        // The start of the entered day in Turkey.
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 21, 0, 0, TimeSpan.Zero), answer.Evidence.OfficiallyCancelledAtUtc);

        declaration.Withdraw(2, "SENTETIK-first", "SENTETIK wrong date", Now);
        Assert.Equal(SalesOfficialCancellationEvidenceOutcomeV1.NotFound, (await Read(port)).Outcome);
        Assert.Throws<SalesRuleException>(() => declaration.Withdraw(3, "SENTETIK-first", "SENTETIK again", Now));
    }

    [Fact]
    public void A_declaration_needs_a_document_and_a_date()
    {
        Assert.Throws<ArgumentException>(() => SalesOfficialCancellationDeclaration.Enter(Guid.NewGuid(), Company, Invoice, 1,
            "SENTETIK-NO", Ettn, new DateOnly(2026, 12, 23), " ", "SENTETIK-first", Now));
        Assert.Throws<ArgumentException>(() => SalesOfficialCancellationDeclaration.Enter(Guid.NewGuid(), Company, Invoice, 1,
            "SENTETIK-NO", Ettn, default, "SENTETIK-DOC", "SENTETIK-first", Now));
    }

    private static SalesOfficialCancellationDeclaration Entered() => SalesOfficialCancellationDeclaration.Enter(Guid.NewGuid(),
        Company, Invoice, 1, "SENTETIK-NO", Ettn, new DateOnly(2026, 12, 23), "SENTETIK-DOC", "SENTETIK-first", Now);

    private static Task<SalesOfficialCancellationEvidenceAnswerV1> Read(ISalesOfficialCancellationEvidenceReadPortV1 port) =>
        port.ReadAsync(Company, SalesOfficialInvoiceKindV1.Normal, Invoice, "SENTETIK-NO", Ettn);

    private sealed class Declarations(SalesOfficialCancellationDeclaration stored) : ISalesOfficialCancellationDeclarationStoreV1
    {
        public Task<SalesOfficialCancellationDeclaration?> FindActiveDeclarationAsync(SalesOfficialInvoiceKindV1 kind, Guid invoiceId,
            CancellationToken cancellationToken = default) => Task.FromResult(
                stored.Status == SalesOfficialCancellationDeclarationStatus.Withdrawn ? null : stored);

        public Task<SalesStoredCancellationDeclarationV1?> FindDeclarationReplayAsync(SalesDraftWriteEnvelope envelope,
            string requestHash, string commandName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SalesStoredCancellationDeclarationV1> EnterDeclarationAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            SalesOfficialCancellationDeclaration declaration, Func<CancellationToken, Task> fence,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SalesStoredCancellationDeclarationV1?> DecideDeclarationAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            string commandName, Guid declarationId, Action<SalesOfficialCancellationDeclaration, DateTimeOffset> decide,
            Func<CancellationToken, Task> fence, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

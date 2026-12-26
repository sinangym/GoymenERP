using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// KLN-D124/KLN-D129: a source voucher whose source is an employee (EmployeeId, no PartyId) is decided in Onaylarım like a
/// party voucher: the owner's decision read accepts it, the Work source binds it with its employee, and the maker stays
/// excluded. A party voucher keeps its exact digests. SENTETIK facts.
/// </summary>
public sealed partial class AccountingSourceVoucherTests
{
    private static readonly Guid Employee = Guid.Parse("e0000000-0000-4000-8000-0000000124d1");

    private static AccountingSourceVoucherDecisionSourceV1 EmployeeDecisionSource()
    {
        var s = DecisionSource();
        var stored = s.StoredVoucher with { DocumentKind = "employee-advance", PartyId = null, EmployeeId = Employee, OfficialInvoiceNo = null };
        return s with { StoredVoucher = stored, CurrentVoucher = stored with { Status = "AwaitingApproval" } };
    }

    private static AccountingSourceVoucherDecisionDetailV1 EmployeeDetail()
    {
        var s = EmployeeDecisionSource();
        return new(s.CurrentVoucher, s.CreatedAtUtc, false, true, AccountingSourceVoucherServiceV1.SourceVoucherSourceFactsDigest(s),
            AccountingSourceVoucherServiceV1.SourceVoucherPreviewDigest(s.CurrentVoucher, s.CreatedAtUtc, false, true));
    }

    [Fact]
    public async Task An_employee_voucher_is_read_for_decision_and_its_employee_is_a_commercial_fact_of_both_digests()
    {
        var f = new Fixture(); var source = EmployeeDecisionSource(); var reader = new DecisionStore(source);
        var service = new AccountingSourceVoucherServiceV1(reader, f.Commands, f.Authority, f.Company, f.User, new Correlation());

        var answer = await service.ReadDecisionAsync(Invoice, _ => Task.CompletedTask);

        var detail = Assert.IsType<AccountingSourceVoucherDecisionDetailV1>(answer.Resource);
        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        Assert.Equal((null, Employee), (detail.Voucher.PartyId, detail.Voucher.EmployeeId));
        Assert.True(AccountingSourceVoucherDecisionBindingV1.ValidDetail(detail));
        var otherEmployee = source with
        {
            StoredVoucher = source.StoredVoucher with { EmployeeId = Guid.NewGuid() },
            CurrentVoucher = source.CurrentVoucher with { EmployeeId = Guid.NewGuid() },
        };
        Assert.NotEqual(AccountingSourceVoucherServiceV1.SourceVoucherSourceFactsDigest(source),
            AccountingSourceVoucherServiceV1.SourceVoucherSourceFactsDigest(otherEmployee));
        Assert.Contains($"\"employeeId\":\"{Employee:D}\"", JsonSerializer.Serialize(detail.Voucher, DecisionJson), StringComparison.Ordinal);

        // The maker of an employee voucher is refused as for a party voucher.
        f.User.UserId = Maker.ToString("D");
        Assert.Equal(AccountingApiStatus.Denied, (await service.ReadDecisionAsync(Invoice, _ => Task.CompletedTask)).Status);
    }

    [Theory]
    [InlineData("both")] [InlineData("neither")] [InlineData("empty-employee")] [InlineData("current-employee")]
    public async Task A_voucher_without_exactly_one_counterpart_or_with_a_changed_employee_is_unavailable(string fault)
    {
        var f = new Fixture(); var s = EmployeeDecisionSource();
        s = fault switch
        {
            "both" => s with { StoredVoucher = s.StoredVoucher with { PartyId = Guid.NewGuid() }, CurrentVoucher = s.CurrentVoucher with { PartyId = Guid.NewGuid() } },
            "neither" => s with { StoredVoucher = s.StoredVoucher with { EmployeeId = null }, CurrentVoucher = s.CurrentVoucher with { EmployeeId = null } },
            "empty-employee" => s with { StoredVoucher = s.StoredVoucher with { EmployeeId = Guid.Empty }, CurrentVoucher = s.CurrentVoucher with { EmployeeId = Guid.Empty } },
            _ => s with { CurrentVoucher = s.CurrentVoucher with { EmployeeId = Guid.NewGuid() } },
        };
        var service = new AccountingSourceVoucherServiceV1(new DecisionStore(s), f.Commands, f.Authority, f.Company, f.User, new Correlation());

        Assert.Equal(AccountingApiStatus.Unavailable, (await service.ReadDecisionAsync(Invoice, _ => Task.CompletedTask)).Status);
    }

    [Fact]
    public void A_party_voucher_keeps_the_former_source_facts_digest_byte_for_byte()
    {
        var s = DecisionSource(); var v = s.StoredVoucher;
        var former = JsonSerializer.Serialize(new
        {
            Voucher = new
            {
                v.Id, v.CompanyId, v.DocumentKind, v.SourceDocumentId, v.InvoiceId, v.FinalizedVersion, v.SourceActorId,
                v.PartyId, v.DocumentCurrencyId, v.ExchangeRate, v.DocumentDate, v.DueDate, v.MappingVersion,
                v.Lines, v.OfficialInvoiceNo, v.FunctionalPayable,
            },
            s.CreatedAtUtc, s.CommercialAmounts,
        }, DecisionJson);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(former))), AccountingSourceVoucherServiceV1.SourceVoucherSourceFactsDigest(s));
        Assert.DoesNotContain("employeeId", JsonSerializer.Serialize(s.CurrentVoucher, DecisionJson), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_work_source_binds_an_employee_voucher_with_its_employee_and_excludes_its_maker()
    {
        var f = new Fixture(); await using var db = VoucherWorkDb(f); var detail = EmployeeDetail(); var owner = new VoucherWorkOwner(detail);
        var source = new AccountingSourceVoucherWorkInboxSourceV1(db, new(f.Company, f.User, f.Authority), owner);

        var snapshot = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(VoucherContext(), Invoice, default));

        Assert.True(snapshot.Pending);
        var proof = Assert.IsType<WorkSourceVoucherProofV1>(snapshot.SourceVoucherProof);
        Assert.Equal((null, Employee), (proof.PartyId, proof.EmployeeId));
        Assert.True(proof.HasOneCounterpart);
        var label = "Personel " + Employee.ToString("D")[..8];
        Assert.Equal(label, snapshot.Item.DocumentLabel);
        Assert.Equal(["invoice", "source-document", "employee", "currency"], snapshot.Item.References.Select(x => x.Role));
        Assert.Equal((label, (Guid?)Employee), (snapshot.Item.References[2].Label, snapshot.Item.References[2].RecordId));
        Assert.Equal(Maker.ToString("D"), snapshot.Item.PreparedBy);
        Assert.True(snapshot.Item.Excludes(Maker.ToString("D")));
        Assert.True(AccountingSourceVoucherDecisionBindingV1.MatchesDecisionProof(snapshot.Item, proof));
        Assert.True(AccountingSourceVoucherDecisionBindingV1.MatchesDecisionItem(snapshot.Item, detail));
        Assert.False(AccountingSourceVoucherDecisionBindingV1.MatchesDecisionProof(snapshot.Item, proof with { EmployeeId = Guid.NewGuid() }));
        Assert.False(AccountingSourceVoucherDecisionBindingV1.MatchesDecisionProof(snapshot.Item, proof with { PartyId = Employee }));
        Assert.False(AccountingSourceVoucherDecisionBindingV1.MatchesDecisionProof(snapshot.Item, proof with { EmployeeId = null }));
        Assert.DoesNotContain("sourceVoucherProof", JsonSerializer.Serialize(snapshot, DecisionJson), StringComparison.Ordinal);

        var makerContext = new WorkInboxSourceContextV1(Company, Maker.ToString("D"), "SENTETIK-source", null);
        f.User.UserId = Maker.ToString("D");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => source.ReadDecisionAsync(makerContext, Invoice, default));
    }

    [Fact]
    public void Exactly_one_non_empty_counterpart_is_a_valid_proof_counterpart()
    {
        var id = Guid.NewGuid();
        Assert.True(WorkSourceVoucherProofV1.IsOneCounterpart(id, null));
        Assert.True(WorkSourceVoucherProofV1.IsOneCounterpart(null, id));
        Assert.False(WorkSourceVoucherProofV1.IsOneCounterpart(id, id));
        Assert.False(WorkSourceVoucherProofV1.IsOneCounterpart(null, null));
        Assert.False(WorkSourceVoucherProofV1.IsOneCounterpart(Guid.Empty, null));
        Assert.False(WorkSourceVoucherProofV1.IsOneCounterpart(null, Guid.Empty));
    }
}

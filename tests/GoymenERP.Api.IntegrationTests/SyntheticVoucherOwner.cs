using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>M-01: a synthetic ownership record. Without an entry every kind belongs to the ERP, as the older tests assume.</summary>
internal sealed class SyntheticVoucherOwner : IAccountingVoucherOwnerReadPortV1
{
    public Dictionary<string, AccountingVoucherOwnerV1> Kinds { get; } = [];

    public bool Unreadable { get; set; }

    public Task<AccountingVoucherOwnerV1> OwnerOnAsync(Guid companyId, string documentKind, DateOnly documentDate,
        CancellationToken cancellationToken = default) => Unreadable
            ? Task.FromException<AccountingVoucherOwnerV1>(new InvalidOperationException("SENTETIK: the ownership record cannot be read."))
            : Task.FromResult(Kinds.GetValueOrDefault(documentKind, AccountingVoucherOwnerV1.Erp));
}

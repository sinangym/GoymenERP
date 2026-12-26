namespace GoymenERP.Modules.Accounting.Application;

/// <summary>The stored states of a source voucher draft. Closed: its source was cancelled or rejected, or its approver sent it back, before it reached the ledger.</summary>
public static class AccountingSourceVoucherDraftStatusV1
{
    public const int Draft = 1;
    public const int Posted = 2;
    public const int Closed = 3;
}

using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class BankBookRepository(IDbSession db) : RepositoryBase(db), IBankBookRepository
{
    private const string Posted = "t.BankAccountId = @accountId AND t.Status = N'POSTED' AND t.IsDeleted = 0";

    public Task<BankBookHeader?> HeaderAsync(long tenantId, long accountId) =>
        FirstAsync<BankBookHeader?>("""
            SELECT b.Id AS AccountId, b.CompanyId, b.AccountCode, b.AccountName, b.BankName, b.BankBranch, b.AccountNo, b.AccountType, cu.CurrencyCode,
                   b.OpeningDate, co.CompanyName, co.TaxCode AS CompanyTaxCode, co.Address AS CompanyAddress
            FROM pay.BankAccount b JOIN core.Currency cu ON cu.Id = b.CurrencyId JOIN core.Company co ON co.Id = b.CompanyId
            WHERE b.TenantId = @tenantId AND b.Id = @accountId AND b.IsDeleted = 0
            """, new { tenantId, accountId });

    public Task<decimal> BalanceBeforeAsync(long accountId, DateOnly before) =>
        ScalarAsync<decimal>($"""
            SELECT b.OpeningBalance + ISNULL((SELECT SUM(CASE t.Direction WHEN N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                                              WHERE {Posted} AND t.TxnDate < @before), 0)
            FROM pay.BankAccount b WHERE b.Id = @accountId
            """, new { accountId, before });

    public Task<int> CountAsync(long accountId, DateOnly from, DateOnly to) =>
        ScalarAsync<int>($"SELECT COUNT(*) FROM pay.BankTransaction t WHERE {Posted} AND t.TxnDate BETWEEN @from AND @to", new { accountId, from, to });

    public async Task<IReadOnlyList<BankBookLine>> LinesAsync(long accountId, DateOnly from, DateOnly to) =>
        (await QueryAsync<BankBookLine>($"""
            SELECT t.Id AS TxnId, t.TxnDate,
                   CASE WHEN t.CashVoucherId IS NOT NULL THEN N'CASH' WHEN t.ReceiptVoucherId IS NOT NULL THEN N'RECEIPT'
                        WHEN rf.VoucherId IS NOT NULL THEN N'REFUND' WHEN t.PaymentVoucherId IS NOT NULL THEN N'PAYMENT'
                        WHEN t.ReceivableId IS NOT NULL THEN N'RECEIVABLE' END AS DocKind,
                   COALESCE(t.CashVoucherId, t.ReceiptVoucherId, rf.VoucherId, t.PaymentVoucherId, t.ReceivableId) AS DocId,
                   COALESCE(cv.VoucherNo, rv.VoucherNo, frv.VoucherNo, pv.VoucherNo, r.ReceivableNo) AS DocNo,
                   t.Description, t.CounterpartyName, t.Reference,
                   CASE t.Direction WHEN N'IN' THEN t.Amount ELSE 0 END AS InAmount,
                   CASE t.Direction WHEN N'OUT' THEN t.Amount ELSE 0 END AS OutAmount
            FROM pay.BankTransaction t
            LEFT JOIN pay.CashVoucher cv ON cv.Id = t.CashVoucherId
            LEFT JOIN pay.ReceiptVoucher rv ON rv.Id = t.ReceiptVoucherId
            LEFT JOIN pay.ReceiptRefund rf ON rf.BankTransactionId = t.Id LEFT JOIN pay.ReceiptVoucher frv ON frv.Id = rf.VoucherId
            LEFT JOIN pay.PaymentVoucher pv ON pv.Id = t.PaymentVoucherId
            LEFT JOIN fin.Receivable r ON r.Id = t.ReceivableId
            WHERE {Posted} AND t.TxnDate BETWEEN @from AND @to
            ORDER BY t.TxnDate, t.Id
            """, new { accountId, from, to })).ToList();
}

using Conbase.Application.Abstractions;
using Conbase.Application.Accounting;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// General ledger storage and the read-only extraction of posting rows from the documents (gl.* is the only schema written here).
/// Every source query returns signed rows (debit &gt; 0, credit &lt; 0) for documents dated on/after the start date that have no entry with
/// the same (type, id, key) yet – so a run posts each document once whatever how often it runs.
/// </summary>
public sealed partial class GlRepository(IDbSession db) : RepositoryBase(db), IGlRepository
{
    /// <summary>Vietnam calendar date of a UTC datetime2 column (cancel/approve times are stored in UTC).</summary>
    private static string Vn(string col) => $"CAST(DATEADD(HOUR, 7, {col}) AS date)";

    private static string NotPosted(string type, string id, string key) =>
        $"NOT EXISTS (SELECT 1 FROM gl.JournalEntry je WHERE je.CompanyId = @companyId AND je.SourceType = N'{type}' AND je.SourceId = {id} AND je.SourceKey = {key})";

    private static string BankRole(string b) =>
        $"CASE WHEN {b}.AccountType = N'CASH' THEN CASE WHEN {b}.CurrencyId <> @baseCurrencyId THEN N'CASH_FX' ELSE N'CASH' END " +
        $"ELSE CASE WHEN {b}.CurrencyId <> @baseCurrencyId THEN N'BANK_FX' ELSE N'BANK' END END";

    private static string Fx(string currencyExpr) => $"CAST(CASE WHEN {currencyExpr} IS NOT NULL AND {currencyExpr} <> @baseCurrencyId THEN 1 ELSE 0 END AS bit)";

    /// <summary>"Not convertible" flag (0) and the document currency when it is foreign (V057: converted at the company's rate).</summary>
    private static string Cur(string currencyExpr) =>
        $"CAST(0 AS bit), CAST(CASE WHEN {currencyExpr} IS NOT NULL AND {currencyExpr} <> @baseCurrencyId THEN {currencyExpr} END AS bigint), CAST(NULL AS decimal(19,4)), CAST(NULL AS bigint)";

    /// <summary>Same as <see cref="Cur"/> for a settlement through a bank / cash account, flagged "not convertible" when the debt is in another currency
    /// than the account (the voucher amount is in the debt's currency, the bank book in the account's: the ledger would mix them).</summary>
    private static string Settle(string bankCurrency, string debtCurrency) =>
        $"CAST(CASE WHEN ISNULL({debtCurrency}, @baseCurrencyId) <> {bankCurrency} THEN 1 ELSE 0 END AS bit), " +
        $"CAST(CASE WHEN {bankCurrency} <> @baseCurrencyId THEN {bankCurrency} END AS bigint), CAST(NULL AS decimal(19,4)), CAST(NULL AS bigint)";

    /// <summary>Currency of a payable: its supplier invoice's order, else its contract (NULL = base currency).</summary>
    private const string PayableCur = "COALESCE((SELECT o.CurrencyId FROM fin.ApInvoice ai JOIN pur.PurchaseOrder o ON o.Id = ai.PoId WHERE ai.Id = p.ApInvoiceId), " +
        "(SELECT c.CurrencyId FROM ctr.Contract c WHERE c.Id = p.ContractId))";

    /// <summary>Currency of a receivable: its contract (NULL = base currency).</summary>
    private static string ReceivableCur(string r) => $"(SELECT c.CurrencyId FROM ctr.Contract c WHERE c.Id = {r}.ContractId)";

    private const string NoCur = "CAST(0 AS bit), CAST(NULL AS bigint), CAST(NULL AS decimal(19,4)), CAST(NULL AS bigint)";

    private const string CashCountOf = "EXISTS (SELECT 1 FROM pay.CashCount cc WHERE cc.SettlementVoucherId = v.Id AND cc.IsDeleted = 0)";

    private static readonly string InRole = $"""
        CASE v.Category WHEN N'INTEREST' THEN N'FIN_INCOME' WHEN N'LOAN_IN' THEN N'LOAN' WHEN N'CAPITAL' THEN N'OWNER_CAPITAL'
             WHEN N'DEPOSIT_RETURN' THEN N'DEPOSIT' WHEN N'TAX_REFUND' THEN N'TAX_REFUND' WHEN N'ASSET_SALE' THEN N'OTHER_INCOME'
             ELSE CASE WHEN {CashCountOf} THEN N'SURPLUS' ELSE N'OTHER_INCOME' END END
        """;

    /// <summary>D2-4: loan interest (LOAN_INTEREST) is a finance cost – the account the company maps to INTEREST_EXPENSE (635x of its chart), never 811;
    /// without that mapping the voucher is reported (ROLE_MISSING), not posted.</summary>
    private static readonly string OutRole = $"""
        CASE v.Category WHEN N'BANK_FEE' THEN N'BANK_FEE' WHEN N'LOAN_REPAY' THEN N'LOAN' WHEN N'TAX' THEN N'TAX_PAYABLE' WHEN N'SALARY' THEN N'PAYROLL'
             WHEN N'LOAN_INTEREST' THEN N'INTEREST_EXPENSE'
             WHEN N'DEPOSIT' THEN N'DEPOSIT' ELSE CASE WHEN {CashCountOf} THEN N'SHORTAGE' ELSE N'OTHER_EXPENSE' END END
        """;

    private const string Cols = "SourceType, SourceId, SourceKey, EntryDate, SourceNo, Description, Role, Amount, PartnerId, ProjectId, BankAccountId, [Foreign], CurrencyId, FxAmount, RateCurrencyId";

    private static string SourcesSql() => $"""
        -- Sales invoices: other sales → receivable, revenue, output VAT; contract invoices → output VAT only (the claim carries the work value).
        SELECT N'AR_INVOICE', i.Id, N'POST', i.InvoiceDate, i.InvoiceNo, LEFT(N'Hóa đơn bán ra ' + i.InvoiceNo + ISNULL(N' – ' + pt.PartnerName, N''), 500),
               x.Role, x.Amount, i.PartnerId, i.ProjectId, CAST(NULL AS bigint), {Cur("ct.CurrencyId")}
        FROM fin.ArInvoice i LEFT JOIN ctr.Contract ct ON ct.Id = i.ContractId LEFT JOIN core.Partner pt ON pt.Id = i.PartnerId
        CROSS APPLY (VALUES (N'AR', CASE WHEN i.ContractId IS NULL THEN i.TotalAmount ELSE i.VatAmount END),
                            (N'REVENUE', CASE WHEN i.ContractId IS NULL THEN -i.SubtotalAmount ELSE 0 END),
                            (N'VAT_OUT', -i.VatAmount)) x(Role, Amount)
        WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.InvoiceDate >= @start
          AND (i.Status IN (N'POSTED', N'REPLACED') OR (i.Status = N'CANCELLED' AND i.PostedAt IS NOT NULL))
          AND {NotPosted("AR_INVOICE", "i.Id", "N'POST'")}
        UNION ALL
        -- Certified payment claims. Receivable: progress billing (337) to the customer net of deductions and of what the investor cut at certification
        -- (VAT comes with the sales invoice; advance recovery and retention stay in 131). Payable: the subcontractor's work accrued
        -- at acceptance (335) becomes a payable with input VAT; deductions lower the project cost.
        SELECT N'PAYMENT_CLAIM', c.Id, N'POST', ISNULL(c.CertifiedDate, c.ClaimDate), c.ClaimNo,
               LEFT(CASE c.Direction WHEN N'RECEIVABLE' THEN N'Xác nhận thanh toán khối lượng ' ELSE N'Đề nghị thanh toán thầu phụ ' END + c.ClaimNo
                    + ISNULL(N' – ' + pt.PartnerName, N''), 500),
               x.Role, x.Amount, ct.PartnerId, c.ProjectId, CAST(NULL AS bigint), {Cur("ct.CurrencyId")}
        FROM acp.PaymentClaim c JOIN ctr.Contract ct ON ct.Id = c.ContractId LEFT JOIN core.Partner pt ON pt.Id = ct.PartnerId
        CROSS APPLY (SELECT * FROM (VALUES
              (N'RECEIVABLE', N'AR', c.GrossAmount - c.Deductions - (c.NetAmount - ISNULL(c.CertifiedAmount, c.NetAmount))),
              (N'RECEIVABLE', N'REVENUE', c.Deductions + (c.NetAmount - ISNULL(c.CertifiedAmount, c.NetAmount))), (N'RECEIVABLE', N'PROGRESS_BILLING', -c.GrossAmount),
              (N'PAYABLE', N'ACCRUED_COST', c.GrossAmount), (N'PAYABLE', N'VAT_IN', c.VatAmount),
              (N'PAYABLE', N'AP', -(c.GrossAmount - c.Deductions + c.VatAmount)), (N'PAYABLE', N'WIP_SUBCONTRACT', -c.Deductions)) v(Dir, Role, Amount)
              WHERE v.Dir = c.Direction) x
        WHERE c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND c.Status = N'CERTIFIED'
          AND ISNULL(c.CertifiedDate, c.ClaimDate) >= @start AND {NotPosted("PAYMENT_CLAIM", "c.Id", "N'POST'")}
        UNION ALL
        -- Project cost ledger rows that have no document of their own here (append-only: a reversal row posts its own negative entry).
        SELECT N'PROJECT_LEDGER', l.Id, N'POST', l.EntryDate, LEFT(l.SourceType + N' #' + CAST(l.SourceId AS nvarchar(20)), 60),
               LEFT(ISNULL(l.Description, l.SourceType), 500), x.Role, x.Amount, l.PartnerId, l.ProjectId, CAST(NULL AS bigint), {Cur("pj.CurrencyId")}
        FROM fin.ProjectLedger l LEFT JOIN pay.CashVoucher v ON l.SourceType = N'CASH_VOUCHER' AND v.Id = l.SourceId LEFT JOIN prj.Project pj ON pj.Id = l.ProjectId
        CROSS APPLY (SELECT * FROM (VALUES
              (CASE WHEN l.SourceType = N'ACCEPTANCE' AND l.Category = N'COST' THEN 1 END, N'WIP_SUBCONTRACT', l.Amount),
              (CASE WHEN l.SourceType = N'ACCEPTANCE' AND l.Category = N'COST' THEN 1 END, N'ACCRUED_COST', -l.Amount),
              (CASE WHEN l.SourceType = N'ACCEPTANCE' AND l.Category = N'REVENUE' THEN 1 END, N'PROGRESS_BILLING', l.Amount),
              (CASE WHEN l.SourceType = N'ACCEPTANCE' AND l.Category = N'REVENUE' THEN 1 END, N'REVENUE', -l.Amount),
              (CASE WHEN l.SourceType = N'EQUIPMENT' THEN 1 END, N'WIP_MACHINE', l.Amount),
              (CASE WHEN l.SourceType = N'EQUIPMENT' THEN 1 END, N'ACCRUED_COST', -l.Amount),
              (CASE WHEN l.SourceType = N'LABOR' THEN 1 END, N'WIP_LABOR', l.Amount),
              (CASE WHEN l.SourceType = N'LABOR' THEN 1 END, N'PAYROLL', -l.Amount),
              -- D6-04: piece-rate crew labour is owed to the crew / subcontractor (not payroll): accrued until it is paid
              (CASE WHEN l.SourceType = N'CREW_LABOR' THEN 1 END, N'WIP_LABOR', l.Amount),
              (CASE WHEN l.SourceType = N'CREW_LABOR' THEN 1 END, N'ACCRUED_COST', -l.Amount),
              (CASE WHEN l.SourceType = N'CASH_VOUCHER' THEN 1 END, N'WIP_OTHER', l.Amount),
              (CASE WHEN l.SourceType = N'CASH_VOUCHER' THEN 1 END, {OutRole}, -l.Amount)) r(Ok, Role, Amount) WHERE r.Ok = 1) x
        WHERE l.TenantId = @tenantId AND l.CompanyId = @companyId AND l.Stage = N'INCURRED' AND l.EntryDate >= @start
          AND l.SourceType IN (N'ACCEPTANCE', N'EQUIPMENT', N'LABOR', N'CREW_LABOR', N'CASH_VOUCHER')
          AND {NotPosted("PROJECT_LEDGER", "l.Id", "N'POST'")}
        UNION ALL
        -- Supplier invoices: with an order the goods were received into stock against "received not invoiced"; without, the cost goes to the project.
        SELECT N'AP_INVOICE', i.Id, N'POST', i.InvoiceDate, i.InvoiceNo, LEFT(N'Hóa đơn mua vào ' + i.InvoiceNo + ISNULL(N' – ' + pt.PartnerName, N''), 500),
               x.Role, x.Amount, i.PartnerId, i.ProjectId, CAST(NULL AS bigint), {Cur("po.CurrencyId")}
        FROM fin.ApInvoice i LEFT JOIN pur.PurchaseOrder po ON po.Id = i.PoId LEFT JOIN core.Partner pt ON pt.Id = i.PartnerId
        CROSS APPLY (VALUES (CASE WHEN i.PoId IS NULL THEN N'WIP_OTHER' ELSE N'GRNI' END, i.SubtotalAmount), (N'VAT_IN', i.VatAmount),
                            (N'AP', -i.TotalAmount)) x(Role, Amount)
        WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0 AND i.InvoiceDate >= @start AND i.Status IN (N'POSTED', N'CANCELLED')
          AND EXISTS (SELECT 1 FROM fin.Payable p WHERE p.ApInvoiceId = i.Id AND p.SourceType = N'AP_INVOICE')
          AND {NotPosted("AP_INVOICE", "i.Id", "N'POST'")}
        UNION ALL
        -- Approved expense requests: project cost or overhead, input VAT, payable to the supplier.
        SELECT N'EXPENSE', e.Id, N'POST', ISNULL(e.ExpenseDate, e.RequestDate), e.RequestNo, LEFT(N'Chi phí ' + e.RequestNo + N' – ' + e.Description, 500),
               x.Role, x.Amount, p.PartnerId, e.ProjectId, CAST(NULL AS bigint), {NoCur}
        FROM fin.ExpenseRequest e JOIN fin.Payable p ON p.Id = e.PayableId
        CROSS APPLY (VALUES (CASE WHEN e.ProjectId IS NULL THEN N'ADMIN_EXPENSE' ELSE N'WIP_OTHER' END, e.SubtotalAmount), (N'VAT_IN', e.VatAmount),
                            (N'AP', -e.TotalAmount)) x(Role, Amount)
        WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.IsDeleted = 0 AND e.Status IN (N'APPROVED', N'CANCELLED')
          AND ISNULL(e.ExpenseDate, e.RequestDate) >= @start AND {NotPosted("EXPENSE", "e.Id", "N'POST'")}
        UNION ALL
        -- Payment vouchers (confirmed payment orders): the payable is settled from the bank / cash account.
        SELECT N'PAYMENT_VOUCHER', pv.Id, N'POST', pv.VoucherDate, pv.VoucherNo, LEFT(N'Phiếu chi ' + pv.VoucherNo + ISNULL(N' – ' + pt.PartnerName, N''), 500),
               x.Role, x.Amount, p.PartnerId, x.ProjectId, x.BankId, {Settle("b.CurrencyId", PayableCur)}
        FROM pay.PaymentVoucher pv JOIN pay.PaymentOrder po ON po.Id = pv.PaymentOrderId JOIN fin.Payable p ON p.Id = po.PayableId
        JOIN pay.BankAccount b ON b.Id = po.BankAccountId LEFT JOIN core.Partner pt ON pt.Id = p.PartnerId
        CROSS APPLY (VALUES (N'AP', pv.Amount, p.ProjectId, CAST(NULL AS bigint)), ({BankRole("b")}, -pv.Amount, CAST(NULL AS bigint), b.Id)) x(Role, Amount, ProjectId, BankId)
        WHERE pv.TenantId = @tenantId AND pv.CompanyId = @companyId AND pv.IsDeleted = 0 AND pv.Status = N'POSTED' AND pv.VoucherDate >= @start
          AND {NotPosted("PAYMENT_VOUCHER", "pv.Id", "N'POST'")}
        UNION ALL
        -- Receipts: money in; receivables settled at creation; the rest is the customer's advance (or "unknown payer" without a customer).
        SELECT N'RECEIPT_VOUCHER', rv.Id, N'POST', rv.ReceiptDate, rv.VoucherNo, LEFT(N'Phiếu thu ' + rv.VoucherNo + ISNULL(N' – ' + pt.PartnerName, N''), 500),
               x.Role, x.Amount, x.PartnerId, x.ProjectId, x.BankId, {Settle("b.CurrencyId", "rc.CurrencyId")}
        FROM pay.ReceiptVoucher rv JOIN pay.BankAccount b ON b.Id = rv.BankAccountId LEFT JOIN core.Partner pt ON pt.Id = rv.PartnerId
        CROSS APPLY (SELECT ISNULL((SELECT TOP (1) ISNULL({ReceivableCur("r")}, @baseCurrencyId) FROM pay.ReceiptAllocation a
                     JOIN fin.Receivable r ON r.Id = a.ReceivableId WHERE a.VoucherId = rv.Id
                     AND ISNULL({ReceivableCur("r")}, @baseCurrencyId) <> b.CurrencyId), b.CurrencyId) AS CurrencyId) rc
        CROSS APPLY (SELECT ISNULL(SUM(a.Amount), 0) AS Initial FROM pay.ReceiptAllocation a WHERE a.VoucherId = rv.Id AND a.AllocatedAt IS NULL) ia
        CROSS APPLY (
            SELECT {BankRole("b")} AS Role, rv.Amount AS Amount, CAST(NULL AS bigint) AS PartnerId, CAST(NULL AS bigint) AS ProjectId, b.Id AS BankId
            UNION ALL
            SELECT N'AR', -a.Amount, r.PartnerId, r.ProjectId, NULL FROM pay.ReceiptAllocation a JOIN fin.Receivable r ON r.Id = a.ReceivableId
            WHERE a.VoucherId = rv.Id AND a.AllocatedAt IS NULL
            UNION ALL
            SELECT CASE WHEN rv.PartnerId IS NULL THEN N'UNIDENTIFIED_RECEIPT' ELSE N'AR' END, -(rv.Amount - ia.Initial), rv.PartnerId, NULL, NULL
            WHERE rv.Amount > ia.Initial) x
        WHERE rv.TenantId = @tenantId AND rv.CompanyId = @companyId AND rv.IsDeleted = 0 AND rv.Status IN (N'POSTED', N'CANCELLED') AND rv.ReceiptDate >= @start
          AND {NotPosted("RECEIPT_VOUCHER", "rv.Id", "N'POST'")}
        UNION ALL
        -- Later allocation of a receipt to another customer's receivable / from "unknown payer" (same customer: no ledger effect, no entry).
        SELECT N'RECEIPT_VOUCHER', rv.Id, N'AL' + CAST(a.Id AS nvarchar(18)), {Vn("a.AllocatedAt")}, rv.VoucherNo,
               LEFT(N'Phân bổ phiếu thu ' + rv.VoucherNo + N' cho ' + r.ReceivableNo, 500), x.Role, x.Amount, x.PartnerId, x.ProjectId, CAST(NULL AS bigint),
               {Settle("b.CurrencyId", ReceivableCur("r"))}
        FROM pay.ReceiptAllocation a JOIN pay.ReceiptVoucher rv ON rv.Id = a.VoucherId JOIN fin.Receivable r ON r.Id = a.ReceivableId
        JOIN pay.BankAccount b ON b.Id = rv.BankAccountId
        CROSS APPLY (VALUES (CASE WHEN rv.PartnerId IS NULL THEN N'UNIDENTIFIED_RECEIPT' ELSE N'AR' END, a.Amount, rv.PartnerId, CAST(NULL AS bigint)),
                            (N'AR', -a.Amount, r.PartnerId, r.ProjectId)) x(Role, Amount, PartnerId, ProjectId)
        WHERE rv.TenantId = @tenantId AND rv.CompanyId = @companyId AND rv.IsDeleted = 0 AND rv.Status IN (N'POSTED', N'CANCELLED')
          AND a.AllocatedAt IS NOT NULL AND {Vn("a.AllocatedAt")} >= @start AND (rv.PartnerId IS NULL OR rv.PartnerId <> r.PartnerId)
          AND {NotPosted("RECEIPT_VOUCHER", "rv.Id", "N'AL' + CAST(a.Id AS nvarchar(18))")}
        UNION ALL
        -- Refund of the unallocated part of a receipt.
        SELECT N'RECEIPT_VOUCHER', rv.Id, N'RF' + CAST(f.Id AS nvarchar(18)), f.RefundDate, rv.VoucherNo, LEFT(N'Hoàn trả tiền thu ' + rv.VoucherNo, 500),
               x.Role, x.Amount, x.PartnerId, CAST(NULL AS bigint), x.BankId, {Cur("b.CurrencyId")}
        FROM pay.ReceiptRefund f JOIN pay.ReceiptVoucher rv ON rv.Id = f.VoucherId JOIN pay.BankTransaction t ON t.Id = f.BankTransactionId
        JOIN pay.BankAccount b ON b.Id = t.BankAccountId
        CROSS APPLY (VALUES (CASE WHEN rv.PartnerId IS NULL THEN N'UNIDENTIFIED_RECEIPT' ELSE N'AR' END, f.Amount, rv.PartnerId, CAST(NULL AS bigint)),
                            ({BankRole("b")}, -f.Amount, CAST(NULL AS bigint), b.Id)) x(Role, Amount, PartnerId, BankId)
        WHERE rv.TenantId = @tenantId AND rv.CompanyId = @companyId AND rv.IsDeleted = 0 AND rv.Status IN (N'POSTED', N'CANCELLED') AND f.RefundDate >= @start
          AND {NotPosted("RECEIPT_VOUCHER", "rv.Id", "N'RF' + CAST(f.Id AS nvarchar(18))")}
        UNION ALL
        -- Other receipts / payments by category; a transfer moves money between two own accounts.
        -- A transfer between a VND and a foreign-currency account (V058) is valued by its VND side; the foreign account keeps its original amount
        -- (the closing revaluation settles the difference). Between two foreign currencies (E16) it is valued at the rate of the currency sent and each
        -- account keeps its own original amount. Without the amount received recorded (vouchers before V058) it stays "not convertible".
        SELECT N'CASH_VOUCHER', v.Id, N'POST', v.VoucherDate, v.VoucherNo, LEFT(v.VoucherNo + N' – ' + v.Description, 500),
               x.Role, x.Amount, v.PartnerId, CAST(NULL AS bigint), x.BankId,
               CAST(CASE WHEN k.IsCross = 1 AND k.Conv = 0 THEN 1 ELSE 0 END AS bit),
               CAST(CASE WHEN k.Conv IN (1, 2) THEN x.CurId WHEN b.CurrencyId <> @baseCurrencyId THEN b.CurrencyId END AS bigint),
               CAST(CASE WHEN k.Conv IN (1, 2) THEN x.Fx END AS decimal(19,4)), CAST(CASE WHEN k.Conv = 2 THEN b.CurrencyId END AS bigint)
        FROM pay.CashVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId LEFT JOIN pay.BankAccount tb ON tb.Id = v.TargetAccountId
        CROSS APPLY (SELECT CASE WHEN tb.Id IS NOT NULL AND tb.CurrencyId <> b.CurrencyId THEN 1 ELSE 0 END AS IsCross,
                            CASE WHEN tb.Id IS NOT NULL AND tb.CurrencyId <> b.CurrencyId AND v.TargetAmount IS NOT NULL
                                  AND (b.CurrencyId = @baseCurrencyId OR tb.CurrencyId = @baseCurrencyId) THEN 1
                                 WHEN tb.Id IS NOT NULL AND tb.CurrencyId <> b.CurrencyId AND v.TargetAmount IS NOT NULL THEN 2 ELSE 0 END AS Conv,
                            CASE WHEN b.CurrencyId = @baseCurrencyId THEN v.Amount ELSE v.TargetAmount END AS Vnd) k
        CROSS APPLY (SELECT * FROM (VALUES
              (CASE WHEN v.Direction = N'IN' THEN 1 END, {BankRole("b")}, v.Amount, b.Id, CAST(NULL AS bigint), CAST(NULL AS decimal(19,4))),
              (CASE WHEN v.Direction = N'IN' THEN 1 END, {InRole}, -v.Amount, CAST(NULL AS bigint), CAST(NULL AS bigint), CAST(NULL AS decimal(19,4))),
              (CASE WHEN v.Direction = N'OUT' AND v.Category <> N'TRANSFER' THEN 1 END, {OutRole}, v.Amount, CAST(NULL AS bigint), CAST(NULL AS bigint),
               CAST(NULL AS decimal(19,4))),
              (CASE WHEN v.Direction = N'OUT' AND v.Category = N'TRANSFER' THEN 1 END, {BankRole("tb")}, CASE WHEN k.Conv = 1 THEN k.Vnd ELSE v.Amount END,
               tb.Id, CASE WHEN tb.CurrencyId <> @baseCurrencyId THEN tb.CurrencyId END, CASE WHEN tb.CurrencyId <> @baseCurrencyId THEN v.TargetAmount END),
              (CASE WHEN v.Direction = N'OUT' THEN 1 END, {BankRole("b")}, -CASE WHEN k.Conv = 1 THEN k.Vnd ELSE v.Amount END, b.Id,
               CASE WHEN b.CurrencyId <> @baseCurrencyId THEN b.CurrencyId END, CASE WHEN b.CurrencyId <> @baseCurrencyId THEN -v.Amount END))
              r(Ok, Role, Amount, BankId, CurId, Fx) WHERE r.Ok = 1) x
        WHERE v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0 AND v.Status IN (N'POSTED', N'CANCELLED') AND v.VoucherDate >= @start
          AND {NotPosted("CASH_VOUCHER", "v.Id", "N'POST'")}
        UNION ALL
        -- Bank transactions entered by hand (no voucher): a legacy receipt settles its receivable; others wait in a suspense account for the accountant.
        SELECT N'BANK_TXN', t.Id, N'POST', t.TxnDate, LEFT(b.AccountCode + N' ' + ISNULL(t.Reference, CAST(t.Id AS nvarchar(20))), 60),
               LEFT(N'Giao dịch ' + b.AccountCode + N' – ' + ISNULL(t.Description, N''), 500), x.Role, x.Amount, x.PartnerId, x.ProjectId, x.BankId, {Cur("b.CurrencyId")}
        FROM pay.BankTransaction t JOIN pay.BankAccount b ON b.Id = t.BankAccountId LEFT JOIN fin.Receivable r ON r.Id = t.ReceivableId
        CROSS APPLY (SELECT * FROM (VALUES
              (CASE WHEN t.Direction = N'IN' THEN 1 END, {BankRole("b")}, t.Amount, CAST(NULL AS bigint), CAST(NULL AS bigint), b.Id),
              (CASE WHEN t.Direction = N'IN' THEN 1 END, CASE WHEN r.Id IS NULL THEN N'BANK_SUSPENSE_IN' ELSE N'AR' END, -t.Amount, r.PartnerId, r.ProjectId,
                   CAST(NULL AS bigint)),
              (CASE WHEN t.Direction = N'OUT' THEN 1 END, N'BANK_SUSPENSE_OUT', t.Amount, CAST(NULL AS bigint), CAST(NULL AS bigint), CAST(NULL AS bigint)),
              (CASE WHEN t.Direction = N'OUT' THEN 1 END, {BankRole("b")}, -t.Amount, CAST(NULL AS bigint), CAST(NULL AS bigint), b.Id))
              s(Ok, Role, Amount, PartnerId, ProjectId, BankId) WHERE s.Ok = 1) x
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0 AND t.Status IN (N'POSTED', N'VOID') AND t.TxnDate >= @start
          AND t.PaymentVoucherId IS NULL AND t.ReceiptVoucherId IS NULL AND t.CashVoucherId IS NULL
          AND NOT EXISTS (SELECT 1 FROM pay.ReceiptRefund f WHERE f.BankTransactionId = t.Id)
          AND {NotPosted("BANK_TXN", "t.Id", "N'POST'")}
        UNION ALL
        -- Posted stock documents at their actual (moving average) value; transfers stay inside the stock account and post nothing.
        -- V118 (BAD-022): a REVALUATION (settlement price variance of goods still in stock) moves the variance the supplier invoice left on
        -- "received not invoiced" into the stock account, against the supplier.
        -- On a foreign-currency order (V057) the stock is already in VND (order price × rate of the receipt date) and the "received not invoiced"
        -- line keeps the order-currency amount, so the supplier invoice clears it in that currency and the closing settles the rate difference.
        -- Receipts posted before that (stock valued at the raw order price) stay "not convertible".
        SELECT N'STOCK_DOC', d.Id, N'POST', d.DocDate, d.DocNo, LEFT(N'Phiếu kho ' + d.DocNo, 500), x.Role, x.Amount, x.PartnerId, x.ProjectId,
               CAST(NULL AS bigint), CAST(CASE WHEN fx.CurrencyId IS NOT NULL AND fx.Legacy = 1 THEN 1 ELSE 0 END AS bit),
               CASE WHEN x.Role = N'GRNI' THEN fx.CurrencyId END, CASE WHEN x.Role = N'GRNI' AND fx.CurrencyId IS NOT NULL THEN x.Fx END, CAST(NULL AS bigint)
        FROM inv.StockDocument d LEFT JOIN pur.PurchaseOrder po ON po.Id = d.PoId
        CROSS APPLY (SELECT ISNULL(SUM(sl.ValueIn - sl.ValueOut), 0) AS Value FROM inv.StockDocumentLine dl JOIN inv.StockLedger sl ON sl.DocumentLineId = dl.Id
                     WHERE dl.DocumentId = d.Id) val
        CROSS APPLY (SELECT CASE WHEN po.CurrencyId <> @baseCurrencyId AND d.DocType IN (N'RECEIPT', N'RETURN_TO_SUPPLIER') THEN po.CurrencyId END AS CurrencyId,
                     (SELECT ROUND(ISNULL(SUM(ABS(ISNULL(dl.EntryQuantity, dl.Quantity)) * pl.UnitPrice), 0), 4) FROM inv.StockDocumentLine dl
                      JOIN pur.PurchaseOrderLine pl ON pl.Id = dl.PoLineId WHERE dl.DocumentId = d.Id) AS Amount,
                     CASE WHEN EXISTS (SELECT 1 FROM inv.StockDocument rd JOIN inv.StockDocumentLine rl ON rl.DocumentId = rd.Id
                          JOIN pur.PurchaseOrderLine pl ON pl.Id = rl.PoLineId WHERE rd.PoId = d.PoId AND rd.DocType = N'RECEIPT' AND rd.Status = N'POSTED'
                          AND pl.UnitPrice <> 0 AND rl.UnitCost = pl.UnitPrice) THEN 1 ELSE 0 END AS Legacy) fx
        CROSS APPLY (VALUES (N'MATERIAL', val.Value, CAST(NULL AS bigint), CAST(NULL AS bigint), CAST(NULL AS decimal(19,4))),
              (CASE WHEN d.DocType IN (N'RECEIPT', N'RETURN_TO_SUPPLIER', N'REVALUATION') THEN N'GRNI'
                    WHEN d.DocType IN (N'ISSUE', N'RETURN_FROM_SITE') OR d.ProjectId IS NOT NULL THEN N'WIP_MATERIAL'
                    WHEN val.Value > 0 THEN N'SURPLUS' ELSE N'SHORTAGE' END,
               -val.Value, CASE WHEN d.DocType IN (N'RECEIPT', N'RETURN_TO_SUPPLIER', N'REVALUATION') THEN ISNULL(po.SupplierPartnerId, d.PartnerId) END,
               CASE WHEN d.DocType NOT IN (N'RECEIPT', N'RETURN_TO_SUPPLIER', N'REVALUATION') THEN d.ProjectId END,
               CASE WHEN d.DocType = N'RECEIPT' THEN -fx.Amount ELSE fx.Amount END)) x(Role, Amount, PartnerId, ProjectId, Fx)
        WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND d.Status = N'POSTED' AND d.DocDate >= @start
          AND d.DocType NOT IN (N'TRANSFER_OUT', N'TRANSFER_IN') AND {NotPosted("STOCK_DOC", "d.Id", "N'POST'")}
        UNION ALL
        -- Depreciation runs: the projects' share (when posted to projects) to their cost, the rest to overhead; credit accumulated depreciation.
        SELECT N'DEPRECIATION_RUN', dr.Id, N'POST', fp.EndDate, LEFT(N'KH ' + fp.PeriodCode, 60), LEFT(N'Trích khấu hao TSCĐ kỳ ' + fp.PeriodCode, 500),
               x.Role, x.Amount, CAST(NULL AS bigint), x.ProjectId, CAST(NULL AS bigint), {NoCur}
        FROM eqp.DepreciationRun dr JOIN core.FiscalPeriod fp ON fp.Id = dr.FiscalPeriodId
        CROSS APPLY (SELECT CASE WHEN dr.PostToProjects = 1 THEN ISNULL((SELECT SUM(da.Amount) FROM eqp.DepreciationAllocation da
                     JOIN eqp.Depreciation dp ON dp.Id = da.DepreciationId WHERE dp.RunId = dr.Id), 0) ELSE 0 END AS ToProjects) pa
        CROSS APPLY (
            SELECT N'WIP_MACHINE' AS Role, SUM(da.Amount) AS Amount, da.ProjectId AS ProjectId FROM eqp.DepreciationAllocation da
            JOIN eqp.Depreciation dp ON dp.Id = da.DepreciationId WHERE dp.RunId = dr.Id AND dr.PostToProjects = 1 GROUP BY da.ProjectId
            UNION ALL SELECT N'DEPR_EXPENSE', dr.TotalAmount - pa.ToProjects, NULL
            UNION ALL SELECT N'ACCUM_DEPR', -dr.TotalAmount, NULL) x
        WHERE dr.TenantId = @tenantId AND dr.CompanyId = @companyId AND dr.Status IN (N'POSTED', N'CANCELLED') AND fp.EndDate >= @start
          AND {NotPosted("DEPRECIATION_RUN", "dr.Id", "N'POST'")}
        """;

    /// <summary>Documents cancelled / voided / replaced after they were posted, with the date the cancellation counts on.</summary>
    private static readonly string CancelledSql = $"""
        SELECT N'AR_INVOICE' AS SourceType, i.Id AS SourceId,
               CASE WHEN i.Status = N'REPLACED' THEN ISNULL((SELECT MIN({Vn("rp.PostedAt")}) FROM fin.ArInvoice rp WHERE rp.OriginalInvoiceId = i.Id
                    AND rp.InvoiceKind = N'REPLACEMENT' AND rp.PostedAt IS NOT NULL), {Vn("i.UpdatedAt")}) ELSE {Vn("ISNULL(i.UpdatedAt, i.CreatedAt)")} END AS CancelDate
        FROM fin.ArInvoice i WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND (i.Status = N'REPLACED' OR (i.Status = N'CANCELLED' AND i.PostedAt IS NOT NULL))
        UNION ALL SELECT N'AP_INVOICE', i.Id, {Vn("ISNULL(i.UpdatedAt, i.CreatedAt)")} FROM fin.ApInvoice i
        WHERE i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.Status = N'CANCELLED'
        UNION ALL SELECT N'EXPENSE', e.Id, {Vn("ISNULL(e.UpdatedAt, e.CreatedAt)")} FROM fin.ExpenseRequest e
        WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Status = N'CANCELLED' AND e.PayableId IS NOT NULL
        UNION ALL SELECT N'RECEIPT_VOUCHER', rv.Id, {Vn("ISNULL(rv.CancelledAt, rv.UpdatedAt)")} FROM pay.ReceiptVoucher rv
        WHERE rv.TenantId = @tenantId AND rv.CompanyId = @companyId AND rv.Status = N'CANCELLED'
        UNION ALL SELECT N'CASH_VOUCHER', v.Id, {Vn("ISNULL(v.CancelledAt, v.UpdatedAt)")} FROM pay.CashVoucher v
        WHERE v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.Status = N'CANCELLED'
        UNION ALL SELECT N'BANK_TXN', t.Id, {Vn("ISNULL(t.UpdatedAt, t.CreatedAt)")} FROM pay.BankTransaction t
        WHERE t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.Status = N'VOID'
        UNION ALL SELECT N'DEPRECIATION_RUN', dr.Id, {Vn("ISNULL(dr.CancelledAt, dr.CreatedAt)")} FROM eqp.DepreciationRun dr
        WHERE dr.TenantId = @tenantId AND dr.CompanyId = @companyId AND dr.Status = N'CANCELLED'
        """;

    private async Task<long> BaseCurrencyIdAsync(long companyId) =>
        await ScalarAsync<long>("SELECT BaseCurrencyId FROM core.Company WHERE Id = @companyId", new { companyId });

    public async Task<IReadOnlyList<GlSourceLine>> SourceLinesAsync(long tenantId, long companyId, DateOnly start)
    {
        var baseCurrencyId = await BaseCurrencyIdAsync(companyId);
        return (await QueryAsync<GlSourceLine>($"SELECT {Cols} FROM (\n{SourcesSql()}\n) s({Cols})",
            new { tenantId, companyId, start, baseCurrencyId })).ToList();
    }

    public async Task<IReadOnlyList<GlCancelled>> CancelledAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlCancelled>(CancelledSql, new { tenantId, companyId })).ToList();

    public async Task<IReadOnlyList<GlReversible>> ReversiblesAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlReversible>($"""
            WITH c AS ({CancelledSql})
            SELECT e.Id AS EntryId, e.SourceType, e.SourceId, e.SourceKey, e.EntryDate, e.SourceNo, e.Description, c.CancelDate
            FROM c JOIN gl.JournalEntry e ON e.CompanyId = @companyId AND e.SourceType = c.SourceType AND e.SourceId = c.SourceId AND e.Kind = N'AUTO'
            WHERE NOT EXISTS (SELECT 1 FROM gl.JournalEntry r WHERE r.ReversesId = e.Id)
            ORDER BY c.CancelDate, e.Id
            """, new { tenantId, companyId })).ToList();

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<GlDraftLine>>> EntryLinesAsync(IReadOnlyCollection<long> entryIds)
    {
        var result = new Dictionary<long, IReadOnlyList<GlDraftLine>>();
        foreach (var chunk in entryIds.Chunk(1000))
        {
            var rows = await QueryAsync<(long EntryId, long AccountId, string AccountCode, decimal Debit, decimal Credit, long? PartnerId, long? ProjectId,
                long? BankAccountId, string? Description, long? CurrencyId, decimal? FxAmount)>("""
                SELECT l.EntryId, l.AccountId, a.Code, l.Debit, l.Credit, l.PartnerId, l.ProjectId, l.BankAccountId, l.Description, l.CurrencyId, l.FxAmount
                FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId WHERE l.EntryId IN @ids ORDER BY l.EntryId, l.[LineNo]
                """, new { ids = chunk });
            foreach (var g in rows.GroupBy(r => r.EntryId))
                result[g.Key] = g.Select(r => new GlDraftLine(r.AccountId, r.AccountCode, r.Debit, r.Credit, r.PartnerId, r.ProjectId, r.BankAccountId, r.Description,
                    r.CurrencyId, r.FxAmount)).ToList();
        }
        return result;
    }

    public async Task<IReadOnlyList<GlPeriod>> ClosedPeriodsAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlPeriod>("""
            SELECT StartDate, EndDate FROM core.FiscalPeriod WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND IsClosed = 1
            """, new { tenantId, companyId })).ToList();

    // ---------- setting ----------

    public Task<GlSettingDto?> SettingAsync(long tenantId, long companyId) =>
        FirstAsync<GlSettingDto?>($"""
            SELECT @companyId AS CompanyId, ISNULL(s.Regime, N'TT99') AS Regime, CAST(ISNULL(s.Enabled, 0) AS bit) AS Enabled, s.StartDate, s.EnabledAt,
                   u.FullName AS EnabledByName, s.LastRunAt,
                   (SELECT COUNT(*) FROM gl.Account a WHERE a.CompanyId = @companyId) AS AccountCount,
                   (SELECT COUNT(*) FROM gl.AccountRole r JOIN gl.Account a ON a.Id = r.AccountId WHERE r.CompanyId = @companyId AND a.IsActive = 1 AND a.IsPostable = 1
                        AND r.RoleCode IN @roles) AS MappedRoles,
                   {GlRoles.All.Count} AS TotalRoles,
                   (SELECT COUNT(*) FROM gl.JournalEntry e WHERE e.CompanyId = @companyId) AS EntryCount,
                   (SELECT COUNT(*) FROM gl.PostingIssue i WHERE i.CompanyId = @companyId) AS IssueCount,
                   {RowVersionB64("s.RowVersion")} AS RowVersion,
                   ISNULL(s.InventoryMethod, N'PERPETUAL') AS InventoryMethod, CAST(ISNULL(s.FiscalYearStartMonth, 1) AS int) AS FiscalYearStartMonth
            FROM (SELECT 1 AS One) one LEFT JOIN gl.Setting s ON s.CompanyId = @companyId AND s.TenantId = @tenantId LEFT JOIN core.AppUser u ON u.Id = s.EnabledBy
            """, new { tenantId, companyId, roles = GlRoles.All.Select(r => r.Code).ToArray() });

    public Task EnsureSettingAsync(long tenantId, long companyId) =>
        ExecAsync("""
            IF NOT EXISTS (SELECT 1 FROM gl.Setting WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId)
                INSERT gl.Setting(CompanyId, TenantId) VALUES (@companyId, @tenantId)
            """, new { tenantId, companyId });

    /// <summary>Serialises posting runs of one company (held until the surrounding transaction ends).</summary>
    public Task LockAsync(long companyId) =>
        ExecAsync("SELECT CompanyId FROM gl.Setting WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId", new { companyId });

    public Task<int> SetEnabledAsync(long tenantId, long companyId, bool enabled, DateOnly? start, long userId) =>
        ExecAsync("""
            UPDATE gl.Setting SET Enabled = @enabled, StartDate = ISNULL(@start, StartDate),
                   EnabledAt = CASE WHEN @enabled = 1 THEN sysutcdatetime() ELSE EnabledAt END,
                   EnabledBy = CASE WHEN @enabled = 1 THEN NULLIF(@userId, 0) ELSE EnabledBy END, UpdatedAt = sysutcdatetime(), UpdatedBy = NULLIF(@userId, 0)
            WHERE CompanyId = @companyId AND TenantId = @tenantId
            """, new { tenantId, companyId, enabled, start, userId });

    public Task<int> SetOptionsAsync(long tenantId, long companyId, string inventoryMethod, int fiscalYearStartMonth, byte[]? rowVersion, long userId) =>
        ExecAsync("""
            UPDATE gl.Setting SET InventoryMethod = @inventoryMethod, FiscalYearStartMonth = @fiscalYearStartMonth, UpdatedAt = sysutcdatetime(), UpdatedBy = NULLIF(@userId, 0)
            WHERE CompanyId = @companyId AND TenantId = @tenantId AND (@rowVersion IS NULL OR RowVersion = @rowVersion)
            """, new { tenantId, companyId, inventoryMethod, fiscalYearStartMonth = (byte)fiscalYearStartMonth, rowVersion, userId });

    public Task TouchRunAsync(long companyId) => ExecAsync("UPDATE gl.Setting SET LastRunAt = sysutcdatetime() WHERE CompanyId = @companyId", new { companyId });

    public async Task<bool> HasAutoEntriesAsync(long companyId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM gl.JournalEntry WHERE CompanyId = @companyId AND Kind IN (N'AUTO', N'REVERSAL')", new { companyId }) > 0;

    public async Task<IReadOnlyList<GlEnabledCompany>> EnabledCompaniesAsync() =>
        (await QueryAsync<GlEnabledCompany>("""
            SELECT s.TenantId, s.CompanyId FROM gl.Setting s JOIN core.Company c ON c.Id = s.CompanyId JOIN core.Tenant t ON t.Id = s.TenantId
            WHERE s.Enabled = 1 AND c.IsDeleted = 0 AND c.Status = N'ACTIVE' AND t.Status = N'ACTIVE' ORDER BY s.CompanyId
            """)).ToList();

    // ---------- chart of accounts ----------

    private const string AccountSelect = """
        SELECT a.Id, a.Code, a.Name, a.ParentCode, a.Nature, a.IsPostable, a.IsActive, a.IsSystem, a.TrackPartner, a.TrackProject, a.Note,
               CAST(CASE WHEN EXISTS (SELECT 1 FROM gl.JournalLine l WHERE l.AccountId = a.Id) OR EXISTS (SELECT 1 FROM gl.AccountRole r WHERE r.AccountId = a.Id)
                    THEN 1 ELSE 0 END AS bit) AS Used,
        """;

    public async Task<IReadOnlyList<GlAccountDto>> AccountsAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlAccountDto>($"""
            {AccountSelect} {RowVersionB64("a.RowVersion")} AS RowVersion
            FROM gl.Account a WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId ORDER BY a.Code
            """, new { tenantId, companyId })).ToList();

    public Task<GlAccountDto?> AccountAsync(long tenantId, long companyId, long id) =>
        FirstAsync<GlAccountDto?>($"""
            {AccountSelect} {RowVersionB64("a.RowVersion")} AS RowVersion
            FROM gl.Account a WHERE a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.Id = @id
            """, new { tenantId, companyId, id });

    public async Task<int> SeedChartAsync(long tenantId, long companyId, long userId)
    {
        var existing = (await QueryAsync<string>("SELECT Code FROM gl.Account WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @companyId", new { companyId }))
            .ToHashSet(StringComparer.Ordinal);
        var codes = GlChart.Default.Select(s => s.Code).ToList();
        // Accounts already posted to or mapped to a role stay postable: a new default sub-account under one of them is not added (re-seeding
        // after the chart grew must never turn a used account into a summary account).
        var used = (await QueryAsync<string>("""
            SELECT a.Code FROM gl.Account a WHERE a.CompanyId = @companyId
              AND (EXISTS (SELECT 1 FROM gl.JournalLine l WHERE l.AccountId = a.Id) OR EXISTS (SELECT 1 FROM gl.AccountRole r WHERE r.AccountId = a.Id))
            """, new { companyId })).ToHashSet(StringComparer.Ordinal);
        var inserted = 0;
        foreach (var s in GlChart.Default.Where(s => !existing.Contains(s.Code)))
        {
            if (GlChart.ParentOf(s.Code, codes.Concat(existing)) is { } parentCode && used.Contains(parentCode)) continue;
            await ExecAsync("""
                INSERT gl.Account(TenantId, CompanyId, Code, Name, ParentCode, Nature, IsSystem, TrackPartner, TrackProject, CreatedBy)
                VALUES (@tenantId, @companyId, @Code, @Name, @parent, @Nature, 1, @TrackPartner, @TrackProject, NULLIF(@userId, 0))
                """, new { tenantId, companyId, s.Code, s.Name, parent = GlChart.ParentOf(s.Code, codes.Concat(existing)), s.Nature, s.TrackPartner, s.TrackProject, userId });
            inserted++;
        }
        await RefreshPostableAsync(companyId);
        foreach (var r in GlRoles.Every)
            await ExecAsync("""
                IF NOT EXISTS (SELECT 1 FROM gl.AccountRole WHERE CompanyId = @companyId AND RoleCode = @Code)
                INSERT gl.AccountRole(TenantId, CompanyId, RoleCode, AccountId, UpdatedBy)
                SELECT @tenantId, @companyId, @Code, a.Id, NULLIF(@userId, 0) FROM gl.Account a WHERE a.CompanyId = @companyId AND a.Code = @DefaultAccount
                """, new { tenantId, companyId, r.Code, r.DefaultAccount, userId });
        return inserted;
    }

    /// <summary>An account with sub-accounts is a summary account: never posted to directly.</summary>
    public Task RefreshPostableAsync(long companyId) =>
        ExecAsync("""
            UPDATE a SET IsPostable = CASE WHEN EXISTS (SELECT 1 FROM gl.Account c WHERE c.CompanyId = a.CompanyId AND c.ParentCode = a.Code) THEN 0 ELSE 1 END
            FROM gl.Account a WHERE a.CompanyId = @companyId
            """, new { companyId });

    public async Task<bool> AccountCodeExistsAsync(long companyId, string code) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM gl.Account WHERE CompanyId = @companyId AND Code = @code", new { companyId, code }) > 0;

    public async Task<string?> ParentCodeForAsync(long companyId, string code) =>
        (await QueryAsync<string>("SELECT Code FROM gl.Account WHERE CompanyId = @companyId AND @code LIKE Code + N'%' AND Code <> @code", new { companyId, code }))
        .OrderByDescending(c => c.Length).FirstOrDefault();

    public async Task<bool> ParentHasPostingsAsync(long companyId, string parentCode) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId WHERE a.CompanyId = @companyId AND a.Code = @parentCode
            """, new { companyId, parentCode }) > 0
        || await ScalarAsync<int>("""
            SELECT COUNT(*) FROM gl.AccountRole r JOIN gl.Account a ON a.Id = r.AccountId WHERE a.CompanyId = @companyId AND a.Code = @parentCode
            """, new { companyId, parentCode }) > 0;

    public Task<long> InsertAccountAsync(long tenantId, long companyId, string code, string name, string? parent, string nature, bool trackPartner,
        bool trackProject, string? note, long userId) =>
        ScalarAsync<long>("""
            INSERT gl.Account(TenantId, CompanyId, Code, Name, ParentCode, Nature, TrackPartner, TrackProject, Note, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @companyId, @code, @name, @parent, @nature, @trackPartner, @trackProject, @note, NULLIF(@userId, 0))
            """, new { tenantId, companyId, code, name, parent, nature, trackPartner, trackProject, note, userId });

    public Task<int> UpdateAccountAsync(long tenantId, long companyId, long id, string name, string nature, bool isActive, bool trackPartner, bool trackProject,
        string? note, byte[] rowVersion, long userId) =>
        ExecAsync("""
            UPDATE gl.Account SET Name = @name, Nature = @nature, IsActive = @isActive, TrackPartner = @trackPartner, TrackProject = @trackProject, Note = @note,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = NULLIF(@userId, 0)
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @id AND RowVersion = @rowVersion
            """, new { tenantId, companyId, id, name, nature, isActive, trackPartner, trackProject, note, rowVersion, userId });

    public async Task<bool> AccountMappedAsync(long accountId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM gl.AccountRole WHERE AccountId = @accountId", new { accountId }) > 0;

    // ---------- roles ----------

    public async Task<IReadOnlyDictionary<string, GlAccountRef>> RoleMapAsync(long tenantId, long companyId) =>
        (await QueryAsync<(string Role, long Id, string Code, string Name, bool IsPostable, bool IsActive, bool TrackPartner, bool TrackProject)>("""
            SELECT r.RoleCode, a.Id, a.Code, a.Name, a.IsPostable, a.IsActive, a.TrackPartner, a.TrackProject
            FROM gl.AccountRole r JOIN gl.Account a ON a.Id = r.AccountId WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId
            """, new { tenantId, companyId }))
        .ToDictionary(r => r.Role, r => new GlAccountRef(r.Id, r.Code, r.Name, r.IsPostable, r.IsActive, r.TrackPartner, r.TrackProject));

    public Task SetRoleAsync(long tenantId, long companyId, string roleCode, long accountId, long userId) =>
        ExecAsync("""
            MERGE gl.AccountRole WITH (HOLDLOCK) AS t USING (SELECT @companyId AS CompanyId, @roleCode AS RoleCode) AS s
               ON t.CompanyId = s.CompanyId AND t.RoleCode = s.RoleCode
            WHEN MATCHED THEN UPDATE SET AccountId = @accountId, UpdatedAt = sysutcdatetime(), UpdatedBy = NULLIF(@userId, 0)
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, RoleCode, AccountId, UpdatedBy) VALUES (@tenantId, @companyId, @roleCode, @accountId, NULLIF(@userId, 0));
            """, new { tenantId, companyId, roleCode, accountId, userId });

    // ---------- runs, entries, issues ----------

    public Task<long> StartRunAsync(long tenantId, long companyId, string mode, long userId) =>
        ScalarAsync<long>("""
            INSERT gl.PostingRun(TenantId, CompanyId, Mode, StartedAt, Status, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @mode, sysutcdatetime(), N'RUNNING', NULLIF(@userId, 0))
            """, new { tenantId, companyId, mode, userId });

    public Task FinishRunAsync(long runId, string status, int entries, int issues, decimal total, string? message) =>
        ExecAsync("""
            UPDATE gl.PostingRun SET FinishedAt = sysutcdatetime(), Status = @status, EntryCount = @entries, IssueCount = @issues, TotalDebit = @total,
                   Message = LEFT(@message, 1000) WHERE Id = @runId
            """, new { runId, status, entries, issues, total, message });

    public async Task<bool> EntryExistsAsync(long companyId, string sourceType, long sourceId, string sourceKey) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM gl.JournalEntry WHERE CompanyId = @companyId AND SourceType = @sourceType AND SourceId = @sourceId AND SourceKey = @sourceKey
            """, new { companyId, sourceType, sourceId, sourceKey }) > 0;

    public async Task<bool> IsReversedAsync(long entryId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM gl.JournalEntry WHERE ReversesId = @entryId", new { entryId }) > 0;

    /// <summary>Entry number BT-yyyy-nnnnn per company and year of the entry date. Must run inside a transaction.</summary>
    private async Task<string> NextNumberAsync(long tenantId, long companyId, int year)
    {
        var row = await FirstAsync<(long Value, short Padding, string Prefix)>("""
            MERGE core.NumberSequence WITH (UPDLOCK, HOLDLOCK) AS t
            USING (SELECT @companyId AS CompanyId, N'GL_ENTRY' AS SequenceCode, @period AS PeriodKey) AS s
               ON t.CompanyId = s.CompanyId AND t.SequenceCode = s.SequenceCode AND t.PeriodKey = s.PeriodKey
            WHEN MATCHED THEN UPDATE SET CurrentValue = t.CurrentValue + 1, UpdatedAt = sysutcdatetime()
            WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, SequenceCode, PeriodKey, Prefix, Padding, CurrentValue)
                 VALUES (@tenantId, @companyId, N'GL_ENTRY', @period, N'BT', 5, 1)
            OUTPUT inserted.CurrentValue, inserted.Padding, inserted.Prefix;
            """, new { tenantId, companyId, period = year.ToString() });
        return $"{row.Prefix}-{year}-{row.Value.ToString().PadLeft(row.Padding, '0')}";
    }

    public async Task<(long Id, string EntryNo)> InsertEntryAsync(long tenantId, long companyId, GlDraft d, long? runId, long userId)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Journal entries are written inside a transaction.");
        var entryNo = await NextNumberAsync(tenantId, companyId, d.EntryDate.Year);
        var id = await ScalarAsync<long>("""
            INSERT gl.JournalEntry(TenantId, CompanyId, EntryNo, EntryDate, Kind, SourceType, SourceId, SourceKey, SourceNo, Description, TotalAmount,
                                   ReversesId, RunId, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @entryNo, @EntryDate, @Kind, @SourceType, @SourceId, @SourceKey, LEFT(@SourceNo, 60), LEFT(@Description, 500), @total,
                    @ReversesId, @runId, NULLIF(@userId, 0))
            """, new { tenantId, companyId, entryNo, d.EntryDate, d.Kind, d.SourceType, d.SourceId, d.SourceKey, d.SourceNo, d.Description, total = d.Total,
            d.ReversesId, runId, userId });
        var lineNo = 0;
        await ExecAsync("""
            INSERT gl.JournalLine(TenantId, EntryId, [LineNo], AccountId, Debit, Credit, PartnerId, ProjectId, BankAccountId, Description, CurrencyId, FxAmount)
            VALUES (@tenantId, @id, @LineNo, @AccountId, @Debit, @Credit, @PartnerId, @ProjectId, @BankAccountId, LEFT(@Description, 500), @CurrencyId,
                    CASE WHEN @CurrencyId IS NULL THEN NULL ELSE ISNULL(@FxAmount, 0) END)
            """, d.Lines.Select(l => new { tenantId, id, LineNo = ++lineNo, l.AccountId, l.Debit, l.Credit, l.PartnerId, l.ProjectId, l.BankAccountId, l.Description,
                l.CurrencyId, l.FxAmount }));
        return (id, entryNo);
    }

    public async Task UpsertIssuesAsync(long tenantId, long companyId, long runId, IReadOnlyList<GlIssue> issues, DateTime now)
    {
        foreach (var i in issues)
            await ExecAsync("""
                MERGE gl.PostingIssue WITH (HOLDLOCK) AS t
                USING (SELECT @companyId AS CompanyId, @SourceType AS SourceType, @SourceId AS SourceId, @SourceKey AS SourceKey) AS s
                   ON t.CompanyId = s.CompanyId AND t.SourceType = s.SourceType AND t.SourceId = s.SourceId AND t.SourceKey = s.SourceKey
                WHEN MATCHED THEN UPDATE SET Code = @Code, Message = LEFT(@Message, 500), SourceNo = LEFT(@SourceNo, 60), EntryDate = @EntryDate,
                     LastSeenAt = @now, RunId = @runId
                WHEN NOT MATCHED THEN INSERT (TenantId, CompanyId, SourceType, SourceId, SourceKey, SourceNo, EntryDate, Code, Message, FirstSeenAt, LastSeenAt, RunId)
                     VALUES (@tenantId, @companyId, @SourceType, @SourceId, @SourceKey, LEFT(@SourceNo, 60), @EntryDate, @Code, LEFT(@Message, 500), @now, @now, @runId);
                """, new { tenantId, companyId, runId, now, i.SourceType, i.SourceId, i.SourceKey, i.SourceNo, i.EntryDate, i.Code, i.Message });
        // Issues not seen by this run are resolved. Compared by run, not by time: the DateTime parameter goes as datetime (1/300 s) and SQL Server
        // compares it exactly with the datetime2(3) column, so an issue written a moment ago could look older and be dropped.
        await ExecAsync("DELETE gl.PostingIssue WHERE TenantId = @tenantId AND CompanyId = @companyId AND (RunId IS NULL OR RunId <> @runId)", new { tenantId, companyId, runId });
    }

    public async Task<IReadOnlyList<GlRunDto>> RunsAsync(long tenantId, long companyId, int take) =>
        (await QueryAsync<GlRunDto>("""
            SELECT TOP (@take) r.Id, r.Mode, r.StartedAt, r.FinishedAt, r.Status, r.EntryCount, r.IssueCount, r.TotalDebit, r.Message, u.FullName AS CreatedByName
            FROM gl.PostingRun r LEFT JOIN core.AppUser u ON u.Id = r.CreatedBy
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId ORDER BY r.Id DESC
            """, new { tenantId, companyId, take })).ToList();

    public async Task<PagedResult<GlIssueDto>> IssuesAsync(long tenantId, long companyId, ListQuery q)
    {
        var p = new { tenantId, companyId, search = Like(q.Search), code = q.Status, q.Offset, q.PageSize };
        const string where = """
            i.TenantId = @tenantId AND i.CompanyId = @companyId AND (@code IS NULL OR i.Code = @code)
            AND (@search IS NULL OR i.SourceNo LIKE @search OR i.Message LIKE @search)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM gl.PostingIssue i WHERE {where}", p);
        var items = await QueryAsync<GlIssueDto>($"""
            SELECT i.Id, i.SourceType, i.SourceId, i.SourceKey, i.SourceNo, i.EntryDate, i.Code, i.Message, i.FirstSeenAt, i.LastSeenAt
            FROM gl.PostingIssue i WHERE {where} ORDER BY i.EntryDate, i.Id OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<GlIssueDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    private static readonly Dictionary<string, string> EntrySorts = new()
    {
        ["entryNo"] = "e.EntryNo", ["entryDate"] = "e.EntryDate", ["totalAmount"] = "e.TotalAmount", ["kind"] = "e.Kind",
    };

    public async Task<PagedResult<GlEntryListItem>> EntriesAsync(long tenantId, long companyId, GlEntryQuery q)
    {
        var p = new { tenantId, companyId, from = q.From, to = q.To, kind = q.Kind, sourceType = q.SourceType, accountId = q.AccountId, search = Like(q.Search), q.Offset, q.PageSize };
        const string where = """
            e.TenantId = @tenantId AND e.CompanyId = @companyId AND (@from IS NULL OR e.EntryDate >= @from) AND (@to IS NULL OR e.EntryDate <= @to)
            AND (@kind IS NULL OR e.Kind = @kind) AND (@sourceType IS NULL OR e.SourceType = @sourceType)
            AND (@accountId IS NULL OR EXISTS (SELECT 1 FROM gl.JournalLine x JOIN gl.Account xa ON xa.Id = x.AccountId JOIN gl.Account fa ON fa.Id = @accountId
                 WHERE x.EntryId = e.Id AND xa.Code LIKE fa.Code + N'%'))
            AND (@search IS NULL OR e.EntryNo LIKE @search OR e.SourceNo LIKE @search OR e.Description LIKE @search)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM gl.JournalEntry e WHERE {where}", p);
        var order = q.Sort is null || !EntrySorts.ContainsKey(q.Sort) ? "e.EntryDate DESC, e.Id DESC" : q.ResolveSort(EntrySorts, "e.EntryDate") + ", e.Id DESC";
        var items = await QueryAsync<GlEntryListItem>($"""
            SELECT e.Id, e.EntryNo, e.EntryDate, e.Kind, e.SourceType, e.SourceId, e.SourceNo, e.Description, e.TotalAmount,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM gl.JournalEntry r WHERE r.ReversesId = e.Id) THEN 1 ELSE 0 END AS bit) AS Reversed,
                   STUFF((SELECT N'; ' + z.Txt FROM (SELECT TOP 6 l.[LineNo], CASE WHEN l.Debit > 0 THEN N'Nợ ' ELSE N'Có ' END + a.Code AS Txt
                        FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId WHERE l.EntryId = e.Id ORDER BY l.[LineNo]) z ORDER BY z.[LineNo]
                        FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS Accounts
            FROM gl.JournalEntry e WHERE {where} ORDER BY {order} OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<GlEntryListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<GlEntryDetail?> EntryAsync(long tenantId, long companyId, long id)
    {
        var e = await FirstAsync<GlEntryDetail?>("""
            SELECT e.Id, e.EntryNo, e.EntryDate, e.Kind, e.SourceType, e.SourceId, e.SourceKey, e.SourceNo, e.Description, e.TotalAmount,
                   e.ReversesId, o.EntryNo AS ReversesNo, r.Id AS ReversedById, r.EntryNo AS ReversedByNo, e.CreatedAt, u.FullName AS CreatedByName
            FROM gl.JournalEntry e LEFT JOIN gl.JournalEntry o ON o.Id = e.ReversesId LEFT JOIN gl.JournalEntry r ON r.ReversesId = e.Id
            LEFT JOIN core.AppUser u ON u.Id = e.CreatedBy
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Id = @id
            """, new { tenantId, companyId, id });
        if (e is null) return null;
        var lines = await QueryAsync<GlLineDto>("""
            SELECT l.Id, l.[LineNo], l.AccountId, a.Code AS AccountCode, a.Name AS AccountName, l.Debit, l.Credit, l.PartnerId, pt.PartnerName,
                   l.ProjectId, pj.ProjectCode, l.BankAccountId, b.AccountCode AS BankAccountCode, l.Description, cu.CurrencyCode, l.FxAmount
            FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId LEFT JOIN core.Partner pt ON pt.Id = l.PartnerId
            LEFT JOIN prj.Project pj ON pj.Id = l.ProjectId LEFT JOIN pay.BankAccount b ON b.Id = l.BankAccountId LEFT JOIN core.Currency cu ON cu.Id = l.CurrencyId
            WHERE l.EntryId = @id ORDER BY l.[LineNo]
            """, new { id });
        return e with { Lines = lines.ToList() };
    }

    public Task<GlEntryState?> EntryStateAsync(long tenantId, long companyId, long id) =>
        FirstAsync<GlEntryState?>("""
            SELECT e.Kind, CAST(CASE WHEN EXISTS (SELECT 1 FROM gl.JournalEntry r WHERE r.ReversesId = e.Id) THEN 1 ELSE 0 END AS bit) AS Reversed, e.EntryDate
            FROM gl.JournalEntry e WITH (UPDLOCK, ROWLOCK) WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.Id = @id
            """, new { tenantId, companyId, id });

    // ---------- reports ----------

    public async Task<IReadOnlyList<GlAccountSums>> SumsAsync(long tenantId, long companyId, DateOnly from, DateOnly to) =>
        (await QueryAsync<GlAccountSums>("""
            SELECT l.AccountId, l.PartnerId,
                   SUM(CASE WHEN e.EntryDate < @from THEN l.Debit - l.Credit ELSE 0 END) AS OpeningNet,
                   SUM(CASE WHEN e.EntryDate >= @from THEN l.Debit ELSE 0 END) AS PeriodDebit,
                   SUM(CASE WHEN e.EntryDate >= @from THEN l.Credit ELSE 0 END) AS PeriodCredit
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND e.EntryDate <= @to
            GROUP BY l.AccountId, l.PartnerId
            """, new { tenantId, companyId, from, to })).ToList();

    public async Task<(decimal Opening, IReadOnlyList<GlLedgerRow> Rows, bool Truncated)> LedgerAsync(long tenantId, long companyId, string accountCode,
        DateOnly from, DateOnly to, long? partnerId, long? projectId, int max)
    {
        var p = new { tenantId, companyId, code = accountCode, from, to, partnerId, projectId, max = max + 1 };
        const string match = """
            e.TenantId = @tenantId AND e.CompanyId = @companyId AND a.Code LIKE @code + N'%'
            AND (@partnerId IS NULL OR l.PartnerId = @partnerId) AND (@projectId IS NULL OR l.ProjectId = @projectId)
            """;
        var opening = await ScalarAsync<decimal>($"""
            SELECT ISNULL(SUM(l.Debit - l.Credit), 0) FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE {match} AND e.EntryDate < @from
            """, p);
        var rows = (await QueryAsync<GlLedgerRow>($"""
            SELECT TOP (@max) e.Id AS EntryId, e.EntryNo, e.EntryDate, e.SourceNo, ISNULL(l.Description, e.Description) AS Description,
                   STUFF((SELECT N', ' + z.Code FROM (SELECT DISTINCT oa.Code FROM gl.JournalLine o JOIN gl.Account oa ON oa.Id = o.AccountId
                        WHERE o.EntryId = e.Id AND o.Id <> l.Id AND ((l.Debit > 0 AND o.Credit > 0) OR (l.Credit > 0 AND o.Debit > 0))) z
                        FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS ContraAccounts,
                   l.Debit, l.Credit, pt.PartnerName, pj.ProjectCode
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            LEFT JOIN core.Partner pt ON pt.Id = l.PartnerId LEFT JOIN prj.Project pj ON pj.Id = l.ProjectId
            WHERE {match} AND e.EntryDate BETWEEN @from AND @to
            ORDER BY e.EntryDate, e.EntryNo, l.[LineNo]
            """, p)).ToList();
        var truncated = rows.Count > max;
        return (opening, truncated ? rows.Take(max).ToList() : rows, truncated);
    }

    public async Task<(decimal Debit, decimal Credit)> PeriodTotalsAsync(long tenantId, long companyId, string accountCode, DateOnly from, DateOnly to,
        long? partnerId, long? projectId) =>
        await FirstAsync<(decimal, decimal)>("""
            SELECT ISNULL(SUM(l.Debit), 0), ISNULL(SUM(l.Credit), 0)
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId AND a.Code LIKE @code + N'%' AND e.EntryDate BETWEEN @from AND @to
              AND (@partnerId IS NULL OR l.PartnerId = @partnerId) AND (@projectId IS NULL OR l.ProjectId = @projectId)
            """, new { tenantId, companyId, code = accountCode, from, to, partnerId, projectId });

    public async Task<IReadOnlyList<GlBalanceRow>> BalancesAsync(long tenantId, long companyId) =>
        (await QueryAsync<GlBalanceRow>("""
            SELECT l.AccountId, l.BankAccountId, SUM(l.Debit) AS Debit, SUM(l.Credit) AS Credit, ISNULL(SUM(l.FxAmount), 0) AS FxAmount
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId WHERE e.TenantId = @tenantId AND e.CompanyId = @companyId
            GROUP BY l.AccountId, l.BankAccountId
            """, new { tenantId, companyId })).ToList();

    public async Task<GlSubledger> SubledgerAsync(long tenantId, long companyId)
    {
        var baseCurrencyId = await BaseCurrencyIdAsync(companyId);
        var p = new { tenantId, companyId, baseCurrencyId };
        var s = await FirstAsync<GlSubledger>("""
            SELECT (SELECT ISNULL(SUM(OpenAmount), 0) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status IN (N'OPEN', N'PARTIALLY_RECEIVED')) AS OpenReceivables,
                   (SELECT ISNULL(SUM(OpenAmount), 0) FROM fin.Payable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status IN (N'OPEN', N'PARTIALLY_PAID')) AS OpenPayables,
                   (SELECT ISNULL(SUM(sl.ValueIn - sl.ValueOut), 0) FROM inv.StockLedger sl WHERE sl.TenantId = @tenantId AND sl.CompanyId = @companyId) AS StockValue,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.ProjectLedger WHERE TenantId = @tenantId AND CompanyId = @companyId AND Category = N'COST'
                        AND Stage = N'INCURRED') AS ProjectCost,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.ProjectLedger WHERE TenantId = @tenantId AND CompanyId = @companyId AND Category = N'REVENUE'
                        AND Stage = N'INCURRED') AS ProjectRevenue
            """, p);
        var banks = await QueryAsync<GlBankBalance>("""
            SELECT b.Id AS BankAccountId, b.AccountCode, b.AccountType, CAST(CASE WHEN b.CurrencyId <> @baseCurrencyId THEN 1 ELSE 0 END AS bit) AS [Foreign],
                   b.OpeningBalance + ISNULL((SELECT SUM(CASE WHEN t.Direction = N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                        WHERE t.BankAccountId = b.Id AND t.Status = N'POSTED' AND t.IsDeleted = 0), 0) AS Balance,
                   b.OpeningDate, b.OpeningBalance, b.CurrencyId
            FROM pay.BankAccount b WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 ORDER BY b.AccountCode
            """, p);
        return s! with { Banks = banks.ToList() };
    }

    public async Task<GlStockParts> StockPartsAsync(long tenantId, long companyId, DateOnly start, IReadOnlyCollection<long> stockAccountIds)
    {
        var p = new { tenantId, companyId, start, accountIds = stockAccountIds.DefaultIfEmpty(0).ToList() };
        var parts = await FirstAsync<GlStockParts>("""
            SELECT ISNULL((SELECT SUM(sl.ValueIn - sl.ValueOut) FROM inv.StockLedger sl JOIN inv.StockDocumentLine dl ON dl.Id = sl.DocumentLineId
                        JOIN inv.StockDocument d ON d.Id = dl.DocumentId
                        WHERE sl.TenantId = @tenantId AND sl.CompanyId = @companyId AND d.DocDate < @start), 0) AS BeforeStart,
                   ISNULL((SELECT SUM(sl.ValueIn - sl.ValueOut) FROM inv.StockLedger sl JOIN inv.StockDocumentLine dl ON dl.Id = sl.DocumentLineId
                        JOIN inv.StockDocument d ON d.Id = dl.DocumentId
                        WHERE sl.TenantId = @tenantId AND sl.CompanyId = @companyId AND d.DocDate >= @start
                          AND d.DocType IN (N'TRANSFER_OUT', N'TRANSFER_IN')), 0) AS Transfers,
                   ISNULL((SELECT SUM(l.Debit - l.Credit) FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
                        LEFT JOIN gl.JournalEntry r ON r.Id = e.ReversesId
                        WHERE e.CompanyId = @companyId AND l.AccountId IN @accountIds
                          AND (e.Kind IN (N'OPENING', N'MANUAL') OR (e.Kind = N'REVERSAL' AND r.Kind IN (N'OPENING', N'MANUAL')))), 0) AS ManualEntries
            """, p);
        var pending = await QueryAsync<(long Id, decimal Value)>($"""
            SELECT d.Id, SUM(sl.ValueIn - sl.ValueOut) AS Value
            FROM inv.StockDocument d JOIN inv.StockDocumentLine dl ON dl.DocumentId = d.Id JOIN inv.StockLedger sl ON sl.DocumentLineId = dl.Id
            WHERE d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND d.Status = N'POSTED' AND d.DocDate >= @start
              AND d.DocType NOT IN (N'TRANSFER_OUT', N'TRANSFER_IN') AND {NotPosted("STOCK_DOC", "d.Id", "N'POST'")}
            GROUP BY d.Id
            """, p);
        return parts! with { Pending = pending.ToDictionary(x => x.Id, x => x.Value) };
    }

    public async Task<IReadOnlyList<GlBankParts>> BankPartsAsync(long tenantId, long companyId, DateOnly start) =>
        (await QueryAsync<GlBankParts>("""
            SELECT b.Id AS BankAccountId,
                   ISNULL((SELECT SUM(CASE WHEN t.Direction = N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                        WHERE t.BankAccountId = b.Id AND t.Status = N'POSTED' AND t.IsDeleted = 0 AND t.TxnDate < @start), 0) AS BeforeStart,
                   ISNULL((SELECT SUM(l.Debit - l.Credit) FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
                        LEFT JOIN gl.JournalEntry r ON r.Id = e.ReversesId
                        WHERE l.BankAccountId = b.Id AND e.CompanyId = @companyId
                          AND (e.Kind IN (N'OPENING', N'MANUAL') OR (e.Kind = N'REVERSAL' AND r.Kind IN (N'OPENING', N'MANUAL')))), 0) AS ManualEntries,
                   ISNULL((SELECT SUM(l.FxAmount) FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId
                        LEFT JOIN gl.JournalEntry r ON r.Id = e.ReversesId
                        WHERE l.BankAccountId = b.Id AND e.CompanyId = @companyId AND l.FxAmount IS NOT NULL
                          AND (e.Kind IN (N'OPENING', N'MANUAL') OR (e.Kind = N'REVERSAL' AND r.Kind IN (N'OPENING', N'MANUAL')))), 0) AS ManualFx
            FROM pay.BankAccount b WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0
            """, new { tenantId, companyId, start })).ToList();

    public async Task<GlDebtParts> DebtPartsAsync(long tenantId, long companyId) =>
        (await FirstAsync<GlDebtParts>("""
            SELECT c.ArRetention,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status <> N'CANCELLED' AND SourceType = N'RETENTION_RELEASE') AS ArRetentionReleased,
                   c.ArAdvanceRecovered,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status <> N'CANCELLED' AND SourceType = N'ADVANCE') AS ArAdvance,
                   c.ArClaimVat,
                   (SELECT ISNULL(SUM(VatAmount), 0) FROM fin.ArInvoice WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status = N'POSTED' AND ContractId IS NOT NULL) AS ArInvoicedContractVat,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.Receivable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status <> N'CANCELLED' AND SourceType = N'OTHER') AS ArOther,
                   (SELECT ISNULL(SUM(rv.Amount - ISNULL(a.Amount, 0) - ISNULL(f.Amount, 0)), 0)
                    FROM pay.ReceiptVoucher rv
                    OUTER APPLY (SELECT SUM(Amount) AS Amount FROM pay.ReceiptAllocation WHERE VoucherId = rv.Id) a
                    OUTER APPLY (SELECT SUM(Amount) AS Amount FROM pay.ReceiptRefund WHERE VoucherId = rv.Id) f
                    WHERE rv.TenantId = @tenantId AND rv.CompanyId = @companyId AND rv.IsDeleted = 0
                        AND rv.Status = N'POSTED' AND rv.PartnerId IS NOT NULL) AS ArUnallocated,
                   c.ApRetention,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.Payable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status <> N'CANCELLED' AND SourceType = N'RETENTION_RELEASE') AS ApRetentionReleased,
                   c.ApAdvanceRecovered,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.Payable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status <> N'CANCELLED' AND SourceType = N'ADVANCE') AS ApAdvance,
                   (SELECT ISNULL(SUM(Amount), 0) FROM fin.Payable WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                        AND Status <> N'CANCELLED' AND SourceType = N'OTHER') AS ApOther
            FROM (SELECT ISNULL(SUM(CASE WHEN Direction = N'RECEIVABLE' THEN RetentionAmount END), 0) AS ArRetention,
                         ISNULL(SUM(CASE WHEN Direction = N'RECEIVABLE' THEN AdvanceRecovery END), 0) AS ArAdvanceRecovered,
                         ISNULL(SUM(CASE WHEN Direction = N'RECEIVABLE' THEN VatAmount END), 0) AS ArClaimVat,
                         ISNULL(SUM(CASE WHEN Direction = N'PAYABLE' THEN RetentionAmount END), 0) AS ApRetention,
                         ISNULL(SUM(CASE WHEN Direction = N'PAYABLE' THEN AdvanceRecovery END), 0) AS ApAdvanceRecovered
                  FROM acp.PaymentClaim WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status = N'CERTIFIED') c
            """, new { tenantId, companyId }))!;

    /// <summary>Bank / cash balances and stock value at the end of a day (for the suggested opening entry).</summary>
    public async Task<(IReadOnlyList<GlBankBalance> Banks, decimal StockValue)> BalancesAtAsync(long tenantId, long companyId, DateOnly asOf)
    {
        var baseCurrencyId = await BaseCurrencyIdAsync(companyId);
        var p = new { tenantId, companyId, asOf, baseCurrencyId };
        var banks = await QueryAsync<GlBankBalance>("""
            SELECT b.Id AS BankAccountId, b.AccountCode, b.AccountType, CAST(CASE WHEN b.CurrencyId <> @baseCurrencyId THEN 1 ELSE 0 END AS bit) AS [Foreign],
                   CASE WHEN b.OpeningDate <= @asOf THEN b.OpeningBalance ELSE 0 END
                   + ISNULL((SELECT SUM(CASE WHEN t.Direction = N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                        WHERE t.BankAccountId = b.Id AND t.Status = N'POSTED' AND t.IsDeleted = 0 AND t.TxnDate <= @asOf), 0) AS Balance,
                   b.OpeningDate, b.OpeningBalance, b.CurrencyId
            FROM pay.BankAccount b WHERE b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 ORDER BY b.AccountCode
            """, p);
        var stock = await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(sl.ValueIn - sl.ValueOut), 0) FROM inv.StockLedger sl WHERE sl.TenantId = @tenantId AND sl.CompanyId = @companyId AND sl.MovementDate <= @asOf
            """, p);
        return (banks.ToList(), stock);
    }

    public async Task<DateOnly?> EarliestDocumentDateAsync(long tenantId, long companyId) =>
        await ScalarAsync<DateTime?>("""
            SELECT MIN(d) FROM (
                SELECT MIN(InvoiceDate) AS d FROM fin.ArInvoice WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status <> N'DRAFT'
                UNION ALL SELECT MIN(InvoiceDate) FROM fin.ApInvoice WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status <> N'DRAFT'
                UNION ALL SELECT MIN(EntryDate) FROM fin.ProjectLedger WHERE TenantId = @tenantId AND CompanyId = @companyId
                UNION ALL SELECT MIN(TxnDate) FROM pay.BankTransaction WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0
                UNION ALL SELECT MIN(DocDate) FROM inv.StockDocument WHERE TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0 AND Status = N'POSTED') x
            """, new { tenantId, companyId }) is { } d ? DateOnly.FromDateTime(d) : null;

    // ---------- manual entry dimensions ----------

    public async Task<bool> PartnerOkAsync(long tenantId, long partnerId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Partner WHERE TenantId = @tenantId AND Id = @partnerId AND IsDeleted = 0", new { tenantId, partnerId }) > 0;

    public async Task<bool> ProjectOkAsync(long tenantId, long companyId, long projectId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.Project WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @projectId AND IsDeleted = 0",
            new { tenantId, companyId, projectId }) > 0;

    public async Task<bool> BankAccountOkAsync(long tenantId, long companyId, long bankAccountId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM pay.BankAccount WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @bankAccountId AND IsDeleted = 0",
            new { tenantId, companyId, bankAccountId }) > 0;

    public async Task<IReadOnlyList<GlReclassRow>> ReclassAsync(long tenantId, long companyId, DateOnly asOf) =>
        (await QueryAsync<GlReclassRow>("""
            SELECT r.LineCode, r.Amount, r.Note, r.UpdatedAt, u.FullName AS UpdatedByName
            FROM gl.StatementReclass r LEFT JOIN core.AppUser u ON u.Id = r.UpdatedBy
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.AsOfDate = @asOf ORDER BY r.LineCode
            """, new { tenantId, companyId, asOf })).ToList();

    public async Task ReplaceReclassAsync(long tenantId, long companyId, DateOnly asOf, IReadOnlyList<GlReclassInputLine> lines, long userId)
    {
        var d = asOf;
        await ExecAsync("DELETE FROM gl.StatementReclass WHERE TenantId = @tenantId AND CompanyId = @companyId AND AsOfDate = @d", new { tenantId, companyId, d });
        foreach (var l in lines)
            await ExecAsync("""
                INSERT gl.StatementReclass(TenantId, CompanyId, AsOfDate, LineCode, Amount, Note, UpdatedBy)
                VALUES (@tenantId, @companyId, @d, @LineCode, @Amount, @Note, NULLIF(@userId, 0))
                """, new { tenantId, companyId, d, l.LineCode, l.Amount, l.Note, userId });
    }
}

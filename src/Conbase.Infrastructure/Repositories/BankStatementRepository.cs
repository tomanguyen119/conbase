using System.Text;
using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Dapper;

namespace Conbase.Infrastructure.Repositories;

public sealed class BankStatementRepository(IDbSession db) : RepositoryBase(db), IBankStatementRepository
{
    /// <summary>A posted transaction not matched to any statement line.</summary>
    private const string FreeTxn = """
        t.Status = N'POSTED' AND t.IsDeleted = 0 AND NOT EXISTS (SELECT 1 FROM pay.BankStatementLine o WHERE o.BankTransactionId = t.Id)
        """;

    public async Task<PagedResult<BankStatementListItem>> ListAsync(long tenantId, long companyId, BankStatementQuery q)
    {
        const string where = """
            s.TenantId = @tenantId AND s.CompanyId = @companyId AND (@accountId IS NULL OR s.BankAccountId = @accountId)
            AND (@search IS NULL OR s.FileName LIKE @search OR b.AccountCode LIKE @search OR s.Note LIKE @search)
            """;
        var p = new { tenantId, companyId, accountId = q.BankAccountId, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM pay.BankStatement s JOIN pay.BankAccount b ON b.Id = s.BankAccountId WHERE {where}", p);
        var items = await QueryAsync<BankStatementListItem>($"""
            SELECT s.Id, s.BankAccountId, b.AccountCode AS BankAccountCode, b.BankName, s.FileName, s.FromDate, s.ToDate, s.LineCount,
                   ISNULL(x.Matched, 0) AS Matched, ISNULL(x.Ignored, 0) AS Ignored, ISNULL(x.Unmatched, 0) AS Unmatched, s.SkippedDuplicates, s.ImportedAt,
                   u.FullName AS ImportedByName, s.Format
            FROM pay.BankStatement s JOIN pay.BankAccount b ON b.Id = s.BankAccountId LEFT JOIN core.AppUser u ON u.Id = s.ImportedBy
            OUTER APPLY (SELECT SUM(CASE WHEN l.Status = N'MATCHED' THEN 1 ELSE 0 END) AS Matched,
                                SUM(CASE WHEN l.Status = N'IGNORED' THEN 1 ELSE 0 END) AS Ignored,
                                SUM(CASE WHEN l.Status = N'UNMATCHED' THEN 1 ELSE 0 END) AS Unmatched
                         FROM pay.BankStatementLine l WHERE l.StatementId = s.Id) x
            WHERE {where} ORDER BY s.ImportedAt DESC, s.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<BankStatementListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<BankStatementDetail?> GetAsync(long tenantId, long id) =>
        FirstAsync<BankStatementDetail?>("""
            SELECT s.Id, s.BankAccountId, b.AccountCode AS BankAccountCode, b.BankName, b.AccountNo AS BankAccountNo, b.AccountType, s.FileName, s.FromDate,
                   s.ToDate, s.LineCount, s.SkippedDuplicates, s.Note, s.ImportedAt, u.FullName AS ImportedByName,
                   ISNULL(x.Matched, 0) AS Matched, ISNULL(x.Ignored, 0) AS Ignored, ISNULL(x.Unmatched, 0) AS Unmatched,
                   ISNULL(x.InAmount, 0) AS InAmount, ISNULL(x.OutAmount, 0) AS OutAmount, ISNULL(x.UnmatchedIn, 0) AS UnmatchedIn,
                   ISNULL(x.UnmatchedOut, 0) AS UnmatchedOut, s.OpeningBalance, s.ClosingBalance, s.BalanceDate,
                   CASE WHEN s.BalanceDate IS NULL THEN NULL ELSE b.OpeningBalance + ISNULL((
                       SELECT SUM(CASE t.Direction WHEN N'IN' THEN t.Amount ELSE -t.Amount END) FROM pay.BankTransaction t
                       WHERE t.BankAccountId = b.Id AND t.Status = N'POSTED' AND t.IsDeleted = 0 AND t.TxnDate <= s.BalanceDate), 0) END AS BookBalance, s.Format
            FROM pay.BankStatement s JOIN pay.BankAccount b ON b.Id = s.BankAccountId LEFT JOIN core.AppUser u ON u.Id = s.ImportedBy
            OUTER APPLY (SELECT SUM(CASE WHEN l.Status = N'MATCHED' THEN 1 ELSE 0 END) AS Matched,
                                SUM(CASE WHEN l.Status = N'IGNORED' THEN 1 ELSE 0 END) AS Ignored,
                                SUM(CASE WHEN l.Status = N'UNMATCHED' THEN 1 ELSE 0 END) AS Unmatched,
                                SUM(CASE WHEN l.Direction = N'IN' THEN l.Amount ELSE 0 END) AS InAmount,
                                SUM(CASE WHEN l.Direction = N'OUT' THEN l.Amount ELSE 0 END) AS OutAmount,
                                SUM(CASE WHEN l.Direction = N'IN' AND l.Status = N'UNMATCHED' THEN l.Amount ELSE 0 END) AS UnmatchedIn,
                                SUM(CASE WHEN l.Direction = N'OUT' AND l.Status = N'UNMATCHED' THEN l.Amount ELSE 0 END) AS UnmatchedOut
                         FROM pay.BankStatementLine l WHERE l.StatementId = s.Id) x
            WHERE s.TenantId = @tenantId AND s.Id = @id
            """, new { tenantId, id });

    public Task<BankStatementRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<BankStatementRow?>($"""
            SELECT s.Id, s.CompanyId, s.BankAccountId FROM pay.BankStatement s {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE s.TenantId = @tenantId AND s.Id = @id
            """, new { tenantId, id });

    private const string LineSelect = """
        SELECT l.Id, l.RowNo, l.TxnDate, l.Direction, l.Amount, l.Reference, l.Description, l.CounterpartyName, l.CounterpartyAccount, l.Status, l.MatchMethod,
               l.IgnoreReason, l.BankTransactionId, t.TxnDate AS TxnDateMatched, t.Description AS TxnDescription, t.ReceiptVoucherId,
               rv.VoucherNo AS ReceiptVoucherNo, t.PaymentVoucherId, pv.VoucherNo AS PaymentVoucherNo, l.ResolvedAt, u.FullName AS ResolvedByName,
               t.CashVoucherId, cv.VoucherNo AS CashVoucherNo
        FROM pay.BankStatementLine l LEFT JOIN pay.BankTransaction t ON t.Id = l.BankTransactionId LEFT JOIN pay.CashVoucher cv ON cv.Id = t.CashVoucherId
        LEFT JOIN pay.ReceiptVoucher rv ON rv.Id = t.ReceiptVoucherId LEFT JOIN pay.PaymentVoucher pv ON pv.Id = t.PaymentVoucherId
        LEFT JOIN core.AppUser u ON u.Id = l.ResolvedBy
        """;

    public async Task<PagedResult<StatementLineDto>> LinesAsync(long statementId, StatementLineQuery q)
    {
        const string where = """
            l.StatementId = @statementId AND (@status IS NULL OR l.Status = @status) AND (@direction IS NULL OR l.Direction = @direction)
            AND (@search IS NULL OR l.Reference LIKE @search OR l.Description LIKE @search OR l.CounterpartyName LIKE @search)
            """;
        var p = new { statementId, status = q.Status, direction = q.Direction, search = Like(q.Search), q.Offset, q.PageSize };
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM pay.BankStatementLine l WHERE {where}", p);
        var items = await QueryAsync<StatementLineDto>($"{LineSelect} WHERE {where} ORDER BY l.TxnDate, l.RowNo OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", p);
        return new PagedResult<StatementLineDto>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<StatementLineDto?> LineDtoAsync(long lineId) => FirstAsync<StatementLineDto?>($"{LineSelect} WHERE l.Id = @lineId", new { lineId });

    public Task<StatementLineRow?> LineAsync(long tenantId, long lineId, bool forUpdate = false) =>
        FirstAsync<StatementLineRow?>($"""
            SELECT l.Id, l.StatementId, s.CompanyId, l.BankAccountId, l.TxnDate, l.Direction, l.Amount, l.Reference, l.Description, l.CounterpartyName,
                   l.CounterpartyAccount, l.Status, l.BankTransactionId
            FROM pay.BankStatementLine l {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN pay.BankStatement s ON s.Id = l.StatementId
            WHERE s.TenantId = @tenantId AND l.Id = @lineId
            """, new { tenantId, lineId });

    public async Task<IReadOnlyList<StatementLineDraft>> ExistingAsync(long accountId, DateOnly from, DateOnly to) =>
        (await QueryAsync<StatementLineDraft>("""
            SELECT l.RowNo, l.TxnDate, l.Direction, l.Amount, l.Reference, l.Description, l.CounterpartyName, l.CounterpartyAccount,
                   CAST(NULL AS decimal(19,4)) AS Balance, l.ExternalId
            FROM pay.BankStatementLine l
            WHERE l.BankAccountId = @accountId AND l.TxnDate BETWEEN @from AND @to
            """, new { accountId, from, to })).ToList();

    public Task<long> InsertAsync(long tenantId, long companyId, StatementNew s, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.BankStatement(TenantId, CompanyId, BankAccountId, FileName, FromDate, ToDate, LineCount, SkippedDuplicates, Note, ImportedBy,
                                     OpeningBalance, ClosingBalance, BalanceDate, Format)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @BankAccountId, @FileName, @FromDate, @ToDate, @LineCount, @SkippedDuplicates, @Note, NULLIF(@userId, 0),
                    @OpeningBalance, @ClosingBalance, @BalanceDate, @Format)
            """, new { tenantId, companyId, s.BankAccountId, s.FileName, s.FromDate, s.ToDate, s.LineCount, s.SkippedDuplicates, s.Note, userId,
                s.OpeningBalance, s.ClosingBalance, s.BalanceDate, s.Format });

    /// <summary>Multi-row INSERTs of 150 lines (10 parameters each, under SQL Server's 2100-parameter limit).</summary>
    public async Task InsertLinesAsync(long statementId, long accountId, IReadOnlyList<StatementLineDraft> lines)
    {
        foreach (var chunk in lines.Chunk(150))
        {
            var sql = new StringBuilder("""
                INSERT pay.BankStatementLine(StatementId, BankAccountId, RowNo, TxnDate, Direction, Amount, Reference, Description, CounterpartyName,
                                             CounterpartyAccount, ExternalId) VALUES
                """);
            var p = new DynamicParameters(new { statementId, accountId });
            for (var i = 0; i < chunk.Length; i++)
            {
                var l = chunk[i];
                sql.Append(i == 0 ? "\n" : ",\n")
                   .Append($"(@statementId, @accountId, @r{i}, @d{i}, @dir{i}, @a{i}, @ref{i}, @desc{i}, @cn{i}, @ca{i}, @x{i})");
                p.Add($"r{i}", l.RowNo);
                p.Add($"d{i}", l.TxnDate);
                p.Add($"dir{i}", l.Direction);
                p.Add($"a{i}", l.Amount);
                p.Add($"ref{i}", l.Reference);
                p.Add($"desc{i}", l.Description);
                p.Add($"cn{i}", l.CounterpartyName);
                p.Add($"ca{i}", l.CounterpartyAccount);
                p.Add($"x{i}", l.ExternalId);
            }
            await ExecAsync(sql.ToString(), p);
        }
    }

    public Task<long?> WebhookStatementAsync(long accountId, DateOnly day) =>
        ScalarAsync<long?>("""
            SELECT TOP 1 Id FROM pay.BankStatement WITH (UPDLOCK, HOLDLOCK)
            WHERE BankAccountId = @accountId AND Format = N'WEBHOOK' AND FromDate = @day ORDER BY Id
            """, new { accountId, day });

    public Task<long> AppendLineAsync(long statementId, long accountId, StatementLineDraft l) =>
        ScalarAsync<long>("""
            DECLARE @row int = (SELECT ISNULL(MAX(RowNo), 0) + 1 FROM pay.BankStatementLine WITH (UPDLOCK, HOLDLOCK) WHERE StatementId = @statementId);
            DECLARE @ids TABLE (Id bigint);
            INSERT pay.BankStatementLine(StatementId, BankAccountId, RowNo, TxnDate, Direction, Amount, Reference, Description, CounterpartyName,
                                         CounterpartyAccount, ExternalId)
            OUTPUT inserted.Id INTO @ids
            VALUES (@statementId, @accountId, @row, @TxnDate, @Direction, @Amount, @Reference, @Description, @CounterpartyName, @CounterpartyAccount,
                    @ExternalId);
            UPDATE pay.BankStatement SET LineCount = LineCount + 1 WHERE Id = @statementId;
            SELECT Id FROM @ids;
            """, new { statementId, accountId, l.TxnDate, l.Direction, l.Amount, l.Reference, l.Description, l.CounterpartyName, l.CounterpartyAccount,
                l.ExternalId });

    public Task<long?> LineIdByExternalAsync(long accountId, string externalId) =>
        ScalarAsync<long?>("SELECT Id FROM pay.BankStatementLine WHERE BankAccountId = @accountId AND ExternalId = @externalId",
            new { accountId, externalId });

    public async Task<int> AutoMatchAsync(long statementId, long userId)
    {
        var byRef = await ExecAsync($"""
            WITH c AS (
                SELECT l.Id AS LineId, t.Id AS TxnId,
                       ROW_NUMBER() OVER (PARTITION BY l.Id ORDER BY ABS(DATEDIFF(day, t.TxnDate, l.TxnDate)), t.Id) AS rl,
                       ROW_NUMBER() OVER (PARTITION BY t.Id ORDER BY ABS(DATEDIFF(day, t.TxnDate, l.TxnDate)), l.Id) AS rt
                FROM pay.BankStatementLine l
                JOIN pay.BankTransaction t ON t.BankAccountId = l.BankAccountId AND t.Direction = l.Direction AND t.Amount = l.Amount
                                          AND (t.ExternalRef = l.Reference OR t.Reference = l.Reference)
                WHERE l.StatementId = @statementId AND l.Status = N'UNMATCHED' AND l.Reference IS NOT NULL AND {FreeTxn})
            UPDATE l SET Status = N'MATCHED', BankTransactionId = c.TxnId, MatchMethod = N'REF', ResolvedAt = sysutcdatetime(), ResolvedBy = NULLIF(@userId, 0)
            FROM pay.BankStatementLine l JOIN c ON c.LineId = l.Id
            WHERE c.rl = 1 AND c.rt = 1;
            """, new { statementId, userId });
        // date + amount only when unambiguous both ways: one free transaction for the line, one open line (in any statement) for the transaction
        var byDate = await ExecAsync($"""
            WITH c AS (
                SELECT l.Id AS LineId, t.Id AS TxnId, COUNT(*) OVER (PARTITION BY l.Id) AS nl,
                       (SELECT COUNT(*) FROM pay.BankStatementLine o WHERE o.BankAccountId = t.BankAccountId AND o.Status = N'UNMATCHED'
                          AND o.TxnDate = t.TxnDate AND o.Direction = t.Direction AND o.Amount = t.Amount) AS nt
                FROM pay.BankStatementLine l
                JOIN pay.BankTransaction t ON t.BankAccountId = l.BankAccountId AND t.Direction = l.Direction AND t.Amount = l.Amount AND t.TxnDate = l.TxnDate
                WHERE l.StatementId = @statementId AND l.Status = N'UNMATCHED' AND {FreeTxn})
            UPDATE l SET Status = N'MATCHED', BankTransactionId = c.TxnId, MatchMethod = N'DATE_AMT', ResolvedAt = sysutcdatetime(), ResolvedBy = NULLIF(@userId, 0)
            FROM pay.BankStatementLine l JOIN c ON c.LineId = l.Id
            WHERE c.nl = 1 AND c.nt = 1;
            """, new { statementId, userId });
        await ExecAsync("""
            UPDATE t SET IsReconciled = 1 FROM pay.BankTransaction t JOIN pay.BankStatementLine l ON l.BankTransactionId = t.Id
            WHERE l.StatementId = @statementId AND t.IsReconciled = 0
            """, new { statementId });
        return byRef + byDate;
    }

    private const string CandidateSelect = """
        SELECT t.Id, t.TxnDate, t.Amount, t.Reference, t.Description, t.CounterpartyName, rv.VoucherNo AS ReceiptVoucherNo, pv.VoucherNo AS PaymentVoucherNo,
               cv.VoucherNo AS CashVoucherNo
        FROM pay.BankTransaction t LEFT JOIN pay.CashVoucher cv ON cv.Id = t.CashVoucherId LEFT JOIN pay.ReceiptVoucher rv ON rv.Id = t.ReceiptVoucherId LEFT JOIN pay.PaymentVoucher pv ON pv.Id = t.PaymentVoucherId
        """;

    public async Task<IReadOnlyList<StatementCandidateTxn>> CandidatesAsync(StatementLineRow line, int days) =>
        (await QueryAsync<StatementCandidateTxn>($"""
            {CandidateSelect}
            WHERE t.BankAccountId = @BankAccountId AND t.Direction = @Direction AND t.Amount = @Amount
              AND t.TxnDate BETWEEN DATEADD(day, -@days, @TxnDate) AND DATEADD(day, @days, @TxnDate) AND {FreeTxn}
            ORDER BY ABS(DATEDIFF(day, t.TxnDate, @TxnDate)), t.Id
            OFFSET 0 ROWS FETCH NEXT 20 ROWS ONLY
            """, new { line.BankAccountId, line.Direction, line.Amount, line.TxnDate, days })).ToList();

    public Task<StatementCandidateTxn?> FreeTransactionAsync(long accountId, long txnId) =>
        FirstAsync<StatementCandidateTxn?>($"{CandidateSelect} WHERE t.Id = @txnId AND t.BankAccountId = @accountId AND {FreeTxn}", new { accountId, txnId });

    public async Task<bool> SetMatchedAsync(long lineId, long txnId, string method, long userId)
    {
        var n = await ExecAsync("""
            UPDATE pay.BankStatementLine SET Status = N'MATCHED', BankTransactionId = @txnId, MatchMethod = @method, IgnoreReason = NULL,
                   ResolvedAt = sysutcdatetime(), ResolvedBy = NULLIF(@userId, 0)
            WHERE Id = @lineId AND Status = N'UNMATCHED'
            """, new { lineId, txnId, method, userId });
        if (n == 0) return false;
        await ExecAsync("UPDATE pay.BankTransaction SET IsReconciled = 1 WHERE Id = @txnId", new { txnId });
        return true;
    }

    public async Task<bool> SetUnmatchedAsync(long lineId, string fromStatus)
    {
        var txnId = await ScalarAsync<long?>("SELECT BankTransactionId FROM pay.BankStatementLine WITH (UPDLOCK, ROWLOCK) WHERE Id = @lineId", new { lineId });
        var n = await ExecAsync("""
            UPDATE pay.BankStatementLine SET Status = N'UNMATCHED', BankTransactionId = NULL, MatchMethod = NULL, IgnoreReason = NULL, ResolvedAt = NULL,
                   ResolvedBy = NULL
            WHERE Id = @lineId AND Status = @fromStatus
            """, new { lineId, fromStatus });
        if (n == 0) return false;
        if (txnId is { } t) await ExecAsync("UPDATE pay.BankTransaction SET IsReconciled = 0 WHERE Id = @t", new { t });
        return true;
    }

    public async Task<bool> SetIgnoredAsync(long lineId, string reason, long userId) =>
        await ExecAsync("""
            UPDATE pay.BankStatementLine SET Status = N'IGNORED', IgnoreReason = @reason, ResolvedAt = sysutcdatetime(), ResolvedBy = NULLIF(@userId, 0)
            WHERE Id = @lineId AND Status = N'UNMATCHED'
            """, new { lineId, reason, userId }) > 0;

    public Task<int> CountMatchedAsync(long statementId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM pay.BankStatementLine WHERE StatementId = @statementId AND Status = N'MATCHED'", new { statementId });

    public Task DeleteAsync(long statementId) =>
        ExecAsync("""
            UPDATE pay.BankConnectionRun SET StatementId = NULL WHERE StatementId = @statementId;
            DELETE FROM pay.BankStatementLine WHERE StatementId = @statementId;
            DELETE FROM pay.BankStatement WHERE Id = @statementId;
            """, new { statementId });

    /// <summary>Upper-case letters and digits only, no accents (bank descriptions drop accents, dashes and spaces).</summary>
    private static string Compact(string? s) => BankStatementParser.Normalize(s).Replace(" ", "").ToUpperInvariant();

    public async Task<(long Id, string Name, string Reason)?> SuggestPartnerAsync(long tenantId, StatementLineRow line)
    {
        if (line.CounterpartyAccount is { } acct && Compact(acct) is { Length: >= 6 } a)
        {
            var byAccount = (await QueryAsync<(long Id, string Name)>("""
                SELECT DISTINCT p.Id, p.PartnerName FROM core.PartnerBankAccount b JOIN core.Partner p ON p.Id = b.PartnerId
                WHERE b.TenantId = @tenantId AND b.IsActive = 1 AND p.IsDeleted = 0 AND REPLACE(REPLACE(b.AccountNo, N' ', N''), N'.', N'') = @a
                """, new { tenantId, a })).ToList();
            if (byAccount is [var one]) return (one.Id, one.Name, "Số tài khoản đối ứng khớp tài khoản ngân hàng của đối tác");
        }
        var text = Compact($"{line.Description} {line.CounterpartyName}");
        if (text.Length >= 10)
        {
            var byTax = (await QueryAsync<(long Id, string Name)>("""
                SELECT p.Id, p.PartnerName FROM core.Partner p
                WHERE p.TenantId = @tenantId AND p.IsDeleted = 0 AND p.TaxCode IS NOT NULL AND LEN(REPLACE(p.TaxCode, N'-', N'')) >= 10
                  AND CHARINDEX(REPLACE(p.TaxCode, N'-', N''), @text) > 0
                """, new { tenantId, text })).ToList();
            if (byTax is [var one]) return (one.Id, one.Name, "Mã số thuế của đối tác có trong nội dung chuyển tiền");
        }
        var name = BankStatementParser.Normalize(line.CounterpartyName);
        if (name.Length >= 5)
        {
            // accent-insensitive comparison of the name; đ is a letter of its own for SQL Server, so it is replaced first
            var byName = (await QueryAsync<(long Id, string Name)>("""
                SELECT p.Id, p.PartnerName FROM core.Partner p
                WHERE p.TenantId = @tenantId AND p.IsDeleted = 0 AND p.Status = N'ACTIVE' AND (p.IsCustomer = 1 OR p.IsInvestor = 1)
                  AND (REPLACE(REPLACE(p.PartnerName, N'Đ', N'D'), N'đ', N'd') COLLATE Latin1_General_CI_AI = @name COLLATE Latin1_General_CI_AI
                       OR REPLACE(REPLACE(ISNULL(p.ShortName, N'-'), N'Đ', N'D'), N'đ', N'd') COLLATE Latin1_General_CI_AI = @name COLLATE Latin1_General_CI_AI)
                """, new { tenantId, name })).ToList();
            if (byName is [var one]) return (one.Id, one.Name, "Tên người chuyển trùng tên đối tác");
        }
        return null;
    }

    public async Task<IReadOnlyList<StatementSuggestedReceivable>> SuggestReceivablesAsync(long tenantId, long companyId, StatementLineRow line, long? partnerId,
        ProjectScope scope, long userId)
    {
        var text = Compact($"{line.Description} {line.Reference}");
        var p = ScopeSql.Params(scope, userId, new { tenantId, companyId, text, partnerId, line.Amount });
        return (await QueryAsync<StatementSuggestedReceivable>($"""
            SELECT TOP 10 r.Id, r.ReceivableNo, r.PartnerId, pt.PartnerName, p.ProjectCode, r.OpenAmount,
                   CASE WHEN LEN(@text) > 0 AND CHARINDEX(REPLACE(r.ReceivableNo, N'-', N''), @text) > 0 THEN N'Số công nợ có trong nội dung'
                        WHEN LEN(@text) > 0 AND c.ClaimNo IS NOT NULL AND CHARINDEX(REPLACE(c.ClaimNo, N'-', N''), @text) > 0 THEN N'Số hồ sơ thanh toán có trong nội dung'
                        ELSE N'Cùng đối tác, số còn phải thu bằng số tiền về' END AS Reason
            FROM fin.Receivable r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.Partner pt ON pt.Id = r.PartnerId
            LEFT JOIN acp.PaymentClaim c ON c.Id = r.PaymentClaimId
            WHERE r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND r.Status IN (N'OPEN', N'PARTIALLY_RECEIVED')
              AND {ScopeSql.ProjectPredicate}
              AND ((LEN(@text) > 0 AND CHARINDEX(REPLACE(r.ReceivableNo, N'-', N''), @text) > 0)
                   OR (LEN(@text) > 0 AND c.ClaimNo IS NOT NULL AND LEN(c.ClaimNo) >= 6 AND CHARINDEX(REPLACE(c.ClaimNo, N'-', N''), @text) > 0)
                   OR (@partnerId IS NOT NULL AND r.PartnerId = @partnerId AND r.OpenAmount = @Amount))
            ORDER BY r.DueDate, r.Id
            """, p)).ToList();
    }
}

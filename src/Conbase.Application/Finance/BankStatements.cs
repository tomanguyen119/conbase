using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public static class StatementLineStatus
{
    public const string Unmatched = "UNMATCHED", Matched = "MATCHED", Ignored = "IGNORED";
}

/// <summary>How a line was matched: REF = same bank reference, DATE_AMT = the only transaction of that date / direction / amount, MANUAL = chosen by a
/// user, CREATED = the transaction was recorded from the line (receipt voucher or manual transaction).</summary>
public static class StatementMatchMethod
{
    public const string Reference = "REF", DateAmount = "DATE_AMT", Manual = "MANUAL", Created = "CREATED";
}

public sealed class BankStatementQuery : ListQuery
{
    public long? BankAccountId { get; set; }
}
public sealed class StatementLineQuery : ListQuery
{
    public string? Direction { get; set; }
}

public sealed record BankStatementListItem(long Id, long BankAccountId, string BankAccountCode, string BankName, string FileName, DateOnly FromDate,
    DateOnly ToDate, int LineCount, int Matched, int Ignored, int Unmatched, int SkippedDuplicates, DateTime ImportedAt, string? ImportedByName, string Format);
public sealed record BankStatementDetail(long Id, long BankAccountId, string BankAccountCode, string BankName, string BankAccountNo, string AccountType,
    string FileName, DateOnly FromDate, DateOnly ToDate, int LineCount, int SkippedDuplicates, string? Note, DateTime ImportedAt, string? ImportedByName,
    int Matched, int Ignored, int Unmatched, decimal InAmount, decimal OutAmount, decimal UnmatchedIn, decimal UnmatchedOut,
    decimal? OpeningBalance = null, decimal? ClosingBalance = null, DateOnly? BalanceDate = null, decimal? BookBalance = null, string Format = StatementFormat.Xlsx)
{
    /// <summary>Bank closing balance minus the book balance of the account at <c>BalanceDate</c> (null when the file had no consistent balances).</summary>
    public decimal? BalanceDifference => ClosingBalance - BookBalance;
    public bool CanManage { get; init; }
    public bool CanReceive { get; init; }
}
public sealed record StatementLineDto(long Id, int RowNo, DateOnly TxnDate, string Direction, decimal Amount, string? Reference, string? Description,
    string? CounterpartyName, string? CounterpartyAccount, string Status, string? MatchMethod, string? IgnoreReason, long? BankTransactionId,
    DateOnly? TxnDateMatched, string? TxnDescription, long? ReceiptVoucherId, string? ReceiptVoucherNo, long? PaymentVoucherId, string? PaymentVoucherNo,
    DateTime? ResolvedAt, string? ResolvedByName, long? CashVoucherId = null, string? CashVoucherNo = null);

public sealed record StatementPreview(string Sheet, StatementColumnMap? Map, IReadOnlyList<string> Headers, IReadOnlyList<StatementLineDraft> Sample,
    int LineCount, int InCount, decimal InAmount, int OutCount, decimal OutAmount, DateOnly? FromDate, DateOnly? ToDate, int DuplicateCount,
    IReadOnlyList<StatementRowError> Errors, int ErrorCount, StatementBalanceCheck? Balances = null, string Format = StatementFormat.Xlsx,
    IReadOnlyList<Mt940Statement>? Statements = null);

/// <summary>
/// What the statement was read from. API = fetched through a bank connection (<see cref="BankConnectionService"/>); WEBHOOK = the lines one account
/// received by webhook on one day (<see cref="SePayWebhookService"/>).
/// </summary>
public static class StatementFormat
{
    public const string Xlsx = "XLSX", Xls = "XLS", Csv = "CSV", Mt940 = "MT940", Api = "API", Webhook = "WEBHOOK";
    public static readonly string[] All = [Xlsx, Xls, Csv, Mt940, Api, Webhook];
    public static readonly string[] Extensions = [".xlsx", ".xls", ".csv", ".sta", ".mt940", ".940", ".txt"];
}

/// <summary>A transaction a line could be matched to: same account, direction and amount, posted, not matched to another line.</summary>
public sealed record StatementCandidateTxn(long Id, DateOnly TxnDate, decimal Amount, string? Reference, string? Description, string? CounterpartyName,
    string? ReceiptVoucherNo, string? PaymentVoucherNo, string? CashVoucherNo = null);
public sealed record StatementSuggestedReceivable(long Id, string ReceivableNo, long PartnerId, string PartnerName, string ProjectCode, decimal OpenAmount,
    string Reason);
public sealed record StatementLineCandidates(IReadOnlyList<StatementCandidateTxn> Transactions, long? SuggestedPartnerId, string? SuggestedPartnerName,
    string? PartnerReason, IReadOnlyList<StatementSuggestedReceivable> Receivables);

public sealed record StatementMatchInput(long BankTransactionId);
public sealed record StatementIgnoreInput(string? Reason);

// persistence
public sealed record BankStatementRow(long Id, long CompanyId, long BankAccountId);
public sealed record StatementLineRow(long Id, long StatementId, long CompanyId, long BankAccountId, DateOnly TxnDate, string Direction, decimal Amount,
    string? Reference, string? Description, string? CounterpartyName, string? CounterpartyAccount, string Status, long? BankTransactionId);
public sealed record StatementNew(long BankAccountId, string FileName, DateOnly FromDate, DateOnly ToDate, int LineCount, int SkippedDuplicates, string? Note,
    decimal? OpeningBalance = null, decimal? ClosingBalance = null, DateOnly? BalanceDate = null, string Format = StatementFormat.Xlsx);

public interface IBankStatementRepository
{
    Task<PagedResult<BankStatementListItem>> ListAsync(long tenantId, long companyId, BankStatementQuery q);
    Task<BankStatementDetail?> GetAsync(long tenantId, long id);
    Task<BankStatementRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<PagedResult<StatementLineDto>> LinesAsync(long statementId, StatementLineQuery q);
    Task<StatementLineDto?> LineDtoAsync(long lineId);
    Task<StatementLineRow?> LineAsync(long tenantId, long lineId, bool forUpdate = false);
    /// <summary>Lines of the file already imported for the account (same reference, or no reference and same date / direction / amount / description).</summary>
    Task<IReadOnlyList<StatementLineDraft>> ExistingAsync(long accountId, DateOnly from, DateOnly to);
    Task<long> InsertAsync(long tenantId, long companyId, StatementNew s, long userId);
    Task InsertLinesAsync(long statementId, long accountId, IReadOnlyList<StatementLineDraft> lines);
    /// <summary>The account's webhook statement of the day (format WEBHOOK), null when none yet.</summary>
    Task<long?> WebhookStatementAsync(long accountId, DateOnly day);
    /// <summary>Appends one line at the end of a statement (next row number) and widens its line count; returns the line id.</summary>
    Task<long> AppendLineAsync(long statementId, long accountId, StatementLineDraft line);
    /// <summary>The account's line carrying this gateway id (null when none).</summary>
    Task<long?> LineIdByExternalAsync(long accountId, string externalId);
    /// <summary>
    /// Matches the statement's UNMATCHED lines in one pass: first by bank reference (same account, direction, amount), then lines without a match to the
    /// only free transaction with the same date / direction / amount (and only when that line is the only one of its kind). Returns the number matched.
    /// </summary>
    Task<int> AutoMatchAsync(long statementId, long userId);
    Task<IReadOnlyList<StatementCandidateTxn>> CandidatesAsync(StatementLineRow line, int days);
    /// <summary>Posted transaction of the account not matched to any line (null otherwise).</summary>
    Task<StatementCandidateTxn?> FreeTransactionAsync(long accountId, long txnId);
    Task<bool> SetMatchedAsync(long lineId, long txnId, string method, long userId);
    Task<bool> SetUnmatchedAsync(long lineId, string fromStatus);
    Task<bool> SetIgnoredAsync(long lineId, string reason, long userId);
    Task<int> CountMatchedAsync(long statementId);
    Task DeleteAsync(long statementId);
    Task<(long Id, string Name, string Reason)?> SuggestPartnerAsync(long tenantId, StatementLineRow line);
    Task<IReadOnlyList<StatementSuggestedReceivable>> SuggestReceivablesAsync(long tenantId, long companyId, StatementLineRow line, long? partnerId,
        ProjectScope scope, long userId);
}

/// <summary>
/// Locks a statement line for a document that records its money (a receipt voucher, a manual bank transaction) and marks it matched in the same
/// database transaction, so the line and the new bank transaction never disagree.
/// </summary>
public sealed class StatementLineLink(IBankStatementRepository repo, ICurrentUser me)
{
    /// <summary>The line, locked; it must be UNMATCHED, of this account and direction (400 otherwise).</summary>
    public Task<StatementLineRow> LockAsync(long lineId, long accountId, string direction, decimal amount, DateOnly date, string dateField = "receiptDate") =>
        LockAsync(lineId, [(accountId, direction)], amount, date, dateField);

    /// <summary>
    /// The line, locked; it must be UNMATCHED and belong to one of the (account, direction) <paramref name="sides"/> of the document – a transfer
    /// between own accounts may be recorded from the OUT line of the source account or from the IN line of the target account.
    /// <paramref name="amountByAccount"/>: the amount on a given account when it differs from <paramref name="amount"/> (a transfer to an account of
    /// another currency, V058).
    /// </summary>
    public async Task<StatementLineRow> LockAsync(long lineId, IReadOnlyList<(long AccountId, string Direction)> sides, decimal amount, DateOnly date,
        string dateField, IReadOnlyDictionary<long, decimal>? amountByAccount = null)
    {
        var line = await repo.LineAsync(me.TenantId, lineId, forUpdate: true);
        if (line is null || line.CompanyId != me.CompanyId) throw new NotFoundException("Dòng sao kê", lineId);
        if (line.Status != StatementLineStatus.Unmatched)
            throw new BusinessRuleException("STATEMENT_LINE_RESOLVED", "Dòng sao kê đã được ghép hoặc bỏ qua.");
        if (!sides.Any(x => x.AccountId == line.BankAccountId)) throw ValidationException.For("bankAccountId", "Tài khoản khác tài khoản của sao kê.");
        if (!sides.Contains((line.BankAccountId, line.Direction))) throw ValidationException.For("statementLineId", "Chiều tiền khác dòng sao kê.");
        if (amountByAccount is not null && amountByAccount.TryGetValue(line.BankAccountId, out var own)) amount = own;
        if (line.Amount != amount) throw ValidationException.For("amount", $"Số tiền phải bằng số tiền trên sao kê ({line.Amount:N0}).");
        if (line.TxnDate != date) throw ValidationException.For(dateField, $"Ngày phải bằng ngày trên sao kê ({line.TxnDate:dd/MM/yyyy}).");
        return line;
    }

    public async Task LinkAsync(StatementLineRow line, long txnId)
    {
        if (!await repo.SetMatchedAsync(line.Id, txnId, StatementMatchMethod.Created, me.UserId))
            throw new ConflictException("Dòng sao kê vừa được người khác xử lý.", "CONCURRENCY_CONFLICT");
    }
}

/// <summary>
/// Bank statement import and matching (đối chiếu sao kê). A statement file of one account is read into lines; each line is then matched to the bank
/// transaction already recorded in Conbase (payment orders, receipt vouchers, manual entries) – automatically by reference or by date + amount, or by
/// hand – or recorded from the line as a new receipt voucher / manual transaction, or ignored with a reason. Importing never creates money by itself:
/// balances only change through the documents. Lines already imported for the account are skipped, so the same file can be imported twice safely.
/// </summary>
public sealed class BankStatementService(IBankStatementRepository repo, IFinanceRepository finance, ISpreadsheetReader sheets, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock)
{
    public const long MaxFileSize = 10 * 1024 * 1024;
    public const int CandidateDays = 10;

    public async Task<PagedResult<BankStatementListItem>> ListAsync(BankStatementQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q);
    }

    public async Task<BankStatementDetail> GetAsync(long id)
    {
        await StatementAsync(id, Permissions.Payment.BankView);
        return await DetailAsync(id);
    }

    public async Task<PagedResult<StatementLineDto>> LinesAsync(long id, StatementLineQuery q)
    {
        await StatementAsync(id, Permissions.Payment.BankView);
        if (q.Status is not null and not (StatementLineStatus.Unmatched or StatementLineStatus.Matched or StatementLineStatus.Ignored))
            throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Direction is not null and not ("IN" or "OUT")) throw ValidationException.For("direction", "Chiều giao dịch không hợp lệ.");
        return await repo.LinesAsync(id, q);
    }

    /// <summary>Reads the file and shows what would be imported (detected columns, first lines, totals, errors, duplicates) – nothing is saved.</summary>
    public async Task<StatementPreview> PreviewAsync(long bankAccountId, IncomingFile file, StatementColumnMap? map)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var account = await AccountAsync(bankAccountId);
        var (parsed, format, statements) = Read(file, map, account);
        var (fresh, duplicates) = await SplitDuplicatesAsync(bankAccountId, parsed.Lines);
        return Preview(parsed, fresh, duplicates) with { Format = format, Statements = statements };
    }

    /// <summary>Imports the file's new lines and matches them at once. Every row must be readable (fix the file or the columns first).</summary>
    public async Task<BankStatementDetail> ImportAsync(long bankAccountId, IncomingFile file, StatementColumnMap? map, string? note)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var account = await AccountAsync(bankAccountId);
        var cleanNote = AdminService.Optional(note, "note", 500);
        var (parsed, format, _) = Read(file, map, account);
        if (parsed.Errors.Count > 0)
            throw ValidationException.For("file", $"Có {parsed.Errors.Count} dòng không đọc được (dòng " +
                string.Join(", ", parsed.Errors.Take(5).Select(e => e.RowNo)) + (parsed.Errors.Count > 5 ? ", …" : "") + "). Sửa tệp hoặc chọn lại cột.");
        if (parsed.Lines.Count == 0) throw ValidationException.For("file", "Không tìm thấy giao dịch nào trong tệp.");
        if (parsed.Lines.Max(l => l.TxnDate) > clock.Today) throw ValidationException.For("file", "Sao kê có giao dịch ở ngày tương lai – kiểm tra cột ngày.");
        var fileName = AdminService.Required(Path.GetFileName(file.FileName), "file", 255);

        var id = await db.InTransactionAsync(async () =>
        {
            var r = await ImportLinesAsync(account, parsed.Lines, parsed.Map?.BalanceColumn is not null, fileName, cleanNote, format, parsed.Map);
            return r.StatementId ?? throw new BusinessRuleException("STATEMENT_NO_NEW_LINES", $"Tất cả {r.Duplicates} giao dịch của tệp đã được nhập trước đây.");
        });
        return await DetailAsync(id);
    }

    /// <summary>
    /// Shared by file import and bank connections; runs inside the caller's transaction. Locks the account (one import at a time), drops lines already
    /// imported, stores the rest with the bank balances when they are consistent, and matches them at once. StatementId is null when nothing was new.
    /// </summary>
    internal async Task<(long? StatementId, int Lines, int Duplicates, int Matched)> ImportLinesAsync(BankAccountRow account,
        IReadOnlyList<StatementLineDraft> lines, bool hasBalances, string fileName, string? note, string format, StatementColumnMap? map)
    {
        await finance.BankAccountAsync(me.TenantId, account.Id, forUpdate: true);
        var (fresh, duplicates) = await SplitDuplicatesAsync(account.Id, lines);
        if (fresh.Count == 0) return (null, 0, duplicates, 0);
        var balances = BankStatementParser.CheckBalances(hasBalances, lines) is { Consistent: true } b ? b : null;
        var statementId = await repo.InsertAsync(me.TenantId, me.CompanyId, new StatementNew(account.Id, fileName, fresh.Min(l => l.TxnDate),
            fresh.Max(l => l.TxnDate), fresh.Count, duplicates, note, balances?.Opening, balances?.Closing, balances?.ClosingDate, format), me.UserId);
        await repo.InsertLinesAsync(statementId, account.Id, fresh);
        var matched = await repo.AutoMatchAsync(statementId, me.UserId);
        await audit.WriteAsync("IMPORT", "pay.BankStatement", statementId, null,
            new { account.AccountCode, fileName, format, lines = fresh.Count, duplicates, matched, map });
        return (statementId, fresh.Count, duplicates, matched);
    }

    /// <summary>
    /// One line received by webhook (runs inside the caller's transaction, under the connection's company). Locks the account like an import, skips a
    /// line already imported (same gateway id, or same bank reference / same line as a file or API import), otherwise appends it to the account's
    /// webhook statement of that day (created on the first line) and runs the automatic matching. Never creates money.
    /// </summary>
    internal async Task<(string Status, long? LineId, bool Matched)> AppendWebhookLineAsync(BankAccountRow account, StatementLineDraft line, string source)
    {
        await finance.BankAccountAsync(me.TenantId, account.Id, forUpdate: true);
        var (fresh, _) = await SplitDuplicatesAsync(account.Id, [line]);
        if (fresh.Count == 0)
            return ("DUPLICATE", line.ExternalId is null ? null : await repo.LineIdByExternalAsync(account.Id, line.ExternalId), false);
        var statementId = await repo.WebhookStatementAsync(account.Id, line.TxnDate)
                          ?? await repo.InsertAsync(me.TenantId, me.CompanyId, new StatementNew(account.Id, $"{source} webhook {line.TxnDate:dd/MM/yyyy}",
                              line.TxnDate, line.TxnDate, 0, 0, null, Format: StatementFormat.Webhook), me.UserId);
        var lineId = await repo.AppendLineAsync(statementId, account.Id, line);
        await repo.AutoMatchAsync(statementId, me.UserId);
        var matched = (await repo.LineAsync(me.TenantId, lineId))!.Status == StatementLineStatus.Matched;
        await audit.WriteAsync("WEBHOOK", "pay.BankStatement", statementId, null,
            new { account.AccountCode, source, line.ExternalId, line.TxnDate, line.Direction, line.Amount, line.Reference, matched });
        return ("ACCEPTED", lineId, matched);
    }

    public async Task<BankStatementDetail> AutoMatchAsync(long id)
    {
        await StatementAsync(id, Permissions.Payment.BankManage);
        await db.InTransactionAsync(async () =>
        {
            await repo.RowAsync(me.TenantId, id, forUpdate: true);
            var matched = await repo.AutoMatchAsync(id, me.UserId);
            if (matched > 0) await audit.WriteAsync("AUTO_MATCH", "pay.BankStatement", id, null, new { matched });
        });
        return await DetailAsync(id);
    }

    public async Task<StatementLineCandidates> CandidatesAsync(long lineId)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankView);
        var line = await LineAsync(lineId);
        var txns = line.Status == StatementLineStatus.Unmatched ? await repo.CandidatesAsync(line, CandidateDays) : [];
        if (line.Direction != "IN" || line.Status != StatementLineStatus.Unmatched) return new StatementLineCandidates(txns, null, null, null, []);
        var partner = await repo.SuggestPartnerAsync(me.TenantId, line);
        IReadOnlyList<StatementSuggestedReceivable> receivables = [];
        if (await authz.HasPermissionAsync(Permissions.Finance.ReceivableView))
        {
            var scope = await authz.GetProjectScopeAsync(Permissions.Finance.ReceivableView);
            receivables = await repo.SuggestReceivablesAsync(me.TenantId, me.CompanyId, line, partner?.Id, scope, me.UserId);
        }
        // a receivable named in the description identifies the payer even when the account / name did not
        var payer = partner ?? (receivables.Select(r => (r.PartnerId, r.PartnerName)).Distinct().ToList() is [var only]
            ? (only.PartnerId, only.PartnerName, "Công nợ ghi trong nội dung chuyển tiền") : null);
        return new StatementLineCandidates(txns, payer?.Item1, payer?.Item2, payer?.Item3, receivables);
    }

    public async Task<StatementLineDto> MatchAsync(long lineId, StatementMatchInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        await LineAsync(lineId);
        await db.InTransactionAsync(async () =>
        {
            var line = (await repo.LineAsync(me.TenantId, lineId, forUpdate: true))!;
            if (line.Status != StatementLineStatus.Unmatched)
                throw new BusinessRuleException("STATEMENT_LINE_RESOLVED", "Dòng sao kê đã được ghép hoặc bỏ qua.");
            var txn = await repo.FreeTransactionAsync(line.BankAccountId, input.BankTransactionId)
                      ?? throw ValidationException.For("bankTransactionId", "Giao dịch không thuộc tài khoản, đã hủy hoặc đã ghép với dòng khác.");
            var row = (await finance.TransactionAsync(me.TenantId, input.BankTransactionId))!;
            if (row.Direction != line.Direction || row.Amount != line.Amount)
                throw new BusinessRuleException("STATEMENT_MISMATCH", "Giao dịch khác chiều tiền hoặc số tiền của dòng sao kê.");
            if (!await repo.SetMatchedAsync(lineId, txn.Id, StatementMatchMethod.Manual, me.UserId))
                throw new ConflictException("Dòng sao kê vừa được người khác xử lý.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("MATCH", "pay.BankStatementLine", lineId, null, new { txn.Id, line.Amount });
        });
        return (await repo.LineDtoAsync(lineId))!;
    }

    public async Task<StatementLineDto> UnmatchAsync(long lineId)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var line = await LineAsync(lineId);
        if (line.Status != StatementLineStatus.Matched) throw new BusinessRuleException("INVALID_STATUS", "Dòng sao kê chưa được ghép.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetUnmatchedAsync(lineId, StatementLineStatus.Matched))
                throw new ConflictException("Dòng sao kê vừa được người khác xử lý.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UNMATCH", "pay.BankStatementLine", lineId, new { line.BankTransactionId }, null);
        });
        return (await repo.LineDtoAsync(lineId))!;
    }

    public async Task<StatementLineDto> IgnoreAsync(long lineId, StatementIgnoreInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var reason = AdminService.Required(input.Reason, "reason", 500);
        var line = await LineAsync(lineId);
        if (line.Status != StatementLineStatus.Unmatched) throw new BusinessRuleException("STATEMENT_LINE_RESOLVED", "Dòng sao kê đã được ghép hoặc bỏ qua.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetIgnoredAsync(lineId, reason, me.UserId))
                throw new ConflictException("Dòng sao kê vừa được người khác xử lý.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("IGNORE", "pay.BankStatementLine", lineId, null, new { reason });
        });
        return (await repo.LineDtoAsync(lineId))!;
    }

    public async Task<StatementLineDto> RestoreAsync(long lineId)
    {
        await authz.EnsurePermissionAsync(Permissions.Payment.BankManage);
        var line = await LineAsync(lineId);
        if (line.Status != StatementLineStatus.Ignored) throw new BusinessRuleException("INVALID_STATUS", "Dòng sao kê không ở trạng thái bỏ qua.");
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetUnmatchedAsync(lineId, StatementLineStatus.Ignored))
                throw new ConflictException("Dòng sao kê vừa được người khác xử lý.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("RESTORE", "pay.BankStatementLine", lineId, null, null);
        });
        return (await repo.LineDtoAsync(lineId))!;
    }

    /// <summary>Deletes an imported statement that has no matched line (unmatch first): its lines are working data only.</summary>
    public async Task DeleteAsync(long id)
    {
        await StatementAsync(id, Permissions.Payment.BankManage);
        await db.InTransactionAsync(async () =>
        {
            await repo.RowAsync(me.TenantId, id, forUpdate: true);
            if (await repo.CountMatchedAsync(id) > 0)
                throw new BusinessRuleException("STATEMENT_HAS_MATCHES", "Sao kê có dòng đã ghép – bỏ ghép trước khi xóa.");
            await repo.DeleteAsync(id);
            await audit.WriteAsync("DELETE", "pay.BankStatement", id, null, null);
        });
    }

    // ---------------------------------------------------------------- helpers
    private (ParsedStatement Parsed, string Format, IReadOnlyList<Mt940Statement>? Statements) Read(IncomingFile file, StatementColumnMap? map,
        BankAccountRow account)
    {
        if (file.Length <= 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (file.Length > MaxFileSize) throw ValidationException.For("file", "Tệp lớn hơn 10 MB.");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!StatementFormat.Extensions.Contains(ext))
            throw ValidationException.For("file", "Chỉ nhận tệp Excel (.xlsx, .xls), .csv hoặc sao kê MT940 (.sta, .mt940, .940, .txt).");
        if (ext is ".sta" or ".mt940" or ".940" or ".txt") return ReadMt940(file, account);
        if (map is not null) ValidateMap(map);
        IReadOnlyList<SheetTable> tables;
        try
        {
            using var s = file.Open();
            tables = sheets.Read(s, file.FileName);
        }
        catch (Exception e) when (e is not AppException)
        {
            throw ValidationException.For("file", "Không đọc được tệp – kiểm tra tệp có đúng định dạng Excel / .csv (tệp .xls có thể là bảng HTML, XML hoặc Excel 97-2003).");
        }
        var parsed = BankStatementParser.Parse(tables, map);
        if (parsed.Map is null)
            throw ValidationException.For("file", "Không nhận ra dòng tiêu đề của sao kê (cần cột ngày và cột số tiền) – chọn cột thủ công.");
        return (parsed, ext switch { ".xls" => StatementFormat.Xls, ".csv" => StatementFormat.Csv, _ => StatementFormat.Xlsx }, null);
    }

    /// <summary>MT940: the statements must be of the chosen account (:25:) and in its currency; the columns are fixed, so a column map is ignored.</summary>
    private static (ParsedStatement, string, IReadOnlyList<Mt940Statement>) ReadMt940(IncomingFile file, BankAccountRow account)
    {
        string text;
        using (var s = file.Open())
        using (var reader = new StreamReader(s, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            text = reader.ReadToEnd();
        if (!Mt940Parser.Looks(text)) throw ValidationException.For("file", "Tệp không phải sao kê MT940 (không có thẻ :20: / :60F: / :61:).");
        var mt = Mt940Parser.Parse(text);
        foreach (var st in mt.Statements)
        {
            if (st.Account is { } acc && !Mt940Parser.SameAccount(acc, account.AccountNo))
                throw ValidationException.For("file", $"Sao kê MT940 của tài khoản {acc}, khác tài khoản đã chọn ({account.AccountNo}).");
            if (st.Currency is { } cur && !cur.Equals(account.CurrencyCode, StringComparison.OrdinalIgnoreCase))
                throw ValidationException.For("file", $"Sao kê MT940 bằng {cur}, tài khoản đã chọn bằng {account.CurrencyCode}.");
        }
        var parsed = BankStatementParser.Parse(mt.Sheet, Mt940Parser.Map);
        if (mt.Errors.Count > 0) parsed = parsed with { Errors = [.. mt.Errors, .. parsed.Errors] };
        return (parsed, StatementFormat.Mt940, mt.Statements);
    }

    private static void ValidateMap(StatementColumnMap m)
    {
        static bool Bad(int? c) => c is < 0 or >= Documents.ISpreadsheetReader.MaxColumns;
        if (m.HeaderRow is < 1 or > Documents.ISpreadsheetReader.MaxRows) throw ValidationException.For("headerRow", "Dòng tiêu đề không hợp lệ.");
        if (Bad(m.DateColumn) || Bad(m.CreditColumn) || Bad(m.DebitColumn) || Bad(m.AmountColumn) || Bad(m.ReferenceColumn) || Bad(m.DescriptionColumn)
            || Bad(m.CounterpartyNameColumn) || Bad(m.CounterpartyAccountColumn) || Bad(m.BalanceColumn))
            throw ValidationException.For("map", "Cột không hợp lệ.");
        if (m.AmountColumn is null && m.CreditColumn is null && m.DebitColumn is null)
            throw ValidationException.For("map", "Chọn cột tiền vào / tiền ra hoặc cột số tiền.");
        if (m.AmountColumn is not null && (m.CreditColumn is not null || m.DebitColumn is not null))
            throw ValidationException.For("map", "Chọn hoặc cột số tiền (có dấu), hoặc cột tiền vào / tiền ra – không chọn cả hai.");
    }

    private async Task<(List<StatementLineDraft> Fresh, int Duplicates)> SplitDuplicatesAsync(long accountId, IReadOnlyList<StatementLineDraft> lines)
    {
        if (lines.Count == 0) return ([], 0);
        var existing = await repo.ExistingAsync(accountId, lines.Min(l => l.TxnDate), lines.Max(l => l.TxnDate));
        var refs = existing.Where(e => e.Reference is not null).Select(e => (e.Direction, e.Reference!.ToUpperInvariant())).ToHashSet();
        var plain = existing.Where(e => e.Reference is null).Select(Key).ToList();
        var externals = existing.Where(e => e.ExternalId is not null).Select(e => e.ExternalId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = new List<StatementLineDraft>();
        var seenRefs = new HashSet<(string, string)>();
        var duplicates = 0;
        foreach (var l in lines)
        {
            bool dup;
            // the gateway's id is exact: the same id is the same transaction (retried webhook, catch-up fetch), whatever else changed
            if (l.ExternalId is not null && !externals.Add(l.ExternalId)) dup = true;
            else if (l.Reference is not null)
            {
                var k = (l.Direction, l.Reference.ToUpperInvariant());
                dup = refs.Contains(k) || !seenRefs.Add(k);
            }
            else
            {
                // without a reference a line is a duplicate only when an earlier import had the same line (consumed one for one)
                var i = plain.IndexOf(Key(l));
                dup = i >= 0;
                if (dup) plain.RemoveAt(i);
            }
            if (dup) duplicates++;
            else fresh.Add(l);
        }
        return (fresh, duplicates);
        static string Key(StatementLineDraft d) => $"{d.TxnDate:yyyyMMdd}|{d.Direction}|{d.Amount:0}|{BankStatementParser.Normalize(d.Description)}";
    }

    private static StatementPreview Preview(ParsedStatement p, List<StatementLineDraft> fresh, int duplicates)
    {
        var ins = fresh.Where(l => l.Direction == "IN").ToList();
        var outs = fresh.Where(l => l.Direction == "OUT").ToList();
        return new StatementPreview(p.Sheet, p.Map, p.Headers, fresh.Take(20).ToList(), fresh.Count, ins.Count, ins.Sum(l => l.Amount), outs.Count,
            outs.Sum(l => l.Amount), fresh.Count > 0 ? fresh.Min(l => l.TxnDate) : null, fresh.Count > 0 ? fresh.Max(l => l.TxnDate) : null, duplicates,
            p.Errors.Take(50).ToList(), p.Errors.Count, BankStatementParser.CheckBalances(p.Map?.BalanceColumn is not null, p.Lines));
    }

    internal async Task<BankAccountRow> AccountAsync(long id)
    {
        var a = await finance.BankAccountAsync(me.TenantId, id);
        if (a is null || a.CompanyId != me.CompanyId) throw new NotFoundException("Tài khoản ngân hàng", id);
        return a;
    }

    private async Task<BankStatementRow> StatementAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var s = await repo.RowAsync(me.TenantId, id);
        if (s is null || s.CompanyId != me.CompanyId) throw new NotFoundException("Sao kê", id);
        return s;
    }

    private async Task<StatementLineRow> LineAsync(long lineId)
    {
        var l = await repo.LineAsync(me.TenantId, lineId);
        if (l is null || l.CompanyId != me.CompanyId) throw new NotFoundException("Dòng sao kê", lineId);
        return l;
    }

    private async Task<BankStatementDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        return d with
        {
            CanManage = await authz.HasPermissionAsync(Permissions.Payment.BankManage),
            CanReceive = await authz.HasPermissionAsync(Permissions.Finance.ReceivableManage),
        };
    }
}

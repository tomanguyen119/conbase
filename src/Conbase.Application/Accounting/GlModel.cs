using Conbase.Shared;

namespace Conbase.Application.Accounting;

/// <summary>
/// Posting roles: the automatic posting rules name a role, never an account number. Each company maps every role to one postable account of its
/// own chart (gl.AccountRole), so the chief accountant can re-map (e.g. 154 → 621/622/623/627, 5112 → 5113) without a code change.
/// The default account is the usual TT99/2025 account for a construction company; it must be reviewed by the chief accountant before enabling.
/// </summary>
public static class GlRoles
{
    public sealed record Def(string Code, string Label, string DefaultAccount);

    public const string Cash = "CASH", CashFx = "CASH_FX", Bank = "BANK", BankFx = "BANK_FX";
    public const string Ar = "AR", Ap = "AP", VatIn = "VAT_IN", VatOut = "VAT_OUT";
    public const string Material = "MATERIAL", Grni = "GRNI";
    public const string WipMaterial = "WIP_MATERIAL", WipLabor = "WIP_LABOR", WipMachine = "WIP_MACHINE", WipSubcontract = "WIP_SUBCONTRACT", WipOther = "WIP_OTHER";
    public const string AccruedCost = "ACCRUED_COST", ProgressBilling = "PROGRESS_BILLING", Revenue = "REVENUE";
    public const string Payroll = "PAYROLL", AccumDepr = "ACCUM_DEPR", DeprExpense = "DEPR_EXPENSE", AdminExpense = "ADMIN_EXPENSE", BankFee = "BANK_FEE";
    public const string FinIncome = "FIN_INCOME", OtherIncome = "OTHER_INCOME", OtherExpense = "OTHER_EXPENSE";
    public const string Loan = "LOAN", OwnerCapital = "OWNER_CAPITAL", Deposit = "DEPOSIT", TaxPayable = "TAX_PAYABLE", TaxRefund = "TAX_REFUND";
    public const string Shortage = "SHORTAGE", Surplus = "SURPLUS", Unidentified = "UNIDENTIFIED_RECEIPT", SuspenseIn = "BANK_SUSPENSE_IN",
        SuspenseOut = "BANK_SUSPENSE_OUT", OpeningOffset = "OPENING_OFFSET";

    public static readonly IReadOnlyList<Def> All =
    [
        new(Cash, "Tiền mặt (VND)", "1111"),
        new(CashFx, "Tiền mặt ngoại tệ", "1112"),
        new(Bank, "Tiền gửi ngân hàng (VND)", "1121"),
        new(BankFx, "Tiền gửi ngân hàng ngoại tệ", "1122"),
        new(Ar, "Phải thu khách hàng", "131"),
        new(VatIn, "Thuế GTGT đầu vào được khấu trừ", "1331"),
        new(TaxRefund, "Thuế được hoàn (phiếu thu hoàn thuế)", "1331"),
        new(Shortage, "Tài sản thiếu chờ xử lý (thiếu quỹ, hao hụt kho)", "1381"),
        new(SuspenseOut, "Tiền ra chưa phân loại (giao dịch ngân hàng nhập tay)", "1388"),
        new(Material, "Nguyên liệu, vật liệu trong kho", "152"),
        new(WipMaterial, "Chi phí dở dang – vật tư xuất cho dự án", "1541"),
        new(WipLabor, "Chi phí dở dang – nhân công", "1542"),
        new(WipMachine, "Chi phí dở dang – máy thi công (vận hành, khấu hao)", "1543"),
        new(WipSubcontract, "Chi phí dở dang – nghiệm thu thầu phụ", "1544"),
        new(WipOther, "Chi phí dở dang – chi phí khác của dự án", "1548"),
        new(AccumDepr, "Hao mòn TSCĐ hữu hình", "2141"),
        new(Deposit, "Ký quỹ, ký cược", "244"),
        new(Ap, "Phải trả người bán / thầu phụ", "331"),
        new(VatOut, "Thuế GTGT đầu ra phải nộp", "33311"),
        new(TaxPayable, "Thuế, phí khác phải nộp (phiếu chi nộp thuế)", "3338"),
        new(Payroll, "Phải trả người lao động", "334"),
        new(AccruedCost, "Chi phí phải trả (đã nghiệm thu/phát sinh, chưa có đề nghị thanh toán)", "335"),
        new(ProgressBilling, "Thanh toán theo tiến độ hợp đồng xây dựng", "337"),
        new(Surplus, "Tài sản thừa chờ giải quyết (thừa quỹ, thừa kho)", "3381"),
        new(Grni, "Hàng đã nhập kho chưa có hóa đơn", "3388"),
        new(Unidentified, "Tiền thu chưa rõ khách hàng", "3388"),
        new(SuspenseIn, "Tiền vào chưa phân loại (giao dịch ngân hàng nhập tay)", "3388"),
        new(Loan, "Vay (phiếu thu tiền vay / phiếu chi trả nợ vay)", "3411"),
        new(OwnerCapital, "Vốn góp của chủ sở hữu", "4111"),
        new(OpeningOffset, "Đối ứng số dư đầu kỳ gợi ý (rà soát lại)", "4211"),
        new(Revenue, "Doanh thu hợp đồng xây dựng / bán hàng", "5112"),
        new(FinIncome, "Doanh thu hoạt động tài chính (lãi tiền gửi)", "515"),
        new(DeprExpense, "Chi phí khấu hao TSCĐ không phân bổ cho dự án", "6424"),
        new(BankFee, "Phí ngân hàng", "6427"),
        new(AdminExpense, "Chi phí quản lý (phiếu chi phí không thuộc dự án)", "6428"),
        new(OtherIncome, "Thu nhập khác (thanh lý tài sản, thu khác)", "711"),
        new(OtherExpense, "Chi phí khác", "811"),
    ];

    /// <summary>Accounts the period-end closing (V054) uses. Not needed for automatic posting, so a company can post before mapping them.</summary>
    public const string PeriodicCost = "PERIODIC_COST";
    public const string Cogs = "COGS", PlResult = "PL_RESULT", RetainedCurrent = "RETAINED_CURRENT", RetainedPrior = "RETAINED_PRIOR",
        CitExpense = "CIT_EXPENSE", CitPayable = "CIT_PAYABLE", InterestExpense = "INTEREST_EXPENSE", FxGain = "FX_GAIN", FxLoss = "FX_LOSS";

    public static readonly IReadOnlyList<Def> Closing =
    [
        new(Cogs, "Giá vốn công trình / hàng bán (kết chuyển từ chi phí dở dang)", "632"),
        new(PeriodicCost, "Giá thành sản xuất – phương pháp kiểm kê định kỳ (chỉ dùng khi chọn phương pháp này)", "631"),
        new(CitExpense, "Chi phí thuế TNDN hiện hành", "8211"),
        new(CitPayable, "Thuế TNDN phải nộp", "3334"),
        new(PlResult, "Xác định kết quả kinh doanh", "911"),
        new(RetainedCurrent, "Lợi nhuận sau thuế chưa phân phối năm nay", "4212"),
        new(RetainedPrior, "Lợi nhuận sau thuế chưa phân phối lũy kế đến cuối năm trước", "4211"),
        new(InterestExpense, "Chi phí lãi vay (phiếu chi trả lãi vay; chỉ tiêu 23 của B02-DN) – tài khoản chi tiết của 635", "6351"),
        new(FxGain, "Lãi chênh lệch tỷ giá (đánh giá lại số dư ngoại tệ cuối kỳ)", "515"),
        new(FxLoss, "Lỗ chênh lệch tỷ giá (đánh giá lại số dư ngoại tệ cuối kỳ)", "6352"),
    ];

    /// <summary>Posting roles then closing roles: everything the role mapping screen shows and accepts.</summary>
    public static readonly IReadOnlyList<Def> Every = [.. All, .. Closing];

    public static readonly IReadOnlySet<string> Codes = Every.Select(r => r.Code).ToHashSet();
    public static readonly IReadOnlySet<string> ClosingCodes = Closing.Select(r => r.Code).ToHashSet();
}

/// <summary>Default chart of accounts (hệ thống tài khoản) seeded for a company on request. Flagged for review against TT99/2025 Phụ lục II.</summary>
public static class GlChart
{
    public sealed record Seed(string Code, string Name, string Nature, bool TrackPartner = false, bool TrackProject = false);

    private const string D = GlNature.Debit, C = GlNature.Credit, B = GlNature.Both;

    public static readonly IReadOnlyList<Seed> Default =
    [
        new("111", "Tiền mặt", D), new("1111", "Tiền Việt Nam", D), new("1112", "Ngoại tệ", D),
        new("112", "Tiền gửi không kỳ hạn", D), new("1121", "Tiền Việt Nam", D), new("1122", "Ngoại tệ", D),
        new("121", "Chứng khoán kinh doanh", D),
        new("128", "Đầu tư nắm giữ đến ngày đáo hạn", D),
        new("131", "Phải thu của khách hàng", B, TrackPartner: true),
        new("133", "Thuế GTGT được khấu trừ", D), new("1331", "Thuế GTGT được khấu trừ của hàng hóa, dịch vụ", D),
        new("1332", "Thuế GTGT được khấu trừ của TSCĐ", D),
        new("136", "Phải thu nội bộ", D),
        new("138", "Phải thu khác", D), new("1381", "Tài sản thiếu chờ xử lý", D), new("1388", "Phải thu khác", D, TrackPartner: true),
        new("141", "Tạm ứng", D, TrackPartner: true),
        new("151", "Hàng mua đang đi đường", D),
        new("152", "Nguyên liệu, vật liệu", D),
        new("153", "Công cụ, dụng cụ", D),
        new("154", "Chi phí sản xuất, kinh doanh dở dang", D, TrackProject: true),
        // E17 – chi tiết 154 theo khoản mục (mặc định đề xuất, kế toán trưởng rà soát; TT99 không quy định tài khoản cấp 2 của 154)
        new("1541", "Chi phí nguyên vật liệu trực tiếp (xây lắp)", D, TrackProject: true), new("1542", "Chi phí nhân công trực tiếp", D, TrackProject: true),
        new("1543", "Chi phí sử dụng máy thi công", D, TrackProject: true), new("1544", "Chi phí thầu phụ", D, TrackProject: true),
        new("1548", "Chi phí sản xuất chung và chi phí khác", D, TrackProject: true),
        new("155", "Sản phẩm", D),
        new("156", "Hàng hóa", D),
        new("211", "Tài sản cố định hữu hình", D), new("2111", "Nhà cửa, vật kiến trúc", D), new("2112", "Máy móc, thiết bị", D),
        new("2113", "Phương tiện vận tải, truyền dẫn", D), new("2114", "Thiết bị, dụng cụ quản lý", D), new("2118", "TSCĐ hữu hình khác", D),
        new("213", "Tài sản cố định vô hình", D),
        new("214", "Hao mòn tài sản cố định", C), new("2141", "Hao mòn TSCĐ hữu hình", C), new("2143", "Hao mòn TSCĐ vô hình", C),
        new("241", "Xây dựng cơ bản dở dang", D),
        new("242", "Chi phí trả trước", D),
        new("244", "Cầm cố, thế chấp, ký quỹ, ký cược", D),
        new("331", "Phải trả cho người bán", B, TrackPartner: true),
        new("333", "Thuế và các khoản phải nộp Nhà nước", C), new("3331", "Thuế giá trị gia tăng phải nộp", C),
        new("33311", "Thuế GTGT đầu ra", C), new("33312", "Thuế GTGT hàng nhập khẩu", C), new("3334", "Thuế thu nhập doanh nghiệp", C),
        new("3335", "Thuế thu nhập cá nhân", C), new("3338", "Thuế bảo vệ môi trường và các loại thuế khác", C), new("3339", "Phí, lệ phí và các khoản phải nộp khác", C),
        new("334", "Phải trả người lao động", C),
        new("335", "Chi phí phải trả", C, TrackPartner: true),
        new("336", "Phải trả nội bộ", C),
        new("337", "Thanh toán theo tiến độ hợp đồng xây dựng", B, TrackPartner: true, TrackProject: true),
        new("338", "Phải trả, phải nộp khác", C), new("3381", "Tài sản thừa chờ giải quyết", C), new("3382", "Kinh phí công đoàn", C),
        new("3383", "Bảo hiểm xã hội", C), new("3384", "Bảo hiểm y tế", C), new("3386", "Bảo hiểm thất nghiệp", C),
        new("3387", "Doanh thu chưa thực hiện", C), new("3388", "Phải trả, phải nộp khác", C, TrackPartner: true),
        new("341", "Vay và nợ thuê tài chính", C), new("3411", "Các khoản đi vay", C, TrackPartner: true), new("3412", "Nợ thuê tài chính", C),
        new("352", "Dự phòng phải trả", C),
        new("411", "Vốn đầu tư của chủ sở hữu", C), new("4111", "Vốn góp của chủ sở hữu", C),
        new("421", "Lợi nhuận sau thuế chưa phân phối", B), new("4211", "LNST chưa phân phối lũy kế đến cuối năm trước", B),
        new("4212", "LNST chưa phân phối năm nay", B),
        new("511", "Doanh thu bán hàng và cung cấp dịch vụ", C), new("5111", "Doanh thu bán hàng hóa", C), new("5112", "Doanh thu bán thành phẩm, sản phẩm xây lắp", C, TrackProject: true),
        new("5113", "Doanh thu cung cấp dịch vụ", C), new("5118", "Doanh thu khác", C),
        new("515", "Doanh thu hoạt động tài chính", C),
        new("521", "Các khoản giảm trừ doanh thu", D),
        new("621", "Chi phí nguyên liệu, vật liệu trực tiếp", D, TrackProject: true),
        new("622", "Chi phí nhân công trực tiếp", D, TrackProject: true),
        new("623", "Chi phí sử dụng máy thi công", D, TrackProject: true),
        new("627", "Chi phí sản xuất chung", D, TrackProject: true),
        new("631", "Giá thành sản xuất", D, TrackProject: true),
        new("632", "Giá vốn hàng bán", D, TrackProject: true),
        new("635", "Chi phí tài chính", D), new("6351", "Chi phí lãi vay", D), new("6352", "Lỗ chênh lệch tỷ giá", D), new("6358", "Chi phí tài chính khác", D),
        new("641", "Chi phí bán hàng", D),
        new("642", "Chi phí quản lý doanh nghiệp", D), new("6421", "Chi phí nhân viên quản lý", D), new("6422", "Chi phí vật liệu quản lý", D),
        new("6423", "Chi phí đồ dùng văn phòng", D), new("6424", "Chi phí khấu hao TSCĐ", D), new("6425", "Thuế, phí và lệ phí", D),
        new("6426", "Chi phí dự phòng", D), new("6427", "Chi phí dịch vụ mua ngoài", D), new("6428", "Chi phí bằng tiền khác", D),
        new("711", "Thu nhập khác", C),
        new("811", "Chi phí khác", D),
        new("821", "Chi phí thuế thu nhập doanh nghiệp", D), new("8211", "Chi phí thuế TNDN hiện hành", D), new("8212", "Chi phí thuế TNDN hoãn lại", D),
        new("911", "Xác định kết quả kinh doanh", B),
    ];

    /// <summary>Parent = the longest other code of the list that prefixes this one (111 → 1111). A parent is not postable.</summary>
    public static string? ParentOf(string code, IEnumerable<string> codes) =>
        codes.Where(c => c != code && code.StartsWith(c, StringComparison.Ordinal)).OrderByDescending(c => c.Length).FirstOrDefault();
}

public static class GlNature
{
    public const string Debit = "DEBIT", Credit = "CREDIT", Both = "BOTH";
    public static readonly string[] All = [Debit, Credit, Both];
}

public static class GlKind
{
    public const string Auto = "AUTO", Reversal = "REVERSAL", Opening = "OPENING", Manual = "MANUAL", Closing = "CLOSING";
    public static readonly string[] All = [Auto, Reversal, Opening, Manual, Closing];
}

/// <summary>Documents the automatic posting reads. Each produces one entry per (type, id, key); a cancelled document gets a reversal per entry.</summary>
public static class GlSource
{
    public const string ArInvoice = "AR_INVOICE", ApInvoice = "AP_INVOICE", PaymentClaim = "PAYMENT_CLAIM", Expense = "EXPENSE",
        PaymentVoucher = "PAYMENT_VOUCHER", ReceiptVoucher = "RECEIPT_VOUCHER", CashVoucher = "CASH_VOUCHER", BankTxn = "BANK_TXN",
        StockDoc = "STOCK_DOC", Depreciation = "DEPRECIATION_RUN", ProjectLedger = "PROJECT_LEDGER", Closing = "GL_CLOSING";

    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        [ArInvoice] = "Hóa đơn bán ra",
        [ApInvoice] = "Hóa đơn mua vào",
        [PaymentClaim] = "Hồ sơ thanh toán được xác nhận",
        [Expense] = "Phiếu yêu cầu thanh toán chi phí",
        [PaymentVoucher] = "Phiếu chi (lệnh chi đã xác nhận)",
        [ReceiptVoucher] = "Phiếu thu",
        [CashVoucher] = "Phiếu thu / chi khác",
        [BankTxn] = "Giao dịch ngân hàng nhập tay",
        [StockDoc] = "Phiếu kho",
        [Depreciation] = "Trích khấu hao",
        [ProjectLedger] = "Sổ chi phí dự án (nghiệm thu, nhân công, chi phí máy, phân bổ)",
        [Closing] = "Kết chuyển cuối kỳ",
    };
}

public static class GlIssueCode
{
    public const string RoleMissing = "ROLE_MISSING", Unbalanced = "UNBALANCED", PeriodClosed = "PERIOD_CLOSED", Foreign = "FX_NOT_SUPPORTED",
        RateMissing = "FX_RATE_MISSING";
}

/// <summary>
/// One side of a document's entry, signed: amount &gt; 0 is a debit, &lt; 0 a credit. Rows of one (type, id, key) form one entry.
/// <see cref="CurrencyId"/> (V057): the document's currency when it is not the base currency – the amount is then in that currency and is converted
/// at the company's rate. <see cref="Foreign"/>: a foreign-currency document the rules cannot convert (stock valued in a foreign currency, a transfer
/// between accounts in different currencies) – reported, never posted.
/// <see cref="RateCurrencyId"/> (E16): the amounts are in that currency and every line is converted at its rate, while each monetary line keeps its own
/// original amount (<see cref="CurrencyId"/> / <see cref="FxAmount"/>) – a transfer between two foreign-currency accounts (USD → EUR) is valued at the
/// rate of the currency sent.
/// </summary>
public sealed record GlSourceLine(string SourceType, long SourceId, string SourceKey, DateOnly EntryDate, string? SourceNo, string Description, string Role,
    decimal Amount, long? PartnerId, long? ProjectId, long? BankAccountId, bool Foreign, long? CurrencyId = null, decimal? FxAmount = null,
    long? RateCurrencyId = null);

/// <summary>An automatic entry whose document was cancelled / voided / replaced afterwards and that has no reversal yet.</summary>
public sealed record GlReversible(long EntryId, string SourceType, long SourceId, string SourceKey, DateOnly EntryDate, string? SourceNo, string Description,
    DateOnly CancelDate);

public sealed record GlCancelled(string SourceType, long SourceId, DateOnly CancelDate);

public sealed record GlPeriod(DateOnly StartDate, DateOnly EndDate);

public sealed record GlEntryState(string Kind, bool Reversed, DateOnly EntryDate);

public sealed record GlAccountRef(long Id, string Code, string Name, bool IsPostable, bool IsActive, bool TrackPartner, bool TrackProject);

/// <summary>A journal line. CurrencyId / FxAmount (V057): the original-currency amount, signed (debit &gt; 0), on monetary accounts of foreign documents.</summary>
public sealed record GlDraftLine(long AccountId, string AccountCode, decimal Debit, decimal Credit, long? PartnerId, long? ProjectId, long? BankAccountId,
    string? Description, long? CurrencyId = null, decimal? FxAmount = null)
{
    /// <summary>The same line on the other side (reversal / cancellation): amounts and the foreign amount change sign.</summary>
    public GlDraftLine Swapped() => this with { Debit = Credit, Credit = Debit, FxAmount = -FxAmount };
}

public sealed record GlDraft(string? SourceType, long? SourceId, string? SourceKey, DateOnly EntryDate, string? SourceNo, string Description, string Kind,
    long? ReversesId, IReadOnlyList<GlDraftLine> Lines)
{
    public decimal Total => Lines.Sum(l => l.Debit);
}

public sealed record GlIssue(string SourceType, long SourceId, string SourceKey, string? SourceNo, DateOnly? EntryDate, string Code, string Message);

/// <summary>Pure rule application: groups source rows into entries, resolves roles to accounts, checks balance. No I/O – unit tested.</summary>
public static class GlPostingRules
{
    public static (List<GlDraft> Drafts, List<GlIssue> Issues) Build(IEnumerable<GlSourceLine> rows, IReadOnlyDictionary<string, GlAccountRef> roles,
        GlFxRates? fx = null)
    {
        var drafts = new List<GlDraft>();
        var issues = new List<GlIssue>();
        foreach (var g in rows.GroupBy(r => (r.SourceType, r.SourceId, r.SourceKey)).OrderBy(g => g.Min(r => r.EntryDate)).ThenBy(g => g.Key.SourceId))
        {
            var lines = g.Where(r => r.Amount != 0).ToList();
            if (lines.Count == 0) continue; // nothing to post (e.g. a contract invoice without VAT)
            var head = lines[0];
            GlIssue Issue(string code, string msg) => new(g.Key.SourceType, g.Key.SourceId, g.Key.SourceKey, head.SourceNo, head.EntryDate, code, msg);
            if (lines.Any(l => l.Foreign))
            {
                issues.Add(Issue(GlIssueCode.Foreign, "Chứng từ ngoại tệ không quy đổi tự động được (phiếu nhập kho theo đơn mua ngoại tệ ghi sổ trước khi có quy đổi giá nhập, "
                    + "phiếu chi / thu mà loại tiền của công nợ khác loại tiền của tài khoản, chuyển tiền khác loại tiền chưa ghi số tiền nhận) – "
                    + "kế toán hạch toán thủ công bằng bút toán quy đổi VND."));
                continue;
            }
            if (lines.Sum(l => l.Amount) != 0)
            {
                issues.Add(Issue(GlIssueCode.Unbalanced, $"Bút toán không cân: chênh lệch {lines.Sum(l => l.Amount):N0}."));
                continue;
            }
            // Foreign-currency document: every amount × the rate of the document date; the monetary lines keep the original amount.
            var fxAmounts = new Dictionary<object, decimal>(ReferenceEqualityComparer.Instance);
            if (lines.FirstOrDefault(l => l.RateCurrencyId is not null)?.RateCurrencyId is { } valued)
            {
                if (lines.Any(l => l.RateCurrencyId is { } c && c != valued))
                {
                    issues.Add(Issue(GlIssueCode.Foreign, "Chứng từ có nhiều loại ngoại tệ – kế toán hạch toán thủ công."));
                    continue;
                }
                var rate = fx?.Rate(valued, head.EntryDate);
                if (rate is null)
                {
                    issues.Add(Issue(GlIssueCode.RateMissing, $"Chưa có tỷ giá {fx?.Code(valued) ?? "ngoại tệ"} trong {GlFxRates.MaxAgeDays} ngày đến "
                        + $"{head.EntryDate:dd/MM/yyyy} – nhập ở Sổ cái → Tỷ giá rồi định khoản lại."));
                    continue;
                }
                var converted = GlFxRates.Convert(lines.Select(l => l.Amount).ToList(), rate.Value, lines.Select(l => l.FxAmount is not null).ToList());
                for (var i = 0; i < lines.Count; i++)
                {
                    var vnd = lines[i] with { Amount = converted[i] };
                    if (lines[i].FxAmount is { } own && lines[i].CurrencyId is not null) fxAmounts[vnd] = own;
                    lines[i] = vnd;
                }
                lines = lines.Where(l => l.Amount != 0).ToList();
                if (lines.Count == 0) continue;
            }
            else if (lines.Any(l => l.FxAmount is not null))
            {
                // Already valued in VND by the source (stock received on a foreign order): keep the original amount given on the monetary lines.
                foreach (var l in lines.Where(l => l.FxAmount is not null && l.CurrencyId is not null)) fxAmounts[l] = l.FxAmount!.Value;
            }
            else if (lines.FirstOrDefault(l => l.CurrencyId is not null)?.CurrencyId is { } currency)
            {
                if (lines.Any(l => l.CurrencyId is { } c && c != currency))
                {
                    issues.Add(Issue(GlIssueCode.Foreign, "Chứng từ có nhiều loại ngoại tệ – kế toán hạch toán thủ công."));
                    continue;
                }
                var rate = fx?.Rate(currency, head.EntryDate);
                if (rate is null)
                {
                    issues.Add(Issue(GlIssueCode.RateMissing, $"Chưa có tỷ giá {fx?.Code(currency) ?? "ngoại tệ"} trong {GlFxRates.MaxAgeDays} ngày đến "
                        + $"{head.EntryDate:dd/MM/yyyy} – nhập ở Sổ cái → Tỷ giá rồi định khoản lại."));
                    continue;
                }
                var converted = GlFxRates.Convert(lines.Select(l => l.Amount).ToList(), rate.Value, lines.Select(l => GlFxRates.IsMonetary(l.Role)).ToList());
                for (var i = 0; i < lines.Count; i++)
                {
                    var vnd = lines[i] with { Amount = converted[i] };
                    if (GlFxRates.IsMonetary(lines[i].Role)) fxAmounts[vnd] = lines[i].Amount;
                    lines[i] = vnd;
                }
                lines = lines.Where(l => l.Amount != 0).ToList();
                if (lines.Count == 0) continue;
            }
            var missing = lines.Select(l => l.Role).Distinct().Where(r => !roles.TryGetValue(r, out var a) || !a.IsPostable || !a.IsActive).ToList();
            if (missing.Count > 0)
            {
                issues.Add(Issue(GlIssueCode.RoleMissing, $"Chưa gán tài khoản hạch toán chi tiết đang dùng cho: {string.Join(", ", missing)}."));
                continue;
            }
            var draftLines = lines
                .Select(l => new GlDraftLine(roles[l.Role].Id, roles[l.Role].Code, l.Amount > 0 ? l.Amount : 0, l.Amount < 0 ? -l.Amount : 0,
                    l.PartnerId, roles[l.Role].TrackProject || l.ProjectId is not null ? l.ProjectId : null, l.BankAccountId, null,
                    fxAmounts.ContainsKey(l) ? l.CurrencyId : null, fxAmounts.TryGetValue(l, out var fa) ? fa : null))
                .OrderByDescending(l => l.Debit > 0).ToList();
            drafts.Add(new GlDraft(g.Key.SourceType, g.Key.SourceId, g.Key.SourceKey, head.EntryDate, head.SourceNo, head.Description, GlKind.Auto, null, draftLines));
        }
        return (drafts, issues);
    }

    /// <summary>Reversal: same accounts and dimensions, sides swapped, dated the cancellation (never before the entry itself).</summary>
    public static GlDraft Reverse(GlReversible r, IReadOnlyList<GlDraftLine> original) =>
        new(r.SourceType, r.SourceId, ReversalKey(r.SourceKey), r.CancelDate < r.EntryDate ? r.EntryDate : r.CancelDate, r.SourceNo,
            Clip("Hủy: " + r.Description, 500), GlKind.Reversal, r.EntryId,
            original.Select(l => l.Swapped()).OrderByDescending(l => l.Debit > 0).ToList());

    public static string ReversalKey(string key) => Clip("X" + key, 20);

    public static string Clip(string s, int n) => s.Length <= n ? s : s[..n];
}

// ---------- DTOs ----------

public sealed record GlSettingDto(long CompanyId, string Regime, bool Enabled, DateOnly? StartDate, DateTime? EnabledAt, string? EnabledByName, DateTime? LastRunAt,
    int AccountCount, int MappedRoles, int TotalRoles, int EntryCount, int IssueCount, string? RowVersion, string InventoryMethod = GlOptions.Perpetual,
    int FiscalYearStartMonth = 1)
{
    public bool CanView { get; init; }
    public bool CanManage { get; init; }
    public bool CanSetup { get; init; }
}

/// <summary>E18 / E20: inventory method (PERPETUAL / PERIODIC) and the first month of the fiscal year.</summary>
public sealed record GlOptionsInput(string? InventoryMethod, int? FiscalYearStartMonth, string? RowVersion);

public static class GlOptions
{
    public const string Perpetual = "PERPETUAL", Periodic = "PERIODIC";
    public static readonly string[] Methods = [Perpetual, Periodic];
}

/// <summary>E20: the fiscal year (năm tài chính) containing a date, for a company whose year starts in <c>startMonth</c> (1 = calendar year).</summary>
public static class GlFiscalYear
{
    public static DateOnly Start(DateOnly d, int startMonth)
    {
        var m = startMonth is >= 1 and <= 12 ? startMonth : 1;
        return new DateOnly(d.Month >= m ? d.Year : d.Year - 1, m, 1);
    }

    public static DateOnly End(DateOnly d, int startMonth) => Start(d, startMonth).AddYears(1).AddDays(-1);

    public static bool IsYearEnd(DateOnly d, int startMonth) => d == End(d, startMonth);

    /// <summary>The fiscal year named <paramref name="year"/> (the calendar year it starts in): its first and last day.</summary>
    public static (DateOnly From, DateOnly To) OfYear(int year, int startMonth)
    {
        var from = new DateOnly(year, startMonth is >= 1 and <= 12 ? startMonth : 1, 1);
        return (from, from.AddYears(1).AddDays(-1));
    }
}

public sealed record GlAccountDto(long Id, string Code, string Name, string? ParentCode, string Nature, bool IsPostable, bool IsActive, bool IsSystem,
    bool TrackPartner, bool TrackProject, string? Note, bool Used, string? RowVersion);

public sealed record GlAccountInput(string? Code, string? Name, string? Nature, bool IsActive = true, bool TrackPartner = false, bool TrackProject = false,
    string? Note = null, string? RowVersion = null);

public sealed record GlRoleDto(string RoleCode, string Label, string DefaultAccount, long? AccountId, string? AccountCode, string? AccountName, bool Valid)
{
    /// <summary>POSTING (needed to enable automatic posting) or CLOSING (needed for the period-end closing only).</summary>
    public string Group { get; init; } = "POSTING";
}

public sealed record GlRoleInput(string RoleCode, long AccountId);

public sealed record GlSourceSummary(string SourceType, string Label, int Entries, decimal Amount);

public sealed record GlAccountTotal(string AccountCode, string AccountName, decimal Debit, decimal Credit);

public sealed record GlReconItem(string Code, string Label, decimal Subledger, decimal Ledger, string Note)
{
    public decimal Difference => Ledger - Subledger;
    /// <summary>Known, computable reasons for the difference (signed as Ledger − Subledger).</summary>
    public IReadOnlyList<GlReconPart> Explained { get; init; } = [];
    public decimal Unexplained => Difference - Explained.Sum(e => e.Amount);
}

public sealed record GlReconPart(string Label, decimal Amount);

public sealed record GlPreview(DateOnly StartDate, int EntryCount, int ReversalCount, decimal TotalDebit, IReadOnlyList<GlSourceSummary> Sources,
    IReadOnlyList<GlAccountTotal> Accounts, int IssueCount, IReadOnlyList<GlIssue> Issues, IReadOnlyList<GlReconItem> Reconciliation,
    int ClosedPeriodEntries);

public sealed record GlRunDto(long Id, string Mode, DateTime StartedAt, DateTime? FinishedAt, string Status, int EntryCount, int IssueCount, decimal TotalDebit,
    string? Message, string? CreatedByName);

public sealed record GlIssueDto(long Id, string SourceType, long SourceId, string SourceKey, string? SourceNo, DateOnly? EntryDate, string Code, string Message,
    DateTime FirstSeenAt, DateTime LastSeenAt);

public sealed class GlEntryQuery : ListQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Kind { get; set; }
    public string? SourceType { get; set; }
    public long? AccountId { get; set; }
}

public sealed record GlEntryListItem(long Id, string EntryNo, DateOnly EntryDate, string Kind, string? SourceType, long? SourceId, string? SourceNo,
    string Description, decimal TotalAmount, bool Reversed, string? Accounts);

public sealed record GlLineDto(long Id, int LineNo, long AccountId, string AccountCode, string AccountName, decimal Debit, decimal Credit, long? PartnerId,
    string? PartnerName, long? ProjectId, string? ProjectCode, long? BankAccountId, string? BankAccountCode, string? Description, string? CurrencyCode,
    decimal? FxAmount);

public sealed record GlEntryDetail(long Id, string EntryNo, DateOnly EntryDate, string Kind, string? SourceType, long? SourceId, string? SourceKey,
    string? SourceNo, string Description, decimal TotalAmount, long? ReversesId, string? ReversesNo, long? ReversedById, string? ReversedByNo,
    DateTime CreatedAt, string? CreatedByName)
{
    public IReadOnlyList<GlLineDto> Lines { get; init; } = [];
    public bool CanReverse { get; init; }
}

/// <summary>A manual line. CurrencyCode / FxAmount (V057, optional): the original-currency amount (positive, same side as the VND amount) of a monetary
/// line in foreign currency – e.g. the opening balance of a USD account – so the period-end revaluation includes it.</summary>
public sealed record GlLineInput(long AccountId, decimal Debit, decimal Credit, long? PartnerId = null, long? ProjectId = null, long? BankAccountId = null,
    string? Description = null, string? CurrencyCode = null, decimal? FxAmount = null);

public sealed record GlEntryInput(DateOnly? EntryDate, string? Kind, string? Description, IReadOnlyList<GlLineInput>? Lines);

public sealed record GlReverseInput(DateOnly? Date, string? Reason);

/// <summary>Sums of one postable account and partner for a trial balance (opening net = debit − credit before From; period = From..To).</summary>
public sealed record GlAccountSums(long AccountId, long? PartnerId, decimal OpeningNet, decimal PeriodDebit, decimal PeriodCredit);

public sealed record GlTrialRow(string Code, string Name, int Level, bool IsPostable, decimal OpeningDebit, decimal OpeningCredit, decimal PeriodDebit,
    decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit);

public sealed record GlTrialBalance(DateOnly From, DateOnly To, IReadOnlyList<GlTrialRow> Rows, GlTrialRow Total, bool Balanced);

public sealed record GlLedgerRow(long EntryId, string EntryNo, DateOnly EntryDate, string? SourceNo, string Description, string? ContraAccounts,
    decimal Debit, decimal Credit, string? PartnerName, string? ProjectCode)
{
    public decimal Balance { get; init; }
}

public sealed record GlAccountLedger(string AccountCode, string AccountName, DateOnly From, DateOnly To, decimal OpeningBalance, decimal PeriodDebit,
    decimal PeriodCredit, decimal ClosingBalance, IReadOnlyList<GlLedgerRow> Rows, bool Truncated);

public sealed record GlOpeningSuggestion(DateOnly AsOf, IReadOnlyList<GlLineInput> Lines, string Note);

/// <summary>Balance of a role's account, all time, split by bank account where the line carries one.</summary>
/// <summary>Turnover per account and bank account; FxAmount: the original-currency net of the lines that carry one (V057).</summary>
public sealed record GlBalanceRow(long AccountId, long? BankAccountId, decimal Debit, decimal Credit, decimal FxAmount = 0);

public sealed record GlSubledger(decimal OpenReceivables, decimal OpenPayables, decimal StockValue, decimal ProjectCost, decimal ProjectRevenue)
{
    public IReadOnlyList<GlBankBalance> Banks { get; init; } = [];
}

/// <summary>Sub-ledger items the ledger carries differently by design (all amounts positive as stored).</summary>
public sealed record GlDebtParts(decimal ArRetention, decimal ArRetentionReleased, decimal ArAdvanceRecovered, decimal ArAdvance, decimal ArClaimVat,
    decimal ArInvoicedContractVat, decimal ArOther, decimal ArUnallocated, decimal ApRetention, decimal ApRetentionReleased, decimal ApAdvanceRecovered,
    decimal ApAdvance, decimal ApOther);

/// <summary>
/// Stock account (152) against the stock ledger: movements of documents dated before the start date, the valuation residue of transfers (they post
/// nothing), the opening / manual entries posted to the stock account, and posted stock documents that have no automatic entry yet
/// (<see cref="Pending"/>: document id → stock value; not run yet, or not convertible).
/// </summary>
public sealed record GlStockParts(decimal BeforeStart, decimal Transfers, decimal ManualEntries)
{
    public IReadOnlyDictionary<long, decimal> Pending { get; init; } = new Dictionary<long, decimal>();
}

/// <summary>Per bank / cash account: transactions before the start date and the opening / manual entries posted to it.</summary>
public sealed record GlBankParts(long BankAccountId, decimal BeforeStart, decimal ManualEntries, decimal ManualFx = 0);

public sealed record GlBankBalance(long BankAccountId, string AccountCode, string AccountType, bool Foreign, decimal Balance, DateOnly OpeningDate,
    decimal OpeningBalance, long CurrencyId = 0);

public sealed record GlEnabledCompany(long TenantId, long CompanyId);

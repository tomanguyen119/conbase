-- =============================================================================
-- CONBASE – V015 strategic phase S6: Project Benchmark (see docs/10-strategic-audit.md, §3.5)
--   prj.Project (+)          – normalised attributes without which projects cannot be compared: gross floor area, floors, region, province,
--                              delivery method; a project can be kept out of benchmarks with a reason (abnormal project).
--   bmk.Definition           – the metric catalogue (system data, not tenant data): definition, formula, unit, data source, data period,
--                              comparison condition, minimum sample, whether it needs the floor area / a completed project.
--   bmk.DataSet              – one computation run for a company as of a date (the observations below are its snapshot).
--   bmk.Observation          – the value of one metric for one project (or one supplier/subcontractor) in a data set, with numerator,
--                              denominator, number of source records and the project's attributes AT THAT TIME; or EXCLUDED with the reason.
--   bmk.Comparison           – a saved comparison / benchmark report: subject, criteria, peers count and the result frozen at that moment.
--   bmk.SharingConsent       – append-only history of a company's decisions to share (or not) each category of data with the industry pool.
--   bmk.IndustryObservation  – the industry pool: ANONYMISED values only (no tenant, company or project id – keyed by one-way hashes),
--                              written only for categories the company has consented to, deleted when the consent is withdrawn.
--                              It is read only through aggregates that meet the anonymity thresholds (see BenchmarkValues).
-- No benchmark value is ever typed in: every observation is computed from posted ERP records.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'bmk') IS NULL EXEC(N'CREATE SCHEMA bmk AUTHORIZATION dbo');
GO

-- ------------------------------------------------------------------ project attributes
IF COL_LENGTH(N'prj.Project', N'GrossFloorArea') IS NULL ALTER TABLE prj.Project ADD GrossFloorArea decimal(18,2) NULL;
IF COL_LENGTH(N'prj.Project', N'FloorsAbove') IS NULL ALTER TABLE prj.Project ADD FloorsAbove smallint NULL;
IF COL_LENGTH(N'prj.Project', N'FloorsBelow') IS NULL ALTER TABLE prj.Project ADD FloorsBelow smallint NULL;
IF COL_LENGTH(N'prj.Project', N'Region') IS NULL ALTER TABLE prj.Project ADD Region nvarchar(20) NULL;
IF COL_LENGTH(N'prj.Project', N'Province') IS NULL ALTER TABLE prj.Project ADD Province nvarchar(100) NULL;
IF COL_LENGTH(N'prj.Project', N'DeliveryMethod') IS NULL ALTER TABLE prj.Project ADD DeliveryMethod nvarchar(30) NULL;
IF COL_LENGTH(N'prj.Project', N'BenchmarkExcluded') IS NULL
    ALTER TABLE prj.Project ADD BenchmarkExcluded bit NOT NULL CONSTRAINT DF_prj_Project_BenchmarkExcluded DEFAULT (0);
IF COL_LENGTH(N'prj.Project', N'BenchmarkExcludedReason') IS NULL ALTER TABLE prj.Project ADD BenchmarkExcludedReason nvarchar(500) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_Project_BenchmarkProfile')
    ALTER TABLE prj.Project ADD CONSTRAINT CK_prj_Project_BenchmarkProfile CHECK (
        (GrossFloorArea IS NULL OR GrossFloorArea > 0)
        AND (FloorsAbove IS NULL OR FloorsAbove BETWEEN 0 AND 300)
        AND (FloorsBelow IS NULL OR FloorsBelow BETWEEN 0 AND 20)
        AND (Region IS NULL OR Region IN (N'NORTH', N'CENTRAL', N'HIGHLANDS', N'SOUTH'))
        AND (DeliveryMethod IS NULL OR DeliveryMethod IN (N'GENERAL_CONTRACTOR', N'EPC', N'DESIGN_BUILD', N'CONSTRUCTION_ONLY', N'SUBCONTRACTOR'))
        AND (BenchmarkExcluded = 0 OR BenchmarkExcludedReason IS NOT NULL));
GO

-- ------------------------------------------------------------------ metric catalogue
IF OBJECT_ID(N'bmk.Definition', N'U') IS NULL
CREATE TABLE bmk.Definition (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bmk_Definition PRIMARY KEY CLUSTERED,
    Code nvarchar(50) NOT NULL CONSTRAINT UQ_bmk_Definition_Code UNIQUE,
    MetricGroup nvarchar(20) NOT NULL,
    Subject nvarchar(10) NOT NULL CONSTRAINT DF_bmk_Definition_Subject DEFAULT (N'PROJECT'),
    Name nvarchar(255) NOT NULL,
    Definition nvarchar(1000) NOT NULL,
    Formula nvarchar(500) NOT NULL,
    Unit nvarchar(30) NOT NULL,
    DataSource nvarchar(500) NOT NULL,
    DataPeriod nvarchar(255) NOT NULL,
    ComparisonCondition nvarchar(500) NOT NULL,
    Direction nvarchar(15) NOT NULL,
    RequiresArea bit NOT NULL CONSTRAINT DF_bmk_Definition_RequiresArea DEFAULT (0),
    CompletedOnly bit NOT NULL CONSTRAINT DF_bmk_Definition_CompletedOnly DEFAULT (0),
    MinSample int NOT NULL CONSTRAINT DF_bmk_Definition_MinSample DEFAULT (3),
    ConsentCategory nvarchar(20) NULL,
    SortOrder int NOT NULL CONSTRAINT DF_bmk_Definition_SortOrder DEFAULT (0),
    IsActive bit NOT NULL CONSTRAINT DF_bmk_Definition_IsActive DEFAULT (1),
    VersionNo int NOT NULL CONSTRAINT DF_bmk_Definition_VersionNo DEFAULT (1),
    CONSTRAINT CK_bmk_Definition_Group CHECK (MetricGroup IN (N'COST', N'SCHEDULE', N'PRODUCTIVITY', N'QUALITY', N'FINANCIAL', N'SUPPLIER')),
    CONSTRAINT CK_bmk_Definition_Subject CHECK (Subject IN (N'PROJECT', N'PARTNER')),
    CONSTRAINT CK_bmk_Definition_Direction CHECK (Direction IN (N'LOWER_BETTER', N'HIGHER_BETTER', N'NEUTRAL')),
    CONSTRAINT CK_bmk_Definition_MinSample CHECK (MinSample >= 3),
    -- supplier data never leaves the company: partner metrics have no consent category, so they can never reach the industry pool
    CONSTRAINT CK_bmk_Definition_Consent CHECK (ConsentCategory IS NULL OR (Subject = N'PROJECT' AND ConsentCategory IN (N'COST', N'SCHEDULE', N'PRODUCTIVITY', N'QUALITY', N'FINANCIAL')))
);
GO

MERGE bmk.Definition AS t
USING (VALUES
 -- Code, Group, Subject, Name, Definition, Formula, Unit, Source, Period, Condition, Direction, RequiresArea, CompletedOnly, Consent, Sort
 (N'COST_TOTAL', N'COST', N'PROJECT', N'Tổng chi phí thực tế', N'Tổng chi phí đã phát sinh của dự án (đã trừ bút toán đảo).',
  N'Σ sổ chi phí dự án (COST, INCURRED)', N'VND', N'fin.ProjectLedger – chi phí đã phát sinh (phiếu xuất kho, hóa đơn NCC, nghiệm thu thầu phụ, nhân công HrOnline, chi phí thiết bị)',
  N'Lũy kế từ khởi công đến ngày tính', N'Cùng loại công trình và cùng nhóm quy mô giá trị hợp đồng', N'NEUTRAL', 0, 0, N'COST', 10),
 (N'COST_PER_M2', N'COST', N'PROJECT', N'Chi phí trên m² sàn', N'Chi phí thực tế chia cho tổng diện tích sàn xây dựng của dự án.',
  N'Tổng chi phí thực tế ÷ diện tích sàn', N'VND/m²', N'fin.ProjectLedger (INCURRED) + diện tích sàn khai báo của dự án',
  N'Lũy kế đến ngày tính; chỉ dự án đã hoàn thành để không so dự án dở dang với dự án xong', N'Cùng loại công trình và cùng nhóm diện tích sàn; năm khởi công trong khoảng lọc', N'LOWER_BETTER', 1, 1, N'COST', 20),
 (N'COST_SHARE_LABOR', N'COST', N'PROJECT', N'Tỷ trọng chi phí nhân công', N'Phần chi phí thực tế thuộc mã chi phí nhóm nhân công.',
  N'Σ INCURRED mã chi phí LABOR ÷ tổng chi phí thực tế × 100', N'%', N'fin.ProjectLedger theo est.CostCode.CostElement',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình; chi phí chưa gắn mã chi phí làm giảm độ tin cậy (xem số bút toán chưa gắn mã)', N'NEUTRAL', 0, 0, N'COST', 30),
 (N'COST_SHARE_MATERIAL', N'COST', N'PROJECT', N'Tỷ trọng chi phí vật tư', N'Phần chi phí thực tế thuộc mã chi phí nhóm vật tư.',
  N'Σ INCURRED mã chi phí MATERIAL ÷ tổng chi phí thực tế × 100', N'%', N'fin.ProjectLedger theo est.CostCode.CostElement',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'NEUTRAL', 0, 0, N'COST', 40),
 (N'COST_SHARE_EQUIPMENT', N'COST', N'PROJECT', N'Tỷ trọng chi phí thiết bị', N'Phần chi phí thực tế thuộc mã chi phí nhóm máy, thiết bị.',
  N'Σ INCURRED mã chi phí EQUIPMENT ÷ tổng chi phí thực tế × 100', N'%', N'fin.ProjectLedger theo est.CostCode.CostElement',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'NEUTRAL', 0, 0, N'COST', 50),
 (N'COST_SHARE_SUBCONTRACT', N'COST', N'PROJECT', N'Tỷ trọng chi phí thầu phụ', N'Phần chi phí thực tế thuộc mã chi phí nhóm thầu phụ.',
  N'Σ INCURRED mã chi phí SUBCONTRACT ÷ tổng chi phí thực tế × 100', N'%', N'fin.ProjectLedger theo est.CostCode.CostElement',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình và cùng hình thức tổng thầu', N'NEUTRAL', 0, 0, N'COST', 60),
 (N'COST_OVERRUN_PCT', N'COST', N'PROJECT', N'Vượt ngân sách', N'Mức chi phí (lấy số lớn hơn giữa đã cam kết và đã phát sinh) vượt ngân sách đã duyệt hiện hành.',
  N'(max(Σ COMMITTED, Σ INCURRED) − ngân sách đã duyệt) ÷ ngân sách đã duyệt × 100', N'%', N'fin.ProjectLedger + fin.Budget (bản đã duyệt hiện hành)',
  N'Đến ngày tính', N'Cùng loại công trình; chỉ dự án có ngân sách đã duyệt', N'LOWER_BETTER', 0, 0, N'COST', 70),
 (N'COST_EXPOSURE_PER_M2', N'COST', N'PROJECT', N'Chi phí đã cam kết trên m² sàn', N'Chi phí đã cam kết hoặc đã phát sinh (lấy số lớn hơn) chia cho diện tích sàn – dùng để cảnh báo sớm dự án đang thi công có nguy cơ vượt mức chi phí của các dự án tương đồng đã hoàn thành.',
  N'max(Σ COMMITTED, Σ INCURRED) ÷ diện tích sàn', N'VND/m²', N'fin.ProjectLedger (cam kết từ đơn mua hàng, hợp đồng thầu phụ; phát sinh) + diện tích sàn khai báo',
  N'Đến ngày tính (dự án đang thi công hoặc đã hoàn thành)', N'So với chi phí trên m² của dự án cùng loại, cùng nhóm diện tích sàn ĐÃ HOÀN THÀNH', N'LOWER_BETTER', 1, 0, N'COST', 80),
 (N'DURATION_DAYS', N'SCHEDULE', N'PROJECT', N'Thời gian thi công', N'Số ngày từ khởi công đến hoàn thành thực tế.',
  N'Ngày hoàn thành thực tế − ngày khởi công', N'ngày', N'prj.Project (ngày khởi công, ngày hoàn thành thực tế)',
  N'Dự án đã hoàn thành', N'Cùng loại công trình và cùng nhóm diện tích sàn hoặc giá trị hợp đồng', N'LOWER_BETTER', 0, 1, N'SCHEDULE', 110),
 (N'PROJECT_DELAY_DAYS', N'SCHEDULE', N'PROJECT', N'Số ngày chậm so với kế hoạch dự án', N'Ngày hoàn thành thực tế trừ ngày hoàn thành kế hoạch (âm = sớm).',
  N'Ngày hoàn thành thực tế − ngày hoàn thành kế hoạch', N'ngày', N'prj.Project',
  N'Dự án đã hoàn thành', N'Cùng loại công trình', N'LOWER_BETTER', 0, 1, N'SCHEDULE', 120),
 (N'WBS_ON_TIME_RATE', N'SCHEDULE', N'PROJECT', N'Tỷ lệ hạng mục hoàn thành đúng hạn', N'Phần hạng mục WBS (cấp lá) đã hoàn thành không trễ hạn kế hoạch.',
  N'Số hạng mục lá có ngày kết thúc thực tế ≤ kế hoạch ÷ số hạng mục lá đã kết thúc có kế hoạch × 100', N'%', N'prj.WbsItem (ngày kế hoạch, ngày thực tế)',
  N'Các hạng mục đã kết thúc đến ngày tính', N'Cùng loại công trình', N'HIGHER_BETTER', 0, 0, N'SCHEDULE', 130),
 (N'WBS_AVG_DELAY_DAYS', N'SCHEDULE', N'PROJECT', N'Số ngày chậm trung bình của hạng mục', N'Trung bình số ngày trễ của các hạng mục WBS lá đã kết thúc (hạng mục đúng hạn tính 0).',
  N'Σ max(0, kết thúc thực tế − kết thúc kế hoạch) ÷ số hạng mục lá đã kết thúc có kế hoạch', N'ngày', N'prj.WbsItem',
  N'Các hạng mục đã kết thúc đến ngày tính', N'Cùng loại công trình', N'LOWER_BETTER', 0, 0, N'SCHEDULE', 140),
 (N'REWORK_RATE', N'SCHEDULE', N'PROJECT', N'Tỷ lệ công việc phải làm lại', N'Phần hạng mục WBS đã kiểm tra chất lượng có ít nhất một lần không đạt (phải sửa và kiểm tra lại).',
  N'Số hạng mục có kiểm tra công việc FAIL/CONDITIONAL ÷ số hạng mục có kiểm tra công việc hoàn tất × 100', N'%', N'ops.QualityInspection (công việc, điểm dừng)',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'LOWER_BETTER', 0, 0, N'SCHEDULE', 150),
 (N'LABOR_MANDAYS_PER_M2', N'PRODUCTIVITY', N'PROJECT', N'Công lao động trên m² sàn', N'Tổng số công (người × ngày) trong nhật ký đã xác nhận chia cho diện tích sàn.',
  N'Σ số người trong nhật ký công trường đã xác nhận ÷ diện tích sàn', N'công/m²', N'ops.SiteDiary (trạng thái CONFIRMED)',
  N'Dự án đã hoàn thành', N'Cùng loại công trình và cùng nhóm diện tích sàn', N'LOWER_BETTER', 1, 1, N'PRODUCTIVITY', 210),
 (N'VALUE_PER_MANDAY', N'PRODUCTIVITY', N'PROJECT', N'Giá trị nghiệm thu trên một công', N'Giá trị khối lượng được chủ đầu tư nghiệm thu chia cho tổng số công lao động.',
  N'Σ giá trị biên bản nghiệm thu chủ đầu tư đã duyệt ÷ Σ số người trong nhật ký đã xác nhận', N'VND/công', N'acp.Acceptance (INVESTOR, APPROVED) + ops.SiteDiary (CONFIRMED)',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'HIGHER_BETTER', 0, 0, N'PRODUCTIVITY', 220),
 (N'EQUIPMENT_HOURS_PER_M2', N'PRODUCTIVITY', N'PROJECT', N'Giờ máy trên m² sàn', N'Tổng giờ hoạt động của thiết bị ghi nhận tại dự án chia cho diện tích sàn.',
  N'Σ giờ máy (nhật ký thiết bị) ÷ diện tích sàn', N'giờ/m²', N'eqp.UsageLog',
  N'Dự án đã hoàn thành', N'Cùng loại công trình và cùng nhóm diện tích sàn', N'LOWER_BETTER', 1, 1, N'PRODUCTIVITY', 230),
 (N'AREA_PER_DAY', N'PRODUCTIVITY', N'PROJECT', N'Diện tích sàn hoàn thành mỗi ngày', N'Diện tích sàn chia cho số ngày thi công thực tế.',
  N'Diện tích sàn ÷ (ngày hoàn thành thực tế − ngày khởi công)', N'm²/ngày', N'prj.Project',
  N'Dự án đã hoàn thành', N'Cùng loại công trình và cùng nhóm diện tích sàn', N'HIGHER_BETTER', 1, 1, N'PRODUCTIVITY', 240),
 (N'MATERIAL_ISSUE_PER_M2', N'PRODUCTIVITY', N'PROJECT', N'Giá trị vật tư tiêu hao trên m² sàn', N'Giá trị vật tư xuất kho cho dự án (trừ nhập trả từ công trường) chia cho diện tích sàn.',
  N'(Σ giá trị xuất kho − Σ giá trị nhập trả từ công trường) ÷ diện tích sàn', N'VND/m²', N'inv.StockLedger theo chứng từ kho của dự án',
  N'Dự án đã hoàn thành', N'Cùng loại công trình và cùng nhóm diện tích sàn', N'LOWER_BETTER', 1, 1, N'PRODUCTIVITY', 250),
 (N'NCR_PER_1000M2', N'QUALITY', N'PROJECT', N'Số NCR trên 1.000 m² sàn', N'Số phiếu không phù hợp (NCR) của dự án quy về 1.000 m² sàn.',
  N'Số NCR ÷ diện tích sàn × 1.000', N'NCR/1.000 m²', N'ops.NonConformance',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình và cùng nhóm diện tích sàn', N'LOWER_BETTER', 1, 0, N'QUALITY', 310),
 (N'MAJOR_NCR_SHARE', N'QUALITY', N'PROJECT', N'Tỷ lệ lỗi nghiêm trọng', N'Phần NCR mức MAJOR hoặc CRITICAL trong tổng số NCR.',
  N'Số NCR MAJOR + CRITICAL ÷ tổng số NCR × 100', N'%', N'ops.NonConformance',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'LOWER_BETTER', 0, 0, N'QUALITY', 320),
 (N'INSPECTION_FAIL_RATE', N'QUALITY', N'PROJECT', N'Tỷ lệ kiểm tra không đạt', N'Phần lượt kiểm tra chất lượng hoàn tất có kết quả không đạt.',
  N'Số lượt kiểm tra FAIL ÷ số lượt kiểm tra đã hoàn tất × 100', N'%', N'ops.QualityInspection (DONE)',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'LOWER_BETTER', 0, 0, N'QUALITY', 330),
 (N'FIRST_PASS_RATE', N'QUALITY', N'PROJECT', N'Tỷ lệ đạt nghiệm thu lần đầu', N'Phần hạng mục WBS có lượt kiểm tra công việc đầu tiên đạt.',
  N'Số hạng mục có lượt kiểm tra công việc đầu tiên PASS ÷ số hạng mục có kiểm tra công việc hoàn tất × 100', N'%', N'ops.QualityInspection (WORK, HOLD_POINT, FINAL)',
  N'Lũy kế đến ngày tính', N'Cùng loại công trình', N'HIGHER_BETTER', 0, 0, N'QUALITY', 340),
 (N'GROSS_MARGIN_PCT', N'FINANCIAL', N'PROJECT', N'Biên lợi nhuận gộp thực tế', N'Chênh lệch doanh thu và chi phí đã ghi nhận so với doanh thu.',
  N'(Σ REVENUE INCURRED − Σ COST INCURRED) ÷ Σ REVENUE INCURRED × 100', N'%', N'fin.ProjectLedger (doanh thu từ nghiệm thu/IPC chủ đầu tư, chi phí phát sinh)',
  N'Dự án đã hoàn thành (dự án dở dang lệch do doanh thu và chi phí ghi nhận khác thời điểm)', N'Cùng loại công trình và cùng hình thức hợp đồng', N'HIGHER_BETTER', 0, 1, N'FINANCIAL', 410),
 (N'COLLECTION_DAYS', N'FINANCIAL', N'PROJECT', N'Thời gian thu hồi công nợ', N'Số ngày bình quân (gia quyền theo số tiền) từ khi ghi nhận khoản phải thu đến khi tiền về tài khoản.',
  N'Σ (ngày tiền về − ngày ghi nhận phải thu) × số tiền ÷ Σ số tiền', N'ngày', N'fin.Receivable + pay.BankTransaction (tiền vào gắn khoản phải thu)',
  N'Các khoản đã thu đến ngày tính', N'Cùng loại công trình và cùng hình thức hợp đồng', N'LOWER_BETTER', 0, 0, N'FINANCIAL', 420),
 (N'ON_TIME_PAYMENT_RATE', N'FINANCIAL', N'PROJECT', N'Tỷ lệ thanh toán đúng hạn', N'Phần khoản phải trả đã thanh toán đủ mà lệnh chi cuối cùng được xác nhận không muộn hơn hạn thanh toán.',
  N'Số khoản phải trả PAID có ngày xác nhận chi cuối ≤ hạn ÷ số khoản phải trả PAID × 100', N'%', N'fin.Payable + pay.PaymentOrder (CONFIRMED)',
  N'Các khoản đã trả đủ đến ngày tính', N'Cùng loại công trình', N'HIGHER_BETTER', 0, 0, N'FINANCIAL', 430),
 (N'NEGATIVE_CASH_PEAK_PCT', N'FINANCIAL', N'PROJECT', N'Đỉnh dòng tiền âm', N'Mức âm lớn nhất của dòng tiền lũy kế dự án (tiền thu thực tế − tiền chi đã xác nhận), so với giá trị hợp đồng.',
  N'max(0, −min theo ngày Σ(tiền vào − tiền ra)) ÷ giá trị hợp đồng × 100', N'%', N'pay.BankTransaction (tiền vào gắn khoản phải thu) + pay.PaymentOrder (CONFIRMED)',
  N'Từ khởi công đến ngày tính', N'Cùng loại công trình và cùng hình thức hợp đồng', N'LOWER_BETTER', 0, 0, N'FINANCIAL', 440),
 (N'SUP_ON_TIME_DELIVERY', N'SUPPLIER', N'PARTNER', N'Tỷ lệ giao hàng đúng hạn', N'Phần đợt giao hàng đã giao không muộn hơn ngày hẹn.',
  N'Số đợt giao DELIVERED có ngày giao thực tế ≤ ngày hẹn ÷ số đợt giao DELIVERED có ngày hẹn × 100', N'%', N'pur.Delivery theo đơn mua hàng của nhà cung cấp',
  N'Lũy kế đến ngày tính', N'Các nhà cung cấp của cùng doanh nghiệp (không chia sẻ ra ngoài)', N'HIGHER_BETTER', 0, 0, NULL, 510),
 (N'SUP_PRICE_INDEX', N'SUPPLIER', N'PARTNER', N'Chỉ số giá so với trung vị', N'Giá mua của nhà cung cấp so với trung vị giá cùng vật tư, cùng đơn vị của doanh nghiệp trong 12 tháng.',
  N'Trung bình (đơn giá PO ÷ trung vị đơn giá cùng vật tư + đơn vị) × 100; 100 = bằng trung vị', N'chỉ số', N'mat.PriceHistory (nguồn PO), 12 tháng đến ngày tính',
  N'12 tháng đến ngày tính', N'Chỉ vật tư có ít nhất 2 nhà cung cấp', N'LOWER_BETTER', 0, 0, NULL, 520),
 (N'SUP_DEFECT_RATE', N'SUPPLIER', N'PARTNER', N'Tỷ lệ lỗi vật tư đầu vào / thi công', N'Phần lượt kiểm tra liên quan nhà cung cấp/thầu phụ có kết quả không đạt (kiểm tra vật tư đầu vào theo phiếu nhập kho; NCR gán trách nhiệm).',
  N'(Số lượt kiểm tra vật tư đầu vào FAIL + số NCR gán trách nhiệm) ÷ (số lượt kiểm tra vật tư đầu vào hoàn tất + số NCR gán trách nhiệm) × 100', N'%', N'ops.QualityInspection (MATERIAL_INCOMING) + inv.StockDocument + ops.NonConformance',
  N'Lũy kế đến ngày tính', N'Các nhà cung cấp, thầu phụ của cùng doanh nghiệp', N'LOWER_BETTER', 0, 0, NULL, 530),
 (N'SUP_FIELD_ISSUES', N'SUPPLIER', N'PARTNER', N'Số vấn đề hiện trường do thầu phụ/NCC', N'Số vấn đề hiện trường gán trách nhiệm cho đối tác (không tính vấn đề đã hủy).',
  N'Đếm ops.FieldIssue theo đối tác chịu trách nhiệm', N'vấn đề', N'ops.FieldIssue',
  N'Lũy kế đến ngày tính', N'Các thầu phụ, nhà cung cấp của cùng doanh nghiệp', N'LOWER_BETTER', 0, 0, NULL, 540)
) AS s(Code, MetricGroup, Subject, Name, Definition, Formula, Unit, DataSource, DataPeriod, ComparisonCondition, Direction, RequiresArea, CompletedOnly, ConsentCategory, SortOrder)
ON t.Code = s.Code
WHEN NOT MATCHED THEN INSERT (Code, MetricGroup, Subject, Name, Definition, Formula, Unit, DataSource, DataPeriod, ComparisonCondition, Direction,
        RequiresArea, CompletedOnly, ConsentCategory, SortOrder)
    VALUES (s.Code, s.MetricGroup, s.Subject, s.Name, s.Definition, s.Formula, s.Unit, s.DataSource, s.DataPeriod, s.ComparisonCondition, s.Direction,
        s.RequiresArea, s.CompletedOnly, s.ConsentCategory, s.SortOrder);
GO

-- ------------------------------------------------------------------ data sets + observations
IF OBJECT_ID(N'bmk.DataSet', N'U') IS NULL
CREATE TABLE bmk.DataSet (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bmk_DataSet PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bmk_DataSet_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bmk_DataSet_CompanyId REFERENCES core.Company(Id),
    AsOfDate date NOT NULL,
    TriggerType nvarchar(15) NOT NULL,
    ProjectCount int NOT NULL CONSTRAINT DF_bmk_DataSet_ProjectCount DEFAULT (0),
    PartnerCount int NOT NULL CONSTRAINT DF_bmk_DataSet_PartnerCount DEFAULT (0),
    ValidCount int NOT NULL CONSTRAINT DF_bmk_DataSet_ValidCount DEFAULT (0),
    ExcludedCount int NOT NULL CONSTRAINT DF_bmk_DataSet_ExcludedCount DEFAULT (0),
    SharedCount int NOT NULL CONSTRAINT DF_bmk_DataSet_SharedCount DEFAULT (0),
    IsCurrent bit NOT NULL CONSTRAINT DF_bmk_DataSet_IsCurrent DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bmk_DataSet_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_bmk_DataSet_CreatedBy REFERENCES core.AppUser(Id), -- NULL = scheduled run
    CONSTRAINT CK_bmk_DataSet_Trigger CHECK (TriggerType IN (N'MANUAL', N'SCHEDULED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_bmk_DataSet_Current' AND object_id = OBJECT_ID(N'bmk.DataSet'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_bmk_DataSet_Current ON bmk.DataSet (TenantId, CompanyId) WHERE IsCurrent = 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_DataSet_Company' AND object_id = OBJECT_ID(N'bmk.DataSet'))
    CREATE NONCLUSTERED INDEX IX_bmk_DataSet_Company ON bmk.DataSet (TenantId, CompanyId, Id DESC);
GO

IF OBJECT_ID(N'bmk.Observation', N'U') IS NULL
CREATE TABLE bmk.Observation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bmk_Observation PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bmk_Observation_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bmk_Observation_CompanyId REFERENCES core.Company(Id),
    DataSetId bigint NOT NULL CONSTRAINT FK_bmk_Observation_DataSetId REFERENCES bmk.DataSet(Id),
    DefinitionCode nvarchar(50) NOT NULL CONSTRAINT FK_bmk_Observation_Definition REFERENCES bmk.Definition(Code),
    ProjectId bigint NULL CONSTRAINT FK_bmk_Observation_ProjectId REFERENCES prj.Project(Id),
    PartnerId bigint NULL CONSTRAINT FK_bmk_Observation_PartnerId REFERENCES core.Partner(Id),
    Status nvarchar(10) NOT NULL,
    Value decimal(28,6) NULL,
    Numerator decimal(28,6) NULL,
    Denominator decimal(28,6) NULL,
    SourceCount int NOT NULL CONSTRAINT DF_bmk_Observation_SourceCount DEFAULT (0),
    ExclusionReason nvarchar(300) NULL,
    PeriodFrom date NULL,
    PeriodTo date NOT NULL,
    -- the project's attributes when the value was computed (comparisons use these, not today's values)
    ProjectStatus nvarchar(20) NULL,
    ProjectTypeCode nvarchar(50) NULL,
    AreaBand nvarchar(10) NULL,
    ValueBand nvarchar(10) NULL,
    Region nvarchar(20) NULL,
    StartYear int NULL,
    PricingType nvarchar(20) NULL,
    DeliveryMethod nvarchar(30) NULL,
    GrossFloorArea decimal(18,2) NULL,
    CONSTRAINT CK_bmk_Observation_Status CHECK (Status IN (N'VALID', N'EXCLUDED')),
    CONSTRAINT CK_bmk_Observation_Subject CHECK ((ProjectId IS NOT NULL AND PartnerId IS NULL) OR (ProjectId IS NULL AND PartnerId IS NOT NULL)),
    CONSTRAINT CK_bmk_Observation_Valid CHECK ((Status = N'VALID' AND Value IS NOT NULL AND ExclusionReason IS NULL)
                                            OR (Status = N'EXCLUDED' AND Value IS NULL AND ExclusionReason IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bmk_Observation_Subject' AND object_id = OBJECT_ID(N'bmk.Observation'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bmk_Observation_Subject ON bmk.Observation (DataSetId, DefinitionCode, ProjectId, PartnerId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_Observation_Project' AND object_id = OBJECT_ID(N'bmk.Observation'))
    CREATE NONCLUSTERED INDEX IX_bmk_Observation_Project ON bmk.Observation (ProjectId, DataSetId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_Observation_Partner' AND object_id = OBJECT_ID(N'bmk.Observation'))
    CREATE NONCLUSTERED INDEX IX_bmk_Observation_Partner ON bmk.Observation (PartnerId, DataSetId) WHERE PartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_Observation_Definition' AND object_id = OBJECT_ID(N'bmk.Observation'))
    CREATE NONCLUSTERED INDEX IX_bmk_Observation_Definition ON bmk.Observation (DefinitionCode);
GO

-- ------------------------------------------------------------------ saved comparisons (benchmark reports)
IF OBJECT_ID(N'bmk.Comparison', N'U') IS NULL
CREATE TABLE bmk.Comparison (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bmk_Comparison PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bmk_Comparison_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bmk_Comparison_CompanyId REFERENCES core.Company(Id),
    ComparisonNo nvarchar(30) NOT NULL,
    Title nvarchar(255) NOT NULL,
    ProjectId bigint NULL CONSTRAINT FK_bmk_Comparison_ProjectId REFERENCES prj.Project(Id),
    DataSetId bigint NOT NULL CONSTRAINT FK_bmk_Comparison_DataSetId REFERENCES bmk.DataSet(Id),
    Criteria nvarchar(4000) NOT NULL,
    Result nvarchar(max) NOT NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_bmk_Comparison_Status DEFAULT (N'ACTIVE'),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_bmk_Comparison_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NOT NULL CONSTRAINT FK_bmk_Comparison_CreatedBy REFERENCES core.AppUser(Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    CONSTRAINT CK_bmk_Comparison_Status CHECK (Status IN (N'ACTIVE', N'ARCHIVED')),
    CONSTRAINT CK_bmk_Comparison_Json CHECK (ISJSON(Criteria) = 1 AND ISJSON(Result) = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bmk_Comparison_No' AND object_id = OBJECT_ID(N'bmk.Comparison'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bmk_Comparison_No ON bmk.Comparison (TenantId, CompanyId, ComparisonNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_Comparison_Project' AND object_id = OBJECT_ID(N'bmk.Comparison'))
    CREATE NONCLUSTERED INDEX IX_bmk_Comparison_Project ON bmk.Comparison (ProjectId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_Comparison_DataSet' AND object_id = OBJECT_ID(N'bmk.Comparison'))
    CREATE NONCLUSTERED INDEX IX_bmk_Comparison_DataSet ON bmk.Comparison (DataSetId);
GO

-- ------------------------------------------------------------------ consent + industry pool
IF OBJECT_ID(N'bmk.SharingConsent', N'U') IS NULL
CREATE TABLE bmk.SharingConsent (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bmk_SharingConsent PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_bmk_SharingConsent_TenantId REFERENCES core.Tenant(Id),
    CompanyId bigint NOT NULL CONSTRAINT FK_bmk_SharingConsent_CompanyId REFERENCES core.Company(Id),
    Category nvarchar(20) NOT NULL,
    Decision nvarchar(10) NOT NULL,
    PolicyVersion nvarchar(20) NOT NULL,
    Note nvarchar(1000) NULL,
    DecidedAt datetime2(3) NOT NULL CONSTRAINT DF_bmk_SharingConsent_DecidedAt DEFAULT (sysutcdatetime()),
    DecidedBy bigint NOT NULL CONSTRAINT FK_bmk_SharingConsent_DecidedBy REFERENCES core.AppUser(Id),
    CONSTRAINT CK_bmk_SharingConsent_Category CHECK (Category IN (N'COST', N'SCHEDULE', N'PRODUCTIVITY', N'QUALITY', N'FINANCIAL')),
    CONSTRAINT CK_bmk_SharingConsent_Decision CHECK (Decision IN (N'GRANTED', N'REVOKED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_SharingConsent_Company' AND object_id = OBJECT_ID(N'bmk.SharingConsent'))
    CREATE NONCLUSTERED INDEX IX_bmk_SharingConsent_Company ON bmk.SharingConsent (TenantId, CompanyId, Category, Id DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_SharingConsent_DecidedBy' AND object_id = OBJECT_ID(N'bmk.SharingConsent'))
    CREATE NONCLUSTERED INDEX IX_bmk_SharingConsent_DecidedBy ON bmk.SharingConsent (DecidedBy);
GO

IF OBJECT_ID(N'bmk.IndustryObservation', N'U') IS NULL
CREATE TABLE bmk.IndustryObservation (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bmk_IndustryObservation PRIMARY KEY CLUSTERED,
    -- one-way keyed hashes (HMAC-SHA256 with a server secret): count distinct enterprises / projects, never identify them
    ContributorKey char(64) NOT NULL,
    CompanyKey char(64) NOT NULL,
    ProjectKey char(64) NOT NULL,
    DefinitionCode nvarchar(50) NOT NULL CONSTRAINT FK_bmk_IndustryObservation_Definition REFERENCES bmk.Definition(Code),
    Category nvarchar(20) NOT NULL,
    Value decimal(28,6) NOT NULL,
    ProjectTypeCode nvarchar(50) NOT NULL,
    AreaBand nvarchar(10) NULL,
    ValueBand nvarchar(10) NULL,
    Region nvarchar(20) NULL,
    StartYear int NULL,
    ContributedOn date NOT NULL,
    CONSTRAINT CK_bmk_IndustryObservation_Category CHECK (Category IN (N'COST', N'SCHEDULE', N'PRODUCTIVITY', N'QUALITY', N'FINANCIAL'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_bmk_IndustryObservation' AND object_id = OBJECT_ID(N'bmk.IndustryObservation'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_bmk_IndustryObservation ON bmk.IndustryObservation (CompanyKey, ProjectKey, DefinitionCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_bmk_IndustryObservation_Cell' AND object_id = OBJECT_ID(N'bmk.IndustryObservation'))
    CREATE NONCLUSTERED INDEX IX_bmk_IndustryObservation_Cell ON bmk.IndustryObservation (DefinitionCode, ProjectTypeCode, AreaBand, ValueBand) INCLUDE (Value, ContributorKey, ProjectKey, Region, StartYear);
GO

-- S6 agent domain: BENCHMARK (read-only, see BenchmarkPilotService)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ai_Agent_Domain'
           AND definition NOT LIKE N'%BENCHMARK%')
BEGIN
    ALTER TABLE ai.Agent DROP CONSTRAINT CK_ai_Agent_Domain;
    ALTER TABLE ai.Agent ADD CONSTRAINT CK_ai_Agent_Domain CHECK (BusinessDomain IN (N'PROCUREMENT', N'MATERIAL', N'FINANCE', N'SUPPLIER', N'DATA',
        N'WORKFLOW', N'DOCUMENT', N'PROJECT', N'CONTRACT', N'TENDER', N'BIM', N'BENCHMARK', N'GENERAL'));
END
GO

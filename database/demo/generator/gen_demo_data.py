#!/usr/bin/env python3
"""
CONBASE – generator for database/demo/seed-demo-data.sql (sample data for a DEMO database only).

The generated script is plain T-SQL that runs in SSMS / sqlcmd against a freshly deployed demo database
(migrations applied, first tenant seeded by the application). It is derived from the live schema:

  * every table is filled in foreign-key order (explicit FKs + implicit "<Table>Id" / "*By" user columns);
  * each table gets one set-based INSERT … SELECT over a numbers table: candidate rows are generated with
    deterministic pseudo-random values, then filtered by the table's own CHECK constraints, NOT NULL columns
    and unique indexes (so constraint-heavy tables still receive valid rows instead of failing);
  * JSON / code-list columns reuse value shapes observed in a database the real API wrote (passed with --samples-db),
    so report/dashboard definitions, agent configs, etc. are valid documents;
  * configuration that could lock users out or start external activity is never generated (tenant security
    policy, settings, number sequences, AI provider keys) and generated users can never sign in.

Usage (developer machine):
  python3 gen_demo_data.py --schema-db Conbase_Demo --samples-db Conbase --out ../seed-demo-data.sql
"""
import argparse, json, re, sys
from collections import defaultdict

try:
    import pymssql
except ImportError:  # pragma: no cover
    sys.exit('pip install pymssql')

# --------------------------------------------------------------------------------------------- configuration
SKIP = {
    'dbo.SchemaVersion',
    'sec.TenantPolicy',          # MFA / IP allowlist / session rules: random values could lock the administrator out
    'core.Setting',              # application settings read by code
    'core.NumberSequence',       # document numbering: random counters would collide with real numbers
    'ai.Setting',                # AI switches
    'rpt.FieldPolicy',           # field-level masking rules per role
    'core.Tenant', 'core.Permission', 'core.RolePermission', 'core.Country', 'core.Currency',
    'core.LookupType', 'core.LookupValue', 'core.Role', 'ai.Tool', 'bmk.Definition', 'mat.ClassificationSystem', 'mat.Uom',
    'rpt.DataSource', 'rpt.DataSourceField', 'rpt.DataSourceJoin', 'rpt.Dimension', 'rpt.DimensionBinding',
    'rpt.Measure', 'rpt.MeasureVersion', 'wf.WorkflowDefinition', 'wf.WorkflowStep',
}
# fixed values per table; ai.Provider: one INACTIVE placeholder without a key (the AI pages show "cần nhập lại khóa")
SPECIAL = {
    # published / retired books are read-only (V076 triggers): every book is created as a draft, its lines are added, then PUBLISH_BOOKS publishes part
    'est.NormSet': {'Status': "N'DRAFT'"},
    'est.PriceSet': {'Status': "N'DRAFT'"},
    'ai.Provider': {'ProviderCode': "N'COMPATIBLE'", 'DisplayName': "N'Nhà cung cấp AI mẫu (chưa có khóa – không hoạt động)'",
                    'BaseUrl': 'NULL', 'ApiKeyEncrypted': "N''", 'DefaultModel': "N'(chưa cấu hình)'", 'SmallModel': 'NULL',
                    'LargeModel': 'NULL', 'IsActive': '0'},
}
COUNT_ONE = {'ai.Provider'}
# columns derived from other columns of the same row ({Col} = that column's value), so figures stay consistent
DERIVE = {
    'fin.ProfitSnapshot': [
        ('Budget', "ROUND({RevenueAtCompletion} * (70 + {r} % 40) / 100.0, 0)"),
        ('EstimateAtCompletion', "ROUND({Budget} * (90 + {r} % 25) / 100.0, 0)"),
        ('Committed', "ROUND({EstimateAtCompletion} * (40 + {r} % 60) / 100.0, 0)"),
        ('Incurred', "ROUND({Committed} * (30 + {r} % 70) / 100.0, 0)"),
        ('Settled', "ROUND({Incurred} * (50 + {r} % 50) / 100.0, 0)"),
        ('ProjectedProfit', "{RevenueAtCompletion} - {EstimateAtCompletion}"),
        ('MarginPct', "CAST(({RevenueAtCompletion} - {EstimateAtCompletion}) * 100.0 / NULLIF({RevenueAtCompletion}, 0) AS decimal(9,4))"),
        ('EarnedValue', "ROUND({Budget} * {ProgressPercent} / 100.0, 0)"),
        ('PlannedValue', "ROUND({Budget} * (5 + {r} % 95) / 100.0, 0)"),
        ('Cpi', "CAST(0.8 + ({r} % 40) / 100.0 AS decimal(9,4))"),
        ('Spi', "CAST(0.8 + ({r} % 40) / 100.0 AS decimal(9,4))"),
    ],
}
FINISH_COLS = {'FinishedAt', 'CompletedAt', 'EndedAt'}
# nullable in the schema but always set by the application for these rows
ALWAYS_SET = {'esg.ActivityRecord': {'MaterialId', 'FuelType', 'SubType'}}
TOP_UP = {'core.AppUser': 200, 'core.Company': 4, 'core.UserCompany': 200}
# tables whose user columns must never point at the seeded administrator (sessions, MFA, devices, tokens …)
GENERATED_USERS_ONLY = ('sec.', 'core.RefreshToken', 'core.LoginLog', 'core.UserGroupMember', 'core.RoleAssignment')
LINE_HINT = re.compile(r'(Line|Item|Score|Property|Element|Log|History|Ledger|Entry|Transaction|Message|Event|Step|Detail|Page|Chunk|Result|Execution|Version|Member|Manpower|Recipient|Mapping|Observation|Record|Balance|Photo|Change|Run)$')
COUNTS = {
    'core.Partner': 300, 'core.PartnerContact': 600, 'core.PartnerBankAccount': 300, 'core.Department': 40, 'core.Branch': 12,
    'core.FiscalPeriod': 36, 'prj.Project': 60, 'mat.Material': 500, 'inv.Warehouse': 20, 'eqp.Equipment': 150,
    'core.HrEmployee': 400, 'pay.BankAccount': 15, 'ai.Agent': 12, 'rpt.Dashboard': 25, 'rpt.Report': 60,
}
DEFAULT_HEADER, DEFAULT_LINE = 150, 600

VN = dict(
    provinces=['Hà Nội', 'TP. Hồ Chí Minh', 'Đà Nẵng', 'Hải Phòng', 'Cần Thơ', 'Bình Dương', 'Đồng Nai', 'Bắc Ninh', 'Quảng Ninh',
               'Khánh Hòa', 'Long An', 'Thanh Hóa', 'Nghệ An', 'Thừa Thiên Huế', 'Bà Rịa - Vũng Tàu', 'Lâm Đồng'],
    surnames=['Nguyễn', 'Trần', 'Lê', 'Phạm', 'Hoàng', 'Huỳnh', 'Phan', 'Vũ', 'Võ', 'Đặng', 'Bùi', 'Đỗ', 'Hồ', 'Ngô', 'Dương', 'Lý'],
    middles=['Văn', 'Thị', 'Đức', 'Minh', 'Thanh', 'Quang', 'Hữu', 'Ngọc', 'Thu', 'Hoàng', 'Anh', 'Xuân', 'Gia', 'Bảo'],
    givens=['An', 'Bình', 'Cường', 'Dũng', 'Giang', 'Hà', 'Hải', 'Hiếu', 'Hoa', 'Hùng', 'Hương', 'Khánh', 'Lan', 'Long', 'Mai',
            'Minh', 'Nam', 'Ngọc', 'Phong', 'Phúc', 'Quân', 'Sơn', 'Tâm', 'Thảo', 'Trang', 'Trung', 'Tuấn', 'Việt', 'Vy', 'Yến'],
    project_types=['Chung cư cao tầng', 'Nhà xưởng sản xuất', 'Trường tiểu học', 'Bệnh viện đa khoa', 'Cầu bê tông cốt thép',
                   'Hạ tầng khu đô thị', 'Tòa nhà văn phòng', 'Trung tâm thương mại', 'Khách sạn', 'Nhà máy xử lý nước thải',
                   'Kho logistics', 'Khu biệt thự', 'Ký túc xá', 'Trụ sở UBND', 'Đường giao thông liên xã'],
    company_kinds=['Công ty CP Xây dựng', 'Công ty TNHH Vật liệu Xây dựng', 'Công ty CP Cơ điện', 'Công ty TNHH Thép',
                   'Công ty CP Bê tông', 'Công ty TNHH Thiết bị Thi công', 'Công ty CP Tư vấn Thiết kế', 'Công ty TNHH Nội thất',
                   'Công ty CP Đầu tư Phát triển', 'Công ty TNHH Môi trường'],
    brands=['Phú Thành', 'Tân Việt', 'Nam Phong', 'Hải Đăng', 'Trường Sơn', 'Thành Đạt', 'An Bình', 'Đức Minh', 'Quang Huy',
            'Kim Long', 'Bảo Ngọc', 'Hòa Bình Xanh', 'Sông Hồng', 'Mekong', 'Thái Sơn', 'Gia Phát'],
    materials=['Xi măng PCB40', 'Thép thanh vằn CB300 D10', 'Thép thanh vằn CB400 D16', 'Thép thanh vằn CB400 D22', 'Cát vàng bê tông',
               'Cát đen san lấp', 'Đá dăm 1x2', 'Đá hộc 4x6', 'Gạch đặc 6x10.5x22', 'Gạch ống 4 lỗ', 'Bê tông thương phẩm M300',
               'Bê tông thương phẩm M250', 'Ống nhựa PVC D110', 'Dây điện CV 2.5mm²', 'Sơn nước ngoại thất', 'Gạch ceramic 600x600',
               'Kính cường lực 10mm', 'Thép hình I200', 'Tôn lạnh 0.45mm', 'Phụ gia chống thấm', 'Ván ép coppha 18mm',
               'Cáp điện CXV 4x16', 'Ống thép mạ kẽm D50', 'Que hàn J421', 'Bột trét tường', 'Thép tấm 10mm', 'Bulông M20',
               'Gạch block bê tông', 'Màng chống thấm bitum', 'Ống HDPE D200'],
    units=['m3', 'tấn', 'm2', 'm', 'kg', 'cái', 'bộ', 'bao', 'viên', 'tấm', 'công', 'ca'],
    departments=['Phòng Kế hoạch – Kỹ thuật', 'Phòng Tài chính – Kế toán', 'Phòng Vật tư – Thiết bị', 'Phòng Hành chính – Nhân sự',
                 'Ban Quản lý dự án', 'Phòng Đấu thầu', 'Phòng An toàn lao động', 'Phòng QA/QC', 'Ban Giám đốc', 'Phòng Pháp chế'],
    banks=['Vietcombank', 'BIDV', 'VietinBank', 'Agribank', 'Techcombank', 'MB Bank', 'ACB', 'VPBank', 'Sacombank', 'TPBank'],
    streets=['Nguyễn Trãi', 'Lê Lợi', 'Trần Hưng Đạo', 'Hai Bà Trưng', 'Lý Thường Kiệt', 'Điện Biên Phủ', 'Võ Văn Kiệt', 'Phạm Văn Đồng',
             'Nguyễn Văn Linh', 'Hùng Vương'],
    sentences=['Thi công đúng tiến độ, chất lượng đạt yêu cầu thiết kế.', 'Đã nghiệm thu nội bộ, chờ tư vấn giám sát xác nhận.',
               'Vật tư về công trường đủ số lượng, có chứng chỉ xuất xưởng.', 'Cần bổ sung biện pháp an toàn khi thi công trên cao.',
               'Điều chỉnh khối lượng theo bản vẽ hoàn công.', 'Nhà thầu phụ đề nghị gia hạn thêm 7 ngày do mưa lớn.',
               'Đổ bê tông sàn tầng điển hình, bảo dưỡng theo TCVN 4453.', 'Kiểm tra cốt thép dầm, cột trước khi đổ bê tông.',
               'Thanh toán đợt theo khối lượng hoàn thành đã được chủ đầu tư phê duyệt.', 'Lắp dựng giàn giáo, che chắn khu vực thi công.',
               'Phát hiện vết nứt chân chim, đã xử lý bằng vữa sửa chữa chuyên dụng.', 'Hồ sơ chất lượng đầy đủ theo quy định.',
               'Đề xuất thay thế vật liệu tương đương được tư vấn chấp thuận.', 'Họp giao ban tuần, thống nhất kế hoạch tháng tới.',
               'Chi phí phát sinh do thay đổi thiết kế phần móng.'],
)

# Vietnamese words for table names (label used for generic names / titles)
WORDS = {
    'Acceptance': 'Nghiệm thu', 'Line': 'dòng', 'Final': 'Quyết toán', 'Settlement': '', 'Payment': 'Thanh toán', 'Claim': 'Yêu cầu',
    'Action': 'Hành động', 'Proposal': 'đề xuất', 'Agent': 'Tác tử', 'Memory': 'bộ nhớ', 'Run': 'lượt chạy', 'Step': 'bước',
    'Subscription': 'đăng ký', 'Version': 'phiên bản', 'Automation': 'Tự động hóa', 'Workflow': 'Quy trình', 'Autonomy': 'Tự chủ',
    'Policy': 'chính sách', 'Business': 'Nghiệp vụ', 'Event': 'sự kiện', 'Conversation': 'Hội thoại', 'Eval': 'Đánh giá', 'Case': 'tình huống',
    'Result': 'kết quả', 'Suite': 'bộ', 'Knowledge': 'Tri thức', 'Chunk': 'đoạn', 'Document': 'Tài liệu', 'Llm': 'LLM', 'Cache': 'bộ đệm',
    'Message': 'Tin nhắn', 'Tool': 'Công cụ', 'Execution': 'thực thi', 'Usage': 'Sử dụng', 'Budget': 'Ngân sách', 'Log': 'nhật ký',
    'Element': 'Cấu kiện', 'Mapping': 'liên kết', 'Property': 'thuộc tính', 'Change': 'thay đổi', 'Model': 'Mô hình', 'Processing': 'Xử lý',
    'Job': 'tác vụ', 'Storey': 'Tầng', 'Viewpoint': 'Góc nhìn', 'Comparison': 'So sánh', 'Data': 'Dữ liệu', 'Set': 'tập',
    'Industry': 'Ngành', 'Observation': 'quan sát', 'Sharing': 'Chia sẻ', 'Consent': 'đồng ý', 'Api': 'API', 'Client': 'ứng dụng',
    'Audit': 'Kiểm toán', 'Branch': 'Chi nhánh', 'Department': 'Phòng ban', 'Fiscal': 'Kỳ', 'Period': 'kế toán', 'Hr': 'Nhân sự',
    'Employee': 'nhân viên', 'Integration': 'Tích hợp', 'Endpoint': 'điểm kết nối', 'Sync': 'đồng bộ', 'Login': 'Đăng nhập',
    'Notification': 'Thông báo', 'Template': 'mẫu', 'Outbox': 'Hàng đợi', 'Partner': 'Đối tác', 'Bank': 'Ngân hàng', 'Account': 'tài khoản',
    'Contact': 'liên hệ', 'Evaluation': 'đánh giá', 'Refresh': 'Làm mới', 'Token': 'mã', 'Role': 'Vai trò', 'Assignment': 'phân công',
    'User': 'Người dùng', 'Group': 'nhóm', 'Member': 'thành viên', 'Activity': 'Hoạt động', 'Approval': 'Phê duyệt', 'History': 'lịch sử',
    'Item': 'mục', 'Project': 'Dự án', 'Access': 'truy cập', 'Setting': 'thiết lập', 'Publication': 'Công bố', 'Report': 'Báo cáo',
    'Thread': 'Trao đổi', 'Capability': 'Năng lực', 'Profile': 'hồ sơ', 'Opportunity': 'Cơ hội', 'Appendix': 'Phụ lục', 'Evidence': 'bằng chứng',
    'Clause': 'Điều khoản', 'Contract': 'Hợp đồng', 'Analysis': 'phân tích', 'Page': 'trang', 'Guarantee': 'Bảo lãnh',
    'Liquidation': 'Thanh lý', 'Obligation': 'Nghĩa vụ', 'Term': 'điều kiện', 'Variation': 'Phát sinh', 'Access2': '', 'Link': 'liên kết',
    'Folder': 'Thư mục', 'Depreciation': 'Khấu hao', 'Equipment': 'Thiết bị', 'Maintenance': 'Bảo dưỡng', 'Operating': 'Vận hành',
    'Cost': 'Chi phí', 'Record': 'bản ghi', 'Emission': 'Phát thải', 'Factor': 'hệ số', 'Target': 'Mục tiêu', 'Boq': 'BOQ',
    'Code': 'mã', 'Estimate': 'Dự toán', 'Ap': 'Hóa đơn mua', 'Ar': 'Hóa đơn bán', 'Invoice': '', 'Cashflow': 'Dòng tiền',
    'Scenario': 'kịch bản', 'Adjustment': 'điều chỉnh', 'Anomaly': 'bất thường', 'Forecast': 'dự báo', 'Labor': 'Nhân công',
    'Import': 'nhập', 'Payable': 'Công nợ phải trả', 'Profit': 'Lợi nhuận', 'Snapshot': 'ảnh chụp', 'Ledger': 'Sổ cái',
    'Receivable': 'Công nợ phải thu', 'Command': 'Lệnh', 'Consumer': 'Bộ xử lý', 'Checkpoint': 'mốc', 'Risk': 'Rủi ro',
    'Recommendation': 'Khuyến nghị', 'Lot': 'Lô', 'Min': 'Tồn tối thiểu', 'Stock': 'Kho', 'Level': '', 'Serial': 'Số serial',
    'Balance': 'tồn', 'Count': 'kiểm kê', 'Warehouse': 'Kho', 'Brand': 'Thương hiệu', 'Category': 'Danh mục', 'Certificate': 'Chứng chỉ',
    'Manufacturer': 'Nhà sản xuất', 'Material': 'Vật tư', 'Price': 'Giá', 'Conversion': 'quy đổi', 'Uom': 'ĐVT', 'Field': 'Hiện trường',
    'Issue': 'vấn đề', 'Incident': 'Sự cố', 'Non': 'Không', 'Conformance': 'phù hợp', 'Progress': 'Tiến độ', 'Entry': 'cập nhật',
    'Quality': 'Chất lượng', 'Inspection': 'kiểm tra', 'Safety': 'An toàn', 'Site': 'Công trường', 'Diary': 'Nhật ký', 'Manpower': 'nhân lực',
    'Photo': 'ảnh', 'Order': 'Lệnh', 'Plan': 'Kế hoạch', 'Transaction': 'giao dịch', 'Voucher': 'Phiếu chi', 'Milestone': 'Mốc',
    'Phase': 'Giai đoạn', 'Task': 'Công việc', 'Wbs': 'WBS', 'Dependency': 'phụ thuộc', 'Bid': 'Hồ sơ dự thầu', 'Delivery': 'Giao hàng',
    'Purchase': 'Mua hàng', 'Request': 'Đề nghị', 'Quotation': 'Báo giá', 'Rfq': 'Yêu cầu báo giá', 'Award': 'trao thầu',
    'Invitation': 'mời', 'Ai': 'AI', 'Generation': 'tạo', 'Dashboard': 'Bảng điều khiển', 'Export': 'Xuất', 'Insight': 'Phân tích',
    'Query': 'Truy vấn', 'Schedule': 'Lịch', 'Recipient': 'người nhận', 'Share': 'Chia sẻ', 'Widget': 'Thành phần', 'Auth': 'Xác thực',
    'Challenge': 'thử thách', 'Passkey': 'Passkey', 'Qr': 'QR', 'Session': 'phiên', 'Recovery': 'Khôi phục', 'Security': 'Bảo mật',
    'Alert': 'cảnh báo', 'Device': 'Thiết bị', 'Mfa': 'MFA', 'Violation': 'Vi phạm', 'Warranty': 'Bảo hành', 'Work': 'Gói',
    'Package': 'công việc', 'Vendor': 'Nhà cung cấp', 'Legal': 'pháp lý', 'Registration': 'Đăng ký', 'Trade': 'ngành nghề',
    'Criterion': 'Tiêu chí', 'Score': 'điểm', 'Competitor': 'Đối thủ', 'Revision': 'điều chỉnh', 'Pricing': 'Định giá',
    'Requirement': 'Yêu cầu', 'Tender': 'Gói thầu', 'Delegation': 'Ủy quyền', 'Instance': 'phiên', 'Step2': '', 'Company': 'Công ty',
    'App': '', 'Number': 'Số', 'Sequence': 'thứ tự', 'Lookup': 'Danh mục', 'Value': 'giá trị', 'Type': 'loại', 'Ops': '', 'Group2': '',
}

def label(table):
    parts = re.findall(r'[A-Z][a-z0-9]*', table)
    words = [WORDS.get(p, p) for p in parts]
    return ' '.join(w for w in words if w).strip() or table

def q(s):  # T-SQL N'…' literal
    return "N'" + s.replace("'", "''") + "'"

def choose(rnd, items):
    return f"CHOOSE(1 + {rnd} % {len(items)}, " + ', '.join(q(i) for i in items) + ")"

# --------------------------------------------------------------------------------------------- schema
INTROSPECT = open(__file__.replace('gen_demo_data.py', 'introspect.sql'), encoding='utf-8').read()

def load_schema(cur):
    cur.execute(INTROSPECT)
    d = json.loads(''.join(r[0] for r in cur.fetchall() if r[0]))
    for t in d:
        for k in ('cols', 'fks', 'checks', 'uniques'):
            t[k] = t.get(k) or []
            if isinstance(t[k], str): t[k] = json.loads(t[k])
        for f in t['fks']:
            if isinstance(f.get('cols'), str): f['cols'] = json.loads(f['cols'])
        for u in t['uniques']:
            if isinstance(u.get('cols'), str): u['cols'] = json.loads(u['cols'])
            u['cols'] = [c['name'] for c in (u.get('cols') or [])]
        t['key'] = f"{t['schema']}.{t['table']}"
        t['colmap'] = {c['name']: c for c in t['cols']}
    return {t['key']: t for t in d}

JSONISH = re.compile(r'(Json|Schema|Camera|^State$|^Criteria$|^CompletionCriteria$|^Result$|^Warnings$|^Snapshot$|^Body$)$')
ENUMISH = re.compile(r'(Type|Kind|Status|Category|Severity|Level|Mode|Role|Source|Action|Result|Priority|Direction|Method|Channel|'
                     r'Format|Stage|ContentType|Model|Domain|Code|Key|Scope|Subject|Unit|Currency|Language|Locale|Metric\w*|Measure\w*|Dimension\w*)$')
SENSITIVE = re.compile(r'(?i)(password|secret|encrypted|apikey|api_key|token|hash|salt|nonce|signature|credential|publickey|otp)')

def _is_json(v):
    try:
        json.loads(v); return True
    except ValueError:
        return False

def _scrub(v):
    """Remove traces of the test run the samples come from."""
    v = re.sub(r'(?<![A-Za-z])E2E(?![A-Za-z])', 'MAU', v)
    v = re.sub(r'(?i)(?<![A-Za-z])e2e(?![A-Za-z])', 'Mẫu', v)
    return re.sub(r'https?://(localhost|127\.0\.0\.1)(:\d+)?', 'https://demo.example.com', v)

def harvest(cur, schema, target_cols):
    """Distinct real values (written by the API in a test database) for JSON and code-list columns."""
    out = {}
    for (tk, col, kind) in target_cols:
        s, t = tk.split('.')
        try:
            if kind in ('json', 'probe'):
                cur.execute(f"SELECT TOP 12 [{col}] FROM [{s}].[{t}] WHERE [{col}] IS NOT NULL AND LEN([{col}]) BETWEEN 2 AND 3500 GROUP BY [{col}] ORDER BY MIN(CHECKSUM([{col}]))")
            else:
                cur.execute(f"SELECT TOP 31 [{col}] FROM [{s}].[{t}] WHERE [{col}] IS NOT NULL AND LEN([{col}]) BETWEEN 1 AND 300 GROUP BY [{col}]")
            vals = [r[0] for r in cur.fetchall()]
        except pymssql.Error:
            continue
        if kind == 'enum' and (len(vals) == 0 or len(vals) > 30):
            continue
        if kind == 'probe':
            if not vals or not all(isinstance(v, str) and v.strip()[:1] in '[{' and _is_json(v) for v in vals):
                continue
        vals = [_scrub(v) for v in vals if isinstance(v, str)]
        if vals:
            out[(tk, col)] = vals
    return out

def _strip_outer(d):
    d = d.strip()
    while d.startswith('(') and d.endswith(')'):
        depth = 0
        for i, ch in enumerate(d):
            depth += ch == '('
            depth -= ch == ')'
            if depth == 0 and i < len(d) - 1: return d
        d = d[1:-1].strip()
    return d

def _split_top(d, word):
    parts, depth, cur, i = [], 0, '', 0
    tok = f' {word} '
    while i < len(d):
        ch = d[i]
        if ch == "'":
            j = d.index("'", i + 1); cur += d[i:j + 1]; i = j + 1; continue
        if ch == '(': depth += 1
        elif ch == ')': depth -= 1
        if depth == 0 and d.startswith(tok, i):
            parts.append(cur); cur = ''; i += len(tok); continue
        cur += ch; i += 1
    parts.append(cur)
    return [p.strip() for p in parts]

def _drop_not_groups(d):
    out, i = '', 0
    while i < len(d):
        if d.startswith('NOT (', i):
            depth, j = 0, i + 4
            while True:
                depth += d[j] == '('; depth -= d[j] == ')'
                if depth == 0: break
                j += 1
            i = j + 1; continue
        out += d[i]; i += 1
    return out

def analyze_checks(t):
    """Structure of a table's CHECK constraints, used to generate rows that satisfy them by construction."""
    enums, numenums, bounds, variants, relations = {}, {}, {}, [], []
    for chk in t['checks']:
        d = chk['definition']
        for col, val in re.findall(r"\[(\w+)\]=N?'([^']*)'", d):
            enums.setdefault(col, [])
            if val not in enums[col]: enums[col].append(val)
        for col in set(re.findall(r"\[(\w+)\]=\(-?\d+\)", d)):
            if not re.search(r"\[" + col + r"\]\s*[<>]", d):
                numenums[col] = [int(v) for v in re.findall(r"\[" + col + r"\]=\((-?\d+)\)", d)]
        for col, op, v in re.findall(r"\[(\w+)\]\s*(>=|>|<=|<)\s*\(+(-?[\d.]+)\)+", d):
            lo, hi = bounds.get(col, (None, None))
            v = float(v)
            if op == '>=': lo = v if lo is None else max(lo, v)
            elif op == '>': lo = (v + 1) if lo is None else max(lo, v + 1)
            elif op == '<=': hi = v if hi is None else min(hi, v)
            else: hi = (v - 1) if hi is None else min(hi, v - 1)
            bounds[col] = (lo, hi)
        for left, op, right in re.findall(r"\(?((?:\[\w+\]\s*\+\s*)*\[\w+\])\)?\s*(<=|<)\s*\[(\w+)\]", d):
            relations.append((re.findall(r'\[(\w+)\]', left), op, right))
        for right, op, left in re.findall(r"\[(\w+)\]\s*(>=|>)\s*\(?((?:\[\w+\]\s*\+\s*)*\[\w+\])\)?", d):
            relations.append((re.findall(r'\[(\w+)\]', left), op, right))
        disj = _split_top(_strip_outer(d), 'OR')
        if len(disj) >= 2:
            parsed = []
            for part in disj:
                p = _drop_not_groups(part)
                nn = set(re.findall(r'\[(\w+)\] IS NOT NULL', p))
                nu = set(re.findall(r'\[(\w+)\] IS NULL', p))
                p2 = re.sub(r"NOT \[\w+\]=N?'[^']*'", '', p)
                pairs = re.findall(r"\[(\w+)\]=N?'([^']*)'", p2)
                multi = {c for c in dict(pairs) if sum(1 for x, _ in pairs if x == c) > 1}
                eq = {c: v for c, v in pairs if c not in multi}
                both = nn & nu
                parsed.append(dict(notnull=nn - both, null=nu - both, eq=eq))
            cols = set()
            for x in parsed: cols |= x['notnull'] | x['null'] | set(x['eq'])
            if len(set(re.findall(r'\[(\w+)\]', d))) >= 2 and cols:
                variants.append((chk['name'], parsed, len(cols)))
    variants = [(n, p) for n, p, _ in sorted(variants, key=lambda v: -v[2])]
    return dict(enums=enums, numenums=numenums, bounds=bounds, variants=variants, relations=relations)

def check_enums(t):
    return analyze_checks(t)['enums']

# --------------------------------------------------------------------------------------------- value expressions
def rnd(col, salt=''):
    return h(col + salt)

def h(salt):
    """Deterministic, well-mixed pseudo-random 0..4294967295 for row n (CHECKSUM is too correlated between salts)."""
    return f"CAST(SUBSTRING(HASHBYTES('MD5', CONCAT(n.n, {q(salt)})), 1, 4) AS bigint)"

def clamp_decimal(prec, scale, maxval):
    lim = 10 ** (prec - scale) - 1
    return min(maxval, lim)

def num_expr(c, tname):
    name, ty = c['name'], c['type']
    ln = name.lower()
    r = rnd(name)
    if ty == 'bit':
        if re.search(r'(?i)(deleted|locked|admin|killswitch|mustchange|isdefault|revoked|system|blocked|suspended|archived|excluded|isprimary)', name):
            return '0'
        if re.search(r'(?i)(active|enabled|valid|visible|approved|confirmed)', name):
            return f"CASE WHEN {r} % 10 = 0 THEN 0 ELSE 1 END"
        return f"{r} % 2"
    if ty in ('int', 'smallint', 'tinyint', 'bigint'):
        top = {'tinyint': 250, 'smallint': 30000}.get(ty, 2_000_000_000)
        if 'year' in ln: return f"2024 + {r} % 3"
        if 'month' in ln: return f"1 + {r} % 12"
        if 'quarter' in ln: return f"1 + {r} % 4"
        if ln.endswith('day') or 'dayofmonth' in ln: return f"1 + {r} % 28"
        if re.search('(sortorder|lineno|linenumber|seq|ordinal|pageno|pagenumber|stepno|versionno|revisionno|level|position|index|rank)', ln):
            return f"1 + (n.n % 40)"
        if re.search('(tokens)', ln): return f"200 + {r} % 4000"
        if re.search('(durationms|latency|elapsed|ms$)', ln): return f"50 + {r} % 4000"
        if re.search('(attempt|retr|failed|count|errors|warnings)', ln): return f"{r} % 6"
        if re.search('(minutes|interval)', ln): return f"60 + {r} % 600"
        if re.search('(seconds|timeout)', ln): return f"60 + {r} % 600"
        if re.search('(days)', ln): return f"7 + {r} % 90"
        if re.search('(hours)', ln): return f"1 + {r} % 24"
        if re.search('(percent|pct|progress)', ln): return f"{r} % 101"
        if re.search('(size|bytes|length)', ln): return f"10240 + {r} % 5000000"
        if ty == 'bigint' and ln.endswith('id'): return f"1 + {r} % 500"
        return f"1 + {r} % {min(top, 100)}"
    if ty == 'decimal':
        p, s = c['prec'], c['scale']
        intdigits = p - s
        if re.search('(vatrate|taxrate)', ln):
            return "CHOOSE(1 + " + r + " % 4, 0, 5, 8, 10)" if intdigits >= 2 else "CHOOSE(1 + " + r + " % 4, 0, 0.05, 0.08, 0.1)"
        if re.search('(quantity|qty)', ln):
            mx = clamp_decimal(p, s, 2000)
            return f"CAST({r} % {max(1, mx * 100)} AS decimal(38,4)) / 100 + 1" if mx > 2 else f"CAST({r} % 100 AS decimal(18,4)) / 100"
        if ln.endswith('rate') and not re.search('(unitrate|hourlyrate|dailyrate|rentalrate|shiftrate|exchangerate)', ln):
            return f"CAST({r} % 10001 AS decimal(18,4)) / 100" if intdigits >= 3 else f"CAST({r} % 1000 AS decimal(18,6)) / 1000"
        if 'exchangerate' in ln: return '1'
        if re.search('(percent|pct|progress|completion)', ln):
            v = f"CAST({r} % 10001 AS decimal(18,4)) / 100"
            return v if intdigits >= 3 else f"CAST({r} % 100 AS decimal(18,4)) / 100"
        if re.search('(rate|ratio|confidence|accuracy|probability|weight|share|coefficient|factor|similarity)', ln) and intdigits <= 3:
            return f"CAST({r} % 1000 AS decimal(18,6)) / 1000"
        if re.search('(lat)', ln) and intdigits <= 3: return f"10.5 + CAST({r} % 10500 AS decimal(18,6)) / 1000"
        if re.search('(lng|lon)', ln) and intdigits <= 3: return f"105.5 + CAST({r} % 2500 AS decimal(18,6)) / 1000"
        if re.search('(unitprice|unitcost|price$|rate$)', ln) and not re.search('(percent|pct)', ln):
            mx = clamp_decimal(p, s, 5_000_000)
            return f"CAST(({r} % {max(1, mx // 1000)} + 1) AS decimal(38,0)) * 1000" if mx >= 1000 else f"CAST({r} % {max(1, mx)} AS decimal(38,{s}))"
        if re.search('(amount|price|cost|value|total|budget|revenue|balance|capital|limit|paid|debt|vat|fee|salary|wage|payment|fund|cash|retention|advance|contract|bid|estimate|forecast|actual|planned|committed|exposure|gap|inflow|outflow)', ln):
            mx = clamp_decimal(p, s, 5_000_000_000)
            if mx >= 1_000_000:
                return f"CAST(({r} % {max(1, mx // 100000)} + 1) AS decimal(38,0)) * 100000"
            return f"CAST({r} % {max(1, mx)} AS decimal(38,{s}))"
        if re.search('(quantity|qty|volume|area|length|weight|mass|amount|hours|days|kwh|litre|liter|km|co2|emission|consumption)', ln):
            mx = clamp_decimal(p, s, 2000)
            return f"CAST({r} % {max(1, mx * 100)} AS decimal(38,4)) / 100 + 1" if mx > 2 else f"CAST({r} % 100 AS decimal(18,4)) / 100"
        mx = clamp_decimal(p, s, 1000)
        return f"CAST({r} % {max(1, mx * 10)} AS decimal(38,4)) / 10" if mx > 1 else f"CAST({r} % 100 AS decimal(18,4)) / 100"
    if ty in ('float', 'real'):
        return f"CAST({r} % 1000 AS float) / 10"
    return None

DATE_END = re.compile(r'(?i)(end|to$|until|finish|due|expir|deadline|completion|handover|closed|resolved|valid(to|until)|planned(end|finish)|actual(end|finish)|returned|nextrun|retention)')
DATE_MID = re.compile(r'(?i)(updated|modified|approved|confirmed|submitted|last|sent|read|acknowledged|processed|started|reviewed|verified|signed|issued|published|certified|paid|delivered|received|answered|decided|revoked|used|seen|evaluated|contained|recorded|imported|generated)')

def date_expr(c):
    ln = c['name']
    base = f"({h('__base')} % 700)"
    if DATE_END.search(ln):
        off = f"{base} - 30 - {rnd(ln)} % 180"
    elif DATE_MID.search(ln):
        off = f"{base} - 1 - {rnd(ln)} % 10"
    else:
        off = base
    e = f"DATEADD(day, -({off}), CAST('2026-12-10T08:00:00' AS datetime2(3)))"
    e = f"DATEADD(minute, {rnd(ln, 'm')} % 600, {e})"
    if c['type'] == 'date': return f"CAST({e} AS date)"
    if c['type'] == 'time': return "CAST('08:00' AS time)"
    if c['type'] == 'datetimeoffset': return f"TODATETIMEOFFSET({e}, '+07:00')"
    return e

def person(salt):
    return (f"{choose(rnd(salt, 's'), VN['surnames'])} + N' ' + {choose(rnd(salt, 'm'), VN['middles'])} + N' ' + "
            f"{choose(rnd(salt, 'g'), VN['givens'])}")

def code_prefix(t):
    caps = ''.join(re.findall(r'[A-Z]', t['table'])) or t['table'][:3].upper()
    return (t['schema'][:1].upper() + caps)[:6]

def str_expr(t, c, enums, samples, uniq_cols):
    name, tk = c['name'], t['key']
    ln = name.lower()
    tbl = t['table']
    r = rnd(name)
    n5 = "RIGHT(N'00000' + CAST(n.n AS nvarchar(10)), 5)"
    if name in enums:
        vals = enums[name]
        return f"CHOOSE(1 + {rnd(name, 'e')} % {len(vals)}, " + ', '.join(q(v) for v in vals) + ")"
    if (tk, name) in samples and name not in uniq_cols:
        return choose(r, samples[(tk, name)])
    if SENSITIVE.search(name):
        if c['nullable'] and re.search(r'(?i)(encrypted|secret|apikey|password|credential)', name):
            return 'NULL'
        return f"CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT({q(tk + name)}, n.n)), 2)"
    if re.search('json$', ln) or JSONISH.search(name) or any(f"isjson([{name}])" in ch['definition'] for ch in t['checks']):
        return "N'[]'" if re.search('(list|items|tools|delegates|steps|conditions?|rules|evidence|factors|mapping)json$|warnings(json)?$', ln) else "N'{}'"
    if ln in ('globalid',):
        return "LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 22)"
    if ln in ('currency', 'currencycode'): return "N'VND'"
    if ln in ('countrycode', 'country'): return "N'VN'"
    if ln in ('language', 'locale', 'culture'): return "N'vi-VN'"
    if 'taxcode' in ln or ln in ('mst', 'taxno', 'taxnumber'):
        return "N'03' + RIGHT(N'00000000' + CAST(10000000 + n.n * 7919 % 89999999 AS nvarchar(12)), 8)"
    if ln == 'normalizedemail': return f"UPPER(N'nv' + {n5} + N'@example.com')"
    if 'email' in ln:
        who = 'nv' if tbl in ('AppUser', 'HrEmployee') else 'lienhe'
        return f"N'{who}' + {n5} + N'@example.com'"
    if 'phone' in ln or 'mobile' in ln or ln == 'tel' or 'hotline' in ln:
        return f"N'09' + RIGHT(N'00000000' + CAST({r} % 100000000 AS nvarchar(12)), 8)"
    if 'address' in ln and 'ip' not in ln and 'email' not in ln:
        return f"CAST(1 + {r} % 300 AS nvarchar(10)) + N' ' + {choose(r, VN['streets'])} + N', ' + {choose(rnd(name, 'p'), VN['provinces'])}"
    if ln in ('province', 'city', 'location', 'region', 'area', 'district', 'site', 'sitelocation') or ln.endswith('province') or ln.endswith('location'):
        return choose(r, VN['provinces'])
    if 'ipaddress' in ln or ln == 'ip': return f"N'10.0.' + CAST({r} % 250 AS nvarchar(3)) + N'.' + CAST({rnd(name,'b')} % 250 AS nvarchar(3))"
    if 'useragent' in ln: return "N'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36'"
    if re.search('(url|uri|website|link|endpoint)$', ln): return f"N'https://example.com/' + {q(tbl.lower())} + N'/' + CAST(n.n AS nvarchar(10))"
    if re.search('(contenttype|mimetype)', ln): return "N'application/pdf'"
    if re.search('(storagepath|storagekey|filepath|path|blobkey|objectkey)$', ln): return f"N'demo/' + {q(tbl.lower())} + N'/' + CAST(n.n AS nvarchar(10)) + N'.pdf'"
    if re.search('(filename|originalname)$', ln): return f"N'tai-lieu-' + {n5} + N'.pdf'"
    if re.search('(extension|ext)$', ln): return "N'.pdf'"
    if 'color' in ln or 'colour' in ln: return choose(r, ['#2563eb', '#16a34a', '#d97706', '#dc2626', '#7c3aed'])
    if re.search('(icon)$', ln): return "N'file'"
    if re.search('(unit|uom|unitname)$', ln): return choose(r, VN['units'])
    if ln in ('bankname',) or (tbl in ('BankAccount', 'PartnerBankAccount') and ln.endswith('name') and 'account' not in ln):
        return choose(r, VN['banks'])
    if re.search('(accountno|accountnumber|bankaccount)', ln): return f"N'0' + RIGHT(N'000000000000' + CAST(100000000 + n.n * 104729 AS nvarchar(14)), 12)"
    if re.search('(fullname|contactname|personname|representative|employeename|inspector|supervisor|signer|assignee|reporter|driver|operator|requester|approvername|leader|manager)', ln) and not ln.endswith('id'):
        return person(name)
    if (tbl == 'AppUser' and ln == 'username'): return f"N'nv' + {n5}"
    is_unique = name in uniq_cols
    if ln.endswith('code') or ln.endswith('no') or ln.endswith('number') or ln in ('key', 'ref', 'reference', 'externalref', 'sku', 'barcode'):
        if (tk, name) in samples and not is_unique:
            return choose(r, samples[(tk, name)])
        return f"N'{code_prefix(t)}-D' + {n5}"
    # names / titles
    if ln in ('name', 'title', 'subject', 'displayname', 'shortname', 'label', 'caption', 'heading') or ln.endswith('name') or ln.endswith('title'):
        if tbl == 'Project' or ln == 'projectname':
            return f"{choose(r, VN['project_types'])} + N' ' + {choose(rnd(name,'p'), VN['provinces'])} + N' – ' + {n5}"
        if tbl in ('Partner', 'Competitor', 'VendorRegistration', 'VendorProfile', 'Company', 'Branch') or re.search('(partner|vendor|supplier|contractor|competitor|company|legal|investor|customer|client|bidder)name', ln):
            if tbl == 'Branch': return f"N'Chi nhánh ' + {choose(r, VN['provinces'])} + N' ' + {n5}"
            return f"{choose(r, VN['company_kinds'])} + N' ' + {choose(rnd(name,'b'), VN['brands'])} + N' ' + {n5}"
        if tbl in ('Contract', 'WorkPackage', 'TenderPackage', 'Rfq', 'PurchaseRequest', 'PurchaseOrder'):
            kinds = ['thi công phần móng', 'thi công phần thân', 'cung cấp thép xây dựng', 'cung cấp bê tông thương phẩm',
                     'thi công hệ thống cơ điện', 'thuê máy thi công', 'tư vấn giám sát', 'thi công hoàn thiện', 'thi công hạ tầng kỹ thuật']
            return f"{q(label(tbl) + ' ')} + {choose(r, kinds)} + N' – ' + {choose(rnd(name, 'p'), VN['provinces'])} + N' ' + {n5}"
        if tbl in ('Manufacturer', 'Brand'): return f"{choose(r, VN['brands'])} + N' ' + {n5}"
        if tbl in ('Material', 'MaterialCode', 'VendorMaterial') or 'material' in ln:
            return f"{choose(r, VN['materials'])} + N' – ' + {n5}"
        if tbl == 'Department': return f"{choose(r, VN['departments'])} + N' ' + {n5}"
        if tbl == 'Warehouse': return f"N'Kho ' + {choose(r, VN['provinces'])} + N' ' + {n5}"
        if tbl == 'Equipment': return f"{choose(r, ['Máy xúc đào', 'Cần trục tháp', 'Máy trộn bê tông', 'Xe ben 15 tấn', 'Máy đầm cóc', 'Máy phát điện 250kVA', 'Vận thăng lồng', 'Máy bơm bê tông'])} + N' ' + {n5}"
        return f"{q(label(tbl))} + N' ' + {n5}"
    if ln in ('description', 'note', 'notes', 'content', 'summary', 'comment', 'comments', 'remark', 'remarks', 'reason', 'findings',
              'body', 'detail', 'details', 'text', 'narrative', 'basis', 'scopeofwork', 'worksummary', 'issues', 'instructions',
              'rootcause', 'correctiveaction', 'mitigationplan', 'rationale', 'terms', 'answer', 'question', 'resolution', 'error',
              'message', 'impact', 'response', 'feedback', 'conclusion', 'recommendation', 'excerpt', 'quote', 'evidence') \
            or re.search('(description|note|comment|reason|summary|content|remark|text)$', ln):
        return choose(r, VN['sentences'])
    if (tk, name) in samples:
        return choose(r, samples[(tk, name)])
    return f"{q(label(tbl))} + N' ' + {n5}"

def col_expr(t, c, enums, samples, uniq_cols):
    ty = c['type']
    if ty in ('nvarchar', 'varchar', 'nchar', 'char'):
        e = str_expr(t, c, enums, samples, uniq_cols)
        if e == 'NULL': return e
        ln = c['len']
        if ty in ('nvarchar', 'nchar') and ln > 0: ln //= 2
        if ln > 0:
            e = f"LEFT({e}, {ln})"
        return e
    if ty in ('datetime2', 'datetime', 'date', 'smalldatetime', 'time', 'datetimeoffset'):
        return date_expr(c)
    if ty == 'uniqueidentifier': return 'NEWID()'
    if ty in ('varbinary', 'binary'):
        h = f"HASHBYTES('SHA2_256', CONCAT({q(t['key'] + c['name'])}, n.n))"
        return f"SUBSTRING({h}, 1, {c['len']})" if 0 < c['len'] < 32 else h
    return num_expr(c, t['table'])

# --------------------------------------------------------------------------------------------- relations
def build_relations(S):
    by_name = defaultdict(list)
    for k, t in S.items():
        by_name[t['table']].append(k)
    rels = {}
    for k, t in S.items():
        fkcols = {}
        for f in t['fks']:
            pk = f"{f['rschema']}.{f['rtable']}"
            fkcols[tuple(x['col'] for x in f['cols'])] = (pk, [x['rcol'] for x in f['cols']])
        covered = {c for cols in fkcols for c in cols}
        # implicit references: <Table>Id or user columns, when no FK exists
        for c in t['cols']:
            nm = c['name']
            if nm in covered or c['type'] != 'bigint' or c['ident']: continue
            target = None
            if re.search(r'(By|ByUserId|UserId|OwnerId|AssigneeId|ApproverId|RequesterId|ReviewerId|ManagerId)$', nm) and nm != 'TenantId':
                target = 'core.AppUser'
            elif nm.endswith('Id') and nm not in ('Id', 'TenantId', 'EntityId', 'SourceId', 'TargetId', 'ObjectId', 'RefId', 'ExternalId', 'ParentId'):
                base = nm[:-2]
                cands = by_name.get(base, [])
                if len(cands) == 1: target = cands[0]
                elif len(cands) > 1:
                    same = [x for x in cands if x.startswith(t['schema'] + '.')]
                    target = same[0] if same else None
            if target and target in S and target != k:
                fkcols[(nm,)] = (target, ['Id'])
        rels[k] = fkcols
    return rels

def topo(S, rels):
    """Parents first. A NOT NULL reference is a hard dependency; a nullable one only a preference (cycles are broken there)."""
    hard, soft = {}, {}
    for k in S:
        hard[k], soft[k] = set(), set()
        for cols, (pk, _) in rels[k].items():
            if pk == k or pk not in S: continue
            nullable = all(S[k]['colmap'][c]['nullable'] for c in cols if c in S[k]['colmap'])
            (soft if nullable else hard)[k].add(pk)
    done, order = set(), []
    while len(order) < len(S):
        ready = [k for k in S if k not in done and hard[k] <= done]
        if not ready:  # cycle of NOT NULL references: cannot be filled in full; keep going
            ready = [k for k in S if k not in done]
        k = min(ready, key=lambda x: (len(soft[x] - done), x))
        done.add(k); order.append(k)
    return order

# --------------------------------------------------------------------------------------------- SQL emission
def emit(S, rels, samples, order):
    out = []
    w = out.append
    parents = defaultdict(set)
    for k in S:
        for cols, (pk, rcols) in rels[k].items():
            parents[pk].update(rcols)
    w(HEADER)
    # pick lists for tables that already hold rows (seeded by the application)
    w("GO\n-- pick lists for reference data the application already created\n" + CTX)
    for k in order:
        if k in parents:  # empty tables give empty pick lists; they are rebuilt after the table is filled
            w(pick_list(S[k], parents[k]))
    step = 0
    todo = [k for k in order if (k not in SKIP and (S[k]['rows'] == 0 or k in TOP_UP))]
    for k in todo:
        step += 1
        t = S[k]
        w(table_insert(t, rels[k], samples, step, len(todo)))
        if k in parents:
            w(pick_list(t, parents[k]))
    w(PUBLISH_BOOKS)
    w(FOOTER)
    return '\n'.join(out)

# runs after every table is filled: a published norm / price book no longer accepts lines (V076 triggers), so books start as drafts
PUBLISH_BOOKS = """GO
-- publish part of the norm and price books now that their lines exist (updating a book does not fire the line triggers)
DECLARE @TenantId bigint = (SELECT TenantId FROM #ctx);
BEGIN TRY
    UPDATE est.NormSet SET Status = CASE Id % 3 WHEN 0 THEN N'PUBLISHED' WHEN 1 THEN N'RETIRED' ELSE N'DRAFT' END
    WHERE TenantId = @TenantId AND Status = N'DRAFT';
    UPDATE est.PriceSet SET Status = CASE Id % 3 WHEN 0 THEN N'PUBLISHED' WHEN 1 THEN N'ARCHIVED' ELSE N'DRAFT' END
    WHERE TenantId = @TenantId AND Status = N'DRAFT';
END TRY
BEGIN CATCH
    PRINT N'Không phát hành được bộ định mức / bộ giá mẫu: ' + ERROR_MESSAGE();
END CATCH;
"""

def pick_name(k, gen_only=False):
    return '#p_' + k.replace('.', '_') + ('_gen' if gen_only else '')

def pick_list(t, cols):
    k = t['key']
    cols = sorted(set(cols) | ({'Id'} if 'Id' in t['colmap'] else set()))
    cl = ', '.join(f'[{c}]' for c in cols)
    order = '[Id]' if 'Id' in t['colmap'] else f'[{cols[0]}]'
    where = ''
    if 'TenantId' in t['colmap']:
        where = ' WHERE ([TenantId] = @TenantId OR [TenantId] IS NULL)' if t['colmap']['TenantId']['nullable'] else ' WHERE [TenantId] = @TenantId'
    if 'IsDeleted' in t['colmap']: where += (' AND' if where else ' WHERE') + ' [IsDeleted] = 0'
    s = (f"IF OBJECT_ID('tempdb..{pick_name(k)}') IS NOT NULL DROP TABLE {pick_name(k)};\n"
         f"SELECT ROW_NUMBER() OVER (ORDER BY {order}) AS __rn, {cl} INTO {pick_name(k)} FROM [{t['schema']}].[{t['table']}]{where};")
    if k == 'core.AppUser':
        s += (f"\nIF OBJECT_ID('tempdb..{pick_name(k, True)}') IS NOT NULL DROP TABLE {pick_name(k, True)};\n"
              f"SELECT ROW_NUMBER() OVER (ORDER BY [Id]) AS __rn, {cl} INTO {pick_name(k, True)} FROM [core].[AppUser] WHERE [TenantId] = @TenantId AND [Id] > @SeedMaxUserId;")
    return s

def table_insert(t, rel, samples, step, total):
    k = t['key']
    S_cols = t['cols']
    enums = check_enums(t)
    uniq_cols = {c for u in t['uniques'] for c in u['cols']}
    if k in COUNT_ONE: N = 1
    elif k in TOP_UP: N = TOP_UP[k]
    elif k in COUNTS: N = COUNTS[k]
    else: N = DEFAULT_LINE if LINE_HINT.search(t['table']) else DEFAULT_HEADER
    gen_only = k.startswith(GENERATED_USERS_ONLY)
    joins, exprs, declares = [], {}, []
    ana = analyze_checks(t)
    radix = []  # (count var, alias)
    fk_index = 0
    fixed, fkcols = set(), set()
    for cols, (pk, rcols) in rel.items():
        if any(c not in t['colmap'] for c in cols): continue
        if all(c == 'TenantId' for c in cols): continue
        if pk == k:  # self reference: leave empty
            for c in cols:
                if t['colmap'][c]['nullable']: exprs[c] = 'NULL'; fixed.add(c)
            continue
        if pk == 'core.Company' and cols == ('CompanyId',):
            exprs['CompanyId'] = '@CompanyId'; fixed.add('CompanyId'); continue
        fk_index += 1
        alias = f'p{fk_index}'
        plist = pick_name(pk, (gen_only or k == 'core.UserCompany') and pk == 'core.AppUser')
        cnt = f'@c{step}_{fk_index}'
        mul = f'@m{step}_{fk_index}'
        prev = radix[-1] if radix else None
        declares.append(f"DECLARE {cnt} bigint = (SELECT COUNT(*) FROM {plist});")
        if prev:
            declares.append(f"DECLARE {mul} bigint = CASE WHEN {prev[1]} * NULLIF({prev[0]},0) > 1000000 THEN 1000000 ELSE {prev[1]} * ISNULL(NULLIF({prev[0]},0),1) END;")
        else:
            declares.append(f"DECLARE {mul} bigint = 1;")
        radix.append((cnt, mul))
        joins.append(f"LEFT JOIN {plist} {alias} ON {alias}.__rn = 1 + ((n.n / {mul}) % NULLIF({cnt}, 0))")
        for c, rc in zip(cols, rcols):
            if c == 'TenantId': continue
            exprs[c] = f"{alias}.[{rc}]"; fkcols.add(c)
    ins_cols, base = [], {}
    for c in S_cols:
        nm = c['name']
        if c['ident'] or c['computed'] or c['type'] == 'timestamp': continue
        ins_cols.append(nm)
        if nm == 'TenantId': exprs[nm] = '@TenantId'; fixed.add(nm); continue
        if nm in fixed: continue
        if nm == 'IsDeleted': exprs[nm] = '0'; fixed.add(nm); continue
        if nm in SPECIAL.get(k, {}): exprs[nm] = SPECIAL[k][nm]; fixed.add(nm); continue
        if k == 'core.AppUser':
            special = {'PasswordHash': '@UnusableHash', 'UserType': "N'INTERNAL'", 'IsTenantAdmin': '0', 'IsLocked': '0',
                       'FailedLoginCount': '0', 'LockoutEndAt': 'NULL', 'MustChangePassword': '0', 'Status': "N'ACTIVE'",
                       'HrOnlineEmployeeRef': 'NULL', 'PartnerId': 'NULL', 'DefaultCompanyId': '@CompanyId'}
            if nm in special: exprs[nm] = special[nm]; fixed.add(nm); continue
        if nm in ('CreatedBy', 'UpdatedBy') and nm not in fkcols:
            exprs[nm] = '@AdminUserId'; fixed.add(nm); continue
        if nm in fkcols:
            base[nm] = exprs[nm]; continue
        e = col_expr(t, c, ana['enums'], samples, uniq_cols)
        if e == 'NULL': exprs[nm] = e; fixed.add(nm); continue
        if e is None:
            if c['nullable'] or c['hasdef']: ins_cols.remove(nm); continue
            e = '0'
        r = rnd(nm, 'v')
        if nm in ana['numenums']:
            vals = ana['numenums'][nm]
            e = f"CHOOSE(1 + {r} % {len(vals)}, {', '.join(map(str, vals))})"
        elif nm in ana['bounds'] and c['type'] in ('int', 'smallint', 'tinyint', 'bigint', 'decimal', 'float', 'real'):
            lo, hi = ana['bounds'][nm]
            if lo is not None and hi is not None:
                if c['type'] in ('int', 'smallint', 'tinyint', 'bigint'):
                    e = f"{int(lo)} + {r} % {int(hi - lo) + 1}"
                else:
                    e = f"CAST({lo} + ({hi} - {lo}) * ({r} % 1001) / 1000.0 AS decimal(38,6))"
            elif lo is not None and lo > 0 and c['type'] in ('int', 'smallint', 'tinyint', 'bigint'):
                e = f"{int(lo)} + ({e})"
        base[nm] = e
    # A (+ B …) <= C : derive the left columns from C's value
    numeric = ('int', 'smallint', 'tinyint', 'bigint', 'decimal', 'float', 'real')
    for _ in range(2):
        for left, op, right in ana['relations']:
            if right not in base or right in fkcols or t['colmap'].get(right, {}).get('type') not in numeric: continue
            share = 100 // max(1, len(left)) - (1 if op in ('<', '>') else 0)
            for lc in left:
                col = t['colmap'].get(lc)
                if not col or lc not in base or lc in fkcols or col['type'] not in numeric: continue
                sc = col['scale'] if col['type'] == 'decimal' else 0
                base[lc] = f"ROUND(({base[right]}) * ({rnd(lc, 'f')} % {max(1, share + 1)}) / 100.0, {sc})"
    # derived values (consistent figures; short run times)
    def sub(tpl, col):
        return re.sub(r'\{(\w+)\}', lambda m: rnd(col, 'd') if m.group(1) == 'r' else f"({base[m.group(1)]})", tpl)
    for col, tpl in DERIVE.get(k, []):
        if col in base: base[col] = sub(tpl, col)
    if 'StartedAt' in base and t['colmap']['StartedAt']['type'].startswith('datetime'):
        for col in FINISH_COLS & set(base):
            if t['colmap'][col]['type'].startswith('datetime'):
                base[col] = f"DATEADD(second, 2 + {rnd(col, 'd')} % 900, {base['StartedAt']})"
    # nullability: CHECK disjuncts ("type X requires column Y") first, then a little randomness
    variant_of = {}
    for ck, parsed in ana['variants']:
        for i, dj in enumerate(parsed):
            for c in list(dj['notnull']) + list(dj['null']) + list(dj['eq']):
                variant_of.setdefault(c, ck)
    for nm in ins_cols:
        if nm in fixed: continue
        c = t['colmap'][nm]
        e = base[nm]
        ck = variant_of.get(nm)
        if ck:
            parsed = dict(ana['variants'])[ck]
            sel = f"{h(ck)} % {len(parsed)}"
            whens = []
            for i, dj in enumerate(parsed):
                if nm in dj['eq']: whens.append(f"WHEN {i} THEN {q(dj['eq'][nm])}")
                elif nm in dj['null'] and c['nullable']: whens.append(f"WHEN {i} THEN NULL")
                elif nm in dj['notnull']: whens.append(f"WHEN {i} THEN {e}")
            dflt = e if not c['nullable'] else f"CASE WHEN {h(nm + 'nul')} % 2 = 0 THEN NULL ELSE {e} END"
            e = f"CASE {sel} {' '.join(whens)} ELSE {dflt} END" if whens else dflt
        elif nm in ALWAYS_SET.get(k, ()):
            pass
        elif c['nullable'] and nm in fkcols:
            e = f"CASE WHEN {h(nm + 'nul')} % 4 = 0 THEN NULL ELSE {e} END"
        elif c['nullable'] and nm not in uniq_cols and not re.search(r'(?i)(name|title|code|amount|date|status)', nm) \
                and not re.search(r'(?i)^(Is|Has)', nm):
            e = f"CASE WHEN {h(nm + 'nul')} % 5 = 0 THEN NULL ELSE {e} END"
        exprs[nm] = e
    cl = ', '.join(f'[{c}]' for c in ins_cols)
    sel = ',\n        '.join(f"{exprs[c]} AS [{c}]" for c in ins_cols)
    # The identity Id does not exist yet when rows are filtered: a CHECK such as "ParentId <> Id" (not its own parent) compares with a new key that is
    # larger than every existing one, so any referenced row satisfies it – evaluate it with an Id that matches nothing.
    defs = [ch['definition'].replace('[Id]', 'CAST(-1 AS bigint)') for ch in t['checks']]
    checks = [f"CASE WHEN ({d}) THEN 1 WHEN NOT ({d}) THEN 0 ELSE 1 END = 1" for d in defs]
    notnull = [f"[{c}] IS NOT NULL" for c in ins_cols if not t['colmap'][c]['nullable']]
    where1 = ' AND '.join(checks + notnull) or '1 = 1'
    dedupe, exists = [], []
    for i, u in enumerate(t['uniques']):
        ucols = [c for c in u['cols'] if c in ins_cols]
        if not ucols or any(t['colmap'][c]['ident'] for c in u['cols']): continue
        part = ', '.join(f'[{c}]' for c in ucols)
        if u.get('filter'):
            part = f"CASE WHEN {u['filter']} THEN 0 ELSE c.__n END, " + part
        dedupe.append(f"ROW_NUMBER() OVER (PARTITION BY {part} ORDER BY c.__n) AS __u{i}")
        if True:  # also guards against rows the application created after the script was generated
            eq = ' AND '.join(f"(e.[{c}] = x.[{c}] OR (e.[{c}] IS NULL AND x.[{c}] IS NULL))" for c in ucols)
            filt = f" AND ({u['filter'].replace('[', 'e.[')})" if u.get('filter') else ''
            exists.append(f"NOT EXISTS (SELECT 1 FROM [{t['schema']}].[{t['table']}] e WHERE {eq}{filt})")
    dd = (',\n            ' + ',\n            '.join(dedupe)) if dedupe else ''
    where2 = ' AND '.join([f"__u{i} = 1" for i in range(len(t['uniques'])) if f'__u{i}' in dd] + exists) or '1 = 1'
    return f"""GO
-- ============================================================ [{step}/{total}] {k}  ({label(t['table'])})
{CTX}
RAISERROR(N'[{step}/{total}] {k}', 0, 1) WITH NOWAIT;
BEGIN TRY
    {chr(10).join('    ' + d if i else d for i, d in enumerate(declares)) if declares else ''}
    DECLARE @n{step} int = {N if k not in COUNT_ONE else 1}{'' if k in COUNT_ONE else ' * @Scale'};
    INSERT INTO [{t['schema']}].[{t['table']}] ({cl})
    SELECT TOP (@n{step}) {cl} FROM (
        SELECT c.*{dd}
        FROM (
            SELECT * FROM (
                SELECT n.n AS __n,
        {sel}
                FROM (SELECT TOP (@n{step} * 4) n FROM #nums ORDER BY n) n
                {chr(10).join('                ' + j if i else j for i, j in enumerate(joins))}
            ) r WHERE {where1}
        ) c
    ) x
    WHERE {where2}
    ORDER BY x.__n;
    INSERT INTO #report VALUES (N'{k}', @@ROWCOUNT, NULL);
END TRY
BEGIN CATCH
    INSERT INTO #report VALUES (N'{k}', 0, ERROR_MESSAGE());
END CATCH;"""

CTX = ("DECLARE @Scale int, @TenantId bigint, @CompanyId bigint, @AdminUserId bigint, @SeedMaxUserId bigint, @UnusableHash nvarchar(400);\n"
       "SELECT @Scale = Scale, @TenantId = TenantId, @CompanyId = CompanyId, @AdminUserId = AdminUserId, @SeedMaxUserId = SeedMaxUserId, "
       "@UnusableHash = UnusableHash FROM #ctx;")

HEADER = r"""/* =====================================================================================================================
   CONBASE – DỮ LIỆU MẪU (CSDL demo; hoặc CSDL chính khi chưa có dữ liệu thật và đã xác nhận @XacNhanCsdl)
   ---------------------------------------------------------------------------------------------------------------------
   Sinh tự động từ lược đồ bởi database/demo/generator/gen_demo_data.py – không sửa tay; sinh lại khi lược đồ đổi.

   Điều kiện:
     * CSDL demo đã triển khai bằng deploy/windows-iis (migration xong) và ứng dụng đã chạy một lần với Seed__Enabled=true
       (đã có tenant, công ty và tài khoản quản trị). CSDL có tên không chứa "demo" phải được xác nhận bằng @XacNhanCsdl
       và chưa có dữ liệu nghiệp vụ thật; luôn sao lưu trước khi chạy.
     * Chạy bằng tài khoản có quyền ghi (conbase_migrator hoặc sa) trong SSMS hoặc sqlcmd. Mất vài phút.
   Bảo đảm:
     * Mọi bảng nghiệp vụ được thêm nhiều dòng (khoảng 150 dòng/bảng chính, 600 dòng/bảng chi tiết × @Scale), đúng khóa ngoại,
       ràng buộc CHECK và chỉ mục duy nhất; dữ liệu thuộc tenant + công ty đầu tiên.
     * KHÔNG tạo: chính sách bảo mật tenant, thiết lập, đánh số chứng từ, khóa nhà cung cấp AI (tránh khóa tài khoản quản trị).
     * Người dùng mẫu KHÔNG đăng nhập được (mật khẩu ngẫu nhiên không ai biết); phiên/MFA/thiết bị mẫu chỉ gắn với người dùng mẫu.
     * Site demo nên chạy với Jobs__Enabled=false để job nền không xử lý hàng đợi / lịch gửi báo cáo mẫu.
   Cuối script in bảng kết quả: số dòng đã thêm cho từng bảng và lỗi (nếu có).
   ===================================================================================================================== */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT OFF;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
-- ►►► Chạy trên CSDL có tên KHÔNG chứa chữ "demo" (ví dụ CSDL Conbase của site chính): gõ ĐÚNG tên CSDL vào dòng dưới.
--     Trước đó PHẢI sao lưu CSDL (BACKUP DATABASE) – muốn bỏ dữ liệu mẫu thì khôi phục bản sao lưu đó.
--     Script vẫn từ chối nếu CSDL đã có dữ liệu nghiệp vụ thật (dự án, đối tác, vật tư, hợp đồng, đơn mua…).
DECLARE @XacNhanCsdl sysname = N'';
DECLARE @Db sysname = DB_NAME();
IF OBJECT_ID('tempdb..#guard_ok') IS NOT NULL DROP TABLE #guard_ok;
IF OBJECT_ID(N'prj.Project') IS NULL
BEGIN
    RAISERROR(N'Từ chối: CSDL "%s" chưa có lược đồ CONBASE (đang chọn nhầm CSDL – ví dụ master – hoặc chưa migration). Chọn đúng CSDL rồi chạy lại.', 16, 1, @Db);
    SET NOEXEC ON;
END
ELSE IF EXISTS (SELECT 1 FROM prj.Project WHERE ProjectCode LIKE N'%-D[0-9][0-9][0-9][0-9][0-9]')
BEGIN
    RAISERROR(N'Từ chối: CSDL này đã có dữ liệu mẫu (script chỉ chạy một lần).', 16, 1);
    SET NOEXEC ON;
END
ELSE IF LOWER(DB_NAME()) NOT LIKE N'%demo%' AND ISNULL(@XacNhanCsdl, N'') <> DB_NAME()
BEGIN
    RAISERROR(N'Từ chối: CSDL "%s" không phải CSDL demo. Nếu chắc chắn muốn nạp dữ liệu mẫu vào CSDL này: sao lưu trước, rồi gõ tên CSDL vào @XacNhanCsdl ở đầu script.', 16, 1, @Db) WITH NOWAIT;
    SET NOEXEC ON;
END
ELSE IF LOWER(DB_NAME()) NOT LIKE N'%demo%'
     AND (EXISTS (SELECT 1 FROM prj.Project) OR EXISTS (SELECT 1 FROM core.Partner) OR EXISTS (SELECT 1 FROM mat.Material)
          OR EXISTS (SELECT 1 FROM ctr.Contract) OR EXISTS (SELECT 1 FROM pur.PurchaseOrder) OR EXISTS (SELECT 1 FROM core.HrEmployee))
BEGIN
    RAISERROR(N'Từ chối: CSDL "%s" đã có dữ liệu nghiệp vụ thật (dự án/đối tác/vật tư/hợp đồng/đơn mua/nhân sự). Không trộn dữ liệu mẫu với dữ liệu thật.', 16, 1, @Db) WITH NOWAIT;
    SET NOEXEC ON;
END
ELSE
    CREATE TABLE #guard_ok (ok bit);
GO
-- every later step needs the checks above to have passed (also when that block failed to compile)
IF OBJECT_ID('tempdb..#guard_ok') IS NULL
BEGIN
    RAISERROR(N'Dừng: phần kiểm tra an toàn ở đầu script không chạy hoặc không đạt.', 16, 1);
    SET NOEXEC ON;
END;
GO
DECLARE @Scale int = 1;   -- 2 = gấp đôi số dòng, 3 = gấp ba …
DECLARE @TenantId bigint = (SELECT TOP (1) Id FROM core.Tenant ORDER BY Id);
DECLARE @CompanyId bigint = (SELECT TOP (1) Id FROM core.Company WHERE TenantId = @TenantId ORDER BY Id);
DECLARE @AdminUserId bigint = (SELECT TOP (1) Id FROM core.AppUser WHERE TenantId = @TenantId AND IsTenantAdmin = 1 ORDER BY Id);
DECLARE @SeedMaxUserId bigint = ISNULL((SELECT MAX(Id) FROM core.AppUser), 0);
-- valid PBKDF2 format, random password nobody knows: sample users can never sign in
DECLARE @UnusableHash nvarchar(400);
SELECT @UnusableHash = N'PBKDF2$SHA256$210000$' + CAST(N'' AS XML).value('xs:base64Binary(sql:column("x.b"))', 'nvarchar(max)')
    + N'$' + CAST(N'' AS XML).value('xs:base64Binary(sql:column("x.h"))', 'nvarchar(max)')
FROM (SELECT CRYPT_GEN_RANDOM(16) AS b, CRYPT_GEN_RANDOM(32) AS h) x;
IF @TenantId IS NULL OR @CompanyId IS NULL OR @AdminUserId IS NULL
BEGIN
    RAISERROR(N'Chưa có tenant/công ty/quản trị: chạy ứng dụng demo một lần với Seed__Enabled=true trước.', 16, 1);
    SET NOEXEC ON;
END;
IF OBJECT_ID('tempdb..#report') IS NOT NULL DROP TABLE #report;
CREATE TABLE #report (TableName nvarchar(300), RowsAdded int, Error nvarchar(4000));
IF OBJECT_ID('tempdb..#nums') IS NOT NULL DROP TABLE #nums;
SELECT TOP (200000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n INTO #nums FROM sys.all_objects a CROSS JOIN sys.all_objects b;
CREATE UNIQUE CLUSTERED INDEX ix ON #nums(n);
IF OBJECT_ID('tempdb..#ctx') IS NOT NULL DROP TABLE #ctx;
SELECT @Scale AS Scale, @TenantId AS TenantId, @CompanyId AS CompanyId, @AdminUserId AS AdminUserId, @SeedMaxUserId AS SeedMaxUserId,
       @UnusableHash AS UnusableHash INTO #ctx;
"""

FOOTER = r"""GO
-- ============================================================ kết quả
SELECT TableName AS [Bảng], RowsAdded AS [Số dòng thêm], Error AS [Lỗi] FROM #report ORDER BY CASE WHEN Error IS NULL AND RowsAdded > 0 THEN 1 ELSE 0 END, TableName;
SELECT COUNT(*) AS [Số bảng có thêm dữ liệu], SUM(RowsAdded) AS [Tổng số dòng] FROM #report WHERE RowsAdded > 0;
GO
SET NOEXEC OFF;
"""

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--server', default='localhost'); ap.add_argument('--port', default=1433, type=int)
    ap.add_argument('--user', default='sa'); ap.add_argument('--password', required=True)
    ap.add_argument('--schema-db', required=True); ap.add_argument('--samples-db')
    ap.add_argument('--out', required=True)
    a = ap.parse_args()
    cx = pymssql.connect(server=a.server, port=a.port, user=a.user, password=a.password, database=a.schema_db, autocommit=True)
    S = load_schema(cx.cursor())
    samples = {}
    if a.samples_db:
        targets = []
        for k, t in S.items():
            enums = check_enums(t)
            for c in t['cols']:
                if c['type'] not in ('nvarchar', 'varchar', 'nchar', 'char') or c['name'] in enums or SENSITIVE.search(c['name']): continue
                if JSONISH.search(c['name']) or any(f"isjson([{c['name']}])" in ch['definition'] for ch in t['checks']):
                    targets.append((k, c['name'], 'json'))
                elif ENUMISH.search(c['name']):
                    targets.append((k, c['name'], 'enum'))
                elif c['len'] == -1 or c['len'] >= 2000:
                    targets.append((k, c['name'], 'probe'))  # free text or JSON: decided by what the API stored
        sx = pymssql.connect(server=a.server, port=a.port, user=a.user, password=a.password, database=a.samples_db, autocommit=True)
        samples = harvest(sx.cursor(), S, targets)
    rels = build_relations(S)
    order = topo(S, rels)
    sql = emit(S, rels, samples, order)
    with open(a.out, 'w', encoding='utf-8-sig', newline='\r\n') as f:
        f.write(sql)
    print(f'{a.out}: {len(S)} tables, {len(samples)} sampled columns')

if __name__ == '__main__':
    main()

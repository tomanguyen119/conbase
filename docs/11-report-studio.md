# 11. CONBASE AI Report & Dashboard Studio

Tài liệu này là kết quả **Phase 0 (audit)** và là tài liệu kiến trúc sống của Report Studio. Mỗi phase khi xong cập nhật mục “Trạng thái”.

## 1. Audit hiện trạng (trước Report Studio)

Phân loại: **A** đã hoàn thiện · **B** có một phần · **C** chỉ có giao diện · **D** có backend thiếu frontend · **E** chưa có.

| Thành phần | Hiện có (giai đoạn 6 và sau đó) | Loại |
|---|---|---|
| Danh mục nguồn dữ liệu | `rpt.DataSource` + `rpt.DataSourceField`: 10 view `rpt.vw_*` (dự án, sổ chi phí, phải trả, phải thu, PO, hợp đồng, tồn kho, lệnh chi, nghiệm thu, sự cố), mỗi trường có kiểu, phép gộp được phép, cờ lọc/nhóm; chỉ quản lý bằng migration | A (phạm vi hẹp) |
| Secure Query Engine | `QueryValidator` (chỉ trường trong danh mục, giá trị lọc thành tham số có kiểu) → `ReportSql.Compile` (định danh lấy từ danh mục, kiểm tra regex, ngoặc vuông) → chạy dưới `EXECUTE AS USER conbase_report_reader` (chỉ SELECT được `rpt.vw_*`), timeout 30 s, giới hạn dòng, ép tenant/công ty/phạm vi dự án | A (một nguồn/truy vấn) |
| Quan hệ giữa nguồn | Bảng `rpt.DataSourceJoin` có sẵn nhưng **chưa dùng**, chưa có dữ liệu | E |
| Measures / Dimensions / Formula registry | Không có; mỗi báo cáo tự chọn SUM/COUNT trên trường | E |
| Quyền theo trường (dữ liệu nhạy cảm) | Không có | E |
| Nhật ký thực thi truy vấn | Không có (chỉ audit lưu/sửa báo cáo) | E |
| Report Builder | `/reports`: chọn 1 nguồn → cột/gộp/nhóm theo ngày/lọc/sắp xếp → bảng hoặc 1 biểu đồ (KPI, BAR, LINE, AREA, PIE, DONUT, TABLE, PROGRESS); lưu, chia sẻ người/vai trò, xuất Excel 1 sheet | B |
| Dashboard Builder | `/dashboards`: widget từ nguồn, lưới vị trí/kích thước, chia sẻ, widget không có quyền hiện “Không có quyền” | B (chưa cross-filter, drill, template, bộ lọc chung) |
| Version báo cáo | Không (chỉ rowversion chống ghi đè) | E |
| Biểu đồ | recharts (MIT) trên web; một trục | B |
| Excel | ClosedXML (MIT) – xuất danh sách; `SpreadsheetReader` đọc giá trị ô (S2/S4) | B (chưa đọc định dạng/merge/công thức, chưa template) |
| PDF | Chỉ đọc (PdfPig); chưa có thư viện xuất PDF | E |
| Lập lịch & phân phối | Hạ tầng job nền (`BackgroundJobs`), e-mail (hàng đợi SMTP), thông báo, quản lý tài liệu – chưa có lịch báo cáo | E (hạ tầng có sẵn) |
| AI | AI Gateway nhiều nhà cung cấp, ngân sách token, công cụ, đề xuất cần người xác nhận; AI OS (agent, mức tự chủ, sự kiện); “Hỏi Conbase” theo quy tắc (S9). Client LLM chỉ gửi văn bản, chưa gửi ảnh | B |
| OCR ảnh | Không có | E |
| Phân quyền báo cáo | `rpt.report.view`, `rpt.report.manage`, `rpt.dashboard.manage`, `rpt.datasource.manage`; quyền nguồn (`RequiredPermission`) + phạm vi dự án kiểm tra **mỗi lần chạy** | A |

**Kết luận:** nền an toàn (danh mục cho phép + trình biên dịch tham số hóa + principal chỉ đọc) đã đúng hướng và được giữ nguyên. Report Studio **mở rộng schema `rpt`** thay vì tạo bộ bảng `BI_*` song song (yêu cầu “không tạo module trùng lặp”); các tên `BI_*` trong yêu cầu được ánh xạ như bảng ở §3.

## 2. Kiến trúc tích hợp

```
Phân hệ ERP ─► rpt.vw_* (view chỉ đọc, có TenantId/CompanyId/ProjectId, đã loại bản ghi xóa)
            ─► Semantic Layer: nguồn · trường (vai trò, nhạy cảm) · quan hệ · chiều · chỉ tiêu · công thức (có phiên bản)
            ─► Semantic Query Planner: chỉ tiêu → truy vấn con theo nguồn (drill-across), không JOIN tùy ý
            ─► Secure Query Engine (có sẵn): kiểm tra danh mục → SQL tham số → EXECUTE AS conbase_report_reader
            ─► Merge + Formula Engine (C#, AST, không thực thi code) → kết quả + tổng + dòng dõi dữ liệu + cảnh báo
            ─► Report / Dashboard definitions (phiên bản) ─► Render · Export · Schedule · AI agents
```

Nguyên tắc chính xác số liệu:
- **Không JOIN trực tiếp giữa các bảng sự kiện** (tránh nhân bản dòng làm sai tổng). Chỉ tiêu từ nhiều nguồn được tính **riêng ở từng nguồn** theo cùng chiều phân tích, rồi ghép theo khóa chiều (drill-across).
- Chiều không có trong nguồn chỉ được lấy qua **quan hệ đã khai báo** nhiều-một (ví dụ sổ chi phí → dự án để phân tích theo giám đốc dự án); chỉ cho phép với phép gộp cộng dồn được (SUM, COUNT, MIN, MAX).
- Công thức KPI tính **sau khi gộp** ở độ chi tiết của báo cáo (tỷ lệ của tổng, không phải tổng của tỷ lệ); dòng tổng tính bằng truy vấn tổng riêng, không cộng các dòng.
- Tài chính phân biệt rõ: giá trị hợp đồng doanh thu (REVENUE·COMMITTED), doanh thu ghi nhận (REVENUE·INCURRED), tiền đã thu (REVENUE·SETTLED), chi phí cam kết (COST·COMMITTED), chi phí thực tế (COST·INCURRED), đã thanh toán (COST·SETTLED), công nợ (phải trả/phải thu còn mở).
- AI không bao giờ viết SQL: AI chỉ đề xuất **cấu hình truy vấn ngữ nghĩa** (chiều, chỉ tiêu, bộ lọc), cấu hình này đi qua đúng bộ kiểm tra và quyền của người dùng.

## 3. Ánh xạ bảng yêu cầu → schema

| Yêu cầu | Bảng Conbase |
|---|---|
| BI_DataSources, BI_Entities, BI_Fields | `rpt.DataSource` (+ Description, EntityName, Grain), `rpt.DataSourceField` (+ Description, Role, IsSensitive) |
| BI_Relationships | `rpt.DataSourceJoin` (+ Cardinality, Description, IsActive) |
| BI_Dimensions | `rpt.Dimension`, `rpt.DimensionBinding` |
| BI_Measures, BI_Formulas, BI_SemanticModels | `rpt.Measure` (BASE = gộp một trường; FORMULA = công thức trên chỉ tiêu), `rpt.MeasureVersion` |
| BI_DataPermissions | Quyền nguồn (`RequiredPermission`) + phạm vi dự án (có sẵn) + `rpt.FieldPolicy` (nhạy cảm theo tenant) + quyền `rpt.sensitive.view` |
| BI_ReportExecutionLogs (một phần) | `rpt.QueryLog` |
| BI_Reports, BI_ReportVersions, BI_ReportSections, BI_ReportParameters, BI_CalculatedFields | `rpt.Report` với `ReportKind = STUDIO` (định nghĩa JSON chỉ chứa mã/công thức/bộ lọc), `rpt.ReportVersion` (ảnh chụp bất biến); chia sẻ qua `rpt.Share` có sẵn |
| BI_Dashboards, BI_DashboardWidgets, BI_DashboardFilters, BI_DashboardVersions | `rpt.Dashboard` với `DashboardKind = STUDIO` (định nghĩa JSON: widget, bộ lọc chung, điều kiện cố định, trường tính – chỉ mã), `rpt.DashboardVersion` (ảnh chụp bất biến) |
| BI_DashboardTemplates, BI_RoleDashboards | Mẫu theo vai trò là định nghĩa trong mã (EXECUTIVE, PROJECT_CONTROL, COST_WBS – V068, FINANCE, PROCUREMENT); `rpt.DashboardRole` gán dashboard cho vai trò |
| BI_AIRequests, BI_AIGeneratedConfigs | `rpt.AiGeneration` (yêu cầu, chế độ CREATE/REFINE, cấu hình kết quả đã kiểm tra, trạng thái, cảnh báo, mô hình, token); mức dùng AI ghi `ai.UsageLog` (feature `STUDIO_GENERATOR`) |
| BI_ReportTemplates, BI_TemplateMappings | `rpt.ReportTemplate` (file mẫu Excel/ảnh của người tải lên: bố cục JSON, ánh xạ cột → mô hình có độ chắc chắn, file lưu trong kho tệp cho xuất theo mẫu ở Phase 6); mức dùng AI đọc ảnh ghi `ai.UsageLog` (feature `STUDIO_TEMPLATE`) |
| BI_ReportSchedules, BI_ScheduleRecipients, BI_ReportDistributions, BI_ExportJobs | `rpt.ReportSchedule` (báo cáo, định dạng, mẫu, tham số, tần suất theo giờ VN, lần chạy tới), `rpt.ScheduleRecipient` (người dùng nội bộ), `rpt.ScheduleRun` (mỗi lượt gửi: theo lịch / gửi ngay, kết quả), `rpt.ExportJob` (một tệp cho một người: trạng thái, tệp trong kho tệp, số phần bị chặn, hạn tải); truy vấn ghi `rpt.QueryLog` origin `EXPORT` / `SCHEDULE` |
| BI_AIInsights, BI_Predictions, BI_Anomalies | `rpt.InsightRun` (mỗi lần phân tích: loại FORECAST/ANOMALY/VARIANCE/CROSS_MODULE, chỉ số, chiều, yêu cầu, trạng thái OK/INSUFFICIENT, số phát hiện/bất thường/khuyến nghị, tóm tắt, diễn giải AI và token); kết quả không lưu thành "số thực tế"; truy vấn ghi `rpt.QueryLog` origin `INSIGHT`; mức dùng AI ghi `ai.UsageLog` (feature `STUDIO_INSIGHT`) |

## 4. Lộ trình & trạng thái

| Phase | Nội dung | Trạng thái |
|---|---|---|
| 0 | Audit, Feature Gap, kiến trúc | ✅ |
| 1 | Semantic Data Layer: nguồn mở rộng, quan hệ, chiều, chỉ tiêu, công thức có phiên bản, quyền theo trường, Semantic Query Engine, nhật ký truy vấn, màn hình Studio + Mô hình dữ liệu + Khám phá | ✅ (§5) |
| 2 | Report Builder nhiều phần (bảng, ma trận, biểu đồ, KPI), Formula Builder trường tính, Filter Builder, version | ✅ (§6) |
| 3 | Dashboard Builder: bộ lọc chung, cross-filter, drill-down/through, template theo vai trò | ✅ (§7) |
| 4 | AI Report/Dashboard Generator (ngôn ngữ tự nhiên → cấu hình, sửa tăng dần, giải thích có nguồn) | ✅ (§8) |
| 5 | Excel & Image Template Intelligence (đọc mẫu, ánh xạ cột có độ chắc chắn, chuyển công thức, bản nháp xem trước theo quyền) | ✅ (§9) |
| 6 | Lập lịch, phân phối, Export Engine (Excel template, PDF, CSV) chạy nền | ✅ (§10) |
| 7 | Phân tích nâng cao: dự báo, bất thường, biến động, liên phân hệ & khuyến nghị, widget AI Insight, bảng điều hành CEO/CFO | ✅ (§11) |

## 5. Phase 1 – Semantic Data Layer (đã xong)

**Cơ sở dữ liệu (V019, idempotent):**
- Mở rộng `rpt.DataSource` (mô tả, thực thể, độ chi tiết “một dòng là gì”), `rpt.DataSourceField` (mô tả, vai trò Chiều/Số đo/Thuộc tính, nhạy cảm mặc định), `rpt.DataSourceJoin` (bản số, mô tả, hiệu lực).
- 5 view mới chỉ đọc: `vw_ProjectBudget` (dòng ngân sách đã duyệt hiện hành), `vw_PurchaseOrderLine` (dòng PO + nhóm vật tư, ĐVT, mã chi phí), `vw_WbsItem`, `vw_FieldIssue`, `vw_TenderPackage` → **15 nguồn**; quyền SELECT cấp lại cho `conbase_report_reader`.
- Bảng mới: `rpt.Dimension`, `rpt.DimensionBinding`, `rpt.Measure`, `rpt.MeasureVersion`, `rpt.FieldPolicy`, `rpt.QueryLog`.
- Dữ liệu định nghĩa hệ thống (không phải dữ liệu nghiệp vụ): 14 quan hệ nhiều–một tới Dự án, **10 chiều** (Dự án, Thời gian Năm›Quý›Tháng›Ngày, Mã chi phí, Đối tác, Chi nhánh, Giám đốc dự án, Chủ đầu tư, Trạng thái dự án, Vật tư, Nhóm vật tư; 49 liên kết chiều–nguồn), **34 chỉ tiêu** (25 gốc + 9 công thức), mỗi chỉ tiêu có phiên bản 1.
- Phân biệt tài chính: *Giá trị hợp đồng doanh thu*, *Doanh thu ghi nhận*, *Tiền đã thu*, *Chi phí cam kết*, *Chi phí thực tế*, *Chi phí đã thanh toán*, *Ngân sách được duyệt*, *Công nợ phải trả/phải thu còn lại / quá hạn* là các chỉ tiêu riêng, không thay thế cho nhau.

**Semantic Query Engine** (`SemanticQueryService`):
1. Kiểm tra cấu hình: ≤ 12 chỉ tiêu, ≤ 6 chiều, ≤ 20 điều kiện, ≤ 16 truy vấn con; mã chiều/chỉ tiêu phải có trong mô hình và đang hiệu lực.
2. Lập kế hoạch: công thức được mở thành chỉ tiêu gốc; chỉ tiêu gốc gom theo (nguồn, bộ lọc cố định) → **mỗi nhóm là một truy vấn con trên một nguồn** (drill-across, không JOIN các bảng sự kiện).
3. Chiều không có trong nguồn chỉ đi qua **quan hệ nhiều–một đã duyệt** (truy vấn tra cứu riêng trên nguồn gốc của chiều); chỉ SUM/COUNT/MIN/MAX được gộp lại như vậy, AVG/COUNT_DISTINCT → từ chối có giải thích. Bộ lọc không áp được cho một chỉ tiêu → từ chối (không âm thầm bỏ lọc).
4. Mỗi truy vấn con chạy qua `AnalyticsService.RunAsync` có sẵn: quyền nguồn, phạm vi dự án, quyền trường nhạy cảm, SQL tham số hóa, `EXECUTE AS conbase_report_reader`, timeout 30 s, giới hạn dòng – **kiểm tra quyền ở thời điểm chạy**.
5. Ghép theo khóa chiều; công thức tính sau khi gộp (AST, số thập phân, chia 0 → trống); **dòng tổng** chạy lại kế hoạch không có chiều → tỷ lệ của tổng. Quy tắc thiếu dữ liệu: ZERO hoặc NULL (NULL hiển thị “—”, không bao giờ là 0).
6. Kết quả có **nguồn gốc số liệu** (lineage: chỉ tiêu, phiên bản, nguồn, trường, phép gộp, bộ lọc, công thức chuẩn hóa, trường thời gian) và **cảnh báo** (bị cắt dòng, không có dữ liệu, thời gian khác nghĩa giữa các nguồn, dòng tổng gồm dòng không tính được ở chi tiết).
7. Mỗi lần chạy ghi `rpt.QueryLog` (người, nguồn, chỉ tiêu, chiều, số truy vấn con, số dòng, thời gian, kết quả OK/TRUNCATED/DENIED/INVALID/ERROR/TIMEOUT).

**Ngôn ngữ công thức** (`Formula`): tham chiếu `[MA_CHI_TIEU]`, số, `+ - * /`, so sánh, AND/OR/NOT, hàm IF, ROUND, ABS, MIN, MAX, COALESCE, DIVIDE, PCT; bộ phân tích đệ quy → AST, giới hạn 1000 ký tự / độ sâu 30 / 200 nút; **không bao giờ thực thi như code**. Lưu công thức: tham chiếu phải tồn tại và đang hiệu lực, không tự tham chiếu, không vòng lặp, độ sâu lồng ≤ 10. Sửa chỉ tiêu → phiên bản mới (lý do thay đổi), mã bất biến, rowversion chống ghi đè; chỉ tiêu hệ thống không sửa được; ngừng dùng bị chặn nếu công thức khác đang dùng.

**Dữ liệu nhạy cảm:** mặc định *Đơn giá* dòng PO và *Giá dự thầu*; quản trị chỉnh theo tenant (`rpt.FieldPolicy`). Không có `rpt.sensitive.view` → trường nhạy cảm bị từ chối (403) khi dùng làm cột, điều kiện lọc, chỉ tiêu, và khi lưu báo cáo/widget có sẵn.

**Quyền mới:** `rpt.model.manage` (tạo/sửa chỉ tiêu, công thức, chiều), `rpt.sensitive.view`. Chính sách trường nhạy cảm cần `rpt.datasource.manage`.

**Màn hình:** `/studio` (Report Studio), `/studio/explore` (Khám phá số liệu), `/studio/model` (Mô hình dữ liệu & chỉ số).

**Kiểm thử Phase 1:** `FormulaTests` (30 ca), `SemanticLayerTests` (4 kịch bản tích hợp trên dữ liệu tạo qua API nghiệp vụ: tổng chéo nguồn và tỷ lệ của tổng khớp SQL trực tiếp, phân quyền & nhạy cảm & chính sách theo tenant, từ chối cấu hình sai/chèn mã, sổ công thức có phiên bản và cách ly tenant), Vitest `studio.test.ts`, E2E `studio.e2e.cjs` (quản trị khám phá 121.500.000 / 100.000.000 = 121,5 %, tạo công thức v1→v2, PM chỉ thấy dự án mình và bị từ chối công nợ/đơn giá, kỹ sư không vào được Studio, điện thoại không tràn ngang).

## 6. Phase 2 – Report Builder (đã xong)

**Cơ sở dữ liệu (V020):** `rpt.Report` thêm `ReportKind` (SOURCE = báo cáo theo nguồn có sẵn, STUDIO = báo cáo nhiều phần), `DefinitionJson`, `CurrentVersion`; ràng buộc CHECK: SOURCE bắt buộc nguồn + truy vấn, STUDIO bắt buộc định nghĩa và không gắn nguồn. Bảng mới `rpt.ReportVersion` (Report, Version duy nhất, tên, định nghĩa, lý do thay đổi, người tạo). Báo cáo theo nguồn và API `/api/reports` không thay đổi và không thấy báo cáo STUDIO.

**Định nghĩa báo cáo** (chỉ chứa mã, công thức, bộ lọc – **không bao giờ chứa SQL**):
- **Phần** (≤ 20): KPI (1–6 chỉ tiêu), Bảng (chiều + chỉ tiêu, sắp xếp, số dòng tối đa, dòng tổng), Ma trận (chiều dòng ≤ 4, một chiều cột ≤ 40 giá trị, 1–4 chỉ tiêu, tổng dòng/cột/tổng cộng do máy chủ tính), Biểu đồ (BAR/LINE/AREA/PIE/DONUT, một chiều, các chỉ tiêu cùng đơn vị – không có biểu đồ hai trục; tròn chỉ một chỉ tiêu), Văn bản (≤ 4000 ký tự, hiển thị dạng văn bản thuần, không HTML). Độ rộng toàn hàng/nửa hàng.
- **Trường tính** (≤ 10): công thức cùng ngôn ngữ AST của Phase 1, chỉ tham chiếu chỉ tiêu có trong mô hình hoặc trường tính khai báo trước; mã không trùng chỉ tiêu; được thêm tạm thời vào mô hình cho lần chạy, không ghi vào sổ chỉ tiêu.
- **Bộ lọc ba cấp:** điều kiện chung của báo cáo, **tham số** (≤ 8; người tạo chốt chiều + phép so sánh, người xem chỉ nhập giá trị; phép theo khoảng thời gian chỉ cho chiều thời gian; tham số bắt buộc thiếu giá trị → 400; tham số lạ → 400), điều kiện riêng của từng phần.

**Thực thi:** mỗi phần chạy qua Semantic Query Engine với **quyền của người xem tại thời điểm chạy** (quyền nguồn, phạm vi dự án, trường nhạy cảm, nhật ký `rpt.QueryLog`). Phần người xem không đủ quyền trả về *Không có quyền* và không có số liệu; các phần còn lại vẫn hiển thị. Ma trận chạy ba truy vấn (chi tiết; theo dòng + tổng cộng; theo cột) → mọi số tổng đến từ máy chủ, không cộng ở trình duyệt.

**Lưu & phiên bản:** lưu/xem trước kiểm tra cấu trúc và quyền của người lưu (không cho lưu phần dùng nguồn/trường mình không được xem). Mỗi lần lưu → phiên bản mới bất biến kèm lý do; rowversion chống ghi đè (409); khôi phục phiên bản N tạo phiên bản mới. Chia sẻ dùng `rpt.Share` và quy tắc hiện có (chỉ chủ sở hữu chia sẻ/xóa; người được chia sẻ quyền xem không sửa được). Mọi thao tác ghi có audit trên `rpt.Report`.

**Màn hình:** `/studio/reports` (danh sách), `/studio/reports/new` và `/:id/edit` (trình dựng 4 vùng: thiết lập & tham số – dữ liệu (chỉ tiêu, trường tính, chiều) – các phần – thuộc tính phần, có Xem trước), `/studio/reports/:id` (xem, nhập tham số, lịch sử phiên bản, chia sẻ).

**Kiểm thử Phase 2:** `StudioReportTests` (2 kịch bản: KPI/bảng/ma trận/biểu đồ khớp chứng từ và khớp truy vấn trực tiếp, tham số lọc mọi phần; 8 định nghĩa sai bị từ chối, phiên bản 1→2→khôi phục 3, xung đột 409, PM được chia sẻ chỉ thấy dự án mình và phần công nợ bị từ chối, không sửa/xóa được), Vitest `studioReports.test.tsx` (tổng ma trận, phần bị từ chối không hiện số, văn bản không render HTML), E2E `studio-reports.e2e.cjs` (dựng → xem trước → lưu → xem → sửa v2 → khôi phục v3 → chia sẻ PM → kỹ sư bị chặn → điện thoại không tràn).

## 7. Phase 3 – Dashboard Builder (đã xong)

**Cơ sở dữ liệu (V021):** `rpt.Dashboard` thêm `DashboardKind` (SOURCE = bảng điều khiển theo nguồn có sẵn, STUDIO), `DefinitionJson`, `CurrentVersion` (CHECK: STUDIO bắt buộc định nghĩa, SOURCE không có). Bảng mới `rpt.DashboardVersion` và `rpt.DashboardRole` (dashboard × vai trò, duy nhất). API `/api/dashboards` cũ chỉ thấy loại SOURCE.

**Định nghĩa** (chỉ mã – không SQL): ≤ 16 widget (KPI, Cột, Đường, Vùng, Tròn, Vành khuyên, Bảng; độ rộng 3/4/6/8/12 trên lưới 12 cột), ≤ 6 bộ lọc chung (dùng chung mô hình tham số của Phase 2; mỗi bộ lọc phải áp dụng được cho ít nhất một widget), điều kiện cố định, trường tính.
- **Lọc chéo:** widget một chiều (không phải KPI) có thể lọc các widget khác bằng giá trị người xem chọn (≤ 6 lựa chọn cùng lúc). Giá trị chọn được máy chủ chuyển thành điều kiện: thời gian → khoảng `[đầu kỳ, đầu kỳ sau)`, trống → `IS_NULL`, còn lại → `EQ` (≤ 200 ký tự).
- **Đi sâu:** tối đa 3 mức; thời gian → thời gian phải mịn hơn (năm → quý → tháng…); chiều khác không lặp lại. Giá trị đã đi qua trở thành điều kiện của mức sau.
- **Drill-through:** mở báo cáo Studio với tham số Bằng/Thuộc trên đúng chiều widget đang hiển thị; liên kết chỉ trả về khi người xem được xem báo cáo đó.
- **Minh bạch:** bộ lọc chung hoặc lọc chéo không áp dụng được cho chỉ tiêu của một widget không bị bỏ qua lặng lẽ – widget ghi rõ *“Lọc chéo theo … không áp dụng cho chỉ số của widget này”*.

**Thực thi:** mỗi widget chạy qua Semantic Query Engine (gốc `WIDGET` trong `rpt.QueryLog`) bằng **quyền của người xem tại thời điểm chạy**; widget không đủ quyền → *Không có quyền*; trạng thái chạy (bộ lọc, lựa chọn, đường đi sâu) được kiểm tra lại toàn bộ ở máy chủ (sai → 400).

**Vai trò & mẫu:** chủ sở hữu gán dashboard cho vai trò → thêm chia sẻ quyền xem cho vai trò đó (không gỡ được chia sẻ khi vai trò còn được gán); người thuộc vai trò thấy mục *Dành cho vai trò của bạn*. Tạo từ mẫu bỏ các widget người tạo không có quyền và liệt kê rõ tên.

**Lưu & phiên bản:** như Phase 2 – phiên bản bất biến kèm lý do, rowversion (409), khôi phục tạo phiên bản mới, chỉ chủ sở hữu chia sẻ/gán vai trò/xóa, audit mọi thao tác ghi trên `rpt.Dashboard`.

**Màn hình:** `/studio/dashboards` (danh sách, *Tạo từ mẫu*, *Dành cho vai trò của bạn*), `/studio/dashboards/new` và `/:id/edit` (thiết lập & bộ lọc chung – dữ liệu – lưới widget – thuộc tính widget, tương tác: lọc chéo, mức đi sâu, báo cáo chi tiết; Xem trước), `/studio/dashboards/:id` (bộ lọc chung, chip lọc chéo, đường đi sâu *Lên một mức*, lịch sử, chia sẻ, vai trò).

**Kiểm thử Phase 3:** `StudioDashboardTests` (2 kịch bản: bộ lọc chung/lọc chéo/đi sâu khớp chứng từ và truy vấn trực tiếp, tháng cộng bằng năm, ghi chú khi bộ lọc không áp dụng, trạng thái sai → 400; 8 định nghĩa sai bị từ chối, phiên bản 1→2→khôi phục 3, 409, drill-through theo quyền người xem, gán vai trò cho PM – PM chạy bằng quyền mình, công nợ bị từ chối, không sửa/xóa; mẫu bỏ widget không có quyền), Vitest `studioDashboards.test.tsx`, E2E `studio-dashboards.e2e.cjs` (dựng → xem trước → lưu → đi sâu dự án → mã chi phí → lọc chéo → bỏ lọc → lên một mức → tạo từ mẫu → gán vai trò PM → kỹ sư bị chặn → điện thoại không tràn).

## 8. Phase 4 – AI Report/Dashboard Generator (đã xong)

**Nguyên tắc:** AI **chỉ đề xuất cấu hình** (mã chỉ tiêu, mã chiều, bộ lọc, bố cục). AI không truy cập dữ liệu, không viết SQL, không lưu gì. Báo cáo/dashboard chỉ được tạo khi người dùng bấm *Lưu* qua API trình dựng thông thường.

**Luồng (`POST /api/studio/ai/generate`):**
1. Kiểm tra quyền `ai.assistant.use` + quyền dựng (`rpt.report.manage` cho báo cáo, `rpt.dashboard.manage` cho dashboard); yêu cầu ≤ 2000 ký tự. Chế độ REFINE: cấu hình hiện tại của trình dựng phải tự hợp lệ với quyền người dùng trước khi gửi đi.
2. Ngữ cảnh gửi mô hình = **phần mô hình ngữ nghĩa người dùng được xem** (mã, tên, đơn vị, chiều phân tích được, mô tả) – không có dữ liệu, không có tên view/SQL, không có tenant khác. Mô hình chỉ trả lời qua một công cụ `propose_definition`.
3. Ngân sách AI tháng được kiểm tra trước mỗi lượt gọi; mức dùng ghi `ai.UsageLog`.
4. Máy chủ chuẩn hóa và **kiểm tra cấu hình bằng quyền người dùng** (cùng bộ kiểm tra của trình dựng). Sai → gửi lý do lại cho mô hình **một lượt sửa**; vẫn sai → `INVALID`, không có bản nháp. Drill-through do AI đặt bị gỡ (AI không thấy mã báo cáo).
5. **Kiểm tra lời AI tự nói:** mỗi ánh xạ “cụm từ → mã” được đối chiếu với mô hình (mã không tồn tại → cảnh báo, độ chắc chắn trung bình/thấp → cảnh báo); cụm từ không có dữ liệu (`unmapped`) → cảnh báo rõ, không thay bằng chỉ tiêu gần giống; chỉ tiêu AI tự thêm không nêu trong yêu cầu → cảnh báo; câu giải thích có con số không có trong yêu cầu/cấu hình bị **bỏ** kèm cảnh báo (AI không biết số liệu).
6. **Nguồn số liệu** (nguồn, trường, phép gộp, công thức, phiên bản) do máy chủ dựng từ mô hình, không do AI viết. REFINE: danh sách thay đổi (thêm/sửa/bỏ phần, đổi tham số/bộ lọc/trường tính) do máy chủ so sánh.
7. **Xem trước** chạy bằng quyền người dùng (nhật ký `rpt.QueryLog` gốc `AI`); số liệu chỉ đến từ đây.
8. Mọi yêu cầu (kể cả thất bại: NO_PROVIDER, BUDGET, REFUSED, ERROR, INVALID) ghi `rpt.AiGeneration`; `GET /api/studio/ai/history` trả lịch sử của chính người dùng.

**Màn hình:** nút *Tạo bằng AI* trên danh sách và trong trình dựng báo cáo/dashboard → hộp thoại: yêu cầu, tùy chọn *Sửa trên … đang dựng*, kết quả (cảnh báo cần kiểm tra, nội dung/thay đổi, “AI hiểu yêu cầu như sau” kèm độ chắc chắn, phần không có dữ liệu, giả định, mô tả của AI, nguồn số liệu), *Áp dụng vào trình dựng* (đưa cấu hình + số liệu xem trước vào trình dựng; tên trống được điền bằng tiêu đề đề xuất). Yêu cầu gần đây hiển thị để dùng lại.

**Kiểm thử Phase 4:** `StudioAiTests` (2 kịch bản với nhà cung cấp giả lập: ngữ cảnh chỉ có mã người dùng được xem, không SQL/số liệu; lượt sửa sau khi bị từ chối; cảnh báo mã lạ/độ chắc chắn/không có dữ liệu/câu có số bịa; nguồn số liệu; xem trước 66M/80M khớp chứng từ; không lưu báo cáo; nhật ký `AI`; REFINE kèm danh sách thay đổi; hai câu trả lời sai → INVALID; PM không thấy công nợ trong ngữ cảnh, đề xuất công nợ bị từ chối, xem trước chỉ dự án của PM, drill-through bị gỡ; kỹ sư 403; lịch sử theo người dùng; hết ngân sách → dừng trước khi gọi mô hình), Vitest `studioAi.test.tsx`, E2E `studio-ai.e2e.cjs` (mô hình giả lập cục bộ: admin tạo → áp dụng → sửa tăng dần → lưu; PM tạo dashboard, đề xuất công nợ bị từ chối và sửa lại; kỹ sư 403; điện thoại không tràn).

## 9. Phase 5 – Excel & Image Template Intelligence (đã xong)

**Nguyên tắc:** mẫu chỉ cung cấp **bố cục và nhãn**. Số trong mẫu (ô Excel, số trong ảnh) **không bao giờ được dùng**; mọi số liệu đến từ xem trước của máy chủ theo quyền người tải lên. Không có báo cáo nào được tạo cho đến khi người dùng lưu trong trình dựng.

**Luồng (`POST /api/studio/templates`, multipart):**
1. Quyền `rpt.report.manage`; ảnh cần thêm `ai.assistant.use`. Chỉ nhận `.xlsx` (≤ 10 MB) hoặc `.png/.jpg/.webp` (≤ 5 MB); `.xlsm/.xlsb/.xltm/.xls` bị từ chối; nội dung phải khớp phần mở rộng (chữ ký file).
2. **Excel** (`ExcelTemplateReader`, Open XML SDK): trước khi mở gói, kiểm tra zip – có `vbaProject.bin`/ActiveX hoặc content type macro → từ chối; > 2000 thành phần hoặc > 100 MB giải nén → từ chối. Đọc ô (chữ, số hay không, **văn bản công thức – không tính lại, không chạy**), ô gộp, biểu đồ (loại, tiêu đề, tên chuỗi, cột danh mục); bỏ sheet ẩn, liên kết ngoài; giới hạn 10 sheet × 300 dòng × 60 cột.
3. **Ảnh**: mô hình AI của doanh nghiệp mô tả bố cục qua công cụ `describe_layout` (chỉ nhãn bảng/cột/KPI/biểu đồ; lời nhắc yêu cầu không chép số liệu, tên người); kiểm tra ngân sách trước khi gọi, mức dùng `ai.UsageLog`. Chưa cấu hình AI/hết ngân sách/lỗi → mẫu `FAILED` kèm lý do (mẫu Excel vẫn dùng được không cần AI).
4. **Bố cục** (`TemplateLayoutBuilder`): ô chữ đứng riêng = tiêu đề; ≥ 2 dòng “nhãn | giá trị” liền nhau = khối KPI; dòng ≥ 2 ô chữ = tiêu đề bảng (tiêu đề hai tầng ghép “Nhóm – Cột” theo ô gộp); dòng tổng (Tổng/Cộng/Total) được nhận diện; biểu đồ gắn với cột danh mục của bảng.
5. **Ánh xạ** (`TemplateMapper`, tất định, không AI): so tên không dấu với tên/mã chỉ tiêu **người dùng được xem** và chiều phân tích (kèm từ đồng nghĩa ngành xây dựng; Tháng/Quý/Năm/Ngày → chiều thời gian). Độ chắc chắn HIGH (trùng tên) / MEDIUM (chứa cụm từ) / LOW (nhiều từ chung, hoặc nhiều khả năng ngang nhau); cột STT/Ghi chú/ĐVT… bỏ qua; không khớp → NONE (không đoán). Người dùng đổi ánh xạ từng cột (`POST /{id}/draft`); mã chỉ tiêu ngoài quyền hoặc không tồn tại → 400.
6. **Công thức** (`TemplateFormula`): chỉ chuyển công thức **cùng dòng** gồm tham chiếu cột đã ánh xạ, số (có %), `+ − * /`, ngoặc, `SUM` trên vùng cùng dòng → trường tính `CT_<khối>_<cột>` (đơn vị % theo tiêu đề, tiền nếu chỉ cộng/trừ chỉ tiêu tiền). Tham chiếu dòng/sheet/file khác, hàm khác (IF, VLOOKUP…) → không chuyển, cảnh báo nêu lý do.
7. **Bản nháp:** mỗi khối thành một phần (KPI / Bảng có dòng tổng / Biểu đồ một đơn vị trục), từng phần được kiểm tra bằng bộ kiểm tra của trình dựng với quyền người dùng – phần lỗi bị bỏ kèm lý do. Cảnh báo: cột chưa có dữ liệu, ánh xạ độ chắc chắn trung bình/thấp, công thức không chuyển được. Nguồn số liệu do máy chủ dựng. Xem trước chạy theo quyền người dùng (nhật ký `REPORT`).
8. File mẫu lưu trong kho tệp (SHA-256, kích thước) để Phase 6 xuất theo mẫu; mẫu chỉ người tải lên thấy (người khác, kể cả quản trị → 404); tải lên/xóa được ghi nhật ký kiểm toán.

**Màn hình `/studio/templates`:** tải mẫu (kiểm tra macro/định dạng/quyền ngay trên trình duyệt), *Mẫu của tôi*, từng khối kèm bảng ánh xạ (ô, tiêu đề trong mẫu, công thức, *Dữ liệu tương ứng* chọn lại được, độ chắc chắn, ghi chú/khả năng khác), *Tạo lại bản nháp*, cảnh báo, nguồn số liệu, xem trước, *Mở trong trình dựng* (đưa bản nháp qua trạng thái điều hướng – không lưu) → kiểm tra → *Lưu báo cáo*.

**Kiểm thử Phase 5:** `StudioTemplateTests` (workbook thật dựng bằng Open XML SDK: KPI, tiêu đề hai tầng, công thức → trường tính, dòng tổng, biểu đồ; số trong mẫu không xuất hiện trong kết quả; xem trước PM 66M/80M khớp chứng từ, không có dự án ngoài phạm vi; đổi ánh xạ → công thức phụ thuộc báo lỗi; mã ngoài quyền/cột lạ/loại lạ → 400; mẫu riêng người tải; không tạo báo cáo cho đến khi lưu qua API trình dựng; macro trong gói .xlsx, .xlsm, .xls, file giả → 400; workbook không có khối → FAILED; kỹ sư 403; ảnh: phần ảnh gửi tới nhà cung cấp, công nợ không phải của PM → không ánh xạ, chiều thời gian theo tháng, không có nhà cung cấp AI → FAILED), `TemplateIntelligenceTests` (chuyển/từ chối công thức, bố cục, chuẩn hóa tiêu đề, kiểm tra gói), Vitest `studioTemplates.test.tsx`, E2E `studio-templates.e2e.cjs` (file .xlsx do script tạo với số sai cố ý; PM: ánh xạ, cảnh báo, xem trước 121 500 000 / 100 000 000, đổi ánh xạ, mở trình dựng, lưu; gói macro bị API từ chối; ảnh qua mô hình giả lập; kỹ sư 403; điện thoại không tràn).

## 10. Phase 6 – Lập lịch, phân phối & Export Engine (đã xong)

**Nguyên tắc:** mỗi tệp được lập **cho đúng một người** và **bằng quyền của chính người đó tại lúc lập** (không phải quyền người tạo lịch, không phải quyền quản trị). Không ai nhận số liệu vượt quyền; không có quyền → không có tệp, chủ lịch được báo rõ ai không nhận và vì sao. Tệp chỉ người nhận tải được.

**Xuất tệp (`POST /api/studio/reports/{id}/exports`):** quyền `rpt.report.view` hoặc `rpt.report.manage`, báo cáo phải thấy được (chủ sở hữu/chia sẻ); tham số được kiểm tra như khi chạy; tối đa 5 tệp đang chờ mỗi người; định dạng:
- **Excel (.xlsx)** – ClosedXML: dòng thông tin (báo cáo, phiên bản, người lập, thời điểm giờ VN, tham số), mỗi phần một bảng (số giữ dạng số, định dạng tiền/%), ma trận trải phẳng, KPI “Chỉ tiêu | Giá trị”, trang *Định nghĩa chỉ tiêu* (nguồn số liệu).
- **PDF** – PdfPig + phông DejaVu nhúng (tiếng Việt): A4 ngang, bảng lặp tiêu đề khi sang trang, “Trang i/n”, phụ lục định nghĩa chỉ tiêu; biểu đồ xuất thành bảng số liệu.
- **CSV (UTF-8 có BOM)** – số thô dạng bất biến; ô bắt đầu bằng `= + - @ tab CR` được vô hiệu hóa (chống CSV injection).
- **Excel theo mẫu** – mẫu Excel **của chính người yêu cầu** (Phase 5, đã phân tích): `ExcelTemplateFiller` (Open XML SDK) mở lại file mẫu, điền theo khối (khối của mẫu ↔ phần cùng mã của báo cáo dựng từ mẫu): KPI ghi giá trị; bảng chèn dòng tại vùng dữ liệu và dời công thức, ô gộp, định dạng có điều kiện, xác thực dữ liệu, tên vùng, vùng biểu đồ, neo hình; cột STT đánh lại; cột công thức chưa ánh xạ giữ công thức dời dòng; dòng mẫu thừa bị xóa; xóa giá trị đệm công thức/biểu đồ và bật tính lại khi mở. **Số trong mẫu không bao giờ còn lại**; phần không có quyền/không có dữ liệu để trống và ghi chú. Không chạy macro, không tính công thức trên máy chủ.

Phần không đủ quyền trong tệp → để trống kèm ghi chú “không có quyền xem”; mọi phần dữ liệu đều bị chặn → tệp `DENIED`, không lập tệp rỗng giả.

**Lịch gửi (`/api/studio/schedules`, cần `rpt.report.manage`, chỉ chủ lịch thấy/sửa):** tần suất hằng ngày / hằng tuần (thứ) / hằng tháng (ngày 1–28) theo giờ Việt Nam; người nhận là người dùng nội bộ, đang hoạt động, thuộc công ty và **đã thấy báo cáo** (kiểm tra khi lưu – 400 kèm tên người không hợp lệ); e-mail (tùy chọn) **chỉ chứa liên kết, không chứa số liệu**; rowversion (409); xóa mềm; *Gửi ngay* (từ chối nếu lượt trước chưa xong).

**Chạy nền (`ReportDistributionWorker`, mỗi ≤ 30 giây):**
1. Lịch đến hạn được đẩy lần chạy tới bằng cập nhật lạc quan (nhiều máy chủ không chạy trùng); chủ lịch không còn hợp lệ → lịch tự tạm dừng. Một giao dịch tạo lượt gửi + một `ExportJob` cho mỗi người nhận.
2. Lấy việc bằng `READPAST/UPDLOCK` (việc kẹt > 30 phút được trả lại hàng đợi). Mỗi việc chạy trong phạm vi DI riêng **với danh tính người nhận** (`SystemActor.ActAsRecipient`): kiểm tra lại tài khoản, quyền, báo cáo còn được chia sẻ → không đạt: `DENIED` kèm lý do. Truy vấn qua engine báo cáo (`EXECUTE AS conbase_report_reader`, tham số hóa, giới hạn dòng/thời gian), ghi `rpt.QueryLog`.
3. Tệp lưu trong kho tệp (hết hạn sau `Studio:ExportRetentionDays`, mặc định 30 ngày), audit `EXPORT`, thông báo trong ứng dụng cho người nhận, e-mail liên kết nếu bật (`Studio:AppUrl`).
4. Đóng lượt gửi: `DONE` (tất cả nhận) / `PARTIAL` / `FAILED` (không ai nhận); chủ lịch được thông báo tên người không nhận.

**Màn hình:** nút *Xuất tệp* (chọn định dạng/mẫu, theo dõi trạng thái, *Tải tệp*) và *Lập lịch gửi* trên trang báo cáo; `/studio/schedules` (danh sách, tạo/sửa với tìm người nhận, *Gửi ngay*, *Lịch sử gửi* từng người nhận/không nhận và lý do, xóa); `/studio/exports` *Tệp xuất của tôi* (tự xuất và nhận theo lịch, trạng thái, hạn tải). Thông báo mở thẳng tệp/lịch tương ứng.

**Kiểm thử Phase 6:** `StudioDistributionTests` (cùng một lịch: tệp PM chỉ có dự án A 66M, tệp giám đốc có A+B 76M; người khác tải → 404; e-mail không chứa số; thông báo, audit, `QueryLog SCHEDULE`; gỡ chia sẻ → lượt sau `PARTIAL`, PM `DENIED`, chủ lịch được báo, lưu lịch với PM đó → 400; PDF/CSV/theo mẫu – giá trị ô mẫu kiểm tra từng ô, đệm công thức đã xóa; kiểm tra đầu vào 400, người xem 403, quản lý khác 404; hai worker chạy đồng thời → một lượt; tạm dừng, 409, xóa mềm, audit), `StudioExportTests` (lịch theo giờ VN, CSV an toàn, tên tệp, giá trị XLSX/CSV, PDF tiếng Việt 120 dòng có số trang, điền mẫu chèn dòng – dòng tổng/SUM/biểu đồ dời đúng, OpenXmlValidator 0 lỗi, phần bị chặn để trống), Vitest `studioDistribution.test.tsx`, E2E `studio-schedules.e2e.cjs` (worker thật: xuất Excel và tải; lập lịch từ báo cáo, *Gửi ngay*, 2 người nhận; tệp PM chỉ A 120 000 000, tệp giám đốc A+B 121 500 000, người khác 404; PM thấy tệp trong *Tệp xuất của tôi*; điện thoại không tràn).

## 11. Phase 7 – Phân tích nâng cao (đã xong)

Màn hình `/studio/insights` (*Phân tích nâng cao*), API `POST /api/studio/insights/analyze`, `GET /api/studio/insights/history`, widget `INSIGHT` trên dashboard, mẫu **CEO** và **CFO**. Mọi số đi qua Semantic Query Engine (chỉ số đã định nghĩa, tham số hóa, chỉ đọc, lọc tenant + quyền + phạm vi dữ liệu của **người đang xem**, giới hạn dòng, nhật ký `QueryLog INSIGHT`); không có SQL tự do, không ghi dữ liệu nghiệp vụ.

1. **Dự báo (Predictive):** chuỗi tháng của 1 chỉ số; tháng trống chỉ điền 0 với chỉ số cộng dồn (SUM/COUNT), các tháng trống đầu chuỗi bị bỏ kèm cảnh báo; cần ≥ 6 tháng, thiếu → `INSUFFICIENT`, **không hiển thị số dự báo**. Hồi quy tuyến tính, chỉ giữ xu hướng khi |t| ≥ 2 (nếu không dùng trung bình); khoảng 80%/95% theo phân phối Student; không âm với tiền/số lượng. Tháng hiện tại là *Chưa đủ tháng* (không vẽ như số thực tế). Mọi số dự báo được gắn nhãn “Dự báo – không phải số thực tế”.
2. **Bất thường (Anomaly):** z-score bền vững trên trung vị/MAD (|z| ≥ 3,5; MAD = 0 → lệch ≥ 30%); theo thời gian, giữa các đối tượng, hoặc **trong cùng nhóm** (vd. đơn giá mua bình quân của nhà cung cấp so với các nhà cung cấp khác **cùng vật tư** – nhóm < 3 giá trị bị bỏ qua có cảnh báo). Đơn giá dùng chỉ số công thức `AVG_PURCHASE_PRICE` nên không lộ trường `unitPrice` nhạy cảm.
3. **Biến động (Variance):** hai kỳ (yyyy-MM, 1–12 tháng/kỳ, mặc định hai kỳ đủ gần nhất), phân rã theo chiều, đóng góp % (chỉ chỉ số cộng dồn), đối tượng mới/mất, ngược chiều lớn nhất – trả lời “vì sao chi phí tăng?”.
4. **Liên phân hệ & khuyến nghị (Cross-module + AI Recommendations):** chỉ số từ ngân sách, chi phí, doanh thu, công nợ, hiện trường, tiến độ, an toàn theo dự án; chỉ số không có quyền → danh sách *Không có quyền*, không tính. Quy tắc xác định (vượt/sắp chạm ngân sách, chưa có ngân sách, biên âm, phải thu/phải trả quá hạn, vấn đề hiện trường quá hạn, chậm tiến độ, sự cố an toàn) sinh khuyến nghị **có căn cứ** (giá trị chỉ số) và liên kết phân hệ; hệ thống **không tự thực hiện** khuyến nghị.
5. **Diễn giải AI (tùy chọn, cần `ai.assistant.use`):** AI chỉ nhận các phát hiện/khuyến nghị đã tính (không SQL, không dữ liệu ngoài quyền) và trả về qua công cụ `write_insight`; mỗi ý phải trích mã căn cứ, số trong ý phải có trong căn cứ – ý không đạt bị bỏ và báo “Đã bỏ n ý”. Không có nhà cung cấp/hết hạn mức → phân tích vẫn đầy đủ, nêu lý do.
6. **Widget `INSIGHT` & CEO/CFO:** FORECAST (1 chỉ số), ANOMALY (1 chỉ số + 1 chiều, tùy chọn so sánh trong cùng nhóm), RECOMMENDATIONS (2–12 chỉ số); chạy với quyền người xem ở mỗi lần mở; bộ lọc thời gian của dashboard không áp dụng (ghi chú trên widget). Mẫu CEO: KPI, sức khỏe dự án, dự báo chi phí, bất thường chi phí theo tháng, chi phí theo dự án. Mẫu CFO: KPI dòng tiền, dự báo tiền thu/tiền chi, sức khỏe tài chính, giá mua bất thường theo nhà cung cấp cùng vật tư, công nợ.

**Kiểm thử Phase 7:** `StudioInsightMathTests` (hồi quy, khoảng tin cậy, bảng t, mô hình trung bình, ngoại lai, quy tắc, kiểm căn cứ AI), `StudioInsightTests` (dự báo 90/100/110M từ đơn mua thật, thiếu dữ liệu không ra số; bất thường theo tháng; biến động 87M → 96M với đóng góp; giá nhà cung cấp 150 000 so trung vị 101 000 trong cùng vật tư; PM chỉ thấy dự án của mình, chỉ số không quyền bị từ chối; AI chỉ viết lại dữ kiện – ý bịa số bị bỏ, không gửi dự án ngoài quyền hay SQL; `QueryLog INSIGHT`, `UsageLog STUDIO_INSIGHT`; mẫu CEO chạy theo quyền người xem; kiểm tra đầu vào 400, không quyền 403), Vitest `studioInsights.test.tsx`, E2E `studio-insights.e2e.cjs` (đơn mua có ngày đặt trong quá khứ qua API nghiệp vụ; dự báo 90 000 000 có nhãn dự báo; nhà cung cấp giá 150 000 +48,5%; liên phân hệ A 360 000 000 / B 45 000 000 kèm khuyến nghị có căn cứ; PM chỉ thấy A; mẫu CEO; điện thoại không tràn).

## Nguồn `TASK` – Công việc (V084)
`rpt.vw_ProjectTask` (một dòng = một công việc chưa xóa): mã, tên, dự án, trạng thái + nhóm, ưu tiên, người thực hiện, ngày bắt đầu/hạn/hoàn thành, % hoàn thành, giờ ước tính, cờ đang mở / quá hạn. Quyền `prj.task.view`; lọc tenant/công ty/dự án theo phạm vi như mọi nguồn. Dashboard công việc dựng trong Report Studio (không có màn hình báo cáo riêng).


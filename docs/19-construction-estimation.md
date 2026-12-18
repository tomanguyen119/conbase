# 19 – ConBase Construction Estimation: báo cáo hiện trạng & kiến trúc mở rộng

> Giai đoạn 1 (audit + thiết kế). **Chưa có thay đổi mã nguồn hay database.** Chờ duyệt trước khi lập trình giai đoạn 2.
> Phạm vi: lập, tính, phân tích, kiểm tra, quản lý và phê duyệt **dự toán**. Không mở rộng sang thi công (nhật ký, công trường, giao việc,
> chấm công, xuất nhập kho thực tế, tiến độ, nghiệm thu thực tế, quản lý thầu phụ khi thực hiện).

## 0. Nguyên tắc thiết kế

1. **Mở rộng, không viết lại.** `est.Boq` / `est.BoqItem` đang được ~10 bảng nghiệp vụ khác tham chiếu (hợp đồng, phát sinh, đề nghị mua, đơn hàng,
   gói thầu phụ, nghiệm thu, tiến độ, ánh xạ BOQ, ngân sách). Giữ nguyên khóa, cột và API hiện có; chỉ **thêm** cột / bảng.
2. **Không trùng lặp.** Đơn vị tính = `mat.Uom` / `mat.UomConversion`; vật tư mua hàng = `mat.Material` (tài nguyên dự toán chỉ *liên kết* tới);
   CBS = `est.CostCode`; WBS = `prj.WbsItem`; quy trình duyệt = `wf.*`; tệp đính kèm = `doc.*`; kịch bản giá thầu = `tnd.PricingScenario`;
   xuất Excel = ClosedXML (đã dùng); AI = AI Gateway / AI OS hiện có.
3. **Pháp lý là dữ liệu, không phải mã.** Không hard-code công thức, tỷ lệ hay mã định mức của bất kỳ văn bản nào. Mẫu tính, bộ định mức, bộ giá
   đều gắn với văn bản (số hiệu, hiệu lực, trạng thái) và do người có thẩm quyền nhập / duyệt.
4. **Ảnh chụp (snapshot) khi áp dụng.** Khi chọn định mức / bộ giá / mẫu tính cho một phiên bản dự toán, giá trị được **chép** vào phiên bản kèm nguồn.
   Thư viện thay đổi sau đó **không** tự cập nhật phiên bản đã có; muốn cập nhật phải bấm “Cập nhật từ thư viện” và xem trước chênh lệch.
5. **Tiền và khối lượng dùng `decimal`** (SQL `decimal(19,4)` tiền, `decimal(19,6)` khối lượng / hao phí, `decimal(9,4)` tỷ lệ), không dùng `float`.
   Làm tròn theo quy tắc của mẫu tính, áp dụng ở một chỗ duy nhất (Calculation Engine).
6. Mọi API kiểm tra quyền + phạm vi dự án phía máy chủ; tenant/công ty lấy từ danh tính; mọi ghi có transaction + audit log; không log dữ liệu nhạy cảm.

## 1. Hiện trạng (Current Architecture)

| Lớp | Thành phần | Ghi chú |
|---|---|---|
| API | `BoqsController` (`/api/boqs`), `EstimatesController` (`/api/estimates`), `BoqIntelligenceController` (`/api/boqs/{id}/analysis`, `/import/preview`, `/import`), `BoqMappingController` (`/api/projects/{id}/boq-mapping`, `/profitability`, `/change-orders`), `TenderIntelligenceController` (kịch bản giá) | Không có stored procedure trong toàn hệ thống (Dapper + SQL trong repository). |
| Ứng dụng | `Estimates/Estimates.cs` (`EstimateService` – BOQ, dòng, phiên bản, duyệt, khóa, CBS, dự toán), `Estimates/BoqMapping.cs`, `Tenders/BoqIntelligence.cs` (kiểm tra thiếu dữ liệu, gợi ý ĐVT/giá lịch sử, nhập tệp có xem trước), `Tenders/TenderIntelligence.cs` (`TenderPricingService`, `Pricing.Compute`) | |
| Hạ tầng | `EstimateRepository`, `BoqMappingRepository`, `TenderIntelRepository`, đọc `est.*` ở 20+ repository khác | |
| Giao diện | `pages/boqs/BoqListPage.tsx`, `BoqDetailPage.tsx` (bảng + hộp thoại sửa từng dòng, hộp thoại “Lập dự toán”), `pages/catalog/CostCodePage.tsx` (CBS), `modules/estimates/*` (thẻ BOQ trong dự án/gói thầu, ánh xạ, lợi nhuận), `modules/tenderintel/BoqIntelPanel.tsx` (kiểm tra + nhập tệp), tab *Kịch bản giá* của gói thầu | Menu: Thi công → “Dự toán thi công & BOQ”. |
| Quyền | `est.boq.view`, `est.boq.manage`, `est.estimate.manage`, `est.estimate.approve`; `tnd.pricing.*` | |

## 2. Hiện trạng database (Current Database Schema)

| Bảng | Nội dung chính |
|---|---|
| `est.Boq` | BoqNo, BoqName, BoqType (TENDER / CONTRACT / BASELINE / VARIATION / CONSTRUCTION), ProjectId **hoặc** TenderPackageId, SourceBoqId, VersionNo, CurrencyId, TotalAmount, IsLocked, Status (DRAFT / APPROVED / LOCKED / SUPERSEDED) |
| `est.BoqItem` | Cây (ParentItemId), ItemNo, ItemType (SECTION / WORK / MATERIAL / LABOR / EQUIPMENT / PROVISIONAL), Description, Specification, UomId, Quantity `decimal(19,6)`, UnitPrice `decimal(19,4)`, Amount (cột tính PERSISTED), MaterialId, WbsItemId, CostCodeId, SourceItemId, SortOrder |
| `est.Estimate` | EstimateNo, EstimateType (TENDER / BUDGET / REVISED), BoqId, VersionNo, DirectCost, OverheadPct, ProfitPct, VatPct, TotalAmount, WorkflowInstanceId, Status (DRAFT / PENDING_APPROVAL / APPROVED / REJECTED / SUPERSEDED) |
| `est.EstimateLine` | EstimateId, BoqItemId, CostElement, MaterialId, CostCodeId, UomId, NormQuantity, Quantity, UnitCost, Amount (tính) – **thiết kế sẵn cho phân tích hao phí nhưng chưa có mã nào ghi vào** |
| `est.CostCode` | CBS phân cấp (V061: trực tiếp/gián tiếp, cố định/biến đổi, ĐVT, quy tắc phân bổ) |
| `est.BoqMapping` / `Line` | Liên kết BOQ thương mại ↔ BOQ thi công / WBS (V066) |
| `tnd.PricingScenario` / `Line` | Kịch bản giá dự thầu theo nhóm chi phí (V013) |
| `mat.Material`, `mat.Uom`, `mat.UomConversion`, `mat.PriceHistory` | Danh mục vật tư mua hàng; lịch sử giá vật tư (QUOTATION / PURCHASE_ORDER / MANUAL / MARKET) – không có địa phương, văn bản, VAT, kỳ áp dụng; không có giá nhân công / ca máy |

## 3. Tính năng đang có (Existing Features)

| Nhóm | Đã có | Đánh giá |
|---|---|---|
| BOQ | Tạo BOQ cho dự án / gói thầu, cây hạng mục, thêm/sửa/xóa dòng (kiểm tra ĐVT, vật tư, mã chi phí, WBS), tổng tự tính | Dùng được; nhập từng dòng qua hộp thoại |
| Nhập tệp | Excel/CSV có xem trước, gợi ý ĐVT, không tự bịa đơn giá, tối đa 5.000 dòng | Tốt về an toàn dữ liệu; chậm với tệp lớn (xem §4) |
| Phiên bản | Tạo phiên bản mới (chép cây, bản cũ SUPERSEDED), duyệt (khác người lập), khóa | Chưa có so sánh phiên bản |
| Dự toán | `est.Estimate` = BOQ × (chi phí chung, lợi nhuận, VAT) – một công thức cố định; duyệt / từ chối | Rất sơ khai |
| CBS | Cây mã chi phí, bộ mặc định 11 nhóm, ngừng dùng theo nhánh | Tốt, dùng lại |
| Kiểm tra BOQ (AI) | Dòng thiếu ĐVT/giá/mã, gợi ý ĐVT, so giá lịch sử (cảnh báo lệch > 25%, cần ≥ 3 mẫu) | Tốt, mở rộng thành AI QS |
| Ánh xạ / lợi nhuận | BOQ thương mại ↔ thi công/WBS, lợi nhuận theo WBS/dòng/hợp đồng, Change Order | Tốt, giữ nguyên |
| Giá thầu | Kịch bản (cạnh tranh / mục tiêu / an toàn / rủi ro), tính giá chào theo nhóm chi phí + % | Chưa có giá sàn nội bộ / cảnh báo |
| Ngân sách | Lập ngân sách từ dự toán đã duyệt (V064) | Đang đọc `est.EstimateLine` (luôn rỗng) → rơi về dòng BOQ |

## 4. Lỗi, rủi ro kỹ thuật phát hiện (Technical Risks)

| # | Mức | Phát hiện | Hệ quả |
|---|---|---|---|
| R1 | Cao | Dự toán (`est.Estimate`) được lập trên **BOQ còn nháp** (chỉ chặn SUPERSEDED). `DirectCost` chép một lần từ `Boq.TotalAmount`; sửa BOQ sau đó **không** cập nhật dự toán. | Dự toán đã duyệt có thể lệch BOQ mà không có cảnh báo. Sẽ sửa ở giai đoạn 2 (chỉ lập trên phiên bản đã chốt hoặc tính lại + cảnh báo “dự toán cũ hơn BOQ”). |
| R2 | Cao | Công thức tổng hợp cứng `(D + D×CPC + (D+CPC)×LN) × (1+VAT)`, làm tròn cố định 4 chữ số, không lưu căn cứ / mẫu tính. | Không đáp ứng các loại hồ sơ khác nhau; không tái lập được kết quả khi quy định đổi. |
| R3 | Cao | Không có định mức, thành phần hao phí, bộ giá nhân công / ca máy; `est.EstimateLine` không có mã ghi. | Không phân tích được đơn giá, không tổng hợp vật tư / nhân công / máy. Ngân sách và “vật tư kế hoạch vs xuất kho” (Cost Intelligence) không có dữ liệu định mức thật. |
| R4 | Trung bình | `GET /api/boqs/{id}` và **mọi** thao tác sửa dòng trả về toàn bộ BOQ; giao diện vẽ mọi dòng (không ảo hóa). | BOQ 10.000–50.000 dòng sẽ chậm / treo trình duyệt. |
| R5 | Trung bình | Nhập tệp kiểm tra trùng số hiệu + ĐVT + vật tư **từng dòng** (≈ 4–6 truy vấn/dòng → ~25.000 truy vấn cho 5.000 dòng) trong một transaction dài. | Chậm, giữ khóa lâu. Giai đoạn 2 chuyển sang kiểm tra theo lô + ghi theo lô. |
| R6 | Trung bình | `est.Estimate.WorkflowInstanceId` có nhưng duyệt trực tiếp; trạng thái `PENDING_APPROVAL` không dùng. | Không có luồng Review; không thống nhất với BOQ_MAPPING (đã dùng `wf`). |
| R7 | Trung bình | Không lưu diễn giải khối lượng (công thức, kích thước, vị trí, bản vẽ) – chỉ lưu Quantity cuối. | Không kiểm tra / thẩm định được khối lượng. |
| R8 | Thấp | `est.Estimate.EstimateType` (3 loại) không khớp 7 loại hồ sơ yêu cầu; BoqType và EstimateType chồng nghĩa. | Cần chuẩn hóa khái niệm (xem §5.1). |
| R9 | Thông tin | Không xác minh được hiệu lực các văn bản nêu trong yêu cầu (TT 36/37/38/2026/TT-BXD) từ môi trường này (trang tra cứu chặn truy cập tự động). | Hệ thống **không** nạp sẵn nội dung văn bản; người dùng nhập văn bản + kiểm tra hiệu lực trước khi dùng (§5.4). |

## 5. Kiến trúc đề xuất (Proposed Architecture)

### 5.1 Mô hình khái niệm

```
Hồ sơ dự toán (est.EstimateFile)            – 1 dự án / gói thầu có nhiều hồ sơ, mỗi hồ sơ một loại
 └─ Phương án (Variant: A, B, C…)           – so sánh phương án trong cùng hồ sơ
     └─ Phiên bản (est.Boq, VersionNo)       – DÙNG LẠI bảng BOQ hiện có làm “bảng dự toán” của phiên bản
         ├─ Dòng công tác (est.BoqItem)      – thêm: mã hiệu định mức, nguồn KL, hệ số, đơn giá phân tích
         │   ├─ Diễn giải KL (est.TakeoffLine)         – công thức + tham số + vị trí + bản vẽ
         │   └─ Thành phần hao phí (est.BoqItemResource) – snapshot từ định mức + giá áp dụng + nguồn
         └─ Lần tính (est.Estimate)          – DÙNG LẠI: kết quả Calculation Engine của phiên bản
             ├─ Bảng tổng hợp kinh phí (est.EstimateCostLine) – snapshot mẫu tính + giá trị từng khoản
             └─ Tổng hợp hao phí (est.EstimateLine) – DÙNG LẠI bảng có sẵn: tài nguyên × khối lượng
Thư viện: văn bản pháp lý · tài nguyên · bộ định mức (Nhà nước / địa phương / doanh nghiệp / dự án) · bộ giá · mẫu tính
```

Ánh xạ loại hồ sơ ↔ loại BOQ hiện có (không đổi dữ liệu cũ):

| Loại hồ sơ | `EstimateFile.FileType` | `Boq.BoqType` | Ghi chú |
|---|---|---|---|
| Dự toán thiết kế | DESIGN | DESIGN (mới) | |
| Tổng mức đầu tư | INVESTMENT | INVESTMENT (mới) | **Tắt mặc định** – bật nếu doanh nghiệp làm tư vấn/chủ đầu tư |
| Dự toán dự thầu | TENDER | TENDER | Gắn gói thầu |
| Dự toán hợp đồng | CONTRACT | CONTRACT | |
| Dự toán thi công nội bộ | INTERNAL | CONSTRUCTION | Kế thừa (chép) từ hợp đồng, không ghi đè |
| Dự toán điều chỉnh | ADJUSTMENT | VARIATION | |
| Dự toán quyết toán | SETTLEMENT | SETTLEMENT (mới) | Chỉ khối lượng/đơn giá quyết toán, **không** gắn nghiệm thu thực tế |

BOQ cũ (không có hồ sơ) vẫn hoạt động; giai đoạn 2 có lệnh **tùy chọn** “gom vào hồ sơ” (tạo `EstimateFile` cho chuỗi phiên bản cũ theo `BoqNo`, không sửa dòng).
`est.EstimateTypeConfig` cấu hình theo từng loại: cột hiển thị, bắt buộc định mức hay không, mẫu tính mặc định, bộ báo cáo, có / không có VAT –
để mỗi loại có biểu mẫu riêng, không ép chung.

### 5.2 Các engine (thuần C#, không phụ thuộc DB, kiểm thử đơn vị đầy đủ)

| Engine | Trách nhiệm |
|---|---|
| `FormulaEvaluator` | Bộ phân tích biểu thức an toàn (không `eval`): số, `+ - * / ^ ()`, biến `D1 D2 D3 N` và mã khoản (`VL`, `NC`, `M`, `T`…), hàm `ROUND MIN MAX IF ABS`. Cùng đặc tả cho TypeScript (xem trước tức thì), máy chủ là nguồn đúng. Giới hạn độ dài / độ sâu, phát hiện vòng lặp tham chiếu. |
| `TakeoffCalculator` | Diễn giải KL → khối lượng dòng (tổng các dòng diễn giải, dòng trừ âm), làm tròn theo cấu hình. |
| `UnitPriceAnalyzer` | Hao phí × đơn giá tài nguyên × hệ số (Kvl, Knc, Kmtc) → đơn giá VL / NC / M của dòng; nguồn giá theo thứ tự ưu tiên bộ giá của phiên bản. |
| `CostSummaryCalculator` | Chạy mẫu tính (danh sách khoản có công thức, tỷ lệ, quy tắc làm tròn, nhóm chi phí, thuế) trên tổng VL/NC/M → bảng tổng hợp kinh phí. |
| `ResourceAggregator` | Gom tài nguyên trùng mã, quy đổi ĐVT (`mat.UomConversion`), hao hụt theo cấu hình → tổng hợp vật liệu / nhân công / máy / nhiên liệu / vật tư phụ theo hạng mục và toàn công trình. |
| `EstimateComparer` | So sánh hai phiên bản / phương án / lần tính: khối lượng, đơn giá, định mức, công thức, tổng giá trị (khớp dòng theo `SourceItemId`, rồi mã hiệu + tên). |

Mỗi lần tính lưu: mẫu tính (phiên bản), bộ giá, quy tắc làm tròn, tổng kiểm (hash) dữ liệu đầu vào → **tái lập được** và so sánh trước/sau.

### 5.3 Thư viện định mức (4 nguồn)

- `est.NormSet`: SourceType `GOVERNMENT / LOCAL / ENTERPRISE / PROJECT`, mã bộ, tên, `LegalDocumentId`, phiên bản, hiệu lực từ–đến, địa bàn, `ParentSetId`
  (kế thừa), `ProjectId` (chỉ PROJECT), trạng thái `DRAFT / PUBLISHED / RETIRED`.
- `est.Norm` (mã hiệu, tên công tác, ĐVT, chương/mục, ghi chú kỹ thuật, `SourceNormId` khi kế thừa / điều chỉnh, khóa tìm kiếm không dấu) và
  `est.NormComponent` (`ResourceId`, loại VL / NC / M, hao phí `decimal(19,6)`, ĐVT).
- **Bộ GOVERNMENT / LOCAL đã phát hành là chỉ đọc** (kiểm tra ở service + trigger chặn UPDATE/DELETE khi bộ ở trạng thái PUBLISHED). Doanh nghiệp tạo bộ
  ENTERPRISE kế thừa → sửa hao phí trên bản kế thừa; lịch sử thay đổi qua audit + cột nguồn.
- Nhập Excel có xem trước + kiểm tra trùng / thiếu tài nguyên; **dữ liệu định mức do doanh nghiệp cung cấp** (tệp công bố chính thức hoặc tệp có bản quyền
  hợp lệ) – hệ thống không tự tải hay sinh định mức.
- Tra cứu: theo mã (tiền tố), theo tên (không dấu, nhiều từ), gần đúng (n-gram trong ứng dụng; có thể bật Full-Text Search của SQL Server sau). So sánh
  cùng mã giữa các nguồn.

### 5.4 Văn bản pháp lý

`est.LegalDocument`: số hiệu, tên, loại (Luật / Nghị định / Thông tư / Quyết định / Công bố địa phương), cơ quan ban hành, ngày ban hành, hiệu lực từ–đến,
trạng thái (`EFFECTIVE / PARTIALLY_AMENDED / EXPIRED / NOT_YET_EFFECTIVE`), văn bản sửa đổi / thay thế (`ReplacedById`), tệp (`doc.Document`),
người xác nhận hiệu lực + ngày xác nhận. Khi dùng bộ định mức / giá / mẫu tính gắn văn bản hết hiệu lực → cảnh báo (không chặn hồ sơ cũ).
**Các văn bản 2026 nêu trong yêu cầu phải được người có thẩm quyền nhập và xác nhận hiệu lực thực tế trước khi dùng (R9).**

### 5.5 Thư viện giá

- `est.Resource`: mã tài nguyên, tên, loại (VẬT LIỆU / NHÂN CÔNG / MÁY / NHIÊN LIỆU / VẬT TƯ PHỤ / KHÁC), ĐVT, `MaterialId` (liên kết danh mục vật tư mua
  hàng, tùy chọn), bậc thợ / nhóm, thông số máy, định mức nhiên liệu của ca máy (để tách nhiên liệu khi tổng hợp).
- `est.PriceSet`: loại nguồn `GOV_PUBLISHED / MARKET_SURVEY / SUPPLIER_QUOTE / ENTERPRISE_PLANNED / PROJECT_INTERNAL`, tỉnh / khu vực, kỳ áp dụng, văn bản
  nguồn, ngày công bố, trạng thái `DRAFT / PUBLISHED / ARCHIVED` (đã phát hành → chỉ đọc). Báo giá NCC có thể tạo bộ giá từ `mat.PriceHistory` (không chép trùng tay).
- `est.ResourcePrice`: bộ giá × tài nguyên → đơn giá trước thuế, VAT %, ghi chú. Duy nhất (bộ, tài nguyên).
- Phiên bản dự toán chọn **danh sách bộ giá theo thứ tự ưu tiên** (`est.BoqPriceSource`). Đổi bộ giá / cập nhật hàng loạt: **xem trước** chênh lệch từng dòng
  và tổng → xác nhận → ghi trong một transaction + audit.

### 5.6 Phân tích đơn giá

Chọn mã hiệu → chép thành phần hao phí vào `est.BoqItemResource` (nguồn: bộ định mức, mã, phiên bản) → giá lấy theo ưu tiên bộ giá (lưu `ResourcePriceId`
hoặc “nhập tay” kèm lý do) → Chi phí = Hao phí × Đơn giá × Hệ số. Cho phép: đổi bộ giá, hệ số, sửa hao phí (nếu loại hồ sơ cho phép, có lý do), thêm thành
phần riêng, **lưu thành định mức nội bộ** (tạo/ cập nhật bộ ENTERPRISE hoặc PROJECT ở trạng thái nháp), so sánh đơn giá giữa phương án. Mọi điều chỉnh có
`AdjustedBy/At/Reason` + audit.

### 5.7 Tổng hợp kinh phí (Calculation Template)

- `est.CalcTemplate` (tên, loại hồ sơ áp dụng, văn bản căn cứ, phiên bản, quy tắc làm tròn mặc định, cấu hình thuế, trạng thái; **đã dùng thì không sửa** –
  tạo phiên bản mới) + `est.CalcTemplateLine` (mã khoản, tên, nhóm chi phí, công thức, tỷ lệ tham số, làm tròn, hiển thị / ẩn, thứ tự).
- Hệ thống **không** cài sẵn tỷ lệ chi phí chung / thu nhập chịu thuế tính trước / dự phòng… Chỉ cung cấp **một mẫu khung** (các khoản VL, NC, M, T, C, TL,
  GTGT, Gdp… với tỷ lệ để trống) để QS điền theo văn bản đã xác nhận.
- Mẫu tính hiện tại (công thức cứng R2) được chuyển thành mẫu “Mặc định (tương thích)” để dự toán cũ tính lại ra đúng số cũ (kiểm thử hồi quy).

### 5.8 Dự toán thi công nội bộ & dự toán dự thầu

- **Nội bộ (INTERNAL)**: tạo từ phiên bản hợp đồng (chép dòng, `SourceItemId` trỏ về dòng hợp đồng, **không ghi đè** gốc); điều chỉnh biện pháp, định mức
  doanh nghiệp, năng suất giả định (hệ số hao phí NC/M), giá vật tư/nhân công/máy dự kiến; giá thành mục tiêu; so sánh với hợp đồng → biên lợi nhuận dự kiến
  theo dòng / hạng mục. Kết quả đưa sang ngân sách bằng chức năng V064 *Lập ngân sách từ dự toán* (nay có `est.EstimateLine` thật).
- **Dự thầu (TENDER)**: BOQ dự thầu, đơn giá chào, giá thành nội bộ (từ hồ sơ INTERNAL/phương án), chi phí gián tiếp, dự phòng, chiết giảm thương mại, biên
  lợi nhuận, nhiều kịch bản (mở rộng `tnd.PricingScenario` thêm `EstimateFileId`, `CommercialDiscountPct`). **Giá sàn nội bộ** (`tnd.BidFloor`: giá trị, người
  duyệt, ngày) – giá chào thấp hơn sàn → cảnh báo đỏ + không cho trình giá nếu chưa có phê duyệt ngoại lệ. Phân tích đối thủ chỉ dùng dữ liệu đã có hợp pháp
  (`tnd.Competitor`, kết quả công khai).

### 5.9 Phiên bản & phê duyệt

- Phiên bản V1, V2… (+ “bản điều chỉnh” = phiên bản có `RevisionOf`). Mỗi phiên bản giữ khối lượng, diễn giải, mã định mức, hao phí, đơn giá, nguồn giá,
  mẫu tính, giá trị, người tạo, thời điểm.
- Quy trình **Draft → Review → Approved → Locked** dùng engine `wf` (loại chứng từ mới `ESTIMATE_VERSION`), người lập không tự duyệt. Approved/Locked:
  mọi thay đổi bị chặn ở service **và** kiểm tra trạng thái trong câu lệnh ghi; thư viện thay đổi không ảnh hưởng.
- So sánh phiên bản/phương án: khối lượng, đơn giá, định mức, công thức, tổng giá trị – trên màn hình và xuất Excel.

### 5.10 Báo cáo & xuất

Bảng tổng hợp dự toán, chi tiết, phân tích đơn giá, tổng hợp vật liệu / nhân công / máy, tổng hợp kinh phí, chênh lệch phương án, so sánh phiên bản, nguồn dữ
liệu. Excel và PDF tạo trên máy chủ (quyết định §11.3, đã làm ở giai đoạn 5 – §15), mẫu tùy chỉnh qua Report Studio (đăng ký view `rpt.vw_Estimate*`).
**Mọi báo cáo đọc từ kết quả đã lưu của lần tính** (`est.Estimate` + dòng snapshot), không tính lại khi xuất → không lệch số đã duyệt; tệp xuất ghi số phiên bản,
lần tính, trạng thái và tổng kiểm.

### 5.11 AI QS

Công cụ chỉ đọc đăng ký trong AI Gateway / AI OS: tìm mã hiệu phù hợp, gợi ý định mức, phân tích nội dung công việc, KL bất thường (so diễn giải, so dự án
tương tự), công tác thiếu (so mẫu hạng mục), hao phí bất thường (so bộ gốc), so giá (thư viện + lịch sử mua), giải thích chênh lệch (dùng `EstimateComparer`),
đề xuất tiết kiệm, soạn thuyết minh, đọc BOQ Excel / PDF (dùng bộ đọc hiện có). Mỗi gợi ý trả về **căn cứ** (mã, nguồn, dòng tài liệu) + **độ tin cậy**;
người dùng bấm áp dụng qua API thường (có quyền + audit). AI không duyệt, không sửa thư viện gốc.

### 5.12 Hiệu năng

- Dòng BOQ đọc theo trang / theo nhánh cây (`GET …/items?parentId=&offset=&limit=`), API sửa trả về **dòng đã sửa + tổng mới**, không trả cả BOQ.
- Lưu theo lô (`PATCH …/items` nhiều dòng, một transaction, kiểm tra theo lô bằng truy vấn tập hợp); nhập tệp kiểm tra theo lô.
- Engine tính trong bộ nhớ theo phiên bản (50.000 dòng × ~10 thành phần ≈ 500.000 bản ghi) – mục tiêu < 5 giây; ghi kết quả bằng `SqlBulkCopy` vào bảng snapshot.
- Chỉ mục: `BoqItem(BoqId, ParentItemId, SortOrder)`, `BoqItemResource(BoqItemId)`, `Norm(NormSetId, NormCode)`, `ResourcePrice(PriceSetId, ResourceId)` duy nhất,
  khóa tìm kiếm không dấu.
- Giao diện: bảng ảo hóa (virtual scrolling), tự lưu có kiểm soát (gom thay đổi, lưu sau 1–2 giây hoặc khi rời dòng, khóa lạc quan theo RowVersion), cảnh báo
  chưa lưu khi rời trang.

## 6. ERD

```mermaid
erDiagram
    EstimateFile ||--o{ Boq : "phiên bản (VersionNo, Variant)"
    EstimateFile }o--|| EstimateTypeConfig : "loại hồ sơ"
    Boq ||--o{ BoqItem : "dòng"
    Boq ||--o{ BoqPriceSource : "bộ giá áp dụng (ưu tiên)"
    Boq ||--o{ Estimate : "lần tính"
    BoqItem ||--o{ TakeoffLine : "diễn giải khối lượng"
    BoqItem ||--o{ BoqItemResource : "thành phần hao phí (snapshot)"
    BoqItem }o--o| Norm : "mã hiệu định mức"
    Estimate ||--o{ EstimateCostLine : "tổng hợp kinh phí (snapshot)"
    Estimate ||--o{ EstimateLine : "tổng hợp hao phí (snapshot)"
    Estimate }o--|| CalcTemplate : "mẫu tính (phiên bản)"
    CalcTemplate ||--o{ CalcTemplateLine : "khoản chi phí"
    NormSet ||--o{ Norm : ""
    NormSet }o--o| NormSet : "kế thừa"
    NormSet }o--o| LegalDocument : "căn cứ"
    Norm ||--o{ NormComponent : "hao phí"
    NormComponent }o--|| Resource : ""
    BoqItemResource }o--|| Resource : ""
    BoqItemResource }o--o| ResourcePrice : "giá áp dụng"
    PriceSet ||--o{ ResourcePrice : ""
    PriceSet }o--o| LegalDocument : "nguồn công bố"
    BoqPriceSource }o--|| PriceSet : ""
    Resource }o--o| Material : "mat.Material (tùy chọn)"
    CalcTemplate }o--o| LegalDocument : "căn cứ"
    EstimateFile }o--o| Project : "prj.Project"
    EstimateFile }o--o| TenderPackage : "tnd.TenderPackage"
    PricingScenario }o--o| EstimateFile : "tnd (mở rộng)"
    TenderPackage ||--o| BidFloor : "giá sàn nội bộ"
```

Bảng mới (schema `est` trừ khi ghi khác): `EstimateFile`, `EstimateTypeConfig`, `TakeoffLine`, `BoqItemResource`, `BoqPriceSource`, `EstimateCostLine`,
`LegalDocument`, `Resource`, `NormSet`, `Norm`, `NormComponent`, `PriceSet`, `ResourcePrice`, `CalcTemplate`, `CalcTemplateLine`, `tnd.BidFloor`.
Cột thêm: `est.Boq` (`EstimateFileId`, `VariantCode`, `RevisionOf`, `CalcTemplateId`, `WorkflowInstanceId`, trạng thái `REVIEW`), `est.BoqItem` (`NormId`,
`NormCode`, `QuantitySource` MANUAL/TAKEOFF, `PriceSource` MANUAL/ANALYSIS, `MaterialCost/LaborCost/EquipmentCost` đơn giá thành phần, `Coefficients`),
`est.Estimate` (`CalcTemplateId`, `InputHash`, `RunNo`, `IsCurrent`), `est.EstimateLine` (`ResourceId`, `ItemGroup`), `tnd.PricingScenario`
(`EstimateFileId`, `CommercialDiscountPct`).

## 7. Danh sách API (dự kiến)

| Nhóm | Endpoint |
|---|---|
| Hồ sơ | `GET/POST /api/estimate-files`, `GET/PUT /api/estimate-files/{id}`, `POST …/{id}/variants`, `POST …/{id}/versions` (từ phiên bản / phương án / hồ sơ khác), `GET …/{id}/compare?a=&b=` |
| Phiên bản (BOQ) | giữ toàn bộ `/api/boqs/*`; thêm `GET /api/boqs/{id}/items?parentId=&offset=&limit=&search=`, `PATCH /api/boqs/{id}/items` (lô), `POST …/items/reorder`, `POST …/submit` (Review), `GET …/export.xlsx`, `POST …/refresh-library/preview` + `…/apply` |
| Diễn giải KL | `GET/PUT /api/boq-items/{itemId}/takeoff`, `POST /api/formulas/evaluate` (kiểm tra cú pháp) |
| Phân tích đơn giá | `GET/PUT /api/boq-items/{itemId}/analysis`, `POST …/analysis/apply-norm`, `POST …/analysis/save-as-norm` |
| Tính toán | `POST /api/boqs/{id}/calculate` (tạo lần tính), `GET /api/estimates/{id}` (kinh phí + hao phí), `GET /api/estimates/{id}/compare/{otherId}`, `POST /api/estimates/{id}/approve|reject` (giữ) |
| Tổng hợp | `GET /api/estimates/{id}/resources?type=&groupBy=section|all`, `GET …/resources/export.xlsx` |
| Định mức | `GET/POST /api/norm-sets`, `POST …/{id}/inherit`, `POST …/{id}/publish|retire`, `POST …/{id}/import/preview` + `…/import`, `GET /api/norms?search=&setIds=`, `GET /api/norms/{id}`, `GET /api/norms/compare?code=` |
| Tài nguyên / giá | `GET/POST /api/estimate-resources`, `GET/POST /api/price-sets`, `POST …/{id}/import/preview` + `…/import`, `POST …/{id}/publish`, `POST /api/boqs/{id}/price-sources` + `…/preview` |
| Văn bản | `GET/POST/PUT /api/legal-documents`, `POST …/{id}/verify` |
| Mẫu tính | `GET/POST /api/calc-templates`, `POST …/{id}/versions`, `POST …/{id}/test` (chạy thử trên số mẫu) |
| Dự thầu | mở rộng `/api/tender-intel/{packageId}/pricing*`; `GET/PUT /api/tenders/{id}/bid-floor`, `POST …/bid-floor/approve` |
| AI QS | `POST /api/ai/qs/{tool}` (suggest-norm, check-quantities, missing-items, explain-variance, draft-narrative, read-boq) – trả gợi ý + căn cứ + độ tin cậy |

Quyền mới: `est.library.view`, `est.library.manage` (định mức / giá / tài nguyên / văn bản), `est.library.publish` (phát hành bộ Nhà nước/địa phương),
`est.template.manage`, `tnd.bidfloor.approve`. Giữ `est.boq.*`, `est.estimate.*`, `tnd.pricing.*`.

## 8. Giao diện đề xuất (desktop-first)

| # | Màn hình | Bố cục chính |
|---|---|---|
| 1 | Danh sách hồ sơ dự toán | Lọc theo dự án / loại / trạng thái / người lập; cột mã, tên, loại, dự án, phiên bản hiện hành, giá trị, trạng thái |
| 2 | Chi tiết hồ sơ | Thông tin chung (chủ đầu tư, địa điểm, nguồn vốn, loại/cấp công trình, người lập/kiểm tra/duyệt), phương án × phiên bản, lịch sử duyệt |
| 3 | Bảng dự toán / bóc tách | **Ba khung**: cây WBS/hạng mục (trái) · lưới dòng công tác ảo hóa kiểu Excel (giữa: STT, mã hiệu, tên, ĐVT, KL, đơn giá VL/NC/M, thành tiền) · bảng phụ (phải): diễn giải KL (công thức, D1, D2, D3, N, vị trí, bản vẽ) hoặc phân tích đơn giá. Phím tắt (Enter/Tab/F2, Ctrl+C/V nhiều dòng, Ctrl+D fill, Ctrl+Z/Y, Ctrl+F mã hiệu, Insert/Delete dòng), dán từ Excel, tự lưu + chỉ báo “Đã lưu / Đang lưu / Chưa lưu” |
| 4 | Tra cứu định mức | Ô tìm (mã / tên / gần đúng) + lọc nguồn; danh sách + chi tiết hao phí; so sánh nguồn; nút “Áp vào dòng” |
| 5 | Thư viện giá | Bộ giá (loại nguồn, địa phương, kỳ, văn bản) → bảng giá tài nguyên; nhập Excel; phát hành |
| 6 | Phân tích đơn giá | Thành phần hao phí, giá, hệ số, nguồn từng ô; lưu thành định mức nội bộ; so sánh phương án |
| 7 | Tổng hợp hao phí | Tab vật liệu / nhân công / máy / nhiên liệu / vật tư phụ; theo hạng mục hoặc toàn công trình; quy đổi ĐVT; xuất Excel |
| 8 | Tổng hợp kinh phí | Bảng khoản chi phí theo mẫu tính (công thức hiển thị), lần tính, so sánh trước/sau |
| 9 | Dự toán thi công nội bộ | Như (3) + cột so sánh hợp đồng, biên lợi nhuận dự kiến, giá thành mục tiêu |
| 10 | Dự toán dự thầu | BOQ dự thầu, đơn giá chào vs giá thành, kịch bản, giá sàn + cảnh báo |
| 11 | So sánh phương án / phiên bản | Bảng chênh lệch theo dòng + tổng, lọc chỉ dòng thay đổi |
| 12 | Thẩm định & phê duyệt | Danh sách chờ duyệt, xem số liệu đã khóa của lần tính, ý kiến thẩm định, duyệt / trả lại |
| 13 | AI QS | Khung bên trong (3)/(6): gợi ý + căn cứ + độ tin cậy, nút áp dụng từng gợi ý |

Menu: nhóm mới **Dự toán** (≤ 10 mục): Hồ sơ dự toán · Tra cứu định mức · Thư viện giá · Tài nguyên · Văn bản pháp lý · Mẫu tổng hợp kinh phí · Thẩm định & phê duyệt.
Mục cũ “Dự toán thi công & BOQ” chuyển vào nhóm này (đường dẫn cũ giữ nguyên).

## 9. Roadmap triển khai (Migration Plan)

| GĐ | Nội dung | Migration | Kết quả nghiệm thu |
|---|---|---|---|
| 1 | Audit + thiết kế (tài liệu này) | – | Báo cáo được duyệt |
| 2 | Hồ sơ dự toán, cấu hình loại, phương án; BOQ phân trang + lưu theo lô + lưới ảo hóa; diễn giải KL + FormulaEvaluator; nhập/xuất Excel theo lô; so sánh KL giữa phiên bản; sửa R1, R4, R5 | V075 (EstimateFile, EstimateTypeConfig, TakeoffLine, cột Boq/BoqItem) | Tạo hồ sơ nhiều phiên bản/phương án; bóc tách 10.000 dòng mượt; công thức lưu + tính đúng; R1 không tái hiện |
| 3 | Văn bản pháp lý, tài nguyên, bộ định mức 4 nguồn (kế thừa, chỉ đọc bộ gốc), bộ giá 5 loại, nhập Excel có xem trước, tra cứu | V076 | Không sửa được bộ Nhà nước đã phát hành; tra cứu gần đúng; nhập 20.000 định mức |
| 4 | Phân tích đơn giá (snapshot), Calculation Engine + mẫu tính + làm tròn + thuế; mẫu “tương thích” cho dự toán cũ; tính lại + so sánh trước/sau; bộ giá áp dụng + cập nhật hàng loạt có xem trước | V077 | Kiểm thử engine (định mức, đổi bộ giá, làm tròn, thuế); dự toán cũ tính lại ra đúng số cũ |
| 5 | Tổng hợp hao phí (gom, quy đổi, hao hụt), bộ báo cáo, xuất Excel/in, view Report Studio; `est.EstimateLine` có dữ liệu → ngân sách V064 dùng được | V078 | Tổng hợp khớp tổng phân tích đơn giá; báo cáo = số lần tính đã lưu |
| 6 | Dự toán thi công nội bộ (kế thừa hợp đồng, biên lợi nhuận) + dự thầu (kịch bản mở rộng, chiết giảm, giá sàn + cảnh báo) | V079 | Không ghi đè dữ liệu gốc; cảnh báo giá dưới sàn |
| 7 | Phiên bản & quy trình Review (wf), khóa, so sánh đầy đủ, AI QS | V080 | Approved không đổi khi thư viện đổi; AI chỉ gợi ý có căn cứ |

Mỗi giai đoạn: thiết kế chi tiết → migration + **rollback** (THROW nếu mất dữ liệu) → API (quyền + phạm vi + audit) → UI → kiểm thử (đơn vị engine, tích hợp,
dữ liệu lớn, hồi quy) → E2E → tài liệu nghiệm thu (bảng trước/sau) → commit. Không đổi dữ liệu production; triển khai qua `deploy.ps1` khi được duyệt.

Kiểm thử bắt buộc xuyên suốt: đổi mã định mức, đổi bộ giá, đổi khối lượng, tạo phiên bản mới, điều chỉnh định mức doanh nghiệp, tính lại, làm tròn, thuế và
chi phí theo mẫu, xuất Excel (số khớp lần tính), khóa phiên bản; dữ liệu lớn 50.000 dòng; hồi quy các module đang đọc `est.*`.

## 10. Phạm vi ảnh hưởng

- **Không đổi**: khóa / cột hiện có của `est.Boq`, `est.BoqItem`, `est.Estimate`, `est.EstimateLine`; API `/api/boqs/*`, `/api/estimates/*` giữ tương thích
  (chỉ thêm trường tùy chọn). Các module đọc BOQ (hợp đồng, phát sinh, mua hàng, gói thầu phụ, nghiệm thu, tiến độ, ánh xạ, ngân sách, Cost Intelligence,
  BIM, dòng tiền) tiếp tục chạy; có kiểm thử hồi quy cho từng nơi.
- **Thay đổi hành vi có chủ đích**: (R1) không lập dự toán trên BOQ nháp nếu không tính lại; ngân sách V064 sẽ lấy hao phí thật khi lần tính có `EstimateLine`.
- **Không thuộc phạm vi**: mọi nghiệp vụ thi công thực tế liệt kê ở đầu tài liệu.

## 11. Quyết định đã chốt (18/12/2026)

| # | Câu hỏi | Quyết định | Ảnh hưởng thiết kế |
|---|---|---|---|
| 1 | Hồ sơ Tổng mức đầu tư | **Mặc định tắt** | `INVESTMENT` có trong danh mục loại nhưng `IsEnabled = 0`; quản trị bật trong cấu hình loại hồ sơ. |
| 2 | Dữ liệu định mức / giá ban đầu | **Lấy từ nguồn Nhà nước công bố** | Giai đoạn 3: nhập từ tệp công bố chính thức (bộ GOVERNMENT / LOCAL, giá GOV_PUBLISHED) gắn văn bản pháp lý; hệ thống không tự sinh dữ liệu. |
| 3 | Xuất PDF | **Tạo PDF phía máy chủ** | Giai đoạn 5: PDFsharp/MigraDoc (giấy phép MIT) + phông chữ tiếng Việt giấy phép mở (SIL OFL) nhúng vào tệp; số liệu lấy từ lần tính đã lưu. |
| 4 | Ai xác nhận hiệu lực văn bản | **Theo phân quyền + theo hiệu lực của văn bản** | Quyền riêng `est.legal.verify`; trạng thái hiệu lực tính theo ngày hiệu lực / hết hiệu lực / văn bản thay thế tại ngày lập hồ sơ (không chỉ dựa vào ô trạng thái nhập tay); dùng văn bản chưa / hết hiệu lực → cảnh báo, phải có lý do. |

## 12. Nghiệm thu giai đoạn 2 (18/12/2026)

Commit backend `f61e987`, frontend + E2E: commit kế tiếp. Migration **V075** (rollback `V075__estimate_files_takeoff.down.sql`, THROW khi rollback làm mất
hồ sơ / diễn giải). Chưa triển khai production.

### 12.1 Trước / sau

| Hạng mục | Trước | Sau |
|---|---|---|
| Hồ sơ dự toán | Chỉ có BOQ rời theo dự án / gói thầu | `est.EstimateFile`: loại hồ sơ (Thiết kế, Dự thầu, Hợp đồng, Thi công nội bộ, Điều chỉnh, Quyết toán, Tổng mức đầu tư), phương án A/B…, chuỗi phiên bản, gắn được chuỗi BOQ cũ |
| Loại hồ sơ | Cố định | `est.EstimateTypeConfig` theo doanh nghiệp, quyền `est.config.manage`; **Tổng mức đầu tư tắt mặc định** |
| Bảng khối lượng (R4) | Tải & vẽ toàn bộ dòng; mỗi lần sửa trả cả BOQ | `/sheet` phân trang; lưới ảo hóa kiểu Excel (bàn phím, chọn vùng, Ctrl+C/V với Excel, Ctrl+Z/Y 100 bước, điền xuống, cây hạng mục); tự lưu 2,5 giây theo lô ≤ 5.000 dòng |
| Sửa đồng thời | Ghi đè im lặng | `ContentRevision`: lưu cũ → 409, giao diện báo “Xung đột – cần tải lại” |
| Lỗi dòng | Một thông báo chung | Lỗi chỉ đúng ô (`rows[i].field`, “Dòng n”), ô tô đỏ; lỗi dán báo “Dòng n, Cột: …” |
| Diễn giải khối lượng | Không có | `est.TakeoffLine`: D1–D3, N, dòng trừ, tầng / khu vực / cấu kiện / bản vẽ, công thức (+ − × ÷ ^, ROUND, MIN, MAX, ABS, SQRT, IF, PI); số thập phân chính xác (C# `decimal`, TS BigInt 10⁻²⁰), cùng thông báo lỗi; khối lượng từ diễn giải bị khóa trên bảng |
| So sánh | Không có | So sánh 2 phiên bản / phương án: thêm / bỏ / thay đổi, chênh lệch giá trị, lọc |
| Xuất Excel | Không có cho bảng dự toán | `.xlsx` kèm diễn giải, ô chữ luôn ghi dạng chữ (không công thức) |
| R1 dự toán trên BOQ nháp | Lập & duyệt được, lệch BOQ không cảnh báo | Duyệt bị chặn: `BOQ_NOT_APPROVED`, `ESTIMATE_STALE` khi BOQ đã đổi |
| Menu | – | “Thi công”: Dự án → Dự toán thi công & BOQ → **Hồ sơ dự toán** → **Loại hồ sơ dự toán** (9/10 mục); nút “Bảng dự toán” trên trang BOQ |

### 12.2 Kiểm thử đã chạy

| Bộ | Kết quả |
|---|---|
| Backend toàn bộ (`dotnet test`) | 837/837 — trong đó 49 unit bộ tính công thức / diễn giải, 3 tích hợp (hồ sơ, bảng dự toán end-to-end, **10.000 dòng**: 2 lô × 5.000, 2.500 sửa giá, so sánh 9.998 dòng giống, ~7 giây) |
| Frontend `tsc`, `eslint`, `vite build` | Sạch |
| Vitest | 518/518 (thêm 51 bộ tính công thức TS đối chiếu C#, 25 mô hình bảng: dán, thụt lề, số thứ tự, sắp xếp, tách lô, ánh xạ khóa) |
| E2E `web/e2e/estimation.e2e.cjs` | Đạt: danh sách → hồ sơ → dán 3 dòng từ Excel (số kiểu Việt Nam, ĐVT sai bị báo) → sửa ô, Ctrl+Z/Y, tự lưu → diễn giải (xem trước lỗi chia 0, dòng trừ, = 2,6, ô KL khóa) → phương án B → so sánh đúng 1 dòng đổi → cài đặt loại hồ sơ → điện thoại |
| E2E `navigation.e2e.cjs` (hồi quy menu) | Đạt |

### 12.3 Còn lại / ghi chú

- **R5 một phần**: dán từ Excel và API lưu theo lô kiểm tra theo lô; nút “Nhập tệp” cũ trên trang BOQ vẫn kiểm tra từng dòng — chuyển sang lô ở giai đoạn 3 cùng
  nhập bộ định mức.
- Trong ô công thức dùng **dấu chấm** thập phân (dấu phẩy ngăn tham số hàm); ô số D1–D3, N, khối lượng, đơn giá dùng dấu phẩy kiểu Việt Nam. Hộp diễn giải ghi rõ.
- Chưa có định mức / đơn giá / phân tích đơn giá (giai đoạn 3–4), PDF (giai đoạn 5), quy trình Review (giai đoạn 7).

## 13. Nghiệm thu giai đoạn 3 – Thư viện định mức, đơn giá, văn bản pháp lý (18/12/2026)

Migration **V076** `estimate_library` (rollback `database/rollback/V076__estimate_library.down.sql`: THROW nếu đã có văn bản / tài nguyên / bộ định mức /
bộ giá; guard và lệnh DROP trong cùng một batch nên THROW dừng toàn bộ kể cả khi không chạy `sqlcmd -b`). Chưa triển khai production.
**Không có dữ liệu định mức / giá nào được hệ thống tự sinh** (quyết định 2): bộ Nhà nước / địa phương chỉ có được khi người dùng nhập tệp của văn bản công bố.

### 13.1 Thiết kế

| Bảng | Vai trò |
|---|---|
| `est.LegalDocument` | Văn bản pháp lý: số hiệu, loại, cơ quan, tỉnh, ngày ban hành / hiệu lực / hết hiệu lực, văn bản thay thế, văn bản sửa đổi, người xác nhận |
| `est.Resource` | Danh mục tài nguyên dùng chung: vật liệu (liên kết vật tư mua hàng), nhân công (bậc thợ), máy (nhiên liệu / ca) |
| `est.NormSet` / `est.Norm` / `est.NormComponent` | Bộ định mức 4 nguồn GOVERNMENT / LOCAL / ENTERPRISE / PROJECT; kế thừa (`ParentSetId`, `SourceNormId`) |
| `est.PriceSet` / `est.ResourcePrice` | Bộ giá 5 nguồn: công bố Nhà nước, khảo sát thị trường, báo giá NCC, giá kế hoạch doanh nghiệp, giá nội bộ dự án |

- **Hiệu lực văn bản tính, không nhập tay** (quyết định 4): `LegalValidity.Of` từ ngày hiệu lực, ngày hết hiệu lực, ngày văn bản thay thế có hiệu lực và
  văn bản sửa đổi → EFFECTIVE / PARTIALLY_AMENDED / NOT_YET_EFFECTIVE / EXPIRED / REPLACED / UNKNOWN, xem được “tại ngày” bất kỳ.
- **Xác nhận hiệu lực** chỉ người có quyền `est.legal.verify` (mặc định: Giám đốc; QS không có). Sửa ngày / liên kết làm mất xác nhận.
- **Phát hành**: bộ Nhà nước / địa phương bắt buộc gắn văn bản đã xác nhận (`LEGAL_REQUIRED`, `LEGAL_NOT_VERIFIED`); văn bản chưa / hết hiệu lực tại ngày
  áp dụng của bộ → cảnh báo `LEGAL_NOT_EFFECTIVE`, phải nhập lý do ≥ 10 ký tự, lưu trên bộ và nhật ký.
- **Bộ Nhà nước đã phát hành không sửa được** — chặn 3 lớp: giao diện (chỉ xem), service (422), trigger `TR_est_Norm_ReadOnly`,
  `TR_est_NormComponent_ReadOnly`, `TR_est_ResourcePrice_ReadOnly` (THROW 50076) kể cả khi sửa thẳng bằng SQL.
- **Phạm vi dữ liệu**: bộ PROJECT / PROJECT_INTERNAL chỉ người trong phạm vi dự án thấy (kiểm tra ở server); tenant lấy từ danh tính đăng nhập.
- **Nhập tệp** `.xlsx` (đọc SAX theo dòng, không nạp cả tệp) / `.csv`, ≤ 40 MB: *xem trước* không ghi gì (đếm, lỗi theo dòng, tài nguyên sẽ tạo) → *nhập*
  MERGE theo lô 1.000 định mức trong một giao dịch. Có lỗi thì không nhập. Tệp mẫu tải từ giao diện. Số kiểu Việt Nam (`1,42`, `1.650`).
- **Tra cứu**: theo mã → theo tên → gần đúng (mảnh từ + độ tương đồng trigram ≥ 0,45, không dấu, bỏ ký tự đặc biệt), hiện điểm để người dùng tự quyết.
  So sánh một mã hiệu giữa mọi bộ được xem; bộ giá so sánh với bộ khác (giống / khác / chỉ có ở một bên, chênh lệch %).
- **Lấy giá từ lịch sử mua** (báo giá trúng chọn / đơn mua, giá gần nhất theo vật tư liên kết) — không áp dụng cho bộ công bố của Nhà nước.

### 13.2 Trước / sau

| Hạng mục | Trước | Sau |
|---|---|---|
| Văn bản pháp lý | Không có | Danh mục + hiệu lực tính theo ngày + xác nhận có phân quyền + chặn xóa khi đang dùng |
| Định mức | Không có (đơn giá gõ tay trên BOQ) | 4 nguồn, kế thừa, đánh dấu “đã thay đổi”, so sánh với gốc; khóa bộ Nhà nước đã phát hành |
| Đơn giá tài nguyên | Chỉ giá vật tư mua hàng | 5 nguồn bộ giá, phát hành / lưu trữ, so sánh hai bộ, lấy từ lịch sử mua |
| Nhập dữ liệu lớn | Nhập BOQ từng dòng | 20.000 định mức / ~40.000 hao phí trong một lần nhập, xem trước trước khi ghi |
| Menu | – | Nhóm mới **“Thư viện dự toán”** (5/10 mục): Tra cứu định mức, Bộ định mức, Bộ giá tài nguyên, Tài nguyên dự toán, Văn bản pháp lý |
| Quyền | – | `est.library.view`, `est.library.manage`, `est.legal.verify` |

### 13.3 Kiểm thử đã chạy

| Bộ | Kết quả |
|---|---|
| Backend toàn bộ (`dotnet test`) | **847/847** — thêm 5 unit (hiệu lực văn bản, chuẩn hóa / độ tương đồng, đọc tệp định mức dạng nhóm và dạng phẳng, đọc bảng giá) và 5 tích hợp: quy tắc văn bản + phát hành + trigger; kế thừa + so sánh + phạm vi dự án; xem trước / lỗi / CSV; **20.000 định mức** (nhập < 120 s được kiểm, thực tế ~17 s cả bài; tra mã / tên / gần đúng, nhập lại thay thế, xóa); bộ giá (nhập, so sánh, lịch sử, chỉ đọc, phạm vi dự án, KẾ TOÁN bị 403) |
| `SchemaGuardTests` | 341 bảng |
| Rollback V076 (CSDL bản sao) | up chạy lại OK; down bị chặn khi có dữ liệu; down OK (342 → 335 bảng); down chạy lại OK; up lại OK với 3 trigger |
| Frontend `tsc`, `eslint`, `vite build` | Sạch |
| Vitest | **528/528** (thêm 10: nhóm menu, đọc số, văn bản + xác nhận theo quyền, bộ Nhà nước chỉ xem, hộp định mức chỉ xem / sửa + hao phí âm, phát hành cần lý do khi văn bản hết hiệu lực, nhập tệp lỗi chặn nhập, tra cứu gần đúng) |
| E2E `web/e2e/estimate-library.e2e.cjs` | Đạt: menu → nhập tệp lỗi (dòng 4 báo lỗi, nút Nhập khóa) → nhập tệp đúng (tạo tài nguyên) → API phát hành khi văn bản chưa xác nhận bị chặn → xác nhận văn bản → phát hành → bộ chỉ xem, API sửa bị 422 → bộ doanh nghiệp kế thừa, sửa hao phí “Đã thay đổi” → tra cứu không dấu, so sánh 230 ↔ 240 → bộ giá thêm 1.650, so sánh +150 → điện thoại |

Dữ liệu trong E2E / kiểm thử là dữ liệu thử có tiền tố `E2E` / `T…`, không phải định mức hay giá thật.

### 13.4 Còn lại / ghi chú

- Nút “Nhập tệp” cũ trên trang BOQ vẫn kiểm tra từng dòng (R5 một phần) — không ảnh hưởng nghiệp vụ, để lại.
  *Cập nhật 18/12/2026 (rà soát cuối):* `EstimateService.ImportItemsAsync` (dùng chung cho nút “Nhập tệp” S4) đã đọc tra cứu một lần cho cả tệp
  (số hiệu, ĐVT, mã chi phí, vật tư, WBS) – kiểm tra theo lô, không còn 4–6 truy vấn/dòng. Chỉ còn ghi từng dòng (cần Id dòng hạng mục làm cha), trong một transaction, tối đa 5.000 dòng. R5 coi như đã đóng.
- Định mức / giá **chưa được dùng để tính đơn giá** trên dự toán: đó là giai đoạn 4 (phân tích đơn giá, snapshot tài nguyên vào dòng dự toán).
- Ô chọn tệp dùng nút của trình duyệt (chữ “Choose File” theo ngôn ngữ trình duyệt).

## 14. Nghiệm thu giai đoạn 4 – Phân tích đơn giá, engine tính, mẫu tổng hợp kinh phí (18/12/2026)

Migration **V077** `estimate_unit_price_analysis` (rollback `database/rollback/V077__estimate_unit_price_analysis.down.sql`: THROW 50077 nếu đã có hao phí
phân tích, dòng đơn giá từ phân tích hoặc hệ số ≠ 1, bộ giá áp dụng cho BOQ, khoản tổng hợp của dự toán, mẫu không phải mẫu tương thích, hoặc dự toán gắn mẫu;
guard và DROP cùng một batch). Chưa triển khai production. **Không có tỷ lệ, định mức hay giá nào do hệ thống tự đặt**: mẫu tạo từ cấu trúc thường dùng
có mọi tỷ lệ để trống, người lập nhập theo văn bản áp dụng.

### 14.1 Thiết kế

| Bảng / cột | Vai trò |
|---|---|
| `est.BoqItem` + `PriceSource` (MANUAL / ANALYSIS), `NormId`, `MaterialCost` / `LaborCost` / `EquipmentCost`, `CoefMaterial` / `CoefLabor` / `CoefEquipment` | Dòng dự toán biết đơn giá lấy từ đâu và chi phí VL / NC / M của một đơn vị |
| `est.BoqItemResource` | Hao phí của phân tích: tài nguyên, hao phí định mức và hao phí dùng (khác thì có lý do), giá + nguồn giá (bộ giá nào hoặc nhập tay + lý do) |
| `est.BoqPriceSource` | Các bộ giá áp dụng cho một BOQ theo thứ tự ưu tiên (≤ 10, chỉ bộ đã phát hành, cùng loại tiền; bộ riêng dự án chỉ cho dự án đó) |
| `est.CalcTemplate` / `est.CalcTemplateLine` | Mẫu tổng hợp kinh phí có phiên bản: khoản, công thức, tỷ lệ, làm tròn, hiển thị; DRAFT → ACTIVE (chỉ đọc) → RETIRED |
| `est.EstimateCostLine`; `est.Estimate` + `CalcTemplateId`, `CalcInputs`, `InputHash` | Các khoản đã tính của từng dự toán, đầu vào và dấu vân tay SHA-256 của đầu vào |

- **Engine thuần** `EstimateCalculator` (không phụ thuộc DB): đơn giá = round4(Σ hao phí × giá) × hệ số theo VL / NC / M, làm tròn nửa xa số 0; tổng hợp
  theo mẫu với biến `T, VL, NC, M, K = T − VL − NC − M`, `RATE` và mã các khoản phía trên; kiểm tra mẫu (mã trùng hoặc dành riêng, biến lạ, chỉ tham chiếu khoản phía trên,
  cú pháp, tỷ lệ 0–1000 %, làm tròn 0–6).
- **Mẫu tương thích** `MAC_DINH_TUONG_THICH` (hệ thống tạo khi lập dự toán đầu tiên, chỉ đọc) tái hiện **đúng từng đồng** công thức cũ
  (chung, lợi nhuận, VAT; làm tròn ngân hàng 4 chữ số) — kiểm bằng 20.000 bộ số ngẫu nhiên so với `EstimateTotal`. Dự toán lập trước V077 được dựng lại
  các khoản theo mẫu này khi xem.
- **Giá lấy ở máy chủ**: client chỉ gửi “Bộ giá” hoặc giá nhập tay; máy chủ đọc giá từ bộ đầu tiên (theo thứ tự) có tài nguyên. Đổi thứ tự bộ giá không
  đổi giá đã lưu; **Cập nhật giá** có xem trước, áp dụng kèm revision đã xem (409 nếu bảng đổi giữa chừng); giá nhập tay giữ nguyên, tài nguyên không còn
  giá giữ giá cũ.
- **Ô đơn giá dòng phân tích bị khóa** ở bảng dự toán (gõ / dán / điền xuống không đổi được, Enter mở phân tích) và ở máy chủ (lô lưu bảng, sửa dòng
  trên trang BOQ → 400/422); đổi dòng phân tích thành hạng mục bị chặn. Lưu phân tích tăng revision của bảng như mọi thay đổi khác.
- **Lưu phân tích thành định mức** vào bộ doanh nghiệp / dự án đang soạn (quyền thư viện).
- **Quyền**: xem phân tích, mẫu: `est.boq.view`; sửa phân tích / bộ giá áp dụng: `est.boq.manage`; mẫu: `est.template.manage` (mới; QS có, Giám đốc không).

### 14.2 Trước / sau

| Hạng mục | Trước | Sau |
|---|---|---|
| Đơn giá dòng dự toán | Gõ tay | Gõ tay **hoặc** phân tích từ định mức / tài nguyên, giá từ các bộ giá theo ưu tiên, có lý do khi nhập tay hoặc sửa hao phí |
| Cập nhật giá | Sửa từng dòng | Đổi bộ giá → xem trước chênh lệch từng dòng → áp dụng một lần |
| Tổng hợp kinh phí | Công thức cố định (chung, lợi nhuận, VAT) | Mẫu có phiên bản, công thức theo T / VL / NC / M / K, chạy thử; mẫu tương thích giữ nguyên kết quả cũ |
| Lập dự toán | Nhập 3 tỷ lệ | Chọn mẫu, nhập / ghi đè tỷ lệ, xem trước so với dự toán gần nhất; xem các khoản; so sánh hai dự toán theo khoản |
| Menu | 5 mục “Thư viện dự toán” | 6/10 mục: thêm **“Mẫu tổng hợp kinh phí”** |

**Lỗi có sẵn được sửa trong giai đoạn này:** hộp “Lập dự toán” trên trang BOQ (có từ commit `cd7813f`) điền sẵn `6.5` / `5.5`; bộ đọc số kiểu Việt Nam
coi dấu chấm là phân cách hàng nghìn nên gửi **65 % / 55 %**. Nay mặc định là `6,5` / `5,5`, có kiểm thử. Dữ liệu cũ **không bị sửa tự động** — trên
production có thể kiểm tra (chỉ đọc):
`SELECT EstimateNo, OverheadPct, ProfitPct, Status, CreatedAt FROM est.Estimate WHERE OverheadPct = 65 AND ProfitPct = 55;`
Dự toán sai (nếu có) xử lý bằng cách lập dự toán mới với tỷ lệ đúng và từ chối dự toán cũ theo quy trình duyệt hiện có.

### 14.3 Kiểm thử đã chạy

| Bộ | Kết quả |
|---|---|
| Backend toàn bộ (`dotnet test`) | **867/867** — thêm 18 unit `EstimateCalculatorTests` (đơn giá theo phần tử + hệ số + làm tròn, kiểm tra mẫu, lỗi tỷ lệ, 20.000 bộ số mẫu tương thích = công thức cũ) và 2 tích hợp lớn (phân tích, khóa ô, cập nhật giá, lưu thành định mức, phạm vi / quyền, bỏ phân tích, dự toán tương thích / theo mẫu / dự toán cũ, phiên bản mẫu, so sánh, phiên bản BOQ mới sao chép phân tích) |
| `SchemaGuardTests` | 346 bảng |
| Rollback V077 (CSDL bản sao) | down bị chặn khi có mẫu, khi có hệ số ≠ 1; down OK (347 → 342 bảng), chạy lại OK; up lại OK |
| Frontend `tsc`, `eslint`, `vite build` | Sạch |
| Vitest | **539/539** (thêm 11: xem trước đơn giá + làm tròn, giá nhập tay cần giá + lý do, sửa hao phí cần lý do, trùng / âm / quá 6 số lẻ, bộ giá không có giá, nạp phân tích đã lưu, khóa ô đơn giá khi gõ / dán / đổi loại dòng, dòng cũ không có cột mới, `RATE`, menu ≤ 10, mặc định tỷ lệ dấu phẩy) |
| E2E `web/e2e/estimate-analysis.e2e.cjs` | Đạt: bộ giá áp dụng → phân tích từ định mức (805.500) → sửa hao phí NC phải có lý do → 829.500 → ô đơn giá khóa, API sửa bị 400 → bộ giá mới đứng trước, xem trước + áp dụng → 841.000 → tạo mẫu, nhập tỷ lệ, chạy thử, áp dụng → API sửa mẫu bị 422 → lập dự toán tương thích (10.205.207,01) và theo mẫu (10.205.207) → xem khoản, so sánh → điện thoại |
| E2E hồi quy | `estimation`, `estimate`, `estimate-library`, `commercial`, `wbs-cost-v069`: đạt |

Dữ liệu trong E2E / kiểm thử là dữ liệu thử có tiền tố `E2E` / `T…`, không phải định mức, giá hay tỷ lệ thật.

### 14.4 Còn lại / ghi chú

- Mẫu tương thích được tạo khi lập dự toán đầu tiên sau V077 (không tạo trong migration để không ghi dữ liệu của tenant khi nâng cấp).
- Cột Chung / Lợi nhuận / VAT trên bảng dự toán của trang BOQ là của công thức cũ; dự toán theo mẫu khác hiển thị 0 ở các cột này — xem chi tiết bằng
  “Tổng hợp kinh phí” (bấm số dự toán).
- Tổng hợp tài nguyên toàn BOQ, báo cáo, Excel / PDF: giai đoạn 5.

## 15. Nghiệm thu giai đoạn 5 – Tổng hợp tài nguyên, báo cáo, xuất Excel / PDF (18/12/2026)

Migration **V078** `estimate_resources_reports`; rollback `database/rollback/V078__estimate_resources_reports.down.sql`. Rollback bị chặn (THROW 50078)
khi đã có tài nguyên, dòng chi phí trực tiếp, lịch sử xuất hoặc mã kiểm tra của dự toán, hoặc khi đã có báo cáo / widget / chỉ tiêu / chính sách trường
dùng hai nguồn mới. Kiểm tra (guard) và DROP nằm trong cùng một batch. Chưa triển khai production.

### 15.1 Thiết kế

| Bảng / cột | Vai trò |
|---|---|
| `est.EstimateLine` + `ItemNo`, `UomText`, `SortOrder`, `SectionItemId` / `SectionNo` / `SectionName`, `PriceSource` | Dòng chi phí trực tiếp của dự toán. Dòng có phân tích tách thành dòng VL / NC / M; dòng giá tay giữ nguyên một dòng. Tổng các dòng **bằng đúng** chi phí trực tiếp của dự toán, kiểm tra khi lập. |
| Bỏ `FK_est_EstimateLine_BoqItemId` | Dòng BOQ vẫn xóa / sửa được sau khi đã lập dự toán. Dự toán chỉ giữ tham chiếu. |
| `est.EstimateResource` | Tài nguyên của từng công tác lúc lập dự toán: mã, tên, ĐVT, khối lượng × hao phí, giá, nguồn giá, hệ số, nhiên liệu / ca máy. Chỉ có FK tới tenant và dự toán. |
| `est.Estimate.SnapshotHash` | SHA-256 do SQL tính trên tiêu đề + dòng + tài nguyên + các khoản tổng hợp. Mỗi lần xem / xuất đều tính lại để so. |
| `est.EstimateExport` | Lịch sử xuất: định dạng, loại báo cáo, tên file, SHA-256 của file, mã kiểm tra số liệu, trạng thái dự toán, người, thời điểm. |
| `rpt.vw_EstimateResource`, `rpt.vw_EstimateCost` | Nguồn Report Studio `ESTIMATE_RESOURCE` / `ESTIMATE_COST` (quyền `est.boq.view`, nối PROJECT, chiều PROJECT / TIME). |

- **Bản chụp lập cùng transaction với dự toán**. Mọi báo cáo và file xuất đọc từ bản chụp, không tính lại theo BOQ / thư viện hiện tại. Thư viện hoặc BOQ
  đổi sau đó không làm đổi số của dự toán đã lập.
- **Làm tròn**: dòng VL / NC / M của một công tác được đối chiếu với thành tiền của công tác. Phần chênh làm tròn dồn vào thành phần lớn nhất, không bao giờ âm.
  Tài nguyên tính theo giá tài nguyên **trước** hệ số điều chỉnh. Bảng “Đối chiếu với phân tích đơn giá” cho thấy chênh lệch theo từng thành phần (do hệ
  số và làm tròn) và phần của dòng giá tay.
- **Tổng hợp tài nguyên**: theo loại (VL, NC, máy, nhiên liệu, vật tư phụ, khác) và theo toàn công trình hoặc theo hạng mục. Có thể quy đổi về ĐVT cơ sở
  của vật tư bằng hệ số quy đổi có sẵn (`UomConverter`), nếu không quy đổi được thì ghi chú. Nhiên liệu suy ra từ ca máy × định mức nhiên liệu / ca và
  không có thành tiền, để không tính trùng với giá ca máy. Nếu cùng một tài nguyên có nhiều giá thì đơn giá để trống (“nhiều giá”).
- **Hao hụt**: hệ thống **không** tự thêm tỷ lệ hao hụt. Hao phí lấy từ định mức / phân tích (định mức nhà nước đã gồm hao hụt thi công). Hao hụt khác
  thì QS nhập vào hao phí và ghi lý do (giai đoạn 4).
- **Xuất file trên máy chủ** (quyết định §11.3): dùng `ReportExporter` có sẵn (Excel và PDF A4 ngang, font DejaVu nhúng), không thêm thư viện. Có 4 loại:
  hồ sơ đầy đủ, tổng hợp kinh phí, dự toán chi tiết, tổng hợp tài nguyên. File ghi số dự toán, phiên bản, trạng thái, BOQ, dự án, mẫu, người / ngày lập
  và mã kiểm tra số liệu. Response có header `X-Content-SHA256`. Tên file: `{số}_v{phiên bản}_{loại}_{yyyyMMdd-HHmm}`.
- **Chặn xuất**: dự toán lập trước V078 (không có bản chụp) → 422 `ESTIMATE_NO_SNAPSHOT`. Số liệu không khớp mã kiểm tra (bị sửa ngoài ứng dụng) →
  422 `SNAPSHOT_MISMATCH`, có ghi audit. Trang báo cáo hiện cảnh báo đỏ và ẩn nút xuất.
- **Quyền / phạm vi**: `est.boq.view` và phạm vi dữ liệu của BOQ (`EnsureEstimateVisibleAsync`). Ngoài phạm vi → 404.
- **API**: `GET /api/estimates/{id}/report`, `…/resources?type&groupBy=all|section&uom=base`, `…/exports`, `…/export?format=xlsx|pdf&report=…`.
- **Giao diện**: trang `/estimates/{id}` có 4 tab: Tổng hợp kinh phí, Dự toán chi tiết, Tổng hợp tài nguyên, Lịch sử xuất file. Mở trang từ hộp “Tổng hợp
  kinh phí” của dự toán, bằng liên kết “Báo cáo, tài nguyên & xuất file”.
- **Dùng lại**: các chức năng sau đọc thêm từ bản chụp:
  - `CostIntelligence` (khối lượng vật tư dự kiến): `EstimateLine` + `EstimateResource`, chỉ ĐVT cơ sở;
  - V064 “Ngân sách từ dự toán”: `LEFT JOIN` dòng BOQ, vì dòng BOQ có thể đã bị xóa.

### 15.2 Trước / sau

| Hạng mục | Trước | Sau |
|---|---|---|
| Số liệu dự toán đã lập | Chỉ có tổng + các khoản | Có thêm dòng chi phí trực tiếp VL / NC / M, tài nguyên từng công tác, mã kiểm tra SHA-256 |
| Tổng hợp vật liệu / nhân công / máy | Không có | Theo loại, theo toàn công trình / hạng mục, quy đổi ĐVT cơ sở, nhiên liệu từ ca máy, đối chiếu với phân tích |
| Xuất dự toán | Chỉ xuất bảng BOQ ra Excel (giai đoạn 2) | Excel / PDF từ máy chủ, 4 loại báo cáo, có mã kiểm tra, ghi lịch sử kèm SHA-256 của file |
| Report Studio | Không có nguồn dự toán | 2 nguồn `ESTIMATE_RESOURCE`, `ESTIMATE_COST` |
| Xóa dòng BOQ sau khi lập dự toán | Bị FK chặn (lỗi 500 / 422) | Xóa được, dự toán giữ bản chụp |
| Breadcrumb | — | “Dự toán › số dự toán”, không có liên kết hỏng `/estimates` |

### 15.3 Kiểm thử đã chạy

| Bộ | Kết quả |
|---|---|
| Backend toàn bộ (`dotnet test`) | **875/875**. Thêm 6 unit `EstimateSnapshotTests` (thứ tự cây, hạng mục gốc, tách VL / NC / M khớp thành tiền, dồn làm tròn không âm, tài nguyên, dòng giá tay) và 2 tích hợp `EstimateReportTests`. Phần tích hợp kiểm: tổng dòng = chi phí trực tiếp, mã kiểm tra, báo cáo theo hạng mục, tài nguyên / quy đổi bao → kg / nhiên liệu / đối chiếu, gom theo hạng mục, lỗi 400, xóa dòng BOQ sau khi lập, view rpt, xuất xlsx / pdf + header SHA, lịch sử, người ngoài phạm vi 404, sửa số liệu → `SNAPSHOT_MISMATCH`, dự toán cũ → `ESTIMATE_NO_SNAPSHOT`. |
| `SchemaGuardTests` | 348 bảng |
| Rollback V078 (CSDL bản sao) | Có dữ liệu: bị chặn, kể cả khi chạy không có `-b`. Xóa dữ liệu thử: down OK (348 → 346 bảng, FK được khôi phục, bỏ đăng ký nguồn rpt). Up lại OK (348 bảng, 2 nguồn). Bản sao đã xóa. |
| Frontend `tsc`, `eslint`, `vite build` | Sạch |
| Vitest | **542/542**. Thêm 3: số liệu khớp mã + nút xuất + breadcrumb không link `/estimates` + tab chi tiết; số liệu không khớp → ẩn nút xuất; dự toán cũ → chỉ tab tổng hợp. |
| E2E `web/e2e/estimate-report.e2e.cjs` | Đạt. Luồng: định mức + bộ giá thử → phân tích → lập dự toán → mở báo cáo từ hộp dự toán → mã kiểm tra khớp, chi phí trực tiếp 8.155.000 → chi tiết VL 379.500 / NC 426.000 + dòng giá tay → tài nguyên VL 2.300 kg, NC 14,2 công, đối chiếu → xuất Excel + PDF (file hợp lệ, lịch sử có SHA-256) → điện thoại không tràn ngang. |
| E2E hồi quy | `estimate-analysis`, `estimation`, `estimate`: đạt |

Dữ liệu thử có tiền tố `E2E` / `T…`, không phải định mức, giá hay tỷ lệ thật.

### 15.4 Còn lại / ghi chú

- Dự toán lập trước V078 không có bản chụp: chỉ xem được tổng hợp kinh phí và không xuất được file có mã kiểm tra. Muốn có đủ báo cáo thì lập lại dự toán
  (không tự dựng bản chụp từ BOQ hiện tại, vì BOQ có thể đã khác lúc lập).
- PDF dùng font DejaVu, dạng bảng; chưa có mẫu trình bày theo biểu mẫu riêng của doanh nghiệp. Mẫu tùy chỉnh làm qua Report Studio với 2 nguồn mới.
- So sánh phiên bản đầy đủ (khối lượng, đơn giá, định mức) và khóa sau duyệt: giai đoạn 7.

## 16. Nghiệm thu giai đoạn 6 – Dự toán nội bộ từ dự toán hợp đồng, kịch bản dự thầu, giá sàn (18/12/2026)

Migration **V079** `internal_estimate_bid_floor`; rollback `database/rollback/V079__internal_estimate_bid_floor.down.sql`. Rollback bị chặn (THROW 50079)
khi đã có giá sàn / ngoại lệ, dự toán nội bộ đã gắn dự toán hợp đồng, chi phí mục tiêu, hoặc kịch bản giá có chiết khấu thương mại. Kiểm tra (guard) và
DROP nằm trong cùng một batch, trong transaction. Chưa triển khai production.

### 16.1 Thiết kế

| Bảng / cột | Vai trò |
|---|---|
| `est.Boq.ContractBoqId` (không FK) | Phương án dự toán nội bộ được lập từ phiên bản dự toán hợp đồng nào. Không FK để dự toán hợp đồng vẫn sửa / tạo phiên bản / lưu trữ bình thường. |
| `est.Boq.TargetCost` (≥ 0) | Chi phí mục tiêu (chi phí trực tiếp, không VAT) ban điều hành giao cho dự toán nội bộ. Chỉ sửa khi phương án đang soạn thảo. |
| `est.BoqItem.ContractItemId` (không FK) | Dòng hợp đồng gốc của từng dòng nội bộ. Dùng để tính lãi kế hoạch theo dòng. |
| `tnd.PricingScenario.CommercialDiscountPct` (0–50), `DiscountAmount` | Chiết khấu thương mại của kịch bản giá (tính trên giá chưa VAT). Chiết khấu 0 → số liệu y hệt trước V079. |
| `tnd.BidFloor` | Giá sàn nội bộ (`FLOOR`) và ngoại lệ (`EXCEPTION`, gắn với một giá sàn). Trạng thái PENDING / APPROVED / REJECTED / SUPERSEDED / CANCELLED. Ràng buộc DB: người quyết định ≠ người đề xuất; mỗi gói thầu tối đa một giá sàn đang áp dụng và một đề xuất chờ duyệt. |
| Quyền `tnd.bidfloor.approve` | Duyệt / từ chối giá sàn và ngoại lệ. Mẫu vai trò DIRECTOR có sẵn (như mọi quyền `.approve`). QS không có. |

- **Không làm trùng**:
  - Kịch bản giá, độ nhạy, trình giá dùng lại S4 (`TenderPricingService`) và luồng duyệt giá dự thầu `TENDER_PRICE`.
  - Lãi kế hoạch ở đây là **giai đoạn dự toán** (dự toán nội bộ so với dự toán hợp đồng). V066 BoqMapping / Profitability là lợi nhuận **thi công**
    (EAC, chi phí thực tế) – khác mục đích, không thay thế nhau.
  - Kịch bản giá không có cột hồ sơ dự toán riêng: `EstimateId` đã trỏ tới dự toán của gói thầu.
- **Lập dự toán nội bộ từ dự toán hợp đồng**:
  - Thao tác: hồ sơ loại INTERNAL → “Thêm phương án” → “Sao chép từ” → nhóm “Dự toán hợp đồng cùng dự án”.
  - Điều kiện: nguồn phải là BOQ loại CONTRACT, cùng dự án, cùng loại tiền, chưa xóa.
  - Sao chép: dòng, diễn giải khối lượng, phân tích đơn giá, bộ giá áp dụng. Mỗi dòng ghi nhớ dòng hợp đồng gốc.
  - Dự toán hợp đồng **không bị thay đổi**.
  - Phiên bản mới của phương án nội bộ giữ liên kết hợp đồng, chi phí mục tiêu và tham chiếu từng dòng.
  - Audit `ADD_VARIANT_FROM_CONTRACT`.
- **Lãi kế hoạch** (`GET /api/boqs/{id}/contract-margin`). So sánh chi phí trực tiếp hai bên. Mỗi dòng thuộc một trong ba loại:
  - MATCHED: các dòng nội bộ cùng một dòng HĐ được cộng chung;
  - ADDED: phát sinh nội bộ, ví dụ biện pháp thi công;
  - MISSING: dòng HĐ chưa có trong dự toán nội bộ, lãi = 100% dòng đó, kèm cảnh báo.

  Báo cáo có:
  - cờ “KL khác HĐ”;
  - tổng theo hạng mục cấp 1;
  - tổng toàn bộ;
  - chênh so với chi phí mục tiêu và lãi nếu đạt mục tiêu.

  BOQ không lập từ HĐ → 422 `NOT_FROM_CONTRACT`. Ngoài phạm vi → 404.
- **Chiết khấu thương mại**:
  - Công thức:
    - giá trước chiết khấu = tổng chi phí + lợi nhuận kế hoạch;
    - chiết khấu = giá trước chiết khấu × %;
    - giá chưa VAT = giá trước chiết khấu − chiết khấu;
    - lợi nhuận = giá chưa VAT − tổng chi phí;
    - VAT tính trên giá sau chiết khấu.
  - Bid / No-Bid (tiêu chí biên lợi nhuận) dùng giá sau chiết khấu.
  - Trình giá theo kịch bản dùng chiết khấu của kịch bản. Gửi kèm chiết khấu khác → 400.
- **Giá sàn nội bộ** (giá gồm VAT, như giá trình duyệt):
  - Đề xuất: người có `tnd.pricing.manage` đề xuất giá sàn, kèm căn cứ và kịch bản tham chiếu (nếu có).
  - Duyệt: từ V081 qua **quy trình phê duyệt nhiều bước** (loại chứng từ `BID_FLOOR`, xem §18); người đề xuất không nhận việc duyệt của chính mình. Từ chối / trả lại phải có ý kiến. (V079: một cấp bởi người có `tnd.bidfloor.approve` – nay quyền này không còn dùng.)
  - Bốn mắt (four-eyes), kiểm ở ba nơi:
    - service → 422 `SELF_APPROVAL`;
    - câu `UPDATE` của repository;
    - `CHECK` trong DB.
  - Giá sàn mới được duyệt thay thế giá sàn cũ và các ngoại lệ của nó (SUPERSEDED).
  - Ngoại lệ:
    - phải thấp hơn giá sàn đang áp dụng;
    - cũng phải được người khác duyệt;
    - giá sàn đã đổi trong lúc chờ → `FLOOR_CHANGED`.
  - Chỉ người đề xuất được hủy đề xuất đang chờ.
- **Chặn trình giá dưới sàn** ở một chỗ, `TenderService.SubmitPriceAsync`. Mọi đường trình giá đều đi qua đây: trình tay và trình theo kịch bản.
  - Giá < giá sàn và không có ngoại lệ được duyệt ≤ giá → 422 `BID_BELOW_FLOOR`.
  - Kịch bản dưới sàn hiện cảnh báo đỏ. Nếu đã có ngoại lệ phù hợp thì cảnh báo vàng.
- **Định dạng số**: thông báo về giá sàn, bảo lãnh, giá vốn và trung vị đơn giá của S4 nay in theo kiểu Việt Nam (4.700.000.000). Trước đây in kiểu
  4,700,000,000.
- **API**:
  - Dự toán: `GET /api/estimate-files/{id}/contract-sources`, `POST /api/estimate-files/{id}/variants` (thêm `fromContractBoqId`),
    `GET /api/boqs/{id}/contract-margin`, `PUT /api/boqs/{id}/target-cost`.
  - Giá sàn: `GET|POST /api/tenders/{id}/bid-floor`, `POST /api/tenders/{id}/bid-floor/exceptions`, `POST /api/bid-floors/{id}/cancel` (V081: bỏ `approve|reject`, duyệt trong hộp phê duyệt).
- **Giao diện**:
  - trang `/boqs/{id}/contract-margin` “Lãi kế hoạch”, có ô chi phí mục tiêu, lọc dòng lỗ / phát sinh / thiếu, breadcrumb “Lãi kế hoạch”;
  - nút “Lãi kế hoạch” trên phiên bản của hồ sơ nội bộ;
  - thẻ “Giá sàn nội bộ” trong tab “Kịch bản giá” của gói thầu;
  - ô “Chiết khấu TM (%)” trong hộp kịch bản giá.

### 16.2 Trước / sau

| Hạng mục | Trước | Sau |
|---|---|---|
| Dự toán thi công nội bộ | Lập tay hoặc sao chép phương án trong cùng hồ sơ, mất liên kết với HĐ | Lập từ dự toán HĐ cùng dự án, giữ dòng HĐ gốc; dự toán HĐ không đổi |
| Lãi kế hoạch giai đoạn dự toán | Không có (chỉ có lợi nhuận thi công V066) | Theo dòng / hạng mục / tổng, dòng phát sinh và dòng thiếu, so chi phí mục tiêu |
| Chiết khấu thương mại trong kịch bản | Chỉ là con số tham khảo trên lần trình giá | Tính vào giá, lợi nhuận, biên, VAT; trình giá dùng đúng chiết khấu của kịch bản |
| Giá sàn | Không có | Đề xuất – duyệt bốn mắt, ngoại lệ có lý do, chặn trình giá dưới sàn |
| Số tiền trong thông báo S4 | 4,700,000,000 | 4.700.000.000 |

### 16.3 Kiểm thử đã chạy

| Bộ | Kết quả |
|---|---|
| Backend toàn bộ (`dotnet test`) | **886/886**. Thêm 9 unit `InternalEstimateUnitTests` và 2 tích hợp `InternalEstimateBidFloorTests`. |
| — unit | Đối chiếu MATCHED / ADDED / MISSING, KL khác HĐ, tổng hạng mục = tổng; hai dòng nội bộ cùng một dòng HĐ; chiết khấu không đổi chi phí; quy tắc giá sàn / ngoại lệ (6 trường hợp). |
| — tích hợp | Từ HĐ → lãi 0 → sửa giá / xóa / thêm dòng → 17 tr (13,08%), tổng hạng mục; HĐ không đổi; chi phí mục tiêu, lỗi 400 / 422; phiên bản mới giữ liên kết; người ngoài 404. Chiết khấu 3% khớp `Pricing.Compute`; giá sàn: QS đề xuất, QS / sales 403, DB chặn tự duyệt, từ chối cần lý do, duyệt; `BID_BELOW_FLOOR` (kịch bản và trình tay); ngoại lệ → trình được với đúng chiết khấu; chiết khấu khác → 400; người khác hủy → 403; tự duyệt → `SELF_APPROVAL`; giá sàn mới thay thế cũ + ngoại lệ; VIEWER 403. |
| — sửa lỗi phát hiện khi test | Ghi audit ngoại lệ giá sàn lỗi 500 (hai thuộc tính `Amount` / `amount` trùng tên khi chuyển JSON). Đã sửa. |
| `SchemaGuardTests` | 349 bảng |
| Rollback V079 (CSDL bản sao) | Có dữ liệu: bị chặn, kể cả khi chạy không có `-b`. Xóa dữ liệu thử: down OK (349 → 348 bảng, bỏ các cột). Up lại OK (349). Bản sao đã xóa. |
| Frontend `tsc`, `eslint`, `vite build` | Sạch |
| Vitest | **547/547**. Thêm 5: chiết khấu + cảnh báo dưới sàn + nút ngoại lệ; người đề xuất không thấy nút duyệt, người khác duyệt, từ chối cần lý do; lãi kế hoạch + lưu mục tiêu + breadcrumb; đã duyệt chỉ xem + cảnh báo vượt mục tiêu; BOQ không từ HĐ. |
| E2E `web/e2e/internal-bid-floor.e2e.cjs` | Đạt. Luồng: thêm phương án từ HĐ qua giao diện → lãi 10 tr (7,7%) → mục tiêu 115 tr cảnh báo vượt 5 tr, 125 tr trong mục tiêu → HĐ không đổi → QS (người dùng thử) đề xuất giá sàn, admin duyệt trên giao diện → kịch bản chiết khấu 3% cảnh báo đỏ, trình giá bị chặn → admin đề nghị ngoại lệ, không thấy nút tự duyệt → điện thoại không tràn ngang. |
| E2E hồi quy | `tenders`, `estimation`, `estimate`, `estimate-report`, `estimate-analysis`: đạt |

Dữ liệu thử có tiền tố `E2E` / `T…`, không phải định mức, giá hay tỷ lệ thật.

### 16.4 Còn lại / ghi chú

- Lãi kế hoạch so sánh **chi phí trực tiếp** (thành tiền BOQ) hai bên, chưa gồm chi phí chung / lợi nhuận của bảng tổng hợp kinh phí. Muốn so cả giá trị
  hợp đồng sau thuế thì xem bảng tổng hợp kinh phí của từng dự toán (giai đoạn 5).
- Dự toán nội bộ lập trước V079 không có liên kết HĐ: không tự ghép theo số thứ tự / tên (dễ ghép sai), cần lập lại phương án từ HĐ.
- ~~Giá sàn không qua luồng wf cấu hình được~~ – đã chuyển sang wf ở V081 (§18).

## 17. Nghiệm thu giai đoạn 7 – Phê duyệt phiên bản dự toán, khóa, so sánh đầy đủ, kiểm tra QS chỉ đọc (18/12/2026)

Phạm vi: chỉ dự toán. Không thêm chức năng thi công. Tái dùng luồng phê duyệt `wf` hiện có (không tạo cơ chế duyệt mới),
tái dùng màn so sánh của giai đoạn 2 và tra cứu định mức của giai đoạn 3.

### 17.1 Thiết kế

**Migration V080** (`database/migrations/V080__estimate_version_review.sql`, rollback `database/rollback/V080__estimate_version_review.down.sql`).
Không thêm bảng (SchemaGuard vẫn 349).

- `est.Boq` thêm 7 cột tiền tố `Review…` (tránh trùng tên cột trong các truy vấn join sẵn có): `ReviewInstanceId`, `ReviewSubmittedBy/At`,
  `ReviewApprovedBy/At`, `ReviewApprovedTotal`, `ReviewApprovedHash` (SHA-256). Khóa ngoại tới `core.AppUser`, có chỉ mục lọc.
- Trạng thái mới `PENDING_APPROVAL`; ràng buộc `CK_est_Boq_Pending`: chỉ phiên bản thuộc hồ sơ dự toán và có phiên duyệt mới ở trạng thái này.
- Loại chứng từ `ESTIMATE_VERSION`; quy trình mặc định một bước (vai trò DIRECTOR) được tạo cho từng doanh nghiệp khi khởi động, cấu hình lại được ở màn Quy trình.
- Rollback: chặn (lỗi 50080) nếu còn phiên duyệt `ESTIMATE_VERSION`, phiên bản chờ duyệt hoặc dữ liệu `Review…`. Sau khi dọn: gỡ chỉ mục, ràng buộc,
  khóa ngoại, cột, khôi phục ràng buộc trạng thái cũ, rồi `DELETE dbo.SchemaVersion WHERE Version = 80`. Định nghĩa quy trình đã tạo được giữ lại.

**Quy trình duyệt phiên bản** (`EstimateReviewService`, `EstimateVersionHandler`)

- Phiên bản trong hồ sơ dự toán: **Trình duyệt** → `PENDING_APPROVAL` (khóa sửa: lưu dòng, phân tích đơn giá, diễn giải KL đều bị `BOQ_LOCKED`).
  Không trình được BOQ rỗng (`BOQ_EMPTY`) hay BOQ ngoài hồ sơ (`NOT_IN_DOSSIER`).
- Nút duyệt trực tiếp cũ bị chặn với phiên bản trong hồ sơ (`USE_REVIEW`, 422); BOQ ngoài hồ sơ giữ nguyên cách duyệt cũ (không phá nghiệp vụ đang chạy).
- Người trình không được duyệt (quy trình loại người trình khỏi danh sách người duyệt; xử lý duyệt kiểm tra lại, trả 403).
- Duyệt → `APPROVED`, khóa, lưu tổng tiền và **dấu vân tay** SHA-256 tính trong SQL trên toàn bộ dòng (khối lượng, đơn giá, định mức, nguồn giá, hệ số…),
  hao phí phân tích đơn giá và diễn giải khối lượng. Thẻ phê duyệt so dấu vân tay hiện tại với lúc duyệt: **khớp** / **không khớp** (phát hiện sửa
  trực tiếp CSDL ngoài ứng dụng). Từ chối / trả lại / hủy → về `DRAFT`. Mọi bước ghi audit; cập nhật có điều kiện, xung đột → 409 `CONCURRENT_CHANGE`.

**So sánh đầy đủ** (mở rộng `BoqSheetService.Compare`, không tạo màn mới)

- Mỗi dòng: loại thay đổi (khối lượng, đơn giá, nội dung, ĐVT, loại dòng, mã hiệu, định mức, nguồn giá, phân tích đơn giá, diễn giải KL),
  định mức A → B, số dòng diễn giải, chênh lệch hao phí từng tài nguyên.
- Tổng theo hạng mục gốc và theo yếu tố chi phí (vật liệu / nhân công / máy từ phân tích; dòng không phân tích tách riêng). Lọc theo loại thay đổi.

**Kiểm tra QS chỉ đọc** (`EstimateQsService`, nút "Kiểm tra QS" trên bảng dự toán)

- Quy tắc xác định (độ tin cậy 100 %): mã hiệu khác định mức, định mức / bộ giá / văn bản hết hiệu lực, tổng phân tích ≠ đơn giá,
  phân tích rỗng, KL ≠ diễn giải, định mức bị điều chỉnh, giá tài nguyên nhập tay, hao phí bằng 0. Mỗi phát hiện ghi căn cứ.
- Gợi ý định mức (tùy chọn, cần quyền xem thư viện): tra trong thư viện **đã nhập** của doanh nghiệp, tối đa 20 dòng, điểm ≥ 0,5, kèm độ tin cậy.
  Hệ thống không tự sinh định mức / giá và **không sửa dự toán**.
- Hai công cụ AI chỉ đọc: `est.qs_review`, `est.version_compare` (quyền `est.boq.view`, mức rủi ro READ).

### 17.2 Trước / sau

| Hạng mục | Trước | Sau |
|---|---|---|
| Duyệt phiên bản trong hồ sơ dự toán | Một nút "Duyệt BOQ", người lập tự duyệt được | Trình duyệt qua quy trình `ESTIMATE_VERSION`, người trình không tự duyệt, khóa khi chờ duyệt |
| Bằng chứng nội dung đã duyệt | Không có | Tổng tiền + dấu vân tay SHA-256, cảnh báo khi nội dung đổi sau duyệt |
| So sánh phiên bản | KL, đơn giá, thành tiền từng dòng | Thêm loại thay đổi, định mức, nguồn giá, hao phí, diễn giải KL, theo hạng mục, theo yếu tố chi phí, lọc |
| Soát xét QS | Thủ công | Danh sách phát hiện có căn cứ + gợi ý định mức từ thư viện đã nhập, chỉ đọc |

### 17.3 Kiểm thử đã chạy

| Bộ | Kết quả |
|---|---|
| Backend toàn bộ (`dotnet test`) | **894/894**. Thêm 6 unit `EstimateReviewUnitTests`, 2 tích hợp `EstimateReviewTests`; các test cũ duyệt BOQ trong hồ sơ chuyển sang duyệt qua quy trình. |
| — tích hợp | `USE_REVIEW`, `BOQ_EMPTY`; trình → chờ duyệt, sửa / trình lại bị khóa; trả lại → nháp; duyệt → khớp; sửa SQL trực tiếp → không khớp, hoàn lại → khớp; v2: so sánh diễn giải / đơn giá / hạng mục / yếu tố; QS chỉ đọc; `NOT_IN_DOSSIER`; người vừa QS vừa giám đốc không nhận việc duyệt của chính mình. Công cụ AI đăng ký mức READ. |
| `SchemaGuardTests` | 349 bảng; cột khóa ngoại mới có chỉ mục |
| Rollback V080 (CSDL bản sao) | Có dữ liệu: bị chặn (50080). Dọn dữ liệu thử: down OK (0 cột `Review…`, ràng buộc trạng thái cũ). Up lại OK (7 cột, 3 chỉ mục). Bản sao đã xóa. |
| Frontend `tsc`, `eslint`, `vite build` | Sạch |
| Vitest | **552/552** (thêm 5: thẻ phê duyệt khớp / không khớp, trình duyệt, ẩn khi ngoài hồ sơ, hộp kiểm tra QS) |
| E2E `web/e2e/estimate-review.e2e.cjs` | Đạt: duyệt trực tiếp bị chặn → trình trên giao diện → chờ duyệt, bảng chỉ xem → giám đốc (người dùng thử) duyệt qua quy trình → khớp dấu vân tay → v2 đổi giá → so sánh theo hạng mục / yếu tố / lọc → kiểm tra QS không đổi dự toán → điện thoại không tràn ngang. |
| E2E hồi quy | `estimation`, `estimate-analysis`, `estimate-report`, `internal-bid-floor`, `estimate`, `tenders`: đạt. `estimation` cần sửa bộ chọn: đếm `tbody tr` của cả trang nay gồm hai bảng tổng mới (theo hạng mục, theo yếu tố), đã thu hẹp về bảng chi tiết – không phải lỗi nghiệp vụ. |

Dữ liệu thử có tiền tố `E2E`, không phải định mức, giá hay tỷ lệ thật.

### 17.4 Còn lại / ghi chú

- Phiên bản đã duyệt **trước V080** không có dấu vân tay (hiển thị "chưa có"); không tự tính bù vì không chứng minh được nội dung lúc duyệt.
- Kiểm tra QS là quy tắc xác định + tra cứu thư viện, không dùng mô hình ngôn ngữ để sinh định mức / giá. Quy tắc "KL ≠ diễn giải" chỉ xảy ra với dữ liệu
  nhập ngoài ứng dụng (giao diện / API đã khóa KL theo diễn giải), nên chỉ có unit test.
- Quy trình mặc định một bước; nhiều cấp cấu hình ở màn Quy trình như các chứng từ khác.

### 17.5 Hồi quy toàn hệ thống trước khi bàn giao (18/12/2026)

| Bộ | Kết quả |
|---|---|
| Backend `dotnet test` | 894/894 |
| Vitest, `tsc`, `eslint`, `vite build` | 552/552, sạch |
| **Toàn bộ 62 E2E** | **62/62 đạt** sau khi sửa 2 test (không sửa mã sản phẩm): |
| — `ap-invoice-lines` | Bộ chọn `getByLabel('Dự án')` trùng với ô tick "Hàng hóa / dịch vụ ngoài hợp đồng / dự án" thêm sau này → chọn theo vai trò combobox. |
| — `analytics` | CSDL dev đã dùng 211.042 / 200.000 token AI trong tháng qua nhiều lần chạy thử, hệ thống chặn **đúng** (hết ngân sách). Test nay đặt hạn mức cao hơn mức đã dùng trước khi kiểm tra kết nối. |
| — `security`, `security-dast` | Theo thiết kế chạy trên cổng API (API phục vụ bản web đã build), không qua máy chủ Vite: đạt cả hai (1.145 thao tác từ chối người ẩn danh, token giả 401, header bảo mật, QR / passkey / TOTP). |

Khi chạy cả bộ E2E liên tục trên máy dev, giới hạn tần suất được nâng **chỉ bằng biến môi trường của tiến trình API dev**
(`RateLimit__AuthPerMinute`, `RateLimit__PerMinute`); cấu hình trong mã nguồn và production giữ nguyên.

## 18. V081 – Mọi phê duyệt dự toán / dự thầu theo quy trình nhiều bước (18/12/2026)

**Giả định (cập nhật V093):** yêu cầu "duyệt theo quy trình được setup nhiều bước như HrOnline". Tài liệu đối chiếu nay là **HrOnline v2 `docs/architecture/WORKFLOW_ARCHITECTURE.md`** (chỉ tài liệu kiến trúc; không có mã giao diện HrOnline nên **không khẳng định giống về hình thức**, không dùng nhận diện thương hiệu HrOnline). Phần khớp và phần còn thiếu: xem §18a.

### Trước / sau

| Chứng từ | Trước V081 | Sau V081 |
|---|---|---|
| BOQ độc lập | `POST /api/boqs/{id}/approve`, một cấp | Thẻ *Phê duyệt BOQ* → trình `ESTIMATE_VERSION` (có dấu vân tay nội dung như phiên bản hồ sơ) |
| Dự toán (`est.Estimate`) | `approve` / `reject` một cấp | `POST /api/estimates/{id}/submit` → `COST_ESTIMATE`; trạng thái `PENDING_APPROVAL`; duyệt lại kiểm tra BOQ đã duyệt và dự toán không cũ |
| Quyết định dự thầu / không dự thầu | `tnd.bid.approve` quyết ngay | Người chấm (`tnd.bid.evaluate`) đề xuất → `BID_DECISION`; duyệt → `DECIDED` |
| Giá sàn & ngoại lệ | `approve` / `reject` một cấp | `BID_FLOOR`; duyệt giá sàn mới tự hủy các ngoại lệ còn chờ (wf `CANCELLED`, báo người đề xuất) |

### Engine
- Loại người duyệt mới `PARENT_DEPARTMENT_HEAD` (trưởng đơn vị cấp trên). `REQUESTER_MANAGER` nay đi ngược cây phòng ban: trưởng phòng của người trình; nếu người trình chính là trưởng phòng thì lên trưởng đơn vị cha (tối đa 20 cấp, bỏ qua người bị khóa).
- Cờ bước `SkipIfApproved`: người duyệt của bước đã duyệt ở bước trước → bước tự duyệt, lịch sử `AUTO_APPROVE` (người thực hiện để trống, có ghi chú).
- Không tìm được người duyệt (sau khi loại người trình) → 422 `NO_APPROVER`, chứng từ giữ nguyên nháp.
- Mỗi loại chứng từ mới có quy trình mặc định 1 bước (vai trò DIRECTOR); quản trị cấu hình thêm bước ở *Cấu hình quy trình*.

### Migration & rollback
- `V081__multilevel_approvals.sql`: `wf.WorkflowStep.SkipIfApproved`; CHECK loại người duyệt và hành động lịch sử; `tnd.BidFloor.WorkflowInstanceId`, `tnd.BidEvaluation.WorkflowInstanceId` + trạng thái `PENDING_APPROVAL`; nới CHECK chờ duyệt của `est.Boq`; chỉ mục.
- Rollback `database/rollback/V081__multilevel_approvals.down.sql`: chặn (50081) khi đã có dữ liệu dùng tính năng mới; sau đó `DELETE dbo.SchemaVersion WHERE Version = 81`. Đã thử trên CSDL dựng mới: down → up → down (chạy lại được).

### Kiểm tra
- `MultiLevelApprovalTests`: hai cấp theo cây phòng ban; trưởng phòng tự trình → bước 1 lên trưởng khối, bước 2 `AUTO_APPROVE`; thiếu trưởng khối → `NO_APPROVER`.
- Toàn bộ backend 896/896; Vitest 555/555; E2E thương mại, dự toán, giá sàn, dự thầu và các luồng liên quan chạy lại đạt.

## 18a. V093 – Đối chiếu quy trình duyệt với HrOnline v2 WORKFLOW_ARCHITECTURE.md (18/12/2026)

Tham chiếu duy nhất: HrOnline v2 `docs/architecture/WORKFLOW_ARCHITECTURE.md`. Mọi thay đổi là **bổ sung, tương thích ngược**: định nghĩa cũ chạy như trước, instance đang chạy giữ phiên bản định nghĩa đã ghim (`DefinitionId`).

### Đã khớp
| Mục trong tài liệu HrOnline v2 | Conbase |
|---|---|
| Định nghĩa có phiên bản, instance ghim phiên bản | Lưu là tạo phiên bản mới; instance giữ `DefinitionId` (có từ trước, có test) |
| Bước tuần tự, mode ANY / ALL | Có từ trước |
| Mode QUORUM (n người) | **Mới** – `QuorumCount` 1..50, chỉ cho bước theo vai trò; không đủ người → 422 `QUORUM_UNREACHABLE` |
| Người duyệt `lineManager(level n)` | **Mới** – `LINE_MANAGER` cấp 1..5 theo cây phòng ban (cấp 1 = `REQUESTER_MANAGER`); bỏ người trình, trùng trưởng đơn vị chỉ tính một lần |
| Người duyệt theo vai trò / người cụ thể / trưởng đơn vị | `ROLE`, `USER`, `REQUESTER_MANAGER`, `PARENT_DEPARTMENT_HEAD`, `PROJECT_MANAGER` |
| Điều kiện theo bước (skip khi sai) | **Mới** – chỉ trường trong danh sách trắng (giá trị chứng từ, dự án, phòng ban người trình, trường do handler khai báo – vd. loại dự toán); toán tử `=, ≠, >, ≥, <, ≤, thuộc`; nối AND; kiểm tra khi lưu; hiển thị câu dễ đọc. Không có biểu thức tự do. Bước bị bỏ ghi lịch sử `SKIP` kèm lý do |
| Ảnh chụp dữ liệu khi trình | **Mới** – `SubjectSnapshotJson` lưu khi định nghĩa có bước điều kiện; điều kiện đánh giá trên ảnh chụp |
| Tùy chọn bước: bắt buộc lý do khi từ chối, cho trả lại, cho ủy quyền | **Mới** `RequireCommentOnReject`, `AllowReturn` (mặc định bật = hành vi cũ); `AllowDelegate` có từ trước |
| Ngưỡng giá trị, SLA, nhắc, leo thang lên vai trò, ủy quyền, hủy, trả về người trình, `SkipIfApproved`, bốn mắt | Có từ trước |
| Chống tranh chấp khi hai người cùng duyệt | **Mới** – khóa instance rồi task; đóng task bằng `UPDATE … WHERE Status='PENDING' AND RowVersion=@rv` → người thua nhận 409 `TASK_CLOSED` |
| Mô phỏng | **Mới** – chọn loại chứng từ + giá trị mẫu, hoặc một chứng từ có sẵn → tuyến duyệt, lý do bỏ bước, người duyệt sau ủy quyền, SLA; không ghi dữ liệu |
| Hộp duyệt thống nhất | **Mới** – huy hiệu SLA (còn lại / quá hạn, dạng chữ), lọc loại chứng từ + quá hạn, duyệt hàng loạt (mỗi task xử lý độc lập, trả kết quả từng mục; từ chối hàng loạt bắt buộc lý do) |

### Còn thiếu (ngoài phạm vi lần này)
- ~~Canvas đồ thị kéo thả, node điều kiện rẽ nhánh~~ → đã làm ở V094 (§18b); node song song tách/nhập, set-field, gọi API, chờ, quy trình con.
- Webhook / outbox sự kiện ra ngoài; duyệt một chạm qua email hoặc push.
- Lịch làm việc cho SLA (giờ hành chính, ngày nghỉ); `onTimeout` tự từ chối; leo thang lên quản lý trực tiếp.
- ~~Trả lại bước trước~~ (V095 §18c); người duyệt theo chức danh, theo giá trị trường, theo biểu thức.
- Phạm vi theo pháp nhân / nhóm nhân viên (Conbase dùng công ty / chi nhánh / dự án).
- QUORUM: một người từ chối là kết thúc instance (chưa có ngưỡng từ chối riêng).

### Migration & rollback
- `V093__workflow_design_alignment.sql`: cột `wf.WorkflowStep.ManagerLevel, QuorumCount, ConditionJson, ConditionText, AllowReturn, RequireCommentOnReject`; `wf.WorkflowInstance.SubjectSnapshotJson`; CHECK loại người duyệt (+`LINE_MANAGER`), mode (+`QUORUM`), cấp quản lý, quorum, JSON hợp lệ, hành động lịch sử (+`SKIP`). Không thêm bảng.
- Rollback `database/rollback/V093__workflow_design_alignment.down.sql`: chặn (50093) khi đã có dữ liệu dùng tính năng mới. Đã thử trên bản sao: up chạy lại → down bị chặn → dọn dữ liệu → down → down chạy lại → up.

### Kiểm tra
- `WorkflowRulesTests` (unit: điều kiện, cấp quản lý, quorum), `WorkflowDesignTests` (integration: line manager + điều kiện + quorum với hai người duyệt đồng thời – một thắng; thiết kế sai bị từ chối; tương thích ngược + ghim phiên bản; mô phỏng không ghi dữ liệu; lọc hộp duyệt + duyệt hàng loạt có lỗi từng mục).
- Vitest `workflowDesign.test.tsx`; E2E `web/e2e/workflow-hronline.e2e.cjs` (thiết kế, mô phỏng, hộp duyệt trên máy tính và điện thoại).

## 18b. V094 – Thiết kế quy trình duyệt dạng sơ đồ (18/12/2026)

Yêu cầu: thiết kế lại màn hình thiết lập quy trình duyệt theo kiểu sơ đồ kéo thả (nút Bắt đầu → Điều kiện → Bước duyệt → Đã duyệt), tham khảo HrOnline v2 `WORKFLOW_ARCHITECTURE.md` (GraphJson, React Flow, bảng thuộc tính, mô phỏng tô đường đi). Giao diện là của Conbase (màu thương hiệu ConBase), không sao chép nhận diện của sản phẩm khác.

### Mô hình
- `wf.WorkflowDefinition.GraphJson` lưu sơ đồ `{nodes, edges}`. Loại nút: `start` (đúng 1), `approval` (một cấp duyệt – đủ tùy chọn của V093: vai trò / người / quản lý cấp n / ANY-ALL-QUORUM / SLA / leo thang / ủy quyền / trả lại / bắt buộc lý do), `condition` (1..10 nhánh xét theo thứ tự, mỗi nhánh nhiều điều kiện nối AND – cùng danh sách trắng trường/toán tử V093; nhánh đầu tiên thỏa thì đi; không khớp → đường “Trường hợp khác” nếu có), `notify` (thông báo trong ứng dụng tới người trình / vai trò trong phạm vi / người cụ thể, đi tiếp ngay, lịch sử `NOTIFY`), `approved`, `rejected`.
- Quy tắc kiểm tra khi lưu (máy chủ, `GraphRules.Validate`): không vòng lặp, mọi nút đi được từ Bắt đầu, mỗi đầu ra đúng một đường nối (trừ “Trường hợp khác” – tùy chọn), không nối vào Bắt đầu, có ≥ 1 bước duyệt và ≥ 1 nút Đã duyệt; tối đa 80 nút, 200 đường nối, 30 bước duyệt. Sơ đồ không song song (một chứng từ đi đúng một đường).
- Mỗi nút duyệt vẫn được lưu thành một dòng `wf.WorkflowStep` (cột mới `NodeId`), đánh số theo thứ tự tô-pô (hòa thì theo vị trí) → hộp duyệt, SLA, ủy quyền, báo cáo dùng lại nguyên cơ chế cũ.
- Khi trình: tính đường đi một lần trên ảnh chụp dữ liệu (`SubjectSnapshotJson`), lưu `wf.WorkflowInstance.RouteJson` (danh sách nút). Không có nhánh phù hợp và không có “Trường hợp khác” → 422 `NO_BRANCH`; đi tới nút Không duyệt → 422 `ROUTE_REJECTED` (chứng từ giữ nguyên trạng thái nháp); đường đi không qua bước duyệt nào → `NO_APPLICABLE_STEP`.
- Duyệt: đi tiếp theo đường nối; từ chối / trả lại kết thúc yêu cầu như trước. Định nghĩa dạng danh sách cũ (`GraphJson` NULL) chạy như cũ; mở bằng trình thiết kế thì được chuyển thành sơ đồ tương đương (bước có điều kiện → nút điều kiện + “Trường hợp khác” bỏ qua bước), lưu là tạo phiên bản mới.

### Màn hình `/admin/workflows/:id` (`new` = tạo mới)
- Bên trái: bảng nút (Bước duyệt, Điều kiện, Gửi thông báo, Đã duyệt, Không duyệt) – kéo vào sơ đồ, hoặc bấm để chèn ngay sau nút đang chọn (nút đã nối thì nút mới được chèn vào giữa đường nối).
- Giữa: canvas React Flow (`@xyflow/react`, MIT), luồng từ trên xuống, nhánh điều kiện tỏa trái → phải theo thứ tự xét; nối dây bằng kéo; Delete xóa nút/dây (không xóa được Bắt đầu); Hoàn tác / Làm lại; Sắp xếp tự động; phóng to/thu nhỏ.
- Bên phải: bảng thuộc tính theo nút đang chọn; không chọn gì → Thông tin chung (mã, tên, loại chứng từ, phạm vi, ưu tiên, khoảng giá trị) + danh sách lỗi sơ đồ bằng chữ (bấm để tới nút). Mỗi đầu ra có ô chọn “Bước tiếp theo” – thao tác được hoàn toàn bằng bàn phím, không cần kéo dây.
- Mô phỏng bản nháp: kết quả có “Đường đi trên sơ đồ” (kèm nhánh đã đi) và tô cam đường đi trên canvas, làm mờ phần còn lại (“Bỏ tô”).
- Phiên bản đã tắt mở ở chế độ chỉ xem. Rời trang khi còn thay đổi chưa lưu phải xác nhận.
- Danh sách quy trình: hiện tên dự án / chi nhánh (thay cho “Dự án #id”), tóm tắt “Sơ đồ · n bước duyệt · m điều kiện”, nút “Sửa sơ đồ” / “Xem sơ đồ”.
- Điện thoại: ba vùng xếp chồng, không tràn ngang (E2E kiểm tra).

### Migration & rollback
- `V094__workflow_graph_designer.sql`: `wf.WorkflowDefinition.GraphJson` (+CHECK ISJSON), `wf.WorkflowStep.NodeId`, `wf.WorkflowInstance.RouteJson` (+CHECK ISJSON), CHECK hành động lịch sử thêm `NOTIFY`. Không thêm bảng; chạy lại được.
- Rollback `database/rollback/V094__workflow_graph_designer.down.sql`: chặn (THROW 50094) khi còn định nghĩa dạng sơ đồ, yêu cầu đã định tuyến hoặc lịch sử `NOTIFY`. Đã thử trên bản sao DB dev: down bị chặn → dọn dữ liệu trên bản sao → down → down chạy lại → up. Chạy bằng `sqlcmd -b -I`.

### Kiểm tra
- Unit `WorkflowGraphTests` (24: thứ tự bước, định tuyến, 18 kiểu sơ đồ sai); integration `WorkflowDesignTests` (sơ đồ: vòng lặp bị từ chối 400, đánh số bước, định tuyến theo nhánh, thông báo, `ROUTE_REJECTED`, mô phỏng). Toàn bộ backend: 1168/1168.
- Vitest `workflowGraph.test.ts` (mô hình, bố cục), `workflowDesigner.test.tsx` (màn hình, danh sách, đường đi mô phỏng).
- E2E `web/e2e/workflow-hronline.e2e.cjs`: vẽ sơ đồ 3 bước 2 điều kiện bằng giao diện (bấm bảng nút, ô chọn, kéo dây, kéo-thả nút, phím Delete), mô phỏng + tô đường đi, lưu, mở lại, điện thoại; rồi duyệt thật 2 BOQ qua hộp duyệt (trưởng phòng, hội đồng 2/3 trên điện thoại).

### Giới hạn
- ~~Nhánh song song, email/push, trả lại bước trước~~ → đã làm ở V095 (§18c). Còn chưa có nhánh song song (tách/nhập), set-field, gọi API, chờ, quy trình con; thông báo chỉ trong ứng dụng (chưa email/push); trả lại bước trước chưa có.

## 18c. V095 – Nhánh song song, trả về bước trước, thông báo email / đẩy (18/12/2026)

Yêu cầu: bỏ ba giới hạn của V094 – nhánh song song, thông báo qua email/push (trước chỉ trong ứng dụng), trả lại về bước trước.

### Nhánh song song
- Nút mới `parallel` (“Song song”, 2..10 nhánh có tên, không có điều kiện) và `join` (“Gộp nhánh”). Mọi nhánh chạy cùng lúc; nút Gộp nhánh chỉ đi tiếp khi **mọi** nhánh đã tới nó.
- Kiểm tra khi lưu (máy chủ): không nối thẳng Song song → Gộp nhánh; vùng giữa hai nút không chứa nút kết thúc và không lồng Song song khác; mọi nhánh gặp nhau ở đúng một Gộp nhánh; không có đường nối từ ngoài vào giữa vùng; Gộp nhánh chỉ nhận đường nối từ trong vùng; mỗi Gộp nhánh thuộc đúng một Song song. Trong nhánh được dùng Điều kiện, Bước duyệt, Gửi thông báo.
- Trạng thái đường đi (`RouteJson`, nay `nvarchar(max)`) đổi sang `{"nodes":[…],"edges":[[a,b]…],"done":[…]}`: nút sẵn sàng khi chưa xong và mọi nút nguồn của các đường nối đã đi tới nó đều xong. Bắt đầu / Điều kiện / Song song / Gộp nhánh đi qua ngay; Gửi thông báo gửi rồi đi tiếp; Bước duyệt tạo việc (hoặc tự duyệt nếu `SkipIfApproved`); tới Đã duyệt là kết thúc. Yêu cầu đang chạy theo định dạng V094 (danh sách nút) vẫn được đọc (các nút trước bước hiện tại coi là xong).
- Hộp duyệt: mỗi nhánh có việc riêng, cùng lúc; từ chối ở một nhánh kết thúc yêu cầu như trước.

### Trả về bước trước
- Hành động mới `RETURN_PREVIOUS` (“Trả về bước trước”) – bắt buộc lý do, bước phải bật “Cho phép trả lại” (`RETURN_NOT_ALLOWED`).
- Bước đích: quy trình danh sách → bước gần nhất phía trước có lượt duyệt `APPROVED` còn hiệu lực; sơ đồ → đi ngược theo đường đã đi, qua nút Điều kiện / Gửi thông báo; gặp Song song / Gộp nhánh → 422 `RETURN_ACROSS_PARALLEL` (không trả về xuyên nhánh song song); không có bước trước → 422 `RETURN_NO_PREVIOUS` (dùng “Trả lại” để trả người trình).
- Hiệu ứng (một giao dịch): việc của người trả → `RETURNED`, việc cùng bước của người khác → `SKIPPED`; lượt duyệt cũ của bước hiện tại và bước đích được đánh dấu `wf.WorkflowTask.IsSuperseded = 1` (giữ để đối chiếu, không còn tính); lịch sử `RETURN_PREVIOUS` “Trả về bước N – tên: lý do”; bước đích được kích hoạt lại (không tự duyệt bỏ qua), người duyệt nhận thông báo “Trả về để duyệt lại: …”.
- Dòng thời gian: lượt cũ hiện mờ, gạch tên, ghi “(lượt trước – đã trả về)”.

### Thông báo email / đẩy
- Trong ứng dụng: như cũ, luôn bật.
- Email: người dùng tự bật ở **Cá nhân → Thông báo** (tùy chọn `notify.channels` = `{"emailApproval": true}`, mặc định tắt) → nhận email khi có chứng từ chờ mình duyệt, khi được ủy quyền và khi yêu cầu mình trình được duyệt/từ chối/trả lại. Nút “Gửi thông báo” trên sơ đồ có ô “Gửi email” (gửi cho người nhận có email, không cần tự bật). Email là văn bản thuần, chỉ tiêu đề + tóm tắt, **không kèm đường dẫn đăng nhập**; đi qua hàng đợi `core.OutboxMessage` (kênh `EMAIL`) như các email khác.
- Đẩy (Web Push, chuẩn RFC 8291 aes128gcm + RFC 8292 VAPID ES256, chỉ dùng thư viện mã hóa có sẵn của .NET – không thêm thư viện): người dùng bật **trên từng trình duyệt** (Cá nhân → Thông báo → “Bật trên thiết bị này”). Đăng ký lưu ở `core.PushSubscription` (tối đa 10 thiết bị/người, quá thì thu hồi thiết bị cũ nhất `REPLACED`); chỉ nhận endpoint `https` thuộc dịch vụ đẩy trong danh sách cho phép (`Push:AllowedHosts`: FCM, Mozilla, Windows, Apple). Đăng xuất gỡ đăng ký của trình duyệt đó.
- Gửi: hàng đợi `OutboxMessage` kênh `PUSH`, `PushDispatcher` (dịch vụ nền) giữ lô 50 tin/lần; 2xx → `SENT`; 404/410 → thu hồi thiết bị `EXPIRED`; 429/408/5xx/lỗi mạng → thử lại có giãn cách, tối đa 5 lần; 4xx khác → đếm lỗi, 5 lần → thu hồi `FAILED`. `LastError` chỉ ghi mã trạng thái; khóa và nội dung không ghi log. Nội dung đẩy: tiêu đề + tóm tắt + đường dẫn trong trang (`/approvals`, `/notifications`); service worker `public/sw.js` chỉ hiển thị thông báo và mở trang cùng origin – không cache, không chặn request.
- Audit: `PUSH_SUBSCRIBE` / `PUSH_UNSUBSCRIBE` (chỉ ghi tên máy chủ dịch vụ đẩy, không ghi endpoint/khóa).

### Migration & rollback
- `V095__workflow_parallel_return_push.sql`: `wf.WorkflowTask.IsSuperseded`; `wf.WorkflowInstance.RouteJson` → `nvarchar(max)`; CHECK hành động lịch sử + `RETURN_PREVIOUS`; CHECK kênh outbox + `PUSH`; chỉ mục `IX_core_OutboxMessage_Pending`; bảng mới `core.PushSubscription` (SchemaGuard 379). Chạy lại được.
- Rollback `database/rollback/V095__workflow_parallel_return_push.down.sql`: chặn (THROW 50095) khi còn sơ đồ có Song song/Gộp nhánh, yêu cầu theo định dạng đường đi mới, lượt duyệt bị thay thế, lịch sử `RETURN_PREVIOUS`, tin `PUSH` hoặc thiết bị đã đăng ký. Đã thử trên bản sao DB dev: down bị chặn (50095) → dọn dữ liệu trên bản sao → down → down chạy lại → kiểm tra cột/bảng/CHECK đã về V094 → up.

### Kiểm tra
- Unit `WorkflowParallelAndPushTests` (kiểm tra vùng song song, định tuyến, đọc/ghi trạng thái đường đi + định dạng cũ, kiểm tra đăng ký đẩy, mã hóa/giải mã aes128gcm, JWT VAPID), `WorkflowGraphTests`.
- Integration `WorkflowDesignTests` (song song chạy đồng thời + gộp; trả về bước trước trên danh sách và trên sơ đồ; đăng ký thiết bị + tin đẩy vào hàng đợi), `PushDispatchTests` (bộ gửi chạy bằng tài khoản runtime với dịch vụ đẩy giả: tiêu đề aes128gcm/VAPID, giải mã được nội dung, 2xx → `SENT`, 410 → thiết bị `EXPIRED`, không còn thiết bị → `FAILED`).
- Vitest `workflowGraph.test.ts` (+4: nút Song song/Gộp nhánh, chuyển đổi qua lại, cờ email/đẩy).
- E2E `web/e2e/workflow-v095.e2e.cjs`: sơ đồ quản lý → kiểm tra → song song (Kỹ thuật | Tài chính) → gộp; trả về bước trước bằng giao diện (bắt buộc lý do), dòng thời gian, duyệt lại; hai nhánh có việc cùng lúc, trả về trong nhánh bị chặn; duyệt hết → BOQ đã duyệt; tab Thông báo trên điện thoại.

### Giới hạn
- Không trả về xuyên vùng song song; không lồng song song; trong nhánh song song không dùng Đã duyệt / Không duyệt.
- Thông báo đẩy cần HTTPS và khóa VAPID cấu hình ở máy chủ; iPhone/iPad cần thêm trang vào Màn hình chính (iOS 16.4+). Chưa có duyệt một chạm từ email/đẩy (phải mở ứng dụng để duyệt).


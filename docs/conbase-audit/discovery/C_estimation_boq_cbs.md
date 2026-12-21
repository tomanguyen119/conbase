# Agent 03 – Dự toán, BOQ & CBS: rà soát mã nguồn thực tế

Phạm vi: chỉ đọc. Có đối chiếu với docs/19 và docs/18, nhưng mọi kết luận đều dựa trên mã nguồn: `src/Conbase.Application/Estimates/*`, `Finance/Budgets.cs`, các repository `src/Conbase.Infrastructure/Repositories/{Estimate,Analysis,CalcTemplate,EstimateSnapshot,Finance,CostIntelligence}Repository.cs`, migration V002/V061/V075–V080, web `modules/estimation`.
Tôi không chạy test, không build và không chạy DB. Vì vậy không có kết luận PASS nào dựa trên thực thi. Phần "Bug" bên dưới được suy ra bằng cách đọc mã và đi theo luồng dữ liệu.

Ký hiệu trạng thái: **CÓ ĐỦ**, **MỘT PHẦN**, **CHƯA CÓ**.

---

## 1. Thư viện định mức, đơn giá, tài nguyên

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 1.1 | Văn bản pháp lý (ngày hiệu lực, thay thế, sửa đổi, người xác nhận) | CÓ ĐỦ | V076 `est.LegalDocument`; `Library.cs:154-222` (Verify bắt buộc có EffectiveFrom, :191) | — |
| 1.2 | Bộ định mức 4 nguồn (GOVERNMENT/LOCAL/ENTERPRISE/PROJECT), kế thừa, DRAFT→PUBLISHED→RETIRED | CÓ ĐỦ | V076 `est.NormSet/Norm/NormComponent`; `Library.cs:396-470`; bộ Nhà nước/địa phương đã phát hành thì chỉ đọc (service `Library.cs:119` + trigger V076:273) | Bộ ENTERPRISE/PROJECT **đã PUBLISHED vẫn sửa trực tiếp được** (`NormSetEditable`, Library.cs:119). Không có phiên bản định mức: sửa xong là ghi đè, chỉ còn lại audit. |
| 1.3 | Tài nguyên VL/NC/M/Nhiên liệu/Vật tư phụ/Khác, liên kết mat.Material, nhiên liệu/ca máy | MỘT PHẦN | V076 `est.Resource` (FuelResourceId, FuelPerShift) | **Không có engine tính giá ca máy** (khấu hao, sửa chữa, nhiên liệu, thợ lái) và không có engine tính đơn giá nhân công theo cấp bậc. Giá chỉ được nhập tay hoặc import. FuelPerShift chỉ dùng để hiển thị dòng nhiên liệu dẫn xuất trong báo cáo (EstimateReports.cs:305-308). |
| 1.4 | Hao hụt vật liệu (wastage) | **CHƯA CÓ** | grep `waste/hao hụt/LossRate` trong `est.*` không có kết quả. `est.NormComponent` chỉ có `Consumption` (V076) | Không tách định mức hao phí thuần với tỷ lệ hao hụt thi công. Người dùng phải tự gộp hao hụt vào hao phí. |
| 1.5 | Bộ giá 5 nguồn, kỳ áp dụng (PeriodFrom/To), tỉnh/khu vực, NCC | MỘT PHẦN | V076 `est.PriceSet` (PeriodFrom/To), `est.ResourcePrice` (VatPct) | Khi tra giá, `ResolvePricesAsync` (AnalysisRepository.cs:54-65) **không xét PeriodFrom/PeriodTo, không xét Status**, chỉ xét thứ tự ưu tiên. Kỳ hiệu lực chỉ được cảnh báo trong QS review. Bộ giá ARCHIVED vẫn được dùng khi reprice (PlanRepriceAsync lấy PriceSources mà không lọc trạng thái). `ResourcePrice.VatPct` lưu nhưng **không dùng** trong tính toán và không có cờ "giá đã gồm/chưa gồm VAT". |
| 1.6 | Phiên bản và hiệu lực bộ giá | CÓ ĐỦ (theo cơ chế "bộ mới") | Bộ giá đã phát hành thì chỉ đọc (Library.cs:882), muốn điều chỉnh phải sao chép thành bộ mới | — |
| 1.7 | Nguồn dữ liệu do doanh nghiệp khai báo, không ghi cứng giá trị pháp lý ở backend | CÓ ĐỦ (backend) / **vi phạm ở UI** | Header V076 ghi "No data is written"; `EstimateCalculator.SkeletonLines()` không có rate (EstimateCalculator.cs:196) | **UI ghi cứng tỷ lệ**: `web/src/modules/estimation/EstimateCalcDialogs.tsx:15` `COMPAT_DEFAULTS = { oh: '6,5', profit: '5,5', vat: '8' }`. Các số này trùng với tỷ lệ CPC/TNCTTT trong TT 11/2021 và mức VAT giảm 8%, được điền sẵn cho mọi dự toán, có cả test khẳng định (`web/src/__tests__/estimateAnalysis.test.ts:106`). Tương tự ở `tenderintel/TenderIntelTabs.tsx:529` (overhead 5, contingency 3, profit 6, vat 8). |
| 1.8 | Import định mức / bộ giá từ Excel, có preview, có tệp mẫu | CÓ ĐỦ | `EstimateLibraryControllers.cs:66-107`; `Library.cs:676-695, 1056-1070` | — |
| 1.9 | Lấy giá từ lịch sử mua hàng | CÓ ĐỦ | `Library.cs:1028` (cấm áp dụng cho bộ GOV_PUBLISHED) | — |

## 2. Lập dự toán, BOQ, phân tích đơn giá, tổng hợp, TMĐT, so sánh, phê duyệt, điều chỉnh, xuất hồ sơ

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 2.1 | Hồ sơ dự toán 7 loại, phương án A/B…, chuỗi phiên bản | CÓ ĐỦ | `EstimateFiles.cs:85-95` | — |
| 2.2 | BOQ dạng cây, diễn giải khối lượng bằng công thức an toàn (decimal) | CÓ ĐỦ | `TakeoffCalculator.cs`, `FormulaEvaluator.cs` | Khối lượng nhập tay **không** được làm tròn theo `QuantityDecimals` (chỉ khối lượng tính từ diễn giải mới được làm tròn, BoqSheet.cs:301). |
| 2.3 | Phân tích đơn giá chi tiết (định mức → hao phí × giá × hệ số) | CÓ ĐỦ (về công thức) | `UnitPriceAnalysis.cs:156-262`; `EstimateCalculator.UnitCost` (:50) | Xem Bug B3 (NormConsumption do client gửi lên) và B5 (không quy đổi đơn vị định mức "100m3" sang "m3"). |
| 2.4 | Tổng hợp kinh phí theo mẫu cấu hình (công thức, tỷ lệ, làm tròn, phiên bản mẫu) | CÓ ĐỦ | `EstimateCalculator.Summarize` (:117-150); `CalcTemplates.cs` (DRAFT→ACTIVE→RETIRED, sửa bằng NewVersion) | Rate truyền vào lúc tính **ghi đè rate của mẫu mà không cần lý do** (Estimates.cs:628; Summarize). Chỉ được ghi vào audit/fingerprint. Không có tùy chọn khóa rate theo văn bản pháp lý. |
| 2.5 | Tổng mức đầu tư (TMĐT) | **MỘT PHẦN, gần như CHƯA CÓ** | Loại hồ sơ INVESTMENT tắt mặc định (EstimateFiles.cs:89) và chỉ là một BOQ | Engine chỉ có 5 đầu vào `T, VL, NC, M, K` (EstimateCalculator.cs:39). **Không có đầu vào riêng** cho chi phí thiết bị, bồi thường GPMB, QLDA, tư vấn, chi phí khác, dự phòng khối lượng và dự phòng trượt giá. Không có chỉ số giá. Vì vậy không lập được TMĐT hoặc tổng dự toán đúng cấu trúc. |
| 2.6 | So sánh phương án / phiên bản | CÓ ĐỦ | `CompareEstimatesAsync` (Estimates.cs:584); `BoqSheet.Compare` (:340-470: khối lượng, đơn giá, định mức, thành phần, theo hạng mục và theo yếu tố) | — |
| 2.7 | Phê duyệt (workflow nhiều bước, người lập không được tự duyệt, khóa và fingerprint) | CÓ ĐỦ | `EstimateReview.cs:85-197`; R1 (dự toán bị stale khi BOQ đổi revision) `EstimateRepository.cs:66-67` | Dự toán cũ **không bao giờ chuyển SUPERSEDED**: không có mã nào đặt trạng thái đó cho `est.Estimate`. Một BOQ/dự án có thể có nhiều dự toán APPROVED cùng lúc. `Estimate.VersionNo` luôn bằng 1 (EstimateRepository.cs:337). |
| 2.8 | Điều chỉnh (BOQ phiên bản mới, dự toán điều chỉnh) | CÓ ĐỦ | `NewVersionAsync` (Estimates.cs:307); loại ADJUSTMENT→VARIATION | — |
| 2.9 | Xuất hồ sơ dự toán (Excel/PDF từ snapshot, SHA-256, audit) | MỘT PHẦN | `EstimateReports.cs:411-480`; `SalesControllers.cs:83` | Không có **bảng phân tích đơn giá chi tiết theo từng công tác** (thành phần hao phí của từng dòng) trong file xuất; chỉ có tổng hợp, chi tiết (VL/NC/M/ĐG) và tài nguyên. Không có thuyết minh. Nhãn trạng thái sai (Bug B6). |

## 3. Excel, mapping mã, phân tích vật tư, đơn giá tổng hợp, chi phí và thuế

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 3.1 | Import BOQ từ Excel | MỘT PHẦN | `BoqIntelligence.cs:119-172`; `BoqReading.FindColumns/ReadRows` (TenderIntelligenceModels.cs:349-422) | Chỉ nhận dạng các cột STT, Nội dung, ĐVT, KL, ĐG. **Không đọc cột mã hiệu công tác (WorkCode)** (cột "ma hieu" bị gán vào ItemNo, :349), không đọc mã vật tư, mã CBS, WBS. Hạng mục chỉ có một cấp (SECTION luôn ở gốc, Estimates.cs:241). Xem Bug B1. |
| 3.2 | Export BOQ Excel | CÓ ĐỦ | `EstimationControllers.cs:50` | — |
| 3.3 | Mapping mã công tác ↔ định mức | MỘT PHẦN | QS review gợi ý định mức và cảnh báo WorkCode ≠ NormCode (EstimateQs.cs:64-101) | Không có chức năng áp định mức hàng loạt theo WorkCode. Phải phân tích từng dòng. |
| 3.4 | Mapping vật tư ↔ tài nguyên dự toán | CÓ ĐỦ | `est.Resource.MaterialId`; tổng hợp có quy đổi sang đơn vị gốc (EstimateReports.cs:175) | — |
| 3.5 | Phân tích, tổng hợp vật tư (hao phí × KL) | CÓ ĐỦ | `EstimateSnapshot.Build` (EstimateReports.cs:120-128); API `/estimates/{id}/resources` | Số tiền tài nguyên không gồm hệ số điều chỉnh. Hệ thống có bảng đối chiếu và có ghi rõ điểm này (EstimateReports.cs:180). |
| 3.6 | Đơn giá tổng hợp | MỘT PHẦN | Đơn giá = VL+NC+M của một công tác | Không có "đơn giá tổng hợp" gộp nhiều công tác con thành một mục BOQ của hợp đồng (composite rate từ nhiều mã định mức). |
| 3.7 | Chi phí trực tiếp, chi phí chung, TNCTTT, VAT, chi phí khác | CÓ ĐỦ, rate cấu hình được (backend) | Template/Summarize; không có rate mặc định ở backend | Rate mặc định ghi cứng ở UI (1.7). Đầu vào `K` gom tất cả dòng không phân tích, kể cả dòng loại MATERIAL/LABOR/EQUIPMENT nhập giá tay (Bug B4). |

## 4. CBS

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 4.1 | Cây mã chi phí với yếu tố MATERIAL/LABOR/EQUIPMENT/SUBCONTRACT/OVERHEAD/OTHER, trực tiếp/gián tiếp, cố định/biến đổi, quy tắc phân bổ | CÓ ĐỦ | V061; `Estimates.cs:333-491`; 11 nhóm mặc định chỉ nạp khi người dùng yêu cầu (:341) | CBS dùng chung theo **tenant**, không có CBS riêng theo công ty (V061 header). |
| 4.2 | Một WBS ánh xạ nhiều nhóm CBS | CÓ (qua nhiều dòng) | `fin.BudgetLine` unique (BudgetId, CostCodeId, WbsItemId) (V003:1490); `BoqItem` có `WbsItemId` và `CostCodeId` | **Một dòng BOQ chỉ có một CostCodeId**. Một công tác đã phân tích có cả VL, NC, M nhưng không gán được mỗi yếu tố vào một mã CBS khác nhau (xem Bug B2). |

## 5. Tính độc lập của dự toán và liên kết dự toán → ngân sách → BOQ thi công

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| 5.1 | Module dự toán độc lập (schema `est`), BOQ thương mại và BOQ thi công tách riêng | CÓ ĐỦ | `Estimates.cs:309-310` cấm đổi loại giữa CONSTRUCTION và thương mại; BoqMapping (V066) | — |
| 5.2 | Dự toán nội bộ lấy từ dự toán hợp đồng (biên lãi theo dòng, giá mục tiêu) | CÓ ĐỦ | `InternalEstimates.cs`; V079 | So sánh chỉ ở mức chi phí trực tiếp (ghi chú docs/19 §16.4). |
| 5.3 | Dự toán đã duyệt → ngân sách | MỘT PHẦN | `Budgets.cs:226-262`; `FinanceRepositories.cs:888-900` | Nhóm theo (CostCode của dòng, WBS) nên **mất phân tách VL/NC/M** (Bug B2). **Chi phí chung và chi phí gián tiếp bị loại khỏi ngân sách** (Budgets.cs:224 "overhead, profit and VAT of the estimate are not cost budget"), trong khi CPC là chi phí thật của nhà thầu (lán trại, điều hành công trường). Khi làm tròn theo nhóm dùng `Math.Round(x, dec)` mặc định ToEven (:244). |
| 5.4 | BOQ thương mại ↔ BOQ thi công/WBS (mapping có phiên bản, có duyệt) | CÓ ĐỦ | `BoqMapping.cs` | — |
| 5.5 | Kế hoạch vật tư theo dự toán so với xuất kho | MỘT PHẦN | `CostIntelligenceRepository.cs:131-152` | Chỉ lấy **TOP 1** dự toán APPROVED BUDGET/REVISED. Dự án có nhiều dự toán (theo hạng mục/gói) sẽ thiếu kế hoạch. `ORDER BY e.VersionNo` không có tác dụng vì VersionNo luôn bằng 1. |

## 6. Tính nhất quán, làm tròn, tính lại

| # | Hạng mục | Trạng thái | Bằng chứng | Ghi chú |
|---|---|---|---|---|
| 6.1 | KL × hao phí → tài nguyên × giá → thành tiền → tổng hợp | CÓ ĐỦ | UnitCost = R4(Σ hao phí × giá × hệ số) theo từng yếu tố; Amount = `CAST(Q×UP AS decimal(19,4))` (V002:1091); VL/NC/M = Σ ROUND(Q×cost,4) (CalcTemplateRepository.cs:133-139); K = T−VL−NC−M | Vì làm tròn riêng từng yếu tố, K có thể lệch ±0,0001 × số dòng (có thể âm rất nhỏ) dù BOQ đã phân tích 100%. Snapshot cân lệch này vào yếu tố lớn nhất (`Reconcile`, EstimateReports.cs:136), nhưng đầu vào VL/NC/M của bảng tổng hợp thì không. Mức Low. |
| 6.2 | Quy tắc làm tròn | MỘT PHẦN | Mẫu tương thích làm tròn GXD 4 chữ số ToEven; skeleton làm tròn GXD 0 chữ số, các dòng giữa không làm tròn; dòng chi phí lưu ROUND(…,4) | Dự toán bằng VND không làm tròn tới đồng theo mặc định (mẫu tương thích). Khi hiển thị 0 chữ số (EstimateReports.cs:438), C + TL có thể không bằng G. Mức Low, cấu hình được trong mẫu mới. |
| 6.3 | Tính lại khi giá hoặc định mức đổi giữa kỳ | CÓ ĐỦ (cơ chế) | Bộ giá đã phát hành là bất biến; đổi nguồn giá rồi reprice có preview, chỉ áp dụng cho BOQ nháp, có kiểm tra revision (UnitPriceAnalysis.cs:316-345); phân tích chép hao phí vào `BoqItemResource` nên sửa định mức không ảnh hưởng ngược | Không có chỉ số giá hoặc trượt giá. Định mức ENTERPRISE đã phát hành bị sửa thì không có cảnh báo cho các BOQ đã dùng nó. |
| 6.4 | Phiên bản đã duyệt | CÓ ĐỦ | BOQ đã duyệt bị khóa và có fingerprint (V080); dự toán có snapshot và hash; xuất file bị từ chối nếu hash lệch; dự toán stale (revision) không duyệt được | Dự toán cũ không chuyển SUPERSEDED (2.7). |
| 6.5 | Unit test engine | CÓ | `tests/Conbase.Tests/Unit/EstimateCalculatorTests.cs` (12 test, gồm cả test ngẫu nhiên cho mẫu tương thích), EstimationEngineTests, EstimateSnapshotTests, FormulaTests | Không có test cho import BOQ có số lẻ dài (B1). |

---

## 7. Bug đã xác minh bằng cách đọc mã

**B1 – Import BOQ Excel thất bại toàn bộ khi khối lượng có hơn 6 chữ số thập phân hoặc đơn giá có hơn 4 chữ số thập phân (High).**
- Luồng: `SpreadsheetReader.Value` đọc giá trị thô của ô xlsx (`decimal.TryParse(raw)`, SpreadsheetReader.cs:330-331). `BoqReading.Number` không làm tròn (TenderIntelligenceModels.cs:335-347). `Importable` vẫn trả true (:421-422). `ImportItemsAsync` gọi `ValidateItem` và hàm này ném lỗi "Khối lượng tối đa 6 chữ số thập phân" / "Đơn giá tối đa 4 chữ số thập phân" (Estimates.cs:777-778). `RowError` khiến **cả transaction bị hủy**.
- Kịch bản: tệp dự toán có KL = công thức `=2*3.14159*0.25*12` hoặc đơn giá là kết quả công thức (rất phổ biến). Xlsx lưu dạng `18.849539999999998`, nên import bị từ chối dù preview không báo lỗi gì.

**B2 – Ngân sách lập từ dự toán dồn toàn bộ VL+NC+M của một công tác đã phân tích vào một mã CBS (High, nghiệp vụ).**
- `EstimateSnapshot.Build` tách dòng theo `CostElement` nhưng cả 3 dòng con dùng chung `item.CostCodeId` (EstimateReports.cs:99-116). `EstimateCostAsync` nhóm theo `COALESCE(el.CostCodeId, bi.CostCodeId), WbsItemId` và bỏ qua CostElement (FinanceRepositories.cs:892-895). `FromEstimateAsync` nhóm tiếp theo (CostCode, WBS) (Budgets.cs:243).
- Kịch bản: công tác bê tông gán mã "VT" có VL 70tr, NC 20tr, M 10tr thì ngân sách "Vật tư" = 100tr và "Nhân công", "Máy" = 0. Khi chi phí nhân công và máy phát sinh ở cost control, chúng sẽ lố ngân sách 100% còn vật tư thì báo tiết kiệm giả.

**B3 – Kiểm soát "hao phí khác định mức phải ghi lý do" bị vượt qua được (Medium, kiểm soát và audit).**
- `SaveAsync` dùng `c.NormConsumption` do client gửi lên để so với `c.Consumption` (UnitPriceAnalysis.cs:190). Giá trị này không được đối chiếu với `est.NormComponent` của `input.NormId` (:168 chỉ kiểm tra quyền đọc định mức). `ComponentType` cũng không được đối chiếu với `Resource.ResourceType` (:183). QS review đọc lại chính giá trị lưu này.
- Kịch bản: gọi API PUT `analysis` với NormConsumption = Consumption = 1,5 (trong khi định mức là 1,02). Không cần lý do, QS review không báo gì. Có thể khai tài nguyên NC thành VL để chuyển chi phí giữa các yếu tố (làm lệch đầu vào CPC nếu mẫu tính theo NC).

**B4 – Phân loại yếu tố không nhất quán giữa bảng tổng hợp kinh phí và báo cáo/ngân sách (Medium).**
- Đầu vào của tổng hợp: dòng nhập giá tay luôn vào `K` (EstimateCalculator.cs:77-81; DirectElementsAsync chỉ lấy `PriceSource='ANALYSIS'`). Snapshot thì xếp dòng nhập tay loại MATERIAL/LABOR/EQUIPMENT hoặc có CostCode SUBCONTRACT vào đúng yếu tố đó (EstimateReports.cs:105-106).
- Kịch bản: mẫu có `C = NC * RATE/100` (CPC tính trên nhân công, áp dụng cho một số loại công trình) và BOQ có dòng "Nhân công" nhập giá tay 50tr. Khi đó CPC không tính trên 50tr này, trong khi báo cáo chi tiết vẫn hiển thị 50tr ở cột nhân công.

**B5 – Không quy đổi đơn vị định mức (ví dụ "100m3") sang đơn vị dòng BOQ ("m3") (Medium–High, rủi ro sai ×100).**
- `FromNormAsync` chỉ đặt cờ `uomDiffers` (UnitPriceAnalysis.cs:133). UI chỉ cảnh báo (AnalysisDialog.tsx:66). `SaveAsync` không chặn. QS review (EstimateQs.cs) không có quy tắc nào so sánh ĐVT định mức với ĐVT dòng.
- Kịch bản: áp định mức AF.xxx (100m3) cho dòng có ĐVT m3 rồi lưu mà không chia 100 thì đơn giá phóng đại 100 lần mà không có lỗi chặn.

**B6 – Nhãn trạng thái sai trong file xuất dự toán (Low).** `EstimateReports.cs:406-409` ánh xạ `DRAFT → "Chờ duyệt"` và không có `PENDING_APPROVAL`. Hệ quả: dự toán nháp in ra là "Chờ duyệt", còn dự toán đang chờ duyệt in ra chuỗi thô "PENDING_APPROVAL".

**B7 – Dự toán không bao giờ SUPERSEDED, nhiều dự toán APPROVED cùng tồn tại (Medium).** Không có câu lệnh nào đặt `est.Estimate.Status='SUPERSEDED'` (grep). Danh sách chọn dự toán cho ngân sách (`ApprovedEstimatesAsync`, FinanceRepositories.cs:876-881) và CostIntelligence (TOP 1) có thể chọn dự toán đã lỗi thời. `VersionNo` luôn bằng 1.

**B8 – Định mức và bộ giá ngoài hiệu lực vẫn dùng được (Medium).** `SaveAsync`/`FromNormAsync` chấp nhận định mức thuộc bộ DRAFT hoặc RETIRED (chỉ kiểm tra quyền đọc). Tra giá bỏ qua kỳ áp dụng và trạng thái của bộ giá (AnalysisRepository.cs:54-65). Lỗi chỉ được phát hiện nếu có người chạy QS review, và review không chặn duyệt.

**B9 – Ghi cứng tỷ lệ mang tính pháp lý ở UI (Medium, vi phạm nguyên tắc "không hardcode giá trị pháp lý").** `EstimateCalcDialogs.tsx:15` (6,5 / 5,5 / 8) và `TenderIntelTabs.tsx:529`.

**B10 – Lập dự toán khi BOQ đang bị sửa đồng thời gây lỗi 500 (Low, cần xác minh).** `CreateEstimateAsync` đọc `head` (TotalAmount, ContentRevision) ngoài transaction và không khóa BOQ. Bên trong transaction, nếu snapshot đọc lại BOQ đã bị sửa thì `InvalidOperationException("Estimate snapshot differs…")` (Estimates.cs:527) trả về 500 thay vì 409. Nếu tổng không đổi nhưng nội dung đổi, dự toán ghi revision cũ nên bị đánh dấu stale. Dữ liệu vẫn an toàn.

**B11 – DTO dự toán theo mẫu cấu hình hiển thị CPC, LN và VAT bằng 0 (Low, đã ghi nhận trong docs/19 §14.4).** `EstimateRepository.cs:61-64` tính OverheadAmount, ProfitAmount, VatAmount từ các cột % (đều bằng 0 với mẫu không phải tương thích). Module nào đọc các trường này (UI BOQ, tender) sẽ thấy 0.

## 8. Khoảng trống ưu tiên (tóm tắt)
1. Không có TMĐT / tổng dự toán đa nhóm chi phí (thiết bị, QLDA, tư vấn, khác, dự phòng KL và trượt giá) và không có chỉ số giá.
2. Không có hao hụt vật liệu, không có engine giá ca máy và giá nhân công.
3. Chuỗi CBS → ngân sách mất phân tách VL/NC/M (B2). CPC và chi phí gián tiếp không vào ngân sách.
4. Import Excel BOQ dễ hỏng (B1), không đọc mã hiệu, mã vật tư, CBS, WBS.
5. Kiểm soát định mức và giá có thể vượt qua (B3, B5, B8). Rate của mẫu bị ghi đè không cần lý do.
6. Ghi cứng tỷ lệ ở UI (B9). Vòng đời dự toán không có SUPERSEDED (B7).

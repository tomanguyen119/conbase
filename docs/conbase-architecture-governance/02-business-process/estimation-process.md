# Quy trình Dự toán: Thư viện → BOQ → Phân tích đơn giá → Tổng hợp kinh phí → Phê duyệt → Giá dự thầu → Liên kết BOQ → Ngân sách

Phạm vi: chặng B1–B3 và B6 của `project-lifecycle.md` ở mức chi tiết. Áp dụng cho mọi mô hình doanh nghiệp có lập dự toán
(chủ đầu tư, tổng thầu, nhà thầu, tư vấn) – loại hồ sơ dự toán bật/tắt theo doanh nghiệp.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (gồm Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- "Duyệt wf `X`" = trình engine phê duyệt (`App/Workflow/WorkflowService.cs:281-321`), người duyệt do định nghĩa quy trình của doanh nghiệp. Mỗi tenant được tạo sẵn quy trình 1 bước "Ban lãnh đạo" cho 25 loại chứng từ (`Infrastructure/Bootstrap/Bootstrapper.cs:195-245`); loại chứng từ chưa có định nghĩa → `NO_WORKFLOW` (`WorkflowService.cs:287-288`).
- Quyền `est.estimate.approve` (`Dom/Permissions.cs:123`) được khai báo nhưng **không được mã kiểm tra** – quyền duyệt thực tế là được giao nhiệm vụ trong wf.
- "Chưa có" = không tìm thấy mã thực thi. Điểm pháp lý (định mức, đơn giá, chỉ số giá, phương pháp lập TMĐT…) ghi "cần xác minh căn cứ".

## 1. Các bước

### E1. Thư viện: văn bản pháp lý, bộ định mức, bộ giá
- Tạo: `est.library.manage` (`App/Estimates/Library.cs:156,170,205,293,307,324…`). Xác nhận hiệu lực văn bản: `est.legal.verify` (`Library.cs:189`) – quyền riêng, không cấp cho QS theo mặc định (`Dom/Permissions.cs:129-130`).
- Kiểm: văn bản phải có ngày (`LEGAL_NO_DATES`, `Library.cs:191`); không xóa văn bản đang dùng (`LEGAL_IN_USE`, `:208`).
- Duyệt: **trực tiếp** (phát hành bộ), không qua wf. Bộ Nhà nước / địa phương phải gắn văn bản (`LEGAL_REQUIRED`), văn bản đã xác minh (`LEGAL_NOT_VERIFIED`), còn hiệu lực
  hoặc có lý do ≥ 10 ký tự (`LEGAL_NOT_EFFECTIVE`) – `Library.cs:262-273`.
- Cập nhật: bộ Nhà nước đã phát hành và bộ đã ngừng là chỉ đọc (`NORM_SET_READ_ONLY`, `Library.cs:421-422,527`); bộ giá tương tự (`PRICE_SET_READ_ONLY`, `:882`);
  không phát hành bộ rỗng (`NORM_SET_EMPTY`, `:440`); không xóa bộ đang dùng (`NORM_SET_IN_USE`, `:472`).
- Ảnh hưởng khi thay đổi: phân tích đơn giá (E3) chỉ dùng bộ PUBLISHED; tra giá theo kỳ hiệu lực `PeriodFrom/To` (`Infra/Repositories/AnalysisRepository.cs:65`).
- Giá trị pháp lý của từng định mức / đơn giá: cần xác minh căn cứ – hệ thống chỉ lưu và kiểm ngày hiệu lực.

### E2. Hồ sơ dự toán và BOQ (bóc khối lượng)
- Tạo: `est.boq.manage` (`Dom/Permissions.cs:121`). Loại hồ sơ: DESIGN, INVESTMENT (tắt mặc định), TENDER, CONTRACT, INTERNAL, ADJUSTMENT, SETTLEMENT (`App/Estimates/EstimateFiles.cs:85-95`);
  bật/tắt, đổi nhãn bằng `est.config.manage` (`:104-107`); loại bị tắt → `FILE_TYPE_DISABLED` (`:144`); phương án bị tắt → `VARIANTS_DISABLED` (`:210`).
- Kế thừa: danh mục mã chi phí (CBS) cấp tenant; diễn giải khối lượng qua `TakeoffCalculator.cs` / `FormulaEvaluator.cs`.
- Cập nhật / điều kiện: BOQ khóa không sửa được (`BOQ_LOCKED`, `App/Estimates/Estimates.cs:736`); BOQ bị thay thế (`BOQ_SUPERSEDED`, `:516`); mã chi phí đang dùng không xóa (`COST_CODE_IN_USE`, `:434,470`).

### E3. Phân tích đơn giá (định mức × giá)
- Tạo: `est.boq.manage`. Chỉ dùng định mức của bộ đã phát hành (`NORM_SET_NOT_PUBLISHED`, `App/Estimates/UnitPriceAnalysis.cs:462`) và đơn vị quy đổi được (`NORM_UOM_INCOMPATIBLE`, `:469`);
  BOQ khóa → `BOQ_LOCKED` (`:268,346,377`).
- Kế thừa: hao phí định mức, giá vật liệu / nhân công / máy theo ngày giá của BOQ (`UnitPriceAnalysis.cs:455`).
- Chưa có: hao hụt vật tư như một tham số riêng; bộ máy tính giá ca máy, giá nhân công theo phương pháp nhà nước; chỉ số giá xây dựng / trượt giá (cần xác minh căn cứ).

### E4. Tổng hợp kinh phí (mẫu tổng hợp)
- Tạo mẫu: `est.template.manage` (`Dom/Permissions.cs:132`); mẫu cấp tenant, tùy chọn gắn loại hồ sơ, có phiên bản (`App/Estimates/CalcTemplates.cs:26,34`);
  `TEMPLATE_SYSTEM` (`:174`), `TEMPLATE_HAS_NEWER` (`:187`), `TEMPLATE_IN_USE` (`:207`), `TEMPLATE_READ_ONLY` (`:268`).
- Lập dự toán: `est.estimate.manage`; loại TENDER/BUDGET/REVISED (`Estimates.cs:615`); **bắt buộc** chọn mẫu do doanh nghiệp khai báo, không dùng mẫu "tương thích"
  (`ESTIMATE_CALC_TEMPLATE_REQUIRED`, `Estimates.cs:621-623,649-650`, BAD-005); mẫu phải ACTIVE (`:624`); tỷ lệ của lần tính ghi đè tỷ lệ mẫu (`:58`, `:637`).
- Điều kiện: dự toán phải khớp BOQ đã duyệt / khóa và không lỗi thời – `ESTIMATE_STALE`, `BOQ_NOT_APPROVED`, `ESTIMATE_VERSION_OUTDATED`, `BOQ_CHANGED` (`Estimates.cs:538,702-707`).

### E5. Duyệt phiên bản BOQ
- Trình: `est.boq.manage`; `BOQ_EMPTY` (`App/Estimates/EstimateReview.cs:53`). Duyệt wf `ESTIMATE_VERSION` (`:62`), chỉ có trường điều kiện chung (amount, projectId, department).
- Duyệt xong: APPROVED + khóa + lưu dấu vân tay (hash) để phát hiện sửa sau duyệt (`EstimateReview.cs:173-178`; hiển thị MATCH/MISMATCH `:71-77`).
  **Người lập phiên bản không được tự duyệt** (`:173`) – kiểm theo người lập, chặt hơn mức chung của engine.
- Khóa thủ công BOQ đã duyệt: `Estimates.cs:299-305` (`INVALID_STATUS` nếu chưa duyệt).

### E6. Duyệt dự toán chi phí
- Trình: `est.estimate.manage`, chỉ từ DRAFT (`INVALID_STATUS`, `EstimateReview.cs:94`), kiểm R1 (`:95`). Duyệt wf `COST_ESTIMATE` (`:100`), trường điều kiện `estimateType` (`:116-120`).
- Duyệt xong: kiểm R1 lại; người lập không tự duyệt (`:139`); APPROVED; dự toán đã duyệt cũ cùng phạm vi → SUPERSEDED (`:142-144`). Trả lại / hủy → DRAFT.
- Rà soát QS (`App/Estimates/EstimateQs.cs`) chỉ cảnh báo, không chặn trình hay duyệt.

### E7. Giá thành mục tiêu (dự toán nội bộ) và giá sàn
- Giá thành mục tiêu chỉ cho BOQ thi công nội bộ (`NOT_INTERNAL`, `App/Estimates/InternalEstimates.cs:65`); biên lợi nhuận theo HĐ chỉ khi lập từ dự toán HĐ (`NOT_FROM_CONTRACT`, `:58`).
- Giá sàn gói thầu / ngoại lệ giá sàn: `tnd.pricing.manage`, duyệt wf `BID_FLOOR` (`App/Tenders/BidFloors.cs:111-118`); `NO_FLOOR` (`:146`); chỉ người đề xuất được hủy (`:168`);
  giá sàn đổi khi đang duyệt ngoại lệ → `FLOOR_CHANGED` (`:212`).

### E8. Giá dự thầu
- Tạo: `tnd.package.manage`, gói ở trạng thái chuẩn bị (`INVALID_STATUS`, `App/Sales/Tenders.cs:163`). Dự toán **tùy chọn**; nếu gắn thì phải APPROVED và thuộc gói (`:166-170`).
- Dưới giá sàn không có ngoại lệ được duyệt → `BID_BELOW_FLOOR` (`:176`). Duyệt wf `TENDER_PRICE` (`:181`). Nộp thầu: `PRICE_NOT_APPROVED` (`:198`), `DEADLINE_PASSED` (`:199`).

### E9. Liên kết BOQ (BOQ HĐ ↔ BOQ thi công / ngân sách)
- Tạo: `est.boq.manage`; một phiên bản mở mỗi dự án (`MAPPING_OPEN`, `App/Estimates/BoqMapping.cs:430`); sửa / trình / hủy chỉ khi Nháp (`:460,490,514`); `MAPPING_EMPTY` (`:491`).
- Duyệt wf `BOQ_MAPPING` (`:503`); phiên bản cũ SUPERSEDED (`:14,95`). Ảnh hưởng: báo cáo biên lợi nhuận (`fin.profit.view`, `:526`).

### E10. Ngân sách từ dự toán
- Tạo: `fin.budget.manage`; dự toán phải APPROVED (`ESTIMATE_NOT_APPROVED`, `App/Finance/Budgets.cs:301`); `ESTIMATE_EMPTY` (`:351`); `COST_CODE_INACTIVE` (`:354`); phân tách theo yếu tố (`:316-324`).
- Duyệt wf `BUDGET` (`:513`) – chi tiết `cost-control-process.md`.

## 2. Ma trận tóm tắt

| Bước | Tạo | Duyệt | Khóa sau duyệt | Ghi chú |
|---|---|---|---|---|
| E1 Thư viện | `est.library.manage` | trực tiếp (phát hành) + `est.legal.verify` | có (bộ Nhà nước) | không qua wf |
| E2 BOQ | `est.boq.manage` | – | – | loại hồ sơ cấu hình được |
| E5 Phiên bản BOQ | `est.boq.manage` | wf `ESTIMATE_VERSION` | có + hash | người lập không tự duyệt |
| E6 Dự toán | `est.estimate.manage` | wf `COST_ESTIMATE` | SUPERSEDED bản cũ | điều kiện `estimateType` |
| E7 Giá sàn | `tnd.pricing.manage` | wf `BID_FLOOR` | – | – |
| E8 Giá dự thầu | `tnd.package.manage` | wf `TENDER_PRICE` | – | dự toán không bắt buộc |
| E9 Liên kết BOQ | `est.boq.manage` | wf `BOQ_MAPPING` | SUPERSEDED | – |
| E10 Ngân sách | `fin.budget.manage` | wf `BUDGET` | MakeCurrent | – |
| Điều chỉnh dự toán | – | `ESTIMATE_ADJUSTMENT` khai báo nhưng **chưa có handler** (`Dom/Constants.cs:85,117`) | – | chưa có |

## 3. Khoảng trống

| Mã | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| E-K01 | High | Giá dự thầu không bắt buộc gắn dự toán đã duyệt – có thể trình giá không có cơ sở chi phí. | `App/Sales/Tenders.cs:166-170` |
| E-K02 | High | Chưa có hao hụt vật tư (tham số theo vật tư / công tác) – ảnh hưởng nhu cầu vật tư, định mức cấp phát. | không tìm thấy mã |
| E-K03 | High | Chưa có chỉ số giá / trượt giá, bộ tính giá ca máy và giá nhân công; cần xác minh căn cứ về phương pháp. | không tìm thấy mã |
| E-K04 | Medium | Loại chứng từ `ESTIMATE_ADJUSTMENT` khai báo nhưng không có handler / màn hình – điều chỉnh dự toán đi qua dự toán REVISED. | `Dom/Constants.cs:85,117` |
| E-K05 | Medium | Chưa có lập Tổng mức đầu tư (TMĐT) cho chủ đầu tư; hồ sơ INVESTMENT tắt mặc định. | `App/Estimates/EstimateFiles.cs:85-95` |
| E-K06 | Medium | CBS (mã chi phí) chỉ ở cấp tenant, không theo công ty / loại công trình. | xem `cost-control-process.md` |
| E-K07 | Medium | Rà soát QS chỉ cảnh báo; không có tùy chọn chặn trình khi còn lỗi QS. | `App/Estimates/EstimateQs.cs` |
| E-K08 | Low | Phát hành thư viện không qua wf (chỉ quyền); không có duyệt hai cấp cho bộ giá nội bộ. | `App/Estimates/Library.cs:262-273` |
| E-K09 | Low | Chỉ `COST_ESTIMATE` có trường điều kiện riêng; `ESTIMATE_VERSION`, `TENDER_PRICE`, `BOQ_MAPPING` chỉ có amount / project / department. | `App/Estimates/EstimateReview.cs:116-120` |

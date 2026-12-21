# Quy trình Chất lượng – Nghiệm thu – Quyết toán: Kế hoạch chất lượng → Vật liệu đầu vào → Kiểm tra thi công → Nghiệm thu nội bộ → Nghiệm thu CĐT → Hoàn công → Quyết toán hợp đồng

Phạm vi: chuỗi chất lượng và nghiệm thu của nhà thầu tại công trường, nối sang thanh toán và quyết toán hợp đồng (doanh thu với CĐT, chi phí với thầu phụ).
Hồ sơ chất lượng / nghiệm thu theo quy định quản lý chất lượng công trình: **cần xác minh căn cứ** (thành phần hồ sơ, biểu mẫu, thẩm quyền ký) – hệ thống không khẳng định đủ hồ sơ pháp lý.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (gồm Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- "Duyệt wf `X`" = engine phê duyệt (`App/Workflow/WorkflowService.cs:281-321`); quy trình mặc định 1 bước "Ban lãnh đạo" cho 25 loại chứng từ (`Infrastructure/Bootstrap/Bootstrapper.cs:195-245`); thiếu định nghĩa → `NO_WORKFLOW` (`:287-288`).
- Quyết định đã duyệt nhưng **chưa triển khai** chỉ được nêu là kế hoạch: BAD-019 (NCR có WBS), BAD-025 (đối chiếu nghiệm thu CĐT theo BOQ hợp đồng doanh thu).
- "Chưa có" = không tìm thấy mã thực thi.

## 1. Các bước

### Q1. Kế hoạch chất lượng / ITP — **chưa có**
- Không có kế hoạch chất lượng, kế hoạch kiểm tra – thí nghiệm (ITP), danh mục điểm dừng bắt buộc theo hạng mục. Loại kiểm tra HOLD_POINT tồn tại (`App/Construction/Construction.cs:106`)
  nhưng không ràng buộc báo cáo tiến độ hay nghiệm thu phải có HOLD_POINT đạt trước.

### Q2. Kiểm tra vật liệu đầu vào
- Tạo: `ops.quality.manage` + dự án mở (`Construction.cs:764-766`); loại MATERIAL_INCOMING phải gắn **phiếu nhập đã ghi sổ** của dự án (`:772-779`).
- Hoàn tất: PASS / FAIL / CONDITIONAL (`:107`, `:795-815`; `INVALID_STATUS` `:800`); không đạt phải có phát hiện; kết quả đặt trạng thái QC của phiếu nhập – FAIL → giữ hàng
  (xuất bị chặn `QC_HOLD`, `App/Inventory/Inventory.cs:666`; chuyển kho cách ly `QC_QUARANTINE` `:791,825`; BAD-003).
- Chưa có: bắt buộc kiểm tra theo nhóm vật tư (vật tư chính) trước khi xuất – hàng chưa kiểm vẫn xuất được.

### Q3. Kiểm tra thi công và NCR
- Kiểm tra WORK / HOLD_POINT / FINAL: `ops.quality.manage`, gắn WBS đang dùng (`Construction.cs:771`). Không có bốn mắt khi hoàn tất kiểm tra.
- NCR: tạo `ops.quality.manage` (`:823-843`), mức MINOR / MAJOR / CRITICAL (`:108`), đối tác chịu trách nhiệm, hạn khắc phục không ở quá khứ; **không có WBS** (`NcrInput`, `:84`).
- Chuyển trạng thái: OPEN → IN_PROGRESS / CLOSED, IN_PROGRESS → CLOSED (`:120-124`, `INVALID_TRANSITION` `:850`) – **đóng thẳng từ OPEN, không có biện pháp khắc phục, không xác minh bởi người khác**.
  (So sánh: vấn đề hiện trường có xác minh bốn mắt `FOUR_EYES` và ảnh SAU bắt buộc cho mức cao – `App/Construction/FieldIssues.cs:276,293`.)

### Q4. Nghiệm thu nội bộ (WORK / STAGE)
- Tạo: `acp.acceptance.manage`; loại WORK / STAGE / SUBCONTRACTOR / INVESTOR (`App/Finance/Acceptance.cs:319`); dự án mở (`PROJECT_NOT_ACTIVE`, `:217-224`).
- Đối chiếu: nội bộ không vượt BOQ (`ACCEPTANCE_EXCEEDS_BOQ`, `:227-241`); không vượt KL hiện trường đã xác nhận theo chính sách (`ACCEPTANCE_EXCEEDS_SITE_QUANTITY`, `:244-276`; BAD-002);
  chất lượng mở → OFF / WARN / BLOCK (`ACCEPTANCE_QUALITY_OPEN_ISSUES`, `:281-302`; cột `AcceptanceQualityRule` V112; BAD-007).
- Trình: `ACCEPTANCE_EMPTY` (`:394`); duyệt wf `ACCEPTANCE` (`:418`), trường điều kiện `overSiteQuantity` (`:827-831`), duyệt vượt hiện trường cần người duyệt thứ hai (`:815-821`).

### Q5. Nghiệm thu với chủ đầu tư (INVESTOR)
- Tạo / duyệt: như Q4 với loại INVESTOR, gắn hợp đồng doanh thu đang hiệu lực (`CONTRACT_NOT_ACTIVE`, `:406`); không vượt hợp đồng (`ACCEPTANCE_EXCEEDS_CONTRACT`, `:609,622,670,725,763,778`).
- Ký xác nhận của CĐT: hệ thống **không** có chữ ký / xác nhận của CĐT trên biên bản – chỉ ghi nhận nội bộ; xác nhận của CĐT nằm ở hồ sơ thanh toán (Q7).
- Kế hoạch (BAD-025, chưa triển khai): định giá đối chiếu nghiệm thu CĐT theo BOQ của hợp đồng doanh thu.

### Q6. Hồ sơ hoàn công / bàn giao — **chưa có**
- Chỉ có loại tài liệu ASBUILT (`Dom/Constants.cs:125`) và mốc / loại cổng thông tin HANDOVER; không có chứng từ hồ sơ hoàn công, danh mục hồ sơ bắt buộc, biên bản bàn giao, bảo hành.

### Q7. Hồ sơ thanh toán theo nghiệm thu
- Tạo: `acp.claim.manage`; nghiệm thu đã duyệt chưa vào đợt khác (`ACCEPTANCE_NOT_APPROVED` / `ACCEPTANCE_ALREADY_CLAIMED`, `App/Finance/Claims.cs:289,291`); hồ sơ bắt buộc (`CLAIM_DOCS_MISSING`, `:175`).
- Duyệt wf `PAYMENT_CLAIM` (`:182`). RECEIVABLE: CĐT xác nhận được ghi bởi người có `acp.claim.certify` (`:203-225`) → công nợ phải thu; CĐT từ chối (`:229-231`). PAYABLE: xem `contract-process.md` S6.

### Q8. Quyết toán hợp đồng
- Lập / làm mới: `ctr.contract.manage` (`Claims.cs:405-407`), ngày không ở tương lai; trình (`:434-446`) duyệt wf `FINAL_SETTLEMENT` (`:446`).
- Điều kiện (`:454-463`): `ACCEPTANCE_OPEN`, `ACCEPTANCE_UNCLAIMED`, `CLAIM_OPEN`, `CLAIM_UNPAID`, `VARIATION_PENDING`, `ADVANCE_NOT_RECOVERED`, `NOTHING_ACCEPTED`.
- Duyệt xong (`:493-520`): điều chỉnh cam kết về giá trị quyết toán, tạo công nợ hoàn trả bảo lãnh / giữ lại (RETENTION_RELEASE), thanh lý hợp đồng.
- Khóa chi phí: quyết toán chi phí dự án / WBS (`cost-control-process.md` K7) – tách biệt với quyết toán hợp đồng.

## 2. Ma trận tóm tắt

| Bước | Tạo (quyền) | Kiểm / duyệt | Chặn bước sau | Có trong hệ thống |
|---|---|---|---|---|
| Kế hoạch chất lượng / ITP | – | – | – | **chưa có** |
| Vật liệu đầu vào | `ops.quality.manage` | trực tiếp | FAIL → giữ hàng | có |
| Kiểm tra thi công | `ops.quality.manage` | trực tiếp | qua chính sách chất lượng của nghiệm thu | có |
| NCR | `ops.quality.manage` | trực tiếp, không xác minh | NCR mở → WARN/BLOCK nghiệm thu | có (đóng không xác minh) |
| NT nội bộ | `acp.acceptance.manage` | wf `ACCEPTANCE` | BOQ, hiện trường, chất lượng | có |
| NT CĐT | `acp.acceptance.manage` | wf `ACCEPTANCE` + `acp.claim.certify` | hợp đồng | có (không có chữ ký CĐT) |
| Hoàn công / bàn giao | – | – | – | **chưa có** |
| Quyết toán HĐ | `ctr.contract.manage` | wf `FINAL_SETTLEMENT` | 7 điều kiện | có |

## 3. Khoảng trống

| Mã | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| Q-K01 | High | NCR đóng thẳng từ OPEN, không biện pháp khắc phục, không xác minh của người khác → điều kiện chất lượng của nghiệm thu bị vô hiệu hóa dễ dàng. | `Construction.cs:120-124,845-859` |
| Q-K02 | High | Chưa có hồ sơ hoàn công / bàn giao / bảo hành; dự án COMPLETED không cần hoàn công. | `Dom/Constants.cs:125`; `project-lifecycle.md` K-05 |
| Q-K03 | High | Chưa có kế hoạch chất lượng / ITP; HOLD_POINT không chặn tiến độ hay nghiệm thu. | `Construction.cs:106` |
| Q-K04 | Medium | NCR không có WBS riêng – chỉ được xét khi nghiệm thu nếu gắn phiếu kiểm tra có WBS (`Acceptance.cs:93-95`); NCR lập không qua phiếu kiểm tra bị bỏ qua (BAD-019 đã duyệt, chưa triển khai). | `Construction.cs:84` |
| Q-K05 | Medium | Hàng chưa kiểm tra đầu vào vẫn xuất được; không có cấu hình bắt buộc kiểm tra theo nhóm vật tư. | `Inventory.cs:666` (chỉ chặn FAIL) |
| Q-K06 | Medium | Không có xác nhận / chữ ký của CĐT, tư vấn giám sát trên biên bản nghiệm thu (cần xác minh căn cứ về thành phần ký). | `Acceptance.cs:390-422` |
| Q-K07 | Low | Hoàn tất phiếu kiểm tra không bốn mắt. | `Construction.cs:795-815` |

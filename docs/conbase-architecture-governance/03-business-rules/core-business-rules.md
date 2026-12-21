# Quy tắc nghiệp vụ lõi (Core Business Rules) – không được cấu hình

Định nghĩa: quy tắc bảo vệ **toàn vẹn dữ liệu, định danh, phân quyền, kiểm toán, kiểm soát phê duyệt, khóa chứng từ, trạng thái và nhất quán tài chính**.
Doanh nghiệp, dự án hay quy trình wf **không được** tắt, nới hay thay thế các quy tắc này. Tùy biến chỉ được **thêm** kiểm soát (thêm cấp duyệt, chặn chặt hơn) –
xem `configurable-business-rules.md`. Mọi thay đổi một quy tắc lõi phải có quyết định BAD trong `06-decisions/decision-log.md`.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`, `Shared/` = `src/Conbase.Shared/`.
- Mã lỗi: `BusinessRuleException(code)` (422), `ConflictException(code)` (409), `ForbiddenException` (403), `ValidationException` (400) – `Shared/Errors.cs:4-44`, trả về qua `Api/Infrastructure/Middleware.cs:17`.
- Cột "Trạng thái": **Có** = mã thực thi tìm thấy; **Một phần** = có nhưng không phủ hết; **Chưa có** = phải bổ sung để là lõi thật sự.

## 1. Định danh và cách ly dữ liệu

| Mã | Quy tắc | Nơi thực thi | Mã lỗi | Trạng thái |
|---|---|---|---|---|
| CR-ID-01 | Tenant lấy từ token (claim `tid`), không bao giờ từ request | `Api/Infrastructure/CurrentUser.cs:13`; `Infra/Security/Security.cs:73` | 401 | Có |
| CR-ID-02 | Mọi truy vấn lọc `TenantId` / `CompanyId` của người dùng; chứng từ ngoài phạm vi = không tồn tại | repository (vd. `PurchaseOrders.cs:502`, `Budgets.cs:705`) | `NotFound` 404 | Có |
| CR-ID-03 | Số chứng từ liên tục, không trùng theo công ty / năm (khóa UPDLOCK+HOLDLOCK) | `Infra/Services/CoreServices.cs:87` | – | Có |
| CR-ID-04 | Số hợp đồng không trùng trong công ty | `App/Contracts/Contracts.cs:560` | `DUPLICATE_CONTRACT_NO` | Có |
| CR-ID-05 | Mã chi phí duy nhất trong tenant | `mig/V003:484` (`UX_est_CostCode_1`) | 409 | Có |
| CR-ID-06 | Một bút toán sổ cái duy nhất cho mỗi nguồn / dòng / giai đoạn | `mig/V003:1575` (`UX_fin_ProjectLedger_1`) | 409 | Có |
| CR-ID-07 | Tham chiếu ngân hàng không trùng | `App/Finance/Payments.cs:491` | `DUPLICATE_BANK_REFERENCE` | Có |
| CR-ID-08 | Chống ghi trùng khi gửi lại (khóa idempotency) cho phiếu chi, lệnh chi, đề nghị chi | `App/Abstractions/Idempotency.cs:9-14`; V107 | `ORDER_EXISTS` | Một phần (3 phạm vi) |

## 2. Toàn vẹn tham chiếu (FK nghiệp vụ)

| Mã | Quy tắc | Nơi thực thi | Mã lỗi |
|---|---|---|---|
| CR-FK-01 | Dòng hợp đồng phải là hạng mục BOQ đã duyệt của dự án, mỗi hạng mục một lần | `Contracts.cs:592-600` | 400 |
| CR-FK-02 | Dòng đề nghị mua gắn BOQ đã duyệt và cùng WBS với đầu phiếu | `App/Purchasing/PurchaseRequests.cs:325-329` | 400 |
| CR-FK-03 | PO từ đề nghị / chọn thầu phải nguồn đã duyệt, không vượt SL | `PurchaseOrders.cs:185,357,403,429` | `PR_NOT_APPROVED`, `AWARD_NOT_APPROVED`, `QTY_EXCEEDS_AWARD`, `QTY_EXCEEDS_REQUEST` |
| CR-FK-04 | Một kết quả chọn thầu chỉ sinh một hợp đồng hoặc PO | `Contracts.cs:580-581`; `PurchaseOrders.cs:362` | `AWARD_HAS_CONTRACT`, `AWARD_HAS_PO` |
| CR-FK-05 | Nghiệm thu không vượt hợp đồng, dòng thuộc hợp đồng | `App/Finance/Acceptance.cs:609,619` | `ACCEPTANCE_EXCEEDS_CONTRACT`, `LINE_NOT_IN_CONTRACT` |
| CR-FK-06 | Hồ sơ thanh toán chỉ từ nghiệm thu đã duyệt, mỗi nghiệm thu một lần | `App/Finance/Claims.cs:289,291` | `ACCEPTANCE_NOT_APPROVED`, `ACCEPTANCE_ALREADY_CLAIMED` |
| CR-FK-07 | Hóa đơn không vượt PO / đợt thanh toán đã xác nhận; phiếu nhập chỉ xuất hóa đơn một lần | `App/Finance/Debts.cs:430,551,598,624-629` | `INVOICE_EXCEEDS_PO`, `STOCK_RECEIPT_INVOICED`, `CLAIM_NOT_CERTIFIED`, `INVOICE_EXCEEDS_CLAIM` |
| CR-FK-08 | Nhập / xuất không vượt PO / đề nghị cấp | `App/Inventory/Inventory.cs:696,706,708` | `ISSUE_EXCEEDS_REQUEST`, `QTY_EXCEEDS_PO`, `QTY_EXCEEDS_RECEIVED` |
| CR-FK-09 | Không xóa dữ liệu đang được tham chiếu | `Construction.cs:338-346`; `Library.cs:208,472`; `CalcTemplates.cs:207`; `Projects.cs:286` | `WBS_HAS_CHILDREN`, `WBS_HAS_PROGRESS`, `WBS_IN_USE`, `LEGAL_IN_USE`, `NORM_SET_IN_USE`, `TEMPLATE_IN_USE`, `PROJECT_HAS_TRANSACTIONS` |
| CR-FK-10 | Phiếu kiểm tra vật liệu chỉ gắn phiếu nhập đã ghi sổ của dự án | `App/Construction/Construction.cs:772-779` | 400 |

## 3. Phân quyền

| Mã | Quy tắc | Nơi thực thi | Mã lỗi | Trạng thái |
|---|---|---|---|---|
| CR-AU-01 | Mỗi thao tác kiểm quyền chức năng | `Infra/Services/AuthorizationService.cs:82-84` | 403 | Có |
| CR-AU-02 | Thao tác trên dự án kiểm phạm vi dữ liệu (dự án / phòng ban / chi nhánh) | `AuthorizationService.cs:101`; `Dom/Constants.cs:3-14` | 403 | Có |
| CR-AU-03 | Quyền duyệt chứng từ = được giao nhiệm vụ wf đang mở; chỉ người được giao (hoặc ủy quyền) được hành động | `App/Workflow/WorkflowService.cs:346-349` | 403 / `TASK_CLOSED` | Có |
| CR-AU-04 | Quyền `*.approve` khai báo phải có nơi kiểm | `Dom/Permissions.cs:123,139,142,150,177` | – | **Chưa có** (5 quyền không dùng) |

## 4. Kiểm toán

| Mã | Quy tắc | Nơi thực thi | Trạng thái |
|---|---|---|---|
| CR-AD-01 | Mỗi thay đổi nghiệp vụ ghi nhật ký trong **cùng giao dịch** (trước / sau) | `Infra/Services/CoreServices.cs:27-42` | Có |
| CR-AD-02 | Nhật ký kiểm toán không sửa / xóa được từ tài khoản ứng dụng | `mig/V027:17` (`DENY UPDATE, DELETE ON core.AuditLog`) | Có |
| CR-AD-03 | Thay đổi định nghĩa quy trình và chính sách chi phí được kiểm toán | `WorkflowService.cs:49`; `App/Finance/CostAllocation.cs:411-428` | Có (không có diff) |
| CR-AD-04 | Lý do bắt buộc khi hủy / tạm dừng dự án, từ chối báo cáo, mở lại quyết toán | `Projects.cs:229-251`; `Construction.cs:478-492`; `App/Finance/CostSettlement.cs:279` | Có |

## 5. Kiểm soát phê duyệt (tách nhiệm vụ)

| Mã | Quy tắc | Nơi thực thi | Mã lỗi | Trạng thái |
|---|---|---|---|---|
| CR-AP-01 | Người trình không tự duyệt | `WorkflowService.cs:352-353` | 403 | Có (chỉ so người trình, không so người lập) |
| CR-AP-02 | Người lập không tự duyệt: dự toán, phiên bản BOQ | `App/Estimates/EstimateReview.cs:139,173` | 403 | Có |
| CR-AP-03 | Bốn mắt: xác nhận tiến độ, nhật ký, vấn đề hiện trường, mở niêm phong RFQ, xác nhận chi | `Construction.cs:449,483,629`; `FieldIssues.cs:293`; `Rfqs.cs:283-286`; `Payments.cs:474` | `FOUR_EYES`, `RFQ_OPEN_SAME_USER`, 403 | Có |
| CR-AP-04 | Nghiệm thu vượt hiện trường cần người duyệt thứ hai | `Acceptance.cs:815-821` | `ACCEPTANCE_SECOND_APPROVER_REQUIRED` | Có |
| CR-AP-05 | Chứng từ đang duyệt không sửa / trình lại | `WorkflowService.cs:285` | `WORKFLOW_PENDING` | Có |
| CR-AP-06 | Thiếu định nghĩa quy trình thì **không** được tự duyệt ngầm | `WorkflowService.cs:287-288,318` | `NO_WORKFLOW`, `NO_APPLICABLE_STEP` | Có |
| CR-AP-07 | Không còn người duyệt hợp lệ → chặn, không bỏ qua | `WorkflowService.cs:613-617` | `NO_APPROVER`, `QUORUM_UNREACHABLE` | Có |
| CR-AP-08 | Bản quy trình được ghim vào phiên duyệt; sửa quy trình không đổi phiên đang chạy | `WorkflowService.cs:290,298-311` | – | Có |
| CR-AP-09 | Ghi sổ kho và tạm ứng hợp đồng phải có người thứ hai | `Inventory.cs:561-590`; `Debts.cs:284-306` | – | **Chưa có** |

## 6. Khóa chứng từ

| Mã | Quy tắc | Nơi thực thi | Mã lỗi |
|---|---|---|---|
| CR-LK-01 | Kỳ kế toán đã khóa: không ghi sổ chi phí, kho, chi, thu | `App/Purchasing/Ledger.cs:130,145`; `Inventory.cs:571`; `Payments.cs:487`; `Expenses.cs:255,279` | `PERIOD_CLOSED` |
| CR-LK-02 | BOQ đã duyệt bị khóa + dấu vân tay; dự toán phải khớp BOQ | `EstimateReview.cs:173-178`; `Estimates.cs:702-707,736` | `BOQ_LOCKED`, `ESTIMATE_STALE`, `BOQ_CHANGED` |
| CR-LK-03 | Bộ định mức / giá Nhà nước đã phát hành chỉ đọc | `Library.cs:421-422,882` | `NORM_SET_READ_ONLY`, `PRICE_SET_READ_ONLY` |
| CR-LK-04 | Phạm vi đã quyết toán chi phí không nhận chi phí mới (nguồn chặn được) | `CostAllocation.cs:454-477` | `WBS_SETTLED` |
| CR-LK-05 | Dự án đã đóng / khóa không ghi nghiệp vụ mới | `Projects.cs:155,189`; `Contracts.cs:542` | `PROJECT_LOCKED`, `PROJECT_NOT_OPEN` |
| CR-LK-06 | Nghiệm thu đã vào hồ sơ thanh toán không thu hồi | `Acceptance.cs:450` | `ACCEPTANCE_IN_CLAIM` |
| CR-LK-07 | Mẫu tổng hợp đã dùng / có bản mới chỉ đọc | `CalcTemplates.cs:187,268` | `TEMPLATE_HAS_NEWER`, `TEMPLATE_READ_ONLY` |

## 7. Kiểm soát trạng thái

| Mã | Quy tắc | Nơi thực thi | Mã lỗi |
|---|---|---|---|
| CR-ST-01 | Máy trạng thái dự án cố định | `Dom/Constants.cs:16-35`; `Projects.cs:234` | `INVALID_TRANSITION` |
| CR-ST-02 | Không hoàn thành / đóng dự án khi còn chứng từ mở | `Projects.cs:105-107,239-241` | `PROJECT_HAS_OPEN_ITEMS` |
| CR-ST-03 | Mỗi chứng từ chỉ sửa / trình ở Nháp; chuyển trạng thái so khớp rowversion | rải rác, vd. `Budgets.cs:508`; `Projects.cs:243` | `INVALID_STATUS`, `CONCURRENCY_CONFLICT` |
| CR-ST-04 | Tiến độ xác nhận không giảm, không lùi ngày | `Construction.cs:458,460` | `PROGRESS_REGRESSION`, `PROGRESS_OUT_OF_ORDER` |
| CR-ST-05 | Quyết toán hợp đồng chỉ khi hết nghiệm thu / hồ sơ / phát sinh mở, tạm ứng thu hồi đủ | `Claims.cs:454-463` | `ACCEPTANCE_OPEN` … `NOTHING_ACCEPTED` |
| CR-ST-06 | Hợp đồng có nghiệm thu / phát sinh chờ không chấm dứt | `Contracts.cs:309,311` | `VARIATION_PENDING`, `CONTRACT_HAS_ACCEPTANCE` |
| CR-ST-07 | Trạng thái NCR | `Construction.cs:120-124,850` | `INVALID_TRANSITION` (thiếu bước xác minh – xem Q-K01) |

## 8. Nhất quán tài chính

| Mã | Quy tắc | Nơi thực thi | Mã lỗi |
|---|---|---|---|
| CR-FN-01 | Mọi chi phí dự án đi qua một sổ cái và một cổng chính sách | `Ledger.cs:95,132`; `CostAllocation.cs:439-447` | – |
| CR-FN-02 | Sửa sai bằng bút toán đảo, không sửa / xóa bút toán | `Ledger.cs:136` | – |
| CR-FN-03 | Tồn kho không âm (ứng dụng + ràng buộc DB) | `Inventory.cs:664`; `mig/V002:2325` | `INSUFFICIENT_STOCK` |
| CR-FN-04 | Không chi quá công nợ; không chi khi số dư không đủ | `Payments.cs:442,489,497` | `INSUFFICIENT_FUNDS`, `INSUFFICIENT_BALANCE`, `PAYABLE_OVERPAID` |
| CR-FN-05 | Kế hoạch chi không vượt công nợ chưa lên lịch | `Payments.cs:145-149` | `PAYABLE_OVER_SCHEDULED` |
| CR-FN-06 | Tạm ứng ≤ % hợp đồng; thu hồi đủ trước quyết toán / thanh toán | `Debts.cs:291-295`; `Claims.cs:309` | `NO_ADVANCE_TERM`, `ADVANCE_NOT_RECOVERED` |
| CR-FN-07 | Phát sinh không làm hợp đồng thấp hơn khối lượng đã nghiệm thu | `Contracts.cs:465` | `VARIATION_BELOW_ACCEPTED` |
| CR-FN-08 | Hàng trả lại công trường ghi theo giá xuất gốc (BAD-006) | `Inventory.cs:593-720` | – |
| CR-FN-09 | Chi phí không vào hạng mục WBS tổng hợp | `CostAllocation.cs:533-539` | `WBS_NOT_COST_BEARING` |
| CR-FN-10 | Quyết toán chặn cả phiếu chi tiền mặt và khấu hao | `CostAllocation.cs:30-31,39` (hiện không chặn) | **chưa có** |

> CR-FN-10 **chưa có** (xem CC-K01) – được xếp vào lõi vì để hở làm sai lệch số liệu quyết toán.

## 9. Ranh giới lõi / cấu hình

- Lõi được **tham số hóa nhưng không tắt được**: ngưỡng chặn vượt hiện trường (BLOCK / SECOND_APPROVER, không có OFF – `Acceptance.cs:87,492`, BAD-002), chính sách chất lượng (OFF/WARN/BLOCK là cấu hình, nhưng nghiệm thu luôn kiểm BOQ / hợp đồng).
- Không được đưa vào cấu hình: CR-ID-*, CR-AU-01..03, CR-AD-*, CR-AP-01/05/06/07/08, CR-LK-01/02/04, CR-ST-01/02/05, CR-FN-01..07.
- Các mục "Chưa có" (CR-AU-04, CR-AP-09, CR-FN-10) là khoảng trống lõi phải xử lý trước khi mở rộng tùy biến.

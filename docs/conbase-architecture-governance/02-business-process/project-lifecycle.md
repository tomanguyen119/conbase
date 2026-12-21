# Luồng 1 – Vòng đời dự án: Dự toán → Phê duyệt → Giá dự thầu → Hợp đồng → Ngân sách → Kế hoạch → Khối lượng thực hiện → Nghiệm thu → Thanh toán → Quyết toán

Phạm vi: luồng xương sống của một dự án nhà thầu (mô hình Tổng thầu / Nhà thầu chính). Chi tiết từng chặng nằm ở các tệp chuyên đề:
dự toán → `estimation-process.md`; hợp đồng / thầu phụ → `contract-process.md`; ngân sách – cam kết – thực tế → `cost-control-process.md`;
tiến độ → `construction-process.md`; nghiệm thu – chất lượng – hoàn công → `acceptance-settlement-process.md`.

## Quy ước

- Bằng chứng ghi `tệp:dòng` theo mã nguồn **hiện tại** (đã gồm Đợt 1 D1-01…D1-10 và Đợt 2 W2-01…W2-08, migration tới V113). Viết tắt:
  `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`, `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
  Số dòng trong `docs/conbase-audit/discovery/*` thuộc commit `9fe0ec6` (trước khi sửa) – chỉ dùng làm tham chiếu lịch sử.
- "Duyệt wf `X`" = chứng từ trình qua engine phê duyệt (`App/Workflow/WorkflowService.cs:281-321`) với loại chứng từ `X` (`Dom/Constants.cs:74-120`).
  Người duyệt do định nghĩa quy trình của doanh nghiệp quyết định (mặc định 1 bước "Ban lãnh đạo" – `Infrastructure/Bootstrap/Bootstrapper.cs:195-245`; xem K-01). Người trình không bao giờ tự duyệt (`WorkflowService.cs:352-353`).
- Quyền `*.approve` cho PR, PO, ngân sách, dự toán, phát sinh **không được mã kiểm tra** (`pur.request.approve`, `pur.order.approve`, `fin.budget.approve`,
  `est.estimate.approve`, `ctr.variation.approve` – `Dom/Permissions.cs:123,139,142,150,177`; grep trong `src/` không có nơi dùng ngoài khai báo). Quyền duyệt thực tế = được giao nhiệm vụ trong `wf`.
- "Chưa có" = không tìm thấy mã thực thi. Điểm pháp lý ghi "cần xác minh căn cứ".

## 1. Máy trạng thái dự án (hiện có)

| Từ → Đến | Cách chuyển | Quyền | Điều kiện / mã lỗi | Bằng chứng |
|---|---|---|---|---|
| (gói thầu WON) → PLANNING | Tạo dự án từ gói thầu | `tnd.package.manage` | `TENDER_NOT_WON` nếu gói chưa trúng | `App/Sales/Tenders.cs:243-248` |
| PLANNING → ACTIVE | Trình wf `PROJECT_ACTIVATION` | `prj.project.update` để trình | `INVALID_STATUS`; `INCOMPLETE_PROJECT` khi thiếu GĐ dự án / ngày bắt đầu / ngày kết thúc | `App/Projects/Projects.cs:218-226` |
| ACTIVE ↔ ON_HOLD, ACTIVE → COMPLETED, COMPLETED → CLOSED, PLANNING/ON_HOLD → CANCELLED | Thủ công | `prj.project.approve` | `INVALID_TRANSITION`; lý do bắt buộc khi CANCELLED / ON_HOLD; `PROJECT_HAS_OPEN_ITEMS` (422, kèm danh sách chứng từ mở) khi sang COMPLETED / CLOSED (BAD-001) | `Dom/Constants.cs:28-34`; `App/Projects/Projects.cs:229-251`, `:105-107` |
| Hủy / tạm dừng khi yêu cầu kích hoạt còn chờ | Hủy luồng duyệt kích hoạt đang chờ (sửa H-01) | – | – | `App/Projects/Projects.cs:246-248` |
| Xóa dự án | Chỉ PLANNING chưa phát sinh nghiệp vụ | `prj.project.update` | `PROJECT_HAS_TRANSACTIONS` | `App/Projects/Projects.cs:281-292` |

Chưa có: trạng thái "Bàn giao", "Bảo hành", "Quyết toán vốn đầu tư"; điều kiện tiến độ 100 % hay hoàn công trước khi COMPLETED (chỉ kiểm chứng từ mở).

## 2. Các bước

Mỗi bước: **Tạo** (quyền) · **Kiểm** · **Duyệt** · **Kế thừa** · **Cập nhật** · **Ảnh hưởng khi thay đổi** · **Điều kiện chuyển bước (mã lỗi thực thi)**.

### B1. Lập dự toán (BOQ + phân tích đơn giá + tổng hợp kinh phí)
- Tạo: `est.boq.manage` (BOQ), `est.estimate.manage` (dự toán) – chi tiết `estimation-process.md`.
- Kiểm: rà soát QS (`App/Estimates/EstimateQs.cs`) – chỉ cảnh báo, không chặn duyệt.
- Duyệt: wf `ESTIMATE_VERSION` cho phiên bản BOQ (`App/Estimates/EstimateReview.cs:62`), wf `COST_ESTIMATE` cho dự toán (`:100`); trường điều kiện `estimateType` (`:116-120`).
- Kế thừa: thư viện định mức / bộ giá đã ban hành; mẫu tổng hợp kinh phí ACTIVE (`App/Estimates/Estimates.cs:622-624`, bắt buộc chọn mẫu – `:649`, BAD-005).
- Cập nhật: dự toán cũ cùng phạm vi chuyển SUPERSEDED khi bản mới được duyệt (`EstimateReview.cs:142-144`).
- Ảnh hưởng: ngân sách lập từ dự toán (B6), giá dự thầu (B3), kế hoạch vật tư theo dự toán (Cost Intelligence).
- Chuyển bước: `BOQ_EMPTY` (`EstimateReview.cs:53`), `BOQ_NOT_APPROVED`, `ESTIMATE_STALE`, `ESTIMATE_VERSION_OUTDATED` (`Estimates.cs:702-707`), `BOQ_LOCKED`.

### B2. Phê duyệt dự toán – xem B1 (wf `COST_ESTIMATE`). `ESTIMATE_ADJUSTMENT` được khai báo là loại chứng từ (`Dom/Constants.cs:85,117`) nhưng **không có handler** (25 handler đăng ký, không có loại này – `App/DependencyInjection.cs`) → định nghĩa quy trình cho loại này không bao giờ được dùng.

### B3. Giá dự thầu
- Tạo: `tnd.package.manage` (`App/Sales/Tenders.cs:159-161`); chỉ khi gói ở PREPARING (`INVALID_STATUS`, `:163`).
- Kiểm: giá sàn nội bộ (bid floor, V079) – dưới sàn phải có ngoại lệ đã duyệt: `BID_BELOW_FLOOR` (`:173-176`); sàn / ngoại lệ duyệt bằng wf `BID_FLOOR` (`App/Tenders/BidFloors.cs:115`).
- Duyệt: wf `TENDER_PRICE` (`Tenders.cs:181-182`), amount = giá dự thầu.
- Kế thừa: dự toán **tùy chọn** – nếu gửi `EstimateId` thì phải thuộc gói và APPROVED (`Tenders.cs:166-170`); không gửi vẫn trình được.
- Chuyển bước: nộp thầu cần giá đã duyệt `PRICE_NOT_APPROVED` (`:198`), chưa quá hạn `DEADLINE_PASSED` (`:199`).
- Quyết định đi thầu (Bid/No-Bid): wf `BID_DECISION` (`App/Tenders/TenderIntelligence.cs:607`).

### B4. Kết quả thầu → Dự án
- Ghi kết quả WON/LOST: `tnd.package.manage`, ghi trực tiếp, **không qua wf** (`Tenders.cs:221-241`); đồng bộ cơ hội CRM (D1-10, M-19).
- Tạo dự án: `Tenders.cs:243-260` (PLANNING). Kích hoạt: wf `PROJECT_ACTIVATION` (mục 1).

### B5. Hợp đồng với Chủ đầu tư (doanh thu) và hợp đồng chi phí
- Tạo: `ctr.contract.manage` (`App/Contracts/Contracts.cs:185-186`); dự án phải mở `PROJECT_NOT_OPEN` (`:542`); HĐ CĐT lập từ gói thầu phải WON `TENDER_NOT_WON` (`:568`).
- Kiểm: dòng HĐ phải là hạng mục BOQ đã duyệt của dự án (`:595-597`) – áp cho **mọi** loại HĐ; mỗi hạng mục một lần.
- Duyệt: wf `CONTRACT` (`:279-281`), amount = giá trị HĐ (HĐ nguyên tắc: trần giá trị). Điều kiện trình: `CONTRACT_NO_VALUE` / `FRAMEWORK_NO_PRICES` (`:273-275`), ngày ký bắt buộc.
- Cập nhật khi duyệt: ghi COMMITTED (doanh thu hoặc chi phí) **không CBS, không WBS** (`:649-651`), HĐ → ACTIVE; giá trị HĐ đồng bộ sang dự án (`SyncProjectContractValueAsync`, `:261`; dự án không sửa tay được – `CONTRACT_VALUE_LOCKED`, `App/Projects/Projects.cs:166`).
- Ảnh hưởng: nghiệm thu, hồ sơ thanh toán, quyết toán, kiểm soát chi phí (cam kết).

### B6. Ngân sách dự án
- Tạo: `fin.budget.manage`; dự án PLANNING/ACTIVE/ON_HOLD (`PROJECT_NOT_OPEN`, `App/Finance/Budgets.cs:199-201`); một bản nháp / chờ duyệt mỗi lúc (`BUDGET_DRAFT_EXISTS`, `:204`); bản đầu ORIGINAL, sau là REVISED chép dòng từ bản hiện hành (`:205-209`).
- Kế thừa: từ dự toán APPROVED (`ESTIMATE_NOT_APPROVED`, `:301`), tách VL/NC/M theo mã CBS từng yếu tố (`ESTIMATE_ELEMENT_COST_CODE_MISSING`, `ESTIMATE_COST_CODE_MISSING`, `:316-324`; sửa H-03); chi phí gián tiếp chỉ vào khi chọn (`IndirectLines`).
- Duyệt: wf `BUDGET` (`:513`). Khi duyệt: kiểm dự toán nguồn chưa bị thay thế (`BUDGET_SOURCE_ESTIMATE_SUPERSEDED`, `:726-736`), thành bản hiện hành (`MakeCurrentAsync`, `:708`).
- Ảnh hưởng: cổng vượt ngân sách (B5, PO), Cost Control, dự báo, quyết toán chi phí.

### B7. Kế hoạch thi công (WBS, tiến độ)
- Tạo: `prj.wbs.manage` (`App/Construction/Construction.cs:302`), Gantt công việc (`App/Work/Gantt.cs:289-443`); baseline WBS (`App/Construction/WbsBuilder.cs:599`).
- Duyệt: **không** – không có wf cho kế hoạch / baseline / thay đổi tiến độ. Chi tiết `construction-process.md`.
- `prj.Phase` (giai đoạn) có bảng nhưng không có mã dùng (discovery B mục A) → kế hoạch tổng thể theo giai đoạn **chưa có**.

### B8. Khối lượng thực hiện (báo cáo tiến độ hiện trường)
- Tạo: `ops.diary.manage` (`Construction.cs:401-403`); chỉ hạng mục WBS lá, đang hoạt động, không lùi % / ngày, một báo cáo chờ mỗi hạng mục (`PROGRESS_PENDING`, `:520`).
- Kiểm / duyệt: xác nhận bốn mắt `ops.progress.verify`; người báo cáo không tự xác nhận (`FOUR_EYES`, `:449`), `PROGRESS_REGRESSION` (`:458`), `PROGRESS_OUT_OF_ORDER` (`:460`). **Không qua wf**.
- Cập nhật: % và ngày thực tế WBS, % dự án (`:465-467`), đồng bộ một chiều WBS → công việc Gantt (`:469-470`, W2-08).
- Ảnh hưởng: giới hạn nghiệm thu theo khối lượng hiện trường đã xác nhận (B9), EV/CPI ở Cost Control.

### B9. Nghiệm thu
- Tạo: `acp.acceptance.manage`; dự án ACTIVE (biên bản lập trước khi ON_HOLD vẫn xử lý được) `PROJECT_NOT_ACTIVE` (`App/Finance/Acceptance.cs:217-224`).
- Kiểm (khi lưu / trình / duyệt): lũy kế ≤ HĐ + phát sinh `ACCEPTANCE_EXCEEDS_CONTRACT`; nội bộ ≤ BOQ `ACCEPTANCE_EXCEEDS_BOQ` (`:227-241`); ≤ khối lượng hiện trường đã xác nhận `ACCEPTANCE_EXCEEDS_SITE_QUANTITY` (`:265-276`, BAD-002); vấn đề chất lượng mở `ACCEPTANCE_QUALITY_OPEN_ISSUES` khi chính sách BLOCK (`:294-302`, BAD-007).
- Duyệt: wf `ACCEPTANCE` (`:418`); trường điều kiện `overSiteQuantity` (`:827-831`); vượt hiện trường cần ≥ 2 người duyệt khác người lập `ACCEPTANCE_SECOND_APPROVER_REQUIRED` (`:815-821`).
- Cập nhật: khối lượng nghiệm thu dòng HĐ, INCURRED (chi phí hoặc doanh thu) theo WBS đầu biên bản, **CBS = null** (`:772-789`).
- Ảnh hưởng: hồ sơ thanh toán, Cost Control, quyết toán HĐ.

### B10. Thanh toán
- Hồ sơ thanh toán (payment certificate): `acp.claim.manage`; chỉ gom nghiệm thu APPROVED, mỗi nghiệm thu một hồ sơ (`ACCEPTANCE_NOT_APPROVED`, `ACCEPTANCE_ALREADY_CLAIMED`, `App/Finance/Claims.cs:289-291`); thu hồi tạm ứng tối thiểu (`ADVANCE_NOT_RECOVERED`, `:309`).
- Duyệt: wf `PAYMENT_CLAIM` (`:182`). Hướng PAYABLE (thầu phụ): duyệt xong → xác nhận + công nợ phải trả (`:343-350`). Hướng RECEIVABLE (CĐT): duyệt xong → SUBMITTED, sau đó **CĐT xác nhận** bằng thao tác `acp.claim.certify` (`:203-225`) → công nợ phải thu; CĐT từ chối → giải phóng nghiệm thu (`:229`).
- Chi trả: kế hoạch chi wf `PAYMENT_PLAN` (`App/Finance/Payments.cs:215`) → lệnh chi → xác nhận `pay.order.confirm` (`:468-510`): `PAYABLE_OVERPAID`, `DUPLICATE_BANK_REFERENCE`, `INSUFFICIENT_BALANCE`, `PERIOD_CLOSED` (`:478-497`); ghi SETTLED (`:501`). Chi tiết `contract-process.md`.

### B11. Quyết toán
- Quyết toán HĐ: `ctr.contract.manage`, wf `FINAL_SETTLEMENT` (`Claims.cs:434-446`); chặn khi còn nghiệm thu mở / chưa vào hồ sơ, hồ sơ mở / chưa trả, phát sinh chờ, tạm ứng chưa thu hồi, chưa nghiệm thu gì (`:456-463`). Duyệt: điều chỉnh COMMITTED về giá trị nghiệm thu, công nợ hoàn trả bảo hành theo thời hạn bảo hành, biên bản thanh lý (`:493-520`).
- Quyết toán chi phí WBS / dự án: wf `COST_SETTLEMENT` (`App/Finance/CostSettlement.cs:252`; mở lại `:284`) – chi tiết `cost-control-process.md`.
- Quyết toán vốn đầu tư dự án hoàn thành (phía CĐT): **chưa có** (cần xác minh căn cứ pháp lý về hồ sơ quyết toán vốn trước khi thiết kế).
- Đóng dự án: mục 1 (`PROJECT_HAS_OPEN_ITEMS`).

## 3. Ma trận tóm tắt

| Bước | Chứng từ | Người tạo (quyền) | Người duyệt | Trạng thái kết thúc bước | Có trong hệ thống |
|---|---|---|---|---|---|
| B1–B2 | `est.Boq`, `est.Estimate` | `est.boq.manage`, `est.estimate.manage` | wf `ESTIMATE_VERSION`, `COST_ESTIMATE` | APPROVED / SUPERSEDED | ✅ |
| B3 | `tnd.PriceRevision` | `tnd.package.manage` | wf `TENDER_PRICE` (+ `BID_FLOOR`) | giá đã duyệt → SUBMITTED | ✅ (liên kết dự toán tùy chọn) |
| B4 | `tnd.TenderPackage`, `prj.Project` | `tnd.package.manage`, `prj.project.update` | Kết quả thầu: trực tiếp; kích hoạt: wf `PROJECT_ACTIVATION` | WON → PLANNING → ACTIVE | ✅ |
| B5 | `ctr.Contract` | `ctr.contract.manage` | wf `CONTRACT` | ACTIVE | ✅ |
| B6 | `fin.Budget` | `fin.budget.manage` | wf `BUDGET` | APPROVED (IsCurrent) | ✅ |
| B7 | `prj.WbsItem`, `prj.ProjectTask`, baseline | `prj.wbs.manage`, `prj.task.manage` | không | – | 🟡 (không duyệt, không giai đoạn) |
| B8 | `ops.ProgressEntry` | `ops.diary.manage` | `ops.progress.verify` (bốn mắt cứng) | VERIFIED | ✅ |
| B9 | `acp.Acceptance` | `acp.acceptance.manage` | wf `ACCEPTANCE` | APPROVED | ✅ |
| B10 | `acp.PaymentClaim`, `fin.Payable/Receivable`, `pay.*` | `acp.claim.manage`, `pay.plan.manage` | wf `PAYMENT_CLAIM`, `PAYMENT_PLAN`; CĐT: `acp.claim.certify` | CERTIFIED / PAID | ✅ |
| B11 | `ctr.Settlement`, `fin.CostSettlement` | `ctr.contract.manage`, `fin.budget.manage` | wf `FINAL_SETTLEMENT`, `COST_SETTLEMENT` | APPROVED | ✅ (HĐ, chi phí) / ❌ (vốn đầu tư) |

Quyền lập quyết toán chi phí: `fin.budget.manage` (`App/Finance/CostSettlement.cs:204,227,243`); xem `fin.report.view` (`:170,180`).

## 4. Khoảng trống

| ID | Mức | Khoảng trống | Bằng chứng |
|---|---|---|---|
| K-01 | Medium | Quy trình mặc định chỉ là 1 bước "Ban lãnh đạo" giống nhau cho mọi loại hình doanh nghiệp (không theo mô hình kinh doanh – xem BAD-013); loại chứng từ ngoài danh sách 25 loại trả `NO_WORKFLOW` | `Infrastructure/Bootstrap/Bootstrapper.cs:195-245`; `WorkflowService.cs:287-288`. *Đính chính 21/12/2026: bản đầu ghi "không có quy trình mặc định" là sai.* |
| K-02 | High | Quy trình theo **chi nhánh** chỉ có tác dụng với `PROJECT_ACTIVATION`: 25/26 nơi trình duyệt truyền `BranchId = null`, nên định nghĩa gắn chi nhánh bị loại và vai trò duyệt không xét chi nhánh | `WorkflowService.cs:271-278`; `App/Projects/Projects.cs:226` (nơi duy nhất truyền chi nhánh); các nơi khác, ví dụ `App/Purchasing/PurchaseOrders.cs:245-246` |
| K-03 | High | Kế hoạch tổng thể / giai đoạn chưa có (`prj.Phase` không có mã dùng); kế hoạch, baseline, thay đổi tiến độ không có phê duyệt; không có Change Request | discovery B mục A, B |
| K-04 | High | Hợp đồng, phát sinh, quyết toán HĐ ghi cam kết không CBS / WBS; nghiệm thu ghi thực hiện không CBS → cost control theo CBS phụ thuộc bước phân bổ thủ công | `Contracts.cs:649-651`, `:698-700`; `Acceptance.cs:772-789`; `Claims.cs:502-504` |
| K-05 | High | Hoàn công, bàn giao, bảo hành chưa có chứng từ / trạng thái; COMPLETED không đòi tiến độ 100 % hay hoàn công | `Dom/Constants.cs:28-34`; xem `acceptance-settlement-process.md` |
| K-06 | Medium | Giá dự thầu không bắt buộc gắn dự toán đã duyệt (EstimateId tùy chọn) | `Tenders.cs:166-170` |
| K-07 | Medium | Ghi kết quả thầu (WON/LOST) không qua duyệt | `Tenders.cs:221-241` |
| K-08 | Medium | Phân tách nhiệm vụ chỉ so **người trình**, không so người lập chứng từ: người lập PO có thể duyệt nếu người khác trình hộ (trừ nghiệm thu vượt hiện trường) | `WorkflowService.cs:352-353`; ngoại lệ `Acceptance.cs:815-821` |
| K-09 | Medium | Quyền `*.approve` (PR, PO, ngân sách, dự toán, phát sinh) có trong danh mục nhưng không được kiểm → ma trận vai trò gây hiểu nhầm | `Dom/Permissions.cs:123,139,142,150,177` |
| K-10 | Medium | `ESTIMATE_ADJUSTMENT` khai báo nhưng không có handler | `Dom/Constants.cs:85,117` |
| K-11 | Medium | Quyết toán vốn đầu tư cho mô hình Chủ đầu tư chưa có | discovery B mục A (Quyết toán) |
| K-12 | Low | Vai trò thành viên dự án cố định 10 giá trị, không cấu hình | `Dom/Constants.cs:37-41` |

Không phát hiện khoảng trống mức Critical còn mở trên luồng này sau Đợt 1–2 (các lỗi High H-01, H-08 đã có test – BAD-001).

# Quy trình Hợp đồng thầu phụ: HĐ thầu phụ → Giao việc → Thi công → Xác nhận khối lượng → Nghiệm thu → Đối chiếu HĐ → Đề nghị thanh toán → Thanh toán → Công nợ

Phạm vi: hợp đồng chi phí (chiều COST: SUBCONTRACT, SUPPLY, SERVICE, EQUIPMENT_RENTAL – `Dom/Commercial.cs:168-174`); trọng tâm là thầu phụ.
Hợp đồng doanh thu (INVESTOR, MAIN_CONTRACTOR) dùng chung bộ máy, khác ở chiều phải thu – nêu ở cuối mỗi bước khi khác biệt.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (gồm Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- "Duyệt wf `X`" = engine phê duyệt (`App/Workflow/WorkflowService.cs:281-321`); quy trình mặc định 1 bước "Ban lãnh đạo" cho 25 loại chứng từ (`Infrastructure/Bootstrap/Bootstrapper.cs:195-245`); thiếu định nghĩa → `NO_WORKFLOW` (`:287-288`); người trình không tự duyệt (`:352-353`).
- `ctr.contract.approve` chỉ dùng cho **chấm dứt** hợp đồng (`App/Contracts/Contracts.cs:295`); `ctr.variation.approve` (`Dom/Permissions.cs:150`) không được mã kiểm tra.
- Điều khoản pháp lý của hợp đồng xây dựng (tạm ứng, bảo lãnh, giữ lại bảo hành, điều chỉnh giá): cần xác minh căn cứ – hệ thống chỉ lưu tỷ lệ và kiểm số học.
- "Chưa có" = không tìm thấy mã thực thi.

## 1. Các bước

### S0. Gói thầu phụ và chọn thầu (tùy chọn)
- Gói thầu phụ: `App/Subcontracts/WorkPackages.cs` – `PROJECT_NOT_OPEN` (`:183`), `QTY_EXCEEDS_BOQ` (`:208`), `PACKAGE_EMPTY` (`:153`), `PACKAGE_HAS_RFQ` (`:161`); tạo RFQ loại SUBCONTRACT (`:148-170`).
- Chọn thầu: wf `QUOTE_AWARD` (`App/Rfqs/Rfqs.cs:360`). **Không bắt buộc** – hợp đồng thầu phụ lập trực tiếp được (`Contracts.cs:185-186`; `RfqAwardId` tùy chọn `:574`).

### S1. Lập và duyệt hợp đồng thầu phụ
- Tạo: `ctr.contract.manage` + quyền dự án (`Contracts.cs:185-186`); từ kết quả chọn thầu (`:211-216`, `AWARD_NOT_APPROVED` `:577`).
- Kế thừa: dòng hợp đồng **phải** là hạng mục của BOQ đã duyệt của dự án, mỗi hạng mục một lần (`:592-600`); đối tác, gói thầu phụ (`PACKAGE_HAS_CONTRACT` `:587`, `PACKAGE_CANCELLED` `:589`).
- Kiểm: `PROJECT_NOT_OPEN` (`:542`), `DUPLICATE_CONTRACT_NO` (`:560`), `AWARD_HAS_CONTRACT` / `AWARD_HAS_PO` (`:580-581`).
- Trình: `INVALID_STATUS` (`:269`), `FRAMEWORK_NO_PRICES` (`:273`), `CONTRACT_NO_VALUE` (`:275`), ngày ký bắt buộc; duyệt wf `CONTRACT` (`:279`) – chỉ trường điều kiện chung (amount, projectId, department).
- Duyệt xong: ACTIVE; ghi **COMMITTED** toàn giá trị, **không mã chi phí, không WBS** (`:649-651`) – phân bổ theo split của hợp đồng (`App/Finance/CostAllocation.cs:514-524`); hợp đồng nguyên tắc không cam kết.
- Ảnh hưởng: giá trị hợp đồng doanh thu đồng bộ vào dự án (`:261,697`).

### S2. Giao việc cho thầu phụ — **chưa có**
- Không có lệnh giao việc / phiếu giao khoán gắn hợp đồng, hạng mục, khối lượng, thời hạn. `ops.ProgressEntry.ContractId` tồn tại ở DB (`mig/V003:1261`) nhưng mã ứng dụng không đọc / ghi (xem `construction-process.md` C-K02).

### S3. Thi công và xác nhận khối lượng hiện trường
- Khối lượng hiện trường = báo cáo tiến độ WBS có xác nhận bốn mắt (`App/Construction/Construction.cs:445-476`) – **theo hạng mục WBS, không theo hợp đồng / thầu phụ**.
- Chưa có: xác nhận khối lượng riêng của từng thầu phụ (biên bản xác nhận KL thầu phụ) trước nghiệm thu.

### S4. Nghiệm thu khối lượng thầu phụ
- Tạo: `acp.acceptance.manage`; loại SUBCONTRACTOR (`App/Finance/Acceptance.cs:319`); dự án phải mở (`PROJECT_NOT_ACTIVE`, `:217-224`).
- Đối chiếu hợp đồng: `LINE_NOT_IN_CONTRACT` (`:619,776`), `ACCEPTANCE_EXCEEDS_CONTRACT` (`:609,622,670,725,763,778`), hợp đồng nguyên tắc không nghiệm thu (`FRAMEWORK_CONTRACT`, `:653`).
- Đối chiếu hiện trường: vượt KL hiện trường → `ACCEPTANCE_EXCEEDS_SITE_QUANTITY` theo chính sách dự án BLOCK / SECOND_APPROVER (`:244-276`, đặt bởi `fin.budget.manage` `:486-492`; mặc định BLOCK `mig/V102:16-21`, BAD-002); khi cho phép,
  cần người duyệt thứ hai (`ACCEPTANCE_SECOND_APPROVER_REQUIRED`, `:815-821`) và trường điều kiện `overSiteQuantity` (`:827-831`).
- Chất lượng: NCR / kiểm tra chưa đạt → OFF/WARN/BLOCK (`ACCEPTANCE_QUALITY_OPEN_ISSUES`, `:281-302`; BAD-007).
- Trình: `ACCEPTANCE_EMPTY` (`:394`), `CONTRACT_NOT_ACTIVE` (`:406`); duyệt wf `ACCEPTANCE` (`:418`).
- Duyệt xong: ghi **INCURRED** (không mã chi phí, WBS đầu phiếu – `:772-789`). Thu hồi nghiệm thu: `acp.acceptance.approve` (`:440-442`), `ACCEPTANCE_IN_CLAIM` (`:450`), `ACCEPTED_QUANTITY_MISMATCH` (`:460`).

### S5. Phát sinh hợp đồng (biến động phạm vi)
- Tạo: `ctr.contract.manage`; `CONTRACT_NOT_ACTIVE` (`Contracts.cs:354`), `FRAMEWORK_NO_VARIATION` (`:356`), `VARIATION_BELOW_ACCEPTED` (`:465`), `VARIATION_NEEDS_BOQ_ITEM` (`:472`), `VARIATION_PRICE_MISMATCH` (`:504`).
- Duyệt wf `VARIATION` (`:394`); duyệt xong điều chỉnh COMMITTED (`:698-700`). Phát sinh đang chờ chặn chấm dứt (`VARIATION_PENDING`, `:309`) và quyết toán.

### S6. Đề nghị thanh toán (hồ sơ thanh toán theo nghiệm thu)
- Tạo: `acp.claim.manage` (`App/Finance/Claims.cs:129,136,273`); từ nghiệm thu đã duyệt (`ACCEPTANCE_NOT_APPROVED` `:289`), chưa vào đợt khác (`ACCEPTANCE_ALREADY_CLAIMED` `:291`);
  thu hồi tạm ứng đủ (`ADVANCE_NOT_RECOVERED` `:309`); `CLAIM_NOT_POSITIVE` (`:172,294,315`); hồ sơ bắt buộc (`CLAIM_DOCS_MISSING` `:175`); `CONTRACT_NOT_ACTIVE` (`:180`).
- Duyệt wf `PAYMENT_CLAIM` (`:182`). Duyệt xong (chiều PAYABLE): xác nhận và **tạo công nợ phải trả** (`:337-360`). Chiều RECEIVABLE: SUBMITTED, chờ CĐT xác nhận (`acp.claim.certify`, `:203-231`).

### S7. Hóa đơn và đối chiếu
- Hóa đơn thầu phụ phải theo đợt đã xác nhận: `CLAIM_NOT_CERTIFIED` (`App/Finance/Debts.cs:624`), `INVOICE_EXCEEDS_CLAIM` (`:626,629`), `INVOICE_UNDER_CONTRACT` (`:642`), `DUPLICATE_INVOICE` (`:541`).
- Tạm ứng hợp đồng: `fin.payable.manage` (`Debts.cs:287-289`), `CONTRACT_NOT_ACTIVE` (`:290`), `NO_ADVANCE_TERM` (`:291`), ≤ % hợp đồng, `ADVANCE_EXISTS` (`:304`) – **tạo công nợ tạm ứng trực tiếp, không qua wf**.

### S8. Kế hoạch thanh toán và chi
- Kế hoạch: `pay.plan.manage` (`App/Finance/Payments.cs:103,144`); `PAYABLE_CLOSED` (`:145`), `PAYABLE_ALREADY_PLANNED` (`:147`), `PAYABLE_OVER_SCHEDULED` (`:149`); duyệt wf `PAYMENT_PLAN` (`:215`);
  điều chỉnh số được duyệt `pay.plan.approve` (`:224-226`).
- Lệnh chi: `pay.plan.manage` (`:413-415`, khóa idempotency `App/Abstractions/Idempotency.cs:9-14`): `PLAN_NOT_APPROVED` (`:422`), `LINE_NOT_APPROVED` (`:429`), `ORDER_EXISTS` (`:431`), `INSUFFICIENT_FUNDS` (`:442`).
- Xác nhận ngân hàng: `pay.order.confirm` (`:468-510`): `ALREADY_CONFIRMED` (`:478`), `BANK_ACCOUNT_CLOSED` (`:484`), `PERIOD_CLOSED` (`:487`), `INSUFFICIENT_BALANCE` (`:489`),
  `DUPLICATE_BANK_REFERENCE` (`:491`), `PAYABLE_OVERPAID` (`:497`); ghi SETTLED (`:501`).

### S9. Công nợ và quyết toán hợp đồng
- Công nợ phải trả cập nhật theo lệnh chi đã xác nhận. Quyết toán hợp đồng: `acceptance-settlement-process.md` (Claims.cs:405-520).
- Chấm dứt hợp đồng: `ctr.contract.approve` (`Contracts.cs:293-320`), `CONTRACT_HAS_ACCEPTANCE` (`:311`), đảo cam kết.

## 2. Ma trận tóm tắt

| Bước | Tạo (quyền) | Duyệt | Sổ chi phí / công nợ | Có trong hệ thống |
|---|---|---|---|---|
| Chọn thầu phụ | `pur.order.manage` | wf `QUOTE_AWARD` | – | có, không bắt buộc |
| HĐ thầu phụ | `ctr.contract.manage` | wf `CONTRACT` | COMMITTED (không CBS/WBS) | có |
| Giao việc | – | – | – | **chưa có** |
| Xác nhận KL thầu phụ | – | – | – | **chưa có** (chỉ KL WBS chung) |
| Nghiệm thu | `acp.acceptance.manage` | wf `ACCEPTANCE` | INCURRED (không CBS) | có |
| Phát sinh | `ctr.contract.manage` | wf `VARIATION` | COMMITTED ± | có |
| Đề nghị thanh toán | `acp.claim.manage` | wf `PAYMENT_CLAIM` | tạo công nợ phải trả | có |
| Tạm ứng | `fin.payable.manage` | trực tiếp | công nợ tạm ứng | có, không wf |
| Kế hoạch / lệnh chi | `pay.plan.manage` | wf `PAYMENT_PLAN` + `pay.order.confirm` | SETTLED | có |

## 3. Khoảng trống

| Mã | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| S-K01 | High | Chưa có giao việc và xác nhận khối lượng theo thầu phụ – nghiệm thu thầu phụ chỉ đối chiếu KL hiện trường tổng của WBS, không tách theo nhà thầu. | `Construction.cs:445-476` |
| S-K02 | High | Cam kết hợp đồng / nghiệm thu không có mã chi phí và WBS trên bút toán – phụ thuộc split; thiếu split thì báo cáo chi phí theo CBS lệch. | `Contracts.cs:649-651`; `Acceptance.cs:772-789` |
| S-K03 | High | Tạm ứng hợp đồng tạo công nợ trực tiếp không qua wf, không kiểm bảo lãnh tạm ứng (cần xác minh căn cứ). | `Debts.cs:284-306` |
| S-K04 | Medium | Hợp đồng thầu phụ không bắt buộc qua chọn thầu; không có cấu hình "giá trị > X phải có chọn thầu". | `Contracts.cs:574` |
| S-K05 | Medium | wf `CONTRACT`, `VARIATION`, `PAYMENT_CLAIM` không có trường điều kiện loại hợp đồng / chiều – không tách tuyến duyệt thầu phụ với HĐ doanh thu. | handler chỉ khai báo trường ở `Acceptance.cs:827-831` |
| S-K06 | Medium | `ctr.variation.approve` khai báo không dùng. | `Dom/Permissions.cs:150` |
| S-K07 | Low | Chưa có đánh giá năng lực / xếp hạng thầu phụ sau hợp đồng. | không tìm thấy mã |

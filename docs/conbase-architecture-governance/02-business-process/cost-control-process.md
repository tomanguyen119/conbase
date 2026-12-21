# Quy trình Kiểm soát chi phí: Ngân sách → Cam kết → Thực tế → Dự báo → Chênh lệch → Điều chỉnh → Quyết toán chi phí

Phạm vi: kiểm soát chi phí dự án theo mô hình **Ngân sách (BUDGET) – Cam kết (COMMITTED) – Thực hiện (INCURRED) – Đã chi (SETTLED)** trên sổ cái dự án
(`fin.ProjectLedger`), chiều **mã chi phí (CBS) × hạng mục WBS**. Đây là nguồn số liệu duy nhất cho báo cáo chi phí / EAC / quyết toán.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (gồm Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- Giai đoạn sổ: `COMMITTED`, `INCURRED`, `SETTLED` (`Dom/Commercial.cs:189-191`). Mọi bút toán đi qua `Ledger.PostAsync` → `CostPolicyGate.EnsureAsync`
  (`App/Purchasing/Ledger.cs:95,132`; `App/Finance/CostAllocation.cs:439-447`), khóa kỳ `PERIOD_CLOSED` (`Ledger.cs:130,145`), đảo bút toán `ReverseAsync` (`:136`).
- `fin.budget.approve` (`Dom/Permissions.cs:177`) khai báo nhưng **không được mã kiểm tra**.
- "Chưa có" = không tìm thấy mã thực thi. Quy định kế toán giá thành (TT200/TT133…): cần xác minh căn cứ – hệ thống không khẳng định tuân thủ.

## 1. Các bước

### K1. Ngân sách
- Tạo: `fin.budget.manage`, dự án PLANNING/ACTIVE/ON_HOLD (`PROJECT_NOT_OPEN`, `App/Finance/Budgets.cs:198-201`); một bản nháp / chờ duyệt mỗi dự án (`BUDGET_DRAFT_EXISTS`, `:204`).
  Bản đầu ORIGINAL, sau đó REVISED, chép dòng của bản hiện hành (`:207-209`).
- Kế thừa: từ dự toán đã duyệt (`ESTIMATE_NOT_APPROVED` `:301`, yếu tố chi phí phải có mã `ESTIMATE_ELEMENT_COST_CODE_MISSING` / `ESTIMATE_COST_CODE_MISSING` `:320,324`,
  `ESTIMATE_EMPTY` `:351`, `COST_CODE_INACTIVE` `:354`) hoặc nhập Excel (`:427-430`). Dòng = mã chi phí + WBS tùy chọn + phân kỳ (`:13,30`).
- Trình: `INVALID_STATUS` (`:508`), `BUDGET_EMPTY` (`:509`); duyệt wf `BUDGET` (`:513`).
- Duyệt xong: bản mới thành hiện hành (`MakeCurrent`, `:703-710`); dự toán nguồn đã bị thay thế → `BUDGET_SOURCE_ESTIMATE_SUPERSEDED` (`:726-736`).
- CBS là danh mục **cấp tenant** (`UX_est_CostCode_1 (TenantId, CostCode)`, `mig/V003:484`).

### K2. Cam kết (COMMITTED)
| Nguồn | Thời điểm | Mã chi phí / WBS trên bút toán | Bằng chứng |
|---|---|---|---|
| Đơn mua hàng | wf `PURCHASE_ORDER` duyệt | CBS theo dòng, không WBS | `App/Purchasing/PurchaseOrders.cs:500-509` |
| Hợp đồng chi phí | wf `CONTRACT` duyệt | không CBS, không WBS (split HĐ) | `App/Contracts/Contracts.cs:649-651` |
| Phát sinh | wf `VARIATION` duyệt | như hợp đồng | `Contracts.cs:698-700` |
| Quyết toán HĐ | wf `FINAL_SETTLEMENT` duyệt | điều chỉnh cam kết | `App/Finance/Claims.cs:502-504` |
- Kiểm khi ghi: `BUDGET_EXCEEDED` theo mã chi phí và tổng dự án – **chỉ COMMITTED, chỉ khi quy tắc vượt ngân sách của dự án = BLOCK** (`CostAllocation.cs:482-514`; mặc định NONE `mig/V064:33-36`);
  `WBS_REQUIRED` khi quy tắc thiếu WBS = BLOCK (`:544-557`; mặc định WARN `mig/V063:78-82`); `WBS_NOT_COST_BEARING` (`:533-539`); `WBS_SETTLED` (`:454-477`).
- Đề nghị mua **không** tạo cam kết và không kiểm ngân sách (xem `procurement-process.md` P-K03).

### K3. Thực tế (INCURRED)
| Nguồn | Bằng chứng |
|---|---|
| Xuất / hoàn / hủy hỏng vật tư (CBS dòng, WBS đầu phiếu) | `App/Inventory/Inventory.cs:712-717` |
| Nghiệm thu (không CBS, WBS đầu phiếu) | `App/Finance/Acceptance.cs:772-789` |
| Hóa đơn không theo PO | `App/Finance/Debts.cs:451,454` |
| Đề nghị chi phí / phiếu chi | `App/Finance/Expenses.cs:318` (`PROJECT_NOT_OPEN` `:243`, `PERIOD_CLOSED` `:255,279`) |
| Nhân công (nhập lô) | `App/Finance/Budgets.cs:592-620` (`fin.cost.import`; `LABOR_BATCH_EXISTS` `:611`) |
| Thiết bị, khấu hao | `App/Equipment/Equipment.cs:578,726,774`; `Depreciation.cs:176` |
- Chưa có: giai đoạn "trích trước / dồn tích" (accrued) và "đã ghi nhận vào giá vốn" (recognized) – chỉ có COMMITTED / INCURRED / SETTLED.

### K4. Dự báo (ETC / EAC)
- Nhập dự báo còn lại theo mã chi phí (± WBS): `fin.budget.manage` (`Budgets.cs:550-560`), phương pháp nhập tay hoặc KL còn lại × đơn giá (`:553-560`); xem `fin.report.view` (`:540-544`).
- EAC theo phương pháp dự án COMMITTED / BUDGET_REMAINING / CPI; có dự báo nhập tay thì ưu tiên (`App/Finance/CostControl.cs:20-27,145-162`); EV = ngân sách × % tiến độ WBS đã xác nhận (`:145`). BAD-016.
- Chính sách dự án (quy tắc thiếu WBS, vượt ngân sách, phương pháp EAC): `SavePolicy` có audit (`CostAllocation.cs:104-107,411-428`).

### K5. Chênh lệch
- Báo cáo kiểm soát chi phí: chênh lệch = ngân sách − EAC, cờ vượt khi quy tắc ≠ NONE (`CostControl.cs:158-159`); xem `fin.report.view` (`:241-253`).
- Chưa có: ngưỡng cảnh báo % theo mã chi phí, cảnh báo chủ động (thông báo) khi vượt, giải trình chênh lệch có duyệt.

### K6. Điều chỉnh
- Điều chỉnh ngân sách = lập phiên bản REVISED và duyệt lại wf `BUDGET` (K1). Không có chứng từ "chuyển ngân sách giữa mã chi phí" riêng; không có quỹ dự phòng (contingency) quản lý riêng.
- Phân bổ chi phí: phương pháp VALUE / RATIO / QUANTITY / TIME / FACTOR (`CostAllocation.cs:19`); `NO_ALLOCATION` (`:302`), `NO_SPREAD_TARGET` (`:340`).

### K7. Quyết toán chi phí (khóa phạm vi)
- Tạo / trình: `fin.budget.manage` (`App/Finance/CostSettlement.cs:204,227,243`); `SETTLEMENT_OVERLAP` (`:215`), `SETTLEMENT_EMPTY` (`:248`); duyệt wf `COST_SETTLEMENT` (`:252`).
- Duyệt xong: phạm vi (dự án hoặc WBS) bị khóa – chi phí mới của nguồn "chặn được" → `WBS_SETTLED`. Nguồn chặn = PO, CONTRACT, VARIATION, STOCK, ACCEPTANCE, SETTLEMENT, INVOICE, EXPENSE
  + EQUIPMENT, LABOR (`CostAllocation.cs:30-31,39`). **Phiếu chi tiền mặt và khấu hao không bị chặn** – hiện là "ghi sau quyết toán".
- Mở lại: yêu cầu có lý do, duyệt lại cùng wf `COST_SETTLEMENT` (`CostSettlement.cs:275-288`).

## 2. Ma trận tóm tắt

| Bước | Tạo (quyền) | Duyệt | Cấu hình theo dự án | Có trong hệ thống |
|---|---|---|---|---|
| Ngân sách | `fin.budget.manage` | wf `BUDGET` | – | có |
| Cam kết | theo chứng từ nguồn | wf của nguồn | BudgetOverrunRule, MissingWbsRule | có |
| Thực tế | theo chứng từ nguồn | wf / trực tiếp | MissingWbsRule | có (thiếu accrued) |
| Dự báo | `fin.budget.manage` | trực tiếp | EacMethod | có |
| Chênh lệch | `fin.report.view` | – | – | có (không ngưỡng / cảnh báo) |
| Điều chỉnh | `fin.budget.manage` | wf `BUDGET` (bản REVISED) | – | có (không chuyển ngân sách / dự phòng) |
| Quyết toán chi phí | `fin.budget.manage` | wf `COST_SETTLEMENT` | – | có |

## 3. Khoảng trống

| Mã | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| CC-K01 | High | Khóa quyết toán không chặn phiếu chi tiền mặt và khấu hao → chi phí vẫn vào phạm vi đã quyết toán. | `CostAllocation.cs:30-31,39` |
| CC-K02 | High | Kiểm ngân sách chỉ cho cam kết và chỉ khi dự án đặt BLOCK (mặc định NONE); chi phí thực tế không cam kết trước (xuất kho, chi phí, nhân công) không bao giờ bị kiểm. | `CostAllocation.cs:482-488`; `mig/V064:33-36` |
| CC-K03 | High | Cam kết HĐ / nghiệm thu không mang CBS – báo cáo theo mã chi phí phụ thuộc split; thiếu split thì dồn về "không mã". | `Contracts.cs:649-651`; `Acceptance.cs:772-789` |
| CC-K04 | Medium | Chưa có giai đoạn accrued / recognized; chưa liên kết giá vốn kế toán theo tiến độ (cần xác minh căn cứ). | `Dom/Commercial.cs:189-191` |
| CC-K05 | Medium | CBS chỉ cấp tenant – tập đoàn đa công ty / loại công trình không có CBS riêng (liên quan BAD-015 đề xuất). | `mig/V003:484` |
| CC-K06 | Medium | Không có chứng từ chuyển ngân sách / quỹ dự phòng; mọi điều chỉnh là cả phiên bản mới. | `Budgets.cs:196-214` |
| CC-K07 | Medium | Không có ngưỡng cảnh báo vượt chi phí và giải trình chênh lệch có duyệt. | `CostControl.cs:158-159` |
| CC-K08 | Low | Dự báo nhập trực tiếp, không duyệt; một con số mỗi ngày mỗi khóa. | `Budgets.cs:546-560` |

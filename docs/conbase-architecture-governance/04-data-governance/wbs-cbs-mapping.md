# Ánh xạ WBS – CBS – Cost Control: kiểm tra áp dụng thống nhất

Ba trục: **WBS** (`prj.WbsItem`, phạm vi công việc theo dự án), **CBS** (`est.CostCode`, loại chi phí, dùng chung tenant), **giai đoạn kiểm soát**
(`fin.ProjectLedger.Stage` COMMITTED / INCURRED / SETTLED; ngân sách `fin.BudgetLine`; dự báo `fin.CostForecast`; quyết toán `fin.CostSettlement`).
Ngân sách được lập trên ô WBS × CBS (`fin.BudgetLine.WbsItemId`, `CostCodeId`, duy nhất theo `(BudgetId, CostCodeId, WbsItemId)`).

## 1. Cơ chế đưa chi phí về ô WBS × CBS

1. Chứng từ ghi `LedgerPosting(ProjectId, Category, Stage, CostCodeId?, PartnerId?, Amount, SourceType, SourceId, SourceLineId, …, WbsItemId?)`
   (`Purchasing/Ledger.cs:15-17`) qua `LedgerPoster` (kiểm kỳ khóa, quy đổi ngoại tệ, `CostPolicyGate`) – `Ledger.cs:86-145`.
2. `fin.fn_ProjectCostAllocated(@tenantId, @projectId, @decimals)` (bản hiện hành `V110__po_settlement_allocation.sql:10-52`) chỉ đọc `Category = COST`,
   `Stage IN (COMMITTED, INCURRED)` (V110:34) và chọn phân bổ theo thứ tự:
   - **LINE**: phân bổ riêng của chính dòng nguồn (`fin.CostAllocation.SourceLineId = SourceLineId`), rồi **OWN**: phân bổ cả chứng từ (V110:17-20, 37);
   - **DOCUMENT**: `WbsItemId` có sẵn trên dòng sổ (khi không có phân bổ riêng);
   - **CONTRACT**: chỉ cho ACCEPTANCE / VARIATION / SETTLEMENT **khi dòng sổ không có WbsItemId** – kế thừa phân bổ cấp chứng từ của HĐ (V110:21-27, 36);
   - **PO**: chỉ cho PO_SETTLEMENT khi không có WbsItemId – kế thừa phân bổ của đơn hàng (V110:28-33);
   - **NONE**: giữ nguyên `WbsItemId`, `CostCodeId` của dòng sổ (V110:51-52).
   Dòng phân bổ thay **cả** WBS và CBS nếu có; dòng phân bổ không có CBS giữ CBS của dòng sổ (`COALESCE(al.CostCodeId, b.CostCodeId)`, V110:42).
3. Cổng trước khi ghi (`CostAllocation.cs:441-558`):
   - `EnsureCostBearingAsync`: không ghi vào WBS đặt "không nhận chi phí" (V069).
   - `EnsureWbsAsync`: dự án `MissingWbsRule = BLOCK` → nguồn **Blockable** không có WBS và không có phân bổ bị chặn. Mặc định `WARN` (V063:78).
   - `EnsureSettlementAsync`: từ BAD-028 (Đợt 6, D6-02) **mọi** dòng chi phí mới (COST, COMMITTED/INCURRED, số tiền > 0) ghi qua `LedgerPoster`, bất kể nguồn, không được ghi vào phạm vi đã quyết toán; nơi ghi xác định theo thứ tự của hàm phân bổ (phân bổ dòng → phân bổ chứng từ → WBS trên dòng → kế thừa HĐ/PO – `CostPolicyGate.LandingWbs`). Dòng đảo (âm) vẫn được ghi.
   - `EnsureBudgetAsync`: `BudgetOverrunRule = BLOCK` (mặc định `NONE`, V064:34) – **chỉ** dòng `Stage = COMMITTED` của nguồn Blockable (`CostAllocation.cs:484-485`).
   - Blockable = PO, CONTRACT, VARIATION, STOCK, ACCEPTANCE, SETTLEMENT, AP_INVOICE, EXPENSE (`CostAllocation.cs:30-31`); danh sách SettlementGated đã bỏ ở BAD-028;
     nguồn phân bổ được = PO, CONTRACT, VARIATION, STOCK, EQUIPMENT, ACCEPTANCE, LABOR, SETTLEMENT, AP_INVOICE, EXPENSE, CASH_VOUCHER, EQUIPMENT_DEPRECIATION (`:21-23`).

## 2. Ma trận nguồn ghi sổ (toàn bộ đường ghi trong `src/`)

Danh sách lấy từ mọi lời gọi `LedgerPoster.PostAsync/PostAtAsync` (`LedgerRepository.PostAsync` là đường INSERT duy nhất – `PurchaseRepositories.cs:620-631`).
"Chứng từ" = SourceType / SourceId / SourceLineId trên sổ (luôn có). "fn" = cách `fn_ProjectCostAllocated` đưa về ô.

| # | Nguồn (SourceType) | Category / Stage | CBS (CostCodeId) | WBS (WbsItemId) | Đối tác | Bằng chứng | fn / cổng |
|---|---|---|---|---|---|---|---|
| 1 | PO | COST / COMMITTED | theo dòng PO; dòng điều chỉnh (−AdjustmentId) = null | **null** (dòng PO có `BoqItemId` → `est.BoqItem.WbsItemId` nhưng không dùng) | NCC | `Purchasing/PurchaseOrders.cs:506-509` | LINE/OWN nếu có phân bổ, còn lại NONE; Blockable |
| 2 | PO_SETTLEMENT | COST / COMMITTED (điều chỉnh) + INCURRED (giao thẳng, chênh lệch giá) | theo dòng PO; dòng tổng (line 0) = null | null | NCC | `Finance/SupplierPayments.cs:531-555` | PO (kế thừa đơn hàng, V110); ngoài cổng thiếu WBS/ngân sách; qua cổng quyết toán từ BAD-028 |
| 3 | CONTRACT (HĐ chi phí, không nguyên tắc) | COST hoặc REVENUE / COMMITTED = OriginalValue | **null**, trừ khi mọi dòng HĐ cùng một mã (BAD-027) | **null** | Bên HĐ | `Contracts/Contracts.cs:648-650` | OWN nếu HĐ được phân bổ, còn lại NONE; Blockable |
| 4 | VARIATION | COST/REVENUE / COMMITTED = ProposedAmount | null | null | Bên HĐ | `Contracts.cs:697-700` | OWN → CONTRACT → NONE; Blockable |
| 5 | SETTLEMENT (quyết toán HĐ) | COST/REVENUE / COMMITTED = AcceptedValue − CurrentValue | null | null | Bên HĐ | `Finance/Claims.cs:502-504` | OWN → CONTRACT → NONE; Blockable |
| 6 | ACCEPTANCE | COST/REVENUE / INCURRED theo dòng | theo mã chi phí của dòng BOQ sau dòng HĐ (BAD-027, D6-02); trước Đợt 6 = null, bút toán cũ không sửa | `acp.Acceptance.WbsItemId` (đầu phiếu) | Bên HĐ | `Finance/Acceptance.cs:772-790` | OWN → DOCUMENT (nếu có WBS: **không** kế thừa CBS của HĐ) → CONTRACT; Blockable |
| 7 | STOCK (ISSUE, RETURN_FROM_SITE, DAMAGE, ADJUSTMENT) | COST / INCURRED | theo dòng phiếu | `inv.StockDocument.WbsItemId` (đầu phiếu) | – | `Inventory/Inventory.cs:711-716`; loại `Domain/Operations.cs:28` | LINE/OWN → DOCUMENT → NONE; Blockable |
| 8 | AP_INVOICE (không PO, không hồ sơ TT; hoặc chênh lệch với phiếu nhập) | COST / INCURRED | **null** (`fin.ApInvoice` không có cột CostCodeId/WbsItemId) | null | NCC | `Finance/Debts.cs:451-455` | OWN → NONE; Blockable |
| 9 | EXPENSE (phiếu YC thanh toán chi phí) | COST / INCURRED (trước VAT) | `fin.ExpenseRequest.CostCodeId` | **null** (bảng không có WBS) | NCC | `Finance/Expenses.cs:318-319` | OWN → NONE; Blockable |
| 10 | LABOR (HrOnline / nhập tay) | COST / INCURRED | theo dòng nhập (nếu có); không dòng → null | theo dòng nhập (nếu có) | – | `Finance/Budgets.cs:617-620` | LINE/OWN → DOCUMENT → NONE; cổng quyết toán, ngoài cổng thiếu WBS/ngân sách |
| 11 | EQUIPMENT – chi phí nhập tay | COST / INCURRED | tùy chọn | tùy chọn | – | `Equipment/Equipment.cs:774-776` | như 10 |
| 12 | EQUIPMENT – đơn giá ngày (điều động) | COST / INCURRED | **null** | **null** (`eqp.Assignment` không có WBS) | – | `Equipment.cs:578-579` | OWN → NONE; cổng quyết toán |
| 13 | EQUIPMENT – chi phí bảo dưỡng | COST / INCURRED | null | null | – | `Equipment.cs:726-727` | OWN → NONE; cổng quyết toán |
| 14 | EQUIPMENT_DEPRECIATION | COST / INCURRED (chia theo ngày điều động) | null | null | – | `Equipment/Depreciation.cs:176-177` | OWN → NONE; cổng quyết toán từ BAD-028 (chỉ chặn khi đã phân bổ vào WBS/dự án đã quyết toán) |
| 15 | CASH_VOUCHER (phiếu chi khác phân bổ dự án) | COST / INCURRED **và** SETTLED | `pay.CashVoucherAllocation.CostCodeId` | null (bảng phân bổ không có WBS – V044:15-29) | – | `Finance/CashVouchers.cs:456-459` | OWN → NONE; cổng quyết toán từ BAD-028 (chỉ chặn khi đã phân bổ vào WBS/dự án đã quyết toán) |
| 16 | PAYMENT (lệnh chi xác nhận) | COST / SETTLED | null | null | Đối tác công nợ | `Finance/Payments.cs:500-502` | Ngoài fn (fn chỉ COMMITTED/INCURRED) |
| 17 | RECEIPT_VOUCHER | REVENUE / SETTLED | null | null | Khách | `Finance/ReceiptVouchers.cs:373-374` | Ngoài fn |
| 18 | AR_INVOICE ("bán khác") | REVENUE / INCURRED | null | null | Khách | `Finance/ArInvoices.cs:364-366` | Ngoài fn |
| 19 | RECEIPT (giao dịch ngân hàng cũ) | REVENUE / SETTLED | – | – | – | Hằng số `Commercial.cs:205-206`; **không còn đường ghi** trong `src/` | – |

## 3. Kết luận về tính thống nhất

- **Trục chứng từ nguồn**: đồng nhất – mọi dòng có SourceType/SourceId/SourceLineId, có đối soát sổ ↔ chứng từ cho PO, HĐ, kho, thiết bị, nghiệm thu, thanh toán (`PurchaseRepositories.cs:716-760`).
- **Trục giai đoạn**: đồng nhất về mã (3 stage) nhưng quy ước số tiền khác nhau (COMMITTED/INCURRED trước VAT, SETTLED gồm VAT; ngoại lệ CASH_VOUCHER – F-08).
- **Trục WBS và CBS: chưa thống nhất.** Chỉ STOCK, LABOR (có dòng), EQUIPMENT nhập tay mang đủ cả hai trên chứng từ. Các nguồn giá trị lớn nhất (HĐ, VO, quyết toán HĐ, nghiệm thu thầu phụ)
  không mang CBS; HĐ/VO/PO không mang WBS và phụ thuộc phân bổ thủ công `fin.CostAllocation` trong khi quy tắc thiếu WBS mặc định chỉ cảnh báo.

## 4. Khoảng trống

| ID | Mức | Khoảng trống | Bằng chứng | Hướng xử lý đề xuất |
|---|---|---|---|---|
| G-1 | High | Nghiệm thu HĐ chi phí ghi CBS null; khi biên bản có WBS, fn **không** kế thừa phân bổ HĐ → chi phí thầu phụ nằm ở ô (WBS, CBS = null), lệch ngân sách theo CBS và cổng vượt ngân sách theo mã | `Acceptance.cs:772,782,788` (đối số CostCodeId = null); V110:36 (`CASE WHEN e.WbsItemId IS NULL THEN …`) | Lấy CBS theo thứ tự: dòng BOQ (`est.BoqItem.CostCodeId`) → phân bổ HĐ (chỉ phần CBS) → mặc định theo `ContractType`; cho fn kế thừa CBS của HĐ ngay cả khi có WBS trên biên bản |
| G-2 | High | HĐ, VO, quyết toán HĐ ghi COMMITTED không WBS, không CBS; dự án mặc định `MissingWbsRule = WARN` nên cam kết lớn nhất thường "chưa phân bổ" | `Contracts.cs:650,699`; `Claims.cs:503`; V063:78 | Bắt buộc phân bổ HĐ (CONTRACT) trước khi duyệt khi dự án có ngân sách WBS × CBS; hoặc suy ra từ `ctr.ContractLine.BoqItemId → BoqItem.WbsItemId/CostCodeId` |
| G-3 | Medium | PO không ghi WBS dù dòng PO có `BoqItemId` (và PR cấp vật tư có `WbsItemId`, V111:21) | `PurchaseOrders.cs:506-509` | Suy WBS từ `BoqItem.WbsItemId` khi có; giữ phân bổ cho phần còn lại |
| G-4 | Medium | Chi phí thiết bị theo đơn giá ngày, bảo dưỡng, khấu hao: không WBS/CBS, ngoài cổng thiếu WBS và ngân sách; khấu hao và phiếu chi khác ngoài cả cổng quyết toán | `Equipment.cs:578,726`; `Depreciation.cs:176`; `CostAllocation.cs:25-27,39` | Thêm WBS mặc định trên `eqp.Assignment`; CBS mặc định theo `CostElement = EQUIPMENT`; đưa DEPRECIATION, CASH_VOUCHER vào cổng quyết toán |
| G-5 | Medium | Hóa đơn NCC trực tiếp: không CBS/WBS (bảng không có cột) | `Debts.cs:451-455`; `fin.ApInvoice` (V002, V035, V104) | Thêm CostCodeId (và WbsItemId) cho hóa đơn chi phí trực tiếp, như phiếu chi phí |
| G-6 | Medium | Cổng vượt ngân sách chỉ xét COMMITTED → chi phí INCURRED không qua cam kết (EXPENSE, AP_INVOICE, STOCK không có PO, LABOR, EQUIPMENT, CASH_VOUCHER, DEPRECIATION) không bị kiểm theo ô WBS × CBS | `CostAllocation.cs:484-485` | Xem F-01 |
| G-7 | Low | Phiếu chi phí, phiếu chi khác không có WBS | V036 (chỉ CostCodeId), V044:15-29 | Thêm WbsItemId tùy chọn |
| G-8 | Low | SETTLED không có WBS/CBS (PAYMENT) nhưng CASH_VOUCHER SETTLED có CBS → cột "Đã chi" theo ô của Cost Control (`CostControlRepository.cs:41`) không đầy đủ, không đồng nhất | `Payments.cs:501`; `CashVouchers.cs:456` | Ghi rõ "Đã chi" là chỉ tiêu cấp dự án/đối tác; hoặc truy CBS qua Payable → chứng từ gốc |
| G-9 | Low | Doanh thu (REVENUE) không qua fn → không có doanh thu theo WBS chuẩn hóa ngoài WBS của nghiệm thu | V110:34 | Quyết định nghiệp vụ: có cần lợi nhuận theo WBS chính thức hay không |
| G-10 | Low | CBS dùng chung tenant, không có CBS riêng theo công ty / loại công trình | `UX_est_CostCode_1` (V003:484), V061:1 | Đánh giá ở cấu hình Đợt 5/7 |

# D. Kiểm toán Mua sắm – Hợp đồng – Kiểm soát chi phí (Agent 04 + Agent 06)

Phạm vi: chỉ đọc mã nguồn thực tế tại `/home/user/conbase` (C# `src/`, SQL `database/migrations`, test `tests/Conbase.Tests`). Không chạy ứng dụng/DB → mọi kết luận là **phân tích tĩnh**; mục nào chưa chứng minh được bằng code ghi "cần xác minh".
Ký hiệu: **CÓ ĐỦ / MỘT PHẦN / CHƯA CÓ**. Đường dẫn tương đối từ gốc repo.

---

## 0. Mô hình ghi sổ chi phí dự án (nền tảng để đánh giá)

Bảng sự kiện duy nhất: `fin.ProjectLedger` (`database/migrations/V002__tables.sql:3009-3031`): Category COST/REVENUE × Stage COMMITTED/INCURRED/SETTLED, CostCodeId (CBS), WbsItemId, PartnerId, SourceType/SourceId/SourceLineId, ReversalOfId, FiscalPeriodId; FX bổ sung ở V059. **Không có** cột Quantity, UnitPrice, CreatedBy, ApprovedBy; không có stage ACCRUED/RECOGNIZED.
Chống ghi trùng ở tầng DB: unique index `UX_fin_ProjectLedger_1 (TenantId, Category, Stage, SourceType, SourceId, SourceLineId, ReversalOfId)` (`V003__constraints.sql:1575`) – SQL Server coi NULL bằng nhau nên mỗi dòng nguồn chỉ ghi gốc được 1 lần → **idempotency CÓ ĐỦ**.
Ghi sổ qua `LedgerPoster` (`src/Conbase.Application/Purchasing/Ledger.cs:86-145`): kiểm kỳ khóa, quy đổi FX, `CostPolicyGate` (WBS đã quyết toán, WBS không nhận chi phí, BLOCK vượt ngân sách).

Ma trận ghi sổ thực tế (đã đối chiếu code):

| Nguồn | Stage | CBS (CostCodeId) | WBS | Bằng chứng |
|---|---|---|---|---|
| PO duyệt | COST COMMITTED / dòng | theo dòng PO | **không** (chỉ qua phân bổ V063) | `Purchasing/PurchaseOrders.cs:497-507` |
| Hợp đồng chi phí duyệt (không phải HĐ nguyên tắc) | COMMITTED = OriginalValue | **null** | **null** | `Contracts/Contracts.cs:643-651` |
| Phát sinh (VO) duyệt | COMMITTED = phần chênh (ProposedAmount) | null | null | `Contracts/Contracts.cs:684-701` |
| Quyết toán HĐ | COMMITTED điều chỉnh = AcceptedValue − CurrentValue | null | null | `Finance/Claims.cs:487-494` |
| Nhập kho | không ghi | – | – | `Inventory/Inventory.cs:571` (chỉ ProjectCharging) |
| Xuất kho / hoàn trả / hỏng / điều chỉnh | INCURRED | dòng phiếu | header phiếu | `Inventory/Inventory.cs:571-577`, `Domain/Operations.cs:26` |
| Nghiệm thu HĐ (thầu phụ/cung cấp/thuê) | INCURRED | **null** | header nghiệm thu | `Finance/Acceptance.cs:420-445` |
| Hóa đơn NCC có PO | không ghi | – | – | `Finance/Debts.cs:429-431` |
| Hóa đơn NCC gắn hồ sơ thanh toán (V060) | không ghi | – | – | `Finance/Debts.cs:418-424` |
| Hóa đơn NCC không PO/không hồ sơ | INCURRED (trước VAT) | null | null | `Finance/Debts.cs:429-431` |
| Phiếu YC thanh toán chi phí | INCURRED | có | null | `Finance/Expenses.cs:308-310` |
| Chi phí vận hành thiết bị | INCURRED | null | null | `Equipment/Equipment.cs:508-526` |
| Khấu hao phân bổ | INCURRED | null | – | `Equipment/Depreciation.cs:176` |
| Nhân công HrOnline | INCURRED | null | null | `Finance/Budgets.cs:449-468` |
| Phiếu chi khác (phân bổ dự án) | INCURRED **và** SETTLED | có | null | `Finance/CashVouchers.cs:400-403` |
| Lệnh chi xác nhận | SETTLED (gồm VAT, sau giữ lại) | null | null | `Finance/Payments.cs:492-494` |

Phân bổ WBS/CBS cho các dòng thiếu thông tin: `fin.CostAllocation(+Line)` đọc qua hàm `fin.fn_ProjectCostAllocated` (`V069__cost_allocation_lines.sql:56-92`); nghiệm thu/VO/quyết toán **chỉ kế thừa** phân bổ của hợp đồng khi bản thân dòng sổ **không có WbsItemId** (`V069...sql:76`).

---

## A. Mua sắm – Nhà cung cấp – Hợp đồng

| # | Hạng mục | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| A1 | Đề nghị mua (PR) + duyệt | CÓ ĐỦ | `Purchasing/PurchaseRequests.cs:63, 225` (workflow PURCHASE_REQUEST), số lượng đã đặt ghi ngược PR (`PurchaseOrders.cs:508`) | – |
| A2 | Kế hoạch mua sắm | MỘT PHẦN | `Purchasing/PurchasePlans.cs:111`, V032: kế hoạch = giao dòng PR cho người mua + phương thức RFQ/FRAMEWORK/DIRECT | Không phải "kế hoạch mua sắm dự án" theo gói/tiến độ/ngân sách; không gắn WBS/CBS/ngân sách; không có kế hoạch lựa chọn nhà thầu (tender plan) cho thầu phụ |
| A3 | Kế hoạch đấu thầu / HSMT (ITB) | MỘT PHẦN | Gói thầu phụ `Subcontracts/WorkPackages.cs:65` → RFQ cho gói (`Rfqs.cs:162`); RFQ có niêm phong/hạn nộp/mở thầu (`Rfqs.cs:24, 247-300`) | Không có thực thể HSMT (tiêu chí, hồ sơ yêu cầu, bảo lãnh dự thầu cho thầu phụ), không có bước làm rõ HSMT; `tnd.*` là phía **mình đi dự thầu** với CĐT |
| A4 | So sánh báo giá | CÓ ĐỦ | `Rfqs.cs:319` ComparisonAsync, `ComparisonCell.IsLowest` (`Rfqs.cs:48`), giá ẩn khi niêm phong | – |
| A5 | Chấm điểm/đánh giá NCC khi chọn thầu | MỘT PHẦN | `pur.BidEvaluation` (V002:1842) ghi qua MERGE `RfqRepository.cs:260`, `Rfqs.cs:326` EvaluateAsync | Tiêu chí cố định 6 cột (Price/Capability/Experience/Schedule/Quality/History), không cấu hình trọng số |
| A6 | Phê duyệt chọn NCC | CÓ ĐỦ | Workflow QUOTE_AWARD `Rfqs.cs:349, 537-575` | – |
| A7 | Đàm phán | MỘT PHẦN | Chỉ có `RevisionNo` báo giá (`Rfqs.cs:25,51`) và điều chỉnh chiết khấu/vận chuyển của báo giá V098 | Không có vòng đàm phán/biên bản thương thảo |
| A8 | Hợp đồng | CÓ ĐỦ (lõi) | `Contracts/Contracts.cs` (validate 535-626, duyệt 629-657); khóa cam kết trùng award↔PO↔HĐ (`Contracts.cs:576-578`, `PurchaseOrders.cs:360-361`) | Hợp đồng **bắt buộc ProjectId** (V002:1995 NOT NULL) – không có HĐ cấp công ty/HĐ khung đa dự án |
| A9 | Phụ lục hợp đồng | MỘT PHẦN | VO → appendix (`Contracts.cs:695`); phụ lục điều chỉnh giá HĐ nguyên tắc (V034, `Contracts/PriceAppendices.cs`) | Phụ lục gia hạn/điều khoản không tiền chỉ qua VO |
| A10 | Đơn mua hàng (PO) | CÓ ĐỦ | `PurchaseOrders.cs`; dòng PO **bắt buộc MaterialId** (V002:1940) | PO chỉ dùng cho vật tư; dịch vụ/thuê ngoài không qua PO |
| A11 | Giao hàng | CÓ ĐỦ | `Purchasing/Deliveries.cs` (V034) | – |
| A12 | Nhận hàng & kiểm tra | CÓ ĐỦ | Nhập kho theo PO chặn vượt SL (`Inventory.cs:565-566`, `724`); biên bản sai lệch RETURN/REDELIVER/DISCOUNT (V033, `Inventory/ReceiptDiscrepancies.cs`) | Không có QC/nghiệm thu chất lượng vật tư tách riêng (chỉ "PENDING" trạng thái dòng – `Inventory.cs:768`) |
| A13 | Thanh toán NCC (tạm ứng/thanh toán/quyết toán PO) | CÓ ĐỦ | `Finance/SupplierPayments.cs:395-416`; payable → kế hoạch chi → lệnh chi (`Payments.cs`) | Xem bug B-04, B-07 |
| A14 | Đánh giá nhà thầu/NCC sau hợp đồng | **CHƯA CÓ** | Bảng `core.PartnerEvaluation` (V002:166) **không có đường ghi** nào trong `src/` (chỉ đọc ở `BenchmarkRepository.cs:402`) | Không đánh giá hiệu suất NCC/thầu phụ theo HĐ/dự án |
| A15 | Danh sách đen / sơ tuyển NCC | CÓ ĐỦ | `Vendors/Vendors.cs:144-283` (đăng ký, duyệt, hồ sơ pháp lý, hết hạn), BLACKLISTED `Vendors.cs:167` | – |

### Phân loại hợp đồng
`ctr.Contract.ContractType` ∈ INVESTOR, MAIN_CONTRACTOR (doanh thu) / SUBCONTRACT, SUPPLY, SERVICE, EQUIPMENT_RENTAL (chi phí) – `V002__tables.sql:2024,2031`, `Domain/Commercial.cs:168-174`. PricingType LUMP_SUM/UNIT_PRICE/COST_PLUS/MIXED. HĐ nguyên tắc (IsFramework, chỉ SUPPLY) – `Contracts.cs:517`.
- **Tư vấn (consulting): CHƯA CÓ loại riêng** – phải dùng SERVICE.
- Thiết bị mua (tài sản) gắn HĐ SUPPLY (`Equipment.cs:598-599`).
- Khác biệt nghiệp vụ theo loại: chỉ kiểm vai trò đối tác (`Contracts.cs:544-550`), gói thầu phụ chỉ cho SUBCONTRACT (`Contracts.cs:586`). Dòng HĐ của **mọi** loại phải là hạng mục BOQ đã duyệt của dự án (`Contracts.cs:595-597`) – không phù hợp HĐ thuê thiết bị/dịch vụ (đơn vị ca máy, tháng…) trừ khi dùng LUMP_SUM.

### Giá trị hợp đồng & dòng tiền
| Hạng mục | Trạng thái | Bằng chứng |
|---|---|---|
| Giá trị gốc vs VO | CÓ ĐỦ | `OriginalValue`, `ApprovedVariationValue`, `CurrentValue` computed (V002:2002-2023); VO chỉ ghi phần chênh (`Contracts.cs:697-700`) |
| Committed cost | CÓ ĐỦ (ghi), MỘT PHẦN (giải tỏa) | xem bug B-03 |
| Actual cost | MỘT PHẦN | thiếu CBS ở nghiệm thu/hóa đơn/nhân công/thiết bị |
| Giữ lại bảo hành | CÓ ĐỦ | `Claims.cs:313` (RetentionPercent), payable RETENTION_RELEASE khi quyết toán (`Claims.cs:495-504`) |
| Tạm ứng & thu hồi | CÓ ĐỦ | Tạm ứng HĐ `Debts.cs:285-300`; thu hồi bắt buộc tối thiểu khi giá trị còn lại không đủ (`Claims.cs:296-311`); quyết toán chặn nếu chưa thu hồi hết (`Claims.cs:462`); PO: `SupplierPayments.cs:398-411` |
| Hồ sơ thanh toán (payment certificate) | CÓ ĐỦ | `Claims.cs:278-317` (gross = Σ nghiệm thu đã duyệt, mỗi nghiệm thu một hồ sơ – `Claims.cs:290-291`), duyệt tạo payable `Claims.cs:337-350` |
| Thanh lý / quyết toán HĐ | CÓ ĐỦ | `Claims.cs:452-505` (chặn nghiệm thu mở, chưa thanh toán, VO treo, tạm ứng chưa thu hồi), `ctr.Liquidation` V046 |
| Chấm dứt HĐ | CÓ ĐỦ | chỉ khi chưa nghiệm thu, đảo cam kết HĐ+VO (`Contracts.cs:306-315`) |

### Mọi cam kết có gắn ngân sách & dự án (WBS/CBS)?
- **Dự án: CÓ ĐỦ** (PO, HĐ đều ProjectId NOT NULL).
- **CBS: MỘT PHẦN** – PO có CostCodeId theo dòng (nullable); HĐ/VO/quyết toán **luôn null** (`Contracts.cs:650, 699`; `Claims.cs:492`).
- **WBS: MỘT PHẦN** – không chứng từ cam kết nào mang WbsItemId; chỉ có qua `fin.CostAllocation` thủ công; chính sách thiếu WBS mặc định WARN (V063 ghi chú).
- **Ngân sách: MỘT PHẦN** – kiểm tra BLOCK chỉ khi dự án bật `BudgetOverrunRule = BLOCK` (mặc định NONE – V064); kiểm theo mã CBS dùng `p.CostCodeId` của dòng sổ (`Finance/CostAllocation.cs:474-482`) nên cam kết HĐ/VO (CostCodeId null) **chỉ bị kiểm ở mức tổng dự án**, phân bổ HĐ theo CBS không được tính ở phía "add".

---

## B. Kiểm soát chi phí 3 trục WBS × CBS × giai đoạn

| # | Chỉ tiêu | Trạng thái | Bằng chứng | Khoảng trống |
|---|---|---|---|---|
| B1 | Ngân sách gốc / điều chỉnh (versions) | CÓ ĐỦ | `fin.Budget.BudgetType ORIGINAL/REVISED`, VersionNo, IsCurrent, workflow (V002:2847-2869; `Finance/Budgets.cs:92,130-143`) | Cost control chỉ hiển thị ngân sách hiện hành – không cột "ngân sách gốc" để so (`CostControlRepository.cs:34-36`) |
| B2 | Ngân sách WBS × CBS + phân kỳ tháng | CÓ ĐỦ | V064, `CostControlRepository.cs:34-36, 60-69` | – |
| B3 | Committed | CÓ ĐỦ (tổng) | `CostControlRepository.cs:37-40` | Là **tổng cam kết**, không phải "cam kết còn mở" (open commitment) – không có cơ chế giải tỏa |
| B4 | Actual/Incurred | CÓ ĐỦ (ghi nhận) | như ma trận §0 | Thiếu CBS ở nhiều nguồn |
| B5 | Accrued (trích trước) | **CHƯA CÓ** trong sổ dự án | Stage chỉ COMMITTED/INCURRED/SETTLED (V002:3030); 335 chỉ ở GL (V060 ghi chú) | – |
| B6 | Recognized cost (giá vốn ghi nhận) vs incurred | **CHƯA CÓ** phân biệt | – | Không có POC/recognition |
| B7 | Paid (Settled) | CÓ ĐỦ | `Payments.cs:492-494`, `CostControlRepository.cs:41-43` | SETTLED gồm VAT, sau giữ lại → không so trực tiếp được với INCURRED (trước VAT) |
| B8 | Payables (công nợ phải trả) | CÓ ĐỦ (fin.Payable), không nằm trong cost control | `Finance/Debts.cs:24-30` | Không có cột "phải trả chưa trả" trong lưới WBS×CBS |
| B9 | Forecast/ETC/EAC | CÓ ĐỦ (công thức) | `Finance/CostControl.cs:125-145`: FORECAST / CPI / BUDGET_REMAINING / COMMITTED=max(C,I) | **Sai khi C và I nằm khác ô** – bug B-01 |
| B10 | Budget variance / cost variance | MỘT PHẦN | Variance = Budget − EAC (`CostControl.cs:141`); EV, CPI theo % tiến độ WBS (`CostControl.cs:127-128`) | Không có CV = EV − AC dạng tiền, không SPI ở cost control (ProfitSnapshot có) |
| B11 | Lợi nhuận | MỘT PHẦN | `/profitability` (doc 18 §5 dòng 123), `fin.ProfitSnapshot`, Delay scenario `CostControl.cs:103-121` | EAC đầu vào bị ảnh hưởng bug B-01 |
| B12 | Quyết toán chi phí WBS/dự án | CÓ ĐỦ | V067 `fin.CostSettlement` + khóa ghi sổ WBS_SETTLED (`CostAllocation.cs:441-460`) | – |
| B13 | Truy vết dòng chi phí | MỘT PHẦN | Ledger giữ Project, WBS, CBS, SourceType/Id/LineId, Partner; drill-down ô → chứng từ (`CostControlRepository.cs:98-110`); số chứng từ `PurchaseRepositories.cs:577-600` | Ledger **không có** CreatedBy/ApprovedBy, Quantity, UnitPrice, trạng thái thanh toán; người tạo/duyệt chỉ truy qua `core.AuditLog`/workflow của chứng từ nguồn; SETTLED không liên kết về dòng INCURRED/hợp đồng nào (PaymentOrder→Payable→nguồn) |

---

## C. CRITICAL – Tính trùng (double counting)

### Các chốt chống trùng đã có (xác nhận trong code)
1. Nhập kho không ghi chi phí; chi phí vật tư ghi khi xuất (`Inventory.cs:571`). Có test: `tests/Conbase.Tests/Integration/CostAcceptanceTests.cs:36-100`.
2. Hóa đơn theo PO không ghi INCURRED (`Debts.cs:429-431`); tổng hóa đơn ≤ giá trị PO − giảm giá (`Debts.cs:410-416, 526-530`).
3. Hóa đơn thầu phụ phải gắn hồ sơ thanh toán hoặc đánh dấu "Ngoài hợp đồng" (`Debts.cs:573-582`, V060) → không trùng nghiệm thu + hóa đơn.
4. Trùng số hóa đơn NCC (series+no) giữa hóa đơn và phiếu chi phí bị chặn (`Debts.cs:518-519`, V036).
5. Một nghiệm thu chỉ thuộc một hồ sơ thanh toán (`Claims.cs:290-291`); nghiệm thu không vượt KL HĐ (`Acceptance.cs:430-433`) và lump-sum không vượt giá trị HĐ (`Acceptance.cs:412-415`).
6. Thanh toán không vượt công nợ còn lại (`Payments.cs:488-490`), không xác nhận lệnh chi hai lần (`Payments.cs:471`), trùng tham chiếu ngân hàng (`Payments.cs:484-485`).
7. VO chỉ ghi phần chênh; quyết toán HĐ điều chỉnh cam kết về giá trị nghiệm thu (`Claims.cs:489-493`).
8. Lô nhân công HrOnline chỉ nhập một lần theo (dự án, kỳ, mã lô) (`Budgets.cs:459-460`).
9. Award → chỉ PO **hoặc** HĐ (`Contracts.cs:576-578`, `PurchaseOrders.cs:360-361`).
10. Idempotency ghi sổ ở DB (unique index – §0).
11. HĐ doanh thu: hóa đơn bán ra theo HĐ không ghi doanh thu (chỉ "bán khác") (`ArInvoices.cs:342-366`).

### Các lỗ hổng tính trùng / sai số đã xác minh – xem mục "Danh sách BUG" (B-01 … B-06).

---

## D. Dashboard & cảnh báo

| Chỉ tiêu | Trạng thái | Bằng chứng |
|---|---|---|
| Cost performance (EV/CPI theo WBS) | MỘT PHẦN | `CostControl.cs:127-136`; dashboard role `COST_WBS` (V068) |
| Budget vs Actual | CÓ ĐỦ | `/api/projects/{id}/cost-control`, `/cost-report` (`Api/Controllers/FinanceControllers.cs:267`), `web/src/modules/finance/CostControlCards.tsx` |
| Committed vs Budget | CÓ ĐỦ | cùng nguồn; `ProjectCostSummary.BudgetRemaining = Budget − Committed` (`PurchaseRepositories.cs:683`) |
| Forecast vs Budget | CÓ ĐỦ (nhưng sai số bug B-01) | `CostControl.cs:141-145` |
| Gross margin | MỘT PHẦN | `/projects/{id}/profitability`, `profit-snapshots`; `rpt.vw_ProjectProfitability` (V067) |
| Cash flow | CÓ ĐỦ | `cashflow`, `cashflow/dashboard`, `working-capital`, `payment-priority` (FinanceControllers) |
| Outstanding payables / quá hạn | CÓ ĐỦ | `Debts.cs:24-36` (OverdueDays) |
| Overrun alerts | MỘT PHẦN | cờ `OverBudget` chỉ khi rule ≠ NONE (`CostControl.cs:142`); `cost-anomalies` (Cost Intelligence). Không thấy thông báo chủ động (notification) khi vượt – cần xác minh |
| Đối soát sổ ↔ chứng từ | CÓ ĐỦ | `ProjectCostSummary` PoReconciled/ContractReconciled/StockReconciled/… (`PurchaseRepositories.cs:636-687`) |

---

## DANH SÁCH BUG ĐÃ XÁC MINH (phân tích tĩnh)

### B-01 [High] EAC/Variance cộng trùng khi cam kết và thực hiện nằm ở ô WBS×CBS khác nhau
- Code: EAC tính **theo từng ô** `max(Committed, Incurred)` (`src/Conbase.Application/Finance/CostControl.cs:140`), ô = (WbsItemId, CostCodeId) sau phân bổ (`CostControlRepository.cs:37-55`). Không có cơ chế giải tỏa cam kết (grep "relie/open commitment" không có kết quả).
- Cam kết và thực hiện thường **khác ô** vì: HĐ/VO commit (null, null) còn nghiệm thu INCURRED mang WbsItemId của biên bản (`Acceptance.cs:426-444`) và khi đó **không kế thừa** phân bổ HĐ (`V069...sql:76`: `CASE WHEN e.WbsItemId IS NULL THEN e.InheritedId END`); PO commit (null hoặc WBS phân bổ, CBS dòng PO) còn xuất kho INCURRED mang WBS + CBS của phiếu xuất.
- Kịch bản 1: HĐ thầu phụ 1.000, không phân bổ; nghiệm thu 300 gắn WBS W1. Ô (null,null): C=1.000 → EAC 1.000; ô (W1,null): I=300 → EAC 300. **EAC dự án = 1.300** (đúng ≈ 1.000). Variance âm giả 300.
- Kịch bản 2 (có sẵn trong test `CostAcceptanceTests.cs:51-99`): PO 5.000.000 phân bổ WBS 01; xuất 40 (2.000.000) cho WBS 02 → ô 01: EAC 5.000.000, ô 02: EAC 2.000.000 → EAC 7.000.000 cho 5.000.000 vật tư. Test không assert EAC nên không phát hiện.
- Ảnh hưởng: EAC, ETC, Variance, OverBudget, Profitability, Delay scenario, CostSettlement snapshot (V067 lấy từ cost control), BIM 5D.

### B-02 [High] Hai chiều thực hiện chi phí cho cùng vật tư: hóa đơn không PO (hoặc HĐ cung cấp) + nhập kho thủ công + xuất kho
- Phiếu nhập không theo PO được phép với đơn giá tự nhập (`Inventory.cs:674, 732-736`), không liên kết hóa đơn/HĐ. Hóa đơn NCC không PO ghi INCURRED (`Debts.cs:429-431`) khi NCC không có HĐ chi phí trên dự án; nghiệm thu HĐ SUPPLY ghi INCURRED (`Acceptance.cs`).
- Kịch bản: kế toán ghi hóa đơn xi măng 100tr (không PO) → INCURRED 100tr; thủ kho lập phiếu nhập thủ công 100tr vào kho công trường rồi xuất → INCURRED thêm 100tr. Không có ràng buộc nào chặn. Tương tự HĐ SUPPLY (không nguyên tắc) nghiệm thu + nhập/xuất kho.
- Mức độ: High (code cho phép; tần suất phụ thuộc quy trình – cần xác minh dữ liệu thực tế).

### B-03 [Medium-High] Cam kết PO không được điều chỉnh khi quyết toán/đóng PO thiếu hàng, giảm giá, trả hàng
- Quyết toán PO chỉ đổi trạng thái CLOSED (`SupplierPaymentRepository.cs:208-212`, gọi từ `SupplierPayments.cs:412`), **không** ghi COMMITTED điều chỉnh (khác với HĐ: `Claims.cs:489-493`). PO đã nhận một phần không được hủy (`PurchaseOrders.cs:287`). Giảm giá theo biên bản sai lệch chỉ hạ "invoiceable" (`Debts.cs:102`), không đổi cam kết; trả hàng NCC không đổi cam kết.
- Kịch bản: PO 100 tấn × 10tr = 1 tỷ, nhận 60 tấn, quyết toán đóng PO. Committed vẫn 1 tỷ vĩnh viễn → EAC (COMMITTED/max) ≥ 1 tỷ, ngân sách còn lại (`PurchaseRepositories.cs:683`) bị trừ thừa 400tr; BLOCK vượt ngân sách có thể chặn sai các cam kết mới.

### B-04 [Medium] Hóa đơn/thanh toán NCC theo PO được phép vượt giá trị đã nhận hàng
- Cap = `SubtotalAmount − DiscountAmount` của PO (`Debts.cs:102, 410-416, 526-530`), không phải giá trị nhận (net received). PoMatching (`Purchasing/PoMatching.cs`) chỉ là báo cáo.
- Kịch bản: PO 1 tỷ duyệt, chưa nhận gì (hoặc đã trả hàng 30%) → ghi hóa đơn 1 tỷ → payable 1,1 tỷ → được lên kế hoạch chi và thanh toán đủ. Thanh toán vượt giá trị hàng thực nhận (không qua cơ chế tạm ứng có thu hồi).

### B-05 [Medium] Chi phí thiết bị/nhân công có thể ghi trùng với nguồn khác (không có liên kết nguồn)
- `AddCostAsync` (`Equipment.cs:508-526`) cho nhập tự do số tiền CostType RENTAL/FUEL/REPAIR… → INCURRED, không PartnerId, không chứng từ. Nếu bên cho thuê có HĐ EQUIPMENT_RENTAL trên dự án thì nghiệm thu HĐ thuê cũng ghi INCURRED; nhiên liệu cũng có thể đi qua phiếu chi phí/hóa đơn không PO. Không có kiểm tra chéo.
- Phiếu chi khác loại SALARY được phân bổ dự án → INCURRED (`CashVouchers.cs:22-25, 400-403`) trong khi lương công trường cũng nhập qua lô HrOnline (`Budgets.cs:449-468`) → nhân công tính hai lần nếu dùng cả hai kênh. Chống trùng HrOnline chỉ theo chuỗi mã lô (`Budgets.cs:459`).
- Thiết bị tự có mua qua HĐ SUPPLY gắn dự án: nghiệm thu HĐ (INCURRED nguyên giá) + khấu hao phân bổ dự án (`Depreciation.cs:176`) → cần xác minh (phụ thuộc cách dùng).

### B-06 [Medium] Trả nợ gốc vay (LOAN_REPAY) và thuế (TAX) được phép ghi thành chi phí thực hiện dự án
- `CashVoucherCategory.Allocatable` gồm `LOAN_REPAY`, `TAX` (`CashVouchers.cs:25`); phân bổ ghi INCURRED (`CashVouchers.cs:400-403`). Comment nói "loan interest" nhưng mã danh mục là trả nợ vay (V042 mô tả "loans and loan repayments"). Trả gốc vay/nộp VAT không phải chi phí dự án → chi phí thực tế bị thổi phồng. Mức độ phụ thuộc người dùng (cần xác minh), nhưng thiết kế danh mục sai.

### B-07 [Medium] Chênh lệch giá hóa đơn vs giá PO không phản ánh vào chi phí dự án
- Giá trị nhập kho = đơn giá PO (`Inventory.cs:728-729`); giảm giá (DISCOUNT) theo V033 "không đổi tồn kho"; hóa đơn thấp hơn PO không điều chỉnh giá vốn kho → chi phí xuất kho cho dự án theo giá PO, cao hơn chi phí thực trả. Hóa đơn cao hơn giá trị nhận (trong cap PO) cũng không đi vào chi phí.

### B-08 [Low-Medium] Kiểm tra BLOCK vượt ngân sách theo CBS bỏ qua cam kết HĐ/VO
- `EnsureBudgetAsync` chỉ nhóm theo `p.CostCodeId` khác null (`CostAllocation.cs:474`); HĐ/VO luôn null CBS → chỉ kiểm tổng dự án, dù HĐ đã phân bổ CBS trước khi duyệt. Ngân sách theo mã có thể vượt mà không bị chặn.

### B-09 [Low] Thiếu thuộc tính truy vết trên sổ chi phí
- `fin.ProjectLedger` không có CreatedBy/ApprovedBy/Quantity/UnitPrice (V002:3010-3031) – truy vết phải qua chứng từ nguồn + `core.AuditLog`. Không phải lỗi tính toán, nhưng không đáp ứng yêu cầu truy vết trực tiếp.

### Đã kiểm tra – KHÔNG phải lỗi
- VO tính hai lần: không (chỉ ghi chênh lệch, unique index chặn duyệt lặp).
- Nghiệm thu thầu phụ + hóa đơn thầu phụ: đã chặn (V060, `Debts.cs:573-582`) – còn rủi ro người dùng tick "Ngoài hợp đồng" sai (Low, phụ thuộc kiểm soát nội bộ).
- Nhập kho trùng: SL nhập ≤ SL PO còn lại (`Inventory.cs:565-566, 724`).
- Ghi sổ trùng do retry: unique index.
- Thanh toán vượt giá trị nghiệm thu (HĐ): gross hồ sơ = Σ nghiệm thu, payable = net, lệnh chi ≤ payable – không vượt.
- Thay đổi giá giữa kỳ (HĐ nguyên tắc): giá theo phụ lục có hiệu lực ≤ ngày đặt, PO đã duyệt giữ giá (V034 `ctr.fn_FrameworkPrices`).

---

## Ghi chú về tài liệu
`docs/18-project-cost-management.md` §4.1 (ma trận chống trùng) khớp code ở các điểm đã nêu, nhưng **không đề cập** giải tỏa cam kết và hiệu ứng khác ô của EAC (B-01), cũng như các kênh B-02/B-05/B-06. Test `CostControlTests.cs:181-300` chỉ kiểm EAC khi C và I cùng ô.

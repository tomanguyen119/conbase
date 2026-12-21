# Nguồn dữ liệu chính thức (Single Source of Truth)

Mỗi giá trị nghiệp vụ có **một** bảng/cột chính thức. Cột "Bản sao / cache" liệt kê nơi cùng giá trị được lưu lần thứ hai, cách đồng bộ và rủi ro lệch.
Bằng chứng theo `tệp:dòng` hoặc `bảng.cột`. "Đọc bởi" liệt kê phân hệ đọc chính (không đầy đủ mọi báo cáo Report Studio).

## 1. Bảng SSOT

| Giá trị | Nguồn chính thức | Ghi bởi | Đọc bởi | Bản sao / cache (đồng bộ) |
|---|---|---|---|---|
| Dự án | `prj.Project` (V002:835), mã duy nhất theo công ty `UX_prj_Project_1` | Dự án (`Projects.cs`) | Mọi phân hệ (FK `ProjectId`) | – |
| WBS | `prj.WbsItem`, `UX_prj_WbsItem_1 (ProjectId, WbsCode)` | Dự án / WBS Builder (`prj.wbs.manage`) | BOQ, ngân sách, tiến độ, nghiệm thu, kho, phân bổ, quyết toán chi phí, công việc | `prj.ProjectTask.ProgressPercent/ActualStart/ActualEnd` đồng bộ một chiều khi xác nhận tiến độ, không ghi đè nhập tay (V113, `W2-08.md` D5) |
| Tiến độ WBS | `ops.ProgressEntry` (VERIFIED) → tính `prj.WbsItem.ProgressPercent` | Hiện trường | Cost Control (EV), cổng CĐT, đối chiếu nghiệm thu | `prj.WbsItem.ProgressPercent`, `prj.Project.ProgressPercent` (V002:854, 924) là giá trị tính lưu sẵn |
| CBS / mã chi phí | `est.CostCode`, duy nhất `(TenantId, CostCode)` (V003:484) – dùng chung mọi công ty của tenant (V061:1) | Dự toán (`est.config.manage`) | BOQ, dự toán, ngân sách, PR/PO, kho, phiếu chi phí, phiếu chi, sổ chi phí, phân bổ | – |
| Dự toán | `est.Estimate(+Line, CostLine)` | Dự toán | Ngân sách (`fin.Budget.EstimateId`), giá dự thầu | – |
| Ngân sách | `fin.Budget` hiện hành (`UX_fin_Budget_2` V003:1478) + `fin.BudgetLine` | Tài chính (`fin.budget.manage`, duyệt `fin.budget.approve`) | Cost Control (`CostControlRepository.cs`), cổng vượt ngân sách (`CostAllocationRepository.cs:317-338`) | **`prj.Project.BudgetAmount`** (V002:848): nhập tay khi chưa có ngân sách duyệt (`ProjectRepository.cs:112`), ghi đè bằng tổng ngân sách khi duyệt (`FinanceRepositories.cs:974-985`). Được đọc bởi tóm tắt sổ chi phí (`PurchaseRepositories.cs:719,757-758`) và cảnh báo AI (`AiOsRepository.cs:705-710`) → **lệch** khi chưa có ngân sách duyệt (F-05) |
| Giá trị hợp đồng | `ctr.Contract.CurrentValue` (= OriginalValue + ApprovedVariationValue, cột tính) | Hợp đồng; VO cộng `ApprovedVariationValue` (`ContractRepository.cs:411-416`) | Nghiệm thu (trần lump-sum `Acceptance.cs:762`), hồ sơ thanh toán, quyết toán, đối chiếu sổ (`PurchaseRepositories.cs:722-726`) | **`prj.Project.ContractValue`** (V002:847): sao chép từ HĐ chủ đầu tư khi liên kết (`ContractRepository.cs:168-175`) và khi duyệt VO (`ContractRepository.cs:177-182`, gọi `Contracts.cs:697`); dự án **không liên kết** giữ số nhập tay, khóa sau kích hoạt (`Projects.cs:165-166`) → lệch (F-04) |
| Dòng HĐ / KL HĐ | `ctr.ContractLine.ContractQuantity + VariationQuantity` | HĐ, VO (`ContractRepository.cs:401-409`) | Nghiệm thu | – |
| VO | `ctr.Variation(+Line)`; giá trị duyệt = `ApprovedAmount` (gán = ProposedAmount, `ContractRepository.cs:430`) | Hợp đồng, duyệt `ctr.variation.approve` | HĐ, sổ chi phí, BOQ mapping cảnh báo | Tổng trên `ctr.Contract.ApprovedVariationValue` (cộng dồn trong cùng giao dịch duyệt) |
| Danh mục vật tư | `mat.Material`, duy nhất `MaterialCode` và `NormalizedKey` (V003; V101) | Vật tư (`mat.material.manage`) | BOQ, tài nguyên dự toán (`est.Resource.MaterialId`), PR/PO, kho, HĐ nguyên tắc | `sup.VendorMaterial` (vật tư NCC cung cấp) chỉ là liên kết |
| Nhà cung cấp / đối tác | `core.Partner`, duy nhất `(TenantId, PartnerCode)` và `(TenantId, TaxCode)` (V003) | Đối tác (`core.partner.manage`), duyệt NCC (`sup.vendor.approve`) | Mọi chứng từ có `PartnerId` | `sup.VendorProfile.PartnerId` (hồ sơ duyệt NCC, cùng khóa) |
| KL thực hiện | `ops.ProgressEntry.Quantity` (VERIFIED) | Hiện trường, xác nhận `ops.progress.verify` | Chốt chặn nghiệm thu (V102), đối chiếu (W2-05) | – |
| KL nghiệm thu | `acp.AcceptanceLine.CurrentQuantity` của biên bản APPROVED | Nghiệm thu | Hồ sơ thanh toán, sổ chi phí | **`ctr.ContractLine.AcceptedQuantity`** cộng dồn khi duyệt (`AcceptanceRepositories.cs:223-227`), CHECK ≤ KL HĐ+VO |
| Giá trị thanh toán | `acp.PaymentClaim` (Gross/Net/Certified) | Nghiệm thu / thanh toán | Công nợ, GL | – |
| Chi phí thực tế (dự án) | `fin.ProjectLedger` `Category=COST, Stage=INCURRED` | Chỉ qua `LedgerPoster` (`Purchasing/Ledger.cs:86-145`) → `LedgerRepository.PostAsync` (`PurchaseRepositories.cs:620-631`); không có đường INSERT nào khác trong `src/` hoặc migration | Cost Control, lợi nhuận, quyết toán chi phí, GL (dòng sổ không có chứng từ riêng – `GlRepository.cs:93-100`), Report Studio, AI | Chứng từ nguồn giữ số gốc; tóm tắt có đối soát sổ ↔ chứng từ cho PO, HĐ, kho, thiết bị, nghiệm thu, thanh toán (`PurchaseRepositories.cs:716-760`) |
| Cam kết | Ledger `COMMITTED` | như trên | Cost Control, cổng ngân sách | – |
| Phải trả | `fin.Payable` (`Amount`, `PaidAmount`) | Công nợ (hóa đơn, hồ sơ thanh toán, tạm ứng, phiếu chi phí) | Kế hoạch chi, dòng tiền, GL | `PaidAmount`, `ScheduledAmount` là số cộng dồn cập nhật trong giao dịch chi (`FinanceRepositories.cs:114`); CHECK `PaidAmount + ScheduledAmount <= Amount` |
| Phải thu | `fin.Receivable` (`Amount`, `ReceivedAmount`) | Hồ sơ thanh toán xác nhận, hóa đơn bán, tạm ứng | Phiếu thu, dòng tiền | `ReceivedAmount` cộng dồn (`FinanceRepositories.cs:225`), CHECK `ReceivedAmount BETWEEN 0 AND Amount` |
| Tiền | `pay.BankTransaction` + `pay.CashVoucher`, số dư tài khoản `pay.BankAccount` | Thanh toán, phiếu thu/chi, sao kê | Sổ quỹ/sổ tiền gửi, GL | Ledger `SETTLED` theo dự án (chỉ phần gắn dự án) |
| Tồn kho | `inv.StockLedger` | Kho | Kho, GL (giá trị tồn – `GlRepository.cs:703-706`) | `inv.StockBalance` (Quantity, AvgUnitCost, TotalValue) cập nhật cùng giao dịch |
| Sổ cái | `gl.JournalEntry/Line` | GL (định khoản tự động từ chứng từ và từ `fin.ProjectLedger`) | Báo cáo tài chính | Không phải nguồn cho quản trị chi phí dự án |

## 2. Giá trị lưu độc lập ở hai nơi (cần quản trị)

| # | Giá trị | Nơi 1 (chính thức) | Nơi 2 | Đồng bộ | Rủi ro | Mức |
|---|---|---|---|---|---|---|
| D-1 | Giá trị HĐ dự án | `ctr.Contract.CurrentValue` | `prj.Project.ContractValue` | Chỉ khi có `InvestorContractId` | Dự án không liên kết: nhập tay, không theo VO; tóm tắt sổ chi phí hiển thị số này | Medium (F-04) |
| D-2 | Ngân sách dự án | `fin.Budget/BudgetLine` hiện hành | `prj.Project.BudgetAmount` | Ghi đè khi duyệt ngân sách | Trước khi có ngân sách duyệt: hai màn hình hai số; tóm tắt "Ngân sách còn lại" và cảnh báo AI dùng số nhập tay, cổng BLOCK bỏ qua | Medium (F-05) |
| D-3 | WBS/CBS của chi phí thiết bị, nhân công | Không có bảng nguồn riêng | Chỉ trên `fin.ProjectLedger` (V109:6; `Budgets.cs:617-620`) | – | Sổ là nơi duy nhất lưu phân loại; đảo/ghi lại phải đi qua sổ | Low |
| D-4 | % tiến độ | `ops.ProgressEntry` | `prj.WbsItem.ProgressPercent`, `prj.Project.ProgressPercent`, `prj.ProjectTask.ProgressPercent` | Tính lại khi xác nhận; công việc đồng bộ một chiều | Ba nguồn tiến độ (`00_DISCOVERY_REPORT.md` §3.1 Agent 08) – đã giảm bởi V113 | Low |
| D-5 | Chi phí dự án quản trị vs kế toán | `fin.ProjectLedger` | `gl.JournalLine` (ProjectId) | GL đọc dòng sổ không có chứng từ riêng; còn lại định khoản từ chứng từ | Hai sổ có mục đích khác nhau; đối chiếu tổng phân hệ ↔ GL có (`GlRepository.cs:700-712`) | Low |

## 3. Chốt chống ghi trùng đang có

| Chốt | Bằng chứng |
|---|---|
| Mỗi dòng nguồn chỉ ghi sổ gốc một lần theo giai đoạn | `UX_fin_ProjectLedger_1 (TenantId, Category, Stage, SourceType, SourceId, SourceLineId, ReversalOfId)` (V003:1575); SQL Server coi NULL bằng nhau nên dòng gốc (ReversalOfId NULL) là duy nhất |
| Đảo chỉ một lần | `ReverseAsync` chỉ đảo dòng chưa đảo (`PurchaseRepositories.cs:633-644`) |
| Một nghiệm thu chỉ thuộc một hồ sơ thanh toán | `UX_acp_PaymentClaimAcceptance_1 (AcceptanceId)` (V003:1393) |
| Một hồ sơ thanh toán / hóa đơn / phiếu chi phí → một công nợ | `UX_fin_Payable_2/3` (V003), `UX_fin_Payable_ExpenseRequestId` (V036:75), `UX_fin_Receivable_2/3` |
| Một điều khoản HĐ (tạm ứng) → một công nợ mỗi loại | `UX_fin_Payable_4 (PaymentTermId, SourceType)` |
| Trùng số hóa đơn | `UX_fin_ApInvoice_1 (PartnerId, InvoiceSeries, InvoiceNo)`, `UX_fin_ArInvoice_1 (CompanyId, InvoiceSeries, InvoiceNo)` (V003) |
| Một dòng kế hoạch chi → một lệnh chi hiệu lực; trùng tham chiếu ngân hàng | `UX_pay_PaymentOrder_2`, `UX_pay_PaymentOrder_BankRef` (V006:31) |
| Lô nhân công nhập một lần | `UX_fin_LaborCostImport_1 (ProjectId, FiscalPeriodId, HrOnlineBatchRef)` (V003:1598) |
| Phiếu bảo dưỡng ghi chi phí một lần | `UX_eqp_OperatingCost_Maintenance` (V109:19) |
| Gửi trùng chứng từ tài chính | `UX_core_IdempotencyKey (TenantId, Scope, IdemKey)` (V107:29) |
| Một ngân sách hiện hành | `UX_fin_Budget_2` (V003:1478) |
| Dòng HĐ duy nhất theo BOQ | `UX_ctr_ContractLine_1` (V003:1057); KL nghiệm thu ≤ HĐ+VO (CHECK V002:2103) |
| Cổng nghiệp vụ trước khi ghi sổ | `CostPolicyGate` (`CostAllocation.cs:441-447`): WBS không nhận chi phí, thiếu WBS (BLOCK), WBS đã quyết toán, vượt ngân sách (chỉ COMMITTED – F-01) |

Chưa có chốt cơ sở dữ liệu cho trùng **giữa các nguồn khác nhau** của cùng một chi phí (ví dụ nghiệm thu HĐ SUPPLY + xuất kho; nghiệm thu HĐ thuê thiết bị + đơn giá ngày): các kiểm tra hiện có ở tầng ứng dụng và một phần chỉ là cảnh báo – xem F-02.

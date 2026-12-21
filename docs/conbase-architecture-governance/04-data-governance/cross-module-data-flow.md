# Luồng dữ liệu liên phân hệ

Mỗi dòng: phân hệ nguồn → đích, dữ liệu, thời điểm (sự kiện kích hoạt), quy tắc cập nhật/đồng bộ, chốt chống trùng. Tất cả cập nhật liên phân hệ dưới đây chạy
**đồng bộ trong cùng giao dịch** với chứng từ nguồn (handler `OnApprovedAsync` của workflow hoặc thao tác ghi sổ), trừ khi ghi khác.
Sự kiện nghiệp vụ cho AI OS đi qua outbox giao dịch (`core.OutboxMessage`; ví dụ `PurchaseOrderApproved` – `PurchaseOrders.cs:514`) và không làm thay đổi dữ liệu nghiệp vụ.
Tài liệu luồng cũ: `docs/17-data-flows.md`, `docs/18-project-cost-management.md` §4.

## 1. Ma trận đầu vào / đầu ra

| # | Nguồn → Đích | Dữ liệu | Kích hoạt | Quy tắc cập nhật | Chống trùng / ràng buộc |
|---|---|---|---|---|---|
| 1 | Đấu thầu/CRM → Dự án | Cơ hội, chủ đầu tư, loại dự án | Tạo dự án từ cơ hội | `prj.Project.OpportunityId` | Đồng bộ trạng thái cơ hội ↔ gói thầu (M-19, `changelog/D1-10.md`) |
| 2 | Dự án → WBS → BOQ | Hạng mục WBS | Lập BOQ thi công | `est.BoqItem.WbsItemId` | Mã WBS duy nhất theo dự án |
| 3 | BOQ → Dự toán → Ngân sách | Dòng dự toán theo CBS | "Lấy ngân sách từ dự toán" | `fin.Budget.EstimateId`; tách VL/NC/M theo CBS (H-03, `changelog/D1-04.md`) | Dự toán SUPERSEDED vẫn giữ liên kết, không tự cập nhật ngân sách (`18_RISK_REGISTER.md` D1-07) |
| 4 | Ngân sách → Dự án | Tổng ngân sách | Duyệt ngân sách | Ghi đè `prj.Project.BudgetAmount` (`FinanceRepositories.cs:974-985`) | Một ngân sách hiện hành (`UX_fin_Budget_2`) |
| 5 | BOQ → Hợp đồng | Dòng HĐ theo BOQ đã duyệt | Lập HĐ | `ctr.ContractLine.BoqItemId` – BOQ phải APPROVED/LOCKED (`ContractRepository.cs:160-162`) | `UX_ctr_ContractLine_1` |
| 6 | Hợp đồng → Sổ chi phí | COMMITTED = OriginalValue | Duyệt HĐ (không phải HĐ nguyên tắc) | `Contracts.cs:648-650`; HĐ doanh thu ghi REVENUE | Unique index sổ |
| 7 | Hợp đồng → Dự án | Giá trị HĐ | Liên kết HĐ chủ đầu tư; duyệt VO | Sao chép `CurrentValue` → `prj.Project.ContractValue` (`ContractRepository.cs:168-182`) | Chỉ khi có `InvestorContractId` (F-04) |
| 8 | VO → Hợp đồng, Sổ chi phí | Phần chênh, KL phát sinh, ngày gia hạn, phụ lục | Duyệt VO | `ApprovedVariationValue += ProposedAmount`, `ContractLine.VariationQuantity +=`, tạo `ctr.Appendix`, COMMITTED = ProposedAmount (`ContractRepository.cs:399-430`, `Contracts.cs:686-700`) | Chặn giá trị HĐ âm; HĐ phải ACTIVE |
| 9 | PR → PO | SL đã đặt | Duyệt PO | `ApplyOrderedAsync` (`PurchaseOrders.cs:511`) | Award → chỉ PO **hoặc** HĐ (`discovery/D` C.9) |
| 10 | PO → Sổ chi phí | COMMITTED theo dòng | Duyệt PO | `PurchaseOrders.cs:506-509` | Unique index; cổng ngân sách (BLOCK) |
| 11 | PO → Kho | SL nhận / trả | Ghi sổ phiếu nhập / trả NCC | `AddPoReceivedAsync` / `AddPoReturnedAsync` (`Inventory.cs:702-709`) | Không nhập vượt SL còn lại (`QTY_EXCEEDS_PO`) |
| 12 | Đề nghị cấp vật tư → Kho | SL đã cấp, giữ chỗ | Ghi sổ phiếu xuất theo đề nghị | `AddLineIssuedAsync`, giảm `ReservedQuantity` (`Inventory.cs:691-699`) | `ISSUE_EXCEEDS_REQUEST` |
| 13 | Kho → Sổ chi phí | INCURRED theo giá bình quân | Ghi sổ ISSUE / RETURN_FROM_SITE / DAMAGE / ADJUSTMENT có dự án | `Inventory.cs:711-716` | Phiếu nhập không ghi chi phí; hàng QC FAIL bị khóa (V105) |
| 14 | Chất lượng → Kho | Kết quả QC | Hoàn thành kiểm tra vật liệu | `QcHoldQuantity`, kho cách ly (V105, `changelog/D1-06.md`) | FAIL không xuất được |
| 15 | Hiện trường → WBS → Công việc | % tiến độ, ngày thực tế | Xác nhận báo cáo tiến độ | Tính `WbsItem.ProgressPercent`; đồng bộ một chiều sang `prj.ProjectTask` (V113) | Không ghi đè nhập tay (`ProgressManualAt ≥ WbsSyncedAt`) |
| 16 | Hiện trường / Chất lượng → Nghiệm thu | KL đã xác nhận; NCR / kiểm tra FAIL | Lập, sửa, trình, duyệt nghiệm thu | Chặn/ cho vượt theo `AcceptanceOverSiteRule` (V102); `AcceptanceQualityRule` OFF/WARN/BLOCK (V112) | Chỉ khớp đúng `BoqItemId`; hạng mục chưa có báo cáo không bị giới hạn (F-10) |
| 17 | Nghiệm thu → Hợp đồng | KL nghiệm thu lũy kế | Duyệt nghiệm thu | `ContractLine.AcceptedQuantity +=` (`AcceptanceRepositories.cs:223-227`) | CHECK ≤ KL HĐ+VO; kiểm lại dưới khóa khi duyệt (`Acceptance.cs:777-779`); lump-sum ≤ giá trị HĐ (`:761-764`) |
| 18 | Nghiệm thu → Sổ chi phí | INCURRED (cost/revenue) | Duyệt nghiệm thu | `Acceptance.cs:772-790` | Unique index; HĐ phải ACTIVE/COMPLETED |
| 19 | Nghiệm thu → Hồ sơ thanh toán | Giá trị nghiệm thu | Lập hồ sơ | Gross = Σ nghiệm thu đã duyệt | `UX_acp_PaymentClaimAcceptance_1` |
| 20 | Hồ sơ thanh toán → Công nợ | Net (phải trả) / Certified (phải thu) | Duyệt / xác nhận | `Claims.cs:337-351` (payable), `Claims.cs:208-223` (receivable) | `UX_fin_Payable_3`, `UX_fin_Receivable_3`; Certified ≤ Net |
| 21 | Hóa đơn NCC → Công nợ, Sổ chi phí | Payable; INCURRED chỉ khi không PO/hồ sơ, hoặc chênh lệch với phiếu nhập | Ghi sổ hóa đơn | `Debts.cs:445-456` | Hóa đơn không PO phải gắn phiếu nhập hoặc xác nhận chi phí trực tiếp (H-06, V104); `UX_fin_ApInvoice_1` |
| 22 | Quyết toán PO → Sổ chi phí, PO | COMMITTED điều chỉnh, INCURRED chênh lệch giá / giao thẳng, `SettledSubtotal` | Duyệt đề nghị thanh toán quyết toán | `SupplierPayments.cs:531-556` | Kế thừa phân bổ PO (V110) |
| 23 | Phiếu chi phí → Công nợ, Sổ chi phí | Payable; INCURRED trước VAT | Duyệt | `Expenses.cs:305-321` | `UX_fin_Payable_ExpenseRequestId`; trùng số hóa đơn với hóa đơn NCC bị chặn (`discovery/D` C.4) |
| 24 | Công nợ → Kế hoạch chi → Lệnh chi → Sổ chi phí | SETTLED (gồm VAT) | Xác nhận lệnh chi | `Payments.cs:495-502`; `AdjustPayableAsync` | Không vượt công nợ còn lại (`PAYABLE_OVERPAID`); `UX_pay_PaymentOrder_2`, `UX_pay_PaymentOrder_BankRef`; idempotency key (V107) |
| 25 | Phiếu thu → Phải thu, Sổ | REVENUE SETTLED theo dòng phân bổ | Ghi phiếu thu / phân bổ | `ReceiptVouchers.cs:362-378` | `UX_pay_ReceiptAllocation_1`; `ReceivedAmount ≤ Amount` |
| 26 | Phiếu chi khác → Sổ chi phí | INCURRED + SETTLED | Phân bổ phiếu chi cho dự án | Đảo toàn bộ rồi ghi lại (`CashVouchers.cs:453-459`) | Gốc vay/thuế không phân bổ (D1-09); cảnh báo trùng lương ↔ HrOnline (`laborGuard`) |
| 27 | HrOnline → Sổ chi phí | INCURRED nhân công | Nhập / kéo lô | `Budgets.cs:609-622` | `UX_fin_LaborCostImport_1`; heuristic trùng với phiếu chi lương |
| 28 | Thiết bị → Sổ chi phí | INCURRED (đơn giá ngày, bảo dưỡng, nhập tay, khấu hao) | Chốt kỳ / thu hồi / hoàn thành bảo dưỡng / nhập chi phí / chạy khấu hao | `Equipment.cs:578,726,774`; `Depreciation.cs:176`; job `EquipmentCostScheduler` | Mỗi ngày tính một lần; RENTAL nhập tay trùng đơn giá ngày bị chặn; FUEL trùng số tiền bị chặn; HĐ thuê chỉ cảnh báo (F-02) |
| 29 | Quyết toán HĐ → Sổ, Công nợ | COMMITTED điều chỉnh; payable hoàn giữ lại | Duyệt quyết toán | `Claims.cs:494-510` | Chặn nếu còn nghiệm thu mở, VO treo, tạm ứng chưa thu hồi (`discovery/D` §Giá trị HĐ) |
| 30 | Sổ chi phí → Cost Control / quyết toán chi phí / lợi nhuận | Ô WBS × CBS × stage | Đọc | `fin.fn_ProjectCostAllocated` (V110) | Cổng `WBS_SETTLED` chặn ghi mới sau quyết toán |
| 31 | Chứng từ + Sổ chi phí → GL | Bút toán tự động | Chạy định khoản | `GlRepository.cs` (nguồn chứng từ; dòng sổ không có chứng từ riêng – `:93-100`) | `UX_gl_JournalEntry_Source (CompanyId, SourceType, SourceId, SourceKey)` (V053:148) |
| 32 | Nội bộ → Cổng CĐT | Tiến độ đã xác nhận, nghiệm thu CĐT, HĐ doanh thu, tài liệu công bố | Công bố | Chỉ đọc qua mô hình cột liệt kê (V017:3-5) | Không lộ chi phí, ngân sách, biên lợi nhuận |

## 2. Quy tắc đồng bộ chung (hiện trạng)

1. **Không có đồng bộ nền giữa phân hệ cho dữ liệu nghiệp vụ**: mọi cộng dồn (KL nghiệm thu, SL nhận, giá trị VO, công nợ đã trả/thu) cập nhật trong giao dịch của chứng từ gây ra.
   Ngoại lệ có job nền: tính đơn giá ngày thiết bị (`Jobs/EquipmentCostScheduler.cs`), lặp công việc, theo dõi liên kết công việc.
2. **Sổ chi phí chỉ thêm (append-only)**: sửa sai bằng dòng đảo (`ReversalOfId`), không UPDATE/DELETE (`PurchaseRepositories.cs:633-644`); các nguồn có đảo: CONTRACT, VARIATION, PO, EQUIPMENT,
   EQUIPMENT_DEPRECIATION, RECEIPT_VOUCHER, ACCEPTANCE, AR_INVOICE, EXPENSE, AP_INVOICE, CASH_VOUCHER (các lời gọi `ReverseAsync`).
3. **Kỳ khóa**: mọi ghi sổ kiểm kỳ kế toán của công ty chứng từ (`Ledger.cs:126-145`, mã `PERIOD_CLOSED`).
4. **Ngoại tệ**: dòng sổ quy đổi theo tỷ giá ngày ghi sổ, lưu `FxCurrencyId/FxAmount/FxRate` (V059; `Ledger.cs:103-123`).
5. **Dữ liệu bản sao** `prj.Project.ContractValue`, `prj.Project.BudgetAmount`: xem `single-source-of-truth.md` mục 2.

## 3. Điểm đứt / chưa liên thông

| Điểm | Hiện trạng | Bằng chứng |
|---|---|---|
| Khiếu nại HĐ được chấp nhận → VO / giá trị HĐ | Không liên kết | `ctr.Claim` không có liên kết tới `ctr.Variation` (V011:238-280; V002:2123) |
| Phát sinh hiện trường → VO | Không có thực thể phát sinh hiện trường có giá trị | `ops.FieldIssue` không có cột số lượng/tiền (V010:16-45) |
| PO / HĐ / VO → WBS | Chỉ qua phân bổ thủ công | `wbs-cbs-mapping.md` G-2, G-3 |
| Giờ công (timesheet) → chi phí dự án | Không ghi | V086:8 |
| Hoàn thành WBS → nghiệm thu / đóng dự án | Đối chiếu chỉ đọc; đóng dự án không xét công việc chưa nghiệm thu | `ProjectRepository.cs:128-158`; `changelog/W2-05.md:74` |

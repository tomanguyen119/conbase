# Sở hữu dữ liệu theo phân hệ

Quy ước: **Sở hữu** = phân hệ duy nhất được tạo/sửa dữ liệu đó; phân hệ khác chỉ đọc hoặc thay đổi qua handler duyệt đã định (ví dụ nghiệm thu cộng
`ctr.ContractLine.AcceptedQuantity`). Quyền là hằng số trong `src/Conbase.Domain/Permissions.cs`. Phê duyệt chứng từ đi qua `wf` (loại chứng từ ở
`Domain/Constants.cs` – `DocumentTypes`); quy trình mẫu khởi tạo ở `Bootstrapper.cs:213-223`. Mọi kiểm tra quyền chạy ở server
(`IAuthorizationService.EnsurePermissionAsync` / `EnsureProjectAccessAsync`).

| Phân hệ | Dữ liệu sở hữu | Tạo / sửa (quyền) | Duyệt (quyền / workflow) | Đọc chính |
|---|---|---|---|---|
| Quản trị (core) | Tenant, công ty, chi nhánh, người dùng, vai trò, kỳ kế toán, danh mục, số chứng từ | `core.company.manage`, `core.user.manage`, `core.role.manage`, `core.lookup.manage`, `core.period.manage` (`core.period.reopen` mở kỳ) | – | Tất cả |
| Đối tác / NCC | `core.Partner`, `sup.VendorProfile`, hồ sơ pháp lý NCC | `core.partner.manage`, `sup.vendor.manage` | `sup.vendor.approve` | Mua sắm, HĐ, công nợ |
| Dự án | `prj.Project`, thành viên | `prj.project.create`, `prj.project.update`, `prj.member.manage` | `prj.project.approve` / workflow PROJECT_ACTIVATION | Tất cả |
| WBS | `prj.WbsItem`, baseline, mẫu WBS | `prj.wbs.manage` (nhóm Construction) | – | Dự toán, ngân sách, hiện trường, nghiệm thu, kho, phân bổ |
| Công việc | `prj.ProjectTask`, timesheet | `prj.task.manage`, `prj.task.config`, `prj.time.log`, `prj.time.manage` | workflow TIMESHEET | Quản lý dự án |
| Dự toán / BOQ / CBS | `est.Boq*`, `est.Estimate*`, `est.CostCode`, thư viện định mức/giá, mẫu tổng hợp, BOQ mapping | `est.boq.manage`, `est.estimate.manage`, `est.config.manage`, `est.library.manage`, `est.template.manage`, `est.legal.verify` | `est.estimate.approve` / ESTIMATE_VERSION, COST_ESTIMATE, BOQ_MAPPING | HĐ, ngân sách, mua sắm, nghiệm thu, đấu thầu |
| Vật tư | `mat.Material`, mã vật tư, nhóm, ĐVT | `mat.material.manage`, `mat.code.verify` | – | Dự toán (`est.Resource.MaterialId`), mua sắm, kho |
| Mua sắm | `pur.PurchaseRequest*` (kể cả đề nghị cấp vật tư), RFQ, báo giá, chọn thầu, PO, giao hàng | `pur.request.create`, `pur.rfq.manage`, `pur.rfq.open`, `pur.order.manage` | `pur.request.approve`, `pur.order.approve` / PURCHASE_REQUEST, QUOTE_AWARD, PURCHASE_ORDER | Kho, công nợ, sổ chi phí (COMMITTED) |
| Hợp đồng | `ctr.Contract`, `ContractLine`, `Variation`, `Appendix`, bảo lãnh, khiếu nại, nghĩa vụ | `ctr.contract.manage`, `ctr.claim.manage`, `ctr.claim.submit`, `ctr.obligation.manage`, `ctr.event.manage` | `ctr.contract.approve`, `ctr.variation.approve` / CONTRACT, VARIATION, CONTRACT_APPENDIX, CONTRACT_CLAIM | Nghiệm thu, thanh toán, sổ chi phí, dự án (`ContractValue`) |
| Gói thầu phụ | `sub.WorkPackage*` | `sub.package.manage` | – | RFQ, HĐ |
| Kho | `inv.Warehouse`, chứng từ kho, sổ kho, tồn, kiểm kê | `inv.warehouse.manage`, `inv.stock.post`, `inv.count.manage` | workflow STOCK_COUNT (kiểm kê) | Sổ chi phí (INCURRED), mua sắm (`ReceivedQuantity`), GL |
| Thiết bị | `eqp.*` (điều động, nhật ký máy, bảo dưỡng, chi phí, khấu hao) | `eqp.equipment.manage` | – | Sổ chi phí (INCURRED), nhật ký công trường |
| Hiện trường / chất lượng / an toàn | `ops.SiteDiary*`, `ProgressEntry`, `QualityInspection`, `NonConformance`, `SafetyRecord`, `Incident`, `FieldIssue`, `SitePhoto` | `ops.diary.manage`, `ops.quality.manage`, `ops.safety.manage`, `ops.incident.report`, `ops.issue.report`, `ops.issue.manage` | `ops.diary.confirm`, `ops.progress.verify` (xác nhận bốn mắt), `ops.issue.verify` | WBS (%), nghiệm thu (chốt chặn V102, V112), kho (QC), cổng CĐT |
| Nghiệm thu & thanh toán HĐ | `acp.Acceptance*`, `acp.PaymentClaim*`, `acp.FinalSettlement` | `acp.acceptance.manage`, `acp.claim.manage` | `acp.acceptance.approve`, `acp.claim.certify` / ACCEPTANCE, PAYMENT_CLAIM, FINAL_SETTLEMENT | Sổ chi phí, công nợ, HĐ (`AcceptedQuantity`), GL |
| Ngân sách & kiểm soát chi phí | `fin.Budget*`, `fin.CostAllocation*`, `fin.CostForecast`, `fin.CostSettlement*`, `fin.ProjectCostPolicy` | `fin.budget.manage` | `fin.budget.approve` / BUDGET, COST_SETTLEMENT | Cost Control, cổng ghi sổ, báo cáo |
| Sổ chi phí dự án | `fin.ProjectLedger` – **không phân hệ nào ghi trực tiếp**; chỉ `LedgerPoster` khi chứng từ nguồn được duyệt/ghi sổ | – | Theo chứng từ nguồn | `fin.ledger.view`, `fin.report.view`, `fin.profit.view`; GL |
| Nhân công | `fin.LaborCostImport` | `fin.cost.import` | – | Sổ chi phí |
| Công nợ & hóa đơn | `fin.Payable`, `fin.Receivable`, `fin.ApInvoice*`, `fin.ArInvoice*`, `fin.SupplierPaymentRequest*`, `fin.ExpenseRequest` | `fin.payable.manage`, `fin.receivable.manage`, `fin.expense.create` | workflow SUPPLIER_PAYMENT, EXPENSE_REQUEST | Kế hoạch chi, dòng tiền, GL, sổ chi phí |
| Thanh toán & tiền | `pay.PaymentPlan*`, `PaymentOrder`, `ReceiptVoucher`, `CashVoucher*`, `BankAccount`, `BankTransaction`, sao kê | `pay.plan.manage`, `pay.bank.manage`, `pay.order.confirm` | `pay.plan.approve` / PAYMENT_PLAN | Sổ chi phí (SETTLED), công nợ, GL |
| Sổ cái | `gl.*` | `fin.gl.manage`, `fin.gl.setup` | – | `fin.gl.view` |
| Tài liệu | `doc.*` | `doc.document.upload`, `doc.document.manage` | – | `doc.document.view` |
| Phê duyệt | `wf.*` | `wf.definition.manage`, `wf.delegation.manage` | – | `wf.instance.view` |

## Ghi chú về ranh giới sở hữu

1. Dữ liệu cộng dồn do phân hệ khác cập nhật trong handler duyệt (không phải ghi tự do): `ctr.ContractLine.AcceptedQuantity` (nghiệm thu – `AcceptanceRepositories.cs:223-227`),
   `ctr.ContractLine.VariationQuantity`, `ctr.Contract.ApprovedVariationValue` (VO – `ContractRepository.cs:401-416`), `pur.PurchaseOrderLine.ReceivedQuantity/ReturnedQuantity`
   (kho – `Inventory.cs:702-709`), `pur.PurchaseRequestLine.IssuedQuantity` (kho – `Inventory.cs:691-699`), `fin.Payable.PaidAmount` (thanh toán), `fin.Receivable.ReceivedAmount` (phiếu thu),
   `prj.Project.ContractValue` (HĐ – `ContractRepository.cs:168-182`), `prj.Project.BudgetAmount` (ngân sách – `FinanceRepositories.cs:983`).
2. Vai trò mẫu gom quyền theo tiền tố (`Bootstrapper.cs:37-132`), ví dụ ACCOUNTANT = `fin.*`, `pay.*` trừ `.approve`; QS = `est.*` trừ `.approve`, `est.legal.verify`;
   SITE_ENGINEER = `ops.*`. Vai trò cho CĐT, TVGS, Ban QLDA, QA/QC, HSE, HR **chưa có** (thiết kế Đợt 5 §4).
3. Không có quyền riêng cho nhân công ngoài `fin.cost.import`, và không có phân hệ tổ đội/chấm công hiện trường (**chưa có**).

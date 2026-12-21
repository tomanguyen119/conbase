# Mô hình miền nghiệp vụ xây dựng – ConBase (hiện trạng)

Phạm vi: các thực thể nghiệp vụ **đang có** trong CSDL (migration V001–V113) và quan hệ khóa ngoại thật giữa chúng. Mỗi dòng có bằng chứng
(`tệp:dòng` hoặc `schema.bảng.cột`). Mục nào không có bảng hay mã ghi thì ghi **chưa có**. Ký hiệu `A.B → C` nghĩa là cột `A.B` có FK tới bảng `C`.

Nguồn FK: `database/migrations/V003__constraints.sql` (bảng V002) và các migration sau (bảng thêm từ V010). Danh sách cột: `V002__tables.sql`.

## 0. Tổng quan theo schema

| Schema | Miền | Bảng chính |
|---|---|---|
| `core` | Tổ chức, đối tác, danh mục, kỳ kế toán, số chứng từ | Tenant, Company, Branch, Partner, LookupValue, FiscalPeriod, NumberSequence, Setting, AuditLog, OutboxMessage, IdempotencyKey (V107) |
| `prj` | Dự án, WBS, tiến độ, công việc | Project, Phase, WbsItem, WbsBaseline, WbsDependency, Milestone, ProjectTask, TaskDependency, Timesheet/TimeEntry (V086) |
| `est` | Dự toán, BOQ, CBS, định mức, bộ giá | Boq, BoqItem, BoqItemResource, Estimate, EstimateLine, EstimateCostLine, CostCode, Norm/NormSet/NormComponent, Resource, PriceSet/ResourcePrice, CalcTemplate, BoqMapping, LegalDocument |
| `ctr` | Hợp đồng | Contract, ContractLine, Variation, VariationLine, Appendix, PaymentTerm, Guarantee, Claim (V011), Liquidation (V046) |
| `sub` | Gói thầu phụ | WorkPackage, WorkPackageItem, Violation, WarrantyClaim |
| `pur` | Mua sắm | PurchaseRequest(+Line), PurchasePlan, Rfq, Quotation, RfqAward, PurchaseOrder(+Line, Adjustment), Delivery |
| `sup` | Nhà cung cấp | VendorProfile, VendorRegistration, VendorLegalDocument, VendorMaterial |
| `mat` | Danh mục vật tư | Material, MaterialCode, Category, MaterialGroup, Uom, UomConversion, Certificate, PriceHistory |
| `inv` | Kho | Warehouse, StockDocument(+Line), StockLedger, StockBalance, Lot, Serial, StockCount, ReceiptDiscrepancy |
| `eqp` | Thiết bị | Equipment, Assignment, UsageLog, Maintenance, OperatingCost, Depreciation*, Transfer, Disposal, AssetCount |
| `ops` | Hiện trường, chất lượng, an toàn | SiteDiary(+Manpower, Equipment V113), ProgressEntry, QualityInspection, NonConformance, SafetyRecord, Incident, FieldIssue (V010), SitePhoto |
| `acp` | Nghiệm thu, thanh toán theo HĐ, quyết toán HĐ | Acceptance(+Line), PaymentClaim(+Acceptance, Document), FinalSettlement |
| `fin` | Ngân sách, sổ chi phí dự án, công nợ, hóa đơn | Budget(+Line, LinePeriod), ProjectLedger, CostAllocation(+Line), CostForecast, CostSettlement(+Line), ProjectCostPolicy, Payable, Receivable, ApInvoice(+Line, LineMatch), ArInvoice(+Line), ExpenseRequest, SupplierPaymentRequest, LaborCostImport |
| `pay` | Tiền | BankAccount, BankTransaction, PaymentPlan(+Line), PaymentOrder, PaymentVoucher, ReceiptVoucher, ReceiptAllocation, CashVoucher(+Allocation), BankStatement |
| `gl` | Sổ cái kế toán | Account, AccountRole, JournalEntry, JournalLine, PostingRun, Closing, TaxReturn, ExchangeRate |
| `doc` | Tài liệu | Folder, Document, DocumentVersion, DocumentLink, DocumentAccess |
| `wf` | Phê duyệt | WorkflowDefinition, WorkflowStep, WorkflowInstance, WorkflowTask, WorkflowHistory, ApprovalDelegation |
| `tnd`, `crm` | Đấu thầu (phía mình đi thầu), cơ hội | TenderPackage, PricingScenario, BidFloor, …; Opportunity |
| `cpt` | Cổng chủ đầu tư (V017) | ProjectAccess, Publication, Report, Approval |

## 1. Dự án – WBS – Tiến độ

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| Dự án | `prj.Project` (V002:835) | `InvestorPartnerId`, `MainContractorPartnerId → core.Partner`; `ProjectTypeId → core.LookupValue`; `CurrencyId → core.Currency`; `OpportunityId → crm.Opportunity`; `InvestorContractId → ctr.Contract` (V031) | Có `ContractValue`, `BudgetAmount`, `ProgressPercent` lưu trên dòng dự án (V002:847-854) – xem `04-data-governance/single-source-of-truth.md` |
| Hạng mục WBS | `prj.WbsItem` (V002:909) | `ProjectId → prj.Project`; `ParentId → prj.WbsItem`; `PhaseId → prj.Phase` | Mã duy nhất theo dự án `UX_prj_WbsItem_1 (ProjectId, WbsCode)`; `Status` ACTIVE/INACTIVE, `NodeType` (V062:14-21); `IsCostBearing` (V069:35) |
| Baseline WBS | `prj.WbsBaseline(+Item)` (V062) | `BaselineId → prj.WbsBaseline` | |
| Báo cáo khối lượng / tiến độ hiện trường | `ops.ProgressEntry` (V002:2447) | `WbsItemId → prj.WbsItem`; `BoqItemId → est.BoqItem`; `ContractId → ctr.Contract`; `SiteDiaryId → ops.SiteDiary` | Trạng thái DRAFT/SUBMITTED/VERIFIED/REJECTED; `Quantity`, `ProgressPercent` |
| Công việc (Gantt / quản lý công việc) | `prj.ProjectTask` | `ProjectId → prj.Project`; `WbsItemId → prj.WbsItem` | Đồng bộ một chiều WBS → công việc khi xác nhận tiến độ (V113, `changelog/W2-08.md` mục D5) |
| Mốc | `prj.Milestone` | `acp.Acceptance.MilestoneId → prj.Milestone` | |
| Lịch làm việc | `prj.WorkCalendarDay` (V092) | | |

## 2. Dự toán – BOQ – Định mức – Bộ giá – CBS

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| BOQ | `est.Boq` (V002:1042) | `ProjectId → prj.Project`; `TenderPackageId → tnd.TenderPackage`; `SourceBoqId → est.Boq` | `BoqType` TENDER/CONTRACT/BASELINE/VARIATION; CONSTRUCTION thêm ở V066 |
| Dòng BOQ | `est.BoqItem` (V002:1069) | `BoqId → est.Boq`; `ParentItemId`; `WbsItemId → prj.WbsItem`; `CostCodeId → est.CostCode`; `MaterialId → mat.Material`; `UomId → mat.Uom` | `Amount` = Quantity × UnitPrice (cột tính) |
| Liên kết BOQ thương mại ↔ BOQ thi công / WBS | `est.BoqMapping(+Line)` (V066) | `MappingId → est.BoqMapping` | Có phiên bản và duyệt (V066:1-8) |
| Dự toán | `est.Estimate` (V002:1098) | `ProjectId`, `BoqId → est.Boq`, `TenderPackageId`, `CalcTemplateId → est.CalcTemplate` (V077:170) | `EstimateType` TENDER/BUDGET/REVISED; `VersionNo`; SUPERSEDED (V106) |
| Dòng dự toán | `est.EstimateLine` | `EstimateId`, `BoqItemId`, `MaterialId`, `CostCodeId`, `UomId` | |
| Tổng hợp kinh phí | `est.EstimateCostLine` (V077:181), `est.CalcTemplate(+Line)` (V077:110,149) | `EstimateId → est.Estimate` | |
| Phân tích đơn giá | `est.BoqItemResource` (V077:45) | `BoqItemId → est.BoqItem`; `ResourceId → est.Resource` | |
| Định mức | `est.NormSet`, `est.Norm`, `est.NormComponent` (V076:104-184) | `Norm.NormSetId → est.NormSet`; `NormComponent.ResourceId → est.Resource` | |
| Tài nguyên (VL/NC/M) | `est.Resource` (V076:65) | `MaterialId → mat.Material` | Nối danh mục vật tư với tài nguyên dự toán |
| Bộ giá | `est.PriceSet`, `est.ResourcePrice` (V076:200-255) | `ResourcePrice.PriceSetId`, `ResourceId` | |
| Văn bản căn cứ | `est.LegalDocument` (V076:19) | `NormSet/PriceSet/CalcTemplate.LegalDocumentId` | Hệ thống chỉ lưu tham chiếu; giá trị pháp lý **cần xác minh căn cứ** |
| Mã chi phí (CBS) | `est.CostCode` (V002:1024) | `ParentId → est.CostCode` | Dùng chung cho mọi công ty của tenant: `UX_est_CostCode_1 (TenantId, CostCode)` (V003:484), V061:1; `CostElement` MATERIAL/LABOR/EQUIPMENT/SUBCONTRACT/OVERHEAD/OTHER |
| Tổng mức đầu tư | **chưa có** | | `discovery/C` (khoảng trống) |

## 3. Ngân sách – Kiểm soát chi phí

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| Ngân sách | `fin.Budget` (V002:2847) | `ProjectId`; `EstimateId → est.Estimate` | `BudgetType` ORIGINAL/REVISED, `VersionNo`, `IsCurrent`; một bản hiện hành/dự án `UX_fin_Budget_2` (V003:1478) |
| Dòng ngân sách | `fin.BudgetLine` (V002:2872) | `CostCodeId → est.CostCode`; `WbsItemId → prj.WbsItem` | Duy nhất (BudgetId, CostCodeId, WbsItemId) |
| Phân kỳ | `fin.BudgetLinePeriod` (V064) | `BudgetLineId → fin.BudgetLine` | |
| Sổ chi phí dự án | `fin.ProjectLedger` (V002:3009) | `ProjectId`, `CostCodeId → est.CostCode`, `WbsItemId → prj.WbsItem`, `PartnerId`, `FiscalPeriodId`, `ReversalOfId → fin.ProjectLedger` (V003:1567-1574) | Category COST/REVENUE × Stage COMMITTED/INCURRED/SETTLED (V002:3029-3030) |
| Phân bổ WBS/CBS | `fin.CostAllocation(+Line)` (V063:16-62) | `Line.WbsItemId`, `Line.CostCodeId` | Khóa theo (ProjectId, SourceType, SourceId, VersionNo) |
| Chính sách dự án | `fin.ProjectCostPolicy` (V063:78) | | MissingWbsRule, BudgetOverrunRule (V064), AcceptanceOverSiteRule (V102), AcceptanceQualityRule (V112) |
| Dự báo | `fin.CostForecast` (+WbsItemId V065:12) | | |
| Quyết toán chi phí WBS/dự án | `fin.CostSettlement(+Line)` (V067) | `WbsItemId → prj.WbsItem` | |

## 4. Hợp đồng – Phát sinh

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| Hợp đồng | `ctr.Contract` (V002:1987) | `ProjectId` (bắt buộc), `PartnerId`, `ParentContractId`, `BoqId → est.Boq`, `WorkPackageId → sub.WorkPackage`, `RfqAwardId → pur.RfqAward`, `TenderPackageId` | `Direction` REVENUE/COST; `ContractType` INVESTOR/MAIN_CONTRACTOR/SUBCONTRACT/SUPPLY/SERVICE/EQUIPMENT_RENTAL; `CurrentValue` = OriginalValue + ApprovedVariationValue (cột tính) |
| Dòng HĐ | `ctr.ContractLine` (V002:2103) | `ContractId`, `BoqItemId → est.BoqItem` | CHECK `AcceptedQuantity <= ContractQuantity + VariationQuantity`; duy nhất (ContractId, BoqItemId) (V003:1057) |
| Phát sinh (VO) | `ctr.Variation(+Line)` (V002:2123) | `ContractId`, `ProjectId`, `AppendixId → ctr.Appendix`; `VariationLine.BoqItemId` | `ProposedAmount`, `ApprovedAmount` |
| Phụ lục | `ctr.Appendix` (+`AppendixPriceItem` V034) | `ContractId` | |
| Khiếu nại HĐ | `ctr.Claim` (V011:238) | `ContractId`, `ProjectId` | `ClaimedAmount`, `AwardedAmount`; không có FK tới `ctr.Variation` |
| Gói thầu phụ | `sub.WorkPackage(+Item)` | `ProjectId`, `ContractId`, `WorkPackageItem.BoqItemId` | |
| Bảo lãnh, thanh lý | `ctr.Guarantee` (V037), `ctr.Liquidation` (V046) | `ContractId` | |

## 5. Mua sắm – Nhà cung cấp

| Thực thể | Bảng | Quan hệ (FK) |
|---|---|---|
| Đề nghị mua / đề nghị cấp vật tư | `pur.PurchaseRequest(+Line)` | `ProjectId`; Line: `MaterialId`, `BoqItemId`, `CostCodeId`; `RequestType` PURCHASE/STOCK_ISSUE, `SupplyWarehouseId`, `WbsItemId` (V111:15-31) |
| RFQ, báo giá, chọn thầu | `pur.Rfq`, `pur.Quotation`, `pur.RfqAward(+Line)` | `RfqAward.QuotationId`, `PartnerId` |
| Đơn hàng | `pur.PurchaseOrder(+Line)` (V002:1906, 1935) | `ProjectId`, `SupplierPartnerId`, `RfqAwardId`, `ContractId → ctr.Contract` (chỉ HĐ nguyên tắc – `PurchaseOrders.cs:191-194`), `DeliveryWarehouseId`; Line: `MaterialId` (bắt buộc), `PrLineId`, `AwardLineId`, `BoqItemId`, `CostCodeId` |
| Giao hàng | `pur.Delivery(+Line)` (V034) | `DeliveryLine.PoLineId` |
| Nhà cung cấp | `core.Partner` (cờ `IsSupplier`, `IsSubcontractor`) + `sup.VendorProfile` (`PartnerId`) | |

## 6. Kho – Vật tư

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| Vật tư | `mat.Material` (V002:1332) | `CategoryId`, `GroupId`, `BaseUomId` | Duy nhất theo `MaterialCode` và `NormalizedKey` (V003) |
| Kho | `inv.Warehouse` | `ProjectId → prj.Project` | Kho công trình bắt buộc gắn dự án (`Inventory.cs:400`); kho cách ly (V105) |
| Chứng từ kho | `inv.StockDocument(+Line)` | `WarehouseId`, `CounterWarehouseId`, `ProjectId`, `PoId`, `WbsItemId`, `PurchaseRequestId` (V111:51); Line: `PoLineId`, `BoqItemId`, `CostCodeId`, `PrLineId` | Loại: `StockDocType` (`Domain/Operations.cs:13-28`) |
| Sổ kho / tồn | `inv.StockLedger`, `inv.StockBalance` | `StockLedger.DocumentLineId`, `ProjectId` | Bình quân gia quyền (`AvgUnitCost`) |

## 7. Thiết bị

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| Thiết bị | `eqp.Equipment` | `ContractId` (HĐ mua/thuê) | |
| Điều động | `eqp.Assignment` | `EquipmentId`, `ProjectId` | `DailyRate`, `ChargeDailyRate` (V103:14); **không có WBS** (`Equipment.cs:761` ghi chú) |
| Nhật ký máy | `eqp.UsageLog` | | Giờ máy, nhiên liệu (lít) |
| Chi phí vận hành | `eqp.OperatingCost` (V002:2828) | `EquipmentId`, `ProjectId`, `AssignmentId` (V103), `MaintenanceId → eqp.Maintenance` (V109:12) | WBS/CBS chỉ lưu trên dòng sổ chi phí (V109:6) |
| Khấu hao | `eqp.Depreciation`, `DepreciationRun`, `DepreciationAllocation` (V051) | | Chia theo ngày điều động |

## 8. Nhân công

| Thực thể | Bảng | Ghi chú |
|---|---|---|
| Chi phí nhân công theo lô HrOnline | `fin.LaborCostImport` (V002:3050) | `ProjectId`, `FiscalPeriodId`; duy nhất (ProjectId, FiscalPeriodId, HrOnlineBatchRef) (V003:1598); dòng WBS/CBS chỉ nằm trên sổ chi phí (`Budgets.cs:617-620`) |
| Nhân viên | `core.HrEmployee` (V008) | |
| Nhân lực theo nhật ký | `ops.SiteDiaryManpower` | `PartnerId` (theo đơn vị), số người |
| Giờ công văn phòng theo công việc | `prj.Timesheet`, `prj.TimeEntry` (V086) | Không ghi vào chi phí dự án (V086:8) |
| Tổ đội, ca, chấm công hiện trường | **chưa có** | `00_DISCOVERY_REPORT.md` §3.1 (Agent 05, 07) |

## 9. Hiện trường – Chất lượng – An toàn

| Thực thể | Bảng | Quan hệ (FK) |
|---|---|---|
| Nhật ký công trường | `ops.SiteDiary` | `ProjectId`; `ConfirmedBy` |
| Kiểm tra chất lượng | `ops.QualityInspection` | `ProjectId`, `WbsItemId`, `StockDocumentId → inv.StockDocument` |
| Không phù hợp (NCR) | `ops.NonConformance` | `InspectionId → ops.QualityInspection`, `ResponsiblePartnerId` |
| An toàn, sự cố | `ops.SafetyRecord`, `ops.Incident` | `ProjectId` |
| Vấn đề hiện trường | `ops.FieldIssue` (V010:16) | `WbsItemId`, `NcrId`, `IncidentId`, `SiteDiaryId` |
| Ảnh hiện trường | `ops.SitePhoto` | `DocumentId → doc.Document`, `WbsItemId`, `SiteDiaryId`, `IncidentId` |
| Giấy phép làm việc, hoàn công, bàn giao | **chưa có** | `00_DISCOVERY_REPORT.md` §3.1 |

## 10. Nghiệm thu – Thanh toán theo HĐ – Quyết toán

| Thực thể | Bảng | Quan hệ (FK) | Ghi chú |
|---|---|---|---|
| Biên bản nghiệm thu | `acp.Acceptance` (V002:2594) | `ProjectId`, `ContractId`, `PartnerId`, `MilestoneId`, `WbsItemId`, `InspectionId → ops.QualityInspection` | CHECK: SUBCONTRACTOR/INVESTOR phải có ContractId |
| Dòng nghiệm thu | `acp.AcceptanceLine` (V002:2626) | `AcceptanceId`, `BoqItemId`, `ContractLineId → ctr.ContractLine`, `VariationLineId` | `CumulativeQuantity`, `Amount` là cột tính; `VariationLineId` không được mã ứng dụng dùng |
| Hồ sơ thanh toán | `acp.PaymentClaim` (V002:2649) | `ContractId`, `ProjectId` | `NetAmount` = Gross − AdvanceRecovery − Retention − Deductions + VAT; `CertifiedAmount` |
| Nghiệm thu thuộc hồ sơ | `acp.PaymentClaimAcceptance` | `ClaimId`, `AcceptanceId` | Một nghiệm thu chỉ một hồ sơ (V003:1393) |
| Quyết toán HĐ | `acp.FinalSettlement` (V002:2694) | `ContractId` | |

## 11. Tài chính – Công nợ – Tiền – Sổ cái

| Thực thể | Bảng | Quan hệ (FK) |
|---|---|---|
| Phải trả | `fin.Payable` (V002:2944) | `PartnerId`, `ProjectId`, `ContractId`, `ApInvoiceId`, `PaymentClaimId`, `PaymentTermId`; `ExpenseRequestId` (V036:75) |
| Phải thu | `fin.Receivable` (V002:2980) | `PartnerId`, `ProjectId`, `ContractId`, `ArInvoiceId`, `PaymentClaimId` |
| Hóa đơn mua vào | `fin.ApInvoice(+Line, LineMatch)` | `PartnerId`, `ProjectId`, `ContractId`, `PoId`, `PaymentClaimId`, `StockDocumentId` (V104:15-21) |
| Hóa đơn bán ra | `fin.ArInvoice(+Line)` (V038, V048) | `ContractId`, `PaymentClaimId` |
| Phiếu YC thanh toán chi phí | `fin.ExpenseRequest` (V036) | `ProjectId`, `PartnerId`, `CostCodeId`, `PayableId` |
| Đề nghị thanh toán NCC (theo PO) | `fin.SupplierPaymentRequest(+Item)` (V033) | `PoId`, `ContractId`, `PayableId` |
| Kế hoạch chi, lệnh chi | `pay.PaymentPlan(+Line)`, `pay.PaymentOrder` | `PlanLine.PayableId`; `PaymentOrder.PayableId`, `PlanLineId` |
| Phiếu thu | `pay.ReceiptVoucher`, `pay.ReceiptAllocation` (V039) | `ReceiptAllocation.ReceivableId` |
| Phiếu thu/chi khác | `pay.CashVoucher`, `pay.CashVoucherAllocation` (V042, V044:15-29) | `Allocation.ProjectId`, `CostCodeId` |
| Sổ cái | `gl.JournalEntry`, `gl.JournalLine` (V053) | Line: `AccountId`, `PartnerId`, `ProjectId`; nguồn duy nhất `UX_gl_JournalEntry_Source` (V053:148) |

## 12. Tài liệu

| Thực thể | Bảng | Ghi chú |
|---|---|---|
| Tài liệu, phiên bản, liên kết, quyền | `doc.Folder`, `doc.Document`, `doc.DocumentVersion`, `doc.DocumentLink`, `doc.DocumentAccess` | |
| Chứng từ hồ sơ thanh toán | `acp.PaymentClaimDocument` (V045) | |
| Hồ sơ pháp lý NCC, chứng chỉ vật tư | `sup.VendorLegalDocument`, `mat.Certificate` | |
| Bằng chứng khiếu nại | `ctr.ClaimEvidence` (V011) | |
| Hồ sơ hoàn công, hồ sơ chất lượng tổng hợp | **chưa có** thực thể riêng | |

## 13. Chuỗi giá trị chính (quan hệ thật)

```
crm.Opportunity → prj.Project ← tnd.TenderPackage
prj.Project ─< prj.WbsItem ─< est.BoqItem >─ est.Boq ─< est.Estimate ─< fin.Budget ─< fin.BudgetLine(WBS × CBS)
est.BoqItem ─< ctr.ContractLine >─ ctr.Contract ─< ctr.Variation ─< ctr.VariationLine
ctr.ContractLine ─< acp.AcceptanceLine >─ acp.Acceptance ─< acp.PaymentClaimAcceptance >─ acp.PaymentClaim → fin.Payable / fin.Receivable
pur.PurchaseRequestLine ─< pur.PurchaseOrderLine ─< inv.StockDocumentLine (nhập theo PO) ; inv.StockDocument(ISSUE) → fin.ProjectLedger
fin.Payable ─< pay.PaymentPlanLine ─< pay.PaymentOrder → fin.ProjectLedger(SETTLED)
ops.ProgressEntry(VERIFIED) → prj.WbsItem.ProgressPercent → prj.ProjectTask (V113) ; ops.ProgressEntry ⇢ chốt chặn acp.Acceptance (V102)
mọi chứng từ ghi sổ → fin.ProjectLedger (qua LedgerPoster, Ledger.cs:86-145) → fin.fn_ProjectCostAllocated (V110) → Cost Control
```

# W2b-A – Triển khai quyết định BAD-018, BAD-019, BAD-020, BAD-025 (chủ sản phẩm duyệt 21/12/2026)

Căn cứ: `06-decisions/pending-decisions.md` (BAD-P01, P02, P03, P08), câu hỏi AQ-07-01, AQ-07-02, AQ-05-01, AQ-05-02; rủi ro còn lại ghi ở
`changelog/W2-01.md` (mục 4, Rủi ro), `W2-02.md` (Rủi ro 1), `W2-05.md` (Rủi ro), `W2-06.md` (mục 2).

Cách làm mỗi quyết định: viết test tích hợp mới **chạy FAIL trên mã cũ** (kiểu đọc phản hồi khai báo cục bộ để test biên dịch được trên mã cũ), sửa, chạy lại
PASS ở chế độ SQL Server thường và `CONBASE_TEST_SQLCOMPAT=legacy` (SQL Server 2014).

## Kết quả kiểm thử

| Bước | Lệnh | Kết quả |
|---|---|---|
| Trước sửa (thường) | `dotnet test tests/Conbase.Tests --filter "ProjectEquipmentOpenItemTests\|EquipmentAssignmentWbsTests\|NcrWbsTests\|ReconciliationContractBoqTests"` | **5/5 FAIL** (thông báo từng test ở dưới) |
| Sau sửa (thường) | như trên | 5/5 PASS |
| Hồi quy + test mới (thường) | 19 lớp: 4 lớp mới, EquipmentCostChainTests, EquipmentCostTests, LaborCostGateTests, ProjectOpenItemsDetailTests, AcceptanceQualityLinkTests, OperationsTests, SchemaGuardTests, SqlCompatTests, AcceptanceGuardTests, LumpSumAcceptanceTests, AcceptanceAmountRoundingTests, CostAcceptanceTests, ProgressGuardTests, ProjectLifecycleGuardTests, AssetTests | **57/57 PASS** |
| Như trên, `CONBASE_TEST_SQLCOMPAT=legacy` | | **57/57 PASS** |
| Web | `cd web && npx tsc --noEmit -p tsconfig.app.json` / `-p tsconfig.node.json` | sạch / sạch (xem ghi chú) |
| Web | `npx vitest run src/__tests__/w2bDecisions.test.tsx w2InventoryProject assets acceptanceLink operations financeViews` | 6 tệp, 43/43 PASS (5 test mới trong `w2bDecisions.test.tsx`) |

Ghi chú tsc: `tsconfig.app.json` báo 1 lỗi **có sẵn từ trước** (không do đợt này) ở `src/__tests__/w2InventoryProject.test.tsx` – đối tượng mẫu `StockLineDto`
thiếu `boqItemNo`. Đã thêm `boqItemNo: null` vào dữ liệu mẫu của test (không đổi mã chạy) → sạch.
Không chạy toàn bộ bộ test (máy dùng chung).

## 1. BAD-018 (P01) – Thiết bị đang điều động chặn Hoàn thành / Đóng dự án

**Trước:** `ProjectService.ChangeStatusAsync` chỉ xét nghiệm thu, HSTT, NCR, quyết toán (`ProjectRepository.OpenItemsAsync`). Máy còn IN_USE vẫn cho dự án
COMPLETED / CLOSED; khi thu hồi, đơn giá ngày tính vào dự án đã đóng (BAD-017 phải để lọt để máy không kẹt).

**Sửa:** `ProjectOpenItems` thêm `Equipment` (số máy có lệnh điều động ACTIVE vào dự án, thiết bị chưa xóa); thông báo thêm "N thiết bị đang điều động (thu hồi
trước)"; `details["equipment"]` = `["id|mã máy|IN_USE"]`, tối đa 20 máy (theo mã), số đếm trong thông báo luôn đủ – cùng cơ chế PROJECT_HAS_OPEN_ITEMS (422).
Kế hoạch điều động (PLANNED) không tính – máy chưa ra công trường. Web: `modules/projects/openItems.ts` thêm nhóm "Thiết bị đang điều động (thu hồi trước)",
nhãn trạng thái theo `equipmentCondition` ("Đang điều động"), liên kết `/equipment/{id}`; `ProjectStatusDialog` hiển thị như các nhóm khác.

| ID | Tiền điều kiện | Input | Expected | Actual trước | Actual sau | Pass/Fail |
|---|---|---|---|---|---|---|
| E18-1 | Dự án ACTIVE, 1 máy điều động từ hôm nay−3, 1 máy kế hoạch +10 ngày | status=COMPLETED | 422 PROJECT_HAS_OPEN_ITEMS, "1 thiết bị đang điều động", details equipment = máy đang điều động | 200 (dự án COMPLETED) | đúng | FAIL→PASS |
| E18-2 | Thu hồi máy, hủy kế hoạch | status=COMPLETED | 200 COMPLETED | – | đúng | PASS |
| E18-3 | Dự án COMPLETED còn máy IN_USE (dữ liệu cũ) | status=CLOSED | 422, chỉ nhóm `equipment`; thu hồi xong → CLOSED | – | đúng | PASS |
| W-18 | web | lỗi có `equipment` | nhóm, nhãn "Đang điều động", href `/equipment/31` | – | đúng | PASS (mới) |

Test: `ProjectEquipmentOpenItemTests.Equipment_still_assigned_blocks_completing_and_closing_the_project_until_returned` – trước sửa FAIL:
`Assert.Equal() Failure Expected: PROJECT_HAS_OPEN_ITEMS Actual: (null)`. Hồi quy `ProjectOpenItemsDetailTests`, `ProjectLifecycleGuardTests` PASS.
Migration: không.

## 2. BAD-020 (P03) – Điều động thiết bị có WBS

**Trước:** `eqp.Assignment` không có WBS; đơn giá ngày (nút "Ghi chi phí đến nay", thu hồi, tác vụ nền `EquipmentCostScheduler`) và chi phí bảo dưỡng ghi sổ
"chưa phân bổ"; chi phí nhập tay chỉ có WBS khi người dùng chọn.

**Sửa:**
- `AssignInput.WbsItemId` (tùy chọn). Kiểm như WBS của chi phí: thuộc dự án và ACTIVE (`wbsItemId` 400 "không thuộc dự án hoặc đang ngừng sử dụng"), nhận chi phí
  – hạng mục tổng hợp `IsCostBearing = 0` bị từ chối (400 "hạng mục tổng hợp … chọn hạng mục con"). Áp dụng cho điều động ngay và kế hoạch điều động.
- `AssignmentDto.WbsItemId / WbsCode`; nhật ký kiểm toán ASSIGN / PLAN_ASSIGN ghi WBS.
- Chi phí tự sinh lấy WBS của lệnh điều động: `ChargeThroughAsync` (dùng chung cho "Ghi chi phí đến nay", thu hồi, tác vụ nền) và `PostMaintenanceCostAsync`
  (lệnh điều động bao trùm ngày hoàn thành). Chi phí nhập tay không chọn WBS → WBS của lệnh điều động bao trùm ngày chi; chọn WBS → giữ WBS đã chọn.
- **Để máy không kẹt khi thu hồi:** chi phí tự sinh / mặc định chỉ dùng WBS của lệnh điều động khi WBS đó còn nhận được chi phí – thuộc dự án, ACTIVE,
  `IsCostBearing = 1`, không nằm dưới quyết toán WBS đã duyệt (APPROVED / REOPEN_PENDING, xét cả WBS cha – CTE đệ quy SQL 2014). Không thỏa → ghi "chưa phân bổ"
  như trước (`EquipmentRepository.AssignmentCostWbsAsync / AssignmentCostWbsOnAsync`). Quyết toán toàn dự án vẫn chặn như cũ (WBS_SETTLED).
- Lệnh điều động không có WBS (gồm toàn bộ dữ liệu cũ): không đổi hành vi.
- Web: form "Điều động" có ô "Hạng mục WBS" (chỉ hạng mục đang dùng, nhận chi phí của dự án đã chọn; đổi dự án thì xóa lựa chọn); danh sách điều động hiện
  "WBS {mã}". Hàm `assignmentWbsOptions`, `assignBody` (`modules/equipment/assets.ts`).

| ID | Tiền điều kiện | Input | Expected | Actual trước | Actual sau | Pass/Fail |
|---|---|---|---|---|---|---|
| E20-1 | WBS X dự án khác, S ngừng, H tổng hợp, id không tồn tại | assign wbsItemId | 400 `wbsItemId` (4 lần) | 200 (bỏ qua trường) | đúng | FAIL→PASS |
| E20-2 | WBS M1 | assign M1, đơn giá 1 tr | AssignmentDto M1; chốt đến hôm nay−4 → 3 tr, sổ WBS M1 | – | đúng | PASS |
| E20-3 | | hoàn thành bảo dưỡng 2,5 tr | bút toán WBS M1 | – | đúng | PASS |
| E20-4 | | FUEL không WBS / OPERATOR WBS M2 | sổ M1 / M2 | – | đúng | PASS |
| E20-5 | | thu hồi hôm nay | phần còn lại 4 tr, sổ M1 | – | đúng | PASS |
| E20-6 | Lệnh điều động không WBS | chốt, TRANSPORT | sổ WBS NULL (như cũ) | – | đúng | PASS |
| E20-7 | Máy WBS K1 từ cuối tháng trước−1; máy WBS K2 rồi K2 ngừng | `EquipmentCostScheduler.RunOnceAsync` | 400 000 ghi K1; máy K2 ghi "chưa phân bổ" | (400000, NULL) | đúng | FAIL→PASS |
| W-20 | web | `assignmentWbsOptions`, `assignBody` | chỉ ACTIVE + nhận chi phí; gửi wbsItemId số / null | – | đúng | PASS (mới) |

Test: `EquipmentAssignmentWbsTests.Assignment_wbs_is_validated_and_carried_by_daily_rate_maintenance_and_manual_costs` (trước sửa FAIL: `Expected: BadRequest
Actual: OK`), `EquipmentAssignmentWbsTests.Scheduler_charges_the_daily_rate_on_the_assignment_wbs_and_falls_back_when_the_wbs_no_longer_takes_cost`
(trước sửa FAIL: `Expected: (400000, 6) Actual: (400000.0000, )`). Hồi quy `EquipmentCostChainTests`, `EquipmentCostTests`, `AssetTests` PASS.

**Migration V117** `database/migrations/V117__equipment_assignment_wbs.sql`: `eqp.Assignment.WbsItemId bigint NULL` + FK `prj.WbsItem` + chỉ mục có lọc
`IX_eqp_Assignment_WbsItemId`. Không đổi dữ liệu cũ. **Rollback** `database/rollback/V117__equipment_assignment_wbs.down.sql`: THROW 50117 nếu còn lệnh điều
động có WBS (mất lựa chọn của người dùng); nếu không: xóa chỉ mục, FK, cột và dòng `dbo.SchemaVersion` 117 trong một giao dịch.

## 3. BAD-019 (P02) – NCR gắn WBS

**Trước:** `ops.NonConformance` không có WBS; quy tắc chất lượng → nghiệm thu (V112) chỉ thấy NCR qua phiếu kiểm tra (`JOIN ops.QualityInspection`) – NCR lập
độc lập không cảnh báo / chặn nghiệm thu nào.

**Sửa:**
- `NcrInput.WbsItemId` (tùy chọn): kiểm thuộc dự án và ACTIVE (400 `wbsItemId`), như WBS của phiếu kiểm tra. Lập từ phiếu kiểm tra, không chọn WBS → lưu WBS của
  phiếu (`InspectionHead.WbsItemId`). Chọn WBS khác WBS phiếu thì giữ lựa chọn.
- `NcrDto.WbsItemId / WbsCode` = WBS của NCR, hoặc (NCR trước V118) WBS của phiếu kiểm tra.
- `AcceptanceRepository.QualityIssuesAsync`: NCR mở được xét theo `ISNULL(NCR.WbsItemId, WBS phiếu kiểm tra)` trong phạm vi WBS của biên bản (gồm WBS con) –
  áp dụng cho OFF / WARN / BLOCK ở lập, sửa, trình, duyệt (cơ chế V112 không đổi). NCR cũ (NULL) tính như trước.
- Web: form "Lập NCR" có ô "Hạng mục WBS" (mặc định WBS của phiếu kiểm tra khi lập từ phiếu); danh sách NCR hiện "WBS {mã}". Hàm `modules/construction/ncrWbs.ts`.

| ID | Tiền điều kiện | Input | Expected | Actual trước | Actual sau | Pass/Fail |
|---|---|---|---|---|---|---|
| E19-1 | WBS dự án khác / WBS ngừng | POST NCR wbsItemId | 400 `wbsItemId` | 201 | đúng | FAIL→PASS |
| E19-2 | WBS A ⊃ A1 | NCR độc lập trên A1 | NCR có WBS A1 (cả trong danh sách) | – | đúng | PASS |
| E19-3 | quy tắc WARN | NT nội bộ WBS A / WBS B | A: 1 cảnh báo NCR_OPEN (WBS A1); B: không | – | đúng | PASS |
| E19-4 | BLOCK | trình NT WBS A | 422 ACCEPTANCE_QUALITY_OPEN_ISSUES nêu số NCR; đóng NCR → PENDING_APPROVAL | – | đúng | PASS |
| E19-5 | Phiếu kiểm tra FAIL trên B | NCR từ phiếu, không chọn WBS | NCR WBS B (lưu trong CSDL) | – | đúng | PASS |
| E19-6 | | NCR không phiếu, không WBS | 201, WBS null | – | đúng | PASS |
| W-19 | web | `ncrDefaultWbs`, `ncrWbsOptions`, `ncrWbsLabel` | WBS phiếu làm mặc định, chỉ hạng mục đang dùng | – | đúng | PASS (mới) |

Test: `NcrWbsTests.Ncr_takes_a_wbs_of_the_project_and_an_open_ncr_on_the_acceptance_wbs_is_reported_without_an_inspection` – trước sửa FAIL:
`Expected: BadRequest Actual: Created`. Hồi quy `AcceptanceQualityLinkTests` (NCR từ phiếu kiểm tra vẫn báo như cũ), `OperationsTests` PASS.

**Migration V118** `database/migrations/V118__ncr_wbs.sql`: `ops.NonConformance.WbsItemId bigint NULL` + FK `prj.WbsItem` + chỉ mục có lọc
`IX_ops_NonConformance_WbsItemId`; không điền ngược. **Rollback** `database/rollback/V118__ncr_wbs.down.sql`: THROW 50118 khi có NCR mang WBS mà rollback làm
mất (NCR không phiếu kiểm tra, hoặc WBS khác WBS phiếu); NCR chỉ mang WBS mặc định của phiếu thì cho rollback (V112 vẫn tính qua phiếu). Xóa chỉ mục, FK, cột,
dòng `dbo.SchemaVersion` 118 trong một giao dịch.

Chạy thử rollback (CSDL tạm trên máy thử, đã xóa sau khi chạy, `sqlcmd -b -I`): có dữ liệu → V118, V117 bị từ chối (Msg 50118 / 50117, exit 1), cột và dòng
SchemaVersion còn nguyên; NCR chỉ mang WBS của phiếu + lệnh điều động không WBS → cả hai chạy xong, cột và dòng 117/118 đã xóa.

## 4. BAD-025 (P08) – Đối chiếu tiến độ – nghiệm thu định giá theo BOQ hợp đồng doanh thu

**Trước (W2-05, rủi ro "cộng hai lần"):** `ReconItemsAsync` lấy mọi hạng mục BOQ đã duyệt / khóa của dự án gắn WBS; dự án có BOQ hợp đồng và BOQ thi công gắn
cùng WBS → giá trị BOQ, giá trị hiện trường của WBS bị cộng cả hai.

**Sửa:**
- "BOQ của hợp đồng doanh thu" = hạng mục thuộc BOQ loại `CONTRACT` (BOQ hợp đồng CĐT, V066), hoặc thuộc BOQ là `ctr.Contract.BoqId` của một hợp đồng
  `Direction = REVENUE` của dự án (chưa hủy, chưa xóa), hoặc nằm trong dòng của hợp đồng REVENUE đó (`ctr.ContractLine.BoqItemId`). Cột `ContractBoq` trong
  `ReconItemsAsync`.
- `AcceptanceReconciliation.Build`: chỉ hạng mục `ContractBoq` được định giá (BOQ, hiện trường, NT nội bộ / CĐT / thầu phụ); hạng mục BOQ thi công và BOQ khác
  không cộng. WBS (kể cả cộng dồn từ con) chỉ có hạng mục ngoài BOQ hợp đồng → `NoContractBoq = true`, giá trị 0; dòng "Chưa gắn WBS" chỉ gồm hạng mục BOQ hợp đồng.
- Web: thẻ đối chiếu hiện "chưa có BOQ hợp đồng" thay cho giá trị BOQ ở WBS `noContractBoq`; mô tả thẻ nói rõ định giá theo BOQ hợp đồng doanh thu.

| ID | Tiền điều kiện | Input | Expected | Actual trước | Actual sau | Pass/Fail |
|---|---|---|---|---|---|---|
| R25-1 | A1: BOQ CONTRACT A.1+A.2 (224 tr), BOQ thi công C.1 100×1,8 tr, BOQ VARIATION V.1 10×3 tr (trong HĐ CĐT) và V.2 5×4 tr (không trong HĐ); VERIFIED A.1 40, C.1 30 | GET đối chiếu | A1: BOQ 254 tr, hiện trường 80 tr, 31,5%, không cờ | (454 tr, 134 tr, 29,52%) | đúng | FAIL→PASS |
| R25-2 | như trên | dòng A (cha) | 254 tr / 80 tr | – | đúng | PASS |
| R25-3 | B chỉ có BOQ thi công C.2 | dòng B | 0 / 0, `noContractBoq = true` | – | đúng | PASS |
| R25-4 | E không có BOQ | dòng E | 0, không cờ | – | đúng | PASS |
| R25-5 | C.3 thi công không WBS | các dòng | không có dòng "Chưa gắn WBS" | – | đúng | PASS |
| W-25 | web | dòng `noContractBoq` | hiện "chưa có BOQ hợp đồng" | – | đúng | PASS (mới) |

Test: `ReconciliationContractBoqTests.Reconciliation_values_quantities_at_the_revenue_contract_boq_only` – trước sửa FAIL: `Expected: (254000000, 80000000,
31.5, False) Actual: (454000000.0000, 134000000.0000, 29.52, False)`. Hồi quy `AcceptanceQualityLinkTests.D4_…` (BOQ CONTRACT – kết quả không đổi) PASS.
Migration: không.

## Tệp đã đổi

- Backend: `src/Conbase.Application/Projects/Projects.cs`, `src/Conbase.Infrastructure/Repositories/ProjectRepository.cs` (BAD-018);
  `src/Conbase.Application/Equipment/Equipment.cs`, `src/Conbase.Infrastructure/Repositories/EquipmentRepository.cs` (BAD-020; tác vụ nền
  `EquipmentCostScheduler` không đổi – dùng chung `ChargeThroughAsync`);
  `src/Conbase.Application/Construction/Construction.cs`, `src/Conbase.Infrastructure/Repositories/ConstructionRepository.cs` (BAD-019);
  `src/Conbase.Application/Finance/Acceptance.cs`, `src/Conbase.Infrastructure/Repositories/AcceptanceRepositories.cs` (BAD-019 quy tắc chất lượng, BAD-025).
- Migration: `database/migrations/V117__equipment_assignment_wbs.sql`, `V118__ncr_wbs.sql`; rollback tương ứng trong `database/rollback/`.
- Test: `tests/Conbase.Tests/Integration/ProjectEquipmentOpenItemTests.cs`, `EquipmentAssignmentWbsTests.cs`, `NcrWbsTests.cs`, `ReconciliationContractBoqTests.cs` (mới).
- Web: `src/modules/projects/openItems.ts`, `src/pages/equipment/EquipmentPages.tsx`, `src/modules/equipment/assets.ts`, `src/modules/construction/ncrWbs.ts` (mới),
  `src/modules/construction/ProjectConstructionCards.tsx`, `src/modules/finance/AcceptanceLinkCards.tsx`, `src/types/operations.ts`, `src/types/finance.ts`,
  `src/services/operationsApi.ts`, `src/__tests__/w2bDecisions.test.tsx` (mới), `src/__tests__/w2InventoryProject.test.tsx` (chỉ sửa dữ liệu mẫu cho tsc).
- Tệp chung: không đụng `Errors.cs`, `Constants.cs`, `Permissions`, `labels.ts`, `DependencyInjection.cs`. Quyền kiểm ở máy chủ như cũ (EnsureProjectAccess
  theo dự án; TenantId lấy từ người dùng đăng nhập).

## Rủi ro còn lại

1. BAD-018: dự án đã COMPLETED / CLOSED trước bản này mà còn máy IN_USE không bị đổi; thu hồi các máy này vẫn tính nốt đơn giá ngày (BAD-017). Kế hoạch điều
   động (PLANNED) vào dự án không chặn hoàn thành – tác vụ nền sẽ bỏ qua (PROJECT_NOT_OPEN) và người dùng hủy kế hoạch.
2. BAD-020: WBS điều động là tùy chọn; "bắt buộc theo dự án" (phân loại Configurable của BAD-P03) chưa làm – cần thêm thiết lập dự án. Khi WBS của lệnh điều động
   không còn nhận chi phí (ngừng, thành hạng mục tổng hợp, đã quyết toán WBS), chi phí tự sinh ghi "chưa phân bổ" (không báo lỗi để máy không kẹt) – cần phân
   bổ sau ở Tài chính dự án; nhật ký kiểm toán CHARGE_RATE / MAINTENANCE_COST ghi `wbsItemId` thực dùng. Không sửa được WBS của lệnh điều động sau khi lập (chưa có
   API sửa điều động); chi phí đã ghi trước bản này không được gán WBS hồi tố.
3. BAD-019: WBS của NCR là tùy chọn (không bắt buộc) – NCR không phiếu kiểm tra, không WBS vẫn không xét khi nghiệm thu. Chưa có sửa WBS của NCR đã lập. Quy trình
   NCR nhiều bước (BAD-P29) ngoài phạm vi.
4. BAD-025: khối lượng hiện trường / nghiệm thu ghi trên hạng mục BOQ thi công không được định giá (không có quy đổi sang BOQ hợp đồng; ánh xạ `est.BoqMapping`
   chưa dùng cho đối chiếu). Dự án không có BOQ loại CONTRACT và không có hợp đồng REVENUE sẽ thấy mọi WBS "chưa có BOQ hợp đồng". Hợp đồng REVENUE ở trạng thái
   DRAFT cũng được tính là nguồn BOQ hợp đồng (chỉ loại CANCELLED).
5. Hợp nhất: V117 / V118 cần chạy sau V114–V116 của các nhánh khác; hai migration chỉ thêm cột / FK / chỉ mục nên không phụ thuộc thứ tự.

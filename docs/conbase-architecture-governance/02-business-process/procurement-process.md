# Quy trình Mua sắm – Vật tư: Kế hoạch → Nhu cầu → Đề nghị mua → Duyệt → Báo giá → Đặt hàng → Nhập kho → Xuất kho công trường → Xác nhận sử dụng → Chi phí

Phạm vi: vật tư cho công trường của nhà thầu (mua theo dự án, kho dự án / kho tổng). Thiết bị, máy và thầu phụ nằm ở `contract-process.md` và `cost-control-process.md`.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (gồm Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- "Duyệt wf `X`" = engine phê duyệt (`App/Workflow/WorkflowService.cs:281-321`); quy trình mặc định 1 bước "Ban lãnh đạo" cho 25 loại chứng từ (`Infrastructure/Bootstrap/Bootstrapper.cs:195-245`); thiếu định nghĩa → `NO_WORKFLOW` (`:287-288`); người trình không tự duyệt (`:352-353`).
- `pur.request.approve` và `pur.order.approve` (`Dom/Permissions.cs:139,142`) được khai báo nhưng **không được mã kiểm tra**.
- Ghi sổ cam kết / thực tế đi qua `CostPolicyGate` (`App/Finance/CostAllocation.cs:439-559`): `WBS_NOT_COST_BEARING`, `WBS_REQUIRED` (khi quy tắc thiếu WBS của dự án = BLOCK),
  `WBS_SETTLED`, `BUDGET_EXCEEDED` (chỉ COMMITTED, chỉ khi quy tắc vượt ngân sách = BLOCK; mặc định NONE – `mig/V064:33-36`).
- "Chưa có" = không tìm thấy mã thực thi.

## 1. Các bước

### P1. Kế hoạch vật tư (từ dự toán / tiến độ) — **chưa có như một chứng từ**
- Không có chứng từ "Kế hoạch / nhu cầu vật tư" lập từ dự toán × tiến độ. Có:
  - định mức vật tư của hạng mục BOQ (`est.BoqItemResource`) dùng để **cảnh báo** khi đề nghị cấp vượt định mức (`App/Purchasing/PurchaseRequests.cs:31-36,148-154`, W2-04 – "A warning only – nothing is blocked");
  - kiểm tồn trước khi mua: tồn kho dự án, kho khác, đang đặt, đang đề nghị (`App/Purchasing/PrStockCheck.cs:9-20`) – chỉ hiển thị.
- "Kế hoạch mua hàng" (`App/Purchasing/PurchasePlans.cs`) là kế hoạch **phân công người mua / hình thức mua cho các dòng đề nghị đã duyệt**, không phải kế hoạch nhu cầu:
  tạo / ban hành `pur.order.manage` (`:139,173`), ban hành trực tiếp không qua wf; `PLAN_NO_LINES` (`:180`), `PLAN_NOT_ASSIGNED` (`:183`), `PR_NOT_APPROVED` (`:189`),
  `PR_LINE_PLANNED` (`:190,344`), `PR_LINE_SOURCED` (`:346`).

### P2. Đề nghị mua (DNM) / đề nghị cấp vật tư (DNC)
- Tạo: `pur.request.create` + quyền truy cập dự án (`PurchaseRequests.cs:158-159`). Loại PURCHASE (số `DNM`) hoặc STOCK_ISSUE (số `DNC`, kho cấp) (`:160-168`).
- Kế thừa: dòng có thể gắn hạng mục BOQ **đã duyệt** của dự án và mã chi phí hợp lệ (`:325-329`); WBS ở đầu phiếu, hạng mục BOQ phải cùng WBS (`:327-328`).
- Đơn giá dự kiến = nhập tay, hoặc giá mua gần nhất, hoặc **0** (`:330`); tổng = Σ SL × đơn giá (`:278`) → giá trị trình duyệt có thể bằng 0.
- Kiểm: không có kiểm ngân sách, không kiểm vượt định mức (chỉ cảnh báo cho DNC).

### P3. Duyệt đề nghị
- Trình: `PR_NO_LINES` (`PurchaseRequests.cs:203`); cả hai loại cùng wf `PURCHASE_REQUEST` (`:206`), giá trị = tổng dự kiến; **không có trường điều kiện `requestType`** – handler không khai báo ConditionFields.
- Duyệt xong: APPROVED (`:354`); DNC giữ chỗ tồn tại kho cấp (W2-04). Hủy / đóng: `INVALID_STATUS` (`:224`), `PR_PARTLY_ISSUED` (`:233`), `PR_HAS_ORDERS` (`:236`).
- Trạng thái: `Dom/Commercial.cs:117-129` (đặt hàng được khi Approved / PartiallyOrdered).

### P4. Báo giá (RFQ) và chọn nhà cung cấp
- Tạo RFQ từ đề nghị đã duyệt (`PR_NOT_APPROVED`, `App/Rfqs/Rfqs.cs:397`; `PROJECT_NOT_OPEN` `:402`; `PR_NOTHING_TO_SOURCE`, `PurchaseRequests.cs:271`).
- Điều kiện: `RFQ_NOT_DRAFT` (`Rfqs.cs:186`), `RFQ_DEADLINE_PASSED` (`:206`), `VENDOR_NOT_APPROVED` (`:218`), `RFQ_NO_LINES` (`:252`), `RFQ_NO_INVITATIONS` (`:254`),
  mở thầu sau hạn (`RFQ_DEADLINE_NOT_REACHED`, `:271`), mở niêm phong bốn mắt (`RFQ_OPEN_SAME_USER`, `:283-286`), `RFQ_SEALED` (`:322`), `AWARD_EXISTS` (`:358`).
- Duyệt: wf `QUOTE_AWARD` (`:360`); duyệt xong ghi lịch sử giá, báo nhà cung cấp (`:536-550`).
- RFQ **không bắt buộc** trước khi đặt hàng – không có quy tắc "trên X đồng phải có ≥ N báo giá".

### P5. Đơn mua hàng (PO)
- Tạo: `pur.order.manage`. Ba đường: **trực tiếp không cần đề nghị / báo giá** (`App/Purchasing/PurchaseOrders.cs:143-160`); từ quyết định chọn thầu (`:164-176`);
  từ đề nghị (`:179-203`: `PR_NOT_APPROVED` `:185`, `PR_STOCK_ISSUE` `:186`, `PR_NOTHING_TO_SOURCE` `:189`).
- Kiểm (khi tạo và trình lại – `:235-250`): `VENDOR_NOT_APPROVED` (`:346`), `AWARD_NOT_APPROVED` (`:357`), `AWARD_HAS_CONTRACT` (`:362`), `FRAMEWORK_NOT_ACTIVE` (`:375`),
  `FRAMEWORK_EXPIRED` (`:379`), `QTY_EXCEEDS_AWARD` (`:403`), `FRAMEWORK_QTY_EXCEEDED` (`:416`), `QTY_EXCEEDS_REQUEST` (`:429`), `UOM_NOT_BASE` (`:437`),
  `UOM_NO_CONVERSION` (`:441`), `FRAMEWORK_CEILING_EXCEEDED` (`:454`).
- Duyệt: wf `PURCHASE_ORDER` (`:245`). Duyệt xong: ghi **COMMITTED** theo dòng với mã chi phí, **không có WBS** (`:500-509`) → qua `CostPolicyGate`; cập nhật SL đã đặt của đề nghị (`:509`);
  báo thủ kho (`:520-523`).
- Hủy: `WORKFLOW_PENDING` (`:281`), `PO_RECEIVED` (`:289`).

### P6. Giao hàng và nhập kho
- Giao hàng: `PO_NOT_DELIVERABLE` (`App/Purchasing/Deliveries.cs:247,362`), `DELIVERY_HAS_RECEIPT` (`:204`).
- Nhập kho: `inv.stock.post` (`App/Inventory/Inventory.cs:452`); từ PO (`:493-520`: `DELIVERY_CLOSED` `:505`, `PO_FULLY_RECEIVED` `:517`); `PO_NOT_RECEIVABLE` (`:805`);
  nhập vượt PO `QTY_EXCEEDS_PO` (`:706`). **Phiếu nhập không có PO vẫn lập được** (Receipt nằm trong `UserCreatable`, `Dom/Operations.cs:25`).
- Ghi sổ: **người lập tự ghi sổ được**, không qua wf / bốn mắt (`Inventory.cs:561-590`); `PERIOD_CLOSED` (`:571`), `WAREHOUSE_COUNTING` (`:600`), `WAREHOUSE_CLOSED` (`:601`).
- Kiểm tra chất lượng đầu vào: biên bản MATERIAL_INCOMING gắn phiếu nhập đã ghi sổ; FAIL → giữ hàng (`QC_HOLD` `:666`, `QC_QUARANTINE` `:791,825`) – xem `acceptance-settlement-process.md`.

### P7. Xuất kho công trường
- Từ DNC đã duyệt (`Inventory.cs:471-490`: `PR_NOT_STOCK_ISSUE` `:476`, `PR_NOT_APPROVED` `:477`, `PR_FULLY_ISSUED` `:487`); kế thừa kho cấp, dự án, WBS, hạng mục BOQ, mã chi phí.
- **Phiếu xuất tự do không cần đề nghị vẫn lập được** (Issue ∈ `UserCreatable`, `Dom/Operations.cs:25`) – không có cấu hình bắt buộc DNC.
- Khi ghi sổ: `INSUFFICIENT_STOCK` (`:664`), `QC_HOLD` (`:666`), `STOCK_RESERVED` (`:674`), xuất vượt đề nghị `ISSUE_EXCEEDS_REQUEST` (`:696`), tồn không âm ở DB
  (`CK_inv_StockBalance_1`, `mig/V002:2325`).

### P8. Xác nhận sử dụng tại công trường — **chưa có**
- Không có chứng từ xác nhận vật tư đã thi công / đối chiếu với khối lượng nghiệm thu. Xuất kho **chính là** ghi chi phí; hoàn trả từ công trường (ReturnFromSite) ghi giảm theo giá xuất gốc (BAD-006).

### P9. Ghi nhận chi phí
- Xuất / hoàn / hủy hỏng / điều chỉnh có dự án ghi **INCURRED** theo dòng, mã chi phí của dòng, **WBS của đầu phiếu** (`Inventory.cs:712-717`; `Dom/Operations.cs:28`) – qua `CostPolicyGate`.
- Hóa đơn NCC đối chiếu PO / phiếu nhập: `INVOICE_EXCEEDS_PO`, `STOCK_RECEIPT_INVOICED`, `INVOICE_STOCK_LINK_REQUIRED` (`App/Finance/Debts.cs:430,551,598,611`) – xem `contract-process.md` P-thanh toán.

## 2. Ma trận tóm tắt

| Bước | Tạo (quyền) | Duyệt | Ghi sổ chi phí | Có trong hệ thống |
|---|---|---|---|---|
| Kế hoạch / nhu cầu vật tư | – | – | – | **chưa có** (chỉ cảnh báo định mức, kiểm tồn) |
| Đề nghị mua / cấp | `pur.request.create` | wf `PURCHASE_REQUEST` | – | có |
| Kế hoạch mua (phân công) | `pur.order.manage` | trực tiếp | – | có |
| RFQ / chọn NCC | `pur.order.manage` | wf `QUOTE_AWARD` | – | có, không bắt buộc |
| PO | `pur.order.manage` | wf `PURCHASE_ORDER` | COMMITTED (CBS, không WBS) | có |
| Nhập kho | `inv.stock.post` | trực tiếp (người lập ghi sổ) | – | có |
| Xuất kho công trường | `inv.stock.post` | trực tiếp | INCURRED (CBS dòng, WBS đầu phiếu) | có |
| Xác nhận sử dụng | – | – | – | **chưa có** |

## 3. Khoảng trống

| Mã | Mức | Mô tả | Bằng chứng |
|---|---|---|---|
| P-K01 | High | PO trực tiếp không cần đề nghị đã duyệt / báo giá; không có quy tắc cấu hình "PO phải dẫn chiếu DNM đã duyệt" hay "≥ N báo giá trên ngưỡng". | `PurchaseOrders.cs:143-160` |
| P-K02 | High | Ghi sổ nhập / xuất kho không qua duyệt, không bốn mắt; phiếu xuất tự do không cần DNC – chi phí công trường ghi nhận một người. | `Inventory.cs:450-452,561-590`; `Dom/Operations.cs:25` |
| P-K03 | High | Đề nghị mua không kiểm ngân sách; giá trị trình có thể = 0 khi thiếu giá → điều kiện theo số tiền của wf mất tác dụng. | `PurchaseRequests.cs:278,330` |
| P-K04 | High | Chưa có kế hoạch nhu cầu vật tư (dự toán × tiến độ) làm trần cho đề nghị; định mức chỉ cảnh báo. | `PurchaseRequests.cs:31-36` |
| P-K05 | Medium | Cam kết PO không có WBS → phụ thuộc phân bổ; dự án đặt quy tắc thiếu WBS = BLOCK sẽ chặn duyệt PO đến khi phân bổ. | `PurchaseOrders.cs:505-508`; `CostAllocation.cs:544-557` |
| P-K06 | Medium | DNM và DNC dùng chung wf `PURCHASE_REQUEST`, không có trường điều kiện `requestType` / nhóm vật tư để tách tuyến duyệt. | `PurchaseRequests.cs:206` |
| P-K07 | Medium | Chưa có xác nhận sử dụng vật tư tại công trường / đối chiếu hao hụt thực tế với định mức. | không tìm thấy mã |
| P-K08 | Medium | Phiếu nhập không có PO vẫn lập được (nhập ngoài đơn) – không có cấu hình chặn. | `Dom/Operations.cs:25` |
| P-K09 | Low | Vật tư không có phân loại "vật tư chính / phụ" – chỉ nhóm và loại (`CategoryId`, `GroupId`). | `App/Materials/Materials.cs:49-51` |
| P-K10 | Low | Quyền `pur.request.approve` / `pur.order.approve` khai báo nhưng không dùng – dễ hiểu nhầm khi phân quyền. | `Dom/Permissions.cs:139,142` |

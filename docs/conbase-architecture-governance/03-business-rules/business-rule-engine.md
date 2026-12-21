# Business Rule Engine – đánh giá engine điều kiện hiện có và thiết kế mở rộng

Kết luận ngắn: Conbase **đã có** một engine điều kiện an toàn (danh sách trắng trường / toán tử, không ngôn ngữ biểu thức, không thực thi mã) nằm trong engine phê duyệt `wf`.
Nó định tuyến **ai duyệt**, đủ cho nhiều tình huống theo số tiền / dự án / phòng ban, nhưng **chưa** là engine quy tắc nghiệp vụ: chỉ AND, ít trường, không khôi phục phiên bản,
và không chặn được nghiệp vụ ngoài luồng duyệt. Hướng đi: **mở rộng chính engine này**, không dựng engine song song.

## Quy ước

- Bằng chứng `tệp:dòng` theo mã nguồn hiện tại (Đợt 1, Đợt 2; migration tới V113). `App/` = `src/Conbase.Application/`, `Dom/` = `src/Conbase.Domain/`,
  `Infra/` = `src/Conbase.Infrastructure/`, `mig/` = `database/migrations/`.
- Phần §4–§6 là **thiết kế đề xuất**, chưa có mã.

## 1. Engine hiện có

| Thành phần | Mô tả | Bằng chứng |
|---|---|---|
| Mệnh đề | `StepCondition(Field, Operator, Values)`; toán tử eq/ne/gt/ge/lt/le/in (số), eq/ne/in (loại khác) | `App/Workflow/WorkflowConditions.cs:12,39-40` |
| Kết hợp | Danh sách mệnh đề, **AND**; tối đa 10 mệnh đề, 50 giá trị | `:11,24-25,86-91` |
| Trường dựng sẵn | `amount` (number), `projectId` (project), `requesterDepartmentId` (department) | `:27-32` |
| Trường theo loại chứng từ | Handler khai báo `ConditionFields` + `ConditionValuesAsync`; hiện chỉ 2 handler: `overSiteQuantity` (nghiệm thu), `estimateType` (dự toán) | `WorkflowModels.cs:164-179`; `App/Finance/Acceptance.cs:827-831`; `App/Estimates/EstimateReview.cs:116-120` |
| Kiểm tra khi lưu | Trường / toán tử / giá trị phải hợp lệ, chuẩn hóa giá trị, lỗi 400 | `WorkflowConditions.cs:43-83`; `WorkflowService.cs:61-150` |
| Đánh giá | Trên **ảnh chụp giá trị lúc trình** (subject snapshot); thiếu giá trị chỉ thỏa `ne` | `WorkflowService.cs:298-311`; `WorkflowConditions.cs:95-110` |
| Mô tả ngôn ngữ nghiệp vụ | `Describe` sinh câu tiếng Việt ("Giá trị chứng từ ≥ 50.000.000 và Dự án thuộc {A, B}"), lưu `ConditionText` | `WorkflowConditions.cs:113-129`; `Infra/Repositories/WorkflowRepository.cs:103-110` |
| Đồ thị | Nút start / approval / condition / notify / parallel / join / approved / rejected; nhánh điều kiện thử theo thứ tự, khớp đầu tiên, còn lại "else"; tối đa 80 nút, 30 nút duyệt, 10 nhánh | `App/Workflow/WorkflowGraph.cs:9-31,58-60,297-324` |
| Từ chối theo tuyến | Đồ thị đi tới nút `rejected` → không cho trình (`ROUTE_REJECTED`); không có nhánh → `NO_BRANCH` | `WorkflowService.cs:301-304` |
| Chọn định nghĩa | Dự án > chi nhánh > công ty > tenant, rồi `Priority` 0..1000; lọc khoảng tiền trong SQL | `WorkflowService.cs:271-278`; `WorkflowRepository.cs:112-117` |
| Phiên bản | Mỗi lần lưu = phiên bản mới (UPDLOCK), tắt các bản đang chạy cùng mã; phiên duyệt ghim `DefinitionId` | `WorkflowService.cs:35-52,290`; `WorkflowRepository.cs:90-91` |
| Mô phỏng | Chạy thử trên bản nháp / phiên bản / chứng từ có sẵn, không ghi, cảnh báo ngoài khoảng tiền | `WorkflowService.cs:837-980` |
| Nhật ký thay đổi | Audit CREATE (toàn bộ DTO) và DEACTIVATE | `WorkflowService.cs:49,185-197` |
| Lưu trữ | `ConditionJson nvarchar(4000)` + `ConditionText`, `SubjectSnapshotJson`, `GraphJson` (V094), `RouteJson` (V095); `ISJSON` check | `mig/V093:19-25,51-53` |

## 2. Đánh giá theo yêu cầu mục VI

| Yêu cầu | Trạng thái | Ghi chú / bằng chứng |
|---|---|---|
| AND | **Có** | `WorkflowConditions.cs:86-91` |
| OR | **Một phần** | Chỉ "in" trên một trường, hoặc nhiều nhánh đồ thị dẫn tới cùng đích (khớp đầu tiên). Không có OR giữa các trường trong một điều kiện bước. |
| Nhóm điều kiện lồng | **Chưa có** | Danh sách phẳng. |
| Độ ưu tiên | **Một phần** | `Priority` cấp định nghĩa + thứ tự nhánh; không có ưu tiên giữa các quy tắc độc lập. |
| Điều kiện vai trò | **Chưa có** | Vai trò chỉ dùng làm người duyệt (`WorkflowService.cs:25`), không làm điều kiện (vai trò người trình). |
| Điều kiện giá trị | **Có** | `amount`, Min/Max định nghĩa, `MinAmount` bước. Giá trị DNM có thể = 0 khi thiếu giá (`App/Purchasing/PurchaseRequests.cs:278,330`). |
| Điều kiện trạng thái | **Chưa có** | Không có trường trạng thái chứng từ / dự án. |
| Điều kiện dự án | **Có** | `projectId`, phạm vi dự án của định nghĩa. |
| Điều kiện loại công trình | **Chưa có** | Dự án không có thuộc tính loại công trình làm trường. |
| Điều kiện hợp đồng | **Chưa có** | Không có `contractType` / chiều / giá trị HĐ gốc. |
| Điều kiện thời gian | **Chưa có** | Không có ngày trình, ngày chứng từ, hạn. |
| Phiên bản | **Có** | Lưu = bản mới; phiên chạy ghim bản. |
| Kiểm tra trước khi áp dụng | **Có** | Validate khi lưu + mô phỏng. |
| Nhật ký thay đổi | **Một phần** | Audit đủ DTO nhưng không diff giữa phiên bản. |
| Quay về phiên bản trước | **Chưa có** | Không có API khôi phục / kích hoạt lại (`Api/Controllers/BusinessControllers.cs:98-130`); web chỉ xem bản cũ (`web/src/pages/admin/WorkflowConfigPage.tsx:41,52,57`; thiết kế lưu "phiên bản mới" `WorkflowDesignerPage.tsx:255,287`). |
| Mô tả bằng ngôn ngữ nghiệp vụ | **Có** | `Describe` / `ConditionText`. |
| Chặn nghiệp vụ ngoài luồng duyệt | **Chưa có** | Điều kiện chỉ định tuyến duyệt. Ngoại lệ hẹp: `ROUTE_REJECTED` chặn **trình** chứng từ, không chặn tạo chứng từ khác. |
| Phạm vi chi nhánh | **Một phần** | 25/26 lần trình truyền `BranchId = null`; chỉ `Projects.cs:225-226`. |

## 3. Giới hạn SQL Server 2014

- Không dùng `OPENJSON`, `JSON_VALUE`, `JSON_QUERY`: `Infra/Data/LegacyMigrationRewriter.cs:10-11,25,52,65` chặn các hàm này và đổi `ISJSON` thành `dbo.ConbaseIsJson`;
  tham số danh sách chuyển JSON → XML (`Infra/Data/SqlCompat.cs:10-44`); tránh `JSON_VALUE` ở tầng dịch vụ (`Infra/Services/CoreServices.cs:180-200`).
- Hệ quả thiết kế: **lưu quy tắc dạng JSON trong `nvarchar`, đánh giá hoàn toàn trong C#**; SQL chỉ lọc cột vô hướng (loại chứng từ, phạm vi, khoảng tiền, `IsActive`).
  Không viết truy vấn lọc theo nội dung JSON. Giữ giới hạn kích thước (`nvarchar(4000)` cho điều kiện bước; đồ thị dùng cột riêng).

## 4. Thiết kế mở rộng (đề xuất)

### 4.1 Nhóm điều kiện AND/OR (tương thích ngược)
```json
{ "op": "AND", "items": [
    { "field": "amount", "operator": "gt", "values": ["500000000"] },
    { "op": "OR", "items": [
        { "field": "materialClass", "operator": "eq", "values": ["MAIN"] },
        { "field": "materialCategoryId", "operator": "in", "values": ["12", "15"] } ] } ] }
```
- Mảng phẳng cũ = nhóm AND (đọc được không cần migration dữ liệu). Giới hạn độ sâu 3, tổng mệnh đề 30. `Validate`, `Evaluate`, `Describe` đệ quy
  ("… và (Nhóm vật tư = Vật tư chính hoặc Loại vật tư thuộc {…})"). Thêm toán tử `between`, `contains_any` cho danh sách giá trị nhiều dòng.

### 4.2 Trường điều kiện mới (handler khai báo, không đổi lõi)
| Trường | Loại chứng từ | Nguồn |
|---|---|---|
| `requestType` (PURCHASE / STOCK_ISSUE) | `PURCHASE_REQUEST` | `pur.PurchaseRequest.RequestType` |
| `materialClass`, `materialCategoryId`, `containsMainMaterial` | `PURCHASE_REQUEST`, `PURCHASE_ORDER` | cần thuộc tính "nhóm vật tư chính" trên vật tư (hiện chỉ `CategoryId`, `GroupId` – `App/Materials/Materials.cs:49-51`) |
| `contractType`, `direction`, `variationPct` | `CONTRACT`, `VARIATION`, `PAYMENT_CLAIM`, `FINAL_SETTLEMENT` | `ctr.Contract` |
| `acceptanceType` | `ACCEPTANCE` | WORK/STAGE/SUBCONTRACTOR/INVESTOR |
| `workType` (loại công trình) | mọi loại gắn dự án | cần thuộc tính dự án mới |
| `requesterRoleId` | mọi loại (dựng sẵn) | vai trò người trình |
| `submitDate`, `documentDate`, `daysToDeadline` | mọi loại (dựng sẵn) | thời điểm trình |
| `budgetOverrunPct` | `PURCHASE_REQUEST`, `PURCHASE_ORDER`, `CONTRACT` | sổ cái + ngân sách hiện hành |

### 4.3 Quy tắc điều kiện trước (precondition) – cùng engine, ngoài luồng duyệt
- Bảng `wf.BusinessRule` (đề xuất): `DocumentType`, `Action` (CREATE / SUBMIT / POST / APPROVE_FINAL), phạm vi (công ty / chi nhánh / dự án), `ConditionJson` (cùng ngữ pháp 4.1),
  `Effect` (BLOCK / WARN / REQUIRE_LINK), `Message`, `Version`, `IsActive`, `Priority`.
- Dịch vụ chứng từ gọi `IBusinessRuleGate.CheckAsync(documentType, action, subject)` tại các điểm đã có (vd. `PurchaseOrders.cs:143-160` tạo PO; `Inventory.cs:561` ghi sổ),
  dùng **cùng** `ConditionValuesAsync` của handler để lấy giá trị. Lỗi trả `BUSINESS_RULE_BLOCKED` kèm mô tả ngôn ngữ nghiệp vụ.
- Quy tắc lõi (`core-business-rules.md`) không biểu diễn bằng bảng này và không tắt được bằng nó.

### 4.4 Phiên bản, khôi phục, nhật ký
- API `POST /workflow/definitions/{id}/restore`: chép phiên bản cũ thành **phiên bản mới** (không kích hoạt lại bản cũ – giữ chuỗi phiên bản bất biến), qua `ValidateDefinitionAsync`.
- Audit lưu diff (bước / điều kiện / người duyệt thêm – bớt – đổi) bên cạnh DTO đầy đủ; màn hình so sánh hai phiên bản.
- Mô phỏng hàng loạt: chạy phiên bản mới trên N chứng từ gần nhất, báo khác biệt tuyến so với phiên bản đang chạy trước khi kích hoạt.

### 4.5 Tiền đề bắt buộc
1. Truyền `BranchId` của dự án ở mọi lần trình (25 điểm gọi).
2. Giá trị trình DNM không được 0 khi còn dòng chưa có giá (cảnh báo hoặc chặn theo quy tắc 4.3).
3. Gói định nghĩa mặc định khi khởi tạo tenant (K-01) để mọi chứng từ có tuyến duyệt hợp lệ.

## 5. Ví dụ: "Dự án A, đề nghị mua > 500 triệu, vật tư chính → GĐ dự án → GĐ điều hành → mới được tạo PO"

| Thành phần quy tắc | Hôm nay | Cách làm / thiếu gì |
|---|---|---|
| Dự án A | **Có** | Định nghĩa `PURCHASE_REQUEST` với `ProjectId = A` (hoặc điều kiện `projectId eq A`). |
| > 500 triệu | **Có, có rủi ro** | `MinAmount = 500.000.001` hoặc điều kiện `amount gt 500000000`. Rủi ro: giá trị DNM = Σ SL × đơn giá dự kiến, có thể 0 khi thiếu giá (`PurchaseRequests.cs:278,330`). |
| Vật tư chính | **Chưa có** | Vật tư không có phân loại "chính"; handler DNM không khai báo trường điều kiện. Cần 4.2 (`containsMainMaterial`). Tạm thời: không biểu diễn được. |
| Chỉ áp dụng cho đề nghị **mua** | **Chưa có** | DNC dùng chung loại chứng từ; cần trường `requestType`. |
| GĐ dự án → GĐ điều hành | **Có** | Bước 1: kiểu `PROJECT_MANAGER` (hoặc ROLE "GĐ dự án"); bước 2: ROLE "GĐ điều hành"; chế độ ANY. |
| Mới được tạo PO | **Một phần** | PO **từ DNM** đòi DNM đã duyệt (`PR_NOT_APPROVED`, `PurchaseOrders.cs:185`). Nhưng PO **trực tiếp** không cần DNM (`:143-160`) → quy tắc bị vượt qua. Cần 4.3: quy tắc CREATE trên `PURCHASE_ORDER` "dự án A và có vật tư chính và giá trị > 500 triệu ⇒ REQUIRE_LINK DNM đã duyệt". |
| Chi nhánh (nếu định nghĩa theo chi nhánh) | **Chưa có** | `BranchId = null` khi trình DNM. |

**Kết luận:** biểu diễn được **một phần** – phần định tuyến theo dự án + ngưỡng tiền + hai cấp duyệt làm được hôm nay; phần "vật tư chính", tách DNM/DNC và "chặn tạo PO" chưa làm được.
Cần: (1) thuộc tính phân loại vật tư chính, (2) trường điều kiện `requestType` / `containsMainMaterial` cho handler DNM, (3) quy tắc điều kiện trước cho tạo PO, (4) chặn giá trị 0.

## 6. Khoảng trống của engine

| Mã | Mức | Mô tả |
|---|---|---|
| RE-K01 | High | Không chặn được nghiệp vụ ngoài luồng duyệt (tạo PO trực tiếp, ghi sổ kho, tạm ứng). |
| RE-K02 | High | Chỉ 2/26 loại chứng từ có trường điều kiện riêng; thiếu loại vật tư, loại hợp đồng, loại nghiệm thu, vai trò, thời gian. |
| RE-K03 | High | Phạm vi chi nhánh không hoạt động cho 25/26 loại chứng từ. |
| RE-K04 | Medium | Không có OR / nhóm lồng trong một điều kiện. |
| RE-K05 | Medium | Không khôi phục phiên bản trước; audit không có diff. |
| RE-K06 | Low | Ưu tiên chỉ ở cấp định nghĩa. |

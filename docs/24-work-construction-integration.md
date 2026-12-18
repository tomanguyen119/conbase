# 24. Quản lý công việc – Phase 6: tích hợp xây dựng

> Liên kết công việc (`prj.ProjectTask`) với các bản ghi nghiệp vụ có sẵn (hiện trường, chất lượng, an toàn, nhật ký, tiến độ, hợp đồng,
> BOQ, mua hàng, nghiệm thu); tạo công việc từ bản ghi; đề xuất cập nhật tiến độ WBS **qua luồng báo cáo tiến độ + xác nhận có sẵn**;
> thông báo một lần khi bản ghi liên kết đổi trạng thái. Migration `V089__work_management_links.sql`.
> Tổng quan Quản lý công việc: `docs/20-work-management.md`.

## 1. Nguyên tắc

- **Không trùng lặp dữ liệu.** Chỉ thêm một bảng liên kết chung `prj.TaskLink` (công việc ↔ bản ghi). Không sao chép tiêu đề/trạng thái của
  bản ghi; mọi thông tin hiển thị được đọc trực tiếp từ bảng gốc tại thời điểm xem.
- **Không có WBS thứ hai.** Công việc gắn WBS bằng cột có sẵn `prj.ProjectTask.WbsItemId` (chọn trong form công việc, chỉ hạng mục đang dùng
  của cùng dự án).
- **Tiến độ % của công việc không bao giờ tự cập nhật tiến độ vật lý.** Tiến độ WBS chỉ đổi khi một báo cáo tiến độ (`ops.ProgressEntry`)
  được người có quyền `ops.progress.verify` (không phải người lập) xác nhận – đúng luồng hiện có. Phase 6 chỉ *đề xuất* (tạo báo cáo nháp
  hoặc đã gửi), không bỏ qua bước xác nhận.
- **Phạm vi tenant/công ty/dự án lấy từ người đăng nhập**, không từ dữ liệu client. Bản ghi liên kết phải cùng tenant, cùng công ty, **cùng
  dự án** với công việc, chưa bị xóa, và người dùng phải có quyền xem loại bản ghi đó.

## 2. Loại bản ghi được liên kết (danh sách trắng)

| EntityName | Tên hiển thị | Quyền xem bản ghi | Cho phép "Tạo công việc" khi trạng thái | Thông báo khi chuyển sang |
|---|---|---|---|---|
| `ops.FieldIssue` | Vấn đề hiện trường | `prj.project.view` + phạm vi dự án | OPEN, IN_PROGRESS | RESOLVED, VERIFIED, CANCELLED, bị xóa |
| `ops.NonConformance` | Báo cáo không phù hợp (NCR) | như trên | OPEN, IN_PROGRESS | CLOSED, bị xóa |
| `ops.QualityInspection` | Kiểm tra chất lượng | như trên | – (chỉ liên kết) | PASS, FAIL, CONDITIONAL, bị xóa |
| `ops.SafetyRecord` | Hồ sơ an toàn | như trên | OPEN | CLOSED, bị xóa |
| `ops.SiteDiary` | Nhật ký công trường | như trên | – | CONFIRMED, bị xóa |
| `ops.ProgressEntry` | Báo cáo tiến độ | như trên | – | VERIFIED, REJECTED, bị xóa |
| `ctr.Contract` | Hợp đồng | `ctr.contract.view` | – | ACTIVE, SUSPENDED, COMPLETED, TERMINATED, CANCELLED, bị xóa |
| `ctr.Obligation` | Nghĩa vụ hợp đồng | `ctr.contract.view` | OPEN | DONE, WAIVED, bị xóa (cả khi hợp đồng bị xóa) |
| `est.BoqItem` | Hạng mục BOQ | `est.boq.view` | – | bị xóa |
| `pur.PurchaseRequest` | Đề nghị mua | `pur.request.view` | APPROVED, PARTIALLY_ORDERED, ORDERED (chờ giao hàng) | APPROVED, REJECTED, ORDERED, CANCELLED, CLOSED, bị xóa |
| `pur.PurchaseOrder` | Đơn mua hàng | `pur.order.view` | APPROVED, SENT, PARTIALLY_RECEIVED | APPROVED, PARTIALLY_RECEIVED, RECEIVED, CANCELLED, CLOSED, bị xóa |
| `acp.Acceptance` | Biên bản nghiệm thu | `acp.acceptance.view` | DRAFT, PENDING_APPROVAL, REJECTED | APPROVED, REJECTED, CANCELLED, bị xóa |

Danh sách nằm ở `TaskLinkValues.Targets` (`src/Conbase.Application/Work/WorkLinks.cs`) và ràng buộc `CK_prj_TaskLink_Entity` của V089; thêm
loại mới phải sửa cả hai (một migration mới). Câu truy vấn đọc mỗi loại nằm trong `WorkLinkRepository.Sources`.

## 3. Chức năng

### 3.1 Liên kết công việc ↔ bản ghi
- Tab **Liên kết** trong chi tiết công việc: danh sách bản ghi liên kết (loại, quan hệ, số, nội dung, trạng thái, hạn). Bản ghi người xem
  không có quyền xem chỉ hiện "Bạn không có quyền xem bản ghi này." (không lộ số/nội dung); bản ghi đã xóa hiện "Bản ghi đã bị xóa."
- Thêm liên kết: chọn loại (chỉ các loại người dùng được xem), tìm theo số/nội dung trong **dự án của công việc** (tối đa 20 kết quả), bấm
  **Liên kết**. Liên kết trùng → trả về kết quả hiện có (không lỗi, không tạo thêm). Tối đa 50 liên kết/công việc.
- Ai được thêm/bỏ: người tham gia công việc (người thực hiện/thành viên) hoặc người quản lý công việc của dự án; công việc phải đang mở
  (`TASK_CLOSED` nếu đã hoàn thành/hủy). Liên kết loại **Đề xuất tiến độ** không bỏ được (`LINK_PROTECTED`) vì là dấu vết của đề xuất.
- Quan hệ (`LinkKind`): `RELATED` (liên quan, do người dùng thêm), `SOURCE` (công việc được tạo từ bản ghi), `PROGRESS` (công việc nằm
  trong một đề xuất tiến độ).

### 3.2 Công việc trên màn hình của bản ghi
Khối **Công việc liên quan** (chỉ hiện với người có `prj.task.view`; chỉ liệt kê công việc người đó được xem, bỏ công việc đã xóa):
- Hộp thoại vấn đề hiện trường (tab **Hiện trường** của dự án).
- Chi tiết biên bản nghiệm thu.
- Tab **Công việc** trong chi tiết đề nghị mua và đơn mua hàng.
- Nút **Công việc** trên từng dòng NCR (tab chất lượng của dự án) và từng nghĩa vụ hợp đồng (mở hộp thoại).

### 3.3 Tạo công việc từ bản ghi
- Nút **Tạo công việc** chỉ hiện khi: người dùng có `prj.task.manage` trong dự án, bản ghi có dự án, và trạng thái bản ghi cho phép (bảng
  mục 2). Nếu không, khối hiển thị lý do.
- Form điền sẵn từ bản ghi: tên ("Khắc phục …", "Thực hiện nghĩa vụ …", "Theo dõi giao hàng …", nghiệm thu …), mức ưu tiên theo mức độ
  (Nghiêm trọng → Khẩn; Cao/Lớn → Cao), người phụ trách bản ghi, hạn của bản ghi, hạng mục WBS nếu bản ghi có. Người dùng sửa được trước khi lưu.
- **Không tạo trùng:** mỗi lần mở form sinh một `clientRequestId` (8–64 ký tự `A-Z a-z 0-9 _ -`). Gửi lại cùng mã (bấm đúp, thử lại sau lỗi
  mạng) trả về đúng công việc đã tạo; chỉ mục duy nhất `(TenantId, ClientRequestId)` chặn cả khi gửi song song. Dùng lại mã cho bản ghi
  khác → 409 `CLIENT_REQUEST_REUSED`.
- **Nguyên tử:** tạo công việc + liên kết `SOURCE` + nhật ký `CREATE_FROM` trong một giao dịch; lỗi kiểm tra dữ liệu không để lại liên kết.
- Công việc tạo ra dùng đúng luồng tạo công việc có sẵn (số CV, quy trình, thông báo giao việc, quyền).

### 3.4 Đề xuất cập nhật tiến độ WBS (theo quy tắc)
- Quy tắc duy nhất hiện có: `ALL_LINKED_TASKS_DONE` – mọi công việc (không tính công việc đã hủy/đã xóa) gắn với một hạng mục WBS **lá**,
  **đang dùng** đều đã hoàn thành; hạng mục chưa đạt 100% đã xác nhận và chưa có báo cáo tiến độ đang chờ.
- Khi đủ điều kiện, tab **Liên kết** của công việc hiện khối "Hạng mục WBS …" với nút **Đề xuất cập nhật khối lượng/tiến độ** (tiến độ lũy kế
  đề xuất, mặc định 100%; ngày báo cáo; ghi chú; tùy chọn "Gửi xác nhận ngay"). Người đề xuất cần quyền lập báo cáo tiến độ
  (`ops.diary.manage`) trong dự án.
- Kết quả: một `ops.ProgressEntry` **nháp** hoặc **đã gửi** qua `ConstructionService.CreateProgressAsync`/`SubmitProgressAsync` (ghi chú liệt kê
  số công việc), cộng liên kết `PROGRESS` từ từng công việc tới báo cáo, nhật ký `PROPOSE_PROGRESS`. Tiến độ WBS **không đổi** cho đến khi
  người có `ops.progress.verify` (khác người lập) xác nhận trong màn hình tiến độ hiện có. Đề xuất lại khi đang có báo cáo chờ → 422
  `PROPOSAL_NOT_READY`.

### 3.5 Thông báo khi bản ghi liên kết đổi trạng thái
- Job nền `TaskLinkWatchScheduler` (mỗi 15 phút, bắt đầu sau 3 phút) đọc trạng thái hiện tại của bản ghi liên kết với công việc **đang mở**;
  khi trạng thái đổi sang một trạng thái trong cột "Thông báo khi chuyển sang" (hoặc bản ghi bị xóa), gửi **một** thông báo cho người thực
  hiện và thành viên công việc: "`{Số CV}`: `{Loại}` liên kết chuyển sang “`{trạng thái}`”" / "… đã bị xóa". Không đưa số/nội dung bản ghi vào
  thông báo (người nhận có thể không có quyền xem bản ghi).
- Chống trùng: `NotifyOnceAsync` với khóa `tasklink:{LinkId}:{SeenChanges+1}:{Status}`; trạng thái đã thấy (`LastSeenStatus`, `SeenChanges`)
  được ghi sau mỗi lần xử lý, kể cả khi không cần thông báo. Lần chạy đầu sau khi liên kết chỉ ghi nhận trạng thái, không thông báo.

## 4. Phân quyền
Không thêm quyền mới. Dùng `prj.task.view` / `prj.task.manage` (+ phạm vi dự án) cho công việc và quyền xem có sẵn của từng loại bản ghi
(mục 2); đề xuất tiến độ dùng `ops.diary.manage`, xác nhận dùng `ops.progress.verify` có sẵn. Bản ghi ngoài phạm vi hoặc không có quyền xem
→ 404 (không lộ sự tồn tại); bản ghi khác dự án với công việc → 400.

## 5. Hạn chế / chưa làm (ghi trung thực)
- Biên bản nghiệm thu trong Conbase không có danh sách lỗi/khiếm khuyết riêng → "Tạo công việc" được mở cho biên bản ở trạng thái Nháp/Chờ
  duyệt/Bị từ chối, không theo từng lỗi.
- Chỉ có một quy tắc đề xuất (`ALL_LINKED_TASKS_DONE`), chỉ cho hạng mục WBS lá; chưa có màn hình cấu hình quy tắc, chưa đề xuất theo khối
  lượng BOQ.
- Thông báo đổi trạng thái dựa trên job quét định kỳ (trễ tối đa ~15 phút), không móc vào từng module; các thay đổi trung gian giữa hai lần
  quét chỉ được báo trạng thái cuối.
- Hạng mục BOQ không thuộc dự án (BOQ dự thầu chưa gắn dự án) không liên kết được.
- Ô chọn người thực hiện trong form "Tạo công việc" hiển thị "Người phụ trách bản ghi" thay vì tên (dữ liệu điền sẵn chỉ có mã người dùng).

## 6. Kiểm thử
- Tích hợp: `tests/Conbase.Tests/Integration/WorkLinkTests.cs` (4 kịch bản: khác dự án/tenant, bản ghi ẩn, xóa/đóng công việc; tạo từ bản
  ghi điền sẵn, nguyên tử, song song không trùng; đề xuất tiến độ chỉ qua xác nhận; thông báo một lần kể cả khi job chạy lại).
- Vitest: `web/src/__tests__/workLinks.test.tsx` (6 ca).
- E2E: `web/e2e/work-links.e2e.cjs` (desktop + điện thoại).
- Rollback: đã thử trên bản sao DB dev.

## Ghi chú để gộp vào tài liệu chung

### docs/03 (CSDL)
> **prj.TaskLink** (V089) – liên kết công việc ↔ bản ghi nghiệp vụ. Cột: `Id`, `TenantId`, `CompanyId`, `ProjectId`, `TaskId` (FK
> `prj.ProjectTask`), `EntityName` (danh sách trắng 12 loại, CHECK `CK_prj_TaskLink_Entity`), `EntityId`, `LinkKind` (`RELATED`/`SOURCE`/
> `PROGRESS`), `ClientRequestId` (chống tạo trùng khi "Tạo công việc"), `LastSeenStatus`, `LastSeenAt`, `SeenChanges` (trạng thái bản ghi đã
> thông báo), `CreatedAt`, `CreatedBy`, `RowVersion`. Duy nhất `(TaskId, EntityName, EntityId)`; duy nhất có lọc `(TenantId, ClientRequestId)`;
> chỉ mục `(TenantId, EntityName, EntityId)` cho màn hình bản ghi. Không sao chép dữ liệu bản ghi; không phải WBS thứ hai (WBS vẫn là
> `prj.ProjectTask.WbsItemId` → `prj.WbsItem`).

### docs/05 (bảo mật)
> Liên kết công việc ↔ bản ghi (V089): tenant/công ty lấy từ người đăng nhập; bản ghi phải cùng tenant, công ty và **cùng dự án** với công
> việc. Người dùng phải có quyền xem loại bản ghi (quyền có sẵn của module) và phạm vi dự án, nếu không trả 404; bản ghi ẩn hiển thị không
> kèm số/nội dung. Không thêm quyền mới. Tiến độ vật lý chỉ đổi qua xác nhận `ops.progress.verify` (bốn mắt) – đề xuất từ công việc chỉ tạo
> báo cáo tiến độ. Thông báo đổi trạng thái không chứa số/nội dung bản ghi. Nhật ký: `LINK`, `UNLINK`, `CREATE_FROM` (trên công việc),
> `PROPOSE_PROGRESS` (trên báo cáo tiến độ).

### docs/06 (API)
> **Liên kết công việc (V089)** – tiền tố `/api/work`:
> - `GET link-types` – các loại bản ghi, người dùng có xem được không, trạng thái cho phép tạo công việc.
> - `GET tasks/{id}/links` – liên kết + đề xuất WBS của công việc.
> - `GET tasks/{id}/link-candidates?entityName=&search=` – tìm bản ghi cùng dự án (≤ 20); 403 nếu không có quyền xem loại.
> - `POST tasks/{id}/links` `{entityName, entityId}` – thêm (trùng → trả kết quả hiện có). Lỗi: 400 khác dự án/loại không hợp lệ, 404 không
>   thấy/không quyền, 422 `TASK_CLOSED`/`TOO_MANY_LINKS`.
> - `DELETE tasks/{id}/links/{linkId}` – bỏ liên kết (422 `LINK_PROTECTED` với liên kết đề xuất tiến độ).
> - `GET records/{entityName}/{entityId}/tasks` – công việc của bản ghi + bản nháp "Tạo công việc".
> - `POST records/{entityName}/{entityId}/tasks` `{clientRequestId, title, description, priority, assigneeUserId, wbsItemId, startDate, dueDate,
>   estimatedHours, reminderAt, requiresApproval}` – tạo công việc từ bản ghi (cần `prj.task.manage`; lặp cùng `clientRequestId` → cùng công
>   việc; 409 `CLIENT_REQUEST_REUSED`; 422 `FOLLOW_UP_NOT_ALLOWED`).
> - `GET wbs-proposals?projectId=` – hạng mục WBS có công việc gắn và trạng thái đề xuất.
> - `POST wbs-proposals` `{projectId, wbsItemId, entryDate, progressPercent, note, submit}` – tạo báo cáo tiến độ đề xuất (201; cần
>   `ops.diary.manage`; 422 `PROPOSAL_NOT_READY`).

### docs/07 (màn hình)
> - Chi tiết công việc: tab **Liên kết** (danh sách bản ghi liên kết, tìm & liên kết, bỏ liên kết, khối đề xuất cập nhật tiến độ WBS).
> - Form công việc: ô **Hạng mục WBS** (hạng mục đang dùng của dự án).
> - Khối **Công việc liên quan** + nút **Tạo công việc**: hộp thoại vấn đề hiện trường, chi tiết biên bản nghiệm thu, tab **Công việc** của đề
>   nghị mua và đơn mua hàng; nút **Công việc** trên từng dòng NCR và nghĩa vụ hợp đồng.

### docs/08 (triển khai / rollback / giới hạn)
> - V089 tạo bảng `prj.TaskLink` (idempotent). Rollback `database/rollback/V089__work_management_links.down.sql`: **từ chối** (THROW 50089,
>   không thay đổi gì) khi bảng có dòng; nếu trống thì xóa bảng. Sau đó xóa dòng 89 trong `dbo.SchemaVersion` và triển khai lại bản ứng dụng
>   trước V089. Đã thử trên bản sao DB dev: lên lại, xuống bị chặn khi có dữ liệu, xuống khi trống, xuống lại, lên lại.
> - Job nền mới `TaskLinkWatchScheduler` (15 phút/lần).
> - Giới hạn: xem mục 5 của `docs/24-work-construction-integration.md`.

# CONBASE WORK MANAGEMENT – Audit kiến trúc (Phase 0)

> Ngày: 18/12/2026 · Phạm vi: mã nguồn `src/`, `web/src/`, `database/migrations` V001–V083, `docs/`.
> Mục tiêu: xác định cái **đã có** để tái sử dụng, cái **thiếu** cần xây, và cách gắn **Quản lý công việc** vào Conbase mà không tạo bảng/chức năng trùng.
> Ràng buộc: không bảng trùng; không WBS thứ hai; không API giả lập; không sao chép giao diện/mã/thương hiệu sản phẩm khác; mọi thay đổi CSDL có migration + rollback.

## 1. Kiến trúc hiện tại (tóm tắt)

| Tầng | Thực tế |
|---|---|
| Backend | .NET 8, Clean Architecture (`Domain` → `Application` → `Infrastructure` → `Api`), Dapper (không EF), `RepositoryBase` (QueryAsync/ScalarAsync/ExecAsync), lỗi chuẩn (400/401/403/404/409/422) |
| CSDL | SQL Server, schema theo module (`core, prj, ops, wf, doc, rpt, ai, …`), migration tự chạy (`dbo.SchemaVersion`, checksum), rollback ở `database/rollback` |
| Bảo mật | JWT + refresh cookie, tenant lấy từ token (`tid`) – từ V083 doanh nghiệp đăng nhập theo **đường link**; RBAC `module.feature.action` + phạm vi dữ liệu (TENANT/COMPANY/BRANCH/DEPARTMENT/PROJECT/ASSIGNED_PROJECTS/OWN); `EnsureProjectAccessAsync` → 404 khi ngoài phạm vi |
| Đồng thời | Mọi bảng có `rowversion`; DTO trả `rowVersion` base64; `UPDATE … WHERE RowVersion=@rv` → 0 dòng = 409 `CONCURRENCY_CONFLICT` |
| Kiểm toán | `IAuditService.WriteAsync(action, entity, id, before, after)` → `core.AuditLog` |
| Quy trình duyệt | `wf.*` nhiều bước (V081): `IWorkflowDocumentHandler`, người duyệt ROLE/USER/PROJECT_MANAGER/DEPARTMENT_HEAD/REQUESTER_MANAGER/PARENT_DEPARTMENT_HEAD, bỏ qua trùng người, SLA + nhắc |
| Thông báo | `INotificationService.NotifyAsync` → `core.Notification` (trong ứng dụng), email qua `core.OutboxMessage` + `OutboxDispatcher` |
| Job nền | `BackgroundService` + `JobOptions`, chạy dưới `SystemActor` đúng tenant, `RunOnceAsync` cho test |
| Báo cáo | Report Studio: view `rpt.vw_*` + `rpt.DataSource/Field/Join`, quyền nguồn + phạm vi người xem |
| AI | AI OS (`AiTool`, `ai.ActionProposal` – AI đề xuất, người xác nhận), trợ lý (`AiToolbox`) |
| Frontend | React + TS + Tailwind, react-query, zustand, design system riêng (Button, Field, Modal/drawer, Tabs, Toast…), menu `navigation.ts` (≤ 10 mục/nhóm, có test) |

## 2. Bản đồ chức năng

| Chức năng | Đã có | Chưa có | Cần mở rộng | Module hiện tại |
|---|---|---|---|---|
| Project | Dự án, thành viên dự án + vai trò, phạm vi dữ liệu theo dự án, trang chi tiết nhiều tab | – | Tab “Công việc” trong dự án | `prj.Project`, `prj.ProjectMember`, `ProjectService`, `modules/projects` |
| Task | Bảng `prj.ProjectTask` (tiêu đề, mô tả, người thực hiện, hạn, ưu tiên, trạng thái cố định, WBS, rowversion) – **chưa có service/API/UI**, chỉ được đếm ở dashboard/dự án. `tnd.TenderTask` (checklist hồ sơ thầu), `ops.FieldIssue` (sự cố hiện trường) là nghiệp vụ riêng | Service, API, UI; mã công việc; ngày bắt đầu/kết thúc kế hoạch & thực tế; tiến độ %; giờ ước tính; vai trò (cộng tác/theo dõi/duyệt); checklist; quy trình trạng thái cấu hình; lịch sử trạng thái; nhắc việc | **Mở rộng `prj.ProjectTask`** (không tạo bảng task mới) | `prj` |
| Subtask | – | Quan hệ cha–con | Cột `ParentTaskId` trên `prj.ProjectTask` (cùng dự án, không vòng) | `prj` |
| Gantt | Lịch WBS: `prj.WbsItem` (kế hoạch/thực tế, mốc), `prj.WbsDependency` (FS/SS/FF/SF + lag), baseline `prj.WbsBaseline/Item`, CPM `FourDEngine.CriticalPath` (có phát hiện vòng), Gantt **chỉ đọc** ở cổng khách hàng | Gantt nội bộ có kéo/giãn, phụ thuộc giữa công việc, baseline cho công việc, dự báo | Gantt dùng **WBS hiện có** làm khung + công việc gắn WBS; thêm phụ thuộc công việc; mở rộng baseline item cho công việc; tách CPM thành engine dùng chung | `prj.Wbs*`, `BimEngines.FourDEngine`, `ClientViews.ProgressGantt` |
| Kanban | Kanban cơ hội CRM (kéo thả HTML5 + menu bàn phím WCAG 2.5.7) | Kanban công việc theo trạng thái cấu hình, giới hạn WIP, kiểm tra chuyển trạng thái phía server | Tái dùng mẫu tương tác của `OpportunityKanban` | `web/src/pages/crm/OpportunityKanban.tsx` |
| Calendar | – (chỉ có biểu tượng) | Lịch tháng/tuần cho công việc, mốc | Xây mới phía UI, dữ liệu từ API công việc + `prj.Milestone` | – |
| Workload | Nhân sự HrOnline (`core.HrEmployee`), thành viên dự án, phòng ban | Năng lực (giờ/ngày), tải theo người/tuần | Tính từ giờ ước tính của công việc; năng lực lấy cấu hình mặc định, **không sao chép** dữ liệu HrOnline (chỉ tham chiếu `EmployeeRef`); ngày nghỉ từ HrOnline: chưa có API → khoảng trống | `core.HrEmployee`, `prj.ProjectMember` |
| Timesheet | **Không có** (chỉ `fin.LaborCostImport` = chi phí lương, `ops.SiteDiaryManpower` = số người) | Ghi giờ theo công việc, trình duyệt | Bảng mới `prj.TimeEntry` (không trùng: chưa bảng nào lưu giờ), duyệt qua `wf` (document type mới), **không tự ghi giờ** | – |
| Notification | `core.Notification`, mẫu, outbox email, nhắc SLA chống lặp bằng bộ đếm | Chống trùng khi thử lại | Thêm khóa chống trùng (`DedupKey` + unique có lọc) vào `core.Notification`, tham số tùy chọn của `NotifyAsync` | `INotificationService`, `CoreServices.cs` |
| Approval | Engine `wf` nhiều bước | Duyệt hoàn thành công việc / bảng giờ | Thêm document type `TASK_COMPLETION`, `TIMESHEET` + handler | `WorkflowService` |
| Reporting | Report Studio, `rpt.vw_WbsItem`, `rpt.vw_FieldIssue` | Nguồn dữ liệu công việc/giờ | Thêm `rpt.vw_ProjectTask`, `rpt.vw_TimeEntry` + DataSource/Field/Join, mẫu dashboard – **không** xây trình tạo báo cáo mới | `rpt.*` |

## 3. Thành phần tái sử dụng

| Thành phần | Dùng cho |
|---|---|
| `prj.ProjectTask` | Thực thể công việc (mở rộng cột) |
| `prj.WbsItem`, `prj.WbsDependency`, `prj.WbsBaseline(Item)`, `prj.Milestone` | Khung Gantt, mốc, baseline (WBS duy nhất) |
| `FourDEngine.CriticalPath` | Đường găng (tách thành engine lịch dùng chung cho WBS + công việc) |
| `doc.Document/Version/Link` + `DocumentService.StoreAttachmentAsync` | Tệp đính kèm công việc (`EntityName='ProjectTask'`) |
| `INotificationService` + `core.Notification` | Thông báo giao việc, nhắc hạn, @nhắc tên |
| `wf` engine | Duyệt hoàn thành công việc, duyệt bảng giờ |
| `IAuthorizationService.GetProjectScopeAsync/EnsureProjectAccessAsync` | Phạm vi dữ liệu công việc theo dự án |
| `INumberingService` | Mã công việc `CV-YYYY-00001` |
| `IAuditService` | Nhật ký thay đổi |
| `BackgroundJobs` mẫu `ContractReminderScheduler` | Nhắc hạn, sinh công việc định kỳ |
| `ai.ActionProposal`, `AiTool` | AI lập kế hoạch / phân tích (chỉ nháp, người xác nhận) |
| `OpportunityKanban` (mẫu), design system (Modal drawer, Tabs, DataTable, EntityPicker) | UI |
| `core.Department(HeadUserId, ParentDepartmentId)`, `AppUser.DepartmentId` | Lọc theo phòng ban, tải công việc |

## 4. Bảng liên quan hiện có

`prj.Project, prj.ProjectMember, prj.ProjectTask, prj.Phase, prj.WbsItem, prj.WbsDependency, prj.WbsBaseline, prj.WbsBaselineItem, prj.Milestone, ops.ProgressEntry, ops.SiteDiary, ops.FieldIssue, tnd.TenderTask, wf.WorkflowDefinition/Step/Instance/Task/History, core.Notification, core.NotificationTemplate, core.OutboxMessage, core.AppUser, core.Department, core.HrEmployee, doc.Document, doc.DocumentLink, ctr.Contract, est.BoqItem, pur.PurchaseRequest, acp.Acceptance, rpt.DataSource, ai.ActionProposal`.

## 5. API hiện có liên quan

| API | Ghi chú |
|---|---|
| `api/projects`, `api/projects/{id}/members` | Dự án, thành viên |
| `api/projects/{projectId}/wbs/*`, `api/wbs-templates` | WBS Builder, baseline, so sánh |
| `GET/POST api/projects/{projectId}/wbs-dependencies`, `DELETE api/wbs-dependencies/{id}` | Phụ thuộc WBS |
| `api/projects/{projectId}/progress`, `api/progress-entries` | Tiến độ khối lượng |
| `api/tenders/{id}/tasks` | Checklist hồ sơ thầu (giữ nguyên, không gộp) |
| `api/workflow/*`, `/approvals` | Duyệt |
| `api/notifications` | Thông báo |
| `api/documents` | Tài liệu, đính kèm |
| `api/reports/*` (Report Studio) | Báo cáo/dashboard |

## 6. Khoảng trống (gap)

1. Không có service/API/UI công việc; `prj.ProjectTask` thiếu cột cho subtask, kế hoạch/thực tế, tiến độ, giờ, trạng thái cấu hình.
2. Không có quy trình trạng thái cấu hình được, lịch sử trạng thái, giới hạn WIP.
3. Không có vai trò nhiều người trên công việc (cộng tác / theo dõi / duyệt), checklist, bình luận có @nhắc tên.
4. Không có Gantt nội bộ có chỉnh sửa; không có phụ thuộc giữa công việc; baseline chỉ cho WBS.
5. Không có lịch (calendar), workload, timesheet.
6. Thông báo không chống trùng khi thử lại.
7. Không có mẫu công việc, công việc định kỳ.
8. Không có nguồn Report Studio cho công việc/giờ.

## 7. Kế hoạch tích hợp

* **Menu**: nhóm *Thi công* đang 9 mục → thêm “Quản lý công việc” (`/work-management`) = 10 (đúng giới hạn). App Launcher tự nhận từ menu.
* **Trong dự án**: tab “Công việc” dùng cùng API, lọc theo dự án.
* **Quyền mới**: `prj.task.view`, `prj.task.manage` (tạo/sửa/giao), `prj.task.config` (quy trình trạng thái, mẫu), `prj.time.log`, `prj.time.approve`. Gán theo `RoleTemplates` (PROJECT_MANAGER: tất cả `prj.*` trừ tạo dự án; SITE_ENGINEER: view + log…). Mọi API kiểm tra quyền + phạm vi dự án phía server.
* **Xây dựng**: công việc liên kết WBS (cột có sẵn), hợp đồng / BOQ / đề nghị mua / nghiệm thu qua bảng liên kết `prj.TaskLink(EntityName, EntityId)` có kiểm tra quyền xem thực thể đích. **Không** tự cập nhật tiến độ khối lượng (`ops.ProgressEntry`) từ % công việc; chỉ hiển thị song song, việc đồng bộ chỉ khi có quy tắc được cấu hình và người xác nhận (giai đoạn 6).
* **AI**: công cụ đọc (tóm tắt, rủi ro trễ hạn) + đề xuất kế hoạch tạo `ai.ActionProposal` — người dùng xác nhận mới tạo công việc; không tự giao việc, không tự duyệt, không SQL tự do.

## 8. Kế hoạch migration (dự kiến)

| Version | Nội dung | Rollback |
|---|---|---|
| V084 | Mở rộng `prj.ProjectTask` (TaskNo, ParentTaskId, StatusCode, StartDate, PlannedStart/End, ActualStart/End, ProgressPercent, EstimatedHours, SortOrder, ReminderAt, CompletionApproval); `prj.TaskStatus` (quy trình trạng thái theo công ty: mã, tên, nhóm TODO/IN_PROGRESS/DONE/CANCELLED, thứ tự, WIP), `prj.TaskTransition`, `prj.TaskStatusHistory`, `prj.TaskMember`, `prj.TaskChecklistItem`, `prj.TaskComment`, `prj.TaskLink`; `core.Notification.DedupKey`; quyền; `rpt.vw_ProjectTask` | Từ chối khi đã có công việc dùng cột/bảng mới (`THROW 50084`); chạy được thì xóa bảng/cột mới, giữ dữ liệu `ProjectTask` gốc |
| V085 | Gantt: `prj.TaskDependency` (FS/SS/FF/SF, lag, không vòng), `prj.TaskBaselineItem` (ảnh chụp công việc gắn với `prj.WbsBaseline` có sẵn – một phiên bản cho cả WBS và công việc; thay cho phương án thêm cột `TaskId` vào `prj.WbsBaselineItem` để không trộn hai loại dòng), `prj.ProjectTask.IsMilestone` | Từ chối khi còn phụ thuộc / ảnh chụp công việc / mốc |
| V086 | Timesheet `prj.TimeEntry` + document type `TIMESHEET`; workload (cấu hình năng lực), `rpt.vw_TimeEntry` | Từ chối khi còn giờ đã duyệt |
| V087 | Mẫu & định kỳ: `prj.TaskTemplate(+Item)`, `prj.TaskRecurrence` + khóa duy nhất (RecurrenceId, OccurrenceDate) để job không sinh trùng | Từ chối khi còn công việc sinh từ mẫu/định kỳ |

## 9. Rủi ro

| Rủi ro | Biện pháp |
|---|---|
| Trùng WBS/tiến độ | Gantt dùng WBS hiện có; % công việc không ghi đè tiến độ khối lượng |
| Hiệu năng Gantt/Kanban dự án lớn | Phân trang/giới hạn theo dự án, chỉ mục (ProjectId, StatusCode), (AssigneeUserId, Status) đã có |
| Rò rỉ dữ liệu giữa dự án/tenant | Mọi truy vấn lọc TenantId + phạm vi dự án; kiểm thử chéo tenant |
| Mất cập nhật khi nhiều người sửa | rowversion → 409; kéo thả Gantt gửi kèm rowVersion, server kiểm tra phụ thuộc trước khi lưu |
| Thông báo trùng khi thử lại | `DedupKey` + unique có lọc |
| Job định kỳ sinh trùng | Khóa duy nhất theo lần lặp |
| Dashboard cũ đếm `Status` | Giữ cột `Status` = nhóm trạng thái (TODO/IN_PROGRESS/DONE/CANCELLED) đồng bộ với `StatusCode` → các truy vấn cũ vẫn đúng |
| Thiếu dữ liệu ngày nghỉ từ HrOnline | Không có API → workload chỉ dựa trên năng lực cấu hình; ghi rõ là khoảng trống |

## 10. Lộ trình

| Phase | Phạm vi | Trạng thái |
|---|---|---|
| 0 | Audit (tài liệu này) | Xong |
| 1 | Công việc lõi: CRUD, subtask, vai trò, checklist, quy trình trạng thái + lịch sử, ưu tiên, nhắc hạn, bình luận/@, đính kèm, My Work, danh sách, Kanban (WIP), chi tiết, thông báo chống trùng, quyền, audit, Report Studio view | **Xong (V084)** – xem `docs/20-work-management.md` |
| 2 | Gantt (2 ngăn, Ngày→Năm, kéo/giãn có xem trước + xác nhận, phụ thuộc, mốc, baseline, đường găng) | Xong (V085) |
| 3 | Lịch, workload, timesheet + duyệt | Xong (V086) – xem `docs/21-work-calendar-workload-timesheet.md` |
| 4 | Dashboard/mẫu báo cáo qua Report Studio | Xong (V087) – xem `docs/22-work-templates-reporting.md` |
| 5 | AI (nháp + xác nhận) | Xong (V088) – xem `docs/23-work-ai.md` |
| 6 | Tích hợp xây dựng (hợp đồng, BOQ, mua hàng, nghiệm thu) | Xong (V089) – xem `docs/24-work-construction-integration.md` |

Mỗi phase chỉ được đánh dấu xong khi có migration + rollback đã thử, API thật có kiểm tra quyền, UI, kiểm thử tích hợp + vitest + E2E, tài liệu.

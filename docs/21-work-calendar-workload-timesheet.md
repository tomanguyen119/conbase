# Quản lý công việc – Phase 3: Lịch, tải công việc, bảng giờ công (V086)

> Màn hình: `/work-management?view=calendar`, `?view=workload`, `?view=timesheet` (tab trong trang Quản lý công việc).
> Liên kết từ phê duyệt/thông báo: `/timesheets/:id` → `/work-management?view=timesheet&sheet=:id`.
> Tổng quan module: `20-work-management.md`.

## 1. Phạm vi

| Chức năng | Nội dung | Ghi dữ liệu |
|---|---|---|
| Lịch | Tháng / tuần / lịch trình (agenda) của công việc theo ngày bắt đầu và hạn; mốc dự án (`prj.Milestone`) khi xem theo dự án | Chỉ dời lịch, **qua đúng đường Gantt**: `POST /api/work/gantt/preview` → hộp xác nhận → `POST /api/work/gantt/apply` |
| Tải công việc | Giờ ước tính của việc chia theo ngày làm việc, so với năng lực, theo người × ngày/tuần | Chỉ đọc; riêng cấu hình năng lực mặc định của doanh nghiệp |
| Bảng giờ công | Nhập tay giờ công theo công việc × ngày; một bảng/người/tuần; trình duyệt qua workflow engine | `prj.Timesheet`, `prj.TimeEntry` |

Không có chấm công tự động, không có đồng hồ bấm giờ. Giờ công **không** được chuyển thành chi phí dự án hay bút toán kế toán (xem §8).

## 2. Dữ liệu (không trùng lặp)

- **Không có bảng nhân sự/nghỉ phép mới.** Người trong tải công việc là `core.AppUser` nối tại chỗ (LEFT JOIN) với `core.HrEmployee` (bản đồng bộ HrOnline: mã NV, chức danh, trạng thái, ngày thôi việc) và `core.Department`. Không sao chép cột nào.
- HrOnline hiện **không cung cấp dữ liệu nghỉ phép/chấm công** (đã kiểm tra: chỉ có hồ sơ nhân viên, phòng ban, `fin.LaborCostImport` là tiền lương theo dự án/kỳ, `ops.SiteDiaryManpower` là số người theo tổ đội – không phải giờ của từng người). Vì vậy năng lực = cấu hình doanh nghiệp và màn hình ghi rõ **“Chưa trừ ngày nghỉ phép”**. `TerminationDate` của HrOnline được dùng để năng lực = 0 sau ngày thôi việc; trạng thái `ON_LEAVE` chỉ hiển thị (không có ngày nên không trừ).
- **Năng lực mặc định** lưu trong bảng có sẵn `core.Setting` (khóa `work.capacity`, JSON `{"hoursPerDay":8,"workingDays":[1,2,3,4,5]}`), mặc định 8 giờ, Thứ Hai–Thứ Sáu khi chưa cấu hình. Đây là giá trị cấu hình do doanh nghiệp nhập, không phải định mức/số liệu pháp lý.
- **Bảng giờ công**: không có bảng giờ công/giờ lao động nào trước đó → hai bảng mới:
  - `prj.Timesheet` – một dòng/người/tuần/công ty (`UX (TenantId, CompanyId, UserId, WeekStart)`), `WeekStart` bắt buộc là Thứ Hai (CHECK), trạng thái `DRAFT/SUBMITTED/APPROVED/REJECTED`, `TotalHours` 0–168, `WorkflowInstanceId` (FK `wf.WorkflowInstance`, bắt buộc khi SUBMITTED), thông tin trình/quyết định/mở lại, `RowVersion`.
  - `prj.TimeEntry` – giờ theo (bảng, công việc, ngày) duy nhất; `Hours` 0,25–24 theo bước 0,25 (CHECK); ghi chú ≤ 500 ký tự; `ProjectId` lưu kèm để lọc phạm vi dự án.
- Report Studio: view `rpt.vw_TimeEntry`, nguồn `TIMESHEET` (quyền `prj.time.view`, phạm vi dự án theo `ProjectId`; trường: dự án, công việc, người, mã NV, phòng ban, ngày, tuần, giờ, trạng thái bảng, đã duyệt).

## 3. Quy tắc (thực thi ở server)

### Lịch
- Khoảng tối đa 93 ngày; tối đa 1.000 công việc (cờ `truncated`).
- “Việc của tôi”: việc mình tham gia; “Theo dự án”: cần quyền xem dự án. Phạm vi đọc = `prj.task.view` + phạm vi dự án.
- `canReschedule` = có `prj.task.manage` trong phạm vi dự án + việc chưa hoàn thành/hủy + dự án PLANNING/ACTIVE. Server Gantt kiểm tra lại toàn bộ khi apply (phụ thuộc, khóa, 409).
- Bàn phím: lưới có roving focus (mũi tên, Home/End), mỗi mục là nút; hộp “Dời lịch” có ô ngày và nút “Lùi 1 ngày / Dời 1 ngày / Dời 1 tuần” (thay thế kéo thả – WCAG 2.5.7). Kéo thả chỉ là đường tắt, cũng đi qua preview.

### Tải công việc
- Việc được tính: việc lá (không phải việc cha còn việc con chưa hủy), chưa hủy, không phải mốc, đã giao, có hạn, trong phạm vi dự án của người xem.
- Tải = `EstimatedHours` chia đều cho các **ngày làm việc** trong [bắt đầu ?? hạn, hạn]; nếu khoảng không có ngày làm việc thì chia cho các ngày lịch; cắt theo cửa sổ xem. Là tải **kế hoạch** (không trừ theo % tiến độ).
- Năng lực ngày = giờ/ngày nếu là ngày làm việc và chưa thôi việc, ngược lại 0. Quá tải khi tải (làm tròn) > năng lực (làm tròn). Hiển thị bằng chữ: “Quá tải”, “Gần đủ”, “Còn trống”, “Ngoài giờ làm”, và “Quá tải N tuần/ngày” cạnh tên.
- Theo ngày tối đa 62 ngày, theo tuần tối đa 186 ngày; tối đa 300 người. Việc thiếu giờ ước tính được đếm và cảnh báo.
- “Đã ghi” = giờ công đã nhập (bảng giờ công) trong phạm vi.
- Ngày tuần tính theo Asia/Ho_Chi_Minh (`IClock.Today`, `WorkWeek`).

### Bảng giờ công
- Chỉ chính chủ nhập giờ cho mình (không ai nhập hộ). Công việc phải là việc mình tham gia (giao/phối hợp/duyệt – không tính người theo dõi) hoặc mình có quyền quản lý; việc đã hủy → 422; việc không thấy → 404.
- Không nhập ngày tương lai; tổng một ngày ≤ 24 giờ (422 `DAY_OVER_24`); trùng (công việc, ngày) → 409 `ENTRY_EXISTS`; sửa/xóa cần `rowVersion` (409).
- Sửa được khi `DRAFT` hoặc `REJECTED`; `SUBMITTED` → 422 `TIMESHEET_SUBMITTED`; `APPROVED` → 422 `TIMESHEET_LOCKED`.
- Trình duyệt: chính chủ, có ít nhất một dòng (`TIMESHEET_EMPTY`), `rowVersion` của bảng. Workflow loại `TIMESHEET`, số chứng từ `BGC-yyyyMMdd`, không có số tiền; `ProjectId` chỉ gắn khi cả tuần thuộc một dự án (để bước `PROJECT_MANAGER` dùng được).
- Duyệt nhiều cấp: quy trình mặc định một bước (Ban lãnh đạo – vai trò DIRECTOR); doanh nghiệp cấu hình chuỗi nhiều bước trong Quy trình phê duyệt (ví dụ `REQUESTER_MANAGER` → `PARENT_DEPARTMENT_HEAD`, đã kiểm thử).
- Bốn mắt: engine loại người trình khỏi danh sách duyệt; handler từ chối nếu người duyệt là chính chủ.
- Rút lại: chính chủ hủy yêu cầu qua `POST /api/workflow/instances/{id}/cancel` → bảng về `DRAFT`. Trả về (`RETURNED`) cũng về `DRAFT`; từ chối → `REJECTED` (sửa và trình lại).
- Đã duyệt = khóa. **Đường mở lại duy nhất**: `POST /api/work/time/sheets/{id}/reopen` – cần `prj.time.manage`, không phải chính chủ (403), lý do ≥ 5 ký tự, `rowVersion`; bảng về `DRAFT`, tăng `ReopenCount`, ghi nhật ký `REOPEN`, thông báo chính chủ một lần (khóa `timesheet:{id}:reopened:{n}`).
- Xem bảng: chính chủ, người có `prj.time.manage` cùng công ty, hoặc người tham gia workflow của bảng; ngoài ra 404. Danh sách “mọi bảng” cần `prj.time.manage` (403).
- Danh sách giờ công theo dự án: giờ của mình + giờ trong phạm vi dự án có `prj.time.view`.
- Thông báo: do workflow engine gửi (một lần theo khóa chống trùng); mở lại gửi một thông báo riêng.

## 4. Quyền

| Mã | Ý nghĩa | Vai trò mẫu (chỉ thêm) |
|---|---|---|
| `prj.time.log` | Nhập giờ công của mình, trình/rút lại | PROJECT_MANAGER, SITE_ENGINEER |
| `prj.time.view` | Xem giờ công trong phạm vi dự án, nguồn báo cáo `TIMESHEET` | PROJECT_MANAGER, DIRECTOR, VIEWER (theo hậu tố `.view`) |
| `prj.time.manage` | Xem mọi bảng giờ của công ty, mở lại tuần đã duyệt | Chỉ quản trị doanh nghiệp (không gán vào vai trò mẫu) |

Duyệt bảng giờ do người được workflow giao (không cần quyền riêng). Cấu hình năng lực dùng `prj.task.config` có sẵn.

## 5. API

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/work/calendar?from&to&projectId&mine` | `prj.task.view` + phạm vi dự án |
| GET | `/api/work/workload?from&to&granularity=day\|week&projectId&departmentId` | `prj.task.view` + phạm vi |
| GET / PUT | `/api/work/capacity` | xem: `prj.task.view`; lưu: `prj.task.config` + `rowVersion` |
| GET | `/api/work/time/week?week=` | `prj.time.log` |
| GET | `/api/work/time/tasks?search=` | `prj.time.log` |
| GET | `/api/work/time/sheets?box=mine\|all&status&weekFrom&weekTo` | log; `all` cần manage |
| GET | `/api/work/time/sheets/{id}` | chính chủ / manage / người tham gia workflow |
| POST | `/api/work/time/sheets/{id}/submit` | chính chủ |
| POST | `/api/work/time/sheets/{id}/reopen` | `prj.time.manage`, không phải chính chủ |
| GET | `/api/work/time/entries?projectId&userId&from&to` | giờ của mình + `prj.time.view` theo phạm vi |
| POST / PUT / DELETE | `/api/work/time/entries[/{id}]` | `prj.time.log`, chính chủ, bảng còn sửa được |

Duyệt/từ chối/trả về dùng API workflow có sẵn (`/api/workflow/tasks/{id}/act`).

## 6. Giao diện

- **Lịch**: phạm vi (Việc của tôi / Theo dự án), Tháng / Tuần / Lịch trình (điện thoại mặc định Lịch trình), Trước / Hôm nay / Sau. “Quá hạn” ghi bằng chữ. Chọn mục → chi tiết, “Mở công việc”, “Dời lịch” → hộp “Xác nhận đổi lịch” (dùng lại `PreviewDialog` của Gantt).
- **Tải công việc**: theo tuần (8 tuần) / theo ngày (14 ngày), lọc dự án, phòng ban, “Chỉ người quá tải”; mỗi ô “tải/năng lực” + nhãn chữ; ghi chú về cách tính, ngày nghỉ phép chưa trừ và phạm vi dự án; nút “Năng lực mặc định” cho người có `prj.task.config`.
- **Bảng giờ công**: “Tuần của tôi” (lưới công việc × 7 ngày, Enter/rời ô để lưu, trống/0 để xóa; “Thêm dòng công việc”; “Thêm giờ công” có ghi chú; tổng ngày/tuần so với năng lực; Trình duyệt / Rút lại / Mở lại tuần; thẻ phê duyệt), “Các bảng giờ” (manage: mọi bảng của công ty), “Giờ công theo dự án”.

## 7. Kiểm thử

- Unit `WorkloadEngineTests` (13): biên tuần theo Asia/Ho_Chi_Minh (CN 17:30 UTC = Thứ Hai giờ VN), chia giờ, năng lực/thôi việc, kỳ tuần/ngày, cấu hình hỏng → mặc định, giờ hợp lệ.
- Tích hợp `WorkTimeTests` (6): vai trò mẫu; lịch (phạm vi, mốc, canReschedule); tải công việc; quy tắc nhập giờ; chuỗi duyệt nhiều cấp + khóa + mở lại + từ chối + rút lại + thông báo một lần + tự mở lại 403 + cô lập tenant; danh sách giờ công theo phạm vi + giờ đã ghi trong tải.
- Vitest `workTime.test.tsx` (9); E2E `web/e2e/work-time.e2e.cjs` (máy tính + điện thoại).

## 8. Giới hạn đã biết

- **Chưa trừ ngày nghỉ phép/lễ**: HrOnline chưa có dữ liệu nghỉ phép/chấm công; chưa có lịch nghỉ lễ của doanh nghiệp. Năng lực chỉ là cấu hình chung toàn doanh nghiệp (không theo người/ca).
- **Giờ công chưa thành chi phí**: không ghi vào `fin.*`/kế toán/chi phí dự án; chi phí nhân công vẫn lấy từ `fin.LaborCostImport`. Muốn quy đổi cần đơn giá do doanh nghiệp cung cấp – không tự đặt.
- Tải công việc là tải kế hoạch (không giảm theo tiến độ) và chỉ thấy dự án trong phạm vi của người xem.
- Lịch không có lặp lại sự kiện, không đồng bộ lịch ngoài (iCal/Google/Outlook).
- Bảng giờ theo từng công ty; người làm cho nhiều công ty có nhiều bảng/tuần.
- Không có nhắc nhở tự động khi chưa nộp bảng giờ.

## Ghi chú để gộp vào tài liệu chung

**03 – Cơ sở dữ liệu (V086)**: thêm `prj.Timesheet` (bảng giờ công tuần: TenantId, CompanyId, UserId, WeekStart Thứ Hai, Status DRAFT/SUBMITTED/APPROVED/REJECTED, TotalHours 0–168, WorkflowInstanceId → `wf.WorkflowInstance`, SubmittedAt/SubmitNote, DecidedAt/DecidedBy, ReopenCount/ReopenedAt/ReopenedBy/ReopenReason, RowVersion; UX TenantId+CompanyId+UserId+WeekStart) và `prj.TimeEntry` (TimesheetId, UserId, TaskId, ProjectId, WorkDate, Hours 0,25–24 bước 0,25, Note; UX TimesheetId+TaskId+WorkDate). View `rpt.vw_TimeEntry`, nguồn Report Studio `TIMESHEET`. Tái sử dụng `core.Setting` khóa `work.capacity`. Tổng số bảng SchemaGuard: 358 → 360.

**05 – Bảo mật**: quyền mới `prj.time.log`, `prj.time.view`, `prj.time.manage` (manage không gán vai trò mẫu). Tenant/công ty/người dùng lấy từ danh tính; chỉ chính chủ nhập giờ; bốn mắt khi duyệt (engine + handler); tuần đã duyệt bị khóa, mở lại chỉ qua API reopen có lý do, không cho chính chủ, có nhật ký và thông báo; xem bảng giờ chỉ chính chủ/manage/người tham gia workflow (khác → 404); rowVersion cho mọi thao tác ghi.

**06 – API**: `GET /api/work/calendar`, `GET /api/work/workload`, `GET|PUT /api/work/capacity`, `GET /api/work/time/week`, `GET /api/work/time/tasks`, `GET /api/work/time/sheets`, `GET /api/work/time/sheets/{id}`, `POST /api/work/time/sheets/{id}/submit`, `POST /api/work/time/sheets/{id}/reopen`, `GET|POST /api/work/time/entries`, `PUT|DELETE /api/work/time/entries/{id}`. Loại chứng từ workflow mới `TIMESHEET` (liên kết `/timesheets/{id}`).

**07 – Màn hình**: Quản lý công việc thêm tab “Lịch”, “Tải công việc”, “Bảng giờ công”; route `/timesheets/:id` chuyển về tab bảng giờ công.

**08 – Triển khai / rollback / giới hạn**: migration `V086__work_management_time.sql`; rollback `database/rollback/V086__work_management_time.down.sql` (chạy bằng `sqlcmd -b`) từ chối (THROW 50086, không đổi gì) khi đã có bảng giờ, dòng giờ công hoặc yêu cầu duyệt `TIMESHEET`; khi chạy: xóa view, hai bảng, quy trình `TIMESHEET` chưa dùng, khóa `work.capacity`, tắt nguồn báo cáo; sau đó `DELETE dbo.SchemaVersion WHERE Version = 86`. Đã thử trên bản sao: chạy lại up, down bị chặn khi có dữ liệu, down, down lặp lại, up lại. Giới hạn: chưa trừ nghỉ phép/lễ (HrOnline chưa có dữ liệu), giờ công chưa thành chi phí/kế toán.

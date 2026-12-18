# Quản lý công việc – Phase 3: Lịch, tải công việc, bảng giờ công (V086) và lịch làm việc doanh nghiệp (V092)

> Màn hình: `/work-management?view=calendar`, `?view=workload`, `?view=timesheet` (tab trong trang Quản lý công việc).
> Liên kết từ phê duyệt/thông báo: `/timesheets/:id` → `/work-management?view=timesheet&sheet=:id`.
> Lịch làm việc (ngày nghỉ lễ, ngày làm bù): tab **Quy trình** → thẻ *Lịch làm việc* (`/work-management?view=settings#lich-lam-viec`).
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
- **Lịch làm việc (V092)**: trước V092 không có dữ liệu ngày nghỉ lễ nào (đã kiểm tra: HrOnline không có; hạn nộp tờ khai thuế chỉ bỏ qua Thứ Bảy/Chủ Nhật; Gantt chưa có lịch nghỉ) → một bảng mới `prj.WorkCalendarDay`: một dòng/ngày/phạm vi (`UX (TenantId, ISNULL(CompanyId,0), CalendarDate)`), `DayType` `HOLIDAY` (ngày nghỉ) / `WORKDAY` (ngày làm bù), tên ngày, `WorkingHours` tùy chọn (ngày nghỉ: số giờ còn làm – nửa ngày; ngày làm bù: số giờ, mặc định = giờ/ngày), ghi chú, `CompanyId` NULL = cả doanh nghiệp, có giá trị = chỉ công ty đó, `RowVersion`. CHECK: năm 2000–2100, giờ theo bước 0,25, ngày nghỉ < 24 giờ. **Không có dữ liệu ngày lễ nạp sẵn** – ngày lễ âm lịch đổi theo năm, doanh nghiệp tự nhập (tệp mẫu chỉ có tên cột).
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
- Tải = `EstimatedHours` chia theo **giờ năng lực từng ngày** trong [bắt đầu ?? hạn, hạn] (ngày nghỉ lễ = 0, nửa ngày nhận phần ít hơn); nếu khoảng không có giờ năng lực thì chia đều cho các ngày lịch; cắt theo cửa sổ xem. Là tải **kế hoạch** (không trừ theo % tiến độ).
- Năng lực ngày (theo lịch làm việc V092 của công ty đang xem): ngày làm bù = giờ đã nhập hoặc giờ/ngày; ngày nghỉ lễ = số giờ còn làm (nửa ngày) hoặc 0; ngày nghỉ lễ rơi vào ngày nghỉ hằng tuần = 0; còn lại = giờ/ngày nếu là ngày làm việc trong tuần. Dòng của công ty thay dòng toàn doanh nghiệp cùng ngày. Sau ngày thôi việc = 0. Kỳ tuần trả số ngày làm việc, tổng giờ năng lực và số ngày nghỉ lễ. Quá tải khi tải (làm tròn) > năng lực (làm tròn). Hiển thị bằng chữ: “Quá tải”, “Gần đủ”, “Còn trống”, “Ngoài giờ làm”, và “Quá tải N tuần/ngày” cạnh tên.
- Theo ngày tối đa 62 ngày, theo tuần tối đa 186 ngày; tối đa 300 người. Việc thiếu giờ ước tính được đếm và cảnh báo.
- “Đã ghi” = giờ công đã nhập (bảng giờ công) trong phạm vi.
- Ngày tuần tính theo Asia/Ho_Chi_Minh (`IClock.Today`, `WorkWeek`).
- Lịch tháng/tuần và Gantt hiển thị ngày nghỉ/làm bù (chỉ hiển thị; đường găng Gantt vẫn tính theo ngày lịch).

### Lịch làm việc (V092)
- Xem: `prj.task.view`; thêm/sửa/xóa/sao chép/nhập tệp: `prj.task.config` (kiểm tra ở server). Tenant và công ty lấy từ danh tính; dòng “chỉ công ty hiện tại” gắn công ty đang đăng nhập; không thấy/sửa được dòng của công ty khác (404).
- Trùng ngày cùng phạm vi → 409 `DAY_EXISTS`; sửa/xóa cần `rowVersion` (409 `CONCURRENCY_CONFLICT`). Mọi thao tác ghi nhật ký kiểm toán `prj.WorkCalendarDay` (CREATE/UPDATE/DELETE/COPY/IMPORT).
- **Sao chép từ năm trước**: chọn các ngày của năm nguồn, giữ ngày/tháng sang năm đích; bỏ qua 29/02 và ngày đã có. Ngày âm lịch phải tự sửa sau khi sao chép.
- **Nhập từ tệp** (.xlsx/.csv, ≤ 500 dòng, ≤ 2 MB): cột `Ngày`, `Tên ngày`, `Loại` (Nghỉ / Làm bù), `Số giờ làm`, `Chỉ công ty hiện tại` (Có/Không), `Ghi chú`. Kiểm tra mọi dòng trước, có xem trước; chỉ ghi khi không có lỗi; ngày đã có được bỏ qua.
- Bảng giờ công: năng lực tuần = tổng giờ năng lực theo lịch làm việc của công ty của bảng; trả thêm năng lực và ngày nghỉ từng ngày.
- Công việc lặp lại: tùy chọn “nếu rơi vào ngày nghỉ” – giữ / dời sang ngày làm việc kế tiếp / bỏ qua (xem `22-work-templates-reporting.md` §2).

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

Duyệt bảng giờ do người được workflow giao (không cần quyền riêng). Cấu hình năng lực và lịch làm việc (V092) dùng `prj.task.config` có sẵn; xem lịch làm việc dùng `prj.task.view`. V092 không thêm quyền.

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
| GET | `/api/work/calendar-days?year=` | `prj.task.view`; ngày của năm + năng lực mặc định + `canManage` |
| GET | `/api/work/calendar-days/range?from&to` | `prj.task.view`; tối đa 1.100 ngày; chỉ ngày nghỉ/làm bù đã tính giờ |
| POST / PUT | `/api/work/calendar-days`, `/api/work/calendar-days/{id}` | `prj.task.config`; 409 `DAY_EXISTS`, PUT cần `rowVersion` |
| DELETE | `/api/work/calendar-days/{id}?rowVersion=` | `prj.task.config` + `rowVersion` |
| POST | `/api/work/calendar-days/copy` | `prj.task.config`; `{fromYear, toYear, ids?}` (≤ 200 ngày) |
| POST | `/api/work/calendar-days/import` | `prj.task.config`; multipart `file` + `apply` (false = xem trước) |

Duyệt/từ chối/trả về dùng API workflow có sẵn (`/api/workflow/tasks/{id}/act`).

## 6. Giao diện

- **Lịch**: phạm vi (Việc của tôi / Theo dự án), Tháng / Tuần / Lịch trình (điện thoại mặc định Lịch trình), Trước / Hôm nay / Sau. “Quá hạn” ghi bằng chữ. Chọn mục → chi tiết, “Mở công việc”, “Dời lịch” → hộp “Xác nhận đổi lịch” (dùng lại `PreviewDialog` của Gantt).
- **Tải công việc**: theo tuần (8 tuần) / theo ngày (14 ngày), lọc dự án, phòng ban, “Chỉ người quá tải”; mỗi ô “tải/năng lực” + nhãn chữ; ghi chú về cách tính, ngày nghỉ phép chưa trừ và phạm vi dự án; nút “Năng lực mặc định” cho người có `prj.task.config`.
- **Lịch làm việc** (tab Quy trình, thẻ *Lịch làm việc*): chọn năm, danh sách ngày nghỉ/làm bù, *Thêm ngày*, *Nhập từ tệp* (xem trước lỗi từng dòng), *Tải tệp mẫu* (chỉ có tên cột), *Sao chép từ năm trước*, *Năng lực mặc định*. Người chỉ có quyền xem thấy danh sách, không có nút ghi. Lịch, Tải công việc, Bảng giờ công và Gantt ghi tên ngày nghỉ bằng chữ (không chỉ bằng màu).
- **Bảng giờ công**: “Tuần của tôi” (lưới công việc × 7 ngày, Enter/rời ô để lưu, trống/0 để xóa; “Thêm dòng công việc”; “Thêm giờ công” có ghi chú; tổng ngày/tuần so với năng lực; Trình duyệt / Rút lại / Mở lại tuần; thẻ phê duyệt), “Các bảng giờ” (manage: mọi bảng của công ty), “Giờ công theo dự án”.

## 7. Kiểm thử

- Unit `WorkloadEngineTests` (13): biên tuần theo Asia/Ho_Chi_Minh (CN 17:30 UTC = Thứ Hai giờ VN), chia giờ, năng lực/thôi việc, kỳ tuần/ngày, cấu hình hỏng → mặc định, giờ hợp lệ.
- Tích hợp `WorkTimeTests` (6): vai trò mẫu; lịch (phạm vi, mốc, canReschedule); tải công việc; quy tắc nhập giờ; chuỗi duyệt nhiều cấp + khóa + mở lại + từ chối + rút lại + thông báo một lần + tự mở lại 403 + cô lập tenant; danh sách giờ công theo phạm vi + giờ đã ghi trong tải.
- Vitest `workTime.test.tsx` (9); E2E `web/e2e/work-time.e2e.cjs` (máy tính + điện thoại).
- V092: unit `WorkCalendarTests` (11 trường hợp: giờ ngày nghỉ/nửa ngày/làm bù, dòng công ty thay dòng doanh nghiệp, năng lực và chia tải, giữ/dời/bỏ qua kể cả cuối tháng, bỏ qua không tính vào số lần, ngày Việt Nam, kiểm tra dữ liệu nhập); tích hợp `WorkCalendarTests` (3: quyền, 409, kiểm toán, sao chép, nhập tệp, cô lập tenant; năng lực trong tải công việc/bảng giờ/lịch; lặp lại giữ/dời/bỏ qua chạy lại không trùng); vitest `workCalendar.test.tsx` (9); E2E `web/e2e/work-holidays.e2e.cjs` (máy tính + điện thoại, không tràn ngang).

## 8. Giới hạn đã biết

- **Đã trừ ngày nghỉ lễ (V092), chưa trừ ngày nghỉ phép cá nhân**: HrOnline chưa có dữ liệu nghỉ phép/chấm công. Năng lực là cấu hình doanh nghiệp + lịch làm việc theo công ty (không theo người/ca).
- Ngày nghỉ lễ không được nạp sẵn; doanh nghiệp phải nhập (hoặc sao chép rồi sửa) từng năm.
- **Gantt chỉ hiển thị ngày nghỉ**: đường găng, thời lượng và độ trễ phụ thuộc vẫn tính theo ngày lịch. Ngày tương đối của mẫu công việc cũng vẫn là ngày lịch.
- **Giờ công chưa thành chi phí**: không ghi vào `fin.*`/kế toán/chi phí dự án; chi phí nhân công vẫn lấy từ `fin.LaborCostImport`. Muốn quy đổi cần đơn giá do doanh nghiệp cung cấp – không tự đặt.
- Tải công việc là tải kế hoạch (không giảm theo tiến độ) và chỉ thấy dự án trong phạm vi của người xem.
- Lịch không có lặp lại sự kiện, không đồng bộ lịch ngoài (iCal/Google/Outlook).
- Bảng giờ theo từng công ty; người làm cho nhiều công ty có nhiều bảng/tuần.
- Không có nhắc nhở tự động khi chưa nộp bảng giờ.

## Ghi chú để gộp vào tài liệu chung

Đã gộp vào 03/05/06/07/08.

# 22. Quản lý công việc – Phase 4: mẫu công việc, công việc lặp lại, báo cáo qua Report Studio

> Migration `V087__work_management_templates.sql` (rollback `database/rollback/V087__work_management_templates.down.sql`).
> Màn hình: `/work-management` – tab **Mẫu công việc**, tab **Lặp lại**; nút **Lưu thành mẫu** trong chi tiết công việc; báo cáo tại
> **Report Studio → Dashboard → Tạo từ mẫu** (liên kết "Báo cáo công việc (Report Studio)" ở đầu trang Quản lý công việc).
> Phase 1–3: `docs/20-work-management.md`.

## 1. Mẫu công việc

| Nội dung | Quy tắc |
|---|---|
| Phạm vi | Dùng chung toàn doanh nghiệp (tenant). Tạo/sửa/ngừng dùng: `prj.task.config`. Xem và áp dụng: `prj.task.manage` (hoặc `prj.task.config`). Mẫu ngừng dùng chỉ người có `prj.task.config` xem được (người khác: 404). |
| Thành phần | Cây công việc (tối đa 200 việc, 5 cấp): tên, mô tả, ưu tiên, giờ ước tính, danh sách kiểm tra (≤ 50 mục/việc), số ngày bắt đầu/hạn **tương đối** (0…3650, bắt đầu ≤ hạn), cần duyệt hoàn thành. |
| Lưu thành mẫu | Từ một công việc (cần `prj.task.config` + quyền xem công việc): lưu việc đó và (tùy chọn) các việc con chưa hủy, kèm checklist. Ngày được đổi thành số ngày tính từ ngày sớm nhất. Người thực hiện, bình luận, tệp **không** được lưu. |
| Sửa mẫu | Thay toàn bộ danh sách việc; công việc đã tạo từ mẫu giữ bản sao riêng. Khóa lạc quan `rowVersion` (409). Không ngừng dùng mẫu khi còn lịch lặp đang chạy (422 `TEMPLATE_IN_USE`). |
| Áp dụng | Chọn dự án (phải đang Lập kế hoạch/Đang thực hiện – 422 `PROJECT_NOT_OPEN`; trong phạm vi `prj.task.manage` của người dùng – 403), ngày bắt đầu, người thực hiện chung (tùy chọn). Màn hình xem trước ngày của từng việc. Máy chủ tạo **công việc thật** trong `prj.ProjectTask` (đánh số, lịch sử trạng thái, checklist, nhật ký, thông báo người được giao) trong **một giao dịch**: lỗi giữa chừng không để lại việc nào. 422 `TEMPLATE_INACTIVE` / `TEMPLATE_EMPTY`. |

## 2. Công việc lặp lại

| Nội dung | Quy tắc |
|---|---|
| Lịch lặp | Mẫu + dự án + người thực hiện (tùy chọn). Kiểu: hằng ngày / mỗi N ngày; hằng tuần (N tuần) vào các thứ chọn; hằng tháng (N tháng) vào ngày D – tháng không có ngày D thì lấy **ngày cuối tháng**. Ngày bắt đầu (không ở quá khứ), ngày kết thúc hoặc số lần tối đa (1…1000), số ngày tạo trước (0…60, mặc định 7). Ngày theo giờ Việt Nam (Asia/Ho_Chi_Minh). |
| Quyền | Xem: `prj.task.view` trong phạm vi dự án. Tạo/sửa/tạm dừng/tiếp tục/kết thúc/"Tạo ngay": `prj.task.manage` trong phạm vi dự án. |
| Tác vụ nền | `TaskRecurrenceScheduler` chạy mỗi 15 phút (lần đầu 3 phút sau khi khởi động), dưới danh tính hệ thống của từng doanh nghiệp/công ty. Mỗi lịch một giao dịch riêng; lịch lỗi được ghi log, không chặn lịch khác. |
| Không tạo trùng | Khóa duy nhất `(RecurrenceId, OccurrenceDate)` trong `prj.TaskRecurrenceOccurrence`, ghi **cùng giao dịch** với các công việc; dòng lịch được khóa (UPDLOCK) khi chạy. Chạy lại, hai máy chủ chạy song song, hay sập giữa chừng đều không sinh lần lặp thứ hai. |
| Cửa sổ tạo | Chỉ các ngày từ hôm nay đến hôm nay + số ngày tạo trước (tối đa 62 lần/lượt). **Không tạo bù** ngày đã qua (kể cả sau khi tạm dừng rồi tiếp tục). |
| Bỏ qua | Lịch tạm dừng / đã kết thúc; dự án không còn mở; mẫu ngừng dùng hoặc rỗng → không tạo, lý do ghi ở "Lưu ý" của lịch. Người thực hiện không còn hợp lệ → tạo việc chưa giao, có ghi chú. Hết số lần hoặc qua ngày kết thúc → tự chuyển **Đã kết thúc**. |
| Công việc tạo ra | Như áp dụng mẫu, ngày tính từ ngày của lần lặp; người tạo = người lập lịch; mỗi công việc được giao gửi **một** thông báo (khóa chống trùng `task:{id}:assigned:{user}`); nhật ký `GENERATE` trên lịch. |
| Ngày nghỉ (V092) | Tùy chọn *Nếu rơi vào ngày nghỉ*: **Giữ nguyên** (mặc định, như trước V092) / **Dời sang ngày làm việc kế tiếp** / **Bỏ qua**. “Ngày nghỉ” = ngày nghỉ lễ cả ngày trong lịch làm việc của công ty, hoặc ngày nghỉ hằng tuần (trừ ngày làm bù); ngày nghỉ nửa ngày vẫn là ngày làm việc. *Dời*: lần lặp vẫn ghi theo **ngày lặp gốc** (`OccurrenceDate`, khóa chống trùng không đổi), ngày thực tạo việc lưu ở `TaskDate`; công việc tính ngày từ `TaskDate`. *Bỏ qua*: không tạo lần lặp, không tính vào số lần tối đa, ghi lý do ở “Lưu ý”. Chạy lại (kể cả sau khi sửa/xóa ngày nghỉ) không tạo thêm. Chi tiết lịch hiển thị 5 lần kế tiếp kèm dời/bỏ qua; bảng lần lặp có cột “Tạo cho ngày”. |
| Tạo ngay | Nút "Tạo ngay" (POST `/api/work/recurrences/{id}/run`) chạy đúng bộ tạo của tác vụ nền cho lịch đó – không phải chờ lượt kế tiếp; bấm lại không tạo thêm. |
| Trạng thái | Đang chạy → Tạm dừng → Đang chạy; Đang chạy/Tạm dừng → Đã kết thúc (cuối cùng). Mọi thay đổi có `rowVersion` (409) và nhật ký kiểm toán. |

## 3. Báo cáo – chỉ qua Report Studio

Không có màn hình báo cáo riêng. V087 bổ sung lớp ngữ nghĩa (chỉ đọc, không đổi dữ liệu nghiệp vụ):

* **Nguồn** (danh sách trắng, quyền `prj.task.view`, lọc theo tenant/công ty/phạm vi dự án như mọi nguồn):
  * `TASK` (`rpt.vw_ProjectTask`, có từ V084) – thêm cột: tên ưu tiên, tên nhóm trạng thái, số ngày quá hạn, nhóm tuổi quá hạn (01–07, 08–14, 15–30, 31–60, > 60 ngày), là mốc, ngày tạo, tạo từ mẫu, việc lặp lại. Quá hạn / đúng hạn tính theo **ngày Việt Nam**.
  * `TASK_FLOW` (`rpt.vw_TaskStatusChange`) – một dòng/lần đổi trạng thái: tạo mới, hoàn thành, mở lại, hủy, thời gian từ tạo tới hoàn thành, số ngày ở trạng thái trước.
  * `TASK_DEPENDENCY` (`rpt.vw_TaskDependency`) – một dòng/phụ thuộc Gantt với cờ vi phạm theo ngày kế hoạch (cùng quy tắc FS/SS/FF/SF với màn hình Gantt).
* **Chiều**: `TASK_ASSIGNEE`, `TASK_STATUS`, `TASK_STATUS_GROUP`, `TASK_PRIORITY`, `TASK_OVERDUE_AGE` (+ `PROJECT`, `TIME` gắn vào hai nguồn mới).
* **17 chỉ số**: `TASK_COUNT`, `TASK_OPEN`, `TASK_OVERDUE`, `TASK_DONE`, `TASK_DONE_ON_TIME`, `TASK_ON_TIME_PCT`, `TASK_OVERDUE_PCT`, `TASK_EST_HOURS`, `TASK_OPEN_EST_HOURS`, `TASK_AVG_PROGRESS`, `TASK_DAYS_OVERDUE_AVG`, `TASK_CREATED`, `TASK_COMPLETIONS`, `TASK_REOPENS`, `TASK_LEAD_TIME_AVG`, `TASK_DEPENDENCY_COUNT`, `TASK_DEPENDENCY_VIOLATED`.
* **Mẫu dashboard** (code `DashboardTemplates`): `WORK_OVERVIEW` (tổng quan: KPI, theo trạng thái, tuổi quá hạn, tạo mới – hoàn thành theo thời gian có đi sâu, theo dự án; bộ lọc Dự án, Mức ưu tiên), `WORK_TEAM` (theo người thực hiện), `WORK_SCHEDULE` (phụ thuộc vi phạm, quá hạn, tiến độ theo dự án). Tạo: Report Studio → Dashboard → **Tạo từ mẫu**. Số liệu luôn tính lại theo quyền người xem.
* Giới hạn: đường găng không có trong Report Studio (Gantt tính khi mở); "tiến độ trung bình" là % tự khai, không phải khối lượng đã xác nhận.

## 4. API

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/work/templates?includeInactive&search` | manage hoặc config (includeInactive: config) |
| GET | `/api/work/templates/{id}` | manage hoặc config |
| POST / PUT | `/api/work/templates`, `/api/work/templates/{id}` | config |
| POST | `/api/work/templates/from-task/{taskId}` | config + xem công việc |
| POST | `/api/work/templates/{id}/apply` | manage trong phạm vi dự án |
| GET | `/api/work/recurrences?projectId`, `/api/work/recurrences/{id}` | view trong phạm vi |
| POST / PUT | `/api/work/recurrences`, `/api/work/recurrences/{id}` | manage trong phạm vi |
| POST | `/api/work/recurrences/{id}/pause` · `resume` · `end` · `run` | manage trong phạm vi |

## 5. Dữ liệu (V087)

Bảng mới: `prj.TaskTemplate`, `prj.TaskTemplateItem`, `prj.TaskTemplateChecklistItem`, `prj.TaskRecurrence`, `prj.TaskRecurrenceOccurrence` (UNIQUE `RecurrenceId, OccurrenceDate`).
Cột mới `prj.ProjectTask.TemplateId`, `RecurrenceOccurrenceId`. View mới `rpt.vw_TaskStatusChange`, `rpt.vw_TaskDependency`; `rpt.vw_ProjectTask` được định nghĩa lại (giữ nguyên tên/thứ tự cột V084, thêm cột cuối).
V092: `prj.TaskRecurrence.HolidayPolicy` (`KEEP`/`SHIFT`/`SKIP`, mặc định `KEEP`), `prj.TaskRecurrenceOccurrence.TaskDate` (NULL = không dời); bảng `prj.WorkCalendarDay` (xem `21-work-calendar-workload-timesheet.md` §2). Rollback `database/rollback/V092__work_calendar.down.sql` **từ chối** (THROW 50092, không đổi gì) khi đã có ngày trong lịch làm việc, lịch lặp không phải `KEEP` hoặc lần lặp đã dời.
V087: rollback **từ chối** (THROW 50087, không đổi gì) khi đã có mẫu/lịch/lần lặp/công việc tạo từ mẫu, hoặc báo cáo/dashboard/mẫu Excel/công thức tenant/chính sách trường dùng chỉ số, chiều, nguồn của V087; nếu không thì gỡ toàn bộ và khôi phục `rpt.vw_ProjectTask` của V084.

## Ghi chú để gộp vào tài liệu chung

Đã gộp vào 03/05/06/07/08.

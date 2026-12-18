# 20. Quản lý công việc (Work Management)

> Màn hình `/work-management` và tab **Công việc** trong chi tiết dự án. Nền tảng: `docs/PROJECT_TASK_ARCHITECTURE_AUDIT.md` (Phase 0).
> Không sao chép giao diện, mã nguồn hay thương hiệu của sản phẩm khác; dùng design system Conbase.

## 1. Trạng thái các phase

| Phase | Phạm vi | Trạng thái |
|---|---|---|
| 0 | Audit kiến trúc | Xong (`PROJECT_TASK_ARCHITECTURE_AUDIT.md`) |
| 1 | Công việc lõi (V084) | **Xong** – migration + rollback đã thử, API, UI, kiểm thử tích hợp, vitest, E2E |
| 2 | Gantt (V085): phụ thuộc FS/SS/FF/SF + độ trễ, mốc, phiên bản kế hoạch, kế hoạch/thực tế/dự báo, đường găng, kéo/giãn có xem trước + xác nhận | **Xong** – migration + rollback đã thử, API, UI, kiểm thử engine + tích hợp, vitest, E2E |
| 3 | Lịch, workload (dữ liệu HrOnline, không sao chép), timesheet (V086) | **Xong** – migration + rollback đã thử, API, UI, kiểm thử engine + tích hợp, vitest, E2E; chi tiết và giới hạn: `21-work-calendar-workload-timesheet.md` |
| 4 | Dashboard/mẫu báo cáo qua Report Studio, mẫu công việc, công việc lặp lại | Xong (V087) – xem `docs/22-work-templates-reporting.md` |
| 5 | AI (chỉ bản nháp, người dùng xác nhận) | **Xong** – V088 (`ai.WorkDraft`) + rollback đã thử, API, UI, kiểm thử unit + tích hợp (nhà cung cấp giả lập), vitest, E2E; xem `23-work-ai.md` |
| 6 | Tích hợp xây dựng (WBS, hợp đồng, BOQ, mua hàng, nghiệm thu) (V089) | **Xong** – liên kết công việc ↔ bản ghi, tạo công việc từ bản ghi, đề xuất tiến độ WBS qua xác nhận có sẵn, thông báo đổi trạng thái; migration + rollback đã thử, API, UI, kiểm thử tích hợp, vitest, E2E. Hạn chế: `docs/24-work-construction-integration.md` mục 5 |

## 2. Nguyên tắc dữ liệu (không trùng lặp)

- Công việc nằm trong bảng **có sẵn** `prj.ProjectTask`; V084 chỉ thêm cột. Không có bảng công việc thứ hai, không có WBS thứ hai (`WbsItemId` trỏ về `prj.WbsItem`).
- `prj.ProjectTask.Status` vẫn là 4 nhóm cố định (TODO · IN_PROGRESS · DONE · CANCELLED) mà dashboard và bộ đếm dự án đang dùng; trạng thái chi tiết của doanh nghiệp nằm ở `StatusCode` → `prj.TaskStatus.Category`. Mỗi lần chuyển trạng thái cập nhật cả hai trong cùng giao dịch.
- Tệp đính kèm dùng lại `doc.Document` + `doc.DocumentLink` (EntityName `prj.ProjectTask`) – kiểm tra phần mở rộng + magic bytes như mọi tệp khác.
- Thông báo dùng lại `core.Notification`, thêm `DedupKey` để một yêu cầu gửi lại hoặc tác vụ nhắc chạy lại **không** gửi trùng.
- Người dùng lấy từ `core.AppUser` (chỉ người dùng nội bộ còn hiệu lực); không sao chép dữ liệu nhân sự.
- % hoàn thành công việc **không** được đồng bộ vào khối lượng/tiến độ vật lý của dự án.
- Gantt (V085): mốc tiến độ của công việc là cột `IsMilestone` trên `prj.ProjectTask` (không tạo bảng mốc thứ hai; mốc hợp đồng `prj.Milestone` có sẵn được **hiển thị** ở hàng đầu Gantt, không sao chép). Phụ thuộc công việc ở `prj.TaskDependency` (phụ thuộc WBS vẫn ở `prj.WbsDependency`). Phiên bản kế hoạch dùng lại `prj.WbsBaseline`: một lần “Lưu phiên bản kế hoạch” chụp cả WBS và công việc (`prj.TaskBaselineItem`), nên không có hai danh sách baseline.

## 3. Quy tắc nghiệp vụ (thực thi ở server)

| Quy tắc | Mã lỗi / HTTP |
|---|---|
| Tạo/sửa/xóa công việc cần `prj.task.manage` trong phạm vi dự án; dự án phải đang thực hiện khi tạo | 403 · 422 `PROJECT_NOT_OPEN` |
| Xem: người trong phạm vi dự án (`prj.task.view`) **hoặc** người được giao / thành viên của công việc; ngoài ra 404 (không lộ sự tồn tại) | 404 |
| Mã công việc `CV-yyyy-nnnnn` sinh theo công ty (chỉ mục duy nhất `UX_prj_ProjectTask_TaskNo`) | – |
| Công việc con cùng dự án, tối đa 5 cấp, không vòng lặp; cha phải còn mở | 400 |
| Không xóa khi còn công việc con; không sửa khi đã đóng | 422 `TASK_HAS_SUBTASKS` · `TASK_CLOSED` |
| Chuyển trạng thái theo bước chuyển cấu hình (không cấu hình = tự do) | 422 `TRANSITION_NOT_ALLOWED` |
| Giới hạn WIP theo cột, tính trong một dự án | 422 `WIP_LIMIT` |
| Không hoàn thành khi còn công việc con mở | 422 `OPEN_SUBTASKS` |
| Công việc "cần duyệt": **người thực hiện không tự duyệt**; chỉ người duyệt của công việc (hoặc người quản lý khi công việc chưa có người duyệt) đưa sang nhóm DONE | 403 |
| Người thực hiện không được làm người duyệt công việc của mình | 400 |
| Chỉ người quản lý mới hủy công việc | 403 |
| Người theo dõi chỉ xem; người thực hiện/phối hợp/duyệt được cập nhật tiến độ, checklist, bình luận | 403 |
| Khóa lạc quan: mọi ghi dùng `rowVersion` | 409 `CONCURRENCY_CONFLICT` |
| Bình luận có `clientRequestId`: gửi lại sau lỗi mạng chỉ lưu và thông báo một lần | – |
| Nhắc tên (@): chỉ người đã tham gia; người quản lý nhắc được người ngoài (người đó trở thành người theo dõi); tối đa 20 | 403 · 400 |
| Quy trình: 1 trạng thái bắt đầu (nhóm TODO), mỗi nhóm có ít nhất 1 trạng thái đang dùng, không xóa trạng thái đã có (chỉ ngừng dùng), không ngừng dùng trạng thái còn công việc mở, mọi trạng thái phải tới được | 400 · 422 `STATUS_IN_USE` |
| Nhắc việc (`TaskReminderScheduler`, 15 phút/lần, trễ 2 phút khi khởi động): nhắc theo `ReminderAt` và báo quá hạn một lần/ngày; khóa chống trùng `task:{id}:reminder:{thời điểm}` / `task:{id}:overdue:{ngày}` | – |
| Mọi thay đổi ghi `core.AuditLog` | – |

### Gantt (V085)
| Quy tắc | Mã lỗi / HTTP |
|---|---|
| Trục ngày liên tục, ngày lịch (chưa có lịch làm việc/ngày lễ trong Conbase): công việc chiếm [bắt đầu, hạn + 1); mốc là một điểm (bắt đầu = hạn, ràng buộc `CK_prj_ProjectTask_Milestone`) | 400 |
| FS: bắt đầu(sau) ≥ kết thúc(trước) + trễ · SS: bắt đầu(sau) ≥ bắt đầu(trước) + trễ · FF: kết thúc(sau) ≥ kết thúc(trước) + trễ · SF: kết thúc(sau) ≥ bắt đầu(trước) + trễ; trễ −365…365 ngày | 400 |
| Phụ thuộc cùng dự án, không tự phụ thuộc, không trùng, **không vòng lặp** | 400 · 422 `DEPENDENCY_EXISTS` · `DEPENDENCY_CYCLE` |
| Xem trước (`/preview`) không ghi gì; dời tự động chỉ **về sau**, giữ thời lượng; công việc đã đóng (Hoàn thành/Hủy) không bao giờ bị dời | – |
| Áp dụng chỉ lưu đúng các ngày người dùng đã xác nhận, mỗi công việc kèm `rowVersion`; khóa kế hoạch dự án (UPDLOCK) trong giao dịch; từ chối nếu còn phụ thuộc chạm tới công việc đổi bị vi phạm | 409 `CONCURRENCY_CONFLICT` · 422 `DEPENDENCY_VIOLATION` |
| Không dời công việc đã đóng; dự án phải đang thực hiện; tối đa 500 thay đổi, mỗi công việc một lần | 422 `TASK_CLOSED` · `PROJECT_NOT_OPEN` · 400 |
| Thêm phụ thuộc + các ngày phải dời (từ bản xem trước) lưu nguyên tử trong một giao dịch | – |
| Xóa công việc xóa luôn phụ thuộc của nó | – |
| Đường găng (CPM): sớm nhất tính từ ngày bắt đầu kế hoạch của từng công việc và các phụ thuộc; muộn nhất lùi từ ngày kết thúc dự án; dự trữ ≤ 0 = găng. Công việc đã đóng không tham gia | – |
| Dự báo: việc đã xong theo ngày thực tế; việc đang làm kết thúc không sớm hơn kế hoạch và không sớm hơn hôm nay + phần còn lại theo % hoàn thành; việc chưa bắt đầu khi đã tới ngày thì bắt đầu từ hôm nay; sau đó dời theo phụ thuộc. Không bao giờ dự báo sớm hơn kế hoạch | – |
| Đổi hạn báo người thực hiện một lần (`task:{id}:due:{yyyyMMdd}`), trừ khi chính họ đổi; ghi `core.AuditLog` hành động `RESCHEDULE` | – |
| Xem Gantt: `prj.task.view` trong phạm vi dự án (tối đa 2.000 công việc, `truncated`); thay đổi: `prj.task.manage`; lưu phiên bản kế hoạch: `prj.wbs.manage` (API WBS có sẵn) | 403 · 404 |

Tenant và công ty luôn lấy từ danh tính đã xác thực; client không gửi `tenantId`.

## 4. Quyền

| Quyền | Ý nghĩa | Mặc định |
|---|---|---|
| `prj.task.view` | Xem công việc của dự án trong phạm vi, My Work, Kanban | Mẫu vai trò Giám đốc dự án, Ban lãnh đạo, Chỉ xem, Kho, Mua hàng, Kinh doanh, QS, Kế toán, Kỹ sư công trường |
| `prj.task.manage` | Tạo, sửa, xóa, hủy, giao việc, thêm thành viên | Giám đốc dự án, Quản trị doanh nghiệp |
| `prj.task.config` | Sửa quy trình trạng thái (áp dụng cho **cả doanh nghiệp**) | Chỉ Quản trị doanh nghiệp – mẫu Giám đốc dự án (phạm vi dự án) cố ý **không** có quyền này |

Quyền mới được gán tự động vào các mẫu vai trò khi API khởi động (`Bootstrapper.SyncPermissionsAsync`), chỉ thêm, không bớt quyền đang có.

## 5. API (`/api/work`)
Xem `docs/06-api.md` mục *Quản lý công việc*.

## 6. Giao diện
- `/work-management` – tab **Việc của tôi** (thẻ đếm: đang mở, quá hạn, đến hạn hôm nay, tuần này, đang theo dõi – bấm để lọc), **Danh sách** (tìm, lọc nhóm/ưu tiên/đang mở/quá hạn/việc tôi tham gia), **Kanban** (chọn dự án; kéo thả **và** ô chọn "Chuyển trạng thái" thay cho kéo thả – WCAG 2.2 tiêu chí 2.5.7; đầu cột hiện số lượng/giới hạn WIP), **Quy trình** (chỉ `prj.task.config`).
- Hộp thoại chi tiết (`?task=id`, mở được bằng đường link): Chi tiết, Việc con, Kiểm tra, Thành viên, Bình luận, Tệp, Lịch sử. Bảng Kanban và hộp chi tiết chỉ đưa ra các bước chuyển mà server cho phép (ví dụ người thực hiện việc cần duyệt không thấy "Hoàn thành").
- Tab **Gantt** (`?view=gantt&project=ID`): ngăn trái là danh sách công việc theo cây (mã, tên, nhãn chữ **Găng** / **Trễ**, nút **Sửa ngày**), ngăn phải là biểu đồ SVG cuộn ngang. Thang Ngày / Tuần / Tháng / Quý / Năm. Mỗi dòng: thanh kế hoạch (phần đậm = % hoàn thành, viền đủ tương phản), vạch thực tế (xanh lá), vạch dự báo (cam khi trễ), vạch phiên bản đã lưu (xám) khi chọn so sánh; mốc là hình thoi; mốc hợp đồng của dự án ở hàng đầu; đường “Hôm nay”; mũi tên phụ thuộc (đỏ nét đứt khi bị vi phạm). Kéo thanh để dời, kéo hai đầu để đổi ngày → hộp **Xác nhận đổi lịch** liệt kê việc đổi và việc *Tự dời theo phụ thuộc*, ngày kết thúc trước/sau; nút xác nhận bị khóa khi còn vi phạm. **Sửa ngày** là cách thay kéo thả bằng bàn phím (WCAG 2.2 – 2.5.7). Bảng **Phụ thuộc** bên dưới là bản văn bản của các mũi tên (có nút Xóa). **Thêm phụ thuộc** và **Lưu phiên bản kế hoạch** chỉ hiện với người có quyền.
- Biểu mẫu công việc có ô **Đây là mốc tiến độ** (chỉ một ngày).
- Chi tiết dự án → tab **Công việc** (nhóm Chung).
- Menu: nhóm *Dự án* → **Quản lý công việc**.

## 7. Báo cáo
Nguồn Report Studio `TASK` (`rpt.vw_ProjectTask`, quyền `prj.task.view`, lọc theo tenant/công ty/dự án như các nguồn khác): mã, tên, dự án, trạng thái, nhóm, ưu tiên, người thực hiện, hạn, % hoàn thành, giờ ước tính, cờ đang mở/quá hạn. Dashboard công việc dựng bằng Report Studio, không có màn hình báo cáo riêng.

## 8. Migration & rollback
- `database/migrations/V084__work_management_core.sql` (idempotent, tự chạy khi API khởi động).
- `database/rollback/V084__work_management_core.down.sql`: **từ chối** (THROW 50084, không thay đổi gì) khi đã có công việc dùng dữ liệu mới (có mã công việc hoặc công việc cha, thành viên, mục kiểm tra, bình luận, lịch sử trạng thái). Nếu không: bỏ 6 bảng mới, các cột/ràng buộc/chỉ mục đã thêm vào `prj.ProjectTask`, `core.Notification.DedupKey`, view `rpt.vw_ProjectTask`, ngừng (không xóa) nguồn `TASK`. Các dòng `prj.ProjectTask` cũ và cột `Status` được giữ. Sau đó xóa dòng 84 trong `dbo.SchemaVersion` và triển khai lại bản ứng dụng trước V084. Đã thử trên bản sao DB dev: lên lại, xuống bị chặn khi có dữ liệu, xuống khi trống, xuống lại, lên lại.

- `database/migrations/V085__work_management_gantt.sql`: cột `prj.ProjectTask.IsMilestone` + ràng buộc mốc; bảng `prj.TaskDependency`, `prj.TaskBaselineItem`.
- `database/rollback/V085__work_management_gantt.down.sql`: **từ chối** (THROW 50085) khi đã có phụ thuộc, dòng phiên bản kế hoạch của công việc hoặc công việc là mốc; nếu không thì bỏ 2 bảng, ràng buộc và cột. Phiên bản WBS (`prj.WbsBaseline`) không bị đụng tới. Sau đó xóa dòng 85 trong `dbo.SchemaVersion`. Đã thử trên bản sao DB dev (lên lại → xuống bị chặn khi có mốc → xuống → xuống lại → lên).

## 9. Kiểm thử
- Tích hợp: `tests/Conbase.Tests/Integration/WorkManagementTests.cs` (vòng đời + việc con + checklist + 409; duyệt hai người; quy trình + WIP; phạm vi + cách ly tenant; bình luận chống trùng + nhắc tên + thông báo một lần; đính kèm; tác vụ nhắc chạy lại/giả lập sập không gửi trùng + view báo cáo).
- Giao diện: `web/src/__tests__/workManagement.test.tsx` (9 test, gồm hồi quy: để trống *Giờ ước tính* không bị báo lỗi; người thực hiện việc cần duyệt không thấy đích *Hoàn thành* trên Kanban).
- E2E: `web/e2e/work-management.e2e.cjs` (quản trị tạo việc qua hộp thoại, kỹ sư dùng điện thoại chuyển trạng thái trên Kanban không kéo thả, checklist, bình luận; API từ chối tự duyệt 403 và rowVersion cũ 409; người khác duyệt hoàn thành; quy trình; tab dự án; không tràn ngang trên điện thoại).
- Gantt – engine: `tests/Conbase.Tests/Unit/GanttEngineTests.cs` (FS/SS/FF/SF với trễ dương/âm, mốc, dời bắc cầu chỉ về sau và không dời việc đã đóng, vòng lặp, đường găng + dự trữ, dự báo theo thực tế/%/hôm nay).
- Gantt – tích hợp: `tests/Conbase.Tests/Integration/GanttTests.cs` (xem trước không ghi; thêm phụ thuộc kèm dời ngày nguyên tử; trùng/vòng lặp/loại/trễ sai; găng + dự trữ; áp dụng một phần bị từ chối `DEPENDENCY_VIOLATION`; thiếu/cũ `rowVersion` 400/409; mốc; thông báo đổi hạn một lần; `TASK_CLOSED`; xóa công việc xóa phụ thuộc; phiên bản kế hoạch giữ ngày cũ; không phụ thuộc chéo dự án; kỹ sư chỉ xem 403 khi sửa; người ngoài dự án 403/404).
- Gantt – giao diện: `web/src/__tests__/workGantt.test.tsx` (ngày theo UTC, kéo/giãn, điểm neo mũi tên, nhãn thang; nhãn Găng bằng chữ; người chỉ xem không có nút sửa; xem trước rồi mới lưu; không xác nhận được khi vi phạm; so sánh phiên bản; mốc trong biểu mẫu).
- Gantt – E2E: `web/e2e/work-gantt.e2e.cjs` (thêm phụ thuộc qua hộp thoại – xem trước không ghi; kéo thanh bằng chuột 3 ngày – việc sau tự dời; sửa mốc bằng bàn phím; người khác sửa giữa xem trước và xác nhận → 409 hiện trong hộp thoại, không ghi đè; lưu + so sánh phiên bản; các thang Ngày→Năm; xóa phụ thuộc; kỹ sư trên điện thoại chỉ xem, API sửa 403, không tràn ngang).

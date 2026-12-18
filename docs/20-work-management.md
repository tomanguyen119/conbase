# 20. Quản lý công việc (Work Management)

> Màn hình `/work-management` và tab **Công việc** trong chi tiết dự án. Nền tảng: `docs/PROJECT_TASK_ARCHITECTURE_AUDIT.md` (Phase 0).
> Không sao chép giao diện, mã nguồn hay thương hiệu của sản phẩm khác; dùng design system Conbase.

## 1. Trạng thái các phase

| Phase | Phạm vi | Trạng thái |
|---|---|---|
| 0 | Audit kiến trúc | Xong (`PROJECT_TASK_ARCHITECTURE_AUDIT.md`) |
| 1 | Công việc lõi (V084) | **Xong** – migration + rollback đã thử, API, UI, kiểm thử tích hợp, vitest, E2E |
| 2 | Gantt (phụ thuộc, mốc, baseline, đường găng) | Chưa làm |
| 3 | Lịch, workload (dữ liệu HrOnline, không sao chép), timesheet | Chưa làm |
| 4 | Dashboard/mẫu báo cáo qua Report Studio | Nguồn `TASK` đã có từ V084; mẫu dashboard chưa làm |
| 5 | AI (chỉ bản nháp, người dùng xác nhận) | Chưa làm |
| 6 | Tích hợp xây dựng (WBS, hợp đồng, BOQ, mua hàng, nghiệm thu) | Chỉ có liên kết WBS tùy chọn; phần còn lại chưa làm |

## 2. Nguyên tắc dữ liệu (không trùng lặp)

- Công việc nằm trong bảng **có sẵn** `prj.ProjectTask`; V084 chỉ thêm cột. Không có bảng công việc thứ hai, không có WBS thứ hai (`WbsItemId` trỏ về `prj.WbsItem`).
- `prj.ProjectTask.Status` vẫn là 4 nhóm cố định (TODO · IN_PROGRESS · DONE · CANCELLED) mà dashboard và bộ đếm dự án đang dùng; trạng thái chi tiết của doanh nghiệp nằm ở `StatusCode` → `prj.TaskStatus.Category`. Mỗi lần chuyển trạng thái cập nhật cả hai trong cùng giao dịch.
- Tệp đính kèm dùng lại `doc.Document` + `doc.DocumentLink` (EntityName `prj.ProjectTask`) – kiểm tra phần mở rộng + magic bytes như mọi tệp khác.
- Thông báo dùng lại `core.Notification`, thêm `DedupKey` để một yêu cầu gửi lại hoặc tác vụ nhắc chạy lại **không** gửi trùng.
- Người dùng lấy từ `core.AppUser` (chỉ người dùng nội bộ còn hiệu lực); không sao chép dữ liệu nhân sự.
- % hoàn thành công việc **không** được đồng bộ vào khối lượng/tiến độ vật lý của dự án.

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
- Chi tiết dự án → tab **Công việc** (nhóm Chung).
- Menu: nhóm *Dự án* → **Quản lý công việc**.

## 7. Báo cáo
Nguồn Report Studio `TASK` (`rpt.vw_ProjectTask`, quyền `prj.task.view`, lọc theo tenant/công ty/dự án như các nguồn khác): mã, tên, dự án, trạng thái, nhóm, ưu tiên, người thực hiện, hạn, % hoàn thành, giờ ước tính, cờ đang mở/quá hạn. Dashboard công việc dựng bằng Report Studio, không có màn hình báo cáo riêng.

## 8. Migration & rollback
- `database/migrations/V084__work_management_core.sql` (idempotent, tự chạy khi API khởi động).
- `database/rollback/V084__work_management_core.down.sql`: **từ chối** (THROW 50084, không thay đổi gì) khi đã có công việc dùng dữ liệu mới (có mã công việc hoặc công việc cha, thành viên, mục kiểm tra, bình luận, lịch sử trạng thái). Nếu không: bỏ 6 bảng mới, các cột/ràng buộc/chỉ mục đã thêm vào `prj.ProjectTask`, `core.Notification.DedupKey`, view `rpt.vw_ProjectTask`, ngừng (không xóa) nguồn `TASK`. Các dòng `prj.ProjectTask` cũ và cột `Status` được giữ. Sau đó xóa dòng 84 trong `dbo.SchemaVersion` và triển khai lại bản ứng dụng trước V084. Đã thử trên bản sao DB dev: lên lại, xuống bị chặn khi có dữ liệu, xuống khi trống, xuống lại, lên lại.

## 9. Kiểm thử
- Tích hợp: `tests/Conbase.Tests/Integration/WorkManagementTests.cs` (vòng đời + việc con + checklist + 409; duyệt hai người; quy trình + WIP; phạm vi + cách ly tenant; bình luận chống trùng + nhắc tên + thông báo một lần; đính kèm; tác vụ nhắc chạy lại/giả lập sập không gửi trùng + view báo cáo).
- Giao diện: `web/src/__tests__/workManagement.test.tsx` (9 test, gồm hồi quy: để trống *Giờ ước tính* không bị báo lỗi; người thực hiện việc cần duyệt không thấy đích *Hoàn thành* trên Kanban).
- E2E: `web/e2e/work-management.e2e.cjs` (quản trị tạo việc qua hộp thoại, kỹ sư dùng điện thoại chuyển trạng thái trên Kanban không kéo thả, checklist, bình luận; API từ chối tự duyệt 403 và rowVersion cũ 409; người khác duyệt hoàn thành; quy trình; tab dự án; không tràn ngang trên điện thoại).

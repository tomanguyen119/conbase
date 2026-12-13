# 07 – Màn hình & hệ thống giao diện

## Design system (`web/src/design-system`)
| Token | Giá trị |
|---|---|
| Primary / Primary Dark | `#2563EB` / `#1D4ED8` |
| Navy (sidebar) | `#172B4D` |
| Nền / Bề mặt / Viền | `#F8FAFC` / `#FFFFFF` / `#E2E8F0` |
| Chữ chính / phụ | `#172033` / `#64748B` |
| Success / Warning / Danger / Info | `#16A34A` / `#D97706` / `#DC2626` / `#0284C7` |
| Font | Inter (variable, đóng gói cục bộ) |
| Breakpoint | `<640` di động · `640–1023` tablet · `≥1024` desktop · `≥1440` màn hình rộng |

Thành phần: Button, IconButton, Field (nhãn + gợi ý + lỗi gắn `aria-describedby`/`aria-invalid` qua context), Input, Select, Textarea, Checkbox, Badge, Card, Modal (bẫy focus, Esc, trả focus; dạng bottom-sheet trên di động), Tabs (WAI-ARIA, phím mũi tên), Toast, EmptyState/ErrorState, Skeleton, ProgressBar.
Thành phần nghiệp vụ: **DataTable** phân trang/sắp xếp phía server, tự chuyển thành **thẻ** dưới 1024px; PartnerPicker (combobox tìm kiếm server); ConfirmDialog (lý do bắt buộc); Can/useCan (ẩn hành động theo quyền).

Khả năng truy cập (WCAG 2.2 AA): tương phản màu theo bảng trên, vùng chạm ≥ 40–44px, link “Bỏ qua tới nội dung”, focus ring rõ, `prefers-reduced-motion`, bảng có `caption`/`aria-sort`, biểu đồ có mô tả văn bản + bảng số liệu tương đương.

## Bố cục
- **Desktop:** sidebar 248px (thu gọn 72px, nhớ lựa chọn) · header: breadcrumb, tìm kiếm toàn cục (Ctrl+K – dự án, đối tác), chọn công ty, Tạo mới, thông báo, tài khoản.
- **Di động:** header gọn (logo, breadcrumb, thông báo) + **thanh điều hướng đáy 5 mục**: Trang chủ · Dự án · Công việc (thông báo & nhắc việc) · Phê duyệt (badge số chờ duyệt) · Cá nhân.
- Trạng thái danh sách (tìm kiếm, lọc, sắp xếp, trang) lưu trên URL → chia sẻ/tải lại không mất.

## Màn hình đã có (dữ liệu thật qua API)
| Đường dẫn | Màn hình | Quyền cần |
|---|---|---|
| `/login` | Đăng nhập (mã doanh nghiệp, hiện/ẩn mật khẩu, thông báo lỗi) | – |
| (tự động) | Đổi mật khẩu bắt buộc | – |
| `/` | Bảng điều khiển: chờ tôi duyệt (quá hạn SLA), dự án đang thi công, tổng giá trị HĐ/ngân sách, dự án chậm; biểu đồ theo trạng thái; danh sách cần chú ý | đăng nhập (phần dự án cần `prj.project.view`) |
| `/projects` | Danh sách dự án + lọc + xuất Excel | `prj.project.view` |
| `/projects/new`, `/projects/:id/edit` | Form dự án (chủ đầu tư, tiền tệ, ngân sách, ngày, chi nhánh, QLDA) | `prj.project.create` / `update` |
| `/projects/:id` | Chi tiết: Tổng quan (giá trị, tiến độ, dữ liệu liên kết các phân hệ) · Thành viên · Tài liệu · Phê duyệt; trình kích hoạt, chuyển trạng thái, xóa | `prj.project.view` (+ hành động theo quyền) |
| `/partners`, `/partners/new`, `/partners/:id[/edit]` | Đối tác: danh sách/lọc vai trò, form, người liên hệ, tài khoản ngân hàng | `core.partner.view` / `manage` |
| `/approvals` | Hộp phê duyệt (chờ duyệt / đã xử lý), tuyến duyệt + lịch sử, Duyệt/Trả lại/Từ chối | đăng nhập |
| `/documents` | Kho tài liệu, tải lên (kéo thả), phiên bản, tải xuống | `doc.document.view` |
| `/notifications` | Thông báo & nhắc việc | đăng nhập |
| `/me` | Cá nhân: công ty, quyền của tôi, đổi mật khẩu, đăng xuất | đăng nhập |
| `/admin/users` | Người dùng: tạo, khóa/mở, đặt lại mật khẩu, gán vai trò × phạm vi | `core.user.view` |
| `/admin/roles` | Vai trò & ma trận quyền theo phân hệ | `core.role.view` |
| `/admin/audit` | Nhật ký hệ thống, xem JSON trước/sau | `core.audit.view` |

## Màn hình theo lộ trình
Chưa đưa vào menu vì API chưa có (không làm màn hình giả): Cổng nhà cung cấp, Đấu thầu, Thầu phụ, Danh mục vật tư (mã UNSPSC/MasterFormat/OmniClass), Mua hàng/RFQ, Kho, Nhật ký thi công, Nghiệm thu, Tài chính, **Kế hoạch thanh toán tuần**, Thiết bị, Report builder, Trợ lý AI, cấu hình Workflow, Công ty/Chi nhánh/Kỳ kế toán. Mỗi màn hình sẽ dùng lại DataTable, Field, Modal, workflow timeline và upload tài liệu hiện có.

## Cấu trúc thư mục `web/src`
`components/` · `layouts/` · `pages/` · `modules/` (workflow, documents) · `hooks/` · `services/` (http, api, queryClient, tokenStore) · `stores/` (auth, ui, breadcrumb) · `types/` · `utils/` · `design-system/`.

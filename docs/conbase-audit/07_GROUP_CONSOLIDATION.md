# 07 – Tập đoàn, trường tùy biến, mẫu in, trạng thái cấu hình được (thiết kế Đợt 7)

Yêu cầu: Master Prompt Phần III (phần còn lại sau Đợt 5). Hiện trạng: `discovery/A` mục 1, 2 và mục 8 (khoảng trống 3, 4, 5).

## 1. Hợp nhất số liệu tập đoàn

Hiện trạng: `core.Company.ParentCompanyId` có FK và chống vòng lặp nhưng không được dùng; mọi truy vấn lọc theo công ty đang chọn.

- **Phạm vi xem hợp nhất:** người dùng chỉ thấy số liệu hợp nhất của các công ty mà họ **đã được gán** (`core.UserCompany`) và có quyền `group.view` ở từng công ty đó. Không mở rộng quyền theo cây công ty: được gán công ty mẹ không tự thấy công ty con. Công ty không có quyền bị loại khỏi kết quả và được ghi rõ "không có quyền xem" (không âm thầm bỏ).
- **Báo cáo hợp nhất (chỉ đọc):** danh mục dự án (giá trị HĐ, đã nghiệm thu, chi phí thực hiện, EAC), công nợ phải thu / phải trả, dòng tiền theo kỳ, lãi lỗ dự án. Số liệu lấy từ đúng các truy vấn / view đang dùng cho từng công ty, cộng theo công ty; mỗi dòng có cột công ty để truy ngược. Tiền tệ: quy về tiền hạch toán của từng công ty (hiện là VND); nếu các công ty khác tiền hạch toán thì báo cáo **từ chối cộng** và trả `GROUP_CURRENCY_MISMATCH` thay vì tự quy đổi.
- **Giao dịch nội bộ:** thêm cột `core.Partner.LinkedCompanyId` (FK `core.Company`, cùng tenant, NULL mặc định) để đánh dấu đối tác là công ty trong tập đoàn. Báo cáo hợp nhất có hai cột "tổng" và "loại trừ nội bộ" (bỏ công nợ / doanh thu / chi phí giữa hai công ty cùng trong phạm vi xem). Không tự sinh bút toán loại trừ trong sổ cái.

## 2. Trường tùy biến

Không có bảng tương tự trong hệ thống → thêm `core.CustomFieldDefinition` (TenantId, EntityType theo danh sách trắng, Code, Label, DataType TEXT/NUMBER/DATE/BOOL/LOOKUP, Required, LookupType, SortOrder, IsActive) và `core.CustomFieldValue` (TenantId, DefinitionId, EntityId, giá trị theo kiểu trong các cột có kiểu: ValueText, ValueNumber decimal(19,4), ValueDate, ValueBool).
- Bản đầu áp cho: dự án, hợp đồng, đối tác, đơn hàng, nghiệm thu.
- Kiểm quyền: đọc / ghi theo quyền của chứng từ gốc. Trường bắt buộc chỉ kiểm khi tạo / sửa chứng từ sau thời điểm bật (chứng từ cũ không bị khóa).
- Không cho xóa định nghĩa đã có giá trị (chỉ ngừng dùng). Không dùng JSON trong SQL (SQL 2014).

## 3. Mẫu in chứng từ

Dùng lại cơ chế xuất đã có (kiểm tra `rpt` / Excel export trước khi viết). Thêm mẫu in theo tenant cho biên bản nghiệm thu, đề nghị thanh toán, phiếu xuất / nhập kho, đơn hàng: mẫu là tệp Excel do doanh nghiệp tải lên với các ô đánh dấu trường; hệ thống điền số liệu thật của chứng từ. Không kèm mẫu pháp lý soạn sẵn. Lưu tệp qua kho tệp hiện có (`core.Attachment`/storage), không tạo kho tệp mới.

## 4. Trạng thái cấu hình được

Không thay CHECK trạng thái gốc của chứng từ tài chính (các quy tắc toàn vẹn Đợt 1–2 dựa vào chúng). Thay vào đó:
- **Bước nghiệp vụ bổ sung** (ví dụ "Chờ TVGS ký") cấu hình như bước trong quy trình duyệt `wf` với vai trò `SUPERVISION_CONSULTANT` (vai trò mẫu Đợt 5) – engine đã hỗ trợ nhiều bước, song song, trả về.
- **Nhãn trạng thái theo tenant**: bảng tra nhãn hiển thị (`core.Setting` khóa `status.<docType>.<code>.label`) – chỉ đổi chữ hiển thị, không đổi mã.

## 5. Kiểm thử

Hợp nhất = tổng từng công ty (dữ liệu tạo qua API ở hai công ty); người chỉ được gán một công ty không thấy công ty kia; loại trừ nội bộ đúng; khác tiền hạch toán → `GROUP_CURRENCY_MISMATCH`; trường tùy biến bắt buộc / kiểu dữ liệu / quyền; mẫu in điền đúng số liệu; nhãn trạng thái không đổi mã. Chế độ thường và SQL 2014 legacy.

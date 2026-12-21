# Phương án đã loại (Rejected)

| ID | Phương án bị loại | Thuộc quyết định | Lý do loại |
|---|---|---|---|
| R-001 | Điền sẵn tỷ lệ 6,5 / 5,5 / 8% làm mặc định khi tính dự toán | BAD-005 | Ghi cứng giá trị có tính pháp lý, không đúng với mọi loại công trình / thời điểm; doanh nghiệp phải tự khai báo mẫu |
| R-002 | Nghiệm thu vượt khối lượng hiện trường chỉ cảnh báo | BAD-002 | Cho phép thanh toán vượt khối lượng thực tế mà không có kiểm soát thứ hai |
| R-003 | QC CONDITIONAL bị khóa như FAIL | BAD-003 | Không đúng thực tế (vật liệu đạt có điều kiện vẫn được dùng theo điều kiện); làm tắc nghẽn thi công |
| R-004 | Ghi chi phí trả về công trường theo giá bình quân hiện tại | BAD-006 | Làm lệch chi phí dự án so với lần xuất gốc khi giá kho đã thay đổi |
| R-005 | Chặn chi phí thiết bị ở cổng chung cho dự án CLOSED (gồm cả thu hồi máy) | BAD-017 | Máy kẹt trạng thái IN_USE vĩnh viễn vì dự án đóng không mở lại được |
| R-006 | Thêm bảng trạng thái cấu hình được thay cho CHECK trạng thái chứng từ tài chính | BAD-014 | Phá vỡ các quy tắc toàn vẹn dựa trên trạng thái (khóa sổ, nghiệm thu, thanh toán); dùng bước `wf` thay thế |
| R-007 | Tự quy đổi ngoại tệ khi hợp nhất các công ty khác tiền hạch toán | BAD-015 | Chọn tỷ giá là quyết định kế toán; tự quy đổi tạo số liệu không có căn cứ |
| R-008 | Được gán công ty mẹ thì tự thấy số liệu công ty con | BAD-015 | Mở rộng quyền ngầm, trái nguyên tắc phân quyền tường minh |
| R-009 | Áp gói cấu hình loại hình ghi đè vai trò / quy trình đã có | BAD-013 | Làm mất cấu hình doanh nghiệp đã tinh chỉnh; vi phạm "không tự ý thay đổi cấu hình" |

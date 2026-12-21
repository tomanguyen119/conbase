# Xung đột giữa các agent

Ghi các trường hợp hai agent (hoặc hai bản sửa) xử lý cùng một nghiệp vụ theo hai cách, hoặc thay đổi chồng lên nhau, và cách giải quyết.

| ID | Agent / bản sửa | Nghiệp vụ | Mô tả xung đột | Nguyên nhân | Quyết định | Trạng thái |
|---|---|---|---|---|---|---|
| C-001 | D1-04 (EAC theo nhóm cam kết) × D1-05 (quyết toán đơn hàng PO_SETTLEMENT) | Dự báo chi phí | EAC trừ phần đã thực hiện hai lần: 8,9 tr thay vì 9,2 tr | Dòng PO_SETTLEMENT rơi vào nhóm riêng, không cùng nhóm `P:` của đơn | BAD-016 | Verified |
| C-002 | W2-02 (cổng chi phí nhân công) × W2-01 (chuỗi chi phí thiết bị) | Chi phí dự án đã đóng | Nhân công chặn dự án CLOSED / CANCELLED; thiết bị vẫn nhận chi phí nhập tay | W2-02 không được sửa tệp thiết bị (phạm vi W2-01) | BAD-017 thống nhất: chặn cả hai; thu hồi máy để BAD-P01 | Implemented |
| C-003 | D1-07 (phiên bản dự toán) × W2-07 (ngân sách từ dự toán) | Ngân sách lấy từ dự toán | Ngân sách đang chờ duyệt mà dự toán nguồn bị thay thế | Hai luồng đổi trạng thái độc lập | Chặn trình / duyệt với `BUDGET_SOURCE_ESTIMATE_SUPERSEDED`; người lập lấy lại số liệu | Implemented |
| C-004 | W2-06 (QcFindings trên dòng phiếu kho) × W2-04 (PrLineId trên dòng phiếu kho) | Phiếu xuất kho | Cùng sửa `StockLineDto`, câu SELECT kho, kiểu `BalanceItem` web | Hai bản sửa cùng tệp | Giữ cả hai trường (gộp mã) | Implemented |
| C-005 | W2-02 × W2-05 | Thẻ tài chính dự án (web) | Cùng chèn thẻ vào `ProjectFinanceCards.tsx` | Hai bản sửa cùng tệp | Giữ cả ba thẻ | Implemented |
| C-006 | Đánh số migration song song (Đợt 1, Đợt 2) | CSDL | Các nhóm nhận dải số riêng → số không liền | Làm song song | Đánh lại liền nhau khi gộp (V102–V108, V109–V113), sửa tham chiếu rollback / tài liệu | Implemented |
| C-007 | Tiến độ: Task (Work Management) × WBS (báo cáo tiến độ) | Tiến độ | Hai nguồn % hoàn thành và hai hệ phụ thuộc / CPM | Hai phân hệ xây dựng ở hai thời điểm | W2-08: WBS là nguồn chính, đồng bộ một chiều WBS → công việc lá; hợp nhất CPM để Đợt 6 | Một phần |

Quy tắc: không cho hai agent triển khai hai cách khác nhau cho cùng một nghiệp vụ. Khi gộp nhánh, mọi tệp bị hai nhóm cùng sửa phải được người gộp đọc lại và chạy test của cả hai nhóm.

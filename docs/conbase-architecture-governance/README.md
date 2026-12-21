# Quản trị kiến trúc nghiệp vụ ConBase (Agent 11)

Trung tâm tri thức và quyết định nghiệp vụ. Mọi thay đổi nghiệp vụ phải có mục trong `06-decisions/decision-log.md` trước khi triển khai.

| Thư mục | Nội dung |
|---|---|
| `01-business-domain/` | Mô hình miền xây dựng, các mô hình doanh nghiệp, thuật ngữ chung |
| `02-business-process/` | Sáu luồng nghiệp vụ chính: ai tạo, ai kiểm, ai duyệt, điều kiện chuyển bước |
| `03-business-rules/` | Quy tắc lõi (không cấu hình), quy tắc cấu hình được, đánh giá và hướng mở rộng Business Rule Engine |
| `04-data-governance/` | Nguồn dữ liệu chính thức, ánh xạ WBS – CBS – Cost Control, sở hữu dữ liệu, luồng dữ liệu liên phân hệ |
| `05-agent-questions/` | Câu hỏi của Agent 01–10 theo mẫu AGENT QUESTION |
| `06-decisions/` | Nhật ký quyết định, quyết định đã duyệt / bị loại / đang chờ |
| `07-conflicts/` | Xung đột giữa các agent và cách giải quyết |
| `08-validation/` | Kiểm thử tính linh hoạt (15 tình huống) và bất biến liên phân hệ |

Nguyên tắc ghi chép: mọi mô tả về hệ thống phải có bằng chứng (tệp:dòng, bảng/cột, tên test). Điểm pháp lý chưa có căn cứ ghi "cần xác minh căn cứ". Không ghi kế hoạch như thể đã có.
Liên quan: báo cáo kiểm toán `docs/conbase-audit/` (khảo sát, changelog từng đợt, rủi ro, test case).

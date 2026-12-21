# 03 – Business Process Center (thiết kế Đợt 3)

Yêu cầu: Master Prompt Phần IV (sơ đồ nghiệp vụ toàn doanh nghiệp) và Phần V (nút "Sơ đồ nghiệp vụ" ở mỗi phân hệ, 4 cấp, trạng thái lấy từ giao dịch thật).
Hiện trạng: chưa có (khảo sát `discovery/E` mục C2). Thư viện `@xyflow/react` đã có, đang dùng cho trình thiết kế quy trình duyệt.

## 1. Nguyên tắc

1. **Không có dữ liệu minh họa.** Mỗi bước trên sơ đồ gắn với một loại chứng từ có thật trong hệ thống. Số đếm, trạng thái và danh sách đều truy vấn từ bảng nghiệp vụ của tenant, trong phạm vi dữ liệu và quyền của người xem. Bước chưa có chứng từ tương ứng trong hệ thống được ghi rõ là "chưa hỗ trợ", không vẽ như đã có.
2. **Không tạo bảng nghiệp vụ trùng.** Định nghĩa sơ đồ là danh mục tĩnh trong mã (có kiểm thử), không lưu bản sao giao dịch. Không cần migration ở bản đầu.
3. **Quyền kiểm ở server.** Người dùng chỉ thấy bước và số liệu của phân hệ họ có quyền xem; số đếm áp phạm vi dữ liệu (công ty / dự án / được giao) giống màn hình danh sách tương ứng.
4. **Mọi truy vấn chạy được trên SQL Server 2014** và nằm trong danh sách trắng (không ghép SQL từ tham số).

## 2. Bốn cấp

| Cấp | Nội dung | Nguồn |
|---|---|---|
| 1 – Chuỗi giá trị doanh nghiệp | CRM → Đấu thầu → Hợp đồng → Dự toán / Ngân sách → Mua sắm → Kho → Thi công / Chất lượng → Nghiệm thu → Thanh toán / Công nợ → Kế toán → Báo cáo | Danh mục tĩnh; mỗi phân hệ hiện số chứng từ đang chờ xử lý |
| 2 – Quy trình của phân hệ | Ví dụ Mua sắm: Đề nghị mua → Hỏi giá → Chọn NCC → Đơn hàng → Giao hàng → Nhập kho → Hóa đơn → Đề nghị thanh toán → Chi tiền | Danh mục tĩnh; mỗi bước: số chứng từ theo trạng thái (lọc dự án / kỳ) |
| 3 – Chi tiết bước | Mục đích, vai trò thực hiện, chứng từ vào / ra, quy tắc kiểm soát đang áp dụng (ví dụ Q1–Q6, chặn vượt ngân sách), quy trình duyệt đang cấu hình cho loại chứng từ, liên kết tới danh sách đã lọc | Danh mục tĩnh + cấu hình `wf` thật của tenant |
| 4 – Chuỗi chứng từ thực tế | Từ một chứng từ cụ thể: các chứng từ trước / sau nó (ví dụ PO → các phiếu nhập → hóa đơn → đề nghị thanh toán → phiếu chi), kèm trạng thái và số tiền | Truy vết theo khóa ngoại có thật |

## 3. Backend

- `Application/Processes/ProcessCatalog.cs`: định nghĩa phân hệ, bước, cạnh; mỗi bước có `DocType` (khớp loại chứng từ `wf` khi có), quyền xem, đường dẫn danh sách web, khóa truy vấn số đếm.
- `ProcessMetricsRepository`: mỗi khóa truy vấn là một câu SQL cố định `COUNT(*) GROUP BY Status` có `TenantId`, `CompanyId`, lọc dự án tùy chọn, áp phạm vi dữ liệu dùng chung (`DataScope`).
- `DocumentTraceService`: tập luật truy vết theo cặp (loại chứng từ → loại liên quan, cột khóa). Giới hạn độ sâu 4 cấp và 200 nút; kiểm quyền xem từng loại, nút không có quyền hiển thị là "không có quyền xem" (không lộ số tiền).
- API: `GET /api/process-center/map` (cấp 1), `GET /api/process-center/modules/{key}?projectId=` (cấp 2 + số liệu), `GET /api/process-center/steps/{key}` (cấp 3), `GET /api/process-center/trace/{docType}/{id}` (cấp 4).
- Kiểm thử: số đếm khớp với API danh sách tương ứng trên dữ liệu tạo qua API; người không có quyền không thấy bước / số liệu; truy vết PO → nhập kho → hóa đơn → thanh toán đúng chuỗi; phạm vi dự án; chế độ SQL 2014.

## 4. Frontend

- Trang **Trung tâm quy trình** (`/process-center`): cấp 1 → bấm phân hệ mở cấp 2 (React Flow, chỉ đọc), bấm bước mở ngăn chi tiết cấp 3.
- Nút **"Sơ đồ nghiệp vụ"** trên đầu trang danh sách của mỗi phân hệ: mở cấp 2 của phân hệ đó, lọc theo dự án đang chọn.
- Nút **"Chuỗi chứng từ"** trên trang chi tiết chứng từ (PO, phiếu nhập, hóa đơn NCC, hợp đồng, nghiệm thu, hồ sơ thanh toán, đề nghị thanh toán): mở cấp 4.
- Thư mục `docs/conbase-audit/workflows/`: mỗi phân hệ một tệp Mermaid sinh từ cùng danh mục (một nguồn sự thật, có test so khớp).

## 5. Phạm vi bản đầu

Phân hệ: CRM / Đấu thầu, Hợp đồng, Dự toán – Ngân sách, Mua sắm, Kho, Thi công – Chất lượng, Nghiệm thu – Thanh toán, Công nợ – Tiền, Kế toán. Các phân hệ còn lại (BIM, Carbon, Báo cáo, AI) xuất hiện ở cấp 1 dưới dạng liên kết, không có cấp 2.

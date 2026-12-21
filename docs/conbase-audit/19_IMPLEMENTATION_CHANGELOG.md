# 19 – Nhật ký triển khai

## Đợt 1 – Toàn vẹn số liệu (H-01…H-08, M-01…M-22)

Căn cứ: `00_DISCOVERY_REPORT.md` (danh sách lỗi hợp nhất và Q1–Q6 đã được duyệt). 10 nhóm sửa chạy song song, mỗi nhóm trên nhánh riêng,
mỗi lỗi có test **thất bại trước khi sửa và đạt sau khi sửa** ở cả chế độ SQL Server thường và chế độ SQL 2014 (`CONBASE_TEST_SQLCOMPAT=legacy`).
Chi tiết thiết kế, test case và rủi ro của từng nhóm nằm ở `changelog/D1-01.md` … `changelog/D1-10.md`.

### Quyết định nghiệp vụ áp dụng (đã duyệt)

| Mã | Quyết định | Nơi áp dụng |
|---|---|---|
| Q1 | Không cho HOÀN THÀNH/ĐÓNG dự án khi còn nghiệm thu, đề nghị thanh toán, NCR, quyết toán đang mở. Nghiệm thu lập trước khi TẠM DỪNG vẫn được trình/duyệt. | D1-01, D1-02 |
| Q2 | Nghiệm thu vượt khối lượng hiện trường đã xác nhận bị chặn mặc định; cho phép khi có lý do + người duyệt thứ hai (cấu hình theo dự án). | D1-02 |
| Q3 | QC CONDITIONAL được xuất dùng, ghi điều kiện; FAIL khóa tồn, chỉ chuyển kho cách ly hoặc trả NCC. | D1-06 |
| Q4 | Gốc vay và chứng từ thuế không bao giờ là chi phí dự án. | D1-09 |
| Q5 | Bỏ tỷ lệ điền sẵn 6,5/5,5/8 %; bắt buộc chọn mẫu tổng hợp của doanh nghiệp. VAT kịch bản giá dự thầu không còn điền sẵn 8 %. | D1-08, gộp |
| Q6 | Hàng hoàn trả từ công trường ghi theo giá xuất ban đầu của dự án. | D1-06 |

### Thay đổi theo nhóm

| Nhóm | Lỗi | Nội dung chính | Migration |
|---|---|---|---|
| D1-01 | H-01, M-09 | Hủy/tạm dừng dự án hủy luồng duyệt kích hoạt đang chờ; handler kích hoạt chỉ chuyển PLANNING→ACTIVE; chặn hoàn thành/đóng khi còn chứng từ mở (`PROJECT_HAS_OPEN_ITEMS`). | – |
| D1-02 | H-08, M-07, M-08 | Chặn nghiệm thu theo trạng thái dự án; kiểm tra lại BOQ khi trình/duyệt dưới khóa; chặn vượt khối lượng hiện trường, ngoại lệ có lý do + người duyệt thứ hai; API chính sách theo dự án. | V102 |
| D1-03 | M-10, M-11, M-20, M-04 (thiết bị) | WBS ngừng dùng không tính tiến độ; báo cáo tiến độ phải khớp BOQ của WBS; tính đơn giá ngày thiết bị; điều động tương lai ở trạng thái PLANNED; chặn chi phí máy vào WBS đã quyết toán. | V103 |
| D1-04 | H-02, H-03, M-22 | EAC theo nhóm cam kết (không cộng trùng); ngân sách từ dự toán tách VL/NC/M theo mã CBS; chặn vượt ngân sách tính cả cam kết HĐ/VO. | – |
| D1-05 | H-06, M-02, M-03, M-06 | Hóa đơn không theo PO phải gắn phiếu nhập hoặc xác nhận chi phí trực tiếp; quyết toán đơn hàng điều chỉnh cam kết + chênh lệch giá (nguồn `PO_SETTLEMENT`); không chi vượt giá trị hàng đã nhận. | V104 |
| D1-06 | H-04, M-21, Q6, CX-02 | Khóa tồn hàng QC không đạt (`QcHoldQuantity`), kho cách ly, trạng thái CONDITIONAL; hoàn trả theo giá xuất của dự án; kiểm kê chỉ đóng băng vật tư chênh lệch; kiểm tra serial sau khóa kho. | V105 |
| D1-07 | H-07, M-14, B6, B10 | Nhập Excel làm tròn 6/4 chữ số và cảnh báo theo dòng; phiên bản dự toán + SUPERSEDED + `ESTIMATE_VERSION_OUTDATED`; nhãn xuất; BOQ đổi đồng thời trả 409. | V106 (sửa dữ liệu) |
| D1-08 | M-01, M-12, M-13, M-15, M-16, B11 | Quy đổi đơn vị định mức; hao phí tính ở server; chỉ dùng định mức đã ban hành, bộ giá còn hiệu lực; phân loại VL/NC/M nhất quán; bỏ tỷ lệ điền sẵn. | – |
| D1-09 | M-17, M-18, M-05, M-04 (nhân công) | Số lẻ theo loại tiền trên phiếu thu/chi; chống gửi trùng bằng `Idempotency-Key`; gốc vay/thuế không phân bổ dự án, thêm loại lãi vay; chặn trùng chi phí nhân công. | V107 |
| D1-10 | H-05, M-19, A B-04, A B-06 | Nhật ký kiểm toán lọc theo phạm vi dữ liệu (thêm ProjectId); số chứng từ theo ngày chứng từ; đồng bộ cơ hội ↔ gói thầu; Outbox claim có khóa + lease. | V108 |

### Thay đổi khi gộp (người tổng hợp)

- Đánh số lại migration của 10 nhánh thành dãy liên tục **V102 – V108** (kèm rollback cùng số trong `database/rollback/`). Kiểm tra lại toàn bộ tham chiếu số cũ
  trong rollback (`DELETE dbo.SchemaVersion WHERE Version = …`), comment migration và changelog.
- **Lỗi tương tác D1-04 × D1-05 (phát hiện khi gộp)**: dòng `PO_SETTLEMENT` không vào nhóm cam kết của dòng đơn hàng nên EAC bị trừ hai lần
  (ví dụ test: đơn 10.000.000, quyết toán 9.200.000 → EAC 8.900.000). Sửa: dòng quyết toán có dòng PO vào nhóm vật tư của dòng đó, dòng không có dòng PO vào nhóm
  của đơn; nhóm có cam kết âm tính phần còn lại = min(cam kết − thực hiện, 0). Test: `ProcurementCostIntegrityTests.M02_M06…` (EAC = 9.200.000 trước và sau khi xuất kho),
  `Unit.CostControlEacTests` (2 case mới).
- `TenderIntelTabs.tsx`: bỏ VAT điền sẵn 8 % trong kịch bản giá dự thầu, bắt buộc nhập (Q5 – không ghi cứng thuế suất).
- `database/checks/V106__estimate_versions.preview.sql`: truy vấn chỉ đọc liệt kê dự toán sẽ bị đánh lại phiên bản / chuyển SUPERSEDED, chạy trước khi triển khai lên CSDL thật.
- Hướng dẫn cài đặt WS2016/SQL 2014: số migration 101 → 108 cho gói từ Đợt 1.

### Kết quả kiểm thử (mã cuối cùng sau khi gộp)

| Bộ test | Chế độ | Kết quả |
|---|---|---|
| Backend `tests/Conbase.Tests` (unit + tích hợp qua API thật, mỗi lượt một CSDL mới) | SQL Server thường | **1283 / 1283 đạt**, 0 bỏ qua (9 phút 50 giây) |
| Backend `tests/Conbase.Tests` | `CONBASE_TEST_SQLCOMPAT=legacy` (SQL 2014, chặn cú pháp 2016+) | **1283 / 1283 đạt**, 0 bỏ qua (9 phút 51 giây) |
| Web `npx tsc --noEmit` | – | 0 lỗi |
| Web Vitest | – | **675 / 675 đạt** (91 tệp) |

Chưa chạy: E2E Playwright toàn bộ, mô phỏng 10 dự án với mã Đợt 1, kiểm thử trên SQL Server 2014 thật (máy demo). Các mục này làm khi đóng gói bản cài mới.

### Triển khai lên CSDL thật

1. Sao lưu đầy đủ CSDL.
2. Chạy `database/checks/V106__estimate_versions.preview.sql`, gửi danh sách cho người phụ trách dự toán xác nhận.
3. Triển khai gói mới (migration V102 – V108 chạy tự động bằng tài khoản migration).
4. Rollback: chạy file `database/rollback/V10x__*.down.sql` theo thứ tự ngược (V108 → V102) bằng tài khoản migration, rồi triển khai lại gói trước.
   Rollback V103 và V105 từ chối chạy khi đã có dữ liệu nghiệp vụ mới phụ thuộc (dòng chi phí đơn giá ngày; tồn đang khóa QC / kho cách ly). Rollback V104 giữ dòng sổ
   `PO_SETTLEMENT` (đối soát PO sẽ lệch đúng bằng phần điều chỉnh) và mất liên kết hóa đơn ↔ phiếu nhập. Xem comment đầu từng file.

Rủi ro còn lại: `18_RISK_REGISTER.md`.

# CONBASE ERP – Nền tảng ERP cho doanh nghiệp xây dựng

CONBASE quản lý toàn bộ vòng đời dự án xây dựng (cơ hội → đấu thầu → hợp đồng → mua hàng → kho → thi công → nghiệm thu → thanh toán → quyết toán) trên **một nguồn dữ liệu duy nhất**, lấy **Dự án** làm trung tâm. HRM/lương/bảo hiểm/thuế TNCN **không** xây lại mà tích hợp với **HrOnline**.

| Thành phần | Công nghệ |
|---|---|
| API | ASP.NET Core 8 Web API, C#, **Dapper** (không EF), SQL tham số hóa |
| CSDL | SQL Server 2019+ (204 bảng, 20 schema – sinh từ một mô hình duy nhất) |
| Bảo mật | JWT + refresh token xoay vòng, RBAC + quyền chi tiết + phạm vi dữ liệu, đa tenant/công ty/chi nhánh, audit log |
| Web | React 18 + TypeScript + Tailwind (Vite), responsive + điều hướng riêng cho di động |
| Kiểm thử | xUnit (202 test, chạy trên SQL Server thật), Vitest (90), Playwright E2E (12 kịch bản) |

## Trạng thái hiện tại

| Giai đoạn | Nội dung | Trạng thái |
|---|---|---|
| 0 | Kiến trúc, mô hình dữ liệu **đủ 18 phân hệ + AI** (bảng, khóa, chỉ mục, ràng buộc chống trùng) | ✅ Xong |
| 1 | Core Platform: xác thực, RBAC/phạm vi dữ liệu, quản trị, đối tác, dự án, workflow phê duyệt, tài liệu, thông báo, dashboard – **API + giao diện + test** | ✅ Xong |
| 2 | Thương mại đầu vào: danh mục vật tư + mã phân loại quốc tế, cổng nhà cung cấp, RFQ niêm phong, CRM, đấu thầu, BOQ/dự toán – **API + giao diện + test** | ✅ Xong |
| 3 | Mua hàng & hợp đồng: đề nghị mua → RFQ → chọn thầu → đơn mua hàng; gói thầu phụ + RFQ thầu phụ; hợp đồng chính/thầu phụ/cung cấp, phát sinh → phụ lục, bảo lãnh; sổ chi phí dự án (COMMITTED); tệp đính kèm & đơn hàng trên cổng NCC – **API + giao diện + test** | ✅ Xong |
| 4 | Kho & thi công: kho tổng/kho công trình, nhập theo PO, xuất/chuyển/trả/hao hụt, kiểm kê, thẻ kho, Nhập–Xuất–Tồn, giá bình quân di động; WBS + báo cáo tiến độ có xác nhận (4 mắt), nhật ký công trường, QA/QC + NCR, an toàn, sự cố; thiết bị (điều động, nhật ký máy, bảo dưỡng, chi phí vận hành); chi phí phát sinh (INCURRED) vào sổ chi phí dự án – **API + giao diện + test** | ✅ Xong |
| 5 | Nghiệm thu & tài chính: biên bản nghiệm thu theo đơn giá HĐ (INCURRED), hồ sơ thanh toán (tạm ứng, giữ lại bảo hành, VAT) → công nợ phải trả/phải thu, hóa đơn mua vào, tài khoản ngân hàng & sổ quỹ, **kế hoạch thanh toán tuần theo số dư khả dụng** → lệnh chi → **xác nhận chi bởi người khác người lập theo số tham chiếu ngân hàng** (SETTLED), ngân sách có phiên bản, dự báo chi phí, nhập chi phí nhân công từ HrOnline, quyết toán & thanh lý HĐ – **API + giao diện + test** | ✅ Xong |
| 6 | Phân tích & AI: **báo cáo động** chỉ trên danh mục nguồn `rpt.vw_*` đã kiểm duyệt (không có SQL tự do; truy vấn chạy dưới user CSDL chỉ-SELECT), xuất Excel/CSV, chia sẻ; **bảng điều khiển động** (KPI, cột, đường, vùng, tròn, tiến độ – luôn có chế độ xem bảng); **AI Gateway** đa nhà cung cấp (Anthropic/OpenAI/Azure/tương thích), khóa API mã hóa, ngân sách token/chi phí theo tháng, nhật ký sử dụng; trợ lý dùng công cụ với đúng quyền người hỏi và **chỉ tạo đề xuất** – chứng từ nháp chỉ được tạo khi người có quyền xác nhận – **API + giao diện + test** | ✅ Xong |
| 7 | Quản trị nền tảng & tích hợp: **cơ cấu tổ chức** (công ty/chi nhánh/phòng ban dạng cây, chặn vòng lặp), **kỳ kế toán** (tạo 12 kỳ/năm, khóa theo thứ tự, mở lại cần quyền riêng + lý do), **thiết kế quy trình phê duyệt** trên giao diện (bước theo vai trò/người/quản lý, ngưỡng giá trị, SLA, leo thang), **ủy quyền phê duyệt**, **tích hợp HrOnline** (đồng bộ phòng ban/nhân viên, liên kết tài khoản, tự khóa người nghỉ việc, kéo chi phí nhân công theo kỳ, đồng bộ theo lịch) – **API + giao diện + test** | ✅ Xong |
| 8 | **AI OS tự chủ có kiểm soát**: đăng ký agent (danh tính SYSTEM riêng, quyền tối thiểu, phiên bản bất biến, mức thực thi OBSERVE→RECOMMEND→PROPOSE→EXECUTE – EXECUTE chỉ mở khi phiên bản hiện tại đạt đánh giá), bộ máy công cụ (danh sách cho phép, lược đồ, kiểm tra nguồn tham chiếu – AI không bao giờ chạy SQL), sự kiện nghiệp vụ (outbox, chống trùng), quy trình tự động (điều kiện, cổng duyệt, timeout, thử lại, leo thang), đề xuất chờ người xác nhận, **dừng khẩn cấp**, chi phí theo agent/mô hình, bộ đánh giá (accuracy, tool success, hallucination, cost); **pilot mua hàng đầu–cuối** (tồn dưới định mức → đề nghị mua nháp do người xác nhận); Trung tâm điều hành AI – **API + giao diện + test** | ✅ Xong |
| S1 | **Field + Cost Intelligence**: vấn đề hiện trường có ảnh TRƯỚC/SAU từ camera điện thoại, **báo khi mất mạng không mất, không trùng** (hàng chờ trên máy + `clientRequestId`), xác nhận bốn mắt; **lợi nhuận dự án** tách Thực tế / Kế hoạch / Dự báo, EAC có phương pháp, EV/CPI/SPI chỉ khi dữ liệu đáng tin (nếu không thì nêu lý do), chụp số liệu theo ngày; **7 quy tắc phát hiện bất thường chi phí** có bằng chứng, người quyết định, hệ thống không tự sửa ngân sách/giá HĐ; sự kiện có version/correlation/dead-letter; 2 agent chỉ đọc – **API + giao diện + test** | ✅ Xong |
| S2 | **Contract & Claim Intelligence**: đọc hợp đồng PDF/Word theo trang, AI đề xuất điều khoản **kèm trích dẫn nguyên văn + số trang**, máy tự loại trích dẫn không có trong văn bản, **chỉ điều khoản do người xác nhận mới được dùng**; phát hiện điều khoản mâu thuẫn; nghĩa vụ, mốc (`prj.Milestone`), sự kiện có hạn thông báo, nhắc việc; hồ sơ khiếu nại nháp → duyệt nội bộ → **người ghi nhận đã gửi** (hệ thống không gửi); agent hợp đồng ở OBSERVE – **API + giao diện + test** | ✅ Xong |
| S3 | **Cashflow & Financing Intelligence**: dự báo thu/chi theo ngày/tuần/tháng/quý từ số dư ngân hàng, công nợ, kế hoạch chi, hợp đồng (tạm ứng, mốc, khối lượng theo tiến độ, giữ lại), đơn hàng, ngân sách còn lại và khoản dự kiến do người nhập; mỗi dòng ghi rõ **Thực tế / Đã xác nhận / Dự báo / Kịch bản** và chứng từ nguồn; số dư đầu/cuối kỳ, mức tối thiểu, **funding gap** và ngày bắt đầu thiếu tiền – **thiếu dữ liệu thì nói rõ, không tự điền số**; 5 loại kịch bản so với kế hoạch gốc; vốn lưu động (tuổi nợ, giữ lại, tạm ứng, vốn bị chiếm dụng; DSO/DPO chỉ tính khi đủ dữ liệu); gợi ý thứ tự thanh toán; màn hình CEO/CFO; cảnh báo thiếu tiền 12h/lần không trùng; agent tài chính ở OBSERVE, chỉ đọc – **không vay, không cam kết tín dụng, không chuyển tiền** – **API + giao diện + test** | ✅ Xong |
| S4 | **Tender Intelligence**: đọc hồ sơ mời thầu PDF/Word/Excel theo trang, AI đề xuất yêu cầu **kèm tệp, trang, trích dẫn nguyên văn, độ tin cậy**; máy tự loại yêu cầu không có trong hồ sơ, **chỉ yêu cầu do người xác nhận mới được dùng**; checklist hồ sơ dự thầu + đánh giá đáp ứng; **Bid / No-Bid** theo tiêu chí có trọng số cấu hình theo công ty (Bid / Bid có điều kiện / No-Bid, mỗi kết luận kèm lý do, quyết định do người có thẩm quyền); **AI BOQ**: nhập BOQ từ Excel/CSV có nhận dạng đơn vị, **dòng thiếu đơn vị chỉ được nhập khi người chọn đơn vị** (không tự đoán), phát hiện thiếu khối lượng/đơn giá/trùng số hiệu, so giá với lịch sử đã duyệt (không tự áp giá); **kịch bản giá** cạnh tranh/mục tiêu/an toàn/rủi ro (chi phí, giá dự thầu, biên, hòa vốn, độ nhạy) → trình giá qua luồng phê duyệt hiện có, **không tự nộp thầu**; nhắc hạn nộp; agent đấu thầu OBSERVE – **API + giao diện + test** | ✅ Xong |

**Tiếp theo – 9 năng lực chiến lược (S0–S9):** S0 audit, S1, S2, S3 và S4 đã xong ([tài liệu 10](docs/10-strategic-audit.md)); S5 là bước kế tiếp.

Màn hình chỉ xuất hiện khi chức năng đã chạy thật end-to-end (không có màn hình giả / dữ liệu mock).

## Chạy thử (dev)

```bash
# 1. SQL Server
docker run -d --name conbase-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='Conbase@Dev2026' -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
# 2. API (tự migrate + seed tenant DEMO / admin / Admin@123456 theo appsettings.Development.json)
cd src/Conbase.Api && dotnet run            # http://localhost:5080, Swagger: /swagger
# 3. Web
cd web && npm install && npm run dev        # http://localhost:5173 (proxy /api → 5080)
```

Kiểm thử: `dotnet test` · `cd web && npm test` · E2E (khi API + web đang chạy): `cd web && node e2e/smoke.e2e.cjs && node e2e/commercial.e2e.cjs && node e2e/procurement.e2e.cjs && node e2e/operations.e2e.cjs && node e2e/finance.e2e.cjs && node e2e/analytics.e2e.cjs && node e2e/platform.e2e.cjs && node e2e/aios.e2e.cjs && node e2e/intelligence.e2e.cjs && node e2e/contracts.e2e.cjs && node e2e/cashflow.e2e.cjs` (`analytics` và `aios` tự dựng một máy chủ mô hình giả lập kiểu OpenAI trên 127.0.0.1:5099 – chỉ thay mô hình, mọi thứ khác chạy thật; API giới hạn 60 lần đăng nhập/phút – chạy cách nhau ~1 phút).

Cổng nhà cung cấp: NCC tự đăng ký hồ sơ tại `/vendor-registration` (công khai); sau khi bộ phận cung ứng duyệt, tài khoản cổng được tạo với mật khẩu tạm (hiển thị một lần), NCC/thầu phụ đăng nhập ở `/login` và được đưa vào `/portal` (báo giá, đơn đặt hàng, tài liệu, hồ sơ năng lực).

## Tài liệu

1. [Kiến trúc tổng thể](docs/01-architecture.md) · 2. [Phân hệ & luồng nghiệp vụ](docs/02-modules-and-flows.md) · 3. [Danh mục bảng](docs/03-database-tables.md) (sinh tự động) · 4. [ERD](docs/04-erd.md) (sinh tự động) · 5. [Phân quyền & phạm vi dữ liệu](docs/05-security-rbac.md) · 6. [Danh sách API](docs/06-api.md) · 7. [Màn hình & UI](docs/07-screens-ui.md) · 8. [Lộ trình, rủi ro, triển khai](docs/08-roadmap-risks-deployment.md) · 9. [Kiến trúc AI OS](docs/09-ai-os-architecture.md) · 10. [Audit 9 năng lực chiến lược (S0)](docs/10-strategic-audit.md)

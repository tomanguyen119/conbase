# 08 – Lộ trình, rủi ro & triển khai

## 1. Lộ trình

| Giai đoạn | Phạm vi | Điều kiện “xong” | Trạng thái |
|---|---|---|---|
| 0 – Kiến trúc | Mô hình dữ liệu 18 phân hệ + AI, migration, ERD, tài liệu | Lược đồ áp dụng sạch trên SQL Server; test ràng buộc CSDL | ✅ |
| 1 – Core Platform | Auth, RBAC + phạm vi, quản trị, đối tác, dự án, workflow, tài liệu, thông báo, dashboard, web UI | 70 test backend + 12 test web + E2E trình→duyệt→kích hoạt | ✅ |
| 2 – Thương mại đầu vào | Danh mục vật tư & mã phân loại, cổng NCC (đăng ký, hồ sơ pháp lý), CRM, đấu thầu, BOQ/dự toán | RFQ niêm phong có test “NCC không thấy giá đối thủ” | ✅ (79 test backend, 16 test web, E2E `commercial.e2e.cjs`) |
| 3 – Mua hàng & hợp đồng | PR → RFQ → chọn thầu → PO; RFQ thầu phụ + gói công việc; hợp đồng chính/thầu phụ/NCC, phụ lục, phát sinh, bảo lãnh; tệp đính kèm từ cổng NCC | Sổ chi phí COMMITTED khớp PO | ✅ (100 test backend, 21 test web, E2E `procurement.e2e.cjs`; thanh lý HĐ chuyển giai đoạn 5) |
| 4 – Kho & thi công | Nhập/xuất/chuyển/kiểm kê, lô; nhật ký công trường, tiến độ, QA/QC, an toàn, thiết bị | Tồn kho = tổng sổ kho; tiến độ dự án tính từ ProgressEntry | ✅ (105 test backend, 29 test web, E2E `operations.e2e.cjs`; giới hạn xem mục 1a) |
| 5 – Nghiệm thu & tài chính | Nghiệm thu KL, hồ sơ thanh toán, công nợ, ngân sách, dự báo chi phí, **kế hoạch thanh toán tuần với số dư ngân hàng**, lệnh chi, quyết toán; import chi phí nhân công từ HrOnline | Không thể thanh toán trùng; chi tiền chỉ xác nhận qua ngân hàng/người dùng | ✅ (111 test backend gồm test song song, 36 test web, E2E `finance.e2e.cjs`; giới hạn xem mục 1b) |
| 6 – Phân tích & AI | Report builder trên `rpt.vw_*` whitelist, dashboard động, AI Gateway (đề xuất có xác nhận, ngân sách token, log) | Không có đường SQL tùy ý; AI không tự thực thi nghiệp vụ rủi ro | ✅ |
| 7 – Quản trị nền tảng & tích hợp | Cơ cấu tổ chức; kỳ kế toán (mở/khóa/mở lại có lý do); cấu hình quy trình phê duyệt + ủy quyền + leo thang SLA; tích hợp HrOnline (phòng ban, nhân viên, khóa người nghỉ việc, chi phí nhân công) | Tổ chức/kỳ/quy trình cấu hình hoàn toàn trên giao diện (không sửa SQL); người nghỉ việc ở HrOnline bị khóa ở Conbase sau lần đồng bộ kế tiếp; dữ liệu nhân sự một nguồn | ✅ (148 test backend, 53 test web, E2E `platform.e2e.cjs`; giới hạn xem mục 1d) |
| 8 – AI OS tự chủ có kiểm soát | Agent registry (danh tính riêng, phiên bản, mức thực thi), tool engine + policy engine, sự kiện/outbox, quy trình tự động, đề xuất chờ người, dừng khẩn cấp, chi phí, đánh giá; pilot mua hàng đầu–cuối; Trung tâm điều hành AI | Pilot: tồn dưới định mức → đề nghị mua nháp do người xác nhận; đo accuracy/hallucination/chi phí; không đường nào để AI tự duyệt/ký/chuyển tiền | ✅ (153 test backend, 61 test web, E2E `aios.e2e.cjs`; giới hạn xem mục 1e) |
| S1 – Field + Cost Intelligence | Vấn đề hiện trường hợp nhất + ảnh TRƯỚC/SAU, hàng chờ offline không trùng, xác nhận bốn mắt; lợi nhuận dự án tách thực tế/kế hoạch/dự báo, EAC có phương pháp, EV/CPI/SPI có điều kiện, ảnh chụp lợi nhuận theo ngày; 7 quy tắc phát hiện bất thường có bằng chứng; sự kiện có version/correlation/dead-letter; 2 agent chỉ đọc | Báo cáo mất mạng gửi lại đúng một lần; không tính CPI/SPI khi dữ liệu chưa đủ; quét lại không trùng, quyết định của người không bị ghi đè; không đường nào để hệ thống tự sửa ngân sách/giá HĐ | ✅ (160 test backend, 67 test web, E2E `intelligence.e2e.cjs`; giới hạn xem mục 1f) |
| S2 – Contract & Claim Intelligence | Đọc hợp đồng theo trang, điều khoản có trích dẫn nguyên văn do máy kiểm tra, người xác nhận; mâu thuẫn; nghĩa vụ, mốc, sự kiện + hạn thông báo, nhắc việc; khiếu nại nháp → duyệt → người ghi nhận đã gửi; agent OBSERVE | Không có trích dẫn bịa nào được giữ; chỉ điều khoản đã xác nhận được dùng; hệ thống không gửi gì thay người |
| S3 – Cashflow & Financing Intelligence | Dự báo dòng tiền từ ngân hàng, công nợ, kế hoạch chi, hợp đồng (tạm ứng, mốc, khối lượng theo tiến độ, giữ lại), PO, ngân sách, khoản dự kiến; funding gap; 5 loại kịch bản; vốn lưu động; màn CEO/CFO; gợi ý thứ tự thanh toán; cảnh báo thiếu tiền; agent tài chính OBSERVE chỉ đọc | Thiếu dữ liệu thì nói rõ, không tự điền; không đếm trùng hợp đồng/công nợ; kịch bản không đổi kế hoạch gốc; không ghi sổ, không vay, không chuyển tiền | ✅ (185 test backend, 83 test web, E2E `cashflow.e2e.cjs`; giới hạn xem mục 1h) |
| S4 – Tender Intelligence | Đọc HSMT PDF/Word/Excel có trích dẫn + trang; checklist + đáp ứng; Bid/No-Bid theo tiêu chí có trọng số cấu hình; nhập/kiểm tra BOQ (đơn vị, thiếu dữ liệu, giá lịch sử); kịch bản giá 4 loại + độ nhạy → trình giá; nhắc hạn nộp; agent đấu thầu OBSERVE chỉ đọc | Không bịa điều kiện (máy loại trích dẫn không khớp); mỗi kết luận có lý do; không tự áp đơn giá; không tự nộp thầu / xác nhận giá | ✅ (202 test backend, 90 test web, E2E `tenders.e2e.cjs`; giới hạn xem mục 1i) |
| S5 – Project Digital Twin | Tải IFC2x3/IFC4, xử lý nền có thử lại; viewer 3D trong trình duyệt; liên kết cấu kiện ↔ 11 loại đối tượng ERP theo GlobalId, giữ qua phiên bản, liên kết mất chờ người xử lý; so sánh phiên bản; 4D từ tiến độ đã xác nhận + phụ thuộc + đường găng; 5D không ghi trùng; đối chiếu khối lượng; agent BIM OBSERVE | IFC lỗi / 30 000 cấu kiện / đổi phiên bản / liên kết mất đều có test; tổng 5D = tổng ERP; không có công cụ ghi cho AI | ✅ (227 test backend, 102 test web, E2E `bim.e2e.cjs`; giới hạn xem mục 1j) |
| S6 – Project Benchmark | 31 chỉ số chuẩn hóa 6 nhóm có định nghĩa/công thức/nguồn; bộ dữ liệu theo ngày từ chứng từ thật; chỉ so sánh công trình tương đồng; số mẫu + “Không đủ mẫu”; quyền theo nhóm và phạm vi; xếp hạng, rủi ro chi phí, NCC; benchmark ngành theo đồng ý, ẩn danh, ngưỡng 5 DN/10 dự án; agent OBSERVE | ✅ Xong |
| S7 – Sustainability & Carbon | Phát thải = hoạt động × hệ số, Scope 1/2/3; không hệ số cài sẵn, hệ số có nguồn/năm/phiên bản/phạm vi/phương pháp; thiếu hệ số → chưa tính, không bằng 0, tự tính lại; dữ liệu tự động từ phiếu kho + nhật ký thiết bị, nhập tay có chứng từ; chưa xác minh mặc định, không tự xác minh; dashboard + mức đầy đủ + giả định; bất thường, phương án vật liệu, mục tiêu, báo cáo nháp; agent OBSERVE | ✅ Xong |
| S8 – Client Portal | Tài khoản CLIENT tách biệt, chỉ API cổng (nội bộ 403), đổi projectId → 404; lớp công bố (tài liệu ghim phiên bản, ảnh, vấn đề, BIM, báo cáo chốt số liệu); mục tiến độ/mốc/nghiệm thu/tài chính do nhà thầu bật; phê duyệt có xác thực lại + lịch sử + audit + sự kiện; trao đổi hai chiều; trợ lý CĐT theo quyền người hỏi | ✅ Xong |
| S9 – Unified Intelligence | CEO 360 + 4 bảng vai trò; rủi ro dự án 15 yếu tố/6 mảng có ngưỡng, loại dữ liệu, thời điểm, nguồn; mảng không có quyền bị ẩn và không vào điểm; khuyến nghị liên phân hệ có căn cứ, người quyết định, tự hết hiệu lực; Hỏi Conbase (Ctrl+J) theo quy tắc, không SQL/LLM; App Launcher; tích hợp sự kiện (checkpoint, thử lại, dead-letter, mã truy vết); ma trận mức tự chủ chỉ hạ mức; agent tổng hợp DRAFT/OBSERVE chỉ đọc | ✅ Xong |

**9 năng lực chiến lược (S0–S9)**: audit, gap CSDL/API, rủi ro và thứ tự triển khai ở [tài liệu 10](10-strategic-audit.md).

### 1a. Giới hạn đã biết của giai đoạn 4 (có chủ đích, ghi rõ để không bị hiểu nhầm)
- **Serial (V071)**: vật tư bật *theo dõi serial* phải nhập đủ số serial khi nhập kho (số serial = số lượng, số lượng nguyên); xuất / chuyển / trả lại / hỏng chọn đúng serial đang ở kho đó (*SERIAL_STATE*, *SERIAL_REQUIRED*). Kho → tab *Serial* xem trạng thái và lịch sử từng serial. Tồn cũ nhập trước khi bật theo dõi (không có serial) vẫn xuất được không cần serial.
- **Đơn vị tính (V070)**: tồn kho luôn theo **đơn vị cơ sở**; phiếu kho và đơn hàng được nhập theo ĐVT khác nếu vật tư có **hệ số quy đổi** (Vật tư → Quy đổi ĐVT), hệ thống quy đổi về ĐVT cơ sở và giữ ĐVT / số lượng / hệ số gốc trên dòng. Thiếu quy đổi → *UOM_NO_CONVERSION*.
- **Giá vốn**: bình quân gia quyền di động theo (kho, vật tư, lô). Kiểm kê thừa được ghi theo giá bình quân hiện tại (0 nếu kho đã hết hàng đó).
- **Thiết bị**: khấu hao trích theo kỳ từ V051 (đường thẳng theo tháng tròn, không hỗ trợ số dư giảm dần / theo sản lượng; tài sản thuê không khấu hao); trước V051 chưa tính khấu hao; đơn giá ngày khi điều động chỉ để tham chiếu, **không tự ghi chi phí**; chi phí bảo dưỡng lưu ở hồ sơ thiết bị, muốn tính vào dự án phải ghi một khoản chi phí vận hành. Chi phí vận hành không sửa – chỉ đảo bút toán.
- **Nâng cấp quyền**: quyền mới đưa vào mẫu vai trò hệ thống có sẵn qua migration `V005__phase4_role_grants.sql` (chạy một lần; quyền quản trị viên đã gỡ không bị cấp lại).

### 1b. Giới hạn đã biết của giai đoạn 5
- **Ngân hàng**: nhập sao kê và tự ghép có từ V041 (.xls / MT940 từ V049), kết nối SePay từ V052 – xem 1o. Lệnh chi chỉ thành “đã chi” khi người có quyền `pay.order.confirm` (khác người lập lệnh) nhập **số tham chiếu giao dịch** và tick xác nhận đã đối chiếu sao kê. Tích hợp sau này sẽ gọi cùng nghiệp vụ xác nhận với nguồn `BANK_API` – không có đường nào khác để ghi nhận tiền ra.
- **Hóa đơn bán ra**: có từ V038 (điều chỉnh / thay thế, nhiều dòng, bảng kê GTGT đầu ra từ V048); công nợ phải thu vẫn sinh từ hồ sơ thanh toán được CĐT xác nhận và từ giữ lại bảo hành khi quyết toán.
- **Hợp đồng trọn gói không có dòng BOQ (V072)**: nghiệm thu theo **giai đoạn / giá trị** (mô tả + giá trị); tổng đã duyệt + chờ duyệt không vượt giá trị hợp đồng hiện hành (*ACCEPTANCE_EXCEEDS_CONTRACT*). Hợp đồng có dòng vẫn bắt buộc chọn dòng BOQ.
- **SETTLED** trong sổ chi phí dự án ghi theo **tiền thực chi (gồm VAT)**; COMMITTED/INCURRED ghi giá trị chưa VAT – báo cáo hiển thị riêng từng giai đoạn.
- **Lương**: vẫn ở HrOnline; Conbase chỉ nhập **tổng chi phí nhân công theo dự án/kỳ** (mỗi kỳ một lô, kỳ đã khóa bị từ chối).
- **Nâng cấp quyền**: migration `V006__phase5_finance.sql` cấp các quyền đã tồn tại trước cho vai trò mẫu (ví dụ `acp.claim.certify` cho Ban lãnh đạo/Kế toán); quyền mới do bootstrapper cấp theo quy tắc vai trò mẫu.

### 1c. Giới hạn đã biết của giai đoạn 6
- Biểu đồ một trục (cố ý). Ngân sách AI kiểm tra trước mỗi lần gọi → lần gọi cuối có thể vượt nhẹ giới hạn.
- Không có `Security__SecretKey` → khóa mã hóa API key dẫn xuất từ `Jwt__SigningKey`; đổi khóa JWT phải nhập lại API key.
- Trợ lý chỉ có 2 loại đề xuất (phiếu đề nghị mua nháp, kế hoạch thanh toán tuần nháp); không đọc tệp đính kèm.
- Thêm nguồn báo cáo mới = migration tạo view `rpt.vw_*` + khai báo trong `rpt.DataSource`/`rpt.DataSourceField` + `GRANT SELECT` cho `conbase_report_reader` (người dùng cuối không tự thêm được).

### 1d. Giới hạn đã biết của giai đoạn 7
- **Leo thang SLA chỉ thông báo**: việc quá 2 lần SLA được báo một lần cho vai trò leo thang (ghi lịch sử `ESCALATE`); không tự chuyển hay tự duyệt thay.
- **Ủy quyền áp dụng cho việc mới**: việc đã giao trước khi ủy quyền không tự chuyển – dùng thao tác “Ủy quyền” trên từng việc. Người nhận không bao giờ duyệt chứng từ do chính họ trình.
- **HrOnline**: dùng *hợp đồng kết nối v1* (xem 06 §HrOnline); API thật của HrOnline khác định dạng thì cần một lớp chuyển đổi (adapter) phía HrOnline hoặc proxy. Nhân viên **biến mất khỏi danh sách** HrOnline không bị coi là nghỉ việc (chỉ `status = TERMINATED` hoặc có `terminationDate` ≤ hôm nay). Cơ cấu tổ chức đồng bộ vào **một** công ty đã chọn; chỉ một kết nối HrOnline mỗi tenant. Tài khoản tự liên kết theo e-mail khi khớp **đúng một** tài khoản nội bộ chưa liên kết; còn lại liên kết tay.
- **Mẫu vai trò** chỉ được tạo khi tạo tenant – tenant đã có không tự nhận quyền mới (`core.period.reopen`, `wf.delegation.manage`, `core.integration.manage`): quản trị viên tenant có sẵn mọi quyền và cấp thêm cho vai trò khác ở “Vai trò & quyền”.

### 1e. Giới hạn đã biết của giai đoạn 8
- **Chỉ một pilot** (mua hàng bổ sung tồn kho). Mở rộng sang tài chính, hợp đồng, dự án chỉ sau khi đo trên tenant thật với mô hình thật (số đo hiện có là của môi trường dev với mô hình thay thế).
- **Tri thức** tìm theo từ khóa/thẻ, chưa có tìm kiếm vector.
- **Bộ đánh giá pilot** tạo tối đa 5 ca/agent từ dữ liệu sẵn có; tenant ít dữ liệu cần bổ sung ca trước khi xin mức EXECUTE.
- **Worker** chạy trong tiến trình API (chu kỳ `AiOs__WorkerIntervalSeconds`, mặc định 10 s; scanner `AiOs__ScannerIntervalMinutes`, mặc định 60 phút). Nhiều bản API cùng chạy: lượt chạy được nhận bằng cập nhật có điều kiện nên không chạy trùng, nhưng nên dồn worker về một bản khi tải lớn.
- **Chi phí** tính theo đơn giá cấu hình của nhà cung cấp; ngân sách kiểm tra trước mỗi lần gọi nên lần cuối có thể vượt nhẹ.
- **Mẫu vai trò**: tenant đã có cần cấp quyền `ai.*` mới cho vai trò khác ở “Vai trò & quyền”; vai trò `AI_AGENT_PROCUREMENT` phải tồn tại trước khi cài pilot.

### 1f. Giới hạn đã biết của S1
- **Hàng chờ offline** chỉ dành cho báo cáo vấn đề + ảnh (IndexedDB trên trình duyệt); nhật ký công trường và tiến độ vẫn cần mạng. Xóa dữ liệu trình duyệt trước khi gửi sẽ mất báo cáo chưa gửi (giao diện luôn hiển thị số báo cáo đang chờ).
- **Quy tắc bất thường** dùng ngưỡng cố định (giá +15% so với trung vị, trùng hóa đơn 7 ngày, định mức +10%, đi trước tiến độ 15 điểm); chưa cấu hình theo tenant.
- **Định mức vật tư** chỉ so các dòng dự toán cùng ĐVT cơ sở của vật tư; dòng khác ĐVT bị bỏ qua thay vì quy đổi.
- **EV** cần ≥ 90% ngân sách gắn WBS – dự án lập ngân sách chỉ theo mã chi phí sẽ luôn thấy lý do thay cho CPI/SPI (đúng theo yêu cầu, không phải lỗi).
- **Quét định kỳ** mỗi 6 giờ trong tiến trình API (`Jobs__Enabled`); nhiều bản API nên bật job ở một bản.
- **Agent S1** được cài ở DRAFT; cần người kích hoạt và gán phạm vi dự án cho danh tính agent.

Mỗi phân hệ chỉ được coi là xong khi: dữ liệu + nghiệp vụ + phân quyền/phạm vi + workflow + test + tài liệu + liên kết với dự án đều chạy.
### 1g. Giới hạn đã biết của S2
- **PDF scan** (không có lớp chữ) chỉ báo `NO_TEXT`; chưa có OCR tích hợp – cần tệp có chữ hoặc nhập điều khoản tay.
- **Word/.txt không có số trang cố định**: “trang” là ngắt trang trong Word hoặc đoạn ~3.000 ký tự; trích dẫn vẫn kiểm chứng được nhưng số trang có thể khác bản in.
- **Giới hạn một lượt đọc**: tối đa 300 trang, 15 lô × 18.000 ký tự gửi mô hình; hợp đồng dài hơn được đọc phần đầu và lượt đọc ghi rõ phần chưa đọc.
- **Mâu thuẫn** chỉ phát hiện theo loại điều khoản + giá trị số (và so với dữ liệu hợp đồng cho bảo hành/giữ lại/tạm ứng); mâu thuẫn bằng lời (điều kiện, thứ tự ưu tiên văn bản) cần người đọc.
- **Hạn thông báo** tính theo ngày lịch từ ngày xảy ra; ngày làm việc/ngày lễ chưa được xét.
- **Nhắc việc** mỗi 12 giờ trong tiến trình API (`Jobs__Enabled`); nhiều bản API nên bật job ở một bản.
- **Agent hợp đồng** cài ở DRAFT/OBSERVE; muốn agent lập khiếu nại nháp phải có người kích hoạt và nâng mức, mỗi nháp vẫn qua đề xuất người xác nhận.

### 1h. Giới hạn đã biết của S3
- **Một đồng tiền**: dự báo tính theo đồng tiền gốc của công ty; tài khoản, hợp đồng, PO ngoại tệ không quy đổi mà được liệt kê ở khoảng trống dữ liệu.
- **Khối lượng theo tiến độ** rải theo ngày kế hoạch của WBS (tuyến tính trong từng hạng mục) + độ trễ thanh toán trong điều khoản; hợp đồng không có tiến độ/độ trễ được báo thiếu, không đoán.
- **Ngân sách còn lại chưa cam kết** rải theo tháng theo tiến độ WBS còn lại (không có WBS thì theo ngày bắt đầu/kết thúc dự án), chưa gồm VAT – là dự báo thô, gắn nhãn `FORECAST`; dự án không có cả hai thì nằm ở “Chưa xếp được vào kỳ”.
- **Gợi ý thứ tự thanh toán** theo quy tắc cố định (quá hạn, loại đối tác, hạn); không xét lãi phạt hay chiết khấu thanh toán sớm.
- **Thuế, lương, chi phí quản lý, vay/trả nợ** chưa có nguồn tự động: cần nhập ở “Khoản dự kiến”. Lương lấy từ HrOnline chỉ là chi phí đã phát sinh, chưa thành lịch chi.
- **Cảnh báo** 12 giờ/lần trong tiến trình API (`Jobs__Enabled`), tối đa một sự kiện/công ty/ngày.
- **Agent tài chính** cài ở DRAFT/OBSERVE và không có công cụ ghi; không có tích hợp ngân hàng để chuyển tiền.

### 1i. Giới hạn đã biết của S4
- **Không OCR**: hồ sơ scan không có lớp chữ chỉ được lưu, người nhập yêu cầu tay. Excel đọc giá trị ô (không đọc công thức, ô gộp được đọc như ô đầu).
- **Nhập BOQ** từ .xlsx/.csv, một trang tính mỗi lần; cột nhận theo tiêu đề tiếng Việt/Anh thông dụng; không đọc mã hiệu định mức, không gắn mã chi phí tự động (Kiểm tra BOQ báo “chưa gắn mã chi phí”).
- **Giá lịch sử** chỉ so trong cùng công ty theo mã chi phí + đơn vị, PO 12 tháng và BOQ đã duyệt; không có giá thị trường bên ngoài. Dòng chưa có mã chi phí không so được.
- **Kịch bản giá**: dự toán chưa gắn mã chi phí → toàn bộ là “Chi phí khác”, độ nhạy theo vật tư không tính (chỉ biến động toàn bộ chi phí trực tiếp). Không mô phỏng xác suất thắng thầu.
- **Dữ kiện Bid/No-Bid** là tín hiệu đếm được trong hệ thống (không có dữ liệu tài chính ngoài); điểm gợi ý chỉ là gợi ý – người chấm quyết định.
- **Nhắc hạn** 6 giờ/lần trong tiến trình API (`Jobs__Enabled`); ngưỡng 7/3/1 ngày cố định.
- **Agent đấu thầu** cài DRAFT/OBSERVE, không có quyền xem giá và không có công cụ ghi.
- Đã sửa (V054): mã đối tác tự sinh không còn trùng khi tạo đối tác ở công ty thứ hai cùng tenant – bộ đếm nhảy qua mã lớn nhất đang dùng (kiểm thử `PartnerTests.Automatic_partner_codes_do_not_clash_…`).

### 1j. Giới hạn đã biết của S5
- **Định dạng**: chỉ IFC2x3/IFC4 dạng STEP (`.ifc`); không nhận Revit gốc, IFC-XML, `.ifczip`. Tệp tối đa 2 GB.
- **Máy chủ** đọc dữ liệu (cấu kiện, tầng, Pset/Qto, đơn vị) bằng bộ đọc STEP tự viết; **không tính hình học** ở máy chủ – khối lượng lấy từ Qto có trong tệp (không có Qto → “không đo được”). Thuộc tính tối đa `Bim:MaxPropertyRows` (mặc định 5 triệu dòng/phiên bản), phần vượt bị bỏ và ghi cảnh báo.
- **Viewer** dựng hình trong trình duyệt từ chính tệp IFC (web-ifc WASM); mô hình hàng triệu cấu kiện bị giới hạn bởi RAM/GPU máy người xem – dữ liệu, tìm kiếm, liên kết, 4D/5D vẫn chạy ở máy chủ. Chưa chuyển sang định dạng tối ưu (fragments/tile) và chưa tải theo tầng.
- **Mặt cắt** chỉ theo phương ngang (cao độ); đo khoảng cách giữa hai điểm (chưa đo diện tích/góc). Góc nhìn không lưu màu tùy chỉnh.
- **Gợi ý gán lại** dựa trên loại, tên, tag, tầng (không so hình học). Không tự gán lại.
- **4D** dùng trọng số WBS và tiến độ đã xác nhận; ngày thực tế bắt đầu/kết thúc lấy từ báo cáo đã xác nhận đầu/cuối. Đường găng tính trên ngày lịch (không có lịch làm việc/ngày nghỉ).
- **5D** chia một khoản cho các cấu kiện theo thể tích nếu mọi cấu kiện đều có, nếu không theo diện tích, rồi chiều dài, cuối cùng chia đều. Dự báo = max(cam kết, thực chi) theo nhóm WBS + mã chi phí (không dùng EAC của S1). Phân bổ chỉ để hiển thị, không ghi sổ.
- **Job** chạy trong tiến trình API (`Jobs__Enabled`); nhiều instance an toàn nhờ khóa hàng, nhưng không có hàng đợi ngoài.
- **Agent Digital Twin** cài DRAFT/OBSERVE, chỉ có 4 công cụ đọc.
- Thư viện bên thứ ba: web-ifc 0.0.81 (MPL-2.0, dùng nguyên bản), three 0.187 (MIT), ExcelDataReader 3.7.0 (MIT, đọc sao kê .xls Excel 97-2003, V049) – xem `THIRD-PARTY-NOTICES.md`; **pháp chế xFlow AI cần xác nhận trước khi phát hành thương mại**.

### 1k. Giới hạn đã biết của S6
- **Chỉ số chưa tính** (không ước lượng thay): chi phí vận chuyển (chưa có mã chi phí riêng), chi phí sửa lỗi (NCR chưa ghi chi phí khắc phục), vòng quay vốn (chưa có vốn lưu động theo dự án), thời gian từng giai đoạn (dùng tiến độ WBS thay thế); mức hợp tác NCC chỉ lấy từ điểm đánh giá người dùng chấm. Danh sách hiển thị ở tab *Định nghĩa chỉ số*.
- **Tiền không điều chỉnh trượt giá**; dùng bộ lọc năm khởi công để so sánh cùng thời kỳ.
- **Chỉ số chi phí/m², thời gian, năng suất cuối kỳ chỉ dùng dự án đã hoàn thành**; doanh nghiệp mới thường thấy “Không đủ mẫu” cho tới khi có ≥ 3 dự án tương đồng hoàn thành – đây là hành vi đúng.
- Dự án đang lập kế hoạch/đã hủy không vào bộ dữ liệu. Thay đổi hồ sơ chỉ có hiệu lực ở lần tính kế tiếp (6 giờ/lần hoặc *Tính lại*).
- **Kho benchmark ngành** nằm trong cùng CSDL (bảng không có khóa doanh nghiệp); cần `Benchmark__PoolKey` (≥ 32 ký tự). Đổi khóa làm mã băm cũ không còn khớp (doanh nghiệp cần đồng ý lại). Một máy chủ chỉ phục vụ được các doanh nghiệp trên cùng hệ thống; chưa có dịch vụ tổng hợp liên hệ thống.
- Ngưỡng ẩn danh cố định (5 doanh nghiệp, 10 dự án, phạm vi hạn chế ≥ 5 mẫu); chưa có nhiễu vi sai (differential privacy).
- Agent Benchmark cài DRAFT/OBSERVE, chỉ có 4 công cụ đọc.

### 1l. Giới hạn đã biết của S7
- **Không có hệ số nào sẵn có**: doanh nghiệp phải nhập hệ số từ tài liệu công bố (ví dụ hệ số lưới điện do cơ quan có thẩm quyền công bố, EPD của nhà sản xuất). Cho tới khi có hệ số, bản ghi ở trạng thái “thiếu hệ số” – đây là hành vi đúng.
- **Vật liệu tính từ phiếu xuất kho công trình đã ghi sổ** và (V073) **vật tư giao thẳng công trình**: dòng hóa đơn mua đã ghi sổ, ghép với dòng đơn hàng chưa có phiếu nhập kho (*DIRECT_DELIVERY*, ngày = ngày hóa đơn). Khi dòng đơn hàng được nhập kho sau đó, bản ghi giao thẳng bị hủy để không tính hai lần (tính khi xuất kho). Khối lượng dùng ĐVT của phiếu và quy đổi ĐVT của vật tư; không có quy đổi → “sai đơn vị”.
- Nhiên liệu máy dựa trên `FuelLiters` của nhật ký thiết bị và loại nhiên liệu khai báo; thiết bị chưa khai báo → “thiếu dữ liệu”.
- Chỉ tính một con số CO2e (hoặc chỉ CO2) cho mỗi hệ số; chưa tách CH4/N2O, chưa có hệ số GWP riêng, chưa phân bổ phát thải văn phòng cho dự án, chưa có hệ số theo thị trường (market-based) cho Scope 2.
- Ngưỡng bất thường cố định (2× trung vị nhiên liệu, 1,5× trung bình 3 tháng điện); chưa cấu hình theo tenant.
- Báo cáo ESG chỉ là bản nháp nội bộ; chưa có mẫu theo chuẩn công bố (GHG Protocol, ISO 14064, GRI) và không thay thế kiểm toán/xác minh độc lập.
- Agent Bền vững cài DRAFT/OBSERVE, chỉ có 4 công cụ đọc.

### 1m. Giới hạn đã biết của S8
- Xác thực lại bằng mật khẩu; chưa có OTP/ký số cho quyết định của CĐT (quyết định trên cổng là xác nhận nghiệp vụ, không thay thế chữ ký số hồ sơ pháp lý).
- Trợ lý CĐT phân loại theo từ khóa tiếng Việt/Anh cho 6 nhóm câu hỏi; câu hỏi khác nhận câu trả lời phạm vi hỗ trợ. Không dùng LLM nên không trả lời câu hỏi tự do.
- Báo cáo tuần/tháng do nhà thầu lập và công bố thủ công (chưa lập lịch tự động); ảnh trong báo cáo dùng ảnh đã công bố.
- Phiên bản tài liệu do CĐT gửi chỉ có phiên bản 1; tài liệu sửa đổi gửi thành tài liệu mới.
- Mô hình BIM trên cổng là xem 3D chỉ đọc (xoay/phóng), không có liên kết ERP, 4D/5D.
- Phiên đăng nhập được lưu đệm trạng thái 15 giây: khóa tài khoản CĐT có hiệu lực ngay ở cổng (403) và ở lần đăng nhập sau (401); token cũ hết hạn sau tối đa 15 phút.
- Không có agent AI OS cho cổng: CĐT không được dùng agent có quyền rộng hơn tài khoản của mình.

### 1n. Giới hạn đã biết của S9
- “Hỏi Conbase” phân loại bằng từ khóa (không dấu) cho 10 ý định; câu hỏi tự do ngoài các ý định nhận gợi ý cách hỏi. Không dùng LLM nên không trả lời câu hỏi mở.
- Ngưỡng rủi ro là hằng số trong `RiskEngine` (ghi bằng chữ ở từng yếu tố), chưa cấu hình theo doanh nghiệp.
- Đánh giá đã lưu một bản/ngày/dự án; tác vụ nền 5 phút/lần cho hàng đợi sự kiện và mỗi ngày một lần cho toàn bộ – số trực tiếp luôn có ở tab Tổng hợp 360.
- Lợi nhuận danh mục lấy từ ảnh chụp lợi nhuận gần nhất; dự án chưa có ngân sách và chưa có chi phí không được tính vào số dự báo.
- Ma trận mức tự chủ chỉ hạ mức thực thi; không có “nâng mức tạm thời”. Agent tổng hợp chưa có eval suite riêng (công cụ chỉ đọc, dùng lại kiểm thử của dịch vụ).
- 22 sự kiện `Project.RiskEscalated` trên CSDL dev sinh ra trước khi sửa quy tắc “lần đánh giá định kỳ đầu là mốc nền” vẫn còn (đầu ra thật của hệ thống, không xóa).

### 1o. Giới hạn đã biết của tài sản – tài chính V047–V051
- **Sổ cái kế toán (V053)**: hệ thống tài khoản TT99/2025 và bảng vai trò định khoản là **bộ mặc định cần kế toán trưởng rà soát** trước khi bật trên dữ liệu thật. Chứng từ ngoại tệ tự quy đổi từ V057 / V058 / E16 (xem dưới); tài khoản 154 tách theo khoản mục từ E17 (xem dưới); chưa tự định khoản: mua / thanh lý tài sản cố định (211/811/711 – bút toán thủ công theo định khoản gợi ý ở biên bản thanh lý), (kết chuyển giá vốn 154 → 632 và 911 / 421 có từ V054 – xem dưới). Thuế GTGT của hồ sơ thanh toán ghi nhận khi xuất hóa đơn (không phải khi xác nhận khối lượng). Đối chiếu sổ cái ↔ nghiệp vụ giải thích được các chênh lệch đã biết (giữ lại bảo hành, tạm ứng, VAT chưa xuất hóa đơn, tiền chưa phân bổ, số dư đầu khai báo, giao dịch trước ngày bắt đầu); phần *chưa giải thích* phải bằng 0 trước khi dùng số liệu – quỹ ngoại tệ luôn còn lệch vì không tự định khoản.
- **Báo cáo tài chính (V054) và tờ khai thuế (V055)**: B01/B02/B03-DN tính từ sổ cái; 01/GTGT, TNDN tạm nộp quý, 03/TNDN tính từ hóa đơn và sổ cái – xem 1p, 1q. **Tệp XML nhập HTKK chỉ làm khi có mẫu XML / XSD chính thức** của cơ quan thuế – không tự đoán định dạng. Conbase không nộp trực tiếp, không ký số.
- **Khấu hao**: phương pháp đường thẳng theo tháng tròn; đổi nguyên giá / thời gian sử dụng sau khi đã trích thì kỳ sau trích bù / trích ít hơn theo lũy kế mới (không điều chỉnh hồi tố kỳ đã trích). Chỉ hủy được lần trích mới nhất khi kỳ chưa khóa.
- **Bảng kê GTGT đầu ra**: bảng kê nội bộ để đối chiếu, xuất CSV / in; không nộp trực tiếp cho cơ quan thuế, không phải tờ khai XML.
- **Kết nối API ngân hàng**: khung kết nối, lưu khóa và lịch lấy sao kê đã có (V049); **bộ chuyển đổi riêng cho từng ngân hàng cần đặc tả API của ngân hàng** (hợp đồng dịch vụ, môi trường thử) – chưa có ngân hàng nào được nối thật. Từ V052 có sẵn bộ kết nối **SePay** (webhook tức thì + lấy bù qua API v1). Giới hạn SePay: chỉ VND; số tài khoản trong Conbase phải là số tài khoản (hoặc tài khoản ảo) SePay gửi; SePay không gửi webhook cho giao dịch QR tĩnh NAPAS / VA của terminal (lấy bù qua API); một lần lấy bù tối đa 5000 giao dịch; SePay chỉ tự gửi lại webhook khi không kết nối được / hết giờ – webhook bị từ chối (400/422) không tự gửi lại, lần lấy bù định kỳ sẽ bù những giao dịch đúng tài khoản; xác thực HMAC-SHA256 / OAuth2 của SePay chưa hỗ trợ (dùng API Key). Webhook chỉ ghi dòng sao kê và tự ghép, **không tự lập phiếu thu / chi**.
- **Rollback mất dữ liệu**: V049 (cấu hình / lịch sử kết nối), V050 (cách phân bổ, tỷ lệ, tỷ giá, lịch kiểm kê), V051 (lịch sử lần trích đã hủy, liên kết phiếu ↔ thanh lý, cách xử lý chênh lệch) – xem 03. V052: từ chối khi còn sao kê webhook; khi chạy được mất khóa webhook, lịch sử webhook, mã giao dịch SePay của dòng. V053: từ chối khi còn bút toán; khi chạy được mất hệ thống tài khoản, vai trò định khoản, thiết lập và lịch sử định khoản (chứng từ nghiệp vụ không đổi – bật lại sau khi chạy lại V053 sẽ định khoản lại). V054: từ chối khi còn lần kết chuyển hoặc bút toán kết chuyển; khi chạy được chỉ mất bảng `gl.Closing` trống. V055: từ chối khi còn tờ khai đã chốt; khi chạy được mất bản nháp và tờ khai đã hủy. V056: mất các số phân loại dài hạn của B01 (không ảnh hưởng sổ cái). V057: mất bảng tỷ giá, số nguyên tệ trên dòng bút toán và số chênh lệch của lần kết chuyển (số VND trên sổ cái giữ nguyên). V058: từ chối khi còn phiếu chuyển khác loại tiền. V059: mất số nguyên tệ / tỷ giá trên sổ chi phí dự án (số VND giữ nguyên). V060: mất đánh dấu *hóa đơn ngoài hợp đồng* (liên kết hóa đơn ↔ hồ sơ giữ nguyên). V061: mất thuộc tính CBS mở rộng (mô tả, trực tiếp / gián tiếp, cố định / biến đổi, ĐVT, quy tắc phân bổ, theo thời gian, thứ tự); mã chi phí giữ nguyên. V062: mất mẫu WBS, phiên bản WBS, loại nút, mô tả, trạng thái ngừng sử dụng (hạng mục WBS và tiến độ giữ nguyên). V063: mất phân bổ WBS / CBS (mọi phiên bản) và chính sách thiếu WBS của dự án (sổ chi phí, sổ cái, chứng từ giữ nguyên). V070–V073: từ chối khi đã có dữ liệu dùng tính năng mới (dòng nhập theo ĐVT khác, serial, nghiệm thu trọn gói, bản ghi giao thẳng) – xem 03. V074: từ chối khi đã có công ty dùng kiểm kê định kỳ / năm tài chính khác dương lịch hoặc thiết bị dùng phương pháp khấu hao khác đường thẳng. V080: từ chối (50080) khi đã có phiên bản hồ sơ dự toán trình duyệt. V081: từ chối (50081) khi đã có quy trình dùng *tự bỏ qua* / *trưởng đơn vị cấp trên*, lịch sử `AUTO_APPROVE`, giá sàn / quyết định dự thầu / dự toán gắn quy trình hoặc đang chờ duyệt; khi chạy được trả về duyệt một cấp (API cũ phải triển khai lại bản trước V081). V082: từ chối (50082) khi còn kết nối SePay dùng HMAC; khi chạy được chỉ mất hai cột kiểu xác thực / Secret Key mã hóa (khóa API Key giữ nguyên). V083: mất bảng gán đường link → doanh nghiệp (`core.TenantHost`); phải triển khai lại bản ứng dụng trước V083 (màn hình đăng nhập hỏi mã doanh nghiệp).

### 1p. Giới hạn đã biết của kết chuyển và báo cáo tài chính V054
- Bố cục chỉ tiêu B01 / B02 / B03 và bảng ánh xạ tài khoản → chỉ tiêu theo mã số quen dùng của mẫu B01/B02/B03-DN; **kế toán trưởng đối chiếu với mẫu và hướng dẫn của TT99/2025 trước khi ký, nộp** (mỗi chỉ tiêu ghi rõ cách lấy số). Chưa xuất XML để nộp qua cổng thuế / HTKK: chỉ làm khi có XSD hoặc tệp mẫu chính thức.
- Ngắn hạn / dài hạn: số dư xếp vào chỉ tiêu ngắn hạn, **phần dài hạn do kế toán nhập theo ngày lập (V056)** – sổ cái không có kỳ hạn từng khoản nên không tự tách. Chỉ tiêu 23 (lãi vay) của B02 tính từ tài khoản gán *Chi phí lãi vay* (V056; công ty đã hạch toán lãi vay vào 635 không chi tiết cần mở 6351 – nếu 635 đã có phát sinh thì không thêm được tài khoản con, gán vai trò cho 635 và hệ thống cảnh báo). Chỉ tiêu 61 (chênh lệch tỷ giá) của B03 lấy từ bút toán đánh giá lại tiền cuối kỳ (V057). B03 xếp dòng tiền theo tài khoản đối ứng (chia tỷ lệ khi một bút toán có nhiều đối ứng) – dòng tiền không rõ đối ứng vào chỉ tiêu 06 / 07.
- Giá vốn công trình: gợi ý = toàn bộ chi phí dở dang của dự án có doanh thu trong kỳ; số đúng (giá vốn tương ứng khối lượng nghiệm thu) do kế toán nhập. Thuế TNDN gợi ý 20% lợi nhuận kế toán trước thuế – chưa điều chỉnh thu nhập chịu thuế, ưu đãi, lỗ được chuyển (tờ khai TNDN là việc của V055).
- Kết chuyển cuối kỳ tự chuyển số dư 621/622/623/627 sang tài khoản 154 (cùng dự án / đối tượng) trước bước giá vốn (V056); 631 (phương pháp kiểm kê định kỳ) vẫn chặn kết chuyển – kế toán kết chuyển thủ công.
- Năm tài chính mặc định 01/01 – 31/12 (chuyển lợi nhuận sang lũy kế chỉ ở ngày 31/12).

### 1q. Giới hạn đã biết của tờ khai thuế V055
- **Không nộp, không ký số, chưa có XML**: Conbase lập số liệu để kế toán nhập vào HTKK / Thuế điện tử, ký và nộp. Tệp XML chỉ làm khi có XSD hoặc tệp mẫu chính thức của cơ quan thuế (không tự đoán). Bản in là bảng số liệu có quốc hiệu và chỗ ký, **không thay thế tờ khai nộp qua cổng thuế**.
- **01/GTGT** theo các chỉ tiêu [21]–[43] của mẫu theo TT80/2021 – kế toán đối chiếu với mẫu HTKK đang dùng (mẫu có thể thay đổi theo văn bản mới). Thuế đầu ra lấy từ hóa đơn bán ra đã phát hành (cùng điều kiện với bảng kê V048: theo ngày hóa đơn, hóa đơn đã hủy / bị thay thế không tính); thuế đầu vào lấy từ phát sinh TK 133 trong sổ cái (không gồm bút toán số dư đầu kỳ và kết chuyển) nên phụ thuộc định khoản đầy đủ – chứng từ chưa định khoản, hóa đơn ngoại tệ, sổ cái chưa bật đều được cảnh báo. Giá trị mua vào [23] lấy từ chứng từ gốc (hóa đơn mua vào, phiếu chi phí, hồ sơ thanh toán thầu phụ); bút toán thủ công có thuế đầu vào không có giá trị → kế toán nhập [23]. Chưa tách hàng nhập khẩu [23a]/[24a], chưa xác định phần thuế đầu vào không được khấu trừ (nhập [25] khi khác [24]). Hóa đơn thuế suất 8% cộng vào [32]/[33] theo số thuế trên hóa đơn và hiện số được giảm để kê *Phụ lục giảm thuế GTGT* (phụ lục chưa lập tự động); thuế suất KHAC không đưa vào tờ khai (cảnh báo). Không lập 01-1/GTGT, 01-2/GTGT (bảng kê đã bỏ từ TT80/2021), chưa lập 05/GTGT (tạm nộp ngoại tỉnh – nhập số đã nộp vào [39a]). V056: *Phụ lục giảm thuế GTGT* lập từ dòng hóa đơn 8% (thuế được giảm = 2% giá trị – kế toán kiểm tra mặt hàng có thuộc diện giảm theo nghị định đang áp dụng); tờ khai bổ sung có *giải trình 01/KHBS* (chỉ tiêu thay đổi, số thuế tăng / giảm, tiền chậm nộp **ước tính** 0,03%/ngày từ sau hạn nộp – hạn nộp dời qua thứ Bảy / Chủ nhật, không tính ngày nghỉ lễ; thuế TNDN tạm nộp quý không tính tiền chậm nộp theo quý). **Từ 16/12/2026 HTKK 5.8.7 kê khai 01/GTGT theo Thông tư 89/2026/TT-BTC**: thông báo nâng cấp vẫn dùng các mã chỉ tiêu [23a], [24] và phụ lục 01-1/KHBS như Conbase, nhưng chưa có văn bản mẫu đầy đủ để đối chiếu – kế toán so từng chỉ tiêu với HTKK trước khi nộp. [22] tự lấy [43] tờ khai kỳ trước đã chốt khi có.
- **Thuế TNDN**: từ TT80/2021 không có tờ khai tạm tính quý – Conbase lập *bảng tính số tạm nộp* (lợi nhuận lũy kế từ B02-DN mã 50, điều chỉnh do kế toán nhập, thuế suất, trừ số đã tạm nộp các quý trước đã chốt). **03/TNDN** lập các chỉ tiêu A1, B1–B14, C1–C6 theo mã của mẫu, phần tính thuế (X1–X8) là bảng tính nội bộ để kế toán điền các chỉ tiêu C7–C16 / D / E và các phụ lục (chuyển lỗ 03-2, ưu đãi 03-3…, giao dịch liên kết) trên HTKK. Thuế suất do kế toán chọn (20% phổ thông; 15% / 17% cho doanh nghiệp doanh thu nhỏ theo Luật Thuế TNDN 2025 – kiểm tra điều kiện); thu nhập chuyển nhượng bất động sản (B14) chỉ tách ra, không tính thuế riêng. Kiểm tra 80% số tạm nộp so với số phải nộp năm chỉ là cảnh báo.
- Số liệu phụ thuộc sổ cái (V053) và kết chuyển (V054): chi phí không được trừ, thu nhập miễn thuế, lỗ được chuyển… do kế toán xác định và nhập.

### 1r. Giới hạn đã biết của kế toán ngoại tệ V057
- Tỷ giá do kế toán nhập (thường tỷ giá mua chuyển khoản của ngân hàng giao dịch) – Conbase không tự lấy tỷ giá từ ngân hàng / Ngân hàng Nhà nước. Chứng từ dùng tỷ giá gần nhất không quá 31 ngày trước ngày chứng từ; thiếu → *FX_RATE_MISSING*, định khoản ở lần chạy sau khi đã nhập.
- **Đổi / xóa tỷ giá không ghi lại bút toán đã có**; cần thì kế toán định khoản lại chứng từ (đảo và ghi lại) hoặc điều chỉnh thủ công.
- Một tỷ giá cho cả hai chiều (không tách tỷ giá mua / bán, không tách tỷ giá ghi sổ bình quân / đích danh khi thanh toán): chênh lệch khi thanh toán (đã thực hiện) được ghi ở lần kết chuyển cuối kỳ cùng bút toán đánh giá lại, không ghi ngay ngày thanh toán.
- Loại tiền của công nợ theo chứng từ gốc (hợp đồng, đơn hàng) còn khoản thanh toán theo loại tiền của tài khoản ngân hàng: trả công nợ USD từ tài khoản VND không trừ nguyên tệ – số dư USD còn treo đến khi kế toán điều chỉnh thủ công (dòng có *Mã ngoại tệ*).
- **Phiếu nhập kho theo đơn hàng ngoại tệ**: đơn giá nhập = giá đơn hàng × tỷ giá ngày phiếu (tồn kho luôn bằng VND); thiếu tỷ giá thì phiếu nháp có đơn giá 0 và **không ghi sổ được** (*FX_RATE_MISSING*) – nhập tỷ giá trước. Sổ cái tự định khoản Nợ 152 / Có 3388 giữ số nguyên tệ trên 3388 (*Hàng đã nhập kho chưa có hóa đơn*); hóa đơn ngoại tệ ghi Nợ 3388 theo tỷ giá ngày hóa đơn, phần VND còn lại là chênh lệch đã thực hiện – kết chuyển cuối kỳ ghi vào 515 / 6352. Phiếu nhập theo đơn ngoại tệ **ghi sổ trước bản này** (đơn giá kho là giá nguyên tệ chưa quy đổi) không được sửa dữ liệu, vẫn báo *FX_NOT_SUPPORTED* để kế toán điều chỉnh thủ công.
- **Chuyển tiền giữa tài khoản VND và tài khoản ngoại tệ (V058, mua / bán ngoại tệ)**: phiếu chuyển tiền nội bộ nhập thêm *số tiền nhận* (theo loại tiền của tài khoản nhận). Sổ cái lấy giá trị theo phía VND (số VND chi ra khi mua, số VND nhận về khi bán), tài khoản ngoại tệ giữ số nguyên tệ; chênh lệch so với giá trị ghi sổ của ngoại tệ (khi bán) được ghi lãi / lỗ tỷ giá ở lần kết chuyển cuối kỳ (đánh giá lại), không ghi ngay ngày bán. Chuyển giữa hai loại ngoại tệ khác nhau (USD → EUR) tự định khoản từ E16: giá trị VND = số tiền chuyển đi × tỷ giá của loại tiền chuyển đi ngày phiếu (thiếu tỷ giá → *FX_RATE_MISSING*), mỗi tài khoản giữ số nguyên tệ của mình; chênh lệch được đánh giá lại cuối kỳ. Chứng từ có nhiều loại tiền và (E16) **phiếu chi / phiếu thu mà loại tiền của công nợ khác loại tiền của tài khoản** (ví dụ trả công nợ đơn hàng USD từ tài khoản VND, thu công nợ VND vào tài khoản USD) báo *FX_NOT_SUPPORTED* – trước E16 loại phiếu này bị định khoản sai (trộn số nguyên tệ với VND); kế toán hạch toán thủ công. Phiếu đã định khoản trước E16 không bị sửa – kế toán rà soát bằng sổ chi tiết tài khoản 331 / 131 theo loại tiền.
- **Hóa đơn thầu phụ (V060 – sửa A1)**: từ bản này, hóa đơn mua vào của thầu phụ / nhà cung cấp có hợp đồng chi phí đã ký trên dự án phải **gắn hồ sơ thanh toán đã xác nhận** (không tạo công nợ / chi phí / bút toán thứ hai – VAT đầu vào vẫn lấy một lần ở hồ sơ) hoặc **đánh dấu ngoài hợp đồng**; nhập như trước sẽ bị từ chối (*INVOICE_UNDER_CONTRACT*) – cần hướng dẫn kế toán trước khi triển khai. Dữ liệu cũ **không** bị sửa. Sau khi triển khai, chạy `database/checks/V060_a1_subcontract_invoice_review.sql` (chỉ đọc) để liệt kê hóa đơn cũ có thể đã tính trùng; kế toán xem từng hóa đơn và, nếu trùng, **hủy trong Conbase** (đảo công nợ, sổ chi phí, sổ cái theo quy trình) rồi nhập lại gắn hồ sơ – không sửa bằng SQL. Hóa đơn đã thanh toán / kỳ đã khóa: xử lý theo quy trình điều chỉnh của kế toán.
- **CBS (V061)**: thêm thuộc tính cho mã chi phí, trang *Danh mục → Mã chi phí (CBS)*; *Nạp CBS mặc định* chỉ chạy khi bấm và không ghi đè mã đã có. Không ảnh hưởng chứng từ hiện có.
- **WBS Builder (V062)**: chuyển nhánh, ngừng sử dụng, sao chép, tạo từ BOQ, Excel, mẫu, phiên bản. Hạng mục **ngừng sử dụng** không nhận báo cáo tiến độ, hạng mục con hay chứng từ mới (nghiệm thu, kiểm tra chất lượng, sự cố, phát thải) – dòng ngân sách sao chép khi điều chỉnh ngân sách **vẫn** giữ hạng mục ngừng dùng (không chặn điều chỉnh). Xóa hạng mục đã gắn chứng từ bị từ chối (*WBS_IN_USE*) – dùng *Ngừng sử dụng*. Nhập Excel không đổi mã cha của hạng mục đã có (dùng *Chuyển*); mọi dòng được kiểm tra trước, có lỗi thì không ghi. V069 bổ sung: cờ *không nhận chi phí*, mẫu mã WBS của công ty, kéo thả bằng chuột.
- **Phân bổ chi phí theo WBS / CBS (V063)**: phân bổ là bảng có phiên bản áp vào sổ khi đọc – không tách / đảo dòng sổ (giữ chỉ mục duy nhất của sổ, sổ cái TT99 và tín hiệu *đã hủy* của chi phí thiết bị). Phân bổ theo **chứng từ** (mọi dòng của chứng từ cùng cách chia), chưa theo từng dòng. Dự án bật *BLOCK* thì đơn hàng, hợp đồng, phát sinh, nghiệm thu, quyết toán, hóa đơn không đơn hàng, phiếu chi phí, phiếu kho không có WBS (trên phiếu hoặc phân bổ đủ WBS) sẽ không duyệt / ghi sổ được – nên bật sau khi đã lập WBS và hướng dẫn người dùng; mặc định WARN chỉ cảnh báo. Thiết bị, nhân công, phiếu chi khác, khấu hao không bị chặn. Báo cáo ngân sách – thực hiện theo mã chi phí, 5D BIM và ngân sách còn lại của dòng tiền đọc số đã phân bổ (tổng không đổi). Để sau: cờ *được ghi chi phí* của WBS.
- **Ngân sách WBS × mã chi phí, phân kỳ, từ dự toán / Excel (V064)** và **dự báo theo WBS, EAC, Kiểm soát chi phí (V065)**: dự án cũ giữ mặc định *không kiểm tra vượt ngân sách* (NONE) và EAC *theo cam kết* (COMMITTED – đúng cách tính trước đây), báo cáo chi phí cũ cho cùng số. *Lấy từ dự toán* đọc dòng dự toán, nếu dự toán không có dòng (trường hợp hiện tại của ứng dụng) thì đọc dòng BOQ của dự toán (trừ SECTION) theo mã chi phí / WBS của dòng BOQ – chỉ chi phí trực tiếp; chi phí chung, lợi nhuận, VAT không vào ngân sách. Chính sách **BLOCK** chặn duyệt đơn hàng / hợp đồng / phát sinh khi cam kết của **mã chi phí** (mã không có trong ngân sách = ngân sách 0) hoặc của **dự án** vượt ngân sách hiện hành (quy đổi VND trước khi so); dự án chưa có ngân sách duyệt không bị kiểm tra; chi phí thực hiện không bị chặn. Nên bật BLOCK sau khi ngân sách đã đủ mã chi phí. CPI cần tiến độ WBS (EV = ngân sách × % tiến độ); thiếu tiến độ hoặc chưa có chi phí thì dùng *ngân sách còn lại*. Rollback V065 từ chối khi đã có dự báo theo WBS.
- **BOQ thi công, liên kết thương mại – thi công, lợi nhuận hai cấu trúc, Change Order (V066)**: thêm 2 bảng, không ghi dữ liệu; BOQ / hợp đồng / ngân sách cũ giữ nguyên. Khi khởi động, mọi tenant được thêm quy trình duyệt mặc định *BOQ_MAPPING* (Ban lãnh đạo). Rollback từ chối khi đã có BOQ thi công.
- **Quyết toán chi phí WBS / dự án, nguồn Report Studio, công cụ AI chi phí (V067)**: thêm 2 bảng + 5 view báo cáo, không ghi dữ liệu nghiệp vụ. Khi khởi động, mọi tenant được thêm quy trình duyệt mặc định *COST_SETTLEMENT* (Ban lãnh đạo). Sau khi một quyết toán được duyệt, chứng từ chi phí mới vào phạm vi đó bị từ chối (`WBS_SETTLED`) cho tới khi đề nghị mở lại được duyệt – chưa có quyết toán nào thì không ảnh hưởng nghiệp vụ hiện có. Rollback từ chối khi đã có quyết toán.
- **Chiều WBS + 13 chỉ số chi phí theo WBS, mẫu dashboard *Kiểm soát chi phí theo WBS* (V068)**: chỉ thêm dữ liệu hệ thống của lớp ngữ nghĩa Report Studio, không thêm bảng, không đổi dữ liệu nghiệp vụ, cần V067. Rollback từ chối khi còn báo cáo / dashboard dùng chiều hoặc chỉ số mới. Sửa kèm: tab *Tài chính* của dự án và hợp đồng không còn tràn ngang trên điện thoại (lưới thiếu cột co giãn).
- **Sổ chi phí dự án với chứng từ ngoại tệ (V059)**: duyệt đơn hàng / hợp đồng / nghiệm thu / hóa đơn ngoại tệ của dự án tính bằng VND ghi sổ theo **VND = nguyên tệ × tỷ giá ngày ghi sổ**, giữ số nguyên tệ và tỷ giá trên bút toán; thiếu tỷ giá (≤ 31 ngày) thì **không duyệt được** (*FX_RATE_MISSING*) – kế toán nhập tỷ giá trước ở *Sổ cái → Tỷ giá & ngoại tệ*. Hủy chứng từ đảo đúng số đã ghi theo tỷ giá gốc. Bút toán ghi **trước V059** giữ nguyên số nguyên tệ (không sửa dữ liệu) – nếu cần, kế toán hủy và duyệt lại chứng từ. Dự án tính bằng ngoại tệ không quy đổi. Đối chiếu 3 bên (đơn hàng – nhập kho – hóa đơn) vẫn so theo số nguyên tệ của đơn (đúng bản chất, không đổi).
- Đã sửa (lỗi có từ V053): danh sách *Chứng từ chưa định khoản được* có lúc trống dù lần chạy vừa ghi nhận lỗi – lỗi cũ nay được dọn theo mã lần chạy thay vì so mốc thời gian (tham số `datetime` so với cột `datetime2(3)` làm lệch vài phần nghìn giây). Không đổi cấu trúc dữ liệu; lần chạy định khoản kế tiếp tự lập lại danh sách.
- Đánh giá lại áp dụng cho các dòng có vai trò tiền, phải thu, phải trả, khoản thu chưa rõ, vay, ký quỹ có gốc ngoại tệ; khoản trả trước / người mua trả trước hạch toán chung tài khoản công nợ cũng được đánh giá lại – kế toán điều chỉnh thủ công nếu cần loại trừ (khoản phi tiền tệ). Lãi vào 515, lỗ vào 6352 (vai trò *FX_GAIN* / *FX_LOSS*, gán được tài khoản khác); không dùng 413 trung gian.

### 1s. Quản lý công việc V084 (Phase 1)
- Đã có: công việc lõi (xem `docs/20-work-management.md`). Gantt: xem 1t. Lịch, workload, timesheet: 1u. Mẫu/lặp lại công việc: 1v. AI soạn nháp: 1w. Liên kết hợp đồng/BOQ/mua hàng/nghiệm thu: 1x.
- Quy trình trạng thái dùng chung cả doanh nghiệp (chưa theo từng dự án). % hoàn thành công việc không đồng bộ vào khối lượng/tiến độ vật lý.
- Triển khai: V084 tự chạy khi API khởi động; quyền `prj.task.*` tự gán vào mẫu vai trò (chỉ thêm). `TaskReminderScheduler` chạy 15 phút/lần.
- Rollback: `database/rollback/V084__work_management_core.down.sql` – **bị chặn (THROW 50084)** ngay khi đã có công việc dùng dữ liệu mới; trước đó thì gỡ sạch. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng 84 trong `dbo.SchemaVersion`, triển khai lại bản ứng dụng trước V084.


### 1t. Quản lý công việc V085 (Phase 2 – Gantt)
- Đã có: phụ thuộc FS/SS/FF/SF + độ trễ (không vòng lặp), mốc, phiên bản kế hoạch (dùng chung `prj.WbsBaseline`), kế hoạch/thực tế/dự báo, đường găng, kéo/giãn có xem trước + xác nhận, sửa ngày bằng bàn phím.
- Giới hạn: tính theo **ngày lịch** (Conbase chưa có lịch làm việc/ngày lễ – không tự đặt ra); dời tự động chỉ về sau; Gantt tối đa 2.000 công việc/dự án; chưa có xuất PDF/in Gantt; phụ thuộc chỉ trong một dự án.
- Triển khai: V085 tự chạy khi API khởi động (thêm 1 cột + 2 bảng, không đổi dữ liệu có sẵn). Không có quyền mới.
- Rollback: `database/rollback/V085__work_management_gantt.down.sql` – **bị chặn (THROW 50085)** khi đã có phụ thuộc, ảnh chụp công việc trong phiên bản kế hoạch hoặc mốc; trước đó gỡ sạch. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng 85 trong `dbo.SchemaVersion`, triển khai lại bản ứng dụng trước V085.

### 1u. Quản lý công việc V086 (Phase 3 – lịch, tải công việc, bảng giờ công)
- Đã có: lịch tháng/tuần/lịch trình (dời lịch qua đường Gantt), tải công việc theo người × ngày/tuần so với năng lực cấu hình, bảng giờ công tuần trình duyệt qua workflow `TIMESHEET` (xem `docs/21-work-calendar-workload-timesheet.md`).
- Giới hạn: **chưa trừ nghỉ phép/lễ** (HrOnline chưa có dữ liệu nghỉ phép/chấm công; năng lực là cấu hình chung toàn doanh nghiệp); **giờ công chưa thành chi phí/kế toán** (chi phí nhân công vẫn lấy từ `fin.LaborCostImport`); tải công việc là tải kế hoạch; lịch không đồng bộ lịch ngoài; không nhắc tự động khi chưa nộp bảng giờ.
- Triển khai: V086 tự chạy khi API khởi động; quyền `prj.time.log`, `prj.time.view` tự gán vào mẫu vai trò (chỉ thêm), `prj.time.manage` không gán vai trò mẫu.
- Rollback: `database/rollback/V086__work_management_time.down.sql` (chạy bằng `sqlcmd -b`) – **bị chặn (THROW 50086)**, không đổi gì, khi đã có bảng giờ, dòng giờ công hoặc yêu cầu duyệt `TIMESHEET`; khi chạy: xóa view, hai bảng, quy trình `TIMESHEET` chưa dùng, khóa `work.capacity`, tắt nguồn báo cáo; sau đó `DELETE dbo.SchemaVersion WHERE Version = 86`. Đã thử trên bản sao: chạy lại up, down bị chặn khi có dữ liệu, down, down lặp lại, up lại.

### 1v. Quản lý công việc V087 (Phase 4 – mẫu, công việc lặp lại, báo cáo)
- Đã có: mẫu công việc, lịch lặp, báo cáo qua Report Studio – nguồn `TASK_FLOW`, `TASK_DEPENDENCY` (cùng `TASK` mở rộng), 5 chiều, 17 chỉ số `TASK_*`, mẫu dashboard `WORK_OVERVIEW`, `WORK_TEAM`, `WORK_SCHEDULE` (xem `docs/22-work-templates-reporting.md` mục 3).
- Giới hạn: đường găng không có trong Report Studio (Gantt tính khi mở); "tiến độ trung bình" là % tự khai, không phải khối lượng đã xác nhận; lịch lặp không tạo bù ngày đã qua.
- Triển khai: V087 tự chạy khi API khởi động. Không có quyền mới. Tác vụ nền `TaskRecurrenceScheduler` – 15 phút/lần, lần đầu sau 3 phút; idempotent theo `(RecurrenceId, OccurrenceDate)`; tắt cùng `Jobs:Enabled`.
- Rollback: `database/rollback/V087__work_management_templates.down.sql` – **bị chặn (THROW 50087)** khi đã có mẫu/lịch/lần lặp/công việc tạo từ mẫu hoặc báo cáo/dashboard/mẫu Excel/công thức/chính sách trường dùng chỉ số, chiều, nguồn của V087; nếu không thì gỡ toàn bộ và khôi phục `rpt.vw_ProjectTask` của V084.

### 1v2. Quản lý công việc V092 (lịch làm việc doanh nghiệp)
- Đã có: ngày nghỉ lễ (cả ngày/nửa ngày) và ngày làm bù theo doanh nghiệp/công ty; trừ vào năng lực tải công việc và năng lực tuần của bảng giờ công; hiển thị trên Lịch và Gantt; công việc lặp lại giữ / dời / bỏ qua ngày nghỉ; nhập .xlsx/.csv và sao chép từ năm trước (xem `docs/21-work-calendar-workload-timesheet.md`).
- Giới hạn: không nạp sẵn ngày lễ (doanh nghiệp tự nhập từng năm); chưa trừ ngày nghỉ phép cá nhân (HrOnline chưa có dữ liệu); năng lực không theo người/ca; đường găng Gantt và ngày tương đối của mẫu vẫn theo ngày lịch; lịch lặp hằng ngày chọn *Dời* có thể dồn nhiều lần lặp vào cùng ngày làm việc.
- Triển khai: V092 tự chạy khi API khởi động. Không có quyền mới. Lịch lặp hiện có giữ `KEEP` (hành vi cũ).
- Rollback: `database/rollback/V092__work_calendar.down.sql` – **bị chặn (THROW 50092)**, không đổi gì, khi đã có ngày trong lịch, lịch lặp không phải `KEEP` hoặc lần lặp đã dời; khi chạy: xóa `prj.WorkCalendarDay`, cột `HolidayPolicy`, `TaskDate`. Đã thử trên bản sao: chạy lại up, down bị chặn khi có dữ liệu, down, down lặp lại, up lại.

### 1w. Quản lý công việc V088 (Phase 5 – Trợ lý AI, chỉ bản nháp)
- Đã có: chia nhỏ công việc, cập nhật tình hình, báo cáo tuần, rà soát kế hoạch – tất cả là bản nháp `ai.WorkDraft`, người dùng xác nhận mới áp dụng (xem `docs/23-work-ai.md`).
- Giới hạn: một lần gọi + một vòng sửa mỗi yêu cầu (tối đa 4.000 token đầu ra mỗi lần); bản nháp hết hạn áp dụng sau 7 ngày; báo cáo tuần dựa trên Gantt (tối đa 2.000 công việc/dự án – cờ `listTruncated`); rà soát tối đa 80 công việc đang mở, 30 đề xuất; báo cáo tuần đã duyệt được lưu trong bản nháp (chưa có kho “báo cáo dự án” riêng để đăng vào – không tạo bảng trùng).
- Triển khai: V088 chạy tự động khi API khởi động. Không có quyền mới.
- Rollback: `database/rollback/V088__work_management_ai.down.sql` – **bị chặn (THROW 50088)**, không đổi gì, khi đã có bản nháp hoặc doanh nghiệp đã đặt công tắc; ngược lại xóa `ai.WorkDraft` và cột `ai.Setting.WorkAssistEnabled`; sau đó `DELETE dbo.SchemaVersion WHERE Version = 88` và triển khai lại phiên bản ứng dụng trước V088.

### 1x. Quản lý công việc V089 (Phase 6 – tích hợp xây dựng)
- Đã có: liên kết công việc ↔ 12 loại bản ghi nghiệp vụ, tạo công việc từ bản ghi, đề xuất tiến độ WBS qua xác nhận có sẵn, thông báo đổi trạng thái (xem `docs/24-work-construction-integration.md`).
- Giới hạn: xem mục 5 của `docs/24-work-construction-integration.md` (một quy tắc đề xuất `ALL_LINKED_TASKS_DONE`, thông báo theo job quét – trễ tối đa ~15 phút, BOQ chưa gắn dự án không liên kết được…).
- Triển khai: V089 tạo bảng `prj.TaskLink` (idempotent). Job nền mới `TaskLinkWatchScheduler` (15 phút/lần). Không có quyền mới.
- Rollback: `database/rollback/V089__work_management_links.down.sql` – **bị chặn (THROW 50089)**, không thay đổi gì, khi bảng có dòng; nếu trống thì xóa bảng. Sau đó xóa dòng 89 trong `dbo.SchemaVersion` và triển khai lại bản ứng dụng trước V089. Đã thử trên bản sao DB dev: lên lại, xuống bị chặn khi có dữ liệu, xuống khi trống, xuống lại, lên lại.

### 1y. Watermark V090
- Đã có: Watermark Service dùng chung, cấu hình theo doanh nghiệp có phiên bản, watermark tệp (PDF, XLSX, DOCX, PPTX, PNG/JPG; CSV/IFC kèm README/manifest) và watermark giao diện (xem `docs/25-watermark.md`). Mặc định TẮT.
- Triển khai: V090 tự chạy khi khởi động. Gói mới: SkiaSharp 3.119.1 + `SkiaSharp.NativeAssets.Linux.NoDependencies` (MIT; Windows/IIS dùng native asset có sẵn trong gói). Phông DejaVu được nhúng vào assembly, không cần cài phông trên máy chủ. Cấu hình `Security:Watermark:Enabled` (mặc định true) là công tắc khẩn cấp cho toàn hệ thống.
- Rollback: `database/rollback/V090__watermark.down.sql` – **bị chặn (THROW 50090)**, không đổi gì, khi đã có chính sách, phiên bản hoặc logo của doanh nghiệp; khi chạy được: xóa 5 bảng `sec.Watermark*`, sau đó `DELETE dbo.SchemaVersion WHERE Version = 90`; triển khai lại bản ứng dụng trước V090 hoặc đăng ký lại `NoWatermarkService`. Đã thử trên bản sao.
- Giới hạn: XLSX – ảnh nền không được in; DOCX – một dấu chéo mỗi trang; PDF có mật khẩu hoặc có form giữ nguyên; JPG bỏ EXIF; PPTX chưa có chức năng xuất; watermark ẩn là metadata, xóa được; CSV/IFC không đánh dấu trong nội dung, chỉ kèm README/manifest; logo CONBASE chính thức chưa có trong mã nguồn; watermark không ngăn chụp màn hình.

### 1z. Export Security Pipeline V091 và kiểm kê xuất tệp
- Đã có: phân loại tài liệu, chính sách xuất (ALLOW/DENY/REQUIRE_MFA/REQUIRE_APPROVAL/MAX_ROWS/MAX_FILE_SIZE), phê duyệt xuất qua workflow `EXPORT_REQUEST`, nhật ký xuất chỉ thêm, liên kết tải có ký (xem `docs/26-export-security.md`). Kiểm kê: mọi tệp trao cho người dùng đi qua pipeline – **18 endpoint** (`docs/27-export-inventory.md` §2), gồm `WatermarkController.AssetContent` (`/api/security/watermark/assets/{id}/content`, SECURITY · WATERMARK_LOGO), nhật ký xuất (`/api/security/exports/audit/export`) và liên kết có ký (`/api/files/signed/{token}`); `ExportArchitectureTests` chặn mọi đường trả tệp khác.
- Triển khai: migration `V091__export_security.sql` chạy lại được nhiều lần (idempotent); quy trình mặc định "Phê duyệt xuất tài liệu" được seed khi khởi động. Phần kiểm kê không có migration. Cấu hình bắt buộc: `Storage:RootPath` phải nằm ngoài thư mục web (wwwroot) – nếu không API dừng khi khởi động với thông báo rõ. Reverse proxy không được cache phản hồi `/api` (đã `private, no-store`). Khóa cấu hình `Security:Export:*`: xem bảng cấu hình ở mục 3.
- Rollback: `database/rollback/V091__export_security.down.sql` – **bị chặn (THROW 50091)** nếu còn dữ liệu trong 5 bảng; nếu không còn dữ liệu: xóa 5 bảng và cột `StepUpMethod`. Đã kiểm thử trên bản sao `Conbase_RB6` của `Conbase_A6`: chạy lại up → down bị chặn khi có dữ liệu → dọn dữ liệu → down → chạy lại down → up. Kiểm kê xuất tệp: rollback = hoàn nguyên commit; không có thay đổi dữ liệu.
- Giao tệp lưu trữ dạng stream (không migration): IFC (tới 2 GB) luôn, tài liệu / đính kèm / tệp cổng / ảnh khi không gắn watermark – đọc thẳng từ kho, không nạp cả tệp vào bộ nhớ; nhật ký ghi sau byte cuối (SHA-256 của byte đã gửi; ngắt kết nối → FAILED `EXPORT_ABORTED`); `X-Export-Audit-Id` rỗng với tệp stream, tra bằng `X-Export-Audit-Ref`; Range được hỗ trợ (`docs/26-export-security.md` §7). Tệp phải gắn watermark được nạp vào bộ nhớ tối đa `Security__Export__MaxInMemoryBytes` (mặc định 128 MiB), lớn hơn → 422 `EXPORT_TOO_LARGE_FOR_WATERMARK`. Rollback: hoàn nguyên commit (không thay đổi dữ liệu).
- Giới hạn: tệp do hệ thống lập (Excel/PDF/CSV) và tệp phải gắn watermark vẫn xử lý trong bộ nhớ (có giới hạn ở trên); SYSTEM không thể đáp ứng yêu cầu MFA hay phê duyệt; phạm vi phê duyệt không gồm tên tệp; in bằng trình duyệt không đi qua pipeline; watermark không ngăn được chụp màn hình.

### 1aa. Quy trình duyệt V093 (đối chiếu HrOnline v2 WORKFLOW_ARCHITECTURE.md)
- Đã có: người duyệt quản lý cấp 1..5, mode QUORUM, điều kiện theo bước (danh sách trắng), tùy chọn trả lại / bắt buộc lý do từ chối, mô phỏng, hộp duyệt có SLA, bộ lọc và duyệt hàng loạt; chống tranh chấp khi duyệt đồng thời (xem `docs/19-construction-estimation.md` §18a).
- Triển khai: `V093__workflow_design_alignment.sql` chạy lại được, chỉ thêm cột/CHECK (không thêm bảng); định nghĩa cũ giữ nguyên hành vi.
- Rollback: `database/rollback/V093__workflow_design_alignment.down.sql` – **bị chặn (THROW 50093)** khi đã có bước `LINE_MANAGER`/`QUORUM`, điều kiện, tùy chọn khác mặc định, ảnh chụp dữ liệu hoặc lịch sử `SKIP`; đã thử trên bản sao.
- Giới hạn: tối đa 10 điều kiện/bước, 50 giá trị/điều kiện, 50 task/lần duyệt hàng loạt; (canvas kéo thả + rẽ nhánh: xem 1ac – V094); chưa có node song song, webhook, duyệt một chạm qua email, lịch làm việc cho SLA, trả lại bước trước; QUORUM: một từ chối kết thúc quy trình.

### 1ac. Quy trình duyệt dạng sơ đồ V094
- Đã có: trình thiết kế sơ đồ kéo thả `/admin/workflows/:id` (bước duyệt, điều kiện rẽ nhánh, gửi thông báo, Đã duyệt / Không duyệt), mô phỏng tô đường đi; định tuyến tính một lần khi trình (`RouteJson`); định nghĩa dạng danh sách cũ chạy như trước (xem `docs/19-construction-estimation.md` §18b).
- Triển khai: `V094__workflow_graph_designer.sql` chạy lại được, chỉ thêm cột/CHECK (không thêm bảng; SchemaGuard vẫn 378). Không cần cấu hình mới. Web thêm thư viện `@xyflow/react` 12.12.1 (MIT) – đóng gói trong bản build, tải riêng khi mở màn hình thiết kế.
- Rollback: `database/rollback/V094__workflow_graph_designer.down.sql` – **bị chặn (THROW 50094)** khi còn định nghĩa dạng sơ đồ, yêu cầu đã định tuyến hoặc lịch sử `NOTIFY`; đã thử trên bản sao DB dev (chặn → dọn dữ liệu trên bản sao → down → down lại → up). Chạy bằng `sqlcmd -b -I`, sau đó xóa dòng `dbo.SchemaVersion` 94. Rollback ứng dụng: hoàn nguyên commit (định nghĩa sơ đồ khi đó không mở được bằng bản cũ – phải lưu lại dạng danh sách trước).
- Rủi ro: quy trình đã lưu dạng sơ đồ là dữ liệu duyệt thật – không tự động chuyển đổi hay xóa khi rollback.

### 1ad. Nhánh song song, trả về bước trước, email / đẩy V095
- Đã có: nút Song song / Gộp nhánh trên sơ đồ, hành động “Trả về bước trước”, email phê duyệt theo lựa chọn của từng người, thông báo đẩy Web Push theo thiết bị (xem `docs/19-construction-estimation.md` §18c).
- Triển khai DB: `V095__workflow_parallel_return_push.sql` (chạy lại được; thêm 1 bảng `core.PushSubscription` – SchemaGuard 379). Chạy bằng tài khoản `conbase_migrator` như các migration khác; `conbase_app` cần SELECT/INSERT/UPDATE trên bảng mới: trên dev, kiểm thử bộ gửi chạy bằng tài khoản runtime đã đọc/ghi được; nếu production cấp quyền theo từng bảng thay vì theo vai trò/schema thì phải cấp thêm cho `core.PushSubscription`.
- Cấu hình (không bắt buộc – thiếu khóa thì thông báo đẩy tắt, mọi thứ khác chạy bình thường):
  1. Sinh khóa VAPID **trên máy chủ**: `dotnet Conbase.Api.dll --generate-vapid-keys` → in ra `Push__VapidPublicKey=…` và `Push__VapidPrivateKey=…`.
  2. Đặt hai giá trị vào cấu hình bí mật của site (biến môi trường của app pool / user secrets) cùng `Push__Subject=mailto:<hộp thư quản trị>`; **không** đưa khóa riêng vào appsettings trong mã nguồn, không dán vào chat/ticket.
  3. Đổi khóa = đăng ký cũ không còn dùng được (dịch vụ đẩy từ chối, máy chủ tự thu hồi sau 5 lần lỗi); người dùng cần bấm lại “Bật trên thiết bị này” – trình duyệt tự hủy đăng ký cũ có khóa khác rồi đăng ký mới.
  4. Máy chủ cần đi ra HTTPS tới dịch vụ đẩy: `fcm.googleapis.com`, `updates.push.services.mozilla.com`, `*.push.services.mozilla.com`, `*.notify.windows.com`, `web.push.apple.com` (danh sách `Push:AllowedHosts`). Trang phải chạy qua HTTPS (conbase.hronline.vn đã có).
  5. Email: dùng cấu hình gửi email hiện có (outbox `EMAIL`); không cần thêm gì.
- Web: thêm `sw.js` ở gốc site (phục vụ như tệp tĩnh, không cache dữ liệu). CSP hiện tại đã cho `worker-src 'self'`.
- Rollback: `database/rollback/V095__workflow_parallel_return_push.down.sql` – **bị chặn (THROW 50095)** khi đã có dữ liệu dùng tính năng mới (sơ đồ song song, đường đi định dạng mới, lượt duyệt bị trả về, lịch sử `RETURN_PREVIOUS`, tin `PUSH`, thiết bị đăng ký); đã thử trên bản sao DB dev (chặn → dọn dữ liệu trên bản sao → down → down lại → up). Chạy bằng `sqlcmd -b -I`, sau đó xóa dòng `dbo.SchemaVersion` 95. Rollback ứng dụng: hoàn nguyên commit; yêu cầu đang chạy theo định dạng mới không đọc được bằng bản cũ – phải hoàn tất hoặc hủy trước.
- Rủi ro: dịch vụ đẩy bên thứ ba có thể chậm/không giao – thông báo trong ứng dụng vẫn là kênh chính; email/đẩy chỉ là kênh bổ sung. Khóa VAPID riêng lộ → kẻ khác gửi được thông báo tới thiết bị đã đăng ký: xử lý bằng cách đổi khóa (bước 3).

### 1af. Nhóm Tài chính sau mô phỏng toàn luồng – V097 (tạm ứng chưa thu hồi, làm tròn nghiệm thu, đối chiếu kho)
- BUG-KT-02 (Cao): kế hoạch chi / lệnh chi trả đủ công nợ hóa đơn của đơn mua trong khi tạm ứng NCC của chính đơn đó (đã chi) chưa thu hồi → tổng tiền chi vượt giá trị
  hàng nhận. Nay `SupplierAdvanceGuard` (dùng lại vị thế đơn của đề nghị thanh toán NCC) chặn 422 `ADVANCE_NOT_RECOVERED` khi thêm / tăng dòng kế hoạch hoặc lập lệnh chi
  làm phần còn phải trả chưa lên kế hoạch của đơn nhỏ hơn tạm ứng đã chi chưa thu hồi; cách xử lý: lập đề nghị thanh toán NCC loại PAYMENT có khấu trừ tạm ứng.
  Khóa đơn mua (UPDLOCK) trước công nợ như luồng duyệt đề nghị NCC. Hợp đồng chi phí (tạm ứng `/api/contracts/{id}/advance`): hồ sơ thanh toán phải thu hồi ít nhất
  phần tạm ứng mà giá trị hợp đồng còn lại không đủ để thu hồi (mặc định tự nâng; số nhập nhỏ hơn → `ADVANCE_NOT_RECOVERED`). Rủi ro còn lại: hợp đồng kết thúc với
  khối lượng nghiệm thu thấp hơn giá trị hợp đồng – vẫn bị chặn ở quyết toán (`ADVANCE_NOT_RECOVERED`), nhà thầu phải hoàn trả tạm ứng thừa.
- Thành tiền nghiệm thu: `V097__acceptance_amount_rounding.sql` thêm `acp.AcceptanceLine.AmountDecimals` (tinyint NULL) và định nghĩa lại cột tính toán `Amount`
  = `ROUND(CurrentQuantity × UnitPrice, AmountDecimals)` khi có số lẻ, giữ nguyên công thức cũ khi NULL. Ứng dụng ghi số lẻ của loại tiền hợp đồng (không có hợp đồng:
  loại tiền dự án; VND = 0) khi lập / sửa biên bản. **Không đổi dữ liệu lịch sử** (dòng cũ giữ NULL → đúng số đã vào hồ sơ thanh toán, công nợ, sổ chi phí). Không thêm
  bảng (SchemaGuard vẫn 379). Rollback `database/rollback/V097__acceptance_amount_rounding.down.sql` – **bị chặn (THROW 50097)** khi đã có dòng làm tròn khác
  khối lượng × đơn giá; chạy lại được. Đã thử trên DB nháp: up → up lại → down bị chặn khi có dòng làm tròn → down → down lại → up. Chạy bằng `sqlcmd -b -I`, sau đó xóa dòng
  `dbo.SchemaVersion` 97.
- Đối chiếu sổ cái – sổ kho (152): phần lệch "không giải thích" là tồn kho của phiếu kho có ngày trước ngày bắt đầu ghi sổ (mô phỏng nhập tồn đầu kho trung tâm ngày −30
  so với ngày bắt đầu ghi sổ 01/12, không có bút toán số dư đầu kỳ cho 152). Đối chiếu nay liệt kê phần giải thích như tài khoản ngân hàng (phiếu trước ngày bắt đầu,
  bút toán số dư đầu kỳ / thủ công vào 152, phiếu đã ghi sổ kho chưa có bút toán, làm tròn chuyển kho). Sửa thêm: phiếu nhập chuyển kho nhận đúng giá trị đã xuất
  (trước đây số lượng × đơn giá bình quân làm tròn → lệch vài đồng khi chuyển hết tồn, chuyển kho không định khoản nên lệch nằm lại giữa sổ kho và 152).
- Bảo lãnh sắp hết hạn (≤ 30 ngày, hằng số `GuaranteeService.WarnDays`): không tái hiện được – bảo lãnh 25 ngày vẫn có trong `attention=true` và `expiringCount`
  (thêm kiểm thử với kế toán phạm vi công ty). Bước mô phỏng chạy lại bỏ qua bước lập nhưng bảo lãnh đã được gia hạn (+120 ngày) / giải tỏa ở lượt trước.

### 1ag. Mua hàng – Thầu phụ – Kho: dòng điều chỉnh theo báo giá, mở niêm phong bốn mắt, duyệt kiểm kê – V098
- Lỗi đã sửa:
  - Chiết khấu / phí vận chuyển / chi phí khác ghi ở cấp báo giá bị bỏ qua khi lập hợp đồng / đơn mua từ kết quả chọn. Ví dụ: báo giá 92,6 tr nhưng hợp đồng ra 102,6 tr.
  - Người lập RFQ tự mở niêm phong được.
  - Kiểm kê có chênh lệch được thủ kho tự ghi sổ điều chỉnh mà không qua duyệt.
- Dòng điều chỉnh: đơn giá dòng giữ như báo giá. Hợp đồng và đơn mua có thêm dòng `DISCOUNT` / `SHIPPING` / `OTHER` sao cho giá trị + VAT = tổng kết quả được duyệt. Sổ COMMITTED bằng giá trị sau điều chỉnh. Thiết kế chi tiết: `docs/02-modules-and-flows.md` (mục V098).
- Kiểm kê: có chênh lệch thì trình quy trình `STOCK_COUNT` (mặc định 1 bước, vai trò `DIRECTOR`, được tạo khi seed / nâng cấp tenant). Chỉ khi duyệt mới lập + ghi sổ phiếu điều chỉnh. Từ chối / trả lại thì quay về `COUNTING`. Phiên không chênh lệch kết thúc như cũ. Phiên đang `COUNTING` từ trước không bị ảnh hưởng: khi hoàn tất sẽ đi theo luồng mới.
- Triển khai DB: `V098__award_adjustments_stock_count_approval.sql`.
  - Chạy lại được. Thêm 2 bảng `ctr.ContractAdjustment`, `pur.PurchaseOrderAdjustment` (SchemaGuard 381), cột `acp.Acceptance.AdjustmentAmount` và `inv.StockCount.WorkflowInstanceId`, trạng thái kiểm kê `PENDING_APPROVAL`.
  - Không đổi dữ liệu cũ: hợp đồng / đơn đã lập trước V098 không có dòng điều chỉnh. Nếu cần, lập phụ lục / phát sinh hoặc lập lại chứng từ nháp.
  - Chạy bằng `conbase_migrator`. Nếu production cấp quyền theo từng bảng, phải cấp SELECT/INSERT/UPDATE/DELETE trên 2 bảng mới cho `conbase_app`.
- Rollback: `database/rollback/V098__award_adjustments_stock_count_approval.down.sql`.
  - **Bị chặn (THROW 50098)** khi đã có dòng điều chỉnh, biên bản có `AdjustmentAmount ≠ 0`, hoặc phiên kiểm kê đã qua duyệt / đang chờ duyệt.
  - Đã thử trên DB dựng mới V027→V098: chặn khi có dòng → down → down lại → up → up lại, tất cả rc=0; số bảng 381 → 379 → 381. DB thử đã xóa.
  - Chạy bằng `sqlcmd -b -I`, sau đó xóa dòng `dbo.SchemaVersion` 98. Rollback ứng dụng: hoàn nguyên commit sau khi đã xử lý xong các phiên kiểm kê chờ duyệt.
- Còn lại / rủi ro:
  - Phiếu nhập kho, ghép hóa đơn mua vào và quyết toán NCC vẫn tính theo đơn giá dòng. Dòng điều chỉnh của đơn mua chưa đi vào đối chiếu 3 chiều.
  - Hợp đồng có nhiều thuế suất dùng thuế suất đầu hợp đồng.

### 1ae. Số chứng từ duy nhất theo công ty – V096 (phát hiện khi chạy mô phỏng toàn luồng)
- Lỗi: bộ đánh số `core.NumberSequence` cấp số theo **công ty**, nhưng 5 bảng lại khóa duy nhất theo **tenant** – công ty thứ hai trong cùng tenant luôn nhận lại số `…-00001`,
  bị 409 `DUPLICATE`, giao dịch hoàn lại nên bộ đếm không tăng → **không bao giờ lập được** biên bản sai lệch giao nhận, đề nghị thanh toán NCC, phiếu yêu cầu thanh toán
  chi phí, yêu cầu duyệt xuất tệp, biên bản thanh lý hợp đồng (quyết toán HĐ kẹt ở bước duyệt cuối). Tenant chỉ có một công ty không gặp lỗi.
- Triển khai DB: `V096__document_number_per_company.sql` – đổi khóa duy nhất của `inv.ReceiptDiscrepancy`, `fin.SupplierPaymentRequest`, `fin.ExpenseRequest`,
  `sec.ExportApprovalRequest` sang `(CompanyId, số)` như đơn mua hàng / hợp đồng; thêm `ctr.Liquidation.CompanyId` (lấy từ hợp đồng, NOT NULL, FK) và khóa
  `(CompanyId, LiquidationNo)`. Không đổi dữ liệu ngoài việc điền `CompanyId`; số cũ đã duy nhất theo tenant nên chắc chắn duy nhất theo công ty. Không thêm bảng
  (SchemaGuard vẫn 379). Chạy bằng `conbase_migrator`.
- Rollback: `database/rollback/V096__document_number_per_company.down.sql` – **bị chặn (THROW 50096)** khi hai công ty của một tenant đã dùng cùng một số (không thể quay
  về khóa theo tenant nếu không đánh số lại chứng từ đã phát hành). Đã thử trên bản sao DB dev: down → down lại (chạy lại được) → up → tạo số trùng giữa hai công ty
  → down bị chặn, không thay đổi gì; bản sao đã xóa. Chạy bằng `sqlcmd -b -I`, sau đó xóa dòng `dbo.SchemaVersion` 96.
- Kiểm thử: `DocumentNumberScopeTests` – mọi khóa duy nhất dạng (TenantId, …No) trên bảng có CompanyId bị coi là lỗi.

### 1ah. Vai trò mẫu, IFC rỗng, đơn giá phát sinh (phát hiện khi chạy mô phỏng toàn luồng) – không migration
- **Vai trò mẫu** (`RoleTemplates`): ACCOUNTANT + `ctr.contract.manage`, `core.period.manage`; PROJECT_MANAGER + `prj.project.create`, `sub.package.manage`,
  `ctr.contract.manage`; SITE_ENGINEER + `est.boq.view`, `ctr.contract.view`; WAREHOUSE + `est.boq.view`; VIEWER bỏ `rpt.sensitive.view`, `sec.*`.
  **Chỉ doanh nghiệp tạo mới** nhận; doanh nghiệp đang chạy (production) **không đổi** khi nâng cấp – quản trị tự gán theo hướng dẫn ở
  `docs/05-security-rbac.md` (*Vai trò mẫu*). Test: `RoleTemplateTests` (tenant mới có quyền; đồng bộ quyền khi nâng cấp không thêm).
- **BIM**: tệp IFC 0 cấu kiện → phiên bản `FAILED` (`BIM_NO_ELEMENTS`), không thay phiên bản hiện hành → liên kết ERP không còn bị `ORPHANED` hàng loạt.
  Phiên bản rỗng đã thành hiện hành trước bản sửa: tải lại phiên bản đúng (liên kết `RESTORED` theo GlobalId).
- **Phát sinh HĐ**: hạng mục đã có trong HĐ phải dùng đơn giá dòng HĐ (422 `VARIATION_PRICE_MISMATCH` khi lưu / trình / duyệt). Phát sinh nháp cũ có đơn giá
  khác sẽ bị chặn khi trình/duyệt – sửa đơn giá về đơn giá HĐ hoặc tách thành hạng mục BOQ riêng. HĐ đã lệch từ trước (Σ dòng ≠ giá trị hiện hành) không tự sửa.
- Rollback: hoàn nguyên commit (không có thay đổi CSDL).

### 1ai. Chống deadlock khi nhiều người làm việc đồng thời – V099 (phát hiện khi chạy lại mô phỏng 10 dự án trên CSDL mới)
- **Triệu chứng**: HTTP 500 (SQL 1205, deadlock) khi duyệt nhiều phiếu cùng lúc (`/api/workflow/tasks/{id}/act`, xem chi tiết phiếu), khi cập nhật tiến độ
  WBS của nhiều dự án song song (162 lần trong một lượt mô phỏng), nhập BOQ theo lô và đánh giá Bid/No-Bid nhiều gói cùng lúc. Báo cáo deadlock (`system_health`): khóa X / RangeS-U trên `PK_wf_WorkflowTask`,
  `PK_prj_WbsItem` – truy vấn theo phiếu / theo dự án quét cả bảng vì chỉ mục chỉ có một cột khóa, không bao các cột được đọc.
- **Sửa**: chỉ mục bao phủ `wf.WorkflowTask (InstanceId, StepNo, Id)`, `wf.WorkflowHistory (InstanceId, Id)` (DROP_EXISTING, cùng tên chỉ mục cũ) và
  `prj.WbsItem (ProjectId, Id)` mới, `est.BoqItem` IX_Sheet thêm INCLUDE (ItemType, Amount) – tổng BOQ sau mỗi lần lưu, `tnd.BidEvaluation
  (TenderPackageId, Status)` mới – khóa chỉ nằm trong phiếu / dự án / BOQ / gói thầu đang xử lý. Không đổi dữ liệu.
- **Bid/No-Bid**: đánh giá đầu tiên của công ty tự tạo bộ tiêu chí mặc định – hai gói thầu đánh giá cùng lúc từng cùng tạo (deadlock). Nay khóa dòng
  công ty (`LockCriteriaAsync`, UPDLOCK HOLDLOCK – cùng cách với tờ khai thuế) rồi đọc lại; lưu bộ tiêu chí cũng khóa như vậy.
- **Đã đánh giá, không áp dụng**: bật `READ_COMMITTED_SNAPSHOT` (thử trên CSDL dev: không giảm deadlock vì đây là xung đột ghi–ghi / khóa phạm vi; lại là
  thay đổi cấu hình CSDL production); tự chạy lại giao dịch khi 1205 (660 chỗ gọi `InTransactionAsync`, chưa chứng minh được mọi khối chạy lại an toàn).
- **Lần mô phỏng thứ 4** (sau các sửa trên) còn 10 deadlock ở chỗ khác, cùng một kiểu (bảng dòng nhỏ đọc/tính tổng theo khóa cha mà chỉ mục không bao cột):
  `fin.BudgetLine` (lấy dự toán vào ngân sách của nhiều dự án cùng lúc → 500 ở `/api/budgets/{id}/from-estimate`, `GET /api/budgets/{id}`, làm 7/10 dự án dừng ở
  bước dự toán), `acp.AcceptanceLine`/`acp.Acceptance`/`ctr.ContractAdjustment` (lưu nghiệm thu), `pur.PurchaseRequestLine` (trạng thái đề nghị mua sau khi lập đơn).
  Bổ sung trong V099: `fin.BudgetLine (BudgetId, Id)`, `acp.AcceptanceLine (AcceptanceId, Id)`, `ctr.ContractAdjustment (ContractId)`,
  `pur.PurchaseRequestLine (PrId, Id)` có INCLUDE; `IX_acp_Acceptance_ContractId` thêm INCLUDE (`IsDeleted, Status, AdjustmentAmount`).
  Lần mô phỏng thứ 5 (sau các sửa trên) không còn deadlock nào ở các bảng kể trên; còn một chỗ mới: ghi kết quả thầu của 9 gói cùng lúc (UPDATE gói thầu rồi
  đọc chi tiết cơ hội trong cùng giao dịch) → `IX_tnd_TenderPackage_OpportunityId` thêm INCLUDE (`PackageCode, PackageName, BidPrice, Status, IsDeleted`).
  Chụp phiên bản WBS (`InsertBaselineAsync`) đọc `prj.WbsItem` bằng `FORCESEEK` theo dự án – trước đây quét PK, chạm dòng WBS của dự án khác đang bị khóa
  trong khi giao dịch kia chờ khóa phạm vi của dự án này.
- **Nạp CBS mặc định đồng thời** (`POST /api/boqs/cost-codes/defaults`): hai người bấm cùng lúc trên doanh nghiệp mới → 409 trùng mã. Nay tuần tự theo tenant
  bằng `sp_getapplock` trong giao dịch (cùng cách với đồng bộ carbon) – mọi lần gọi thành công, mỗi mã đúng một lần (test `Loading_default_cbs_concurrently_is_idempotent`).
- **V100 (lần mô phỏng thứ 6)**: 19 deadlock còn lại cùng kiểu ở bảng khác – thêm chỉ mục bao phủ `fin.Budget (ProjectId, Id)` (lập/duyệt ngân sách:
  `HasOpenDraftAsync` UPDLOCK HOLDLOCK quét PK → khóa phạm vi ngân sách mọi dự án), `ctr.ContractLine (ContractId, Id)`, `pay.PaymentPlanLine (PlanId, Id)`,
  `prj.TimeEntry (TimesheetId, Id)`, `pur.Delivery (PoId, Id)`, `sub.WorkPackage (ProjectId, Id)`, `ops.ProgressEntry (ProjectId, WbsItemId, EntryDate, Id)`. Trong mã: cây WBS (`WbsAsync`) và vân tay
  BOQ đọc bằng `FORCESEEK`; các `INSERT … SELECT` sao chép BOQ / lưu bộ giá dùng `OPTION (LOOP JOIN)` để kiểm tra khóa ngoại bằng seek (trước đây kế hoạch
  semi-join quét `PK_est_Boq` và chạm BOQ khác đang bị khóa); cập nhật trạng thái đề nghị mua lấy danh sách đề nghị trước, khóa theo thứ tự Id và cập nhật theo danh sách (trước đây UPDATE
  quét bảng đề nghị mua với khóa U, chạm đề nghị của đơn hàng khác)); ghi sổ phiếu nhập theo đơn hàng khóa đầu đơn hàng trước rồi mới
  khóa dòng (bằng seek) – cùng thứ tự với lập/sửa đợt giao hàng (trước đây nhập kho và lập đợt giao cùng đơn khóa ngược thứ tự).
  Mô phỏng lần 9 thêm hai chỉ mục: `sub.WorkPackageItem (BoqItemId, Id)` cho kiểm tra khối lượng BOQ còn lại khi lập gói thầu phụ
  (khóa theo hạng mục BOQ, nay bằng seek – trước quét khóa chính, các GĐDA lập gói cùng lúc khóa vòng nhau) và `pur.RfqAward (RfqId, Id)`;
  chèn dòng đề xuất trúng thầu RFQ dùng `OPTION (LOOP JOIN)`. Mô phỏng lần 10: dòng đơn hàng có chỉ mục bao phủ theo đơn (`PoId`) và theo
  dòng đề nghị mua (`PrLineId`), dòng đợt giao theo dòng đơn hàng; đọc dòng đơn hàng khi nhập kho / lập đợt giao dùng `FORCESEEK`;
  chấm điểm báo giá RFQ (MERGE `pur.BidEvaluation`) dùng chỉ mục duy nhất (báo giá, người chấm) thay vì quét khóa chính.
  Mô phỏng lần 11: khối lượng "đã đặt" của dòng đề nghị mua / dòng trúng thầu tìm dòng đơn hàng trước rồi mới tới đầu đơn (`FORCESEEK`
  hai phía) – cùng thứ tự với lưu đơn hàng (dòng rồi đầu đơn); danh sách đơn hàng của một đề nghị mua cũng lấy từ dòng đơn hàng theo
  `PrLineId` rồi mới đọc đầu đơn; trước đây xem đề nghị mua khi đang lưu đơn hàng bị deadlock.
  Mô phỏng lần 13 (lần đầu cả 10 dự án tới phân hệ Carbon cùng lúc): mọi giao dịch ghi Carbon (hệ số phát thải, bản ghi hoạt động,
  loại nhiên liệu thiết bị) lấy applock đồng bộ carbon của doanh nghiệp trước tiên – trước đây tạo hệ số / đổi nhiên liệu thiết bị khóa
  hệ số / thiết bị rồi mới chờ applock trong khi lần đồng bộ đang giữ applock lại chờ đọc chính các dòng đó.
  Mô phỏng lần 14: cấp số chứng từ (MERGE `core.NumberSequence`, dùng chung cho mọi loại chứng từ) khóa theo chỉ mục duy nhất
  (doanh nghiệp, mã dãy số, kỳ) thay vì khóa dải trên khóa chính; xóa dòng phiếu kho khi lưu phiếu dùng seek theo phiếu. Rollback: `database/rollback/V100__concurrency_covering_indexes_2.down.sql` (đã chạy thử down → up).
- **Còn theo dõi**: log API ghi `deadlocked` nếu còn gặp; người dùng thao tác lại là được (giao dịch bị hủy đã rollback trọn vẹn).
- Test: `WorkflowConcurrencyTests` (12 phiếu duyệt song song + đọc song song; kiểm tra định nghĩa chỉ mục). Rollback: `database/rollback/V099__concurrency_covering_indexes.down.sql`
  (đã chạy thử down → up trên CSDL dev). Thời gian tạo chỉ mục tỷ lệ với số dòng – nên chạy ngoài giờ làm việc.

### 1ab. Kiểm thử rollback chuỗi V091 → V086 (đợt WM3–WM6, watermark, xuất tệp)
- Thực hiện trên DB thử dựng mới tới V091 qua API (không đụng DB thật): chạy lần lượt các file `.down.sql` V091, V090, V089, V088, V087, V086 – tất cả thành công (rc=0); số bảng ngoài `dbo` giảm 377 → 372 → 367 → 366 → 365 → 360 → 358; `rpt.vw_ProjectTask` trở về 21 cột như trước V086.
- Xóa các dòng `dbo.SchemaVersion` ≥ 86 rồi khởi động lại API: áp lại đủ 6 migration, số bảng trở lại 377 – migration và rollback khớp hai chiều. DB thử đã xóa sau kiểm thử.
- V092 (lịch làm việc) và V093 (quy trình duyệt) được kiểm thử rollback riêng (THROW 50092/50093 khi còn dữ liệu; chạy lại được).
- Lưu ý vận hành: rollback theo thứ tự ngược số phiên bản; sau rollback thủ công phải xóa dòng tương ứng trong `dbo.SchemaVersion`.

## 2. Rủi ro & biện pháp

| Rủi ro | Mức | Biện pháp |
|---|---|---|
| Nhập trùng dữ liệu giữa phân hệ | Cao | Bảng sở hữu duy nhất + unique/CHECK ở CSDL (xem 01 §2) |
| Lộ báo giá giữa các NCC | Cao | RFQ niêm phong, lọc theo `PartnerId` ở SQL, test tự động |
| Vượt quyền qua API | Cao | Kiểm tra ở service, phạm vi dịch thành SQL, trả 404 khi ngoài phạm vi; test gọi API trực tiếp |
| Thanh toán trùng / vượt công nợ | Cao | CHECK `Paid + Scheduled ≤ Amount`, unique nghiệm thu ↔ hồ sơ thanh toán, workflow `PAYMENT_PLAN` |
| Ghi nhận chuyển tiền chưa thật | Cao | Trạng thái chi chỉ chuyển “đã chi” khi có xác nhận ngân hàng hoặc người dùng có quyền |
| AI thực hiện thao tác rủi ro | Cao | `ai.ActionProposal` + CHECK `ConfirmedBy`; thực thi qua service thường (cùng quyền/workflow) |
| Sửa số liệu kỳ đã khóa | TB | `core.FiscalPeriod` + `EnsurePeriodOpenAsync`; điều chỉnh bằng bút toán đảo |
| Hiệu năng khi dữ liệu lớn | TB | Phân trang server, chỉ mục cho mọi FK + bộ lọc chính, Dapper; dashboard tổng hợp bằng SQL |
| Mã phân loại quốc tế sai | TB | Mã nội bộ không được gắn hệ quốc tế (CHECK), cờ `IsVerified` |
| Đồng bộ HrOnline | TB | Chỉ lưu mã tham chiếu; import chi phí nhân công có kiểm tra trùng kỳ |
| Phạm vi dự án quá lớn cho một lần | TB | Giao theo giai đoạn, mỗi giai đoạn chạy được độc lập |
| Mã đối tác tự sinh trùng giữa các công ty cùng tenant (lỗi có từ trước, sửa ở đợt V054) | TB | Bộ đếm `DT-yyyy-` theo công ty nhưng mã đối tác duy nhất theo tenant: công ty thứ hai bị 409 mãi vì giao dịch rollback không tăng bộ đếm. Nay `PartnerCodes.NextAsync` thử tối đa 5 lần, khi trùng thì đẩy bộ đếm lên số lớn nhất đang có (`NumberingService.EnsureAtLeastAsync`); không đổi mã đã có, không cần migration |

## 3. Triển khai

### Yêu cầu
- SQL Server 2019+ (khuyến nghị bật TDE/backup tự động), .NET 8 runtime, reverse proxy HTTPS (Nginx/IIS/Azure App Service), lưu trữ tệp bền vững (ổ đĩa mạng hoặc blob).

### Cấu hình (biến môi trường, không commit bí mật)
| Khóa | Ý nghĩa |
|---|---|
| `Database__ConnectionString` | Chuỗi kết nối **runtime** (role `conbase_runtime`, không DDL) – xem `13-deployment-guide.md` §2 |
| `Database__MigrationConnectionString`, `Database__RuntimeUser`, `Database__AutoMigrate` | Tài khoản migration riêng (chỉ lúc `--migrate`), tên user runtime, `false` ở production |
| `Jwt__PreviousSigningKeys__N`, `Security__PreviousSecretKeys__N` | Khóa cũ khi xoay khóa (chỉ xác thực/giải mã) – `12-security.md` §7.3 |
| `Jwt__SigningKey` | Bí mật ≥ 32 byte (Key Vault / secret store) – API không khởi động nếu thiếu |
| `Jwt__Issuer`, `Jwt__Audience`, `Jwt__AccessTokenMinutes` | Tham số token |
| `Auth__MaxFailedAttempts`, `Auth__LockoutMinutes`, `Auth__RefreshTokenDays` | Chính sách đăng nhập |
| `Storage__RootPath` | Thư mục lưu tài liệu – **phải nằm ngoài wwwroot** (nếu không API dừng khi khởi động) |
| `Smtp__Host`, `Smtp__Port`, `Smtp__EnableSsl`, `Smtp__UserName`, `Smtp__Password`, `Smtp__From` | Gửi e-mail (không cấu hình → thư nằm trong hàng đợi, không báo là đã gửi) |
| `Cors__Origins__0` | Origin web nếu tách domain |
| `RateLimit__AuthPerMinute`, `RefreshPerMinute`, `PerMinute` | Giới hạn tần suất |
| `Seed__Enabled` + `Seed__*` | Chỉ bật cho lần khởi tạo tenant đầu tiên, sau đó tắt |
| `Swagger__Enabled` | Tắt ở production nếu không cần |
| `Benchmark__PoolKey` | Bí mật ≥ 32 ký tự cho mã băm một chiều của kho benchmark ngành (S6); không đặt → benchmark ngành tắt, benchmark nội bộ vẫn chạy. File `appsettings.Development.json` chỉ có khóa dev |
| `Security__SecretKey` | Khóa (≥ 32 byte, base64) mã hóa API key của nhà cung cấp AI; nên đặt riêng, không dùng chung khóa JWT |
| `Security__Detection__*` | Ngưỡng phát hiện bất thường (chỉ cảnh báo, không tự chặn) – `12-security.md` §8.4; ứng phó sự cố: `15-incident-response.md` |
| `Security__Watermark__Enabled` | Công tắc khẩn cấp watermark toàn hệ thống (mặc định `true`; `false` tắt mọi watermark mà không sửa dữ liệu) – V090 |
| `Security__Export__ApprovalGrantHours` | Thời hạn được xuất sau khi yêu cầu xuất được duyệt (mặc định 24 giờ) – V091 |
| `Security__Export__DownloadTokenMinutes` | Thời hạn liên kết tải có ký (mặc định 10 phút) – V091 |
| `Security__Export__MaxInMemoryBytes` | Tệp lưu trữ lớn nhất được nạp vào bộ nhớ để gắn watermark / nén tệp kèm (mặc định 134217728 = 128 MiB, giới hạn 1 MiB – 1 GiB); lớn hơn → 422 `EXPORT_TOO_LARGE_FOR_WATERMARK`. Tệp không cần sửa luôn được stream – không phụ thuộc giá trị này |
| `Security__Export__DownloadTokenKey` | Khóa ký liên kết tải; rỗng thì suy ra từ `Jwt:SigningKey`. Nên đặt riêng ở production và xoay vòng định kỳ – V091 |

Hướng dẫn triển khai an toàn đầy đủ: `13-deployment-guide.md`; sao lưu – khôi phục: `14-backup-recovery.md`.

### Build & phát hành (một host)
```bash
cd web && npm ci && npm run build                       # → web/dist
dotnet publish src/Conbase.Api -c Release -o out
cp -r web/dist/* out/wwwroot/                           # API phục vụ SPA, fallback index.html
ASPNETCORE_ENVIRONMENT=Production dotnet out/Conbase.Api.dll
```
- Migration (`database/migrations/V*.sql`, nhúng trong API) chạy tự động khi khởi động, ghi `dbo.SchemaVersion` + checksum; file đã chạy mà bị sửa → dừng khởi động.
- Kiểm tra sức khỏe: `GET /health`.
- Job nền (Outbox e-mail, nhắc SLA) chạy trong tiến trình API; khi chạy nhiều instance, bật job ở một instance (`Jobs__Enabled=false` ở các instance còn lại).

### Kiểm thử trước khi phát hành
```bash
dotnet test                                    # 227 test – cần SQL Server (tạo/xóa DB tạm)
cd web && npm run typecheck && npm run lint && npm test && npm run build
node e2e/smoke.e2e.cjs                         # khi API + web đang chạy (BASE_URL, TENANT, ADMIN_USER, ADMIN_PASS)
node e2e/commercial.e2e.cjs                    # giai đoạn 2: vật tư → NCC đăng ký → RFQ niêm phong → chọn thầu → CRM → đấu thầu → BOQ
node e2e/procurement.e2e.cjs                   # giai đoạn 3: PR → RFQ → PO → sổ COMMITTED; gói thầu phụ → hợp đồng; cổng NCC
node e2e/operations.e2e.cjs                    # giai đoạn 4: kho → nhập theo PO → chuyển/xuất → INCURRED; WBS → tiến độ 4 mắt; nhật ký; sự cố; thiết bị
node e2e/finance.e2e.cjs                       # giai đoạn 5: nghiệm thu → hồ sơ thanh toán → công nợ → kế hoạch tuần → lệnh chi → xác nhận chi
node e2e/analytics.e2e.cjs                     # giai đoạn 6: cấu hình AI + ngân sách → báo cáo → bảng điều khiển → trợ lý đề xuất → xác nhận → PR nháp; người xem bị chặn
node e2e/platform.e2e.cjs                      # giai đoạn 7: phòng ban → kỳ kế toán (khóa/mở lại có lý do) → thiết kế quy trình → ủy quyền → HrOnline (stub loopback): đồng bộ, khóa người nghỉ việc, chi phí nhân công
node e2e/aios.e2e.cjs                          # giai đoạn 8: cài pilot → kích hoạt → sự kiện → đề xuất → người xác nhận → PR nháp; dừng khẩn cấp
node e2e/intelligence.e2e.cjs                  # S1: kỹ sư (điện thoại) báo vấn đề có ảnh, báo khi mất mạng → gửi lại đúng 1 lần; ảnh SAU → xử lý; PM xác nhận (4 mắt);
                                               #     tab Lợi nhuận: thực tế/kế hoạch/dự báo, lý do chưa tính CPI/SPI, quét bất thường, bỏ qua có lý do, quét lại không trùng
node e2e/contracts.e2e.cjs                     # S2: PDF 2 trang (trình duyệt in) → đọc điều khoản (mô hình giả loopback) → trích dẫn bịa bị loại; mâu thuẫn 30/45 ngày
                                               #     → xem trang gốc → xác nhận/loại có lý do → nghĩa vụ → sự kiện (hạn thông báo) → khiếu nại → duyệt → người ghi nhận đã gửi
node e2e/cashflow.e2e.cjs                      # S3: công ty mới (không dữ liệu) → “Chưa xác định/Không tính được”; tài khoản 100 tr → khoản thuế 150 tr nhập ở UI
                                               #     → funding gap 70 tr; kịch bản phát sinh 10 tr → 80 tr (gốc không đổi); người xem: không nút ghi, API 403; điện thoại
node e2e/tenders.e2e.cjs                       # S4: PDF HSMT 2 trang → đọc yêu cầu (mô hình giả loopback) → yêu cầu bịa bị loại → xem trang gốc → xác nhận, “chưa đáp ứng”
                                               #     → checklist nghiêm trọng → Bid/No-Bid (80 điểm → có điều kiện) → quyết định có lý do → nhập BOQ CSV thiếu đơn vị
                                               #     (chọn đơn vị / bỏ qua) → kịch bản giá từ dự toán đã duyệt → trình giá → giám đốc duyệt; người xem bị API chặn; điện thoại
                                               # (đăng nhập nhiều lần: chạy lại liên tiếp có thể chạm giới hạn 60 lần/phút → chờ 1 phút)
node e2e/bim.e2e.cjs                           # S5: dự án → mô hình → tải IFC (job nền) → viewer → tìm C1 → liên kết WBS + BOQ (UI) → 4D chỉ tính tiến độ đã xác nhận
                                               #     → góc nhìn → tải v2 (C4 bị xóa): liên kết C4 “mất”, gợi ý, không tự gán; so sánh → 5D = tổng ERP; .rvt 400; kỹ sư: 403, điện thoại
node e2e/benchmark.e2e.cjs                     # S6: dự án FITOUT (kích hoạt qua giám đốc) → hồ sơ so sánh (loại khỏi benchmark thiếu lý do bị từ chối)
                                               #     → tính lại bộ dữ liệu → mỗi chỉ số có n/cần, chi phí/m² “Không đủ mẫu” + định nghĩa/nguồn
                                               #     → lưu + mở lại báo cáo → tiêu chí thiếu nhóm quy mô bị từ chối (UI + API 422) → đồng ý/thu hồi
                                               #     → người xem bị API từ chối (403), xem trên điện thoại không tràn ngang
node e2e/carbon.e2e.cjs                        # S7: dự án → nhập điện đo đếm (thiếu chứng từ bị từ chối) → “Chưa tính / Thiếu hệ số”, không bằng 0
                                               #     → thêm hệ số có nguồn (thiếu nguồn bị từ chối) → tự tính lại 1.200 kWh × 0,6 = 720 kg CO2e
                                               #     → người nhập không tự xác minh (UI ẩn + API 422), cán bộ ESG xác minh có tài liệu → bản ghi đã xác minh không sửa được
                                               #     → báo cáo ESG nháp → người xem bị API từ chối (403), điện thoại không tràn ngang
node e2e/client-portal.e2e.cjs                 # S8: bật cổng + tạo tài khoản APPROVER (mật khẩu tạm) + công bố tài liệu + trình phê duyệt (UI nhà thầu)
                                               #     → CĐT đổi mật khẩu lần đầu → /client: tiến độ thực tế/kế hoạch đã xác nhận, 1 chờ duyệt
                                               #     → URL nội bộ chuyển về /client, API nội bộ 403 CLIENT_PORTAL_ONLY, dự án khác 404 (API + UI)
                                               #     → Gantt + bảng, tải phiên bản đã công bố → VIEWER không được quyết định (403)
                                               #     → sai mật khẩu bị từ chối, đúng → đã duyệt “Đã xác thực lại” + audit → trợ lý (không lộ chi phí)
                                               #     → làm rõ của CĐT được nhà thầu trả lời trong UI → điện thoại không tràn ngang
node e2e/unified.e2e.cjs                       # S9: dự án (WBS lẽ ra xong hôm qua) + hợp đồng CĐT + sự kiện chậm mặt bằng chưa khiếu nại
                                               #     → /apps → /intelligence CEO 360 + 5 tab vai trò → Tổng hợp 360: chưa tính = Chưa đánh giá
                                               #     → Tính lại → Nghiêm trọng, yếu tố có loại/nguồn, không biên 100% khi chưa có chi phí
                                               #     → DELAY_CLAIM: bỏ qua thiếu lý do bị chặn, Nhận xử lý, tính lại giữ quyết định
                                               #     → Ctrl+J: câu ngắn bị chặn, câu dòng tiền, câu dự án có nhãn dữ liệu → mở dự án
                                               #     → agent tổng hợp DRAFT, thêm/ngừng giới hạn mức tự chủ → kỹ sư: ẩn hợp đồng/chi phí/
                                               #       dòng tiền, API 403 khi quyết định/sửa ma trận/cài agent, điện thoại không tràn ngang
```

- **V069 – phân bổ theo dòng, hạng mục không nhận chi phí, mẫu mã WBS, phân bổ chi phí chung, kéo thả**: dữ liệu cũ không đổi (mọi hạng mục mặc định *nhận chi phí*, mọi phân bổ cũ là cấp chứng từ, chưa có mẫu mã). Sau khi đặt một hạng mục nhóm *không nhận chi phí*, phiếu kho / nghiệm thu nêu thẳng hạng mục đó sẽ bị từ chối khi ghi sổ (`WBS_NOT_COST_BEARING`) – chọn hạng mục con. *Phân bổ chi phí chung* ghi một phân bổ hệ số cho từng chứng từ chưa phân bổ (không sửa sổ chi phí); nên xem trước và lọc theo khoảng ngày. Rollback V069 từ chối khi đã có phân bổ theo dòng; đã thử trên dev: từ chối → bỏ → xuống → lên (1 migration) → chạy lại (0 migration).
- **Nhóm E – V074 (E18–E22)**:
  - *Kiểm kê định kỳ (E18)*: chọn ở Thiết lập kế toán → Phương pháp kế toán. Khi kết chuyển: dở dang đầu kỳ (154x) và 621–627 → 631 cùng dự án, giá vốn lấy từ 631, phần còn lại 631 → tài khoản 154 chính (bước `WIPEND`; số dư cuối kỳ không còn tách 1541…1548). Hàng tồn kho vật tư (152/153) **vẫn theo kê khai thường xuyên** – kiểm kê định kỳ cho kho vật tư (611) chưa làm. Cần kế toán trưởng xác nhận trước khi dùng.
  - *Khấu hao (E19)*: số dư giảm dần có điều chỉnh theo hệ số TT45/2013 (1,5 / 2,0 / 2,5) – mỗi năm sử dụng lấy max(giá trị còn lại × tỷ lệ, giá trị còn lại ÷ số năm còn lại), chia đều 12 tháng; theo sản lượng = giờ máy (nhật trình) ÷ tổng sản lượng. Không đổi phương pháp sau khi đã trích. Cần kế toán trưởng xác nhận đăng ký phương pháp với cơ quan thuế.
  - *Năm tài chính (E20)*: tháng bắt đầu năm tài chính dùng cho ngày bắt đầu mặc định của kết chuyển, kết chuyển lợi nhuận sang lũy kế, cột số đầu năm của B01, kỳ tờ khai TNDN. Chỉ đổi khi chưa kết chuyển hoặc ngay sau kết chuyển cuối năm. Năm chuyển đổi (năm tài chính dài / ngắn hơn 12 tháng khi đổi) **chưa hỗ trợ** – kế toán lập tay.
  - *Giá vốn theo khối lượng nghiệm thu (E21)*: tùy chọn gợi ý; tỷ lệ = ngân sách chi phí hiện hành ÷ giá trị hợp đồng của dự án (chưa dùng EAC dự báo). Kế toán vẫn sửa số từng dự án.
  - *Chuyển lỗ TNDN (E22 – cần kế toán trưởng xác nhận)*: chỉ **gợi ý** C3a trong cảnh báo, kế toán trưởng xác nhận rồi nhập tay; chỉ dựa trên 03/TNDN đã chốt trong hệ thống (lỗ trước khi dùng hệ thống cần nhập tay). Ưu đãi thuế (thuế suất ưu đãi, miễn giảm theo dự án) vẫn nhập tay ở X1 / X3.
- **Tách 154 theo khoản mục (E17 – cần kế toán trưởng xác nhận)**: hệ thống tài khoản mặc định có thêm 1541 (NVL trực tiếp), 1542 (nhân công), 1543 (máy thi công), 1544 (thầu phụ), 1548 (sản xuất chung / khác), tất cả theo dõi theo dự án; các vai trò `WIP_MATERIAL / WIP_LABOR / WIP_MACHINE / WIP_SUBCONTRACT / WIP_OTHER` mặc định vào các tài khoản này. TT99 không quy định tài khoản cấp 2 của 154 – đây là **đề xuất**, kế toán trưởng đổi tên / số hoặc gán lại vai trò. Chỉ áp dụng cho công ty **nạp hệ thống tài khoản lần đầu**: công ty đã dùng 154 (có bút toán hoặc vai trò) giữ nguyên, không bị tách tự động. Kết chuyển cuối kỳ đưa 621 → tài khoản của `WIP_MATERIAL`, 622 → `WIP_LABOR`, 623 → `WIP_MACHINE`, 627 → `WIP_OTHER` khi vai trò đó gán vào một tài khoản 154x; giá vốn được trừ dần trên tất cả tài khoản dở dang của dự án theo tỷ lệ số dư.

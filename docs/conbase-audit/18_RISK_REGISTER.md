# 18 – Sổ đăng ký rủi ro còn lại sau Đợt 1

Rủi ro dưới đây là phần **chưa xử lý** sau Đợt 1, ghi nguyên văn từ changelog của từng nhóm sửa, cộng thêm rủi ro phát sinh khi gộp (mục cuối).
Không mục nào trong đây được đánh dấu đã xong. Đợt tiếp theo nhận mục theo mức ưu tiên ở `00_DISCOVERY_REPORT.md`.

## D1-01 – Vòng đời dự án (H-01 / BUG-01, M-09 / Q1 / BUG-04)
Nguồn: `changelog/D1-01.md`

- Dự án đã ở trạng thái CANCELLED trước bản sửa mà còn yêu cầu kích hoạt PENDING: không tự dọn; khi duyệt sẽ bị chặn INVALID_STATUS – người trình có thể tự hủy yêu cầu.
- Q1 phần "cho phép trình/duyệt nghiệm thu ở ON_HOLD" thuộc Acceptance.cs (agent khác).
- Sự cố (ops.Incident) chưa đưa vào điều kiện chặn (Q1 không yêu cầu). Kiểm tra chứng từ mở chạy trước UPDATE, không khóa bảng chứng từ – chứng từ tạo đồng thời đúng lúc đóng dự án vẫn có thể lọt (các thao tác chứng từ đều yêu cầu dự án mở nên rủi ro thấp).
- Front-end chưa hiển thị riêng mã PROJECT_HAS_OPEN_ITEMS (dùng thông báo lỗi chung từ server).

## D1-02 – Nghiệm thu: chốt chặn trạng thái dự án, BOQ nội bộ, khối lượng hiện trường
Nguồn: `changelog/D1-02.md`

- Hạng mục chưa có báo cáo khối lượng hiện trường nào không bị giới hạn (chủ ý, để không chặn dự án không nhập khối lượng tiến độ). Nếu muốn bắt buộc theo dõi
  hiện trường trước khi nghiệm thu cần thêm một lựa chọn chính sách (vd. REQUIRE_SITE) – chưa làm.
- So khớp hiện trường theo đúng `BoqItemId`. Hợp đồng lập trên BOQ khác với BOQ báo cáo tiến độ (vd. BOQ nội bộ có `ContractItemId`) sẽ không được đối chiếu.
- Giao diện web chưa có ô nhập lý do vượt / màn hình chính sách – API đã sẵn (`overSiteReason`, `/api/acceptances/site-policy/{projectId}`).
- Cập nhật chính sách qua endpoint mới làm đổi RowVersion của `fin.ProjectCostPolicy`; form chính sách chi phí đang mở sẽ nhận CONCURRENCY_CONFLICT và phải tải lại.
- Biên bản đang chờ duyệt có thể bị từ chối duyệt (PROJECT_NOT_ACTIVE) nếu dự án bị đóng/hủy giữa chừng – người duyệt từ chối/trả lại để kết thúc.

## D1-03 – Tiến độ thi công (WBS) và chi phí thiết bị
Nguồn: `changelog/D1-03.md`

- Lệnh điều động lập từ bản này có đơn giá sẽ tự tính chi phí; người dùng còn nhập tay RENTAL cho cùng máy sẽ bị tính trùng (gợi ý trên form đã đổi để
  nói rõ). Chưa có cảnh báo tự động FUEL/RENTAL trùng (E/D2).
- Chưa có tác vụ nền tự chốt đơn giá cuối tháng hay tự bắt đầu kế hoạch điều động: người dùng bấm "Ghi chi phí đến nay"/"Bắt đầu" (hoặc thu hồi).
- Dòng chi phí đơn giá ngày đã đảo vẫn được coi là "đã tính" cho khoảng ngày đó (không tự tính lại).
- Thu hồi máy của dự án đã quyết toán toàn bộ sẽ bị chặn `WBS_SETTLED` nếu còn ngày chưa tính đơn giá – cần mở lại quyết toán.
- `AddCostAsync` vẫn cho ghi chi phí vào dự án COMPLETED/CLOSED (chưa quyết toán) như trước; chi phí nhân công (LABOR) chưa vào chặn quyết toán.
- Ngừng một hạng mục đã có tiến độ làm hạng mục đó ra khỏi trọng số (tiến độ dự án có thể tăng/giảm) – đúng quyết định M-10 nhưng cần thông báo người dùng.

## D1-04 – Kiểm soát chi phí: EAC, ngân sách từ dự toán, chặn vượt ngân sách
Nguồn: `changelog/D1-04.md`

- Nhóm vật tư gộp theo (dự án, vật tư): vật tư xuất từ tồn kho không mua bằng PO của dự án vẫn giải tỏa PO đang mở cùng vật tư (EAC có thể thấp hơn
  thực tế); không thể nối chính xác phiếu xuất ↔ PO vì kho tính giá bình quân. Vật tư đã nhận nhưng chưa xuất vẫn là cam kết còn mở (đúng với kho công trường).
- PO đóng thiếu/giảm giá/trả hàng không điều chỉnh cam kết (D B-03, ngoài phạm vi) → cam kết còn mở vẫn cao. **Cập nhật khi gộp:** đã xử lý bởi D1-05 (quyết toán đơn hàng) + sửa EAC khi gộp.
- Hóa đơn NCC không PO / phiếu chi phí không giải tỏa cam kết nào (không có liên kết nguồn); nếu thực tế dùng để ghi chi phí của HĐ/PO thì EAC cao.
- Chọn dòng chi phí chung là thao tác tự nguyện; kiểm tra "≥ chi phí trực tiếp" không chặn được việc chọn nhầm dòng lợi nhuận/VAT.
- Làm tròn khi gộp ngân sách từ dự toán vẫn dùng mặc định (ToEven) như trước.
- Màn hình/API nào gọi `from-estimate` ngoài web hiện có sẽ nhận lỗi `ESTIMATE_ELEMENT_COST_CODE_MISSING` với dự toán có phân tích đơn giá cho tới khi gửi ánh xạ (theo yêu cầu CBS).

## D1-05 – Toàn vẹn chi phí mua hàng (H-06, M-02, M-03, M-06)
Nguồn: `changelog/D1-05.md`

- H-06 chặn ở cấp chứng từ, không theo vật tư (dòng hóa đơn không có MaterialId). Người dùng vẫn có thể đánh dấu sai "Chi phí trực tiếp"; thứ tự
  "hóa đơn chi phí trực tiếp trước, phiếu nhập thủ công sau" chỉ bị phát hiện ở hóa đơn kế tiếp của dự án. Phiếu nhập vào **kho công ty** (không dự án)
  không kích hoạt chốt chặn (tránh chặn mọi dự án). Nhánh **nghiệm thu HĐ cung cấp (SUPPLY) + nhập kho thủ công** (Acceptance.cs) chưa xử lý – ngoài phạm vi tệp.
- Dòng PO_SETTLEMENT không kế thừa phân bổ WBS (fin.CostAllocation) của đơn hàng: hàm `fin.fn_ProjectCostAllocated` (V069, phạm vi D1-04) chỉ kế thừa
  CONTRACT cho ACCEPTANCE/VARIATION/SETTLEMENT; đề nghị bổ sung PO_SETTLEMENT → PO khi gộp. CBS giữ theo dòng PO.
- Chênh lệch giá được ghi INCURRED toàn bộ khi quyết toán, kể cả phần hàng còn tồn kho (giá trị tồn kho vẫn theo giá PO). Đơn ngoại tệ: chênh lệch
  tính theo nguyên tệ, quy đổi theo tỷ giá ngày quyết toán (chênh lệch tỷ giá với ngày nhập không tách riêng).
- Hàng giao thẳng (ghép dòng hóa đơn vượt SL nhận) được tính vào giá trị chấp nhận để chi tiền nhưng vẫn **chưa** ghi INCURRED ở đâu (lỗ hổng có sẵn, ngoài phạm vi).
- Giao diện chọn phiếu nhập dùng danh sách chứng từ kho (cần quyền xem kho); người không có quyền vẫn thấy số phiếu trong thông báo lỗi nhưng không chọn được.
- E2E web (Playwright) có kịch bản lên kế hoạch chi cho hóa đơn ghi trước khi nhận hàng sẽ bị `PAYMENT_EXCEEDS_RECEIVED` – chưa chạy E2E.

## D1-06 – Kho: khóa hàng không đạt QC, giá hoàn trả công trường, đóng băng kiểm kê, kiểm tra serial dưới khóa kho
Nguồn: `changelog/D1-06.md`

- Dữ liệu cũ: các dòng nhập đã FAILED trước V105 **không** được khóa tự động (không biết tồn còn lại là hàng đạt hay không). Đề xuất rà soát bằng
  truy vấn dòng `QcStatus = 'FAILED'` còn tồn và xử lý tay (chuyển kho cách ly/trả NCC).
- Hàng đã xuất/chuyển trước khi có kết quả FAIL không bị truy hồi (chỉ khóa phần còn ở kho nhập). PENDING vẫn xuất được (chưa có cờ "bắt buộc QC");
  nếu nghiệp vụ muốn chặn PENDING cần thêm cấu hình theo vật tư/kho (đợt sau).
- Hàng trong kho cách ly không có đường "giải phóng" sau tái kiểm định (theo Q3: chỉ trả NCC / hủy / cách ly).
- Hoàn trả: bình quân theo vật tư (không theo lô, không theo dòng xuất gốc); hoàn trả nhiều hơn số đã xuất vẫn được phép (dùng giá bình quân xuất).
- Kiểm kê: vật tư mới phát sinh trong kho khi phiếu kiểm kê chờ duyệt mà chưa có trong phiếu sẽ không được kiểm (như vật tư ngoài phạm vi đếm).
- Giao diện chưa hiển thị cột "SL khóa QC" ở danh sách tồn (API đã trả `qcHoldQuantity`).

## D1-07 – Dự toán / BOQ: nhập Excel, phiên bản dự toán, nhãn xuất, xung đột khi lập
Nguồn: `changelog/D1-07.md`

- Phạm vi phiên bản dựa vào BoqNo: biến thể BOQ trong hồ sơ dự toán có BoqNo riêng là phạm vi riêng (chủ ý). Nếu nghiệp vụ muốn gộp theo dự án/hồ sơ thì cần quyết định thêm.
- Dự toán phiên bản cũ đang chờ duyệt khi bản mới hơn đã duyệt sẽ không duyệt được (`ESTIMATE_VERSION_OUTDATED`) – người duyệt phải từ chối/trả lại.
- Ngân sách đã lập từ dự toán nay SUPERSEDED vẫn giữ liên kết (không tự cập nhật) – thuộc phạm vi ngân sách (D1-04).
- Khóa `UPDLOCK` cho BOQ không được thêm (tránh deadlock với luồng sửa BOQ); xung đột được phát hiện và trả 409 thay vì ngăn trước.

## D1-08 – Phân tích đơn giá, thư viện định mức/giá, tổng hợp kinh phí, hộp thoại lập dự toán
Nguồn: `changelog/D1-08.md`

1. API `/api/estimates` vẫn chấp nhận đường tương thích không có mẫu (tỷ lệ do client gửi; thiếu trường thì JSON cho 0). UI đã bắt buộc chọn mẫu.
2. B11 dựa vào quy ước mã khoản C/TL/GTGT của khung mẫu; mẫu đặt mã khác thì EstimateDto vẫn hiện 0 (bảng tổng hợp kinh phí vẫn đúng).
3. Bộ định mức: chưa kiểm tra EffectiveFrom/To của bộ định mức theo ngày lập giá (chỉ kiểm tra trạng thái).
4. Dữ liệu cũ: dòng đã phân tích bằng định mức "100m3" mà không quy đổi sẽ bị chặn khi lưu lại (phải sửa hao phí hoặc ghi lý do) – đúng ý đồ nhưng cần thông báo người dùng.
   Bộ giá đã áp dụng nhưng hết kỳ/lưu trữ: tính lại giá sẽ báo thiếu giá (giữ giá cũ) thay vì lấy giá bộ hết hiệu lực.
5. Định mức doanh nghiệp đang để DRAFT mà người dùng đã quen dùng nay phải phát hành trước (bộ doanh nghiệp đã phát hành vẫn sửa được).
6. `tenderintel/TenderIntelTabs.tsx:529` (5/3/6/8 %) ngoài phạm vi D1-08 – chưa sửa.

## D1-09 – Phiếu thu/chi khác, chống gửi trùng chứng từ tài chính, chi phí dự án của phiếu chi, chi phí nhân công
Nguồn: `changelog/D1-09.md`

1. **Bút toán GL của LOAN_INTEREST**: `GlRepository.OutRole` (ngoài phạm vi) chưa ánh xạ loại mới nên phiếu trả lãi vay tự hạch toán vào vai trò
   OTHER_EXPENSE (811). Đúng ra là chi phí tài chính / lãi vay (635 – vai trò `INTEREST_EXPENSE` hiện chỉ dùng khi khóa sổ). Cần agent/đợt GL thêm
   `WHEN N'LOAN_INTEREST' THEN …` sau khi quyết định có bắt buộc khai báo tài khoản 635 hay không. (Trước đây lãi vay đi qua LOAN_REPAY → 341, còn sai hơn.)
2. **Dữ liệu cũ**: phiếu LOAN_REPAY/TAX đã phân bổ dự án trước bản này vẫn nằm trong chi phí dự án; người dùng cần mở phiếu và bỏ phân bổ (đã cho phép).
   Phiếu LOAN_REPAY cũ thực chất là lãi vay không tự đổi sang LOAN_INTEREST (không đoán được) – cần rà soát thủ công.
3. **Chống trùng nhân công là heuristic theo dự án × kỳ** (không có nhân viên theo dự án ở cả hai nguồn). Lương trả muộn hơn 1 tháng không bị phát hiện;
   ngược lại có thể báo trùng giả (khi đó người dùng xác nhận). Phiếu lương phân bổ theo cách MANUAL/PERCENT/CONTRACT_VALUE dùng ngày chứng từ.
4. **Phân bổ phiếu chi ngoại tệ**: dòng phân bổ vẫn yêu cầu số nguyên và so với số tiền nguyên tệ của phiếu, trong khi sổ chi phí dự án tính bằng
   VND – phân bổ một phiếu chi USD sẽ ghi số USD vào sổ VND (lỗi có từ trước, nay dễ gặp hơn vì phiếu USD có số lẻ). Đề xuất: quy đổi theo tỷ giá hoặc chặn
   phân bổ phiếu ngoại tệ (cần quyết định nghiệp vụ).
5. **Khóa idempotency không hết hạn**: bảng tăng theo số chứng từ tạo có khóa (một dòng nhỏ mỗi chứng từ). Chưa có job dọn; có index `CreatedAt` để dọn sau.
6. `PaymentOrder`: nếu khóa được gửi kèm `bankAccountId` khác lần đầu → 409 IDEMPOTENCY_KEY_REUSED (đúng thiết kế); form mở lại luôn lấy khóa mới.

## D1-10 – Quản trị / nhật ký kiểm toán, đánh số chứng từ, đồng bộ CRM ↔ gói thầu, Outbox
Nguồn: `changelog/D1-10.md`

- Dòng nhật ký cũ (trước V108) của thực thể con trong dự án có ProjectId NULL → được coi là cấp công ty: người có phạm vi COMPANY vẫn thấy (đúng), người chỉ có phạm vi PROJECT/ASSIGNED không thấy các dòng cũ này (an toàn hơn, nhưng thiếu lịch sử cũ). Dòng cũ có CompanyId NULL chỉ phạm vi TENANT thấy.
- Dòng mới chỉ có ProjectId khi dữ liệu trước/sau chứa `ProjectId` cấp trên cùng; DTO không có trường này sẽ là cấp công ty.
- Danh sách thực thể cấp tenant là danh sách tĩnh (`AuditScope.TenantLevelEntities`); bảng quản trị mới cần thêm vào.
- Tenant đang chạy: DIRECTOR vẫn giữ `core.audit.view` (đã bị giới hạn theo phạm vi gán). Nếu muốn thu hồi hàng loạt, quản trị tenant làm qua màn hình vai trò.
- Rule M-19 kiểm theo danh sách gói thầu đọc trước giao dịch (không khóa); một gói thầu vừa chuyển trạng thái đồng thời có thể lọt (rất hiếm).

## Rủi ro phát sinh khi gộp 10 nhánh

- **Đã xử lý khi gộp – EAC × quyết toán đơn hàng**: dòng `PO_SETTLEMENT` trước đây nằm ngoài nhóm cam kết của dòng đơn hàng nên EAC bị trừ hai lần; đã sửa và có test (xem 19). Giữ lại ở đây để truy vết.
- **PO_SETTLEMENT chưa phân bổ WBS**: dòng điều chỉnh chỉ ở cấp dự án/CBS; hàm `fn_ProjectCostAllocated` chưa tính nó vào ô WBS. Báo cáo theo WBS có thể lệch so với tổng dự án đúng bằng phần điều chỉnh.
- **V106 sửa dữ liệu dự toán đã có** (đánh lại VersionNo, chuyển APPROVED cũ thành SUPERSEDED). Trước khi chạy trên CSDL thật phải chạy `database/checks/V106__estimate_versions.preview.sql` và cho người phụ trách dự toán xác nhận danh sách.
- **Số migration đã đánh lại** (V102–V108) khi gộp. Các CSDL đã từng chạy bản nhánh của agent (chỉ CSDL test tạm) không dùng lại được; CSDL thật chưa chạy bản nào trong số này.

## Đợt 2 – rủi ro còn lại

Chi tiết theo nhóm ở `changelog/W2-01…W2-08.md` (mục "Rủi ro còn lại"). Các rủi ro cần quyết định nghiệp vụ đã chuyển thành quyết định ở `docs/conbase-architecture-governance/06-decisions/`:
- Đã duyệt 21/12/2026, chờ triển khai (Đợt 2b): đóng dự án khi máy còn điều động (BAD-018), NCR gắn WBS (BAD-019), điều động có WBS (BAD-020), hàng giao thẳng ghi chi phí khi xác nhận nhận hàng (BAD-021), chênh lệch giá của hàng còn tồn (BAD-022), thông báo giữ chỗ thiếu (BAD-023), cơ sở định giá đối chiếu nghiệm thu (BAD-025).
- Lỗi không cần quyết định, đưa vào Đợt 2b: đối chiếu 3 chiều bỏ sót hàng giao thẳng (AQ-04-01).
- Đang chờ chủ sản phẩm chốt: BAD-P10…P35 (rà soát nguồn dữ liệu và quy trình), trong đó mức High: kiểm ngân sách chỉ xét cam kết (P10), trùng chi phí HĐ cung cấp / thuê máy (P11), bút toán nghiệm thu / HĐ thiếu mã chi phí và WBS (P12), PO trực tiếp không cần đề nghị (P23), phiếu kho không người thứ hai (P24), khóa quyết toán WBS không chặn phiếu chi / khấu hao (P26), tạm ứng HĐ không duyệt (P27), NCR đóng không khắc phục (P29), phạm vi chi nhánh khi trình duyệt (P33).

## D4-02 – dự toán 100.000 dòng: rủi ro còn lại (21/12/2026)

| Mã | Rủi ro | Mức | Xử lý đề xuất | Trạng thái |
|---|---|---|---|---|
| R-D402-1 | Một số API dự toán trả JSON rất lớn ở 100k dòng (chi tiết BOQ / phiên bản mới / khóa ~46 MB, so sánh ~50 MB, xem trước định giá ~27 MB, báo cáo ~29 MB) | High | Bật nén gzip/brotli (IIS Dynamic Compression) – **thay đổi cấu hình máy chủ, cần duyệt**; sau đó phân trang các API này | Mở |
| R-D402-2 | Yêu cầu dài nhất ~18 s (tạo dự toán), ~12 s (phiên bản mới, xuất FULL) trên máy thử 4 CPU | Medium | Kiểm tra thời gian chờ của proxy / IIS ≥ 120 s | Mở |
| R-D402-3 | `Database:CommandTimeoutSeconds` trước đây không được áp dụng | Medium | Đã nối vào Dapper (mặc định giữ 30 s); máy chủ chậm có thể tăng giá trị trong cấu hình | Đã sửa (mặc định không đổi) |
| R-D402-4 | Tạo dự toán giữ khóa bảng (leo thang khóa) trên EstimateLine / EstimateResource ~15 s | Medium | Cân nhắc bật `READ_COMMITTED_SNAPSHOT` – **thay đổi cấu hình CSDL, cần đánh giá và duyệt, không tự bật** | Mở |
| R-D402-5 | Đọc màn hình duyệt tính lại dấu vân tay mỗi lần (~2–3 s ở 100k) | Low | Lưu đệm theo ContentRevision | Mở |
| R-D402-6 | Nhập Excel vẫn giới hạn 5.000 dòng mỗi lần | Low | Giữ (nhập nhiều lần) hoặc nâng giới hạn có kiểm thử | Mở |
| R-D402-7 | Cấu hình máy chủ khuyến nghị cho dự toán 100k: SQL Server ≥ 4 vCPU, 16 GB RAM, tempdb trên SSD; máy API còn trống 2–4 GB RAM | – | Ghi vào hướng dẫn cài đặt | Mở |

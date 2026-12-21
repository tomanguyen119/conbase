# Quyết định đang chờ (Pending Decisions)

> **21/12/2026: chủ sản phẩm đồng ý toàn bộ đề xuất BAD-P01…P09** → chuyển thành BAD-018…BAD-025 (xem `decision-log.md`); D2-1…D2-5 được xác nhận. Phần đầu giữ làm căn cứ phân tích; các mục còn chờ ở "Đợt câu hỏi 2" cuối tệp.

Các câu hỏi nảy sinh trong Đợt 1–2 mà nhóm triển khai **không tự quyết** vì làm thay đổi nghiệp vụ. Mỗi mục có phương án đề xuất của Agent 11; chỉ triển khai sau khi chủ sản phẩm chốt.
Nguồn câu hỏi: `../05-agent-questions/`.

---

## BAD-P01 – Đóng dự án khi thiết bị còn đang điều động
- **Câu hỏi:** AQ-07-01 (W2-02). **Phân hệ:** Dự án, Thiết bị, Chi phí.
- **Vấn đề:** Dự án CLOSED không mở lại được. Nếu máy còn IN_USE ở dự án đó thì khi thu hồi, đơn giá ngày vẫn tính vào dự án đã đóng (hiện cho phép để máy không kẹt) – tức là phát sinh chi phí sau khi đóng.
- **Thực tế ngành:** máy phải được thu hồi / điều chuyển trước khi bàn giao công trường; đóng sổ dự án là bước cuối, sau khi mọi nguồn lực rời công trường.

| Tiêu chí | A. Thêm "thiết bị đang điều động" vào danh sách mục mở chặn Hoàn thành / Đóng (mở rộng Q1) | B. Cho đóng, khi thu hồi không tính đơn giá ngày |
|---|---|---|
| Đúng nghiệp vụ | Cao | Thấp (mất chi phí thật) |
| Toàn vẹn chi phí | Giữ đủ | Thiếu chi phí máy |
| Độ phức tạp | Thấp (dùng cơ chế PROJECT_HAS_OPEN_ITEMS có sẵn) | Thấp |
| Rủi ro | Người dùng phải thu hồi máy trước | Lãi lỗ dự án sai |

- **Đề xuất:** A. **Phân loại:** Core. **Kiểm thử:** dự án có máy IN_USE → chuyển COMPLETED / CLOSED trả `PROJECT_HAS_OPEN_ITEMS` kèm danh sách máy; thu hồi xong → cho chuyển.

## BAD-P02 – NCR gắn WBS
- **Câu hỏi:** AQ-05-01 (W2-05). **Phân hệ:** Chất lượng, Nghiệm thu.
- **Vấn đề:** `ops.NonConformance` không có WBS; NCR không gắn phiếu kiểm tra thì không chặn / cảnh báo nghiệm thu nào.
- **Đề xuất:** thêm `WbsItemId` (tùy chọn, mặc định lấy từ phiếu kiểm tra nếu có) cho NCR; NCR mở có WBS được tính trong quy tắc chất lượng → nghiệm thu. Migration mới + rollback. **Phân loại:** Core (liên kết dữ liệu).

## BAD-P03 – Điều động thiết bị có WBS
- **Câu hỏi:** AQ-07-02 (W2-01). **Phân hệ:** Thiết bị, Chi phí.
- **Vấn đề:** đơn giá ngày và chi phí bảo dưỡng ghi "chưa phân bổ" WBS, phải phân bổ tay.
- **Đề xuất:** thêm WBS tùy chọn cho điều động; chi phí tự sinh (đơn giá ngày, bảo dưỡng) lấy WBS của điều động; để trống thì như hiện nay. **Phân loại:** Configurable (theo dự án có bắt buộc hay không).

## BAD-P04 – Thời điểm ghi chi phí thực hiện của hàng giao thẳng công trường
- **Câu hỏi:** AQ-06-01 (W2-03). **Phân hệ:** Mua sắm, Kho, Chi phí.
- **Vấn đề:** hàng giao thẳng chỉ vào INCURRED khi quyết toán đơn → chi phí thực hiện thấp hơn thực tế trong thời gian chờ quyết toán.
- **Thực tế ngành:** hàng giao thẳng được sử dụng ngay → chi phí phát sinh khi công trường xác nhận nhận hàng.
- **Đề xuất:** ghi INCURRED khi xác nhận nhận hàng giao thẳng (theo đơn giá PO), quyết toán chỉ ghi chênh lệch; kho phải chặn phiếu nhập trùng cho dòng đã ghi giao thẳng. **Phân loại:** Core.

## BAD-P05 – Chênh lệch giá khi hàng còn tồn kho
- **Câu hỏi:** AQ-06-02 (W2-03). **Phân hệ:** Mua sắm, Kho, Chi phí, Kế toán.
- **Vấn đề:** chênh lệch giá hóa đơn so với PO ghi toàn bộ vào INCURRED dù hàng còn trong kho (vi phạm nguyên tắc "nhập kho ≠ đã sử dụng").
- **Đề xuất:** phần chênh lệch của lượng còn tồn điều chỉnh giá trị tồn kho; chỉ phần của lượng đã xuất vào INCURRED. Cần thiết kế với phân hệ kho (phương pháp tính giá xuất). **Phân loại:** Core.

## BAD-P06 – Giữ chỗ tồn kho một phần
- **Câu hỏi:** AQ-07-03 (W2-04). **Đề xuất:** không tự bổ sung giữ chỗ khi hàng về (tránh tranh chấp tồn giữa các đề nghị); hiển thị phần thiếu và thông báo cho người lập khi có hàng nhập vào kho cấp. **Phân loại:** Configurable (sau này có thể bật tự bổ sung theo thứ tự đề nghị).

## BAD-P07 – Lãi vay đã ghi 811 trước bản sửa
- **Câu hỏi:** AQ-06-03 (W2-07). **Đề xuất:** không sửa bút toán đã ghi; cung cấp báo cáo rà soát (`database/checks/W2_loan_tax_allocations_review.sql`) để kế toán điều chỉnh thủ công. **Phân loại:** Core (không hồi tố chứng từ đã ghi sổ).

## BAD-P08 – Cơ sở định giá khi đối chiếu tiến độ – nghiệm thu
- **Câu hỏi:** AQ-05-02 (W2-05). **Vấn đề:** dự án có cả BOQ hợp đồng và BOQ thi công gắn cùng WBS → giá trị BOQ của WBS bị cộng hai lần trong báo cáo đối chiếu.
- **Đề xuất:** đối chiếu nghiệm thu với CĐT định giá theo BOQ của **hợp đồng doanh thu** (REVENUE); BOQ thi công chỉ dùng cho ngân sách / chi phí. **Phân loại:** Core (phân biệt "giá trị hợp đồng ≠ giá trị thi công").

## BAD-P09 – Xác nhận các quyết định mặc định D2-1…D2-5
- BAD-007…BAD-011 đã triển khai theo mặc định an toàn; cần chủ sản phẩm xác nhận hoặc yêu cầu đổi.

---

# Đợt câu hỏi 2 – từ rà soát nguồn dữ liệu (21/12/2026)

Nguồn: `../04-data-governance/concept-separation-findings.md` (F-01…F-14) và `wbs-cbs-mapping.md` (G-2…G-5). Phát hiện bằng đọc mã; mỗi mục khi triển khai phải có test tái hiện FAIL trước khi sửa.

| ID | Phát hiện | Mức | Đề xuất của Agent 11 | Phân loại | Cần chủ sản phẩm chốt? |
|---|---|---|---|---|---|
| BAD-P10 (F-01) | Kiểm vượt ngân sách (BLOCK) chỉ xét cam kết; chi phí không qua cam kết (đề nghị chi, hóa đơn NCC trực tiếp, nhân công, thiết bị, phiếu chi, khấu hao, xuất kho) không bị kiểm; "ngân sách còn lại" bỏ qua chúng | High | Kiểm theo **max(cam kết, thực hiện)** của từng dòng ngân sách (WBS×mã chi phí) cho mọi nguồn ghi sổ; nguồn tự sinh (khấu hao, đơn giá ngày) chỉ cảnh báo, không chặn | Configurable (BLOCK / WARN theo dự án đã có) | Có |
| BAD-P11 (F-02) | Trùng chi phí: nghiệm thu HĐ cung cấp (SUPPLY) ghi thực hiện + nhập / xuất kho cùng hàng ghi lần nữa; đơn giá ngày thiết bị trùng nghiệm thu HĐ thuê | High | HĐ SUPPLY: hàng **có nhập kho** thì chi phí đi theo xuất kho, nghiệm thu HĐ chỉ ghi công nợ (không ghi chi phí); hàng không qua kho thì nghiệm thu ghi chi phí. Máy có HĐ thuê: đơn giá ngày là nguồn chi phí, nghiệm thu HĐ thuê chỉ ghi công nợ | Core | Có |
| BAD-P12 (F-03, G-2) | Bút toán nghiệm thu không mang mã chi phí dù dòng BOQ có; HĐ / VO / quyết toán HĐ không mang WBS, mã chi phí | High | Lỗi dữ liệu: bút toán kế thừa mã chi phí của dòng BOQ / dòng HĐ và phân bổ WBS của HĐ | Core | Không (sửa lỗi) |
| BAD-P13 (F-04, F-05) | `prj.Project.ContractValue`, `BudgetAmount` là bản sao lệch nguồn | Medium | Giá trị HĐ dự án = tổng HĐ doanh thu đã ký + VO đã duyệt (tính khi đọc); `BudgetAmount` chỉ là ngân sách sơ bộ trước khi có ngân sách duyệt, mọi báo cáo dùng ngân sách duyệt khi có | Core | Có |
| BAD-P14 (F-06, F-12) | Nhãn "Phát sinh" dùng cho cả chi phí thực hiện và VO; "SETTLED / SETTLEMENT" trùng tên nhiều nghĩa | Medium / Low | Đổi nhãn: "Chi phí thực hiện" (INCURRED), "Đã chi" (SETTLED), "Phát sinh HĐ" (VO), "Quyết toán" chỉ cho quyết toán HĐ / chi phí; không đổi mã trong CSDL | Core (thuật ngữ) | Không |
| BAD-P15 (F-07) | Xuất kho công ty thẳng cho dự án ghi toàn bộ chi phí, không có trạng thái "đã ở công trường, chưa dùng" | Medium | Giữ nguyên với kho công ty (xuất = tiêu dùng); dự án cần theo dõi tồn công trường thì dùng kho công trường (SITE) – hướng dẫn và cảnh báo khi xuất kho công ty cho dự án có kho công trường | Configurable | Có |
| BAD-P16 (F-08) | Phiếu chi phân bổ dự án có thể gồm VAT trong chi phí | Medium | Thêm tách thuế GTGT cho phiếu chi phân bổ dự án (tùy chọn); chi phí dự án ghi giá chưa thuế khi có hóa đơn GTGT được khấu trừ | Core | Có (ảnh hưởng kế toán) |
| BAD-P17 (F-09) | Khiếu nại / claim được chấp thuận không vào giá trị HĐ, không liên kết VO | Medium | Claim được chấp thuận tạo VO (qua duyệt) thay vì sửa trực tiếp giá trị HĐ | Core | Có |
| BAD-P18 (F-10) | Kiểm KL hiện trường khi nghiệm thu bỏ qua hạng mục chưa có báo cáo tiến độ và dòng trọn gói | Medium | Hạng mục chưa có KL hiện trường xác nhận = 0 → áp đúng chính sách Q2; dòng trọn gói kiểm theo % hoàn thành giai đoạn | Core (theo Q2) | Không (hệ quả của Q2) |
| BAD-P19 (F-11) | Đóng dự án không xét công việc 100% chưa nghiệm thu | Low | Thêm vào danh sách mục mở (cảnh báo, không chặn) | Core | Không |
| BAD-P20 (F-13) | Loại chứng từ `ESTIMATE_ADJUSTMENT` có nhưng không có xử lý | Low | Gỡ khỏi danh sách loại chứng từ cấu hình được cho tới khi có luồng điều chỉnh dự toán | Core | Không |
| BAD-P21 (F-14) | Giá trị VO được duyệt luôn bằng giá trị đề nghị | Low | Người duyệt nhập giá trị duyệt (≤ hoặc ≠ đề nghị, có lý do); ghi sổ theo giá trị duyệt | Core | Có |
| BAD-P22 (G-3…G-5) | PO không mang WBS; chi phí thiết bị tự sinh không có WBS / mã chi phí; hóa đơn NCC trực tiếp không có mã chi phí | Medium | PO kế thừa WBS qua liên kết BOQ (đã có); thiết bị theo BAD-020; hóa đơn NCC trực tiếp thêm mã chi phí tùy chọn | Core | Không (bổ sung liên kết) |

---

# Đợt câu hỏi 3 – từ rà soát quy trình (21/12/2026)

> **21/12/2026:** chủ sản phẩm đồng ý sửa lỗi BAD-P12, P26, P33 (→ BAD-027…029) và duyệt thiết kế Đợt 6 gồm P28, P30, P31 (→ BAD-030, phương án A). Các mục khác của đợt 2–3 (P10, P11, P13…P25, P27, P29, P32, P34, P35) **vẫn chờ quyết định**.

Nguồn: `../02-business-process/*.md`, `../03-business-rules/*.md`. Đã đối chiếu lại với mã: khẳng định "không có quy trình duyệt mặc định" là **sai** (có 25 quy trình 1 bước, `Bootstrapper.cs:195-245`) – đã đính chính; khẳng định quyền `pur.request.approve` / `pur.order.approve` không được mã nào kiểm là **đúng** (duyệt đi qua vai trò ở bước `wf`).

| ID | Khoảng trống | Mức | Đề xuất của Agent 11 | Phân loại |
|---|---|---|---|---|
| BAD-P23 | Lập PO trực tiếp không cần đề nghị mua đã duyệt / báo giá (`PurchaseOrders.cs:143-160`) | High | Chính sách theo công ty / dự án: REQUIRE_PR (mặc định cho tenant mới) / ALLOW_DIRECT có lý do; PO trực tiếp vẫn qua quy trình duyệt PO | Configurable |
| BAD-P24 | Phiếu nhập / xuất kho do người lập tự ghi sổ, không người thứ hai; xuất tự do không cần đề nghị cấp | High | Chính sách kho theo công ty: xuất cho dự án bắt buộc theo đề nghị cấp (W2-04) hoặc cho xuất tự do có lý do; tùy chọn bước duyệt `wf` cho phiếu kho trên ngưỡng giá trị | Configurable |
| BAD-P25 | Đề nghị mua không kiểm ngân sách và có thể có giá trị 0 khi thiếu giá | High | Đề nghị mua tính giá trị ước tính (giá gần nhất / bộ giá / dự toán), cảnh báo khi thiếu giá; kiểm ngân sách theo BAD-P10 | Core + Configurable |
| BAD-P26 | Khóa quyết toán chi phí WBS không chặn phiếu chi và khấu hao (`CostAllocation.cs:30-39`) | High | Lỗi: mọi nguồn ghi sổ chịu cùng cổng `WBS_SETTLED` | Core (sửa lỗi) |
| BAD-P27 | Tạm ứng hợp đồng tạo công nợ phải trả trực tiếp, không duyệt | High | Tạm ứng qua quy trình duyệt (loại chứng từ đề nghị tạm ứng đã có cho NCC – dùng lại) trước khi tạo công nợ | Core |
| BAD-P28 | Không có lệnh giao việc / xác nhận KL theo từng thầu phụ (`ops.ProgressEntry.ContractId` có nhưng không dùng) | High | Báo cáo KL hiện trường ghi theo hợp đồng thầu phụ (dùng cột có sẵn); nghiệm thu thầu phụ kiểm theo KL của chính thầu phụ đó (Q2) | Core – Đợt 6 |
| BAD-P29 | NCR đóng thẳng từ OPEN, không hành động khắc phục, không người kiểm thứ hai | High | NCR: OPEN → khắc phục (mô tả + hạn) → chờ kiểm → đóng bởi người khác người lập | Core – cùng đợt với BAD-019 |
| BAD-P30 | Không có kế hoạch chất lượng (ITP), hồ sơ hoàn công, bàn giao | High | Đợt 6 (thiết kế riêng) | – |
| BAD-P31 | Không có duyệt baseline tiến độ, kế hoạch tuần | High | Đợt 6 (baseline qua `wf`, kế hoạch tuần từ công việc) | – |
| BAD-P32 | Giá dự thầu không bắt buộc gắn dự toán đã duyệt | High | Chính sách: giá dự thầu phải tham chiếu dự toán APPROVED (mặc định bật cho tenant mới, cảnh báo cho tenant cũ) | Configurable |
| BAD-P33 | Phạm vi chi nhánh chỉ truyền cho PROJECT_ACTIVATION; 25 loại khác gửi BranchId = null | High | Lỗi: mọi lần trình lấy chi nhánh của dự án / chứng từ | Core (sửa lỗi) |
| BAD-P34 | Quyền `*.approve` khai báo nhưng không dùng | Medium | Không thêm kiểm quyền song song với `wf` (tránh hai nguồn quyết định); đánh dấu "chỉ để gán vai trò mẫu" hoặc gỡ ở Đợt 5 khi làm lại vai trò mẫu | Core |
| BAD-P35 | Business Rule Engine: chỉ AND, không nhóm OR, ít trường điều kiện, không khôi phục phiên bản, không chặn thao tác ngoài luồng duyệt | High | Mở rộng engine `wf` hiện có theo `03-business-rules/business-rule-engine.md` (nhóm AND/OR tương thích ngược, trường điều kiện do từng loại chứng từ khai báo, bảng quy tắc "điều kiện trước", khôi phục = lưu phiên bản cũ thành phiên bản mới, diff trong audit) – Đợt 5 | Configurable |

## Đợt câu hỏi 4 – mặc định do Agent dự toán (Đợt 4, D4-01) tự chọn, cần chủ sản phẩm xác nhận

> **21/12/2026:** chủ sản phẩm giữ nguyên các mặc định P36…P59 (đợt câu hỏi 4–6) theo cột "Đề xuất" → BAD-031.

Đã triển khai theo các mặc định dưới đây (commit gộp Đợt 4). Nếu chủ sản phẩm chọn khác, chỉ đổi mặc định – không cần đổi dữ liệu đã duyệt.

| Mã | Mặc định đã áp dụng | Mức | Đề xuất |
|---|---|---|---|
| BAD-P36 | Biến đầu vào tổng mức đầu tư không bắt buộc để trống = 0; chỉ số giá luôn bắt buộc | Medium | Giữ |
| BAD-P37 | Hao hụt chỉ áp cho vật liệu; để trống = theo định mức, nhập 0 khi định mức có hao hụt phải ghi lý do | Medium | Giữ |
| BAD-P38 | Tính giá ca máy / nhân công chỉ trong bộ giá ENTERPRISE_PLANNED / PROJECT_INTERNAL ở trạng thái nháp, có PeriodFrom | Medium | Giữ (bộ giá nhà nước/thị trường/NCC là giá công bố, không tự tính) |
| BAD-P39 | Giá trị thu hồi, phụ cấp để trống = 0; hệ số nhiên liệu phụ bắt buộc khi máy có định mức nhiên liệu | Low | Giữ |
| BAD-P40 | Thành phần giá tính toán làm tròn 4 chữ số thập phân (không làm tròn đồng) | Low | Giữ; làm tròn đồng ở đơn giá tổng hợp như hiện nay |
| BAD-P41 | Sửa tay giá đã tính được phép nhưng chặn công bố đến khi tính lại; sao chép bộ giá sao chép cả bảng tính | Medium | Giữ |
| BAD-P42 | Chi phí chung đưa vào ngân sách mặc định không gắn WBS (như trước); có tùy chọn gắn WBS hoặc phân bổ theo chi phí trực tiếp | Medium | Giữ |

**Cần xác minh căn cứ:** cách xác định chi phí dự phòng, phương pháp tính giá ca máy và đơn giá nhân công theo văn bản hướng dẫn
hiện hành của Bộ Xây dựng – hệ thống chỉ cung cấp công thức do doanh nghiệp tự khai báo, không cài sẵn hệ số pháp định.

## Đợt câu hỏi 5 – mặc định Đợt 5 (D5-01, cấu hình doanh nghiệp) cần chủ sản phẩm xác nhận

| Mã | Mặc định đã áp dụng | Mức | Đề xuất |
|---|---|---|---|
| BAD-P43 | Quyền cấu hình tên `core.config.manage` (thay `admin.config` trong thiết kế, theo quy ước 3 phần) | Low | Giữ |
| BAD-P44 | Phân hệ lõi không tắt được: quản trị, dự án, đối tác, quy trình duyệt; Vật tư và Tài liệu cũng tính là lõi | Medium | Giữ |
| BAD-P45 | Chia 20 phân hệ, mỗi controller thuộc đúng 1 phân hệ (có test bắt buộc) | Medium | Giữ; rà lại danh sách khi có phân hệ mới |
| BAD-P46 | Nội dung từng gói loại hình (phân hệ đề xuất, vai trò mẫu, danh mục, bộ đếm số chứng từ) | Medium | Chủ sản phẩm duyệt danh sách trong D5-01 §2 |
| BAD-P47 | Quyền của từng vai trò mẫu; không vai trò mẫu nào có quyền duyệt, quản trị người dùng, mở lại kỳ | Medium | Giữ |
| BAD-P48 | Áp gói không tắt phân hệ ngoài gói (chỉ báo INFO) | Low | Giữ |
| BAD-P49 | "Chứng từ đang mở" khi tắt phân hệ = yêu cầu duyệt đang chờ | Low | Giữ |
| BAD-P50 | Trạng thái bật/tắt lưu đệm 30 giây (chạy nhiều máy chủ có thể trễ tối đa 30 giây) | Low | Giữ |
| BAD-P51 | Webhook SePay, đăng ký NCC công khai, tác vụ nền và công cụ trợ lý AI chưa bị chặn khi tắt phân hệ | Medium | Đợt sau: chặn tác vụ nền và công cụ AI theo cùng cài đặt |

## Đợt câu hỏi 6 – mặc định Đợt 7 (D7-01) cần chủ sản phẩm xác nhận

| Mã | Mặc định đã áp dụng | Mức | Đề xuất |
|---|---|---|---|
| BAD-P52 | Vai trò DIRECTOR mặc định có `grp.consolidation.view`; VIEWER không; `grp.intercompany.manage`, `core.customfield.manage` chỉ admin | Medium | Giữ |
| BAD-P53 | Quyền xem hợp nhất chỉ tính ở phạm vi tenant / công ty (không theo dự án) | Low | Giữ |
| BAD-P54 | Tiền: chỉ cộng tài khoản cùng tiền hạch toán; khác tiền hạch toán giữa công ty → từ chối, không quy đổi | Medium | Giữ (tránh số liệu quy đổi không có căn cứ tỷ giá) |
| BAD-P55 | Loại trừ nội bộ chỉ theo đối tác gắn "công ty liên kết"; chưa đối chiếu bút toán hai bên | Medium | Đợt sau: đối chiếu hai bên |
| BAD-P56 | Chưa đưa EAC và giá trị hợp đồng vào báo cáo hợp nhất | Low | Đợt sau |
| BAD-P57 | Trường tùy chỉnh bắt buộc chỉ kiểm khi lưu giá trị trường tùy chỉnh, chưa kiểm khi tạo / sửa chứng từ; chưa hiện trên form chứng từ | Medium | Đợt sau: hiện trên form và kiểm khi lưu chứng từ |
| BAD-P58 | Danh sách 5 loại đối tượng có trường tùy chỉnh và 5 loại chứng từ có nhãn trạng thái | Low | Giữ, mở rộng theo yêu cầu |
| BAD-P59 | Mẫu in theo tenant chưa làm | Medium | Đợt sau |

Báo cáo hợp nhất là số liệu quản trị, **không phải** báo cáo tài chính hợp nhất theo chuẩn mực kế toán – mọi mục đích pháp lý / kiểm toán **cần xác minh căn cứ**.

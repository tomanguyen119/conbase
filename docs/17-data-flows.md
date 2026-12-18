# 17. Luồng dữ liệu nghiệp vụ chuẩn hóa & menu theo quy trình

Tài liệu này mô tả **luồng chạy dữ liệu chuẩn** của doanh nghiệp xây dựng, khớp với 7 sơ đồ quy trình do khách hàng cung cấp,
và đối chiếu từng bước với hệ thống hiện tại.

Ký hiệu trạng thái:

- ✅ đã có đầy đủ;
- 🟡 có một phần, phần còn thiếu ghi ở cột cuối;
- ⛔ chưa có.

Nguyên tắc chung (áp dụng mọi luồng):

1. **Một chứng từ gốc, một nguồn dữ liệu.** Bước sau *lấy* dữ liệu từ bước trước (tham chiếu Id), không nhập lại.
   - Ví dụ: gói thầu phụ lấy hạng mục từ dự toán; nghiệm thu lấy đơn giá hợp đồng; hồ sơ thanh toán lấy biên bản nghiệm thu đã duyệt.
2. **Lũy kế không vượt gốc.** Khối lượng hoặc giá trị lũy kế không vượt cấp trên:
   - nghiệm thu không vượt hợp đồng, hợp đồng không vượt dự toán;
   - nhập kho không vượt đơn hàng, thanh toán không vượt nghiệm thu.
   - Máy chủ kiểm tra, không chỉ giao diện.
3. **Mọi đề nghị tạm ứng, thanh toán hoặc quyết toán đều đổ về *Kế toán & tài chính***, theo một đường duy nhất:
   1. Hồ sơ thanh toán;
   2. Công nợ phải trả hoặc phải thu;
   3. Kế hoạch chi (đã duyệt);
   4. Lệnh chi;
   5. Giao dịch ngân hàng;
   6. Cập nhật công nợ và dòng tiền.
   - Không có cách chi tiền nào khác ngoài đường này.
4. **Chi phí dự án ghi theo 2 tầng.**
   - *Cam kết*: ghi khi hợp đồng hoặc đơn hàng được duyệt.
   - *Thực hiện*: ghi khi nghiệm thu được duyệt hoặc khi xuất kho cho thi công.
   - Báo cáo chi phí và dòng tiền đọc từ sổ này.
5. **Phê duyệt qua một bộ máy duy nhất** (*Quy trình duyệt*, cấu hình được). Thông báo gửi cho người có trách nhiệm ở bước kế tiếp.

---

## 1. Menu theo quy trình (đã áp dụng)

| Nhóm | Chức năng |
|---|---|
| **Kinh doanh** | Chủ đầu tư & đối tác · Cơ hội kinh doanh · Gói thầu · Hợp đồng chủ đầu tư · Xác nhận giá trị hoàn thành · Đề nghị thanh toán chủ đầu tư |
| **Thi công** | Dự án · Dự toán thi công & BOQ · Gói thầu phụ · Hợp đồng thầu phụ · Nghiệm thu khối lượng thầu phụ · Đề nghị thanh toán thầu phụ · Tài liệu |
| **Phiếu yêu cầu** | Phiếu yêu cầu vật tư |
| **Mua hàng** | Kế hoạch mua hàng · Việc mua hàng của tôi · Yêu cầu báo giá · Hợp đồng nhà cung cấp · Hợp đồng dịch vụ · Đơn hàng nhà cung cấp |
| **Tài sản** | Danh sách tài sản · Hợp đồng thuê thiết bị |
| **Kho công trình** | Danh sách kho · Đơn hàng chờ nhận · Chứng từ kho · Kiểm kê |
| **Kế toán & tài chính** | Hồ sơ thanh toán · Kế hoạch chi · Lệnh chi · Công nợ phải trả · Công nợ phải thu · Hóa đơn mua vào · Tài khoản ngân hàng · Dòng tiền · Kỳ kế toán · Tất cả hợp đồng |
| **Phân tích & AI** | Điều hành tổng hợp · Report Studio · Bảng điều khiển động · Báo cáo · Benchmark dự án · Phát triển bền vững · Trợ lý AI · Đề xuất AI · Điều hành AI |
| **Danh mục** | Nhà cung cấp & thầu phụ · Danh mục vật tư |
| **Hệ thống** | Cơ cấu tổ chức · Người dùng · Vai trò & quyền · Nhật ký hệ thống · Chính sách bảo mật · Giám sát bảo mật · Quy trình duyệt · Tích hợp HrOnline · Cấu hình AI · Tùy chỉnh menu |

Ghi chú về menu:

- *Tổng quan* (bảng điều khiển, phê duyệt, ủy quyền, thông báo, ứng dụng) giữ ở đầu menu.
- Menu **chỉ liệt kê chức năng đã chạy thật**, không có màn hình giữ chỗ. Các mục trong ghi chú của khách hàng chưa có (⛔ ở các bảng dưới) sẽ được thêm vào đúng nhóm khi xây xong.
- Nghiệm thu và hồ sơ thanh toán là **cùng một dữ liệu**, hiển thị theo phân hệ:
  - `/acceptances/investor` và `/payment-claims/investor` nằm ở *Kinh doanh*;
  - `/acceptances/subcontract` và `/payment-claims/subcontract` nằm ở *Thi công*;
  - `/payment-claims` (tập trung) nằm ở *Kế toán & tài chính*.
- Mỗi người vẫn tự sắp xếp lại được ở *Tùy chỉnh menu*. Cấu hình cũ có nhóm đã bị bỏ (ví dụ "Dự toán công trình") sẽ tự trả chức năng về nhóm mới.

---

## 2. Luồng Chủ đầu tư (Kinh doanh)

Luồng chuẩn:

1. Danh sách chủ đầu tư.
2. Cơ hội kinh doanh hoặc gói thầu. Màn hình cơ hội có 2 kiểu hiển thị: danh sách và Kanban theo giai đoạn (kéo-thả hoặc chọn giai đoạn trên thẻ; chuyển sang Trúng thầu/Không trúng phải xác nhận, Không trúng/Hủy bắt buộc lý do; mỗi cột hiện tối đa 50 cơ hội có doanh thu kỳ vọng lớn nhất).
3. Đánh giá Bid / No-Bid. Nếu **No-Bid**: đóng cơ hội.
4. Tham gia đấu thầu.
5. Kết quả. Nếu **không trúng**: lưu lịch sử đấu thầu.
6. Nếu **trúng**:
   1. Ký hợp đồng chủ đầu tư;
   2. Chuyển dữ liệu sang thi công;
   3. Xác nhận giá trị hoàn thành (nhiều đợt, lũy kế);
   4. Đề nghị tạm ứng / thanh toán;
   5. Theo dõi thu tiền;
   6. Quyết toán hợp đồng.

| Bước | TT | Hiện có | Còn thiếu |
|---|---|---|---|
| Danh sách chủ đầu tư | ✅ | `core.Partner.IsInvestor` | – |
| Cơ hội / gói thầu, Bid–No-Bid | ✅ | `crm.Opportunity`; `tnd.TenderPackage`; `tnd.BidEvaluation` (BID/NO_BID) | – |
| Kết quả, lịch sử đấu thầu | 🟡 | `/api/tenders/{id}/result` (trúng / trượt, ghi chú) | Bảng lịch sử kết quả |
| Hợp đồng chủ đầu tư | ✅ | `ctr.Contract` INVESTOR/MAIN_CONTRACTOR, liên kết gói thầu | – |
| Chuyển sang thi công: dự án chọn CĐT + HĐ CĐT | ✅ | Gói thầu trúng → *Khởi tạo dự án* (CĐT, cơ hội lấy từ gói thầu; giá trị gợi ý = giá dự thầu đã duyệt) → *Lập HĐ chủ đầu tư* (gắn gói thầu, bên ký = bên mời thầu) → HĐ đầu tiên tự thành **HĐ chủ đầu tư của dự án** (`prj.Project.InvestorContractId`, V031) – **kể cả khi HĐ còn nháp / chưa duyệt** (quy tắc đã được xác nhận, giữ nguyên); đổi / bỏ liên kết ở thẻ *Hợp đồng chủ đầu tư* trong dự án. Giá trị hợp đồng của dự án **lấy theo HĐ** (gồm phát sinh đã duyệt), không nhập tay khi đã liên kết | – |
| Xác nhận giá trị hoàn thành (lũy kế) | ✅ | `acp.Acceptance` INVESTOR, dòng có kỳ trước / kỳ này / lũy kế | – |
| Đề nghị tạm ứng / thanh toán / quyết toán | ✅ | Tạm ứng trong hợp đồng; `acp.PaymentClaim` RECEIVABLE (gửi, CĐT xác nhận / từ chối); `acp.FinalSettlement` | Tạm ứng CĐT chưa qua quy trình duyệt |
| Theo dõi thu tiền | ✅ | `fin.Receivable` + phiếu thu (§19) → giao dịch ngân hàng / quỹ tiền mặt; đối chiếu sao kê (§20) | |

## 3. Luồng Thầu phụ (Thi công)

Luồng chuẩn:

1. Hợp đồng chủ đầu tư.
2. Khởi tạo dự án.
3. Dự toán thi công / BOQ.
4. Phân chia hạng mục.
5. Gói thầu.
6. Mời và đánh giá thầu phụ.
7. Chọn nhà thầu.
8. Hợp đồng thầu phụ.
9. Thi công.
10. Xác nhận khối lượng (nhiều đợt, lũy kế).
11. Đề nghị thanh toán.
12. Kế toán kiểm tra và thanh toán.
13. Quyết toán.

| Bước | TT | Hiện có | Còn thiếu |
|---|---|---|---|
| Dự toán / BOQ → gói thầu từ hạng mục dự toán hoặc hạng mục mới | ✅ | `est.Boq*`; `sub.WorkPackage*` (V029); khối lượng gói không vượt dự toán | – |
| Mời, đánh giá, chọn thầu phụ | ✅ | RFQ SUBCONTRACT, `pur.BidEvaluation`, `pur.RfqAward` (duyệt QUOTE_AWARD) | – |
| Hợp đồng thầu phụ | ✅ | `/api/contracts/from-award/{id}` | – |
| Xác nhận khối lượng nhiều đợt, lũy kế | ✅ | Nghiệm thu SUBCONTRACTOR, không vượt khối lượng hợp đồng | – |
| Đề nghị tạm ứng / thanh toán / quyết toán | ✅ | Tạm ứng; `PaymentClaim` PAYABLE (duyệt) → công nợ phải trả; quyết toán chặn khi còn nghiệm thu, hồ sơ hoặc phát sinh mở | – |
| Kế toán kiểm tra | 🟡 | Bước duyệt hồ sơ trong quy trình | Danh mục kiểm tra chứng từ (checklist) |
| Thanh lý hợp đồng | 🟡 | Trạng thái LIQUIDATED | Biên bản thanh lý (`ctr.Liquidation` chưa dùng) |

## 4. Luồng Phiếu yêu cầu vật tư → Mua hàng

Luồng chuẩn:

1. BOQ / kế hoạch thi công.
2. Phiếu yêu cầu vật tư.
3. Phê duyệt.
4. Kế hoạch mua hàng: **phân công nhân viên mua theo loại vật tư**.
5. Mời báo giá.
6. So sánh giá và chọn nhà cung cấp.
7. Kiểm tra hợp đồng:
   - **đã có hợp đồng nguyên tắc**: đơn hàng tham chiếu hợp đồng và **lấy giá đã ký**;
   - **chưa có**: ký hợp đồng nếu cần; mua ít thì lên đơn hàng luôn.
8. Duyệt đơn hàng.
9. Thông báo thủ kho công trình.
10. Giao hàng.
11. Nhập kho.
12. Đối chiếu đơn hàng – giao nhận.
13. Hồ sơ thanh toán nhà cung cấp.

| Bước | TT | Hiện có | Còn thiếu |
|---|---|---|---|
| Phiếu yêu cầu vật tư + duyệt | ✅ | `pur.PurchaseRequest` (quy trình PURCHASE_REQUEST) | Kiểm tra tồn kho & hàng đang về khi lập và duyệt (mục 15) |
| Kế hoạch mua hàng, phân công người mua | ✅ | Kế hoạch từ dòng phiếu đã duyệt (V032), người mua gợi ý theo nhóm vật tư, ban hành → thông báo, "Việc mua hàng của tôi", tiến độ tự tính | – |
| Mời báo giá, so sánh, duyệt nhà cung cấp | ✅ | RFQ MATERIAL (niêm phong giá), cổng NCC, `RfqAward` | – |
| Hợp đồng nguyên tắc → đơn hàng lấy giá hợp đồng | ✅ | HĐ cung cấp "nguyên tắc" có bảng giá + hạn mức (V032); đơn hàng chọn HĐ, giá/VAT lấy từ HĐ; kiểm soát KL tối đa từng vật tư và hạn mức lũy kế; HĐ không ghi sổ (đơn hàng ghi) | ~~Phụ lục điều chỉnh giá~~ (xong, V034) |
| Duyệt đơn hàng → sổ cam kết | ✅ | Quy trình PURCHASE_ORDER, ghi chi phí cam kết | – |
| Thông báo thủ kho công trình | ✅ | Đơn hàng có kho nhận (mặc định kho công trình của dự án); duyệt đơn và gửi NCC → thông báo thủ kho; màn hình "Đơn hàng chờ nhận" | – |
| Theo dõi giao hàng | ✅ | Đợt giao theo đơn hàng (V034): số lượng từng dòng, ngày hẹn, vận chuyển; xuất hàng / đổi ngày có lý do (giao chậm) / hủy; thủ kho được báo và nhập kho theo đợt; ghi sổ phiếu nhập đóng đợt với ngày thực nhận; tỷ lệ đúng hạn tính theo hẹn ban đầu; NCC tự xác nhận xuất hàng / báo đổi ngày trên cổng | — |
| Đề nghị thanh toán nhà cung cấp | ✅ | Đề nghị tạm ứng / thanh toán / quyết toán theo đơn hàng (V033, quy trình SUPPLIER_PAYMENT): tạm ứng → khoản phải trả; thanh toán theo hóa đơn có thu hồi tạm ứng; quyết toán đối chiếu nhận – giảm giá – hóa đơn rồi đóng đơn; tiền chi qua kế hoạch thanh toán → lệnh chi | Theo hợp đồng NCC (nhiều đơn) vẫn đi qua Hồ sơ thanh toán của hợp đồng |

## 5. Luồng Nhập kho công trình

Luồng chuẩn:

1. Đơn hàng được duyệt.
2. Xác định công trình nhận.
3. Thông báo thủ kho.
4. NCC giao vật tư.
5. Thủ kho kiểm tra: đúng số lượng và chất lượng?
   - **Không**: ghi nhận thiếu / thừa / lỗi, rồi lập biên bản xử lý.
6. Lập phiếu nhập kho.
7. Cập nhật tồn kho.
8. Đối chiếu đơn hàng.
9. Chuyển dữ liệu cho kế toán.

| Bước | TT | Hiện có | Còn thiếu |
|---|---|---|---|
| Phiếu nhập theo đơn hàng, không vượt số đặt | ✅ | `/api/stock-documents/from-po/{poId}`, QC đạt / không đạt từng dòng | – |
| Ghi nhận thiếu / thừa / lỗi + biên bản xử lý | ✅ | Biên bản sai lệch giao nhận (V033): số đặt / theo phiếu giao / thực nhận / đạt, loại sai lệch; thủ kho xác nhận → phòng vật tư chốt trả lại / giao bù / giảm giá / chấp nhận; giảm giá trừ vào giá trị xuất hóa đơn | Trả hàng hỏng vẫn lập bằng phiếu trả hàng NCC (có sẵn) |
| Cập nhật tồn kho | ✅ | `inv.StockLedger` bất biến | – |
| Đối chiếu đơn hàng – nhập kho – hóa đơn | ✅ | Màn hình **Đối chiếu đơn hàng – hóa đơn** (`/po-matching`): mỗi đơn đã duyệt so giá trị đặt – thực nhận ròng (trừ hàng trả lại, giảm giá theo biên bản sai lệch đã xử lý) – hóa đơn đã ghi sổ, chưa VAT, sai số 1 đồng; kết quả *Hóa đơn vượt hàng nhận* / *Hàng về chưa đủ hóa đơn* / *Chờ giao hàng* / *Đã khớp*, thẻ tổng có tổng giá trị chênh; chi tiết từng dòng, phiếu nhập / trả, hóa đơn, biên bản. Cùng công thức với tình hình thanh toán đơn hàng (quyết toán NCC). Hóa đơn nhập dòng và ghép với dòng đơn hàng thì đối chiếu thêm theo mặt hàng (xem mục 14) | Đối chiếu theo mặt hàng chỉ có khi kế toán ghép dòng; hóa đơn chỉ ghi tổng vẫn đối chiếu ở mức giá trị đơn hàng |
| Xuất kho cho thi công → chi phí dự án | ✅ | Xuất kho có hạng mục WBS → chi phí thực hiện | – |

## 6. Luồng Thanh toán tập trung (Kế toán & tài chính)

Luồng chuẩn:

1. Đề nghị thanh toán từ các phân hệ.
2. Hồ sơ thanh toán tập trung.
3. Kiểm tra chứng từ.
4. Đối chiếu hợp đồng / nghiệm thu / hóa đơn.
5. Kiểm tra công nợ.
6. Phê duyệt thanh toán.
7. Kế hoạch chi.
8. Lệnh chi.
9. Ghi nhận giao dịch ngân hàng.
10. Cập nhật công nợ.
11. Đối chiếu và quyết toán.

| Bước | TT | Hiện có | Còn thiếu |
|---|---|---|---|
| Hồ sơ tập trung từ các phân hệ | 🟡 | `/payment-claims` gom thầu phụ + CĐT; `fin.Payable` là điểm hội tụ (AP_INVOICE, PAYMENT_CLAIM, ADVANCE, RETENTION_RELEASE…) | Nguồn: NCC theo đơn hàng, thiết bị, chi phí nhỏ lẻ; *bộ hồ sơ* có danh mục chứng từ |
| Kiểm tra chứng từ, đối chiếu 3 bên | 🟡 | Hồ sơ ↔ biên bản nghiệm thu; hóa đơn ↔ đơn hàng | Checklist chứng từ; đối chiếu hợp đồng–nghiệm thu–hóa đơn trên một màn hình |
| Kế hoạch chi (duyệt) → lệnh chi → ngân hàng → công nợ | ✅ | `pay.PaymentPlan` (PAYMENT_PLAN), `pay.PaymentOrder`, `pay.BankTransaction`; không chi trùng | – |
| Lệnh thu / phiếu khác | ✅ | **Phiếu thu** (V039–V040, §19): một khoản tiền về phân bổ cho nhiều công nợ, nhiều dự án; tiền chưa xác định / thu thừa treo chờ phân bổ hoặc hoàn trả; quỹ tiền mặt; in phiếu; hủy có lý do. **Đối chiếu sao kê** (V041, §20): nhập sao kê, tự ghép, lập phiếu thu / chi từ dòng. **Phiếu thu / chi khác** (V042, §21): phí, lãi, vay, vốn, thuế, lương, ký quỹ, chuyển nội bộ – số chứng từ riêng, in phiếu. **Sổ quỹ / sổ tiền gửi** theo kỳ, in S07-DN / S08-DN, đối chiếu số dư cuối kỳ với sao kê (V043, §20, §22) | |
| Hóa đơn bán ra | ✅ | Kinh doanh → Hóa đơn bán ra (V038, §18) | Xuất hóa đơn điện tử qua nhà cung cấp HĐĐT |
| Chứng thư bảo lãnh (CĐT, NCC, nhà thầu) | ✅ | `/guarantees` (V037): sổ tập trung cả bảo lãnh công ty phát hành và nhận từ đối tác, nhắc 30 / 7 ngày và quá hạn, gia hạn có lịch sử, giải tỏa / yêu cầu thanh toán – mục 17 | Bảo lãnh dự thầu gắn gói thầu (chưa có chỗ ghi); phí bảo lãnh, hạn mức ngân hàng |
| Phiếu yêu cầu thanh toán chi phí (điện, nước…) | ✅ | `/expense-requests` (V036): phiếu → quy trình `EXPENSE_REQUEST` → công nợ `EXPENSE` + sổ chi phí dự án; chặn trùng hóa đơn với hóa đơn mua vào – mục 16 | Đính kèm ảnh hóa đơn |

## 7. Luồng Tài sản & thiết bị

| Bước | TT | Hiện có | Còn thiếu |
|---|---|---|---|
| Danh sách tài sản | ✅ | `eqp.Equipment` (sở hữu / thuê) | – |
| Điều động về công trình | 🟡 | `eqp.Assignment` (giao / trả dự án) | Tài sản đang ở **kho** nào |
| Phiếu nhập / xuất / điều chuyển kho tổng cho tài sản | ⛔ | Chứng từ kho hiện chỉ cho vật tư | Chứng từ kho cho tài sản (hoặc mở rộng chứng từ kho) |
| HĐ mua thiết bị / HĐ thuê thiết bị | 🟡 | Có loại HĐ thuê thiết bị | HĐ mua thiết bị; liên kết thiết bị ↔ hợp đồng |
| Sửa chữa, bảo dưỡng, kiểm tra | ✅ | `eqp.Maintenance` (PREVENTIVE / REPAIR / INSPECTION) | Tách màn hình *Phiếu sửa chữa* / *Phiếu kiểm tra* nếu cần |
| Thanh lý | 🟡 | Đánh dấu thanh lý | Biên bản thanh lý, giá trị thu hồi |
| Phiếu yêu cầu tài sản / thiết bị | ⛔ | – | Phiếu yêu cầu → duyệt → điều động hoặc mua / thuê |
| Kiểm kê, báo cáo tồn (cả tài sản và vật tư) | 🟡 | Kiểm kê, tồn kho vật tư | Phần tài sản |

---

## 8. Lộ trình đề xuất (theo thứ tự ảnh hưởng dòng tiền và vận hành)

Mỗi giai đoạn gồm:

- migration kèm rollback;
- API kiểm tra quyền phía máy chủ;
- màn hình, test và E2E;
- tài liệu.

Mỗi giai đoạn không phá chức năng đang chạy.

| GĐ | Nội dung | Vì sao trước |
|---|---|---|
| **A. Mua hàng ↔ kho** | ~~Kế hoạch mua hàng + phân công người mua; hợp đồng nguyên tắc → đơn hàng lấy giá; thông báo thủ kho khi duyệt đơn~~ (xong, V032); ~~biên bản sai lệch khi nhập~~ (xong, V033); ~~theo dõi giao hàng, phụ lục điều chỉnh giá~~ (xong, V034); đối chiếu đơn hàng – nhập – hóa đơn | Luồng chạy hằng ngày, nhiều người dùng nhất; đúng 3/7 sơ đồ |
| **B. Thanh toán tập trung** | ~~Đề nghị tạm ứng / thanh toán / quyết toán NCC~~ (xong, V033); ~~phiếu yêu cầu thanh toán chi phí nhỏ lẻ~~ (xong, V036); bộ hồ sơ thanh toán có checklist + đối chiếu 3 bên; ~~phiếu thu phân bổ nhiều công nợ~~ (xong, V039), phiếu chi khác; ~~hóa đơn bán ra~~ (xong, V038); ~~danh sách chứng thư bảo lãnh + cảnh báo hết hạn~~ (xong, V037) | Mọi khoản chi đi đúng một đường, kiểm soát được |
| **C. Tài sản** | Kho tài sản (tài sản ở kho / công trình nào); phiếu nhập / xuất / điều chuyển tài sản; HĐ mua thiết bị, liên kết HĐ thuê; phiếu yêu cầu tài sản; biên bản thanh lý; kiểm kê tài sản | Phân hệ mới, ít phụ thuộc |
| **D. Hoàn thiện liên kết** | ~~Dự án ↔ HĐ CĐT~~ (xong, V031); lịch sử kết quả đấu thầu; duyệt tạm ứng; biên bản thanh lý hợp đồng; *Danh mục chung* (ĐVT, mã chi phí, loại tài sản…) | Chuẩn hóa dữ liệu gốc |

## 9. Thay đổi trong đợt này

- Sắp xếp menu theo §1.
- Thêm các màn hình xem theo phân hệ cho nghiệm thu và hồ sơ thanh toán (§1).
- API `GET /api/payment-claims` có thêm bộ lọc `contractType` (kiểm tra giá trị ở máy chủ).
- **Sửa lỗi có sẵn** ở trang Hồ sơ thanh toán:
  - bộ lọc "Thu / Chi" gửi `REVENUE` / `COST` trong khi máy chủ dùng `RECEIVABLE` / `PAYABLE`, nên khi chọn bộ lọc máy chủ trả lỗi 400;
  - nhãn "Thu (CĐT)" không bao giờ hiện, mọi hồ sơ đều hiện là "Chi".
  - Nay đã dùng đúng giá trị của máy chủ.
- Thống nhất tên gọi:
  - "Phiếu yêu cầu vật tư", "Đơn hàng nhà cung cấp", "Hợp đồng nhà cung cấp";
  - "Kế hoạch chi", "Danh sách kho", "Danh sách tài sản", "Chủ đầu tư & đối tác";
  - "Quy trình duyệt", "Đề xuất AI".
- Không đổi cơ sở dữ liệu.

## 10. Đợt Mua hàng (V032)

- **Kế hoạch mua hàng**: sau khi phiếu yêu cầu vật tư được duyệt, người phụ trách mua hàng lập kế hoạch từ các dòng còn phải mua, giao từng dòng cho nhân viên phòng vật tư (gợi ý theo nhóm vật tư) và chọn cách mua: mời báo giá / theo HĐ nguyên tắc / mua trực tiếp. Ban hành → mỗi người được thông báo và thấy việc của mình. Tiến độ dòng tự tính từ RFQ / đơn hàng, không nhập tay.
- **Hợp đồng nguyên tắc**: HĐ nhà cung cấp có bảng đơn giá (và hạn mức nếu cần). Đơn hàng tham chiếu HĐ lấy đúng giá đã ký; vượt KL tối đa hoặc hạn mức, quá hạn hiệu lực, khác NCC/tiền tệ đều bị chặn ở máy chủ. HĐ nguyên tắc không ghi sổ cam kết và không nghiệm thu / thanh toán theo HĐ – chi phí đi theo từng đơn hàng, nên không bị tính hai lần. Mua ít thì vẫn lên đơn trực tiếp, không cần HĐ.
- **Thủ kho**: đơn hàng có kho nhận; khi duyệt và khi gửi NCC, thủ kho của kho đó được thông báo; màn hình "Đơn hàng chờ nhận" là nơi bắt đầu phiếu nhập.
- ~~Chưa làm (đợt sau): phụ lục điều chỉnh giá HĐ nguyên tắc; theo dõi đợt giao hàng.~~ Đã có: phụ lục giá HĐ nguyên tắc (V034) và theo dõi đợt giao hàng `pur.Delivery`.

## 11. Đợt Mua hàng 2 (V033)

- **Biên bản sai lệch giao nhận**: thủ kho lập từ đơn hàng (nút "Biên bản sai lệch") khi hàng thiếu / thừa / hỏng / sai chủng loại, ghi số theo phiếu giao, thực nhận, đạt; xác nhận → người lập đơn và người mua phụ trách được thông báo. Phòng vật tư chốt cách xử lý từng dòng: trả lại (không giao bù), NCC giao bù, giảm giá (tối đa số sai lệch × đơn giá), chấp nhận (hàng thừa). Giảm giá làm giảm số được xuất hóa đơn của đơn hàng; hàng hỏng trả lại vẫn lập phiếu trả hàng NCC như trước.
- **Đề nghị tạm ứng / thanh toán / quyết toán NCC** (theo đơn hàng, quy trình duyệt SUPPLIER_PAYMENT – mặc định Ban lãnh đạo duyệt):
  - Tạm ứng: duyệt → khoản phải trả "tạm ứng", chi qua kế hoạch thanh toán → lệnh chi như mọi khoản phải trả.
  - Thanh toán: chọn hóa đơn mua còn nợ của đơn, có thể thu hồi một phần tạm ứng; duyệt → phần thu hồi bù trừ vào hóa đơn (không phát sinh tiền), phần còn lại chờ kế hoạch thanh toán.
  - Quyết toán: chỉ khi đã nhận đủ hoặc phần thiếu đã có biên bản "trả lại", không còn biên bản chưa xử lý, hóa đơn khớp giá trị nhận sau giảm giá, tạm ứng đã chi hết; thu hồi toàn bộ tạm ứng còn lại; duyệt → đơn hàng **Đã đóng** (không nhập kho, không ghi hóa đơn thêm).
- Không trùng chức năng: tạm ứng / thanh toán theo **hợp đồng** vẫn dùng hợp đồng và Hồ sơ thanh toán; đề nghị NCC chỉ cho **đơn hàng**. Dòng tiền dự báo tính cả phần thu hồi tạm ứng đã duyệt.
- Sửa thêm: hóa đơn mua không còn ghi được cho đơn đã đóng; mỗi loại đề nghị có dãy số riêng (DNTU / DNTT / DNQT).

## 12. Đợt Mua hàng 3 (V034)

- **Phụ lục điều chỉnh giá HĐ nguyên tắc** (quy trình duyệt CONTRACT_APPENDIX – mặc định Ban lãnh đạo duyệt): trên HĐ nguyên tắc đang hiệu lực, phòng mua lập phụ lục với ngày áp dụng, giá mới từng vật tư (có thể bổ sung vật tư mới, đổi VAT, KL tối đa), có thể gia hạn và đổi hạn mức. Mỗi HĐ chỉ một phụ lục đang mở. Khi duyệt: hạn / hạn mức HĐ được cập nhật (kiểm tra hạn mức mới ≥ số đã đặt), người mua đang phụ trách và người lập HĐ được báo.
  - Bảng giá ký **không bị sửa**: giá áp dụng cho đơn hàng được xác định theo **ngày đặt hàng** (đơn đặt trước ngày áp dụng giữ giá cũ). Đơn đã duyệt giữ nguyên giá; đơn nháp lấy giá mới khi lưu lại. Chi tiết HĐ hiển thị bảng giá đang áp dụng hôm nay.
- **Đợt giao hàng**: phòng mua tách đơn đã duyệt thành các đợt (GH-01, GH-02…) – không vượt phần chưa nhận / chưa xếp đợt; thủ kho kho nhận được thông báo khi lập, NCC xuất hàng (biển số xe), đổi ngày (có lý do, sau hẹn ban đầu là "giao chậm"), hủy. Thủ kho nhập kho theo đợt từ "Đơn hàng chờ nhận" hoặc tab Giao hàng; ghi sổ phiếu nhập đóng đợt với ngày thực nhận. Đợt không còn gì để giao (đã nhận qua phiếu khác) tự đóng.
  - Tỷ lệ giao đúng hạn của NCC (benchmark) so ngày thực nhận với ngày hẹn ban đầu, không phải ngày đã dời.
- Không trùng chức năng: dùng lại `ctr.Appendix` (phụ lục) và `pur.Delivery` / `inv.StockDocument.DeliveryId` có sẵn; nhập kho vẫn qua chứng từ kho như trước (đơn giao một lần không bắt buộc lập đợt).
- **NCC tự cập nhật trên cổng nhà cung cấp** (không cần migration): khi đơn đã gửi, NCC thấy lịch giao trong chi tiết đơn, xác nhận xuất hàng (bắt buộc biển số xe) hoặc báo ngày giao mới kèm lý do; thủ kho và người lập đơn được thông báo. Dùng lại `pur.Delivery` và cùng quy tắc trạng thái với màn hình nội bộ (sau hẹn ban đầu → Giao chậm; tỷ lệ đúng hạn vẫn theo hẹn ban đầu). NCC chỉ thấy đợt của đơn của mình.

## 13. Đối chiếu 3 bên (không có migration)

- Màn hình **Đối chiếu đơn hàng – hóa đơn** trong nhóm Mua hàng (quyền xem đơn hàng **hoặc** xem công nợ phải trả, trong phạm vi dự án). Chỉ đọc: sai lệch được sửa ở nơi phát sinh (hóa đơn mua vào, phiếu nhập / trả hàng, biên bản sai lệch).
- Công thức dùng chung với *Tình hình thanh toán đơn hàng* (V033): thực nhận ròng = (đã nhận − đã trả) × đơn giá; giá trị được xuất hóa đơn = thực nhận ròng − giảm giá theo biên bản đã xử lý; chênh lệch = hóa đơn đã ghi sổ − giá trị được xuất hóa đơn.
- Thứ tự mặc định: hóa đơn vượt trước, rồi hàng về chưa đủ hóa đơn, chênh lệch lớn lên đầu. Lối vào thêm: tab *Thanh toán NCC* của đơn hàng.

## 14. Dòng hóa đơn mua vào (V035)

Hóa đơn của nhà cung cấp hiếm khi giống bên mua: tên hàng khác, đơn vị khác (tấn – bao, cây – kg), gộp nhiều mặt hàng hoặc gộp cả vận chuyển, thêm dòng chiết khấu. Vì vậy:

- **Dòng hóa đơn ghi đúng như in trên hóa đơn** (`fin.ApInvoiceLine`): tên, đơn vị chữ tự do, số lượng / đơn giá có thể trống, chiết khấu là số âm. Không gắn vật tư. **Không bắt buộc**: hóa đơn chỉ có tổng tiền vẫn nhập, ghi sổ, thanh toán như trước. Có dòng thì tổng phải khớp tiền hàng và VAT của hóa đơn.
- **Ghép với dòng đơn hàng là bước riêng, tùy chọn** (`fin.ApInvoiceLineMatch`, nhiều – nhiều): một dòng hóa đơn chia cho nhiều dòng đơn hàng (hàng gộp), nhiều dòng hóa đơn vào một dòng đơn hàng (giao nhiều đợt). Số lượng ghép **theo đơn vị của đơn hàng** – người dùng quy đổi (2 tấn = 40 bao 50 kg). Không ghép dòng chiết khấu; tổng tiền ghép của một dòng ≤ thành tiền dòng; tổng số lượng ghép trên các hóa đơn chưa hủy (cả nháp) ≤ số lượng đặt (`MATCH_EXCEEDS_ORDER`, khóa đơn hàng khi lưu phần ghép để hai người ghép cùng lúc không vượt).
- **Ghép không đổi tiền**: không đụng công nợ, bút toán hay hạn mức `INVOICE_EXCEEDS_PO`; vì vậy làm được cả sau khi ghi sổ. Hóa đơn hủy thì phần ghép không còn được tính.
- **Đối chiếu 3 bên theo mặt hàng**: từ dòng hóa đơn đã ghi sổ, mỗi dòng đơn hàng có *Hóa đơn ghép* (số lượng, tiền) và cảnh báo *Vượt thực nhận* khi số lượng ghép > thực nhận ròng; phần tiền hàng chưa ghép (hóa đơn chỉ ghi tổng, vận chuyển, chiết khấu) hiện riêng để không lẫn với sai lệch hàng hóa. Trạng thái đối chiếu của đơn vẫn tính theo giá trị như mục 13.
- Sửa hóa đơn nháp thay toàn bộ dòng (giữ phần ghép đã có của từng dòng; đổi đơn hàng thì bỏ ghép). Nhật ký: `CREATE` / `UPDATE` (kèm dòng), `MATCH`.

## 15. Kiểm tra tồn kho trước khi mua (không có migration)

Khi lập, sửa hoặc duyệt phiếu yêu cầu vật tư, mỗi vật tư hiện (theo đơn vị tồn kho của vật tư):

- **Tồn kho công trình**: tồn trong các kho đang hoạt động của dự án.
- **Kho khác**: tồn trong các kho đang hoạt động khác của công ty (kho tổng, chi nhánh, công trình khác) – để cân nhắc điều chuyển thay vì mua.
- **Đang về**: phần chưa nhận ròng (đặt − (nhận − trả)) trên các đơn hàng còn mở của dự án (Nháp → Nhận một phần).
- **Đề nghị khác**: phần chưa giữ chỗ trên đơn hàng của các phiếu khác của dự án đang chờ duyệt / đã duyệt / đặt một phần (không tính chính phiếu đang xem).

Cảnh báo *Đã đủ* khi tồn kho công trình + đang về + đề nghị khác ≥ số lượng đề nghị (tồn ở kho khác không tính, chỉ gợi ý). **Chỉ tham khảo, không chặn** trình duyệt hay phê duyệt. Quyền `pur.request.view` kèm phạm vi dự án; danh sách theo từng kho (tối đa 10, kho của dự án trước) chỉ hiện cho người có `inv.stock.view`. Chỉ đọc, không ghi dữ liệu, không đổi schema.

## 16. Phiếu yêu cầu thanh toán chi phí (V036)

Chi phí không đi qua đơn hàng (điện, nước, viễn thông, thuê mặt bằng / nhà ở, nhiên liệu, vận chuyển lẻ, văn phòng phẩm, sửa chữa nhỏ, phí – lệ phí):

1. Kỹ sư / giám đốc dự án / kế toán lập phiếu tại **Phiếu yêu cầu → Phiếu yêu cầu thanh toán chi phí**: cho một dự án hoặc là *chi phí chung của công ty* (chỉ người có phạm vi công ty). Hóa đơn không bắt buộc (chi phí không có hóa đơn vẫn lập được); nếu có thì cùng đơn vị + ký hiệu + số không được trùng với hóa đơn mua vào hoặc phiếu khác còn hiệu lực.
2. Trình duyệt → quy trình `EXPENSE_REQUEST` (mặc định Ban lãnh đạo).
3. Khi duyệt: sinh **công nợ phải trả `EXPENSE`** (tổng tiền gồm VAT) – từ đây đi chung đường với mọi khoản chi: kế hoạch thanh toán → lệnh chi. Nếu có dự án: ghi **sổ chi phí dự án** `INCURRED` phần trước thuế theo ngày phát sinh và mã chi phí (kỳ kế toán phải còn mở).
4. Hủy phiếu đã duyệt (kế toán, `fin.payable.manage`): chỉ khi công nợ chưa lên kế hoạch / chưa chi; công nợ bị hủy, bút toán được đảo. Bị từ chối là kết thúc – lập phiếu mới nếu cần.

Còn thiếu: đính kèm ảnh / bản scan hóa đơn trên phiếu; định mức chi phí theo loại.

## 17. Sổ chứng thư bảo lãnh (V037)

Bảo lãnh vẫn được ghi trong hợp đồng (tab **Bảo lãnh**). Menu **Kinh doanh → Chứng thư bảo lãnh** gom mọi bảo lãnh trong phạm vi người xem:

- **Công ty phát hành** (trên hợp đồng chủ đầu tư / tổng thầu): bảo lãnh thực hiện, tạm ứng, bảo hành mà công ty nộp cho chủ đầu tư – theo dõi để đòi lại thư và giải tỏa, giảm phí và hạn mức ngân hàng.
- **Nhận từ đối tác** (trên hợp đồng NCC, thầu phụ, dịch vụ, thuê thiết bị): theo dõi để yêu cầu gia hạn, hoặc yêu cầu ngân hàng thanh toán **trước ngày hết hạn** khi đối tác vi phạm.

Nhắc hạn: còn 30 ngày, còn 7 ngày và khi đã quá hạn mà chưa đóng – mỗi mốc một thông báo cho người phụ trách hợp đồng và người ghi bảo lãnh. Gia hạn / đổi giá trị theo văn bản sửa đổi của ngân hàng (ví dụ bảo lãnh tạm ứng giảm dần theo phần đã thu hồi) được lưu lịch sử và bắt đầu lại việc nhắc. Bảo lãnh quá hạn không gia hạn hay yêu cầu thanh toán được nữa – chỉ giải tỏa hoặc đánh dấu hết hạn. Hệ thống **không tự đổi trạng thái** khi quá hạn; người có quyền quyết định.

Còn thiếu: bảo lãnh dự thầu gắn trực tiếp gói thầu (chưa có màn hình ghi), phí bảo lãnh và hạn mức tín dụng tại ngân hàng, đính kèm bản scan thư bảo lãnh.

## 18. Hóa đơn bán ra (V038)

Menu **Kinh doanh → Hóa đơn bán ra** ghi hóa đơn GTGT công ty đã xuất (số, ký hiệu, ngày lấy từ hệ thống hóa đơn điện tử). Hai loại:

- **Theo hợp đồng chủ đầu tư**: chủ đầu tư xác nhận hồ sơ thanh toán → kế toán bấm *Lập hóa đơn* trên danh sách hồ sơ chưa xuất đủ → hệ thống điền hợp đồng, hồ sơ và giá trị còn lại → ghi sổ. Công nợ phải thu **đã có từ hồ sơ thanh toán**, nên hóa đơn không tạo thêm công nợ hay doanh thu (doanh thu ghi nhận theo nghiệm thu) – chỉ ghi nhận VAT đầu ra và phần đã xuất. Một hồ sơ có thể xuất nhiều hóa đơn; tổng không vượt giá trị khối lượng của hồ sơ và giá trị hợp đồng.
- **Bán hàng, dịch vụ khác** (bán phế liệu, cho thuê thiết bị, dịch vụ…): khi ghi sổ sinh **công nợ phải thu `AR_INVOICE`** và **doanh thu dự án `INCURRED`**; thu tiền qua phiếu thu như mọi công nợ.

Hủy hóa đơn bắt buộc lý do; hóa đơn bán khác đã thu tiền không hủy được. Số hóa đơn đã dùng (kể cả đã hủy) không dùng lại. Kỳ kế toán đã khóa thì không ghi sổ / hủy.

Còn thiếu: kết nối nhà cung cấp hóa đơn điện tử để phát hành trực tiếp, hóa đơn điều chỉnh / thay thế, nhiều dòng hàng trên một hóa đơn, báo cáo bảng kê thuế GTGT đầu ra.

## 19. Phiếu thu (V039–V040)

Menu **Kinh doanh → Phiếu thu**. Kế toán ghi theo sao kê / giấy báo có: một khoản tiền khách hàng hoặc chủ đầu tư chuyển về một tài khoản, kèm số tham chiếu ngân hàng → chọn các công nợ phải thu đang mở của khách hàng đó (có thể ở nhiều dự án: hồ sơ thanh toán, tạm ứng, hóa đơn bán khác…) → nhập số tiền từng dòng hoặc **Phân bổ** tự động (hạn sớm trước) → ghi sổ. Một lần ghi sổ tạo: giao dịch ngân hàng IN, số đã thu của từng công nợ (Đã thu đủ / Thu một phần), doanh thu `SETTLED` theo từng dự án trong sổ chi phí – doanh thu.

- Tổng phân bổ không vượt số tiền về; không thu vượt số còn lại của công nợ; một số tham chiếu chỉ ghi một lần trên một tài khoản.
- **Tiền chưa phân bổ (V040)**: tiền về chưa rõ người chuyển (để trống khách hàng) hoặc khách chuyển thừa → phần dư treo "chưa phân bổ" trên phiếu, giao dịch ngân hàng vẫn ghi đủ số tiền. Khi xác định được: **Phân bổ** (chọn khách hàng nếu chưa có) → ghi số đã thu, doanh thu `SETTLED` theo ngày phân bổ. Nếu phải trả lại: **Hoàn trả** → giao dịch OUT trên cùng tài khoản, giảm số chưa phân bổ.
- **Quỹ tiền mặt (V040)**: menu *Ngân hàng & quỹ tiền mặt*, loại *Quỹ tiền mặt*; phiếu thu vào quỹ không cần số tham chiếu ngân hàng. Số dư, sổ giao dịch như tài khoản ngân hàng.
- **In phiếu thu**: mẫu 01-TT (Thông tư 200), số tiền bằng chữ, bảng công nợ được thu, chữ ký.
- Không sửa phiếu; ghi nhầm thì **hủy** (bắt buộc lý do): hủy giao dịch, trả lại công nợ, đảo bút toán. Không hủy được khi kỳ đã khóa, số dư không đủ, hoặc tạm ứng đã được hồ sơ thanh toán thu hồi.
- Nút *Ghi nhận thu tiền* trên trang công nợ phải thu vẫn dùng được và tạo phiếu thu một dòng – một đường ghi nhận duy nhất. Khoản thu trước V039 giữ nguyên (hiển thị "Thu trước khi có phiếu thu").

Phiếu thu / chi không gắn công nợ: xem §21.

## 20. Đối chiếu sao kê ngân hàng (V041)

Ngân hàng & quỹ tiền mặt → **Đối chiếu sao kê** → **Nhập sao kê**: kế toán tải sao kê từ ngân hàng điện tử (.xlsx / .csv, bất kỳ ngân hàng nào) → hệ thống tự tìm dòng tiêu đề và các cột (ngày, tiền vào / ra hoặc số tiền có dấu, tham chiếu, nội dung, người chuyển, tài khoản đối ứng), cho xem trước và sửa cột → nhập. Giao dịch đã nhập ở sao kê trước bị bỏ qua.

Sau khi nhập, mỗi dòng được **tự ghép** với giao dịch đã có trong Conbase (lệnh chi đã xác nhận, phiếu thu, giao dịch ghi tay): trước theo số tham chiếu (cùng tài khoản, chiều, số tiền), sau theo ngày + số tiền khi chỉ có đúng một khả năng. Dòng còn lại kế toán xử lý:
- Tiền khách hàng trả → **Lập phiếu thu từ dòng này**: hệ thống gợi ý khách hàng (số tài khoản đối ứng đã khai báo, mã số thuế hoặc tên trong nội dung) và công nợ (số công nợ / hồ sơ thanh toán ghi trong nội dung chuyển tiền); phiếu thu ghi sổ và ghép dòng cùng lúc. Chưa rõ người trả thì lập phiếu thu chưa phân bổ (§19).
- Phí, lãi, vay, chuyển nội bộ → **Lập phiếu thu / chi khác** từ dòng (§21).
- Đã có giao dịch nhưng khác tham chiếu / ngày → **Ghép** tay với giao dịch gợi ý (±10 ngày, cùng số tiền).
- Không cần chứng từ → **Bỏ qua** có lý do (khôi phục được).

Thanh toán nhà cung cấp vẫn đi qua lệnh chi; sau khi xác nhận lệnh chi, *Tự ghép lại* sẽ ghép dòng theo tham chiếu. Hủy phiếu thu / giao dịch đã ghép thì dòng trở lại chưa ghép. Nhập sao kê không làm thay đổi số dư.

**Đối chiếu số dư cuối kỳ (V043)**: nếu tệp có cột *Số dư*, hệ thống kiểm tra số dư khớp từng dòng (tệp xếp cũ trước hay mới trước đều được) và lưu số dư đầu / cuối của tệp. Trang sao kê so số dư cuối ngày của ngân hàng với số dư sổ sách Conbase cùng ngày; chênh lệch thường do dòng chưa ghép, dòng bỏ qua, giao dịch ghi khác ngày hoặc số dư đầu kỳ khai báo sai. Số dư trong tệp không bao giờ tự sửa số dư sổ sách.

Còn thiếu: kết nối API ngân hàng (nhận sao kê tự động), định dạng .xls cũ và MT940.

## 21. Phiếu thu / chi khác (V042)

Ngân hàng & quỹ tiền mặt → **Phiếu thu / chi khác**, hoặc *Lập phiếu thu / chi khác* ở trang một tài khoản, hoặc từ dòng sao kê chưa ghép. Dùng cho tiền vào / ra không gắn công nợ nào:
- Thu: lãi tiền gửi, nhận tiền vay, góp vốn, nhận lại ký quỹ / đặt cọc, hoàn thuế, thanh lý tài sản, thu khác.
- Chi: phí ngân hàng, trả nợ vay / lãi vay, nộp thuế / phí, lương / bảo hiểm, ký quỹ / đặt cọc, chi khác.
- **Chuyển tiền nội bộ** giữa các tài khoản và quỹ của công ty (rút tiền gửi về quỹ tiền mặt, nộp tiền mặt vào ngân hàng, chuyển giữa hai ngân hàng): một phiếu, hai giao dịch – số dư tổng không đổi.

Mỗi phiếu có số riêng (PTK / PCK), ghi sổ ngay khi lưu, in được theo mẫu 01-TT / 02-TT. Ghi nhầm thì **hủy có lý do**: giao dịch bị hủy, số dư trả lại, dòng sao kê đã ghép trở lại chưa ghép. Không chi vượt số dư; không hủy nếu làm số dư âm (ví dụ tiền đã chuyển về quỹ đã chi hết – hủy các phiếu chi sau trước).

Ranh giới để không trùng chức năng: trả nhà cung cấp / thầu phụ đi qua **lệnh chi**; thu của khách hàng qua **phiếu thu** (§19); chi phí dự án qua **phiếu yêu cầu thanh toán chi phí**. Phiếu thu / chi khác không ghi vào sổ cái dự án.

Phân bổ cho dự án và kiểm kê quỹ: xem §23 (V044).

## 22. Sổ quỹ tiền mặt / sổ tiền gửi ngân hàng (V043)

Trang một tài khoản → **Sổ quỹ** (quỹ tiền mặt) hoặc **Sổ tiền gửi** (ngân hàng): chọn kỳ → số dư đầu kỳ, từng giao dịch đã ghi (phiếu thu, hoàn trả, phiếu thu / chi khác, lệnh chi, giao dịch ghi tay trước đây) với số chứng từ và số tồn sau mỗi dòng, cộng phát sinh, số dư cuối kỳ. Giao dịch đã hủy không vào sổ nên số dư cuối kỳ của kỳ đến hôm nay bằng số dư sổ sách của tài khoản.

- **In sổ** theo mẫu S07-DN (sổ quỹ tiền mặt) / S08-DN (sổ tiền gửi ngân hàng, Thông tư 200), có chỗ ký người ghi sổ, kế toán trưởng, giám đốc.
- **Tải CSV** để mở bằng Excel hoặc gửi kiểm toán.
- Kỳ tối đa 1 năm và 5.000 giao dịch (chọn kỳ ngắn hơn nếu vượt).

Sổ chỉ đọc dữ liệu đã có – không thêm chức năng ghi tiền mới. Muốn sửa số liệu thì hủy / lập lại chứng từ gốc.

## 23. Phân bổ phiếu chi khác cho dự án, kiểm kê quỹ (V044)

**Phân bổ:** phiếu chi phí ngân hàng, trả nợ vay / lãi vay, thuế / phí, lương, chi khác (đã ghi sổ) → *Phân bổ cho dự án*: chia cho một hay nhiều dự án (tùy chọn mã chi phí). Mỗi dòng ghi vào chi phí thực tế dự án (sổ cái: đã phát sinh + đã chi, nguồn *Phiếu chi khác*, có liên kết về phiếu); phần không phân bổ là chi phí chung. Sửa phân bổ = đảo toàn bộ bút toán cũ rồi ghi lại; hủy phiếu chi cũng đảo. Tổng không vượt số tiền phiếu.

**Kiểm kê quỹ:** trang quỹ tiền mặt → *Kiểm kê quỹ* → *Lập biên bản kiểm kê*: đếm theo mệnh giá → máy chủ chốt số dư sổ quỹ đến hết ngày kiểm kê, lưu chênh lệch (thực tế − sổ). Biên bản không đổi số dư. Có chênh lệch → *Lập phiếu thu xử lý thừa* (thu khác) / *Lập phiếu chi xử lý thiếu* (chi khác) đúng số tiền, đúng quỹ; sau đó số dư sổ = tiền thực tế. Một biên bản một phiếu; hủy phiếu thì biên bản trở lại *Chưa xử lý*; biên bản đã xử lý không hủy được. In theo mẫu 08a-TT.

Còn thiếu: phân bổ tự động theo tỷ lệ (doanh thu / dư nợ vay theo dự án), kiểm kê quỹ ngoại tệ (mẫu 08b-TT), biên bản kiểm kê định kỳ bắt buộc (nhắc lịch).

## 24. Chứng từ hồ sơ thanh toán, đối chiếu hợp đồng – nghiệm thu – hóa đơn (V045)

**Chứng từ:** lập hồ sơ thanh toán → danh mục chứng từ theo mẫu của chiều thu / chi (biên bản nghiệm thu bắt buộc và tự có từ các biên bản trong hồ sơ). Kế toán đặt thêm chứng từ bắt buộc theo hợp đồng, thêm chứng từ riêng; khi nhận bản ký → *Đã nhận* (gắn tài liệu đã tải lên mục Tài liệu nếu có). Trình duyệt bị chặn khi còn chứng từ bắt buộc chưa có. Sau khi trình duyệt danh mục cố định, vẫn đánh dấu đã nhận được (ví dụ hóa đơn nhận sau khi chủ đầu tư xác nhận). Hóa đơn GTGT tự được coi là đã có khi có hóa đơn đã ghi sổ gắn hồ sơ.

**Đối chiếu:** hợp đồng → *Thanh toán & quyết toán* → *Đối chiếu HĐ – nghiệm thu – hóa đơn*: một màn hình so giá trị hợp đồng ↔ nghiệm thu đã duyệt ↔ hồ sơ (đề nghị, xác nhận) ↔ hóa đơn (trước thuế, VAT) ↔ đã thu / trả. Chênh lệch được liệt kê: nghiệm thu vượt hợp đồng, hóa đơn vượt nghiệm thu, hóa đơn gắn hồ sơ đã hủy (sai lệch); hóa đơn khác giá trị / VAT hồ sơ, hồ sơ đã xác nhận chưa có hóa đơn, nghiệm thu đã duyệt chưa vào hồ sơ (cần xử lý); hóa đơn chưa gắn hồ sơ, nghiệm thu chờ duyệt (lưu ý). Chỉ đọc, không thay đổi số liệu.

## 25. Biên bản thanh lý hợp đồng, lịch sử kết quả đấu thầu (V046)

**Thanh lý:** hợp đồng → lập quyết toán (nháp) → *Biên bản thanh lý*: bổ sung địa điểm, đại diện hai bên, thỏa thuận khác → lưu lần đầu cấp số BBTL → *In biên bản thanh lý* (ghi *dự thảo* khi quyết toán chưa duyệt). Quyết toán được duyệt → thanh lý APPROVED, hợp đồng LIQUIDATED, số BBTL được cấp nếu chưa có; số liệu biên bản lấy từ quyết toán (giá trị nghiệm thu, đã thanh toán, giữ lại bảo hành) và công nợ hoàn trả bảo hành. Bên A là bên giao việc: công ty với hợp đồng chi phí (thầu phụ, cung cấp, dịch vụ, thuê thiết bị), chủ đầu tư với hợp đồng doanh thu.

**Đấu thầu:** mỗi lần gói thầu đổi trạng thái (tạo, trình giá, duyệt giá, nộp, mở thầu, kết quả, hủy) máy chủ ghi một dòng `tnd.TenderStatusHistory` trong cùng câu lệnh → khung *Diễn biến gói thầu*. *Lịch sử kết quả* đọc các gói đã kết thúc trong kỳ (theo ngày kết quả) cùng đối thủ đã ghi nhận → tỷ lệ trúng, chênh lệch giá với đơn vị trúng, thống kê theo chủ đầu tư và đối thủ. Không thay đổi luồng duyệt giá dự thầu hiện có.

## 27. Hóa đơn bán ra: dòng hàng, điều chỉnh / thay thế, bảng kê thuế GTGT đầu ra (V048)

**Dòng hàng:** người dùng nhập từng dòng → máy chủ tính thuế từng dòng (5 / 8 / 10 %: làm tròn đến đồng, nửa đồng làm tròn ra xa 0; 0 / KCT / KKKNT: 0; *Khác*: số nhập) → tiền hàng, thuế ở đầu hóa đơn = tổng dòng. Hóa đơn cũ (trước V048) có một dòng tạo khi nâng cấp.

**Điều chỉnh** (hóa đơn gốc đã ghi sổ) → nháp với khách hàng / dự án / hợp đồng / hồ sơ của gốc, số chênh lệch có dấu, lý do bắt buộc → ghi sổ:
- *Theo hợp đồng chủ đầu tư:* không đổi công nợ (công nợ theo hồ sơ thanh toán); tăng bị chặn bởi giá trị hồ sơ / hợp đồng; giảm làm tăng phần còn được xuất.
- *Bán khác:* tăng → công nợ mới `AR_INVOICE` + doanh thu tăng; giảm → giảm số tiền công nợ của hóa đơn gốc (không thấp hơn số đã thu – nếu đã thu nhiều hơn thì lập phiếu hoàn trả trước) + doanh thu âm.
- Tổng gốc + các điều chỉnh đã ghi sổ không âm. Hủy điều chỉnh đã ghi sổ đảo lại đúng các bút toán đó (giảm: trả lại công nợ gốc).

**Thay thế** (gốc đã ghi sổ, chưa có điều chỉnh ghi sổ, chưa có hóa đơn thay thế khác) → nháp chép dòng của gốc → ghi sổ trong một giao dịch: gốc → *Đã bị thay thế*; bán khác: hủy công nợ gốc (từ chối nếu đã thu tiền – khi đó dùng điều chỉnh), đảo doanh thu gốc, tạo công nợ + doanh thu theo hóa đơn thay thế; hợp đồng: giới hạn chỉ tính hóa đơn thay thế. Hóa đơn thay thế đã ghi sổ không hủy được (sửa tiếp bằng điều chỉnh hoặc thay thế khác).

**Bảng kê thuế GTGT đầu ra:** chọn kỳ (≤ 1 năm) → hóa đơn trạng thái *Đã ghi sổ* có ngày hóa đơn trong kỳ, trong phạm vi dự án của người dùng → nhóm theo thuế suất, cộng nhóm và tổng; hóa đơn điều chỉnh ghi số có dấu với ghi chú hóa đơn gốc; hóa đơn hủy và hóa đơn đã bị thay thế không đưa vào. Dùng đối chiếu khi lập tờ khai 01/GTGT; việc phát hành / điều chỉnh hóa đơn điện tử với cơ quan thuế thực hiện ngoài hệ thống.

## 28. Bảo lãnh dự thầu, sao kê .xls / MT940, kết nối API ngân hàng (V049)

**Bảo lãnh dự thầu:** người phụ trách gói thầu ghi thư bảo lãnh ngân hàng phát hành (trước hạn nộp thầu) → `ctr.Guarantee` loại BID gắn `TenderPackageId` → hiện trong sổ bảo lãnh và trên gói thầu → tác vụ nhắc hạn (30 / 7 ngày / quá hạn) gửi người phụ trách gói và người ghi → khi có kết quả: trúng – nhận lại thư bảo lãnh dự thầu, bảo lãnh thực hiện hợp đồng ghi trên hợp đồng chủ đầu tư; trượt / hủy – nhận lại thư, *Giải tỏa*. Gói đã đóng mà còn bảo lãnh hiệu lực → cảnh báo trên gói và trên bảo lãnh. Không sinh bút toán.

**Sao kê từ tệp:** tệp → nhận dạng theo đuôi và nội dung (Excel 2007+ / Excel 97-2003 / HTML / XML 2003 / văn bản tab / CSV / MT940) → MT940: kiểm tra tài khoản + loại tiền, mỗi dòng :61: + :86: thành một giao dịch (đối ứng, nội dung lấy từ trường con), số dư cộng dồn từ :60F:, so với :62F: → cùng bước loại trùng, kiểm tra số dư, nhập, tự ghép như V041 / V043; ghi `Format`.

**Kết nối API ngân hàng:** quản trị tích hợp cấu hình (khóa mã hóa) → kế toán bấm *Lấy sao kê ngay* hoặc tác vụ nền 15 phút kiểm tra kết nối đến hạn → ghi lần lấy `RUNNING` → giải mã khóa ngay trước khi gọi, gọi cổng ngân hàng (https, chính sách gọi ra ngoài, nhiều trang) → kiểm tra tài khoản, loại tiền, ngày, số tiền → trong một giao dịch CSDL: khóa tài khoản, loại trùng, nhập sao kê `format = API`, tự ghép → lần lấy `OK` / `NO_NEW`, cập nhật kết nối; mọi lỗi → `FAILED` + lời nhắn ngắn (không khóa, không nội dung phản hồi), không nhập dòng nào. Lấy sao kê không làm đổi số dư sổ sách: tiền chỉ ghi qua phiếu thu / chi như trước.

## 26. Tài sản: vị trí kho, hợp đồng, thanh lý, kiểm kê (V047)

**Vòng đời:** thêm tài sản (gắn hợp đồng mua / thuê, chọn kho nhận) → `RECEIVE` vào kho → *Chuyển kho* (`TRANSFER`) khi không điều động → *Điều động* tới dự án: rời kho (`CurrentWarehouseId` = NULL) → *Thu hồi* chọn kho nhận (`RETURN`) hoặc không về kho. Ngày nhập / chuyển không được trước lần di chuyển gần nhất.

**Khấu hao:** tính khi đọc, đường thẳng theo tháng tròn từ ngày mua: (nguyên giá − giá trị thu hồi ước tính) × tháng / thời gian sử dụng, tối đa bằng nguyên giá − giá trị thu hồi ước tính; tài sản thuê không khấu hao. Đây là số tham khảo trên hồ sơ tài sản, không phải sổ khấu hao kế toán.

**Thanh lý:** chỉ khi không điều động → chọn hình thức (sở hữu: bán / hủy / chuyển giao / mất; thuê: trả bên cho thuê), bên mua (bắt buộc khi bán), giá trị thu hồi, chi phí → máy chủ cấp số TLTS, chốt nguyên giá, hao mòn, giá trị còn lại tại ngày thanh lý, lãi / lỗ = thu hồi − chi phí − giá trị còn lại; tài sản chuyển DISPOSED, rời kho. Không tự hạch toán: kế toán ghi sổ theo biên bản (02-TSCĐ) – tiền bán thu bằng phiếu thu / hóa đơn bán ra như thường lệ.

**Kiểm kê:** lập biên bản theo phạm vi (toàn công ty / kho / dự án) → máy chủ chốt danh sách tài sản đang dùng và nơi / tình trạng theo sổ → ban kiểm kê ghi từng tài sản *Có mặt / Không tìm thấy / Ở nơi khác* + tình trạng thực tế → hoàn thành khi kiểm hết (kết luận) → in 05-TSCĐ. Kiểm kê không tự sửa tài sản: chênh lệch được xử lý bằng thao tác thường (chuyển kho, đổi tình trạng, thanh lý *mất*) sau khi xem xét.

## 29. Phân bổ theo tỷ lệ, kiểm kê quỹ ngoại tệ, nhắc lịch kiểm kê (V050)

**Phân bổ theo tỷ lệ:** phiếu chi khác đã ghi sổ (phí NH, lãi vay, thuế, lương, chi khác) → *Phân bổ cho dự án* → chọn căn cứ + số tiền (+ kỳ) → máy chủ lấy trọng số của các dự án trong phạm vi (tỷ lệ tự nhập; tổng phát sinh chi phí / doanh thu trong sổ cái dự án của kỳ, không tính phiếu chi khác; giá trị hợp đồng của dự án đang mở) → bỏ dự án trọng số 0 → chia theo phần dư lớn nhất (tổng đúng bằng số tiền) → người dùng xem / sửa → lưu như phân bổ thường (sổ cái dự án ghi theo số tiền; đảo bút toán cũ khi sửa) kèm cách phân bổ, kỳ và tỷ lệ.

**Kiểm kê quỹ ngoại tệ:** quỹ có loại tiền khác VND → biên bản lấy loại tiền theo quỹ, bắt buộc tỷ giá → số dư sổ, thực tế, chênh lệch tính theo nguyên tệ; số quy ra VND = nguyên tệ × tỷ giá, làm tròn đồng → xử lý thừa / thiếu bằng phiếu thu / chi theo nguyên tệ như quỹ VND → in mẫu 08b-TT.

**Nhắc lịch kiểm kê:** đặt lịch cho quỹ (tháng / quý / năm, người phụ trách, hiệu lực từ) → tác vụ hệ thống 12 giờ một lần, từng công ty: với mỗi lịch bật, tính kỳ cần kiểm kê gần nhất (cuối kỳ ≤ hôm nay + 2 ngày, không trước ngày hiệu lực / ngày mở quỹ) → đã có biên bản từ cuối kỳ − 4 ngày thì bỏ qua → *đến hạn* hoặc *quá hạn* (sau cuối kỳ + 5 ngày) → gửi thông báo một lần cho mỗi mức → ghi kỳ + mức đã nhắc. Đổi tần suất hoặc ngày hiệu lực thì đặt lại trạng thái nhắc. Trang kiểm kê hiện cùng trạng thái này cho từng quỹ.

## 30. Khấu hao theo kỳ, thanh lý gắn phiếu thu / chi, xử lý chênh lệch kiểm kê (V051)

**Trích khấu hao:** sau khi kỳ kế toán kết thúc (chưa khóa sổ) → *Trích khấu hao* → máy chủ lấy tài sản sở hữu có nguyên giá > giá trị thu hồi, thời gian sử dụng > 0, mua trước cuối kỳ, còn dùng hoặc thanh lý trong kỳ → khấu hao kỳ = lũy kế đến min(cuối kỳ, ngày thanh lý) (đường thẳng, tháng tròn, làm tròn đồng) − lũy kế các lần trích trước (kỳ bỏ sót được trích bù) → nếu phân bổ dự án: chia phần nguyên của số tiền theo số ngày điều động trong kỳ của từng dự án trên tổng số ngày trong kỳ (phần dư lớn nhất), ngày không điều động không phân bổ → ghi lần trích, dòng tài sản, dòng dự án và bút toán chi phí phát sinh `EQUIPMENT_DEPRECIATION` ngày cuối kỳ trong một giao dịch → nhật ký `DEPRECIATE`. Mỗi kỳ một lần (khóa theo công ty), phải theo thứ tự; sau khi trích, ngày thanh lý phải sau cuối kỳ đã trích.

**Hủy lần trích:** chỉ lần mới nhất, kỳ chưa khóa → bút toán đảo ngày hôm nay (kỳ hôm nay phải mở) → lần trích `CANCELLED`, có thể trích lại.

**Thanh lý:** biên bản thanh lý hiển thị định khoản gợi ý (214/211 hao mòn, 811 hoặc 1381 (mất)/211 giá trị còn lại, 111·112·131/711 thu thanh lý, 811/111·112·331 chi phí; trả bên cho thuê không định khoản) để nhập vào phần mềm kế toán. Tiền thu / chi thật đi qua phiếu thu khác (`ASSET_SALE`) / phiếu chi khác (`OTHER_OUT`) gắn biên bản: khóa biên bản → kiểm tra số còn lại → ghi sổ tài khoản / quỹ như phiếu thường; hủy phiếu thì số đó trở lại chưa thu / chi.

**Xử lý chênh lệch kiểm kê:** biên bản đã hoàn thành → từng tài sản có chênh lệch → *Xử lý*: chuyển kho (ở nơi khác; kèm đổi tình trạng nếu khác sổ), đổi tình trạng (tình trạng thủ công), thanh lý hình thức mất (không tìm thấy, tài sản sở hữu – lập biên bản thanh lý ngày hôm nay) hoặc không điều chỉnh (ghi lý do) → thao tác tài sản và đánh dấu dòng trong một giao dịch → nhật ký `RESOLVE_LINE`.

**Bảng kê GTGT đầu ra:** *Tải CSV* tạo tệp ngay trên trình duyệt từ dữ liệu đang xem (không gọi thêm máy chủ); ô bắt đầu bằng `= + - @` được thêm dấu `'` để Excel không chạy công thức.

## 31. Kết nối SePay – webhook + lấy bù (V052)

**Cài đặt:** *Đối chiếu sao kê → Kết nối API ngân hàng* → chọn tài khoản VND → chuẩn *SePay* → dán API Token (my.sepay.vn → Cấu hình công ty → API Access) → bật → *Lưu kết nối* → *Tạo khóa webhook* (khóa hiện một lần) → trong SePay: Webhooks → Thêm webhook, sự kiện “Cả hai”, chọn tài khoản, URL `https://<máy chủ Conbase>/api/integrations/sepay/webhook`, xác thực “API Key”, dán khóa. Nên đặt *Tự động lấy mỗi* (ví dụ 60 phút) để lấy bù.

**Webhook:** SePay gửi `POST` → Conbase băm khóa trong `Authorization: Apikey …` → tìm kết nối (không thấy → 401, không ghi gì) → chạy dưới danh tính hệ thống của công ty kết nối → kiểm tra kết nối bật, nội dung (id, ngày, chiều, số tiền nguyên đồng), đúng số tài khoản / tài khoản ảo, VND, ngày hợp lệ (sai → ghi lịch sử `REJECTED`, trả lỗi) → trong một giao dịch: khóa tài khoản như khi nhập sao kê, bỏ trùng (cùng mã SePay; hoặc cùng số tham chiếu / cùng dòng với sao kê đã nhập từ tệp hay API) → nối dòng vào sao kê `WEBHOOK` của ngày (tạo nếu chưa có) → tự ghép (theo tham chiếu, rồi ngày + số tiền duy nhất) → ghi lịch sử `ACCEPTED` / `DUPLICATE` + nhật ký kiểm toán → trả `{"success": true}`. Dòng chưa ghép chờ kế toán xử lý ở trang sao kê như mọi dòng khác (ghi phiếu thu / chi từ dòng, ghép tay, bỏ qua).

**Lấy bù:** *Lấy sao kê ngay* hoặc lịch → API v1 `transactions/list` theo số tài khoản, từ ngày sao kê gần nhất trừ số ngày lấy lùi → giao dịch đã có (cùng mã SePay) bị bỏ qua → phần còn lại thành sao kê `API` và tự ghép. Webhook đến muộn cho giao dịch đã lấy bù là `DUPLICATE`.

**Khóa:** *Tạo khóa mới* thay khóa (khóa cũ bị từ chối ngay); *Thu hồi khóa* → mọi webhook 401 tới khi tạo khóa mới; đổi kết nối sang chuẩn khác → khóa bị xóa.

**HMAC-SHA256 (V082, mặc định trên giao diện):** chọn *HMAC-SHA256 (khuyến nghị)* → *Tạo khóa webhook* → Conbase hiện **một lần** URL riêng của kết nối và Secret Key → trong SePay: URL = URL riêng, Bảo mật = HMAC-SHA256, Secret Key = khóa vừa tạo. Mỗi webhook: mã trong URL (băm SHA-256) → tìm kết nối HMAC (không thấy → 401, không ghi gì) → giải mã Secret Key → kiểm `X-SePay-Timestamp` lệch ≤ 5 phút và `X-SePay-Signature` = `sha256=` HMAC của `"{timestamp}.{thân gốc}"` (sai → 401, lịch sử `REJECTED` ghi lý do: thiếu chữ ký / hết hạn / không khớp) → các bước như webhook API Key. Phát lại cùng yêu cầu trong 5 phút vẫn chỉ là `DUPLICATE` nhờ mã giao dịch SePay. So với API Key: phát hiện nội dung bị sửa trên đường truyền và chống phát lại yêu cầu cũ; đổi lại Conbase phải giữ Secret Key ở dạng mã hóa (giải mã được) thay vì chỉ băm.

**Phản hồi & gửi lại của SePay (đối chiếu developer.sepay.vn):** SePay coi là thành công khi nhận `200/201` kèm `{"success": true}` trong 30 giây; chỉ tự gửi lại khi không kết nối được / quá thời gian, hoặc khi bật *Tự động gửi lại khi server trả lỗi* và nhận mã ngoài 200–299 (tối đa 7 lần trong ~33 phút). Vì vậy giao dịch trùng vẫn trả `200 success:true`. Webhook lỡ quá thời gian đó được *Lấy bù* qua API giao dịch – nên luôn đặt lịch lấy bù.

## 32. Sổ cái kế toán TT99 + định khoản tự động (V053)

**Thiết lập (một lần mỗi công ty, `fin.gl.setup`):** *Thiết lập kế toán* → *Nạp hệ thống tài khoản TT99* → rà soát / sửa tài khoản và *Tài khoản định khoản* (37 vai trò, mỗi vai trò có tài khoản mặc định) → chọn ngày bắt đầu → *Xem trước*. Xem trước chạy toàn bộ quy tắc trên chứng từ từ ngày bắt đầu **mà không ghi gì**: số bút toán / bút toán đảo, tổng Nợ = Có theo nguồn và theo tài khoản, chứng từ không định khoản được, bút toán rơi vào kỳ đã khóa, bảng đối chiếu. Khi không còn vấn đề và đã đồng ý → *Bật và định khoản* (`confirm: true`): một lần chạy `HISTORY` ghi bút toán cho mọi chứng từ từ ngày bắt đầu (chứng từ đã hủy: bút toán gốc + bút toán đảo ngày hủy), rồi bật tự động. Không bao giờ tự chạy khi migrate. Trên production: chỉ bật theo kế hoạch được duyệt, sau khi sao lưu và xem trước.

**Tự động:** mỗi 5 phút (`GlPostingScheduler`, chạy khi `Jobs__Enabled` bật; bắt đầu 3 phút sau khởi động) mỗi công ty đã bật được định khoản chứng từ mới ghi sổ và chứng từ mới hủy (bút toán đảo). Mỗi chứng từ / lần hủy chỉ một bút toán (khóa nguồn duy nhất) nên chạy lại không trùng; *Định khoản ngay* (`fin.gl.manage`) làm tương tự khi cần số liệu tức thì. Chứng từ trước ngày bắt đầu không định khoản – nhập *Số dư đầu kỳ* (gợi ý từ số dư tiền và tồn kho; đối ứng vai trò `OPENING_OFFSET`, mặc định 4211, cần rà soát).

**Quy tắc theo chứng từ** (cột là vai trò → tài khoản mặc định; kế toán trưởng đổi được ở *Tài khoản định khoản*):
| Chứng từ | Nợ | Có |
|---|---|---|
| Hóa đơn bán ra không theo hợp đồng | 131 | 5112, 33311 |
| Hóa đơn bán ra theo hợp đồng | 131 | 33311 (giá trị khối lượng đi theo hồ sơ thanh toán) |
| Hồ sơ thanh toán chủ đầu tư đã xác nhận | 131 (giá trị − khấu trừ − phần CĐT cắt giảm), 5112 (khấu trừ + phần cắt giảm) | 337 (giá trị khối lượng) |
| Nghiệm thu doanh thu (sổ chi phí dự án) | 337 | 5112 |
| Nghiệm thu thầu phụ (sổ chi phí dự án) | 154 | 335 |
| Hồ sơ thanh toán thầu phụ đã xác nhận | 335 (giá trị khối lượng), 1331 | 331 (giá trị − khấu trừ + VAT), 154 (khấu trừ) |
| Hóa đơn mua vào có đơn hàng / không đơn hàng | 3388 hàng về chưa có hóa đơn hoặc 154 / 6428, 1331 | 331 |
| Phiếu chi phí đã duyệt | 154 (dự án) / 6428, 1331 | 331 |
| Phiếu chi (lệnh chi đã xác nhận) | 331 | 1121 / 1111 |
| Phiếu thu; phân bổ sau; hoàn trả | 1121 / 1111 | 131 (khách chưa rõ: 3388) |
| Phiếu thu khác | 1121 / 1111 | lãi 515, vay 3411, góp vốn 4111, hoàn ký quỹ 244, hoàn thuế 1331, thanh lý / thu khác 711, thừa quỹ 3381 |
| Phiếu chi khác | phí ngân hàng 6427, trả vay 3411, nộp thuế 3338, lương 334, ký quỹ 244, chi khác 811, thiếu quỹ 1381 | 1121 / 1111 (chuyển nội bộ: tài khoản nhận / tài khoản chi) |
| Giao dịch ngân hàng nhập tay (không phiếu) | tiền / 1388 | 3388 / tiền (tài khoản treo, kế toán xử lý) |
| Phiếu kho theo giá bình quân | nhập 152, xuất cho dự án 154 | 3388 / 152 (chuyển kho không định khoản) |
| Lần trích khấu hao | 154 (phần dự án), 6424 | 2141 |
| Chi phí máy, nhân công, phiếu chi khác phân bổ dự án (sổ chi phí dự án) | 154 | 335 / 334 / tài khoản của phiếu |

Chứng từ ngoại tệ quy đổi theo tỷ giá ngày chứng từ (V057); chuyển tiền khác loại tiền (V058, E16). Không tự định khoản (ghi *Chứng từ chưa định khoản*): chứng từ nhiều loại tiền, phiếu chi / thu có loại tiền công nợ khác loại tiền tài khoản, phiếu nhập kho ngoại tệ ghi sổ trước V057. Công ty nạp hệ thống tài khoản sau E17: chi phí dở dang theo khoản mục 1541–1548 thay vì 154.

**Đối chiếu:** *Đối chiếu* so số dư sổ cái với số dư nghiệp vụ (tiền từng tài khoản, phải thu, phải trả, tồn kho). Chênh lệch được tách thành các phần đã biết – số dư đầu khai báo trên tài khoản, giao dịch trước ngày bắt đầu, bút toán số dư đầu kỳ / thủ công; với phải thu: giữ lại bảo hành chưa thu, tạm ứng chưa thu hồi, VAT hồ sơ thanh toán chưa xuất hóa đơn, tiền khách trả chưa phân bổ, công nợ khác nhập tay; phải trả: bảo hành, tạm ứng, công nợ khác – và phần **chưa giải thích**. Số liệu chỉ dùng được khi phần chưa giải thích = 0 (dữ liệu thử: 538 bút toán + 48 đảo, Nợ = Có, không vấn đề, chưa giải thích = 0 trừ quỹ ngoại tệ).

**Thủ công:** *Lập bút toán* (MANUAL) / *Số dư đầu kỳ* (OPENING) – phải cân, tài khoản chi tiết đang dùng, kỳ chưa khóa. Sai thì *Đảo bút toán*. Bút toán tự động không sửa / đảo tay: hủy chứng từ gốc sẽ tự sinh bút toán đảo. *Tạm dừng định khoản tự động* giữ nguyên bút toán; bật lại tiếp tục từ ngày bắt đầu cũ (chứng từ chưa có bút toán được bổ sung).

**Báo cáo:** *Cân đối phát sinh* (đầu kỳ, phát sinh, cuối kỳ theo cấp tài khoản – luôn kiểm tra tổng Nợ = tổng Có) và *Sổ cái tài khoản* (theo đối tượng / dự án), bấm từng dòng mở bút toán và chứng từ gốc.

## 33. Kết chuyển cuối kỳ và báo cáo tài chính B01 / B02 / B03 (V054)

**Chuẩn bị:** công ty đã bật sổ cái (V053) và gán 6 vai trò kết chuyển (*Nạp hệ thống tài khoản TT99* gán tự động cho công ty đã có hệ thống tài khoản). Chứng từ chưa định khoản được và chênh lệch đối chiếu chưa giải thích phải xử lý trước – màn hình kết chuyển cảnh báo khi còn.

**Kết chuyển (`fin.gl.manage`):** *Kết chuyển cuối kỳ* → ngày kết chuyển (không ở tương lai) → *Xem trước*. Máy chủ lấy số dư sổ cái tại ngày đó (gồm cả các lần kết chuyển trước nên kết chuyển lại cùng ngày chỉ xử lý phần phát sinh thêm) và lập theo thứ tự:
1. **COGS** – giá vốn công trình: Nợ 632 (theo dự án) / Có 154 của dự án (chia theo các số dư 154 của dự án, giữ đối tượng). Gợi ý toàn bộ dở dang của dự án có doanh thu trong kỳ; kế toán sửa theo khối lượng nghiệm thu, không vượt dở dang.
2. **VAT** – khấu trừ: Nợ 33311 / Có 1331, số nhỏ hơn giữa đầu vào và đầu ra (có thể tắt).
3. **CIT** – thuế TNDN: Nợ 8211 / Có 3334; gợi ý 20% lợi nhuận kế toán trước thuế dương, kế toán nhập số khác hoặc 0.
4. **PL** – kết chuyển doanh thu, thu nhập, chi phí (loại 5–8, trừ 621/622/623/627/631) sang 911, từng đối tượng / dự án.
5. **RESULT** – 911 sang 4212 (lãi bên Có, lỗ bên Nợ).
6. **CARRY** – chỉ khi ngày cuối năm tài chính (mặc định 31/12; V074 cho chọn tháng bắt đầu năm tài chính) và được chọn: 4212 sang 4211, ghi ngày đầu năm tài chính sau.

Điều kiện chặn: 621–631 còn số dư (trừ 631 khi công ty dùng kiểm kê định kỳ), không có gì để kết chuyển, bút toán rơi vào kỳ đã khóa, đã có lần kết chuyển ngày sau. *Ghi kết chuyển* (`confirm: true`) định khoản chứng từ mới trước, rồi khóa công ty, tính lại và ghi `gl.Closing` + các bút toán trong một giao dịch. Hủy: chỉ lần mới nhất, bắt buộc lý do, bút toán đảo cùng ngày từng bút toán; kết chuyển lại sau đó bình thường.

**Báo cáo (`fin.gl.view`):** *Báo cáo tài chính*:
- **B01-DN** tại ngày: số dư từng tài khoản (tài khoản lưỡng tính 131 / 331 tách theo đối tượng) xếp vào chỉ tiêu theo tiền tố dài nhất; loại 5–9 chưa kết chuyển tạm vào 421b kèm cảnh báo, nên 270 = 440 luôn kiểm tra được. Cột đầu năm = 31/12 năm trước + bút toán số dư đầu kỳ ngày 01/01.
- **B02-DN** kỳ: phát sinh theo tính chất (511 Có − Nợ, 632 Nợ − Có…), bỏ bút toán chuyển sang 911 / 421 nhưng giữ giá vốn và thuế do kết chuyển ghi; so với cùng kỳ năm trước.
- **B03-DN** trực tiếp: tiền ròng của từng bút toán (111 / 112 / 113 / 1281) chia cho tài khoản đối ứng → chỉ tiêu; bút toán số dư đầu kỳ là số dư (chỉ tiêu 60), không phải dòng tiền; kiểm tra 70 = số dư tiền trên sổ cái.

Mỗi báo cáo có *Kiểm tra số liệu*, cảnh báo, cột cách lấy số; *Tải CSV* và *In* (A4, chỗ ký). Báo cáo chỉ đọc sổ cái – không ghi gì. Số liệu là bản lập để kế toán trưởng đối chiếu với TT99/2025 trước khi ký, nộp; XML nộp thuế chỉ làm khi có XSD / mẫu chính thức.

## 34. Tờ khai thuế: 01/GTGT, thuế TNDN tạm nộp quý, quyết toán 03/TNDN (V055)

**Chuẩn bị:** sổ cái đã bật (V053) và chứng từ đã định khoản đầy đủ; hóa đơn bán ra đã phát hành (V038/V048). Nếu sổ cái đang bật, mỗi lần lập / lưu / chốt tờ khai máy chủ định khoản chứng từ mới trước khi tính.

**01/GTGT (`fin.gl.manage`):** *Tờ khai thuế* → loại 01/GTGT, kê khai theo quý hoặc tháng (một kỳ không thể vừa theo tháng vừa theo quý), kỳ đã bắt đầu → *Lập bản nháp*. Máy chủ tính:
1. Bán ra: tổng hóa đơn bán ra đã phát hành trong kỳ theo thuế suất → [26] KCT, [29] 0%, [30]/[31] 5%, [32]/[33] 10% và 8%, [32a] KKKNT; [27], [28], [34], [35] theo công thức. Số được giảm của hóa đơn 8% hiện thành dòng ghi nhớ.
2. Mua vào: [24] = phát sinh Nợ − Có các TK 133 trong kỳ (không gồm số dư đầu kỳ, kết chuyển); [23] = giá trị chưa thuế của chứng từ gốc của các bút toán đó (bút toán đảo mang dấu âm); [25] = [24] trừ khi kế toán nhập khác.
3. [22] = [43] của tờ khai kỳ liền trước đã chốt (hoặc kế toán nhập); [36] = [35] − [25]; [40a] / [41] = [36] − [22] + [37] − [38] − [39a] (dương / âm); [40] = [40a] − [40b]; [43] = [41] − [42].
4. Kiểm tra: thuế đầu ra bảng kê = Có − Nợ TK 33311 (không gồm kết chuyển); bảng kê đầu vào = phát sinh TK 133. Cảnh báo: sổ cái tắt / bắt đầu sau kỳ, chứng từ chưa định khoản, hóa đơn KHAC / 8%, bút toán thủ công có thuế đầu vào, thiếu tờ khai kỳ trước, công trình ngoại tỉnh ([39a]).

**Thuế TNDN:** *Thuế TNDN tạm nộp quý* – T1 = B02-DN mã 50 từ 01/01 đến hết quý; T6 = T1 + điều chỉnh tăng − giảm − miễn thuế − lỗ chuyển (không âm); T8 = T6 × thuế suất; T9 = tổng số tạm nộp (T10) của các quý trước đã chốt trong năm; T10 = T8 − T9 (không âm). *03/TNDN* – A1 = B02 mã 50 cả năm; B1 = B2…B7, B8 = B9…B11, B12 = A1 + B1 − B8, B13 = B12 − B14, C1 = B13, C4 = C1 − C2 − C3 (không âm), C6 = C4 − C5; X2 = C6 × thuế suất, X4 = X2 − X3, X5 = tổng tạm nộp 4 quý đã chốt (hoặc nhập theo chứng từ nộp tiền), X6 / X7 = còn phải nộp / nộp thừa, X8 = phần tạm nộp thiếu so với 80%. Kiểm tra: B02 mã 51 (chi phí thuế TNDN đã kết chuyển) = X4.

**Lưu, chốt, bổ sung, hủy:** bản nháp tính lại theo dữ liệu mỗi lần mở; *Lưu và tính lại* ghi các số nhập tay (để trống = số tính). *Chốt* (kỳ đã kết thúc) tính lại lần cuối rồi lưu toàn bộ số liệu, không sửa được nữa; nếu sau đó dữ liệu thay đổi, trang tờ khai cảnh báo số tính lại. Sai sót → *Lập tờ khai bổ sung* (bổ sung lần 1, 2… lấy lại số nhập tay của bản trước, tính theo dữ liệu hiện tại). Hủy (bắt buộc lý do) dùng cho bản nháp hoặc tờ khai chốt nhầm chưa nộp, chỉ khi không có bản bổ sung sau nó; tờ khai đã hủy vẫn lưu.

**Nộp:** *Tải CSV* / *In* → kế toán nhập số liệu vào HTKK / Thuế điện tử, ký số và nộp. Conbase không gửi dữ liệu cho cơ quan thuế.

## 35. Hoàn thiện cuối kỳ: kết chuyển 621–627, lãi vay, phân loại dài hạn, 01/KHBS, phụ lục giảm thuế (V056)

**Kết chuyển:** nếu công ty hạch toán chi phí vào 621/622/623/627, lần kết chuyển cuối kỳ tự thêm bước đầu tiên *Kết chuyển chi phí sản xuất sang 154*: số dư từng tài khoản theo dự án / đối tượng chuyển sang tài khoản 154 (tài khoản chi phí dở dang đang gán, hoặc tài khoản 154 đầu tiên) – sau đó bước giá vốn thấy đủ chi phí của dự án. Công ty chọn **kiểm kê định kỳ** (V074 – E18): bước này chuyển dở dang đầu kỳ 154x và 621–627 sang 631 (vai trò `PERIODIC_COST`), giá vốn lấy từ 631, bước `WIPEND` đưa phần còn lại 631 về 154 (dở dang cuối kỳ). Công ty kê khai thường xuyên mà 631 có số dư vẫn bị chặn – kết chuyển thủ công.

**Năm tài chính (V074 – E20):** `gl.Setting.FiscalYearStartMonth` quyết định ngày bắt đầu mặc định của kết chuyển (đầu năm tài chính), ngày được phép kết chuyển lợi nhuận sang lũy kế (cuối năm tài chính), cột số đầu năm của B01 và kỳ tờ khai TNDN (quý tính từ tháng đầu năm tài chính). Tờ khai GTGT vẫn theo tháng / quý dương lịch.

**Giá vốn (V074 – E21):** `cogsBasis = RATIO` gợi ý giá vốn = doanh thu ghi nhận trong kỳ (theo khối lượng nghiệm thu đã xuất hóa đơn) × ngân sách chi phí ÷ giá trị hợp đồng (`prj.Project.BudgetAmount` / `ContractValue`), tối đa bằng dở dang.

**B02 chỉ tiêu 23:** *Nạp hệ thống tài khoản TT99* thêm 6351 *Chi phí lãi vay*, 6358 *Chi phí tài chính khác* và gán vai trò *Chi phí lãi vay* cho 6351. Chỉ tiêu 23 = phát sinh Nợ − Có tài khoản đó trong kỳ (không gồm kết chuyển). Chưa gán → cảnh báo.

**B01 phân loại dài hạn (`fin.gl.manage`):** *Báo cáo tài chính* → B01 → *Phân loại dài hạn tại ngày …* → nhập phần còn thời hạn trên 12 tháng của từng chỉ tiêu ngắn hạn (không vượt số dư) → *Lưu phân loại*. B01 của ngày đó (và cột *Số đầu năm* của năm sau, nếu lưu cho ngày 31/12) chuyển số này sang chỉ tiêu dài hạn tương ứng. Số dư giảm sau khi lưu → B01 chỉ chuyển phần còn có và cảnh báo.

**Tờ khai bổ sung:** khi lập *bổ sung lần n*, trang tờ khai so với tờ khai đã chốt gần nhất của kỳ: chỉ tiêu nào đổi (số đã kê khai → số điều chỉnh), số thuế phải nộp tăng / giảm, thay đổi [43]; hạn nộp kỳ đó (GTGT tháng: ngày 20 tháng sau; quý: ngày cuối tháng đầu quý sau; TNDN quý: ngày 30 tháng đầu quý sau; 03/TNDN: ngày cuối tháng thứ 3 sau năm – dời sang thứ Hai nếu rơi vào cuối tuần) và tiền chậm nộp ước tính = số thuế tăng × 0,03% × số ngày từ sau hạn nộp đến ngày chốt bản bổ sung (bản nháp: hôm nay). Kế toán kê khai 01/KHBS trên HTKK theo số này sau khi kiểm tra.

**Phụ lục giảm thuế GTGT:** tờ khai 01/GTGT liệt kê từng dòng hóa đơn bán ra thuế suất 8% trong kỳ (hóa đơn, người mua, hàng hóa, giá trị, thuế 8%, thuế được giảm 2%) → *Tải CSV* để lập phụ lục trên HTKK.

## 36. Ngoại tệ: tỷ giá, quy đổi khi định khoản, đánh giá lại cuối kỳ (V057)

**Tỷ giá (`fin.gl.manage`):** *Sổ sách kế toán → Tỷ giá & ngoại tệ* → chọn loại tiền, ngày, tỷ giá → *Lưu tỷ giá* (nhập lại cùng ngày thay tỷ giá cũ; nhật ký kiểm toán RATE_SET / RATE_DELETE).

**Định khoản:** chứng từ có loại tiền khác VND (hóa đơn bán ra / mua vào, hồ sơ thanh toán, phiếu thu / chi qua tài khoản ngoại tệ, giao dịch ngân hàng, phiếu thu / chi khác, sổ dự án) được quy đổi theo tỷ giá gần nhất không quá 31 ngày trước ngày chứng từ: mỗi số tiền × tỷ giá làm tròn đồng, phần lệch làm tròn dồn vào dòng phi tiền tệ lớn nhất để bút toán cân. Dòng tiền / công nợ / vay / ký quỹ giữ loại tiền và số nguyên tệ. Thiếu tỷ giá → cảnh báo *Thiếu tỷ giá* (`FX_RATE_MISSING`), chứng từ chờ đến lần chạy sau. Bút toán đảo đảo cả số nguyên tệ.

**Bút toán thủ công / số dư đầu kỳ:** dòng có *Mã ngoại tệ* + *Số nguyên tệ* (dương, cùng bên với số VND); *Lấy gợi ý tiền và kho* thêm tài khoản ngân hàng ngoại tệ (số dư nguyên tệ × tỷ giá ngày gợi ý) – tài khoản chưa có tỷ giá được liệt kê để kế toán nhập tay.

**Đối chiếu ngân hàng:** tài khoản ngoại tệ so số dư sổ cái và sổ tiền gửi theo nguyên tệ.

**Kết chuyển cuối kỳ:** bước đầu tiên *Đánh giá lại số dư ngoại tệ* (bỏ được bằng ô *Đánh giá lại…*): với mỗi (tài khoản, đối tượng, tài khoản ngân hàng, loại tiền) có nguyên tệ, chênh lệch = nguyên tệ × tỷ giá ngày kết chuyển (làm tròn đồng) − giá trị ghi sổ; số dư nguyên tệ đã về 0 mà còn giá trị VND là chênh lệch đã thực hiện. Một bút toán: dòng điều chỉnh từng khoản (loại tiền, nguyên tệ 0) và phần thuần vào 515 (lãi) hoặc 6352 (lỗ). Thiếu tỷ giá trong 31 ngày trước ngày kết chuyển → chặn kết chuyển (hoặc bỏ đánh giá lại). Lãi / lỗ chênh lệch vào B02 (chỉ tiêu 21 / 22) qua bước xác định kết quả cùng lần kết chuyển. B03 chỉ tiêu 61 = phần đánh giá lại của tiền và tương đương tiền.

**Nhập kho theo đơn hàng ngoại tệ:** phiếu nhập theo đơn USD tính đơn giá = giá USD × tỷ giá ngày phiếu (tỷ giá gần nhất trong 31 ngày); chưa có tỷ giá → phiếu nháp hiện đơn giá 0, *Ghi sổ* bị từ chối (*FX_RATE_MISSING*). Khi ghi sổ, đơn giá được tính lại theo tỷ giá lúc đó. Sổ cái: Nợ 152 / Có 3388 (giữ số USD); hóa đơn mua vào USD: Nợ 3388 (USD, tỷ giá ngày hóa đơn), Nợ 133, Có 331 (USD) – 3388 về 0 USD, phần VND chênh lệch được kết chuyển cuối kỳ ghi lãi / lỗ tỷ giá.

**Mua / bán ngoại tệ (V058):** phiếu chi khác *Chuyển tiền nội bộ* từ tài khoản VND sang tài khoản USD (hoặc ngược lại) ghi số tiền chuyển đi và *số tiền nhận*: giao dịch OUT trên tài khoản đi, IN trên tài khoản nhận, mỗi bên theo loại tiền của mình. Sổ cái tự định khoản Nợ 1122 / Có 1121 (mua) hoặc Nợ 1121 / Có 1122 (bán) theo **số VND thực chi / thực nhận**, dòng 1122 giữ số USD – không cần tỷ giá ngày phiếu. Khi bán, chênh lệch giữa số VND nhận và giá trị ghi sổ của số USD bán ra nằm trên 1122 và được kết chuyển cuối kỳ ghi vào 515 / 6352 (bước đánh giá lại). Hủy phiếu: hai giao dịch bị hủy, lần định khoản kế tiếp ghi bút toán đảo. Chuyển giữa hai ngoại tệ khác nhau vẫn hạch toán thủ công (*FX_NOT_SUPPORTED*).

**Hóa đơn thầu phụ không tính trùng (V060):** hợp đồng thầu phụ 72 tr (VAT 8%) → nghiệm thu 36 tr: sổ chi phí `INCURRED` 36 tr, sổ cái Nợ 154 / Có 335. Hồ sơ thanh toán được xác nhận → công nợ `PAYMENT_CLAIM`, Nợ 335 / Nợ 133 / Có 331. Hóa đơn 20 tr + 1,6 tr VAT **gắn hồ sơ** → chỉ chuyển trạng thái *Đã ghi sổ*, đánh dấu chứng từ *Hóa đơn* của hồ sơ; **không** công nợ, **không** sổ chi phí, **không** bút toán; tổng hóa đơn của hồ sơ ≤ giá trị hồ sơ (tiền hàng và VAT riêng). Hủy hóa đơn gắn hồ sơ không đảo gì. Hóa đơn không đơn hàng / không hồ sơ của đối tác có hợp đồng chi phí đã ký trên dự án: từ chối, trừ khi đánh dấu *ngoài hợp đồng* (mua thêm ngoài phạm vi) – khi đó ghi công nợ `AP_INVOICE` và chi phí như hóa đơn thường. Tờ khai 01/GTGT lấy VAT đầu vào từ sổ cái nên VAT chỉ được tính một lần.

**CBS (V061):** mã chi phí có tính chất trực tiếp / gián tiếp, cố định / biến đổi, quy tắc phân bổ, cờ theo thời gian – mới là thuộc tính, chưa đổi cách ghi sổ; bước phân bổ đa chiều và kịch bản trễ tiến độ (tài liệu 18) sẽ dùng chúng. Ngừng dùng mã → chứng từ mới không chọn được (kiểm tra `IsActive` ở máy chủ khi lưu BOQ, ngân sách, đơn hàng, phiếu chi phí…), số liệu cũ giữ nguyên.

**WBS Builder (V062):** lập cây WBS bằng tay (gợi ý mã *cha.NN*), sao chép từ dự án khác / mẫu công ty (chỉ cấu trúc; tiền tố mã tránh trùng – trùng thì 409 *DUPLICATE_CODE*, không ghi gì), tạo từ BOQ của dự án (SECTION → *Hạng mục*, WORK → *Công việc*, mã = số hiệu dòng; BOQ không đổi) hoặc nhập Excel (xuất → sửa → kiểm tra → ghi; tất cả hoặc không). Chuyển nhánh / đổi thứ tự trong một giao dịch → tính lại cấp và tiến độ. Ngừng sử dụng một nhánh → báo cáo tiến độ, hạng mục con, nghiệm thu, phiếu kiểm tra, sự cố, phát thải mới không chọn được; số liệu cũ giữ nguyên, tiến độ cha vẫn tính cả nhánh đã ngừng (theo báo cáo đã xác nhận). Chốt phiên bản = chụp toàn bộ cây (số thứ tự tăng dần) → so sánh với cây hiện tại: thêm / xóa / thay đổi (tên, cha, ngày, trọng số, trạng thái, tiến độ…). Lưu mẫu lấy các nhánh đang dùng.

**Phân bổ chi phí theo WBS / CBS (V063):** hợp đồng thầu phụ 72 tr (đang soạn) được phân bổ trước theo tỷ lệ Móng 60 % (mã chi phí TP-Móng) / Khung 40 % → duyệt hợp đồng: sổ chi phí vẫn **một** dòng cam kết 72 tr; báo cáo theo WBS đọc qua `fin.fn_ProjectCostAllocated`: Móng 43,2 tr, Khung 28,8 tr. Nghiệm thu 30 tr không chọn WBS → dùng phân bổ của hợp đồng (Móng 18 tr / Khung 12 tr); nghiệm thu 12 tr chọn WBS *Khung* → dòng sổ ghi `WbsItemId` = Khung, giữ nguyên. Đổi phân bổ hợp đồng theo giá trị 18 tr / 54 tr (cần lý do + phiên bản đang xem) → phiên bản 2, phiên bản 1 *Đã thay thế*; mọi số theo WBS đổi ngay (cam kết 25 % / 75 %, nghiệm thu thừa kế theo), sổ chi phí / sổ cái / đối chiếu chứng từ **không đổi**. Hủy phân bổ → nghiệm thu thừa kế thành *Chưa phân bổ* (dòng riêng trên bảng WBS), tổng vẫn 72 tr / 42 tr. Dự án đặt *BLOCK*: hóa đơn mua không đơn hàng chưa có WBS → *Ghi sổ* bị từ chối *WBS_REQUIRED*; phân bổ một phần cho mã chi phí không WBS vẫn bị chặn; phân bổ đủ WBS → ghi sổ được và chi phí nằm đúng hạng mục.

**Ngân sách và Kiểm soát chi phí (V064–V065):** dự toán đã duyệt (BOQ: Móng – vật liệu 60 tr, Khung – nhân công 40 tr, một dòng chưa gắn mã 5 tr) → *Lấy từ dự toán* báo *ESTIMATE_COST_CODE_MISSING* 5 tr → chọn mã mặc định → bản nháp 3 dòng (mã chi phí × WBS), `EstimateId` ghi lại. Phân kỳ Móng 01/2027 40 tr, 02/2027 20 tr (tổng ≤ 60 tr). Xuất Excel → sửa → *Kiểm tra tệp* (lỗi theo dòng, không ghi gì) → *Ghi vào ngân sách*. Duyệt → hiện hành; bản điều chỉnh chép cả phân kỳ. Kiểm soát chi phí: hợp đồng 72 tr phân bổ Móng → cam kết Móng 72 tr > ngân sách 60 tr: EAC (COMMITTED) 72 tr, chênh lệch −12 tr; chính sách WARN → dòng *Vượt ngân sách*; BLOCK → đơn hàng tiếp theo cho mã đó bị từ chối *BUDGET_EXCEEDED*. Dự báo *khối lượng còn lại 10 × 2,5 tr* → ETC 25 tr, EAC = thực hiện + 25 tr (thay phương pháp của dự án ở dòng đó). CPI: tiến độ Móng 20 % → EV = 20 % ngân sách; thực hiện 30 tr ⇒ CPI = EV / thực hiện, EAC = ngân sách / CPI (không thấp hơn cam kết / thực hiện). Bảng tháng: kế hoạch từ phân kỳ, thực hiện từ sổ (sau phân bổ), lũy kế. Báo cáo chi phí cũ theo mã chi phí = tổng của Kiểm soát chi phí.

**Hai cấu trúc thương mại – thi công (V066):** BOQ hợp đồng (C1 = 1 tỷ, C2 = 500 tr) + hợp đồng chủ đầu tư trên BOQ đó; BOQ thi công K1 (WBS 01), K2 (WBS 02) → *Lập liên kết*: C1 → K1 60 %, C1 → K2 300 tr, C1 → WBS 03 khối lượng 10 × đơn giá (100 tr), C2 → K1 100 % → trình BOQ_MAPPING → duyệt → doanh thu WBS 01 = 1,1 tỷ, 02 = 300 tr, 03 = 100 tr; chi phí từng WBS lấy từ Kiểm soát chi phí → lợi nhuận dự kiến theo WBS / dòng thương mại / hợp đồng. Phát sinh doanh thu +50 tr trên C2 được duyệt → giá trị hợp đồng tăng (do phát sinh, không do liên kết), doanh thu WBS 01 +50 tr, cảnh báo *phát sinh sau liên kết* (WBS 01). BOQ hợp đồng có phiên bản mới → cảnh báo, *Phiên bản mới (chép)* chuyển dòng liên kết sang dòng mới → duyệt, bản cũ *Đã thay thế*.

**Quyết toán chi phí theo WBS (V067):** WBS 01 (con 01.01, 01.02) có ngân sách, PO đã duyệt và hóa đơn → *Lập quyết toán* phạm vi WBS 01, ngày chốt 10/12 → bản nháp hiển thị số liệu trực tiếp + cảnh báo (cam kết còn mở, chưa thanh toán…) → *Trình duyệt*: số liệu WBS × mã chi phí được chốt vào dòng quyết toán, quy trình COST_SETTLEMENT → duyệt → WBS 01, 01.01, 01.02 bị khóa: duyệt PO mới phân bổ vào 01.01 → 422 `WBS_SETTLED`; phân bổ chi phí sang 01.02 → 422. Lập quyết toán toàn dự án khi WBS 01 đang mở → `SETTLEMENT_OVERLAP`. *Đề nghị mở lại* (lý do) → vẫn khóa → duyệt → REOPENED, nhận chi phí lại; từ chối → giữ APPROVED. Chi phí ghi sau ngày duyệt (nếu có, ví dụ do dữ liệu cũ) hiện ở cảnh báo của quyết toán, không sửa số đã chốt.

**Dashboard chi phí theo WBS (V068):** *Studio → Dashboard → Tạo từ mẫu → Kiểm soát chi phí theo WBS* → định nghĩa chỉ chứa mã chiều / chỉ số (WBS, COST_CODE, WBS_BUDGET…) → khi chạy, lớp ngữ nghĩa dịch sang truy vấn trên `rpt.vw_ProjectCostControl` / `rpt.vw_ProjectCostMonthly` / `rpt.vw_CostSettlement` (V067) dưới `conbase_report_reader`, lọc theo tenant, công ty và phạm vi dự án của người xem → số trùng khớp màn hình *Kiểm soát chi phí* (đã kiểm thử: ngân sách 300 tr, cam kết / thực hiện bằng số của Cost Control, vượt ngân sách WBS 01.01 = cam kết − 100 tr).

**Sổ chi phí dự án với chứng từ ngoại tệ (V059):** duyệt đơn hàng USD 1.000 của dự án VND khi tỷ giá ngày duyệt 25.000 → `fin.ProjectLedger` ghi cam kết 25.000.000 (FxAmount 1.000 USD, FxRate 25.000); chưa có tỷ giá ≤ 31 ngày thì từ chối duyệt (*FX_RATE_MISSING*). Hủy đơn khi tỷ giá đã là 26.000 vẫn đảo −25.000.000 / −1.000 USD theo tỷ giá gốc → cam kết về 0. Ngân sách – cam kết – còn lại tính bằng VND; đối chiếu sổ ↔ đơn hàng / hợp đồng so số nguyên tệ (`ISNULL(FxAmount, Amount)`) với giá trị chứng từ. Cùng cách cho hợp đồng, phát sinh, quyết toán, nghiệm thu, hóa đơn mua / bán và phiếu chi / thu theo tài khoản ngoại tệ.

**Phân bổ theo dòng và chi phí chung (V069):** đơn hàng 2 dòng (thép 5 tr, xi măng 2 tr) phân bổ chung 100 % → *Móng*; sau khi duyệt, dòng xi măng phân bổ riêng 1 tr *Móng* + 1 tr *Tầng hầm* → cam kết Móng 6 tr, Tầng hầm 1 tr; đổi phân bổ chung không chạm dòng đã phân bổ riêng; hủy phân bổ dòng → dòng theo phân bổ chung. Nhóm *Phần ngầm* đặt *không nhận chi phí* → không chọn được khi phân bổ, phiếu xuất kho nêu nhóm bị từ chối khi ghi sổ. Hóa đơn trực tiếp 6 tr (Móng) và 2 tr (Thân), chi phí chung 1 tr + 0,4 tr không WBS → *Phân bổ chi phí chung* theo chi phí trực tiếp: 75 % / 25 % → Móng +1,05 tr, Thân +0,35 tr, không còn chi phí chưa phân bổ; mỗi hóa đơn có phân bổ FACTOR kèm lý do.

# 07 – Màn hình & hệ thống giao diện

## Design system (`web/src/design-system`)
| Token | Giá trị |
|---|---|
| Primary / Primary Dark | `#2563EB` / `#1D4ED8` |
| Navy (sidebar) | `#172B4D` |
| Nền / Bề mặt / Viền | `#F8FAFC` / `#FFFFFF` / `#E2E8F0` |
| Chữ chính / phụ | `#172033` / `#64748B` |
| Success / Warning / Danger / Info | `#16A34A` / `#D97706` / `#DC2626` / `#0284C7` |
| Font | Inter (variable, đóng gói cục bộ) |
| Breakpoint | `<640` di động · `640–1023` tablet · `≥1024` desktop · `≥1440` màn hình rộng |

Thành phần: Button, IconButton, Field (nhãn + gợi ý + lỗi gắn `aria-describedby`/`aria-invalid` qua context), Input, Select, Textarea, Checkbox, Badge, Card, Modal (bẫy focus, Esc, trả focus; dạng bottom-sheet trên di động), Tabs (WAI-ARIA, phím mũi tên), Toast, EmptyState/ErrorState, Skeleton, ProgressBar.
Thành phần nghiệp vụ: **DataTable** phân trang/sắp xếp phía server, tự chuyển thành **thẻ** dưới 1024px; PartnerPicker (combobox tìm kiếm server); ConfirmDialog (lý do bắt buộc); Can/useCan (ẩn hành động theo quyền).

Khả năng truy cập (WCAG 2.2 AA): tương phản màu theo bảng trên, vùng chạm ≥ 40–44px, link “Bỏ qua tới nội dung”, focus ring rõ, `prefers-reduced-motion`, bảng có `caption`/`aria-sort`, biểu đồ có mô tả văn bản + bảng số liệu tương đương.

## Bố cục
- **Desktop:** sidebar 248px (thu gọn 72px, nhớ lựa chọn) · header: breadcrumb, tìm kiếm toàn cục (Ctrl+K – dự án, đối tác), chọn công ty, Tạo mới, thông báo, tài khoản.
- **Menu chức năng** (`layouts/navigation.ts`, dùng chung cho desktop và di động – `layouts/NavMenu.tsx`): 11 nhóm mặc định theo quy trình công ty (chi tiết và luồng dữ liệu: `docs/17-data-flows.md`) – *Tổng quan* · *Kinh doanh* (chủ đầu tư & đối tác, cơ hội, gói thầu, HĐ chủ đầu tư, xác nhận giá trị hoàn thành, đề nghị thanh toán CĐT, hóa đơn bán ra, phiếu thu, chứng thư bảo lãnh) · *Thi công* (dự án, dự toán thi công & BOQ, gói thầu phụ, HĐ thầu phụ, nghiệm thu khối lượng thầu phụ, đề nghị thanh toán thầu phụ, tài liệu) · *Phiếu yêu cầu* (phiếu yêu cầu vật tư, phiếu yêu cầu thanh toán chi phí) · *Mua hàng* (yêu cầu báo giá, HĐ nhà cung cấp, HĐ dịch vụ, đơn hàng NCC) · *Tài sản* (danh sách tài sản, HĐ thuê thiết bị) · *Kho công trình* (danh sách kho, chứng từ kho, kiểm kê) · *Kế toán & tài chính* (hồ sơ thanh toán tập trung, kế hoạch chi, lệnh chi, công nợ phải trả/thu, hóa đơn mua vào, ngân hàng & quỹ tiền mặt, dòng tiền, kỳ kế toán, tất cả hợp đồng) · *Phân tích & AI* · *Danh mục* (NCC & thầu phụ, vật tư) · *Hệ thống* (… quy trình duyệt, tích hợp HrOnline, cấu hình AI, tùy chỉnh menu). Chỉ liệt kê chức năng đã chạy thật.
  - **Nghiệm thu và đề nghị thanh toán theo phân hệ** (`modules/finance/views.ts`, cùng dữ liệu và API, lọc cố định ở trang): `/acceptances/investor` (loại INVESTOR) và `/payment-claims/investor` (`direction=RECEIVABLE`) ở *Kinh doanh*; `/acceptances/subcontract` (SUBCONTRACTOR) và `/payment-claims/subcontract` (`contractType=SUBCONTRACT`) ở *Thi công*; `/payment-claims` tập trung mọi đề nghị ở *Kế toán & tài chính*; `/acceptances` vẫn xem được mọi biên bản (gồm nội bộ).
  - **Hợp đồng tách theo loại, nằm ở phân hệ nơi công việc diễn ra** (`modules/contracts/kinds.ts`):

    | Loại | Đường dẫn | Phân hệ | Lọc API |
    |---|---|---|---|
    | HĐ chủ đầu tư / tổng thầu (doanh thu) | `/contracts/revenue` | Kinh doanh | `direction=REVENUE`, lọc thêm Với CĐT / Với tổng thầu |
    | HĐ thầu phụ | `/contracts/subcontract` | Thi công | `contractType=SUBCONTRACT` |
    | HĐ nhà cung cấp | `/contracts/supply` | Mua hàng | `SUPPLY` |
    | HĐ dịch vụ | `/contracts/service` | Mua hàng | `SERVICE` |
    | HĐ thuê thiết bị | `/contracts/equipment-rental` | Tài sản | `EQUIPMENT_RENTAL` |

    - Mỗi trang có tiêu đề riêng, đúng tên đối tác (chủ đầu tư / thầu phụ / nhà cung cấp / đơn vị dịch vụ / đơn vị cho thuê), ghi chú đặc thù, lối tắt sang chức năng liên quan (gói thầu, nghiệm thu, đơn mua, thiết bị, công nợ…) và nút tạo chỉ cho phép đúng loại đó. Với HĐ thuê thiết bị, cột hết hạn luôn hiển thị.
    - Chi tiết hợp đồng (`/contracts/:id`) dùng chung cho mọi loại và có liên kết về danh sách đúng loại.
    - *Tất cả hợp đồng* (`/contracts`, nhóm Kế toán & tài chính) để xem tổng hợp.
    - Cùng một bảng `ctr.Contract` và cùng API, không có kho dữ liệu thứ hai. Quyền `ctr.contract.*` vẫn được kiểm tra ở máy chủ.
  - Nhóm thu/mở được, nhớ trạng thái trên máy. Nhóm chứa trang đang xem tự mở. Mặc định chỉ mở *Tổng quan*.
  - Ô **Tìm chức năng** (phím `/` trên desktop): không dấu, có từ khóa (vd. "uy nhiem chi" → Lệnh chi, "ke toan" → Kỳ kế toán). Enter mở kết quả đầu.
  - **Ghim ★ → Truy cập nhanh** đầu menu (tối đa 8, lưu theo tài khoản trên máy, không lưu lên máy chủ).
  - Thanh bên thu gọn: biểu tượng các mục đã ghim và của từng nhóm; bấm vào biểu tượng nhóm để mở rộng thanh bên với nhóm đó.
  - Mục và nhóm hiển thị theo quyền. Đây chỉ là UX: mọi route và API vẫn kiểm tra quyền ở máy chủ.
  - **Tùy chỉnh menu** (`/settings/menu`; lối vào trong nhóm Hệ thống, menu tài khoản trên header và menu di động): mỗi người tự sắp xếp menu của mình – đổi thứ tự nhóm, đổi tên nhóm, thêm/xóa nhóm riêng, chuyển chức năng sang nhóm khác, đổi thứ tự, ẩn/hiện chức năng; *Lưu menu* · *Hủy thay đổi* · *Khôi phục mặc định*. Lưu trên máy chủ theo tài khoản (`/api/me/preferences/nav.layout`) nên máy tính và điện thoại dùng chung; bản sao lưu đệm trên máy để menu hiện ngay khi mở. Chức năng mới ở bản cập nhật sau tự vào nhóm mặc định của nó; đường dẫn không còn tồn tại bị bỏ qua; xóa nhóm riêng thì các chức năng trong đó về nhóm mặc định. Ẩn ≠ cấm: trang ẩn vẫn mở được bằng địa chỉ nếu có quyền; đưa chức năng không có quyền vào nhóm cũng không hiển thị và API vẫn trả 403. Các điều khiển là nút/ô chọn có nhãn (dùng được bằng bàn phím, trình đọc màn hình), không cần kéo-thả.
- **Di động:**
  - Header gọn: logo, breadcrumb, trợ lý, nút **quét QR**, thông báo.
  - **Thanh điều hướng đáy 5 mục:** Trang chủ · Dự án · Công việc (thông báo & nhắc việc) · Phê duyệt (badge số chờ duyệt) · **Menu**.
  - **Menu** mở bottom-sheet có đủ mọi chức năng như desktop (cùng nhóm, tìm kiếm, ghim), ô *Quét QR đăng nhập máy tính*, Cá nhân, Bảo mật, chọn công ty và Đăng xuất.
- **Quét QR đăng nhập máy tính** (`/qr/scan`, mọi loại tài khoản; lối vào: Menu, header di động, Cài đặt → Bảo mật):
  - Dùng camera sau. Giải mã bằng `BarcodeDetector` của trình duyệt nếu có, nếu không thì `jsQR` (Apache-2.0, tải lười). Nếu không có camera hoặc chưa cấp quyền, có thể chọn ảnh chụp mã.
  - Chỉ chấp nhận liên kết `/qr#c=…` của **chính địa chỉ đang dùng**. Mã của trang khác bị từ chối ngay trên điện thoại, không gửi lên máy chủ.
  - Quét xong chuyển sang màn xác nhận `/qr` sẵn có: người dùng phải chọn đúng số hiển thị trên máy tính.
  - Camera tắt khi rời trang hoặc chuyển ứng dụng nền.
  - Mã không được lưu hay ghi log.
- Trạng thái danh sách (tìm kiếm, lọc, sắp xếp, trang) lưu trên URL → chia sẻ/tải lại không mất.

## Màn hình đã có (dữ liệu thật qua API)
| Đường dẫn | Màn hình | Quyền cần |
|---|---|---|
| `/login` | Đăng nhập (mã doanh nghiệp, hiện/ẩn mật khẩu, thông báo lỗi) | – |
| (tự động) | Đổi mật khẩu bắt buộc | – |
| `/` | Bảng điều khiển: chờ tôi duyệt (quá hạn SLA), dự án đang thi công, tổng giá trị HĐ/ngân sách, dự án chậm; biểu đồ theo trạng thái; danh sách cần chú ý | đăng nhập (phần dự án cần `prj.project.view`) |
| `/projects` | Danh sách dự án + lọc + xuất Excel | `prj.project.view` |
| `/projects/new`, `/projects/:id/edit` | Form dự án (chủ đầu tư, tiền tệ, ngân sách, ngày, chi nhánh, QLDA) | `prj.project.create` / `update` |
| `/projects/:id` | Chi tiết: Tổng quan (giá trị, tiến độ, dữ liệu liên kết các phân hệ) · Thành viên · Tài liệu · Phê duyệt; trình kích hoạt, chuyển trạng thái, xóa | `prj.project.view` (+ hành động theo quyền) |
| `/partners`, `/partners/new`, `/partners/:id[/edit]` | Đối tác: danh sách/lọc vai trò, form, người liên hệ, tài khoản ngân hàng | `core.partner.view` / `manage` |
| `/approvals` | Hộp phê duyệt (chờ duyệt / đã xử lý), tuyến duyệt + lịch sử, Duyệt/Trả lại/Từ chối | đăng nhập |
| `/documents` | Kho tài liệu, tải lên (kéo thả), phiên bản, tải xuống | `doc.document.view` |
| `/notifications` | Thông báo & nhắc việc | đăng nhập |
| `/me` | Cá nhân: công ty, quyền của tôi, đổi mật khẩu, đăng xuất | đăng nhập |
| `/admin/users` | Người dùng: tạo, khóa/mở, đặt lại mật khẩu, gán vai trò × phạm vi | `core.user.view` |
| `/admin/roles` | Vai trò & ma trận quyền theo phân hệ | `core.role.view` |
| `/admin/audit` | Nhật ký hệ thống, xem JSON trước/sau | `core.audit.view` |
| `/materials`, `/materials/:id` | Danh mục vật tư: lọc nhóm/trạng thái, gợi ý trùng khi tạo, kích hoạt/ngừng, mã quốc tế (gợi ý cấu trúc, xác minh bởi người khác), mã NCC/NSX, lịch sử giá | `mat.material.view` |
| `/vendors`, `/vendors/:id` | Nhà cung cấp: hồ sơ đăng ký chờ duyệt (mật khẩu tạm hiển thị 1 lần), danh sách NCC, giấy tờ sắp hết hạn; chi tiết hồ sơ, xác minh giấy tờ, xếp hạng/đình chỉ | `sup.vendor.view` |
| `/rfqs`, `/rfqs/:id` | Yêu cầu báo giá: dòng vật tư, mời NCC, phát hành/đóng/mở niêm phong/hủy, báo giá (niêm phong), so sánh & chấm điểm, đề xuất chọn + tuyến phê duyệt | `pur.rfq.view` |
| `/crm`, `/crm/:id` | Cơ hội: pipeline theo giai đoạn, chuyển giai đoạn, hoạt động, tạo gói thầu | `crm.opportunity.view` |
| `/tenders`, `/tenders/:id` | Gói thầu: nhiệm vụ hồ sơ, đối thủ, giá dự thầu theo phiên bản (trình duyệt), nộp thầu, kết quả; BOQ của gói | `tnd.package.view` |
| `/projects/new?tenderId=` | **Khởi tạo dự án từ gói thầu đã trúng** (nút *Khởi tạo dự án* trên gói thầu WON): tên, CĐT (khóa), giá trị = giá dự thầu đã duyệt điền sẵn; gói thầu chưa trúng/đã có dự án → cảnh báo, không lưu được | `prj.project.create` + `tnd.package.manage` |
| `/projects/:id` → thẻ *Hợp đồng chủ đầu tư* | HĐ đang liên kết (số, trạng thái, bên ký, giá trị), *Đổi hợp đồng* / *Bỏ liên kết* (xác nhận), chọn trong các HĐ doanh thu đúng bên ký, *Lập HĐ chủ đầu tư* (form điền sẵn dự án, CĐT/tổng thầu, tên, giá trị). Giá trị hợp đồng của dự án ghi “(theo HĐ …)”; form sửa dự án khóa ô giá trị. Trên gói thầu đã trúng có dự án: nút *Lập HĐ chủ đầu tư* (bên ký = bên mời thầu, khóa) | xem: `prj.project.view`; đổi: `prj.project.update` + `ctr.contract.view`; lập HĐ: `ctr.contract.manage` |
| `/settings/menu` | **Tùy chỉnh menu** của chính người dùng (xem phần Menu chức năng) | đăng nhập |
| `/boqs` | **Dự toán công trình** (menu *Thi công* → *Dự toán thi công & BOQ*): mọi BOQ/dự toán trong phạm vi – lọc dự án, nguồn (dự án / dự thầu), loại, trạng thái; tạo dự toán cho dự án | `est.boq.view` (tạo: `est.boq.manage`) |
| `/boqs/:id` | BOQ dạng cây, đơn giá dự toán, duyệt/khóa, tạo phiên bản; **Nhập từ Excel** (S4: xem trước, chọn đơn vị cho dòng thiếu, bỏ qua dòng) và **Kiểm tra BOQ** (vấn đề dữ liệu, khoảng giá lịch sử) | `est.boq.view` |
| `/projects/:id` (tab BOQ, RFQ) | BOQ và RFQ của dự án | `est.boq.view` / `pur.rfq.view` |
| `/purchase-requests`, `/purchase-requests/:id` | Đề nghị mua: dòng vật tư (gắn BOQ/mã chi phí), trình duyệt, lập RFQ hoặc PO từ đề nghị, chứng từ liên quan. **Tồn kho & hàng đang về**: trên form mỗi dòng hiện tồn kho công trình · kho khác · đang về · đề nghị khác, cảnh báo khi đã đủ; tab Vật tư có bảng tổng hợp cho người duyệt (theo kho khi có `inv.stock.view`) | `pur.request.view` |
| `/purchase-orders`, `/purchase-orders/:id` | Đơn mua hàng: từ kết quả chọn (giá khóa) hoặc từ đề nghị; trình duyệt, gửi NCC, hủy; cảnh báo khớp sổ cam kết. Chi tiết hiện HĐ nguyên tắc tham chiếu và kho nhận | `pur.order.view` |
| `/purchase-requests/:id` → **Lập đơn mua** | Chọn NCC, (tùy chọn) **HĐ nguyên tắc** của NCC – chỉ lấy vật tư có trong bảng giá, giá/VAT theo hợp đồng; **kho nhận hàng** (mặc định kho công trình của dự án) | `pur.order.manage` |
| `/purchase-plans`, `/purchase-plans/new`, `/purchase-plans/:id`, `/purchase-plans/:id/edit` | **Kế hoạch mua hàng**: chọn dòng của phiếu yêu cầu đã duyệt (mở từ phiếu thì chọn sẵn dòng của phiếu đó), giao người mua (gợi ý theo nhóm vật tư), cách mua, HĐ nguyên tắc, hạn; ban hành / phân công lại / đóng / hủy; tiến độ từng dòng; nút **Người mua theo nhóm vật tư** | `pur.order.view` (sửa `pur.order.manage`) |
| `/purchase-plans/my-tasks` | **Việc mua hàng của tôi**: dòng được giao, hạn (cảnh báo quá hạn), tiến độ; mở phiếu yêu cầu để mời báo giá / lập đơn | `pur.order.view` |
| `/pending-receipts` | **Đơn hàng chờ nhận** (thủ kho): đơn đã duyệt/đã gửi còn hàng chưa nhập, lọc kho / "Chỉ kho tôi phụ trách", cảnh báo trễ hạn giao (theo đợt giao kế tiếp nếu có, hiển thị "Đợt GH-xx"); **Nhập kho** (mặc định kho nhận của đơn và đợt giao kế tiếp, có thể chọn "toàn bộ phần còn lại") hoặc mở phiếu nhập nháp. Thông báo cho thủ kho mở thẳng màn hình này | `inv.stock.view` (`inv.stock.post` để lập phiếu) |
| `/receipt-discrepancies`, `/new`, `/:id`, `/:id/edit` (menu Kho công trình) | **Biên bản sai lệch giao nhận**: lập từ nút **Biên bản sai lệch** trên đơn hàng (hoặc chọn đơn); đánh dấu dòng, loại sai lệch, số theo phiếu giao / thực nhận / đạt, số sai lệch tự tính; xác nhận (thủ kho) → **Chốt xử lý** (phòng vật tư: trả lại / giao bù / giảm giá có mức tối đa / chấp nhận) / hủy | xem `inv.stock.view` hoặc `pur.order.view`; lập `inv.stock.post`; xử lý `pur.order.manage` |
| `/purchase-orders/:id` → tab **Thanh toán NCC** | Tình hình thanh toán của đơn (đặt, nhận, giảm giá, hóa đơn, tạm ứng và thu hồi, đã trả / còn nợ), điều kiện quyết toán còn thiếu, các đề nghị của đơn; nút **Đề nghị tạm ứng / thanh toán / quyết toán** | `pur.order.view` hoặc `fin.payable.view` (lập: `pur.order.manage` hoặc `fin.payable.manage`) |
| `/supplier-payments`, `/new?poId=&type=`, `/:id`, `/:id/edit` (menu Mua hàng) | **Đề nghị thanh toán NCC**: tạm ứng (số tiền, mức tối đa), thanh toán (chọn hóa đơn còn nợ + thu hồi tạm ứng), quyết toán (liệt kê lý do chưa quyết toán được); chi tiết: số tiền, số liệu quyết toán đã chốt, hóa đơn, phê duyệt; trình duyệt / hủy | như trên |
| `/ar-invoices`, `/ar-invoices/:id` (menu Kinh doanh) | **Hóa đơn bán ra**: thẻ tổng hợp (tiền hàng đã ghi sổ, VAT đầu ra, hóa đơn nháp, chưa xuất hóa đơn); bảng *Hồ sơ đã được chủ đầu tư xác nhận, chưa xuất đủ hóa đơn* với nút **Lập hóa đơn** điền sẵn hợp đồng, hồ sơ, giá trị còn lại; lọc loại, trạng thái, khoảng ngày. Biểu mẫu: chọn *Theo hợp đồng chủ đầu tư* (hợp đồng, hồ sơ thanh toán) hoặc *Bán hàng, dịch vụ khác* (khách hàng), thuế suất 0/5/8/10 % tự tính VAT (sửa được). Chi tiết: số tiền, công nợ liên quan, *Giá trị được xuất hóa đơn*; **Sửa**, **Ghi sổ**, **Hủy hóa đơn** (bắt buộc lý do). Công nợ phải thu sinh từ hóa đơn có liên kết ngược, không hủy trực tiếp | xem `fin.receivable.view`; thao tác `fin.receivable.manage` |
| `/receipt-vouchers`, `/receipt-vouchers/:id` (menu Kinh doanh) | **Phiếu thu**: thẻ tổng hợp (đã thu, còn phải thu, quá hạn, phiếu đã hủy); lọc tài khoản, trạng thái, khoảng ngày. **Lập phiếu thu**: chọn khách hàng → danh sách công nợ đang mở (hạn sớm trước, nhiều dự án), nhập số tiền từng dòng hoặc nhập *Số tiền về* rồi **Phân bổ** (hạn sớm trước); kiểm tra tổng phân bổ khớp số tiền về, không vượt số còn lại. Chi tiết: tiền về, tài khoản, tham chiếu, các công nợ được thu kèm tình trạng hiện tại; **Hủy phiếu thu** (bắt buộc lý do). Thu tiền từ trang công nợ phải thu cũng tạo phiếu thu một dòng; danh sách thu của công nợ và giao dịch ngân hàng liên kết về phiếu. **V040**: được lập phiếu khi chưa rõ khách hàng hoặc thu thừa (phần dư "chưa phân bổ"; thẻ và bộ lọc *Còn tiền chưa phân bổ*); chi tiết có cảnh báo số chưa phân bổ, nút **Phân bổ** (chọn khách hàng nếu phiếu chưa có, phân bổ tự động hạn sớm trước) và **Hoàn trả** (tiền thừa trả lại khách), thẻ *Hoàn trả*; **In phiếu thu** mở trang `/print/receipt-vouchers/:id` (mẫu 01-TT, số tiền bằng chữ, chữ ký) ngoài khung ứng dụng | xem `fin.receivable.view`; thao tác `fin.receivable.manage` | xem `fin.receivable.view`; thao tác `fin.receivable.manage` |
| `/guarantees`, `/guarantees/:id` (menu Kinh doanh) | **Chứng thư bảo lãnh**: thẻ tổng hợp (đang hiệu lực, công ty phát hành, nhận từ đối tác, sắp hết hạn / quá hạn); lọc chiều, loại, trạng thái, *Cần xử lý*; nhãn "Còn N ngày" / "Quá hạn N ngày". Chi tiết: hợp đồng, bên liên quan, ngân hàng, giá trị, lịch sử sửa đổi; **Gia hạn / sửa đổi**, **Giải tỏa**, **Yêu cầu ngân hàng thanh toán** (bảo lãnh nhận) / **Ghi nhận bị yêu cầu thanh toán** (bảo lãnh của công ty), **Đánh dấu hết hạn** khi đã quá hạn. Số bảo lãnh trong tab Bảo lãnh của hợp đồng mở trang này | xem `ctr.contract.view`; thao tác `ctr.contract.manage` |
| `/expense-requests`, `/new`, `/:id`, `/:id/edit` (menu Phiếu yêu cầu) | **Phiếu yêu cầu thanh toán chi phí** (điện, nước, viễn thông, thuê, nhiên liệu, vận chuyển, văn phòng, sửa chữa, phí – lệ phí, khác): danh sách lọc loại / trạng thái; form chọn *Dự án* hoặc *Chi phí chung của công ty*, đơn vị nhận tiền, loại, nội dung, ngày phát sinh, mã chi phí, kỳ sử dụng, hóa đơn (không bắt buộc), trước thuế / VAT / tổng, hạn thanh toán; chi tiết: sửa / trình duyệt / hủy, phê duyệt, liên kết công nợ khi đã duyệt | xem `fin.expense.view`; lập `fin.expense.create`; hủy phiếu đã duyệt `fin.payable.manage` |
| `/contracts/supply` → **HĐ nguyên tắc** | Ô "Hợp đồng nguyên tắc (khung giá)": thay giá trị/BOQ bằng **bảng đơn giá** (vật tư, đơn giá, VAT, KL tối đa) và hạn mức; chi tiết có tab **Bảng giá** (KL đã đặt), số đã đặt / hạn mức; không có phát sinh, nghiệm thu, thanh toán theo hợp đồng | `ctr.contract.view` |
| `/contracts/:id` (HĐ nguyên tắc) → **Lập phụ lục giá**, tab **Phụ lục** | Phụ lục điều chỉnh giá: ngày áp dụng, ngày hết hạn mới, hạn mức mới, vật tư với giá mới (chọn vật tư có sẵn tự điền giá đang áp dụng); chi tiết giá cũ → mới, chênh lệch %, phê duyệt; tab **Bảng giá** hiển thị giá đang áp dụng hôm nay và "theo PL-xx từ …". `/contract-appendices/:id` (liên kết từ phê duyệt / thông báo) mở phụ lục trên hợp đồng | xem `ctr.contract.view`; lập `ctr.contract.manage` |
| `/purchase-orders/:id` → tab **Giao hàng** | Lịch giao: lập đợt (ngày, vận chuyển, số lượng từng dòng – điền sẵn phần còn có thể xếp), **Đã xuất hàng** (biển số xe), **Đổi ngày** (bắt buộc lý do; sau hẹn ban đầu → Giao chậm), hủy (lý do); **Nhập kho đợt này** cho thủ kho; hiển thị phiếu nhập đã ghi sổ / phiếu nháp của đợt | xem `pur.order.view` hoặc `inv.stock.view`; lập `pur.order.manage`; nhập `inv.stock.post` |
| `/rfqs/:id` (tab Phê duyệt) | Kết quả chọn đã duyệt → **Tạo đơn mua hàng** / **Tạo hợp đồng**; RFQ thầu phụ mời thầu phụ | `pur.order.manage` / `ctr.contract.manage` |
| `/contracts`, `/contracts/:id`, `/variations/:id` | Hợp đồng: dòng BOQ, đợt thanh toán, bảo lãnh, phát sinh, phụ lục, chuyển trạng thái, khớp sổ cam kết | `ctr.contract.view` |
| `/work-packages`, `/work-packages/:id` | Gói thầu phụ: **Lấy từ dự toán** (chọn nhiều hạng mục, tìm không dấu, khối lượng còn lại) hoặc **Thêm hạng mục mới** ngoài dự toán; cột Nguồn (Dự toán / Mới); mời báo giá thầu phụ, hủy gói | `sub.package.view` |
| `/projects/:id` (tab Mua hàng, Hợp đồng, Chi phí) | PR/PO, hợp đồng/gói thầu phụ của dự án; sổ chi phí: ngân sách – cam kết – còn lại, đối chiếu sổ ↔ PO/HĐ, bút toán | `pur.*.view` / `ctr.contract.view` / `fin.ledger.view` |
| `/warehouses`, `/warehouses/:id` | Kho: banner đối chiếu tồn ↔ sổ kho; chi tiết: tồn kho (thẻ kho theo dòng), Nhập – Xuất – Tồn theo kỳ, chứng từ, kiểm kê, định mức tối thiểu; lập chứng từ, mở kiểm kê, đóng kho | `inv.stock.view` |
| `/stock-documents`, `/stock-documents/:id` | Chứng từ kho: lập nháp (chọn lô khi xuất, số lô/HSD khi nhập), ghi sổ, hủy nháp; liên kết PO, dự án, phiếu đối ứng, kiểm kê | `inv.stock.view` (`inv.stock.post` để lập/ghi sổ) |
| `/stock-counts`, `/stock-counts/:id` | Kiểm kê: nhập số thực tế, chênh lệch (ước tính giá trị), hoàn tất → phiếu điều chỉnh | `inv.stock.view` (`inv.count.manage`) |
| `/purchase-orders/:id` | Nút **Nhập kho** (phiếu nhập nháp theo số còn lại) và **Trả hàng NCC** | `inv.stock.post` |
| `/equipment`, `/equipment/:id` | Thiết bị: điều động/thu hồi, nhật ký máy, bảo dưỡng, chi phí vận hành (đảo bút toán), đổi tình trạng, thanh lý | `eqp.equipment.view` |
| `/projects/:id` (tab Tiến độ, Nhật ký, Chất lượng, An toàn, Kho) | Cây WBS + tiến độ từ báo cáo đã xác nhận (cờ khớp tính toán), báo cáo/gửi/xác nhận/từ chối; nhật ký ngày (nhân lực theo tổ); phiếu kiểm tra + NCR; hồ sơ an toàn + sự cố; kho công trình + chứng từ kho của dự án | `prj.project.view` (+ quyền `ops.*`, `inv.stock.view`) |
| `/po-matching`, `/po-matching/:id` | **Đối chiếu đơn hàng – hóa đơn** (Mua hàng): 4 thẻ (Hóa đơn vượt hàng nhận / Hàng về chưa đủ hóa đơn kèm tổng giá trị / Chờ giao hàng / Đã khớp – bấm để lọc, bấm lại để bỏ lọc), bảng đặt – nhận sau giảm giá – hóa đơn – chênh lệch (+ đỏ / − cam); chi tiết: thẻ giá trị, bảng số lượng theo dòng (cột *Hóa đơn ghép*, nhãn đỏ *Vượt thực nhận*), dòng ghi chú tiền hóa đơn chưa ghép theo dòng, phiếu nhập / trả, hóa đơn (số dòng, đã ghép / chỉ ghi tổng tiền), biên bản sai lệch có liên kết | `pur.order.view` hoặc `fin.payable.view` |
| `/portal/orders[/:id]`, `/portal/files` | Cổng: đơn đặt hàng của mình; **Lịch giao hàng** trong chi tiết đơn: xem các đợt (hàng, số lượng, ghi chú bên mua), **Xác nhận xuất hàng** (bắt buộc biển số xe), **Báo đổi ngày giao** (bắt buộc lý do) cho đợt Đã lên lịch / Giao chậm khi đơn đã gửi / nhận một phần; tải tệp lên/tải về, đính kèm vào giấy tờ pháp lý | người dùng NCC/thầu phụ |
| `/vendor-registration` | Đăng ký hồ sơ nhà cung cấp (công khai) | – |
| `/portal`, `/portal/rfqs/:id`, `/portal/profile`, `/portal/account` | **Cổng NCC** (bố cục riêng, điều hướng đáy trên di động): RFQ được mời, nộp/nộp lại/từ chối báo giá, kết quả của mình; hồ sơ năng lực & giấy tờ; đổi mật khẩu | người dùng NCC |

| `/acceptances`, `/acceptances/:id` | Biên bản nghiệm thu: chọn HĐ → bảng khối lượng (HĐ, đã nghiệm thu, đợt này, thành tiền), trình duyệt, hủy, thu hồi | `acp.acceptance.view` |
| `/payment-claims`, `/payment-claims/:id` | Hồ sơ thanh toán: chọn biên bản chưa thanh toán, **số liệu do server tính** (preview), trình duyệt, CĐT xác nhận/từ chối | `acp.claim.view` |
| `/payables`, `/receivables`, `/ap-invoices` (+ chi tiết) | Công nợ phải trả/thu (hạn, quá hạn, đã lên kế hoạch, đã trả), thu tiền, hóa đơn mua vào. Form hóa đơn có phần **Dòng hàng trên hóa đơn** (không bắt buộc): tên, ĐVT, số lượng, đơn giá, thành tiền (tự tính SL × giá, sửa được), VAT %; chiết khấu ghi số âm; ô *Cộng các dòng* báo lệch với tiền hàng / VAT và nút *Lấy tổng các dòng*. Chi tiết hóa đơn: danh sách dòng, phần đã ghép, nút **Ghép** từng dòng (cả sau ghi sổ) mở hộp thoại chọn dòng đơn hàng – số lượng theo đơn vị đơn hàng (gợi ý quy đổi, báo *Còn ghép được*), số tiền gợi ý phần còn lại | `fin.payable.view` / `fin.receivable.view` (ghép: `fin.payable.manage`) |
| `/cash-vouchers`, `/cash-vouchers/:id`, `/print/cash-vouchers/:id` (nút *Phiếu thu / chi khác* ở trang Ngân hàng & quỹ tiền mặt; nút *Lập phiếu thu / chi khác* ở trang tài khoản thay cho *Ghi giao dịch*) | **Phiếu thu / chi khác** (V042): 4 thẻ (thu khác, chi khác, chuyển nội bộ, đã hủy); lọc tài khoản, nội dung, trạng thái, khoảng ngày, tìm; nút *Lập phiếu thu* / *Lập phiếu chi*. Form: loại (thu / chi), nội dung theo danh mục, tài khoản / quỹ (hiện số dư khi chi), *Chuyển tiền nội bộ* thì chọn tài khoản nhận (bên thu có *Nhận tiền chuyển nội bộ* – chọn tài khoản chuyển), người nộp / nhận, đối tác, số tham chiếu, kèm theo, diễn giải; kiểm tra trước khi gửi (vượt số dư báo ngay). Chi tiết: thông tin, các giao dịch (đã / chưa đối chiếu sao kê), *In phiếu* (mẫu 01-TT / 02-TT, số tiền bằng chữ), *Hủy chứng từ* có lý do. Di động: danh sách dạng thẻ | xem `pay.bank.view`; lập / hủy `pay.bank.manage` |
| `/bank-statements`, `/bank-statements/:id` (nút *Đối chiếu sao kê* ở trang Ngân hàng & quỹ tiền mặt, nút *Sao kê* ở trang tài khoản) | **Đối chiếu sao kê** (V041): danh sách sao kê đã nhập, tiến độ đối chiếu. **Nhập sao kê**: chọn tài khoản + tệp .xlsx / .csv → *Đọc tệp* hiển thị dòng tiêu đề, các cột nhận được (sửa được bằng danh sách chọn, đọc lại), 4 thẻ tổng (giao dịch mới, tiền vào, tiền ra, đã nhập trước đây), lỗi theo dòng, 20 dòng đầu → *Nhập N giao dịch*. Chi tiết: thẻ đã ghép / tiền vào – ra chưa ghép / bỏ qua; lọc trạng thái (mặc định *Chưa ghép*), chiều tiền, tìm; mỗi dòng: *Xử lý* (giao dịch có sẵn để **Ghép**, gợi ý khách hàng + công nợ và **Lập phiếu thu từ dòng này** – mở form phiếu thu với tài khoản / ngày / số tiền / tham chiếu khóa theo dòng, tự phân bổ cho công nợ được gợi ý; **Lập phiếu thu / chi khác từ dòng này** cho phí, lãi, vay, chuyển nội bộ (form phiếu thu / chi khác khóa tài khoản, ngày, số tiền theo dòng); **Bỏ qua** có lý do), *Bỏ ghép*, *Khôi phục*; *Tự ghép lại*, *Xóa sao kê* (khi chưa ghép dòng nào). Di động: dòng dạng thẻ | xem `pay.bank.view`; thao tác `pay.bank.manage` (phiếu thu thêm `fin.receivable.manage`) |
| `/bank-accounts`, `/bank-accounts/:id` (menu *Ngân hàng & quỹ tiền mặt*) | Loại *Ngân hàng* / *Quỹ tiền mặt* (V040; quỹ không cần ngân hàng, số tài khoản). Tài khoản: số dư – lệnh đang xử lý – khả dụng; sổ giao dịch, ghi/hủy giao dịch thủ công, đóng/mở lại | `pay.bank.view` |
| `/payment-plans`, `/payment-plans/:id` | **Kế hoạch thanh toán tuần**: tiền khả dụng, thêm khoản chi từ công nợ, trình duyệt, số duyệt (người duyệt), lập lệnh chi | `pay.plan.view` |
| `/payment-orders` | Lệnh chi: *Đã gửi NH*, **Xác nhận chi** (ẩn với người lập lệnh; bắt buộc số tham chiếu + tick đối chiếu sao kê), thất bại, hủy | `pay.plan.view` (`pay.order.confirm`) |
| `/projects/:id` (tab Ngân sách & báo cáo) | Ngân sách theo mã chi phí (phiên bản), báo cáo ngân sách – cam kết – thực hiện – đã chi, dự báo, nhập chi phí nhân công | `fin.budget.view` / `fin.report.view` |
| `/contracts/:id` (tab Thanh toán & quyết toán) | Tạm ứng, hồ sơ, công nợ của HĐ, lập/trình quyết toán | `ctr.contract.view` + quyền tài chính |

| `/reports`, `/reports/new`, `/reports/:id`, `/reports/:id/edit` | **Báo cáo động**: chọn nguồn đã kiểm duyệt → cột (giá trị/gộp/gom thời gian), lọc theo toán tử hợp lệ của kiểu, sắp xếp, giới hạn; xem trước ≤ 200 dòng; kiểu hiển thị; xuất Excel/CSV; chia sẻ | `rpt.report.view` / `.manage` |
| `/dashboards`, `/dashboards/:id` | **Bảng điều khiển động**: lưới 12 cột (2 cột trên tablet, 1 cột trên điện thoại), thêm/sửa/xóa widget có xem trước, sắp xếp lên/xuống, chia sẻ | `rpt.report.view` / `rpt.dashboard.manage` |
| `/ai`, `/ai/:id` | **Trợ lý AI**: danh sách hội thoại, câu trả lời kèm “Đã tra cứu: …”, thẻ đề xuất (nội dung, “Chưa có gì được thực hiện”, Xác nhận/Từ chối qua hộp thoại), cảnh báo khi chưa cấu hình/hết ngân sách | `ai.assistant.use` |
| `/ai/proposals` | Hàng đợi đề xuất theo trạng thái | `ai.assistant.use` / `ai.action.confirm` |
| `/admin/ai` | Cấu hình AI: nhà cung cấp (khóa chỉ ghi), kiểm tra kết nối, ngân sách tháng, nhật ký sử dụng | `ai.provider.manage` |

Quy tắc biểu đồ: một trục y, bảng màu 8 màu cố định theo thứ tự (đã kiểm tra phân biệt cho người mù màu), đầu cột bo 4px, đường 2px, chú giải khi ≥ 2 chuỗi, mỗi biểu đồ có `aria-label` tóm tắt và nút “Xem dạng bảng”. Biểu đồ “Dự án theo trạng thái” ở trang chủ đã bỏ trục y thứ hai (giá trị HĐ xem ở bảng).

| `/admin/org` | **Cơ cấu tổ chức**: tab Phòng ban (cây, trưởng phòng, chi nhánh), Chi nhánh, Công ty (công ty mẹ, tiền tệ hạch toán khóa khi sửa) | `core.company.view` / `.manage` |
| `/admin/periods` | **Kỳ kế toán** theo năm: tạo 12 kỳ, thêm kỳ lẻ, chỉ hiện “Khóa sổ” cho kỳ kế tiếp và “Mở lại” cho kỳ khóa gần nhất (bắt buộc lý do) | `core.period.manage` / `core.period.reopen` |
| `/admin/workflows` | **Quy trình phê duyệt** theo loại chứng từ: phiên bản, phạm vi, ngưỡng giá trị; trình thiết kế bước (vai trò/người/quản lý, ANY/ALL, ngưỡng, SLA, leo thang, cho phép ủy quyền, sắp xếp); tắt quy trình | `wf.definition.manage` |
| `/delegations` | **Ủy quyền phê duyệt**: của tôi / toàn công ty, tạo (chọn đồng nghiệp theo tên, loại chứng từ, thời gian), hủy | đăng nhập / `wf.delegation.manage` |
| `/admin/hronline` | **Tích hợp HrOnline**: cấu hình (khóa chỉ ghi), kiểm tra, đồng bộ ngay, chu kỳ tự động, tự khóa người nghỉ việc; lấy chi phí nhân công theo kỳ; lịch sử đồng bộ (chi tiết lỗi); tab Nhân viên (lọc trạng thái/liên kết, liên kết tài khoản) | `core.integration.manage` |

| `/ai/os` | **Trung tâm điều hành AI**: thẻ dừng khẩn cấp (bắt buộc lý do), KPI (agent đang chạy, đang xử lý, chờ duyệt, lỗi 24 giờ, tỷ lệ tự động hóa 30 ngày, chi phí/token tháng), cài pilot mua hàng; tab Agent, Lượt chạy (lọc trạng thái), Quy trình (kích hoạt/tạm dừng), Sự kiện (mô phỏng), Chi phí | `ai.agent.view` (+ quyền điều khiển tương ứng) |
| `/ai/os/agents/:id` | **Chi tiết agent**: phiên bản (chỉ dẫn, mô hình, công cụ, giới hạn, ngưỡng tự chủ), đổi mức thực thi qua hộp thoại (lý do bắt buộc; EXECUTE khóa cho tới khi đạt đánh giá), vai trò/phạm vi danh tính, đăng ký sự kiện, chỉ số, bộ đánh giá + kết quả, bộ nhớ | `ai.agent.view` / `ai.agent.manage` / `ai.eval.run` |
| `/ai/os/runs/:id` | **Chi tiết lượt chạy**: bước, token/chi phí, lần thử, nhật ký công cụ kèm quyết định chính sách, đề xuất liên quan, hủy/chạy lại, phản hồi Đúng/Sai/Bịa dữ liệu | `ai.agent.view` / `ai.run.control` |
| `/projects/:id?tab=field` | **Hiện trường** (S1): thẻ số liệu (đang mở, mức cao, quá hạn, chờ xác nhận), cảnh báo đếm từ dữ liệu; danh sách lọc trạng thái/mức độ; “Báo vấn đề” với camera trực tiếp (`capture="environment"`), GPS tùy chọn; hàng chờ trên máy khi mất mạng (tự gửi khi có mạng, nút “Gửi lại”, báo cáo bị từ chối hiển thị lý do); hộp thoại vấn đề: ảnh TRƯỚC/SAU, nhận xử lý, ghi xử lý (khóa khi chưa có ảnh SAU), xác nhận/trả lại (ẩn với chính người xử lý), hủy | `prj.project.view`; thao tác cần `ops.issue.*` |
| `/projects/:id?tab=profit` | **Lợi nhuận** (S1): ba nhóm số liệu gắn nhãn **Thực tế / Kế hoạch / Dự báo**, cảnh báo nguồn doanh thu và chi phí chưa gắn mã; EV/CPI/SPI hoặc danh sách lý do chưa tính; bảng bất thường (mức, bằng chứng, giá trị rủi ro) + hộp thoại quyết định có ghi chú; xu hướng lợi nhuận theo ngày; bảng theo mã chi phí ghi rõ phương pháp EAC; nút “Chụp số liệu”, “Quét bất thường” | `fin.profit.view` (tab ẩn nếu thiếu); nút cần `fin.anomaly.manage` |
| `/contracts/:id?tab=clauses` | **Điều khoản (AI)** (S2): chọn/tải tệp hợp đồng, “Đọc điều khoản”, lịch sử lượt đọc (đề xuất/giữ/loại, nguồn chữ, số trang), cảnh báo mâu thuẫn; thẻ điều khoản có trích dẫn, trang, độ tin cậy, “Xem trang gốc” (tô sáng trích dẫn); Chờ xác nhận / Đã xác nhận / Đã loại; hộp xác nhận cho sửa loại/giá trị và báo mâu thuẫn; loại cần lý do; nhập tay |
| `/contracts/:id?tab=obligations` | **Nghĩa vụ & mốc** (S2): nghĩa vụ (bên, hạn, quá hạn, căn cứ), mốc hợp đồng (kế hoạch/thực tế, chậm, hủy) |
| `/contracts/:id?tab=claims` | **Sự kiện & khiếu nại** (S2): lời nhắc “AI chỉ soạn NHÁP”, sự kiện với nhãn hạn thông báo (còn n ngày/hôm nay/quá hạn), ghi nhận đã thông báo; hồ sơ khiếu nại (nhãn “AI soạn nháp”), chi tiết: cảnh báo, căn cứ, trình duyệt, ghi nhận đã gửi, kết quả, hủy/rút. Dùng được trên điện thoại |
| `/tenders/:id?tab=requirements` | **Yêu cầu hồ sơ** (S4): chọn/tải tệp HSMT (PDF/Word/Excel/.txt), “Đọc yêu cầu”, lượt đọc; checklist hồ sơ dự thầu; thẻ yêu cầu có trích dẫn, tệp, trang, độ tin cậy, “Xem trang gốc” (tô sáng), xác nhận/loại (cần lý do), đánh giá đáp ứng; nhập tay. Dùng được trên điện thoại |
| `/tenders/:id?tab=bid` | **Bid / No-Bid** (S4): tạo/đánh giá lại, bảng tiêu chí (trọng số, dữ kiện hệ thống, điểm gợi ý, điểm 0–5, ghi chú), điểm tổng, khuyến nghị + lý do + điều kiện, quyết định (chỉ người có quyền duyệt, cần lý do), cấu hình tiêu chí, lượt trước |
| `/tenders/:id?tab=pricing` | **Kịch bản giá** (S4, cần `tnd.pricing.view`): giá gói thầu, giá đã duyệt, thẻ kịch bản (giá gồm VAT, biên, tổng chi phí, hòa vốn, thành phần, độ nhạy), tạo/sửa/lưu trữ, “Trình giá theo kịch bản” (qua phê duyệt) |
| `/cashflow` | **Dòng tiền** (S3), 6 tab: *Tổng quan* (CEO/CFO: tiền hiện có, phải thu/trả, ngày bắt đầu thiếu tiền, cảnh báo, nhu cầu 30/60/90 ngày, tiền theo dự án, khoản quá hạn); *Dự báo* (chu kỳ, kỳ dự báo, kịch bản; 7 ô đầu kỳ/thu/chi/thuần/cuối kỳ/mức tối thiểu/funding gap – “Chưa xác định/Không tính được” khi thiếu dữ liệu; biểu đồ cột thu/chi + đường số dư, nút “Xem dạng bảng”; khoảng trống dữ liệu; danh sách khoản có nhãn loại dữ liệu + chứng từ nguồn; theo nhóm; chưa xếp được vào kỳ); *Kịch bản* (tạo/sửa/lưu trữ, so sánh với kế hoạch gốc); *Vốn lưu động*; *Ưu tiên thanh toán*; *Khoản dự kiến* (thêm/sửa/hủy có lý do – ẩn với người chỉ xem). Dùng được trên điện thoại |
| `/projects/:id?tab=cashflow` | **Dòng tiền dự án** (S3): như tab Dự báo, giới hạn một dự án + khoản dự kiến của dự án |

Tab Sự kiện của `/ai/os` (S1): lọc trạng thái, số lần thử, lỗi cuối, thời điểm thử lại kế tiếp; nút “Đưa lại hàng đợi” cho sự kiện `DEAD_LETTER`/lỗi (chỉ người có `ai.automation.manage`).

Thẻ đề xuất ở `/ai/proposals` ghi rõ nguồn (“Đề xuất của agent X” / “Quy trình tự động”), lý do chính sách và liên kết tới lượt chạy.

### Project Digital Twin (S5)
| Đường dẫn | Nội dung |
|---|---|
| `/projects/:id?tab=bim` | **BIM / Digital Twin** (S5): danh sách mô hình của dự án (mã, bộ môn, phiên bản hiện hành, số cấu kiện, trạng thái xử lý), thêm mô hình (`bim.model.manage`) |
| `/bim/models/:id` | **Mô hình BIM** (S5): đầu trang (dự án, bộ môn, phiên bản hiện hành, số cấu kiện đã liên kết, nút *Tải IFC*), cảnh báo liên kết bị mất / đang xử lý (trang tự cập nhật 3 giây/lần khi có phiên bản đang chờ). Tab **Mô hình 3D**: cột trái (chọn phiên bản, tìm cấu kiện, cây theo tầng/loại – bấm để cô lập, góc nhìn lưu/mở/xóa), giữa (thanh công cụ có nhãn cho bàn phím/cảm ứng: xem toàn bộ, phóng, xoay, phóng tới chọn, ẩn, cô lập, hiện tất cả, đo, mặt cắt + thanh trượt cao độ, chụp ảnh, tô màu theo mô hình/tiến độ 4D có ngày + chú giải/tình trạng liên kết; vùng 3D `role=application`; thanh trạng thái `aria-live`), phải (thông tin cấu kiện: định danh, khối lượng, 4D, chi phí 5D, liên kết ERP – che đối tượng không có quyền xem, lịch sử, thuộc tính IFC; khung **Gán liên kết** chỉ cho `bim.mapping.manage` trên phiên bản hiện hành). Tab **Phiên bản** (trạng thái, lỗi, cảnh báo đọc tệp, xử lý lại, so sánh), **Liên kết ERP** (liên kết bị mất + gợi ý, gán lại/gỡ có lý do; bảng mọi liên kết), **Tiến độ 4D** (ngày + thanh thời gian, bảng WBS kế hoạch/thực tế đã xác nhận/đường găng, phụ thuộc), **Chi phí 5D**, **Khối lượng**. Trên điện thoại: vùng 3D lên đầu, ba cột xếp dọc, không tràn ngang |

### Project Benchmark (S6)
| Đường dẫn | Nội dung |
|---|---|
| `/projects/:id?tab=benchmark` | **Benchmark** (S6): hồ sơ so sánh (loại, diện tích + nhóm, tầng, giá trị + nhóm, vùng/tỉnh, phương thức, hình thức HĐ, ngày) và hộp thoại cập nhật; bảng so sánh theo 6 nhóm A–F: giá trị dự án, trung vị nhóm, P25–P75, đánh giá, **số mẫu n/cần** – thiếu mẫu hiện huy hiệu “Không đủ mẫu” và lý do; bấm tên chỉ số mở định nghĩa/công thức/đơn vị/nguồn/kỳ/điều kiện/mẫu tối thiểu, dự án cùng nhóm được xem, dự án bị loại và lý do, benchmark ngành; chi phí theo mã gốc trên m²; lưu báo cáo |
| `/benchmark` | **Benchmark dự án** (menu Phân tích & AI): tab So sánh (theo dự án hoặc tiêu chí), Xếp hạng dự án, Rủi ro chi phí, Nhà cung cấp, Định nghĩa chỉ số (+ giới hạn hiện tại), Báo cáo đã lưu, Dữ liệu & chia sẻ (bộ dữ liệu, tính lại, chính sách + đồng ý theo loại dữ liệu, lịch sử) |

### Sustainability & Carbon (S7)
| Đường dẫn | Nội dung |
|---|---|
| `/projects/:id?tab=carbon` | **Carbon** (S7): thẻ tổng phát thải đã tính (ghi số bản ghi chưa tính), Scope 1/2/3, kg/m², mức đầy đủ dữ liệu; lời miễn trừ; bảng bản ghi thiếu hệ số; biểu đồ tháng xếp chồng theo Scope (chuyển dạng bảng); theo nguồn/vật liệu/thiết bị/thầu phụ; giả định & phương pháp; bảng dữ liệu hoạt động (lọc trạng thái tính, “Chưa tính” thay vì 0) + *Đồng bộ chứng từ*, *Nhập dữ liệu*; chi tiết bản ghi: lịch sử tính kèm nguồn hệ số, xác minh (ẩn với người nhập), sửa, hủy có lý do |
| `/sustainability` | **Phát triển bền vững** (menu Phân tích & AI): Tổng quan (lọc kỳ, theo công trình), Hệ số phát thải (thêm/thay thế/ngừng dùng/xác minh có tài liệu), Bất thường & gợi ý, So sánh vật liệu, Mục tiêu, Báo cáo ESG nháp (khoảng trống dữ liệu), Nhiên liệu thiết bị |

### Client Portal (S8)
| Đường dẫn | Nội dung |
|---|---|
| `/projects/:id?tab=client-portal` | **Cổng CĐT** (phía nhà thầu): Cấu hình & tài khoản (bật cổng, mục hiển thị, lời chào; tạo tài khoản → mật khẩu tạm hiện một lần; cấp/sửa/thu hồi quyền; đặt lại mật khẩu; khóa), Nội dung công bố (công bố từ danh sách đủ điều kiện, nhóm tài liệu, cảnh báo có phiên bản mới chưa công bố, thu hồi), Báo cáo (nháp → công bố/thu hồi), Phê duyệt (trình tài liệu đã công bố hoặc mốc, trình lại, hủy, lịch sử), Trao đổi, Lịch sử |
| `/client` | **Cổng chủ đầu tư** (bố cục riêng, không có menu nội bộ): danh sách dự án được cấp; một dự án → vào thẳng |
| `/client/projects/:pid/:section?` | Tab Tổng quan, Tiến độ (Gantt kế hoạch–thực tế có nhãn chữ trạng thái, chuyển dạng bảng; mốc; nghiệm thu), Tài liệu (phiên bản, tải, gửi tài liệu, góp ý), Hiện trường (ảnh, vấn đề), Báo cáo, Phê duyệt (hộp thoại quyết định nhập lại mật khẩu), Trao đổi, Mô hình BIM (3D chỉ đọc), Tài chính (khi được xem), Trợ lý, Lịch sử |
| `/client/account` | Đổi mật khẩu |

### Unified Intelligence (S9)
| Đường dẫn | Nội dung |
|---|---|
| `/intelligence` | **Trung tâm điều hành tổng hợp** (menu *Điều hành tổng hợp*): tab CEO 360, Giám đốc tài chính, Giám đốc dự án, Chỉ huy trưởng (dự án tôi phụ trách, lọc mức/tìm), Kế toán, Hàng đợi sự kiện (quyền tự động hóa); mọi khối có nhãn loại dữ liệu + thời điểm; nút *Tạo agent tổng hợp (mẫu)* |
| `/projects/:id?tab=intel` | **Tổng hợp 360**: mức rủi ro (đã lưu + tính trực tiếp), *Tính lại*, tóm tắt, yếu tố theo mảng (mức, giá trị, ngưỡng, loại, thời điểm, nguồn có liên kết, dữ liệu thiếu), thông báo mảng bị ẩn, các thẻ theo mảng, khuyến nghị (Nhận xử lý / Bỏ qua có lý do / Mở lại), diễn biến |
| `/apps` | **Ứng dụng** (App Launcher): chỉ ứng dụng người dùng có quyền |
| Thanh đầu trang | **Hỏi Conbase** (✨, Ctrl+J): câu hỏi tiếng Việt, gợi ý, trả lời có nhãn dữ liệu, chọn dự án, mở màn hình dữ liệu |
| `/ai/os?tab=autonomy` | **Mức tự chủ**: ma trận giới hạn agent × lĩnh vực × công cụ (L1–L5), thêm/ngừng, hiện cả giới hạn đã ngừng |

### Report Studio (Phase 1–5)
| Đường dẫn | Nội dung |
|---|---|
| `/studio` | **Report Studio** (menu *Phân tích & AI*): lối vào Khám phá số liệu, Mô hình dữ liệu, Báo cáo, Bảng điều khiển (chỉ khi có quyền), số liệu mô hình, lượt phân tích gần đây |
| `/studio/explore?m=&d=` | **Khám phá số liệu**: chọn chỉ tiêu theo nguồn/công thức (đánh dấu *Không có quyền*, *Nhạy cảm*), chiều (thời gian theo năm/quý/tháng/ngày), điều kiện; bảng có dòng *Tổng cộng*, biểu đồ một trục, cảnh báo, *Nguồn gốc số liệu* |
| `/studio/model?tab=` | **Mô hình dữ liệu & chỉ số**: chỉ tiêu (tạo/sửa công thức có kiểm tra trực tiếp, lịch sử phiên bản, ngừng dùng), chiều, nguồn & trường (mức nhạy cảm), quan hệ, nhật ký truy vấn |
| `/studio/reports` | **Báo cáo Studio** (Phase 2): danh sách báo cáo nhiều phần của mình/được chia sẻ |
| `/studio/reports/new`, `/studio/reports/:id/edit` | **Trình dựng báo cáo** 4 vùng: thiết lập (tên, chia sẻ, tham số, điều kiện chung) – dữ liệu (chỉ tiêu, trường tính có kiểm tra công thức, chiều) – các phần (KPI, Bảng, Ma trận, Biểu đồ, Văn bản; sắp xếp) – thuộc tính phần; *Xem trước*, *Lưu phiên bản mới* kèm lý do |
| `/studio/reports/:id` | **Xem báo cáo**: nhập tham số → *Chạy báo cáo*; phần không đủ quyền hiện *Không có quyền*; *Lịch sử* (khôi phục), *Chia sẻ*, *Sửa*, *Xóa* theo quyền |
| `/studio/dashboards` | **Dashboard Studio** (Phase 3): danh sách, *Tạo từ mẫu* theo vai trò, mục *Dành cho vai trò của bạn* |
| `/studio/dashboards/new`, `/studio/dashboards/:id/edit` | **Trình dựng dashboard**: thiết lập & bộ lọc chung – dữ liệu – lưới widget 12 cột (KPI, Cột, Đường, Vùng, Tròn, Vành khuyên, Bảng) – thuộc tính widget (lọc chéo, mức đi sâu, báo cáo chi tiết); *Xem trước*, *Lưu phiên bản mới* |
| `/studio/dashboards/:id` | **Xem dashboard**: bộ lọc chung, chọn giá trị → *Lọc các widget khác* / *Đi sâu* / *Mở báo cáo*, chip lọc chéo, *Lên một mức*; *Lịch sử*, *Chia sẻ*, *Vai trò*, *Sửa*, *Xóa* theo quyền; bấm trực tiếp vào cột/lát biểu đồ để chọn |
| `/studio/reports/new?ai=1`, `/studio/dashboards/new?ai=1` (và nút *Tạo bằng AI* trong trình dựng) | **Tạo bằng AI** (Phase 4, cần quyền trợ lý AI): nhập yêu cầu tiếng Việt → xem cảnh báo, cách AI hiểu từng cụm từ, phần không có dữ liệu, nguồn số liệu, danh sách thay đổi → *Áp dụng vào trình dựng* → kiểm tra số xem trước → *Lưu* |
| `/studio/templates` (nút *Từ mẫu Excel / ảnh* trên danh sách báo cáo, lối vào trên trang Studio) | **Báo cáo từ mẫu Excel / ảnh** (Phase 5): tải mẫu, *Mẫu của tôi*, bảng ánh xạ từng khối (độ chắc chắn, chọn lại dữ liệu tương ứng), *Tạo lại bản nháp*, cảnh báo, nguồn số liệu, xem trước → *Mở trong trình dựng* → *Lưu* |
| Trang báo cáo Studio: nút *Xuất tệp*, *Lập lịch gửi* | **Xuất tệp** (Phase 6): chọn Excel / PDF / CSV / Excel theo mẫu của tôi, theo dõi trạng thái lập tệp nền, *Tải tệp*; *Lập lịch gửi* mở lịch mới cho báo cáo |
| `/studio/schedules` (lối vào trên trang Studio; cần quyền quản lý báo cáo) | **Lịch gửi báo cáo**: danh sách lịch (thời gian giờ VN, định dạng, người nhận, lần tới, kết quả gần nhất); tạo/sửa (tìm người nhận nội bộ, tần suất, định dạng/mẫu, e-mail chỉ liên kết, tạm dừng); *Gửi ngay*; *Lịch sử gửi* – ai nhận, ai không và lý do; xóa |
| `/studio/exports` | **Tệp xuất của tôi**: tệp tự xuất và tệp nhận theo lịch (lập theo quyền của chính mình), trạng thái, ghi chú phần bị chặn, hạn tải, *Tải*; thông báo mở thẳng tệp |
| `/studio/insights` (lối vào trên trang Studio) | **Phân tích nâng cao**: thẻ *Dự báo* (biểu đồ thực tế liền / dự báo nét đứt / khoảng 80%, nhãn “Dự báo – không phải số thực tế”, bảng số liệu), *Bất thường* (theo tháng / đối tượng / trong cùng nhóm), *Biến động* (hai kỳ, đóng góp), *Liên phân hệ & khuyến nghị* (bảng chỉ số theo dự án, khuyến nghị có căn cứ và liên kết phân hệ); bộ lọc; *Giải thích bằng AI* (cần quyền AI); nguồn gốc số liệu; lịch sử phân tích của tôi. Dashboard có widget *Phân tích (AI Insight)* và mẫu *Bảng điều hành CEO/CFO* |

## Màn hình theo lộ trình
Tất cả màn hình trong phạm vi giai đoạn 0–8 và S1–S9 đã có. Màn hình mới tiếp tục dùng lại DataTable, Field, Modal, Tabs, workflow timeline và upload tài liệu hiện có.

## Cấu trúc thư mục `web/src`
`components/` · `layouts/` · `pages/` · `modules/` (workflow, documents, estimates, rfqs, vendors, purchasing, construction, finance, analytics, aios, intelligence, bim) · `hooks/` · `services/` (http, api, queryClient, tokenStore) · `stores/` (auth, ui, breadcrumb) · `types/` · `utils/` · `design-system/`.

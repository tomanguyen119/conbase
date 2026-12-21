# 00 – Báo cáo khảo sát hiện trạng (Giai đoạn 1 – Discovery)

Ngày khảo sát: 21/12/2026 · Mã nguồn: commit `9fe0ec6` (nhánh master) · Phạm vi: theo *MASTER PROMPT – Comprehensive ERP Business Logic Audit & Re-engineering*.

> Giai đoạn 1 **chỉ đọc mã**: không sửa code, không đổi CSDL, không chạy ứng dụng. Mọi nhận định dưới đây đều có bằng chứng `tệp:dòng` trong 5 báo cáo chi tiết ở thư mục [`discovery/`](discovery/).
> Đây là **phân tích tĩnh**. Chưa có kết quả PASS/FAIL nào. Mỗi lỗi sẽ được tái hiện bằng test trước khi sửa (Giai đoạn 4), đúng nguyên tắc "không báo cáo PASS khi chưa có bằng chứng kiểm thử".

## 1. Phương pháp

Năm nhóm khảo sát chạy song song, mỗi nhóm đảm nhận một hoặc vài vai chuyên gia trong Master Prompt. Tài liệu cũ (`docs/02`, `10`, `17`–`24`) chỉ dùng làm điểm xuất phát; mọi điểm trong đó đều được đối chiếu lại với mã.

| Nhóm | Agent | Báo cáo chi tiết |
|---|---|---|
| A | 01 Chiến lược & kiến trúc ERP · 09 Kiến trúc phần mềm, CSDL, bảo mật | [A_config_arch_db_security.md](discovery/A_config_arch_db_security.md) |
| B | 02 Quản lý dự án & WBS · 05 Hiện trường | [B_project_wbs_site.md](discovery/B_project_wbs_site.md) |
| C | 03 Dự toán, BOQ, CBS | [C_estimation_boq_cbs.md](discovery/C_estimation_boq_cbs.md) |
| D | 04 Mua sắm & hợp đồng · 06 Kiểm soát chi phí & tài chính | [D_procurement_contract_cost.md](discovery/D_procurement_contract_cost.md) |
| E | 07 Vật tư, thiết bị, nguồn lực · 08 Quy trình & luồng dữ liệu · 10 UX/UI | [E_resources_workflow_ux.md](discovery/E_resources_workflow_ux.md) |

Sau khi các nhóm báo về, người tổng hợp đã **tự đọc lại mã** của các lỗi mức High. Cột "Kiểm chứng" ở mục 4 ghi rõ lỗi nào đã được đọc lại.

**Giới hạn:** cách ly tenant chỉ được kiểm theo mẫu (7 phân hệ trên tổng 93 repository). Giao diện được đánh giá qua mã nguồn, chưa chạy thử trên trình duyệt.

## 2. Quy mô hệ thống hiện tại

| Hạng mục | Số liệu |
|---|---|
| Backend .NET 8 + Dapper | ~105.000 dòng C#, 33 controller, ~93 repository |
| Frontend React 18 + TS | ~58.000 dòng TSX, 36 nhóm trang |
| CSDL SQL Server | 101 migration (V001–V101), chạy cả SQL 2014 lẫn 2016+ |
| Kiểm thử backend | 1.215 test (gần nhất: pass cả ở chế độ 2016+ lẫn SQL 2014) |
| Mô phỏng toàn luồng | 10 dự án, 20 nhân viên, ~9.900 thao tác qua API (đợt chạy 19/12/2026) |

## 3. Mức đáp ứng theo Master Prompt

Thang đánh giá: ✅ có đủ · 🟡 một phần · ❌ chưa có.

### 3.1 Theo vai chuyên gia
| Agent | Lĩnh vực | Đánh giá | Điểm mạnh đã có | Khoảng trống chính |
|---|---|---|---|---|
| 01 | Mô hình kinh doanh & cấu hình | 🟡 | Ma trận phê duyệt đầy đủ (loại chứng từ, công ty/chi nhánh/dự án, ngưỡng giá trị, điều kiện, đồ thị, đa số); đa công ty, đa dự án | ❌ chọn loại hình doanh nghiệp, ❌ bật/tắt phân hệ, ❌ trạng thái cấu hình được (đang cố định bằng CHECK), ❌ trường tùy biến, ❌ mẫu in, ❌ hợp nhất tập đoàn / giao dịch nội bộ; vai trò mẫu chỉ hướng nhà thầu |
| 02 | Dự án & WBS | 🟡 | WBS tới 10 cấp, Gantt, CPM, baseline, tiến độ có xác nhận độc lập | ❌ nghiên cứu/phương án đầu tư/kế hoạch tổng thể, ❌ hoàn công, ❌ bàn giao, ❌ yêu cầu thay đổi (CR); hai bộ phụ thuộc/CPM tách rời (Task và WBS); CPM tính theo ngày lịch, chưa theo lịch làm việc; đóng dự án không có điều kiện |
| 03 | Dự toán, BOQ, CBS | 🟡 (lõi tốt) | Công thức tính bằng decimal; mẫu tổng hợp kinh phí có phiên bản; bộ giá đã phát hành bị khóa; ảnh chụp số liệu + mã kiểm tra; duyệt qua wf | ❌ tổng mức đầu tư (thiết bị, QLDA, tư vấn, dự phòng, chỉ số giá); ❌ hao hụt vật liệu; ❌ tính giá ca máy / giá nhân công; tra giá không xét kỳ hiệu lực; ngân sách không nhận chi phí chung |
| 04 | Mua sắm & hợp đồng | 🟡 | PR → RFQ niêm phong → chọn thầu → PO; giao hàng; HĐ nguyên tắc; VO chỉ ghi chênh lệch; bảo lãnh; thanh lý | ❌ kế hoạch đấu thầu / HSMT, ❌ đàm phán, ❌ đánh giá NCC sau hợp đồng (`core.PartnerEvaluation` chưa có mã ghi), ❌ loại HĐ tư vấn; HĐ/VO/PO không mang WBS/CBS |
| 05 | Hiện trường | 🟡 | Nhật ký, báo cáo tiến độ có xác nhận độc lập, QA/QC, NCR, an toàn, sự cố, hiện trường có ảnh + GPS (có đồng ý) + offline | ❌ tổ đội, ❌ vai trò TVGS, ❌ giấy phép làm việc; NCR chưa có hành động khắc phục / kiểm tra đóng; ❌ PWA cài đặt được (chưa có manifest) |
| 06 | Kiểm soát chi phí | 🟡 | Sổ chi phí COMMITTED / INCURRED / SETTLED; mỗi dòng chứng từ chỉ ghi một lần (unique index); nhập kho không ghi chi phí; ngân sách WBS×CBS có phiên bản; EAC/dự báo; quyết toán | Thiếu giai đoạn *accrued / recognized*; sổ chưa lưu người tạo, người duyệt, khối lượng, đơn giá; có các đường cộng trùng (mục 4) |
| 07 | Vật tư, thiết bị, nguồn lực | 🟡 | Kho có khóa theo kho, kiểm tồn dưới khóa, CSDL chặn tồn âm (hai người cùng xuất kho được xử lý đúng); lô, serial, kiểm kê | ❌ yêu cầu vật tư công trường → kho (menu hiện là đề nghị mua), ❌ giữ chỗ tồn, ❌ CO/CQ; thiết bị chưa có lịch điều động, chi phí bảo trì/nhiên liệu chưa vào giá thành; ❌ tổ đội, ca, năng suất, chấm công hiện trường |
| 08 | Quy trình & luồng dữ liệu | 🟡 | Engine phê duyệt hoàn chỉnh, 25 loại chứng từ; outbox giao dịch + idempotent | Chưa có quy trình mặc định khi khởi tạo; `ESTIMATE_ADJUSTMENT` thiếu handler; phiếu kho, báo cáo tiến độ, thanh lý thiết bị đi ngoài engine; tiến độ có 3 nguồn không đối chiếu; QC/NCR không nối với nghiệm thu |
| 09 | Kiến trúc, CSDL, bảo mật | ✅ / 🟡 | TenantId lấy từ JWT; ~94% cột `*Id` có FK; rowversion; khóa dòng ở kho/thanh toán/nghiệm thu; audit trong transaction (cấm UPDATE/DELETE) | Không có RLS ở CSDL; không có idempotency key cho chứng từ tài chính; 69 vòng lặp truy vấn N+1; audit/outbox không có chính sách lưu trữ; V001–V025 không có script rollback |
| 10 | UX/UI | 🟡 | Dashboard CEO, CFO, giám đốc dự án, kế toán; Report Studio; canvas thiết kế quy trình duyệt | ❌ **Business Process Center / nút "Sơ đồ nghiệp vụ"** (Phần IV–V của Master Prompt); thiếu dashboard QS, vật tư, mua hàng, kỹ thuật, kế hoạch; nhật ký / QC / NCR / ngân sách chỉ nằm trong tab dự án, chưa có danh sách xuyên dự án |

### 3.2 Theo các phần bắt buộc
| Phần | Yêu cầu | Đánh giá |
|---|---|---|
| III | Enterprise Business Configuration (loại hình, bật/tắt module, cấu hình trạng thái, trường, biểu mẫu) | ❌ – chỉ có cấu hình phê duyệt |
| IV | Business Process Center với sơ đồ toàn doanh nghiệp | ❌ |
| V | Nút "Sơ đồ nghiệp vụ" ở mỗi module, 4 cấp, trạng thái giao dịch thực | ❌ |
| VI | Ma trận liên thông module | 🟡 – liên thông hầu hết các chặng; **đứt ở hiện trường → nghiệm thu** (khối lượng nhập tay lại) và **QC → kho / nghiệm thu** (xem `discovery/E` mục B3) |
| VII | Kiểm thử E2E 24 bước + 17 ngoại lệ | 🟡 – có 1.215 test và mô phỏng 10 dự án; nhiều ngoại lệ (trùng chi phí, QC không đạt, vượt khối lượng hiện trường) **chưa có test** |
| VIII | AI agents có quyền hạn, không tự duyệt tài chính, có lịch sử | 🟡 – đã có AI OS (đề xuất → con người xác nhận, nhật ký hành động); cần rà lại theo danh sách 10 agent ở giai đoạn sau |
| IX | 20 tài liệu `docs/conbase-audit/` | Mới có báo cáo này; xem mục 6 |

## 4. Danh sách lỗi hợp nhất

Cột "Kiểm chứng": **Đọc lại** = người tổng hợp đã tự đọc lại mã và xác nhận logic; **Nhóm** = chỉ nhóm khảo sát đã đối chiếu mã. Tất cả đều cần test tái hiện trước khi sửa.

### 4.1 Mức High – ảnh hưởng tính đúng của số liệu tài chính, trạng thái hoặc bảo mật
| ID | Lỗi | Nguồn | Kiểm chứng |
|---|---|---|---|
| H-01 | Dự án đã **HỦY** có thể bị kích hoạt lại: cho phép hủy khi yêu cầu kích hoạt còn chờ duyệt, rồi handler duyệt đặt ACTIVE mà không kiểm trạng thái hiện tại (`Projects.cs:192-207`, `:286-290`) | B BUG-01 | Đọc lại |
| H-02 | **EAC cộng trùng**: tính `max(committed, incurred)` theo từng ô WBS×CBS; khi cam kết và thực hiện nằm ở hai ô khác nhau thì EAC dự án là tổng của cả hai (`CostControl.cs:135-140`). Test `CostAcceptanceTests.cs:51-99` dựng đúng kịch bản này nhưng không kiểm EAC | D B-01 | Đọc lại (công thức) |
| H-03 | **Ngân sách lập từ dự toán gộp VL + NC + M** của một công tác vào **một** mã chi phí, làm sai ngân sách theo CBS (`Budgets.cs:243`, `FinanceRepositories.cs:892-899`) | C B2 | Đọc lại |
| H-04 | **Vật tư không đạt QC vẫn tồn kho và xuất ra công trường được**, kéo theo ghi chi phí: `QcStatus` không được đọc ở bước ghi sổ hay xuất kho (`Inventory.cs:768`, `Construction.cs:639-671`) | E BUG-01 | Đọc lại |
| H-05 | **Nhật ký kiểm toán xem được xuyên công ty**: chỉ lọc theo tenant (`AdminRepository.cs:295-302`), mà vai trò mẫu DIRECTOR tự có `core.audit.view` (`Bootstrapper.cs:35`). Hệ quả: giám đốc công ty A đọc được giá dự thầu, thanh toán của công ty B | A B-03 | Đọc lại |
| H-06 | **Một vật tư có thể bị tính chi phí hai lần**: hóa đơn NCC không qua PO (hoặc nghiệm thu HĐ cung cấp), sau đó lại nhập kho thủ công và xuất cùng vật tư đó | D B-02 | Nhóm |
| H-07 | **Nhập BOQ từ Excel bị hủy cả tệp** khi một ô là kết quả công thức có nhiều số lẻ (quá 6 số lẻ ở khối lượng, quá 4 ở đơn giá; `Estimates.cs:777-778`); màn xem trước không báo | C B1 | Nhóm |
| H-08 | **Không lập được nghiệm thu khi dự án COMPLETED / ON_HOLD** (`Acceptance.cs:297`), trong khi quyết toán HĐ lại đòi không còn nghiệm thu mở, nên quy trình bị kẹt. Cần quyết định nghiệp vụ (mục 5) | B BUG-02 | Đọc lại |

### 4.2 Mức Medium-High / Medium
| ID | Lỗi | Nguồn |
|---|---|---|
| M-01 | Đơn vị định mức "100m3" không được quy đổi sang đơn vị dòng "m3", chỉ có cảnh báo, nên đơn giá có thể sai gấp 100 lần | C B5 |
| M-02 | Đóng hoặc quyết toán PO giao thiếu, giảm giá, trả hàng không giảm cam kết | D B-03 |
| M-03 | Hóa đơn / thanh toán NCC theo PO được chặn theo giá trị **đặt**, chưa theo giá trị **đã nhận** | D B-04 |
| M-04 | Chi phí thiết bị, chi lương, nhân công HrOnline: không đối chiếu chéo nên có thể ghi trùng, và đi ngoài chốt quyết toán / ngân sách / WBS | D B-05, E BUG-02 |
| M-05 | Phiếu chi trả nợ gốc vay và nộp thuế được phép ghi thành chi phí dự án | D B-06 |
| M-06 | Chênh lệch giữa giá hóa đơn và giá PO không phản ánh vào chi phí dự án | D B-07 |
| M-07 | Nghiệm thu nội bộ: hai bản nháp cùng được duyệt làm lũy kế vượt BOQ (chỉ kiểm lúc tạo, không kiểm khi trình/duyệt) | A B-01 |
| M-08 | Nghiệm thu không bị giới hạn bởi khối lượng hiện trường đã xác nhận | B BUG-06 |
| M-09 | Hoàn thành / đóng dự án khi còn nghiệm thu, hồ sơ thanh toán, NCR hoặc quyết toán đang mở | B BUG-04 |
| M-10 | Hạng mục WBS ngừng dùng vẫn tính trọng số, nên tiến độ không bao giờ đạt 100% | B BUG-03 |
| M-11 | Báo cáo tiến độ gắn được hạng mục BOQ thuộc WBS khác | B BUG-05 |
| M-12 | Hao phí "định mức" do client gửi lên, không đối chiếu với định mức thật, nên vượt qua được quy tắc "khác định mức phải ghi lý do" | C B3 |
| M-13 | Dòng nhập giá tay bị xếp vào K ở bảng tổng hợp nhưng vào VL/NC/M ở báo cáo, làm chi phí chung tính trên NC bị thiếu | C B4 |
| M-14 | Dự toán cũ không chuyển "đã thay thế", số phiên bản luôn là 1, nên nhiều dự toán đã duyệt tồn tại cùng lúc | C B7 |
| M-15 | Vẫn dùng được định mức / bộ giá đang nháp, đã ngừng hoặc đã lưu trữ; tra giá bỏ qua kỳ hiệu lực | C B8 |
| M-16 | Giao diện điền sẵn tỷ lệ 6,5 / 5,5 / 8% (`EstimateCalcDialogs.tsx:15`), trái nguyên tắc không ghi cứng giá trị pháp lý | C B9 |
| M-17 | Phiếu thu/chi từ tài khoản ngoại tệ bị buộc số nguyên (40,25 USD bị từ chối) | A B-02 |
| M-18 | Bấm gửi hai lần có thể tạo hai phiếu chi đã ghi sổ (chưa có idempotency key; cần kiểm thêm phía UI) | A B-05 |
| M-19 | Trạng thái cơ hội và gói thầu có thể lệch nhau | E BUG-03 |
| M-20 | Đơn giá ngày của điều động thiết bị được lưu nhưng không bao giờ tính vào chi phí | E BUG-04 |
| M-21 | Kho bị khóa nhập/xuất suốt thời gian kiểm kê chờ duyệt | E BUG-06 |
| M-22 | Kiểm tra chặn vượt ngân sách theo CBS bỏ qua cam kết HĐ/VO | D B-08 |

### 4.3 Mức Low
Danh sách đầy đủ nằm trong các báo cáo chi tiết: A B-04, B-06…B-08; B BUG-07…BUG-10; C B6, B10, B11; E BUG-05, BUG-07, BUG-08.

**Đã kiểm và không phải lỗi:** hai người cùng xuất một kho (đã khóa và kiểm lại dưới khóa); trùng dòng chứng từ trên sổ chi phí (unique index); thanh toán vượt công nợ (bị chặn); một nghiệm thu nằm trong hai hồ sơ thanh toán (bị chặn).

## 5. Các quyết định nghiệp vụ cần chủ đầu tư phần mềm chốt

| # | Câu hỏi | Phương án đề xuất |
|---|---|---|
| Q1 | Có được nghiệm thu khi dự án đã "Hoàn thành" không (H-08, M-09)? | Không cho chuyển "Hoàn thành" khi còn nghiệm thu, hồ sơ thanh toán, NCR hoặc quyết toán mở; cho phép nghiệm thu ở ON_HOLD với nghiệm thu đã lập trước khi tạm dừng |
| Q2 | Nghiệm thu vượt khối lượng hiện trường đã xác nhận (M-08): chặn hay cảnh báo? | Chặn mặc định, cho phép vượt khi có lý do và người duyệt thứ hai (cấu hình theo dự án) |
| Q3 | Kết quả QC "Đạt có điều kiện" (CONDITIONAL) có được xuất kho không? | Cho xuất, có ghi nhận điều kiện; FAIL thì khóa lô hoặc dòng, chuyển kho cách ly / trả NCC |
| Q4 | Phiếu chi trả nợ gốc vay, nộp thuế có bao giờ là chi phí dự án không (M-05)? | Không; chỉ lãi vay được phân bổ theo chính sách |
| Q5 | Bỏ các tỷ lệ điền sẵn 6,5 / 5,5 / 8% (M-16)? | Bỏ; bắt buộc chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo |
| Q6 | Hoàn trả vật tư từ công trường ghi giảm chi phí theo giá nào? | Giá của lần xuất gốc |

## 6. Đề xuất các đợt triển khai (Giai đoạn 2–7)

Nguyên tắc: sửa toàn vẹn số liệu trước, mở rộng tính năng sau. Mỗi lỗi có test tái hiện (FAIL) trước khi sửa và PASS sau khi sửa. Mọi thay đổi CSDL đi qua migration mới (V102 trở đi) kèm rollback.

| Đợt | Nội dung | Lỗi / khoảng trống xử lý | Tài liệu Master Prompt tương ứng |
|---|---|---|---|
| **1** | Toàn vẹn số liệu & bảo mật | H-01…H-08, M-01…M-11, M-17, M-18, M-22 | 06, 10, 17, 18, 19 |
| **2** | Liên thông chuỗi giá trị: khối lượng hiện trường → nghiệm thu; QC → kho / nghiệm thu; điều kiện đóng dự án; yêu cầu vật tư công trường → kho; chi phí thiết bị (ngày ca, bảo trì, nhiên liệu) vào giá thành | M-04, M-08, M-09, M-20 + khoảng trống B, E | 08, 09, 11, 13 |
| **3** | **Business Process Center**: sơ đồ 4 cấp, nút "Sơ đồ nghiệp vụ" ở mỗi phân hệ, chi tiết từng bước, trạng thái lấy từ giao dịch thật (dùng lại React Flow đã có) | Phần IV–V | 03, 12, 13, `workflows/` |
| **4** | Dự toán: tổng mức đầu tư, hao hụt, giá ca máy / giá nhân công theo dữ liệu doanh nghiệp khai báo, kỳ hiệu lực bộ giá, phiên bản dự toán | M-12…M-16 + khoảng trống C | 05 |
| **5** | Enterprise Business Configuration: chọn loại hình, gói cấu hình mặc định (module, menu, vai trò, quy trình duyệt mẫu), bật/tắt phân hệ theo tenant/công ty, vai trò CĐT / Ban QLDA / TVGS / QA-QC / HSE | Phần III | 02, 14, 15 |
| **6** | Dự án & nguồn lực: CR, hoàn công, bàn giao, tổ đội, ca, chấm công hiện trường, hợp nhất CPM, lịch làm việc trong CPM, dashboard QS / vật tư / mua hàng / kỹ thuật | khoảng trống B, E | 04, 09 |
| **7** | Tập đoàn: hợp nhất số liệu, giao dịch nội bộ, trường tùy biến, mẫu in, trạng thái cấu hình được | khoảng trống A | 01, 14 |

Đợt 1 có thể làm ngay sau khi chốt Q1–Q6. Các đợt 3, 5 và 7 là thay đổi lớn, sẽ có thiết kế riêng để duyệt trước khi viết mã.

**Liên quan triển khai demo.conbase.vn:** gói `conbase-20261219-2254-9fe0ec6` đang cài **không** chứa các bản sửa ở trên. Sửa xong mỗi đợt sẽ đóng gói mới và cập nhật bằng `deploy.ps1` (có sao lưu trước).

## 7. Tình trạng 20 tài liệu yêu cầu (Phần IX)

Báo cáo này cùng thư mục `discovery/` là đầu ra của Giai đoạn 1. Các tài liệu 01–20 **sẽ được viết khi giai đoạn tương ứng có kết quả thật** (cột cuối của mục 6). Không tạo trước tài liệu rỗng hay nội dung chưa có bằng chứng. Tài liệu hiện có trong `docs/` (01–27) sẽ được tham chiếu, không chép lại.

## 8. Cập nhật trạng thái

| Ngày | Nội dung |
|---|---|
| 21/12/2026 | **Đợt 1 hoàn tất trên mã nguồn**: H-01…H-08, M-01…M-22 (gồm cả M-04 thiết bị/nhân công, M-08, M-09, M-20 vốn dự kiến ở Đợt 2, phần có thể xử lý trong phạm vi toàn vẹn số liệu). Kết quả, kiểm thử, triển khai: `19_IMPLEMENTATION_CHANGELOG.md`; test case: `17_TEST_CASES.md`; rủi ro còn lại: `18_RISK_REGISTER.md`. Chưa triển khai lên máy chủ nào. |

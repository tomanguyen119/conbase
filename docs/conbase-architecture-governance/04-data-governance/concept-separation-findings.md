# Kiểm tra tách bạch 12 cặp khái niệm – phát hiện trong mã

Phương pháp: đọc mã tĩnh trên nhánh hiện tại (V001–V113, `src/`, `web/src`); không chạy ứng dụng, không chạy test (máy đang bận). Mọi kết luận có bằng chứng `tệp:dòng`.
Các lỗi đã sửa ở Đợt 1–2 (`docs/conbase-audit/19_IMPLEMENTATION_CHANGELOG.md`, `changelog/W2-*.md`) chỉ nhắc lại khi còn phần dư được ghi trong `18_RISK_REGISTER.md`
và đã kiểm lại trên mã. Thang mức: Critical (sai nghiệp vụ / sai lệch dữ liệu nghiêm trọng), High (ảnh hưởng nhiều phân hệ), Medium (một phân hệ), Low (cải tiến).
**Không có phát hiện mức Critical** trong lần kiểm này. Mọi đề xuất sửa cần ghi Decision Log trước khi giao Agent phụ trách; không phát hiện nào ở đây đã được sửa.

## 1. Kết quả kiểm tra theo từng cặp

| # | Cặp khái niệm | Hệ thống tách bạch? | Bằng chứng tách | Phát hiện liên quan |
|---|---|---|---|---|
| 1 | Dự toán ≠ ngân sách | **Có** – hai thực thể, hai luồng duyệt; ngân sách chỉ tham chiếu dự toán (`fin.Budget.EstimateId`); cổng và Cost Control đọc `fin.BudgetLine`, không đọc dự toán (`CostAllocationRepository.cs:324-326`) | `est.Estimate` (V002:1098), `fin.Budget` (V002:2847) | F-05 (số "ngân sách" nhập tay trên dự án) |
| 2 | Ngân sách ≠ giá trị HĐ | **Có** ở bảng nguồn; tóm tắt sổ hiển thị riêng `BudgetAmount` và `ContractValue` (`PurchaseRepositories.cs:757`) | `fin.Budget` vs `ctr.Contract.CurrentValue` | F-04, F-05 (cả hai số trên tóm tắt là bản sao trên `prj.Project`) |
| 3 | Giá trị HĐ ≠ giá trị thi công | **Có** – giá trị thi công không lưu, chỉ tính (đối chiếu tiến độ – nghiệm thu `W2-05.md:74`; EV = ngân sách × % WBS, `CostControl.cs:55`) | | – |
| 4 | KL thực hiện ≠ KL nghiệm thu | **Có** – `ops.ProgressEntry` vs `acp.AcceptanceLine`; chốt chặn vượt KL hiện trường (V102) | `Acceptance.cs:250-262`, `AcceptanceRepositories.cs:253-262` | F-10 |
| 5 | KL nghiệm thu ≠ KL thanh toán | **Có** – hồ sơ thanh toán là chứng từ riêng; Gross = Σ nghiệm thu đã duyệt, trừ tạm ứng, giữ lại, khấu trừ; xác nhận ≤ Net (`Claims.cs:96`, `:210`) | `acp.PaymentClaim` (V002:2649); `UX_acp_PaymentClaimAcceptance_1` | Ghi nhận: thanh toán theo **giá trị**, không lưu KL thanh toán; một biên bản chỉ vào trọn một hồ sơ (không thanh toán một phần biên bản). Là giới hạn thiết kế, không phải lẫn khái niệm |
| 6 | Cam kết ≠ thực tế | **Có** ở sổ (stage COMMITTED vs INCURRED, CHECK V002:3030); EAC theo nhóm cam kết không cộng trùng (H-02, `CostControl.cs:9-17`) | | F-01 |
| 7 | Nhập kho ≠ đã sử dụng | **Có** – RECEIPT/TRANSFER_IN không ghi chi phí (`Operations.cs:28`); hóa đơn theo PO không ghi INCURRED (`Debts.cs:450-451`) | | F-02 (kênh nghiệm thu HĐ cung cấp coi hàng giao là chi phí) |
| 8 | Xuất kho ≠ toàn bộ chi phí khi còn tồn công trường | **Một phần** – có kho công trình (SITE) và chuyển kho không ghi chi phí; nhưng xuất kho ghi INCURRED ngay | `Inventory.cs:711-716`, `:400` | F-07 |
| 9 | Tạm ứng ≠ chi phí | **Có** – payable `ADVANCE` (`Debts.cs:300-307`); khi chi chỉ ghi SETTLED (`Payments.cs:500-502`); thu hồi qua `AdvanceRecovery` | | F-12 (tên chỉ tiêu "SettledCost") |
| 10 | Phải trả ≠ đã chi | **Có** – `fin.Payable` (Amount/PaidAmount/OpenAmount) vs SETTLED khi lệnh chi CONFIRMED (`Payments.cs:495-502`) | | F-08 (phiếu chi khác ghi thực tế và đã chi cùng lúc) |
| 11 | Phát sinh thi công ≠ phát sinh HĐ được duyệt | **Có** cho VO: chỉ VO APPROVED cộng giá trị/KL HĐ và ghi sổ (`Contracts.cs:686-700`); nghiệm thu bị giới hạn bởi `ContractQuantity + VariationQuantity` (CHECK V002:2103); `AcceptanceLine.VariationLineId` không được dùng nên không thể nghiệm thu dòng VO chưa duyệt | | F-06, F-09 |
| 12 | Hoàn thành công việc ≠ hoàn thành nghiệm thu | **Có** – % WBS từ báo cáo xác nhận; nghiệm thu là chứng từ riêng; đồng bộ WBS → công việc không đổi trạng thái công việc (`W2-08.md` D5 ý 3) | | F-11 |

Các phân biệt bổ sung:
- **Dự toán ban đầu / được duyệt / điều chỉnh**: `est.Estimate.VersionNo`, Status APPROVED/SUPERSEDED (V106), `EstimateType` REVISED – có; loại chứng từ ESTIMATE_ADJUSTMENT không có handler (F-13).
- **Giá trị thực hiện / nghiệm thu / thanh toán / quyết toán**: lưu ở bốn nơi khác nhau (tính từ `ops.ProgressEntry`; `acp.AcceptanceLine.Amount`; `acp.PaymentClaim`; `acp.FinalSettlement`) – tách đúng.
- **COMMITTED / INCURRED / SETTLED vs Budget / Commitment / Actual / Forecast / Settlement**: ánh xạ ở `01-business-domain/business-glossary.md` §1; điểm dễ nhầm là SETTLED (= tiền) với Settlement (= quyết toán) – F-12.

## 2. Danh sách phát hiện

### F-01 – High – Kiểm soát ngân sách chỉ tính cam kết, bỏ qua chi phí thực tế không qua cam kết
- **Bằng chứng**: `EnsureBudgetAsync` chỉ lấy dòng `Stage == Committed` (`Finance/CostAllocation.cs:484-485`). Các nguồn chỉ ghi INCURRED, không có COMMITTED: EXPENSE (`Expenses.cs:318`),
  AP_INVOICE trực tiếp (`Debts.cs:451`), LABOR (`Budgets.cs:617-620`), EQUIPMENT (`Equipment.cs:578,726,774`), CASH_VOUCHER (`CashVouchers.cs:456`), EQUIPMENT_DEPRECIATION (`Depreciation.cs:176`),
  STOCK xuất từ tồn không mua bằng PO dự án. EXPENSE và AP_INVOICE nằm trong `Blockable` (`CostAllocation.cs:30-31`) nhưng không bao giờ bị kiểm vì không có dòng COMMITTED.
  Tóm tắt sổ: `BudgetRemaining = BudgetAmount − Σ COMMITTED` (`PurchaseRepositories.cs:757-758`); cảnh báo AI so `BudgetAmount` với cam kết (`AiOsRepository.cs:705-710`).
- **Hệ quả**: dự án đặt BLOCK vẫn vượt ngân sách qua các kênh trên; "ngân sách còn lại" cao hơn thực tế. Cost Control (EAC) thì đúng hơn vì tính theo nhóm cam kết (`CostControl.cs:9-17`) → hai màn hình khác số.
- **Phân hệ**: Tài chính / Cost Control, Phiếu chi phí, Hóa đơn NCC, Kho, Nhân công, Thiết bị, AI OS.
- **Đề xuất**: định nghĩa một chỉ tiêu "mức sử dụng ngân sách" = Σ theo nhóm cam kết max(cam kết, thực tế) + thực tế không thuộc cam kết nào (cùng logic EAC D1-04), dùng chung cho cổng BLOCK, tóm tắt sổ và cảnh báo AI; cổng kiểm cả INCURRED của nguồn không có cam kết.

### F-02 – High – Trùng chi phí giữa nghiệm thu HĐ cung cấp / HĐ thuê thiết bị và kênh kho / thiết bị
- **Bằng chứng**: duyệt nghiệm thu ghi INCURRED cho mọi HĐ chiều COST, không phân biệt `ContractType` (`Acceptance.cs:772-790`; không có xử lý SUPPLY trong `Acceptance.cs`). Phiếu nhập thủ công
  (không PO) rồi xuất kho cùng vật tư ghi INCURRED lần nữa (`Inventory.cs:711-716`). Chốt H-06 chỉ áp cho hóa đơn NCC (`Debts.cs:568-580`); `18_RISK_REGISTER.md` mục D1-05 ghi rõ nhánh
  "nghiệm thu HĐ cung cấp + nhập kho thủ công" chưa xử lý. Thiết bị: tính đơn giá ngày (`Equipment.cs:562-579`) không kiểm HĐ thuê; chỉ chi phí RENTAL nhập tay nhận **cảnh báo** khi thiết bị gắn HĐ thuê (`Equipment.cs:799-800`), trong khi nghiệm thu HĐ EQUIPMENT_RENTAL cũng ghi INCURRED.
- **Hệ quả**: cùng một vật tư / một tháng thuê máy được tính hai lần vào chi phí thực tế, EAC, lợi nhuận, quyết toán chi phí.
- **Phân hệ**: Nghiệm thu, Kho, Thiết bị, Hợp đồng, Cost Control.
- **Đề xuất**: quy tắc lõi "một chi phí – một kênh thực hiện": HĐ SUPPLY ghi thực tế qua kho (nghiệm thu HĐ cung cấp chỉ xác nhận giao hàng, không ghi INCURRED) hoặc ngược lại theo cấu hình dự án; điều động thiết bị gắn HĐ thuê không cho bật đơn giá ngày (hoặc nghiệm thu HĐ thuê không ghi INCURRED cho thiết bị đã tính đơn giá ngày). Chặn ở server, có test.

### F-03 – High – Chi phí nghiệm thu thầu phụ mất CBS
- **Bằng chứng**: nghiệm thu ghi `CostCodeId = null` (`Acceptance.cs:772,782,788`) dù `acp.AcceptanceLine.BoqItemId → est.BoqItem.CostCodeId` có sẵn (V003 FK `est.BoqItem.CostCodeId`).
  Khi biên bản có `WbsItemId`, `fn_ProjectCostAllocated` không kế thừa phân bổ HĐ (`V110__po_settlement_allocation.sql:36`) → dòng nằm ở ô (WBS, CBS = null).
- **Hệ quả**: so sánh ngân sách – thực tế theo CBS sai cho khoản mục thầu phụ (thường là khoản lớn nhất); cổng vượt ngân sách theo mã không thấy phần này. Chi tiết `wbs-cbs-mapping.md` G-1.
- **Phân hệ**: Nghiệm thu, Cost Control, Ngân sách, Quyết toán chi phí.
- **Đề xuất**: lấy CBS theo dòng BOQ, rồi theo phân bổ CBS của HĐ, rồi mặc định theo `ContractType`; sửa fn để kế thừa CBS của HĐ khi biên bản chỉ có WBS.

### F-04 – Medium – Giá trị HĐ lưu hai nơi, không đồng bộ khi dự án chưa liên kết HĐ chủ đầu tư
- **Bằng chứng**: `prj.Project.ContractValue` (V002:847) chỉ được đồng bộ từ `ctr.Contract.CurrentValue` khi `InvestorContractId` có giá trị (`ContractRepository.cs:168-182`); dự án chưa liên kết giữ số nhập tay và
  bị khóa sau kích hoạt với thông báo "chỉ thay đổi qua phụ lục/phát sinh" (`Projects.cs:165-166`) – nhưng VO không cập nhật dự án chưa liên kết. Tóm tắt sổ đọc `p.ContractValue` (`PurchaseRepositories.cs:719`).
- **Phân hệ**: Dự án, Hợp đồng, báo cáo/dashboard đọc `prj.Project`.
- **Đề xuất**: bắt buộc liên kết HĐ doanh thu khi kích hoạt dự án có HĐ, hoặc tính `ContractValue` từ Σ HĐ doanh thu hiệu lực; coi cột trên dự án là chỉ đọc.

### F-05 – Medium – "Ngân sách" lưu hai nơi
- **Bằng chứng**: `prj.Project.BudgetAmount` nhập tay khi chưa có ngân sách hiện hành (`ProjectRepository.cs:112`), bị ghi đè khi duyệt ngân sách (`FinanceRepositories.cs:983`); Cost Control và cổng BLOCK đọc
  `fin.BudgetLine` và bỏ qua dự án không có ngân sách hiện hành (`CostAllocationRepository.cs:319`), còn tóm tắt sổ và cảnh báo AI đọc `BudgetAmount` (`PurchaseRepositories.cs:719`, `AiOsRepository.cs:705-710`).
- **Phân hệ**: Dự án, Tài chính, AI OS.
- **Đề xuất**: `BudgetAmount` chỉ đọc, = tổng ngân sách hiện hành (0 khi chưa có); số dự kiến ban đầu đặt tên riêng (ví dụ "giá trị đầu tư dự kiến") nếu cần.

### F-06 – Medium – Nhãn "Phát sinh" dùng cho cả chi phí thực tế và VO
- **Bằng chứng**: `ledgerStage = { COMMITTED: 'Cam kết', INCURRED: 'Phát sinh', … }` (`web/src/utils/labels.ts:237`); cột "Phát sinh" của lợi nhuận/WBS (`web/src/modules/intelligence/ProfitTab.tsx:170,189`,
  `web/src/modules/estimates/ProfitByWbsCard.tsx:17`); đồng thời VO là "Phát sinh hợp đồng" (`web/src/layouts/navigation.ts:165`), "Phát sinh đã duyệt" (`web/src/modules/finance/ContractFinanceCard.tsx:105`).
- **Hệ quả**: người dùng/Agent đọc "phát sinh" có thể hiểu nhầm chi phí thực tế thành phát sinh HĐ và ngược lại (cặp 6 và 11).
- **Phân hệ**: Web (tài chính, lợi nhuận, dự toán).
- **Đề xuất**: INCURRED = "Thực hiện" / "Chi phí thực tế"; "Phát sinh" chỉ cho VO (glossary §5).

### F-07 – Medium – Xuất kho ghi toàn bộ chi phí dù vật tư còn nằm ở công trường
- **Bằng chứng**: ISSUE có dự án ghi INCURRED ngay khi ghi sổ (`Inventory.cs:711-716`), kể cả xuất từ kho công ty thẳng cho dự án (`Inventory.cs:821-826`: phiếu ISSUE nhận dự án từ đầu vào hoặc từ kho); chỉ RETURN_FROM_SITE đảo lại. Không có trạng thái
  "đã cấp ra công trường, chưa sử dụng" ngoài việc dùng kho SITE (`Inventory.cs:400`), không có kiểm kê vật tư hiện trường ngoài kho.
- **Hệ quả**: chi phí thực tế kỳ báo cáo cao hơn mức sử dụng khi vật tư cấp trước còn tồn tại hiện trường; CPI, lợi nhuận kỳ lệch.
- **Phân hệ**: Kho, Cost Control.
- **Đề xuất**: quyết định nghiệp vụ (chính sách doanh nghiệp/dự án): bắt buộc qua kho SITE với dự án có kho công trình, hoặc thêm kiểm kê tồn hiện trường cuối kỳ ghi điều chỉnh INCURRED.

### F-08 – Medium – Phiếu chi khác: thực tế ghi gồm VAT và gộp "phải trả" với "đã chi"
- **Bằng chứng**: phân bổ phiếu chi ghi cùng số tiền cho cả INCURRED và SETTLED (`CashVouchers.cs:456-459`); `pay.CashVoucher` chỉ có `Amount`, không tách VAT (V042:25) – trái quy ước INCURRED trước VAT (`Ledger.cs:9`).
- **Hệ quả**: chi phí thực tế có thể lẫn VAT đầu vào khi phiếu chi khác dùng cho khoản có hóa đơn; không có giai đoạn công nợ cho kênh này (chấp nhận được với chi ngay). Mức độ phụ thuộc dữ liệu thực tế – **cần xác minh**.
- **Phân hệ**: Thanh toán (phiếu chi), Cost Control.
- **Đề xuất**: chỉ cho phân bổ dự án với loại phiếu chi không có hóa đơn VAT; khoản có hóa đơn đi qua phiếu chi phí (EXPENSE, tách VAT).

### F-09 – Medium – Khiếu nại được chấp nhận không chuyển thành VO; chưa có "phát sinh hiện trường" có giá trị
- **Bằng chứng**: `ctr.Claim.AwardedAmount` (V011:256) không được đọc ở luồng HĐ/sổ chi phí (chỉ có trong `ContractIntelligence*`, `ContractIntelRepository.cs`); `ctr.Variation` không có cột liên kết khiếu nại (V002:2123);
  `ops.FieldIssue` không có khối lượng/tiền (V010:16-45).
- **Hệ quả**: giá trị CĐT chấp nhận không vào giá trị HĐ, doanh thu cam kết nếu không ai lập VO; không theo dõi được phát sinh hiện trường chờ hợp thức hóa.
- **Phân hệ**: Hợp đồng, Hiện trường, Doanh thu.
- **Đề xuất**: khi khiếu nại ACCEPTED/PARTIALLY_ACCEPTED có tiền → bắt buộc lập VO tham chiếu khiếu nại (thêm liên kết); thêm danh sách phát sinh hiện trường (KL, ước giá, trạng thái → VO).

### F-10 – Medium – Chốt KL hiện trường không áp cho hạng mục chưa có báo cáo tiến độ
- **Bằng chứng**: `if (!site.TryGetValue(l.BoqItemId, out var s) || !s.Tracked) continue;` (`Acceptance.cs:258`), `Tracked` = có ít nhất một báo cáo (`AcceptanceRepositories.cs:257-258`); dòng lump-sum không có BoqItem; rủi ro đã ghi ở `18_RISK_REGISTER.md` D1-02.
- **Hệ quả**: KL nghiệm thu có thể không có KL thực hiện tương ứng (cặp 4).
- **Phân hệ**: Nghiệm thu, Hiện trường.
- **Đề xuất**: thêm lựa chọn chính sách dự án REQUIRE_SITE (cấu hình cấp dự án) như đã nêu trong rủi ro D1-02.

### F-11 – Low – Đóng/hoàn thành dự án không xét công việc đã xong nhưng chưa nghiệm thu
- **Bằng chứng**: điều kiện đóng chỉ đếm nghiệm thu/hồ sơ TT/NCR/quyết toán **đang mở** (`ProjectRepository.cs:128-137`); đối chiếu tiến độ – nghiệm thu chỉ là API đọc (`W2-05.md:74`).
- **Đề xuất**: cảnh báo (không chặn) khi WBS 100% còn giá trị HĐ chưa nghiệm thu.

### F-12 – Low – Trùng tên "Settled / Settlement"
- **Bằng chứng**: Stage `SETTLED` = tiền (`Ledger.cs:10`); `SourceType SETTLEMENT` = quyết toán HĐ (`Commercial.cs:209-210`); `fin.CostSettlement` = quyết toán chi phí (V067); `PO_SETTLEMENT`;
  chỉ tiêu `ProjectCostSummary.SettledCost` (`Ledger.cs:38-44`) và `CostSettled` trong `rpt.vw_ProjectProfitability` (V067:198) gồm cả tiền tạm ứng.
- **Đề xuất**: quy ước nhãn theo glossary §5; đặt tên hiển thị "Đã chi" thay cho "chi phí đã quyết toán".

### F-13 – Low – Loại chứng từ ESTIMATE_ADJUSTMENT không có handler
- **Bằng chứng**: hằng số và danh sách loại chứng từ (`Domain/Constants.cs:85,117`); không có handler nào (tìm `EstimateAdjustment` trong `src/`: chỉ `Constants.cs`). Đã nêu ở `00_DISCOVERY_REPORT.md` §3.1 Agent 08.
- **Đề xuất**: bỏ khỏi danh sách cấu hình quy trình hoặc định nghĩa "dự toán điều chỉnh" = phiên bản dự toán mới (ESTIMATE_VERSION).

### F-14 – Low – Giá trị VO được duyệt luôn bằng giá trị đề xuất
- **Bằng chứng**: `UPDATE ctr.Variation SET Status = N'APPROVED', ApprovedAmount = ProposedAmount` (`ContractRepository.cs:430`); sổ ghi `ProposedAmount` (`Contracts.cs:699`); web có ô "Giá trị duyệt" riêng (`web/src/pages/contracts/ContractPages.tsx:433`).
- **Đề xuất**: nếu nghiệp vụ cần duyệt giá trị khác đề xuất, người duyệt phải trả lại để sửa (giữ như hiện nay) – ghi rõ trong quy trình; không cần đổi mã.

## 3. Tóm tắt

| Mức | Số phát hiện | Mã |
|---|---|---|
| Critical | 0 | – |
| High | 3 | F-01, F-02, F-03 |
| Medium | 7 | F-04 … F-10 |
| Low | 4 | F-11 … F-14 |

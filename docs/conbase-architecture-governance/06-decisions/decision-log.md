# Nhật ký quyết định nghiệp vụ (Decision Log)

Mọi quyết định nghiệp vụ của ConBase được ghi ở đây theo thứ tự thời gian. Chi tiết từng quyết định theo mẫu "BUSINESS ARCHITECTURE DECISION" nằm ở `approved-decisions.md` / `rejected-decisions.md` / `pending-decisions.md`.

Trạng thái: Proposed · Under Review · Approved · Rejected · Implemented · Verified · Superseded.
"Verified" chỉ dùng khi có test tự động PASS ở cả chế độ SQL Server thường và chế độ SQL 2014 (legacy).

| ID | Ngày | Nội dung tóm tắt | Người chốt | Phân loại | Trạng thái | Bằng chứng |
|---|---|---|---|---|---|---|
| BAD-001 (Q1) | 21/12/2026 | Không chuyển dự án sang Hoàn thành / Đóng khi còn nghiệm thu, hồ sơ thanh toán, NCR, quyết toán mở; ON_HOLD vẫn trình / duyệt được nghiệm thu lập trước khi tạm dừng | Chủ sản phẩm | Core | Verified | changelog D1-03, W2-06; `ProjectOpenItemsDetailTests` |
| BAD-002 (Q2) | 21/12/2026 | Nghiệm thu vượt khối lượng hiện trường đã xác nhận: chặn mặc định; cho vượt khi có lý do + người duyệt thứ hai, cấu hình theo dự án | Chủ sản phẩm | Configurable (theo dự án) | Verified | changelog D1-02, W2-05 |
| BAD-003 (Q3) | 21/12/2026 | QC CONDITIONAL được xuất kho, có ghi điều kiện; FAIL khóa tồn, chỉ chuyển kho cách ly hoặc trả NCC | Chủ sản phẩm | Core | Verified | changelog D1-06, W2-06; `InventoryQcConditionTests` |
| BAD-004 (Q4) | 21/12/2026 | Nợ gốc vay và nộp thuế không bao giờ là chi phí dự án; chỉ lãi vay được phân bổ theo chính sách | Chủ sản phẩm | Core | Verified | changelog D1-05 |
| BAD-005 (Q5) | 21/12/2026 | Không điền sẵn tỷ lệ chi phí (6,5 / 5,5 / 8%); bắt buộc chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo | Chủ sản phẩm | Core (không ghi cứng giá trị pháp lý) | Verified | changelog D1-08, W2-07 |
| BAD-006 (Q6) | 21/12/2026 | Vật tư trả về từ công trường ghi giảm chi phí theo giá của lần xuất gốc | Chủ sản phẩm | Core | Verified | changelog D1-06 |
| BAD-007 (D2-1) | 21/12/2026 | Liên kết chất lượng → nghiệm thu theo dự án OFF / WARN / BLOCK, mặc định WARN | Chủ sản phẩm (xác nhận 21/12/2026, BAD-P09) | Configurable (theo dự án) | Implemented | changelog W2-05; `AcceptanceQualityLinkTests` |
| BAD-008 (D2-2) | 21/12/2026 | Chi phí bảo dưỡng hoàn thành ghi vào dự án mà thiết bị được điều động vào ngày hoàn thành; không điều động → không ghi dự án | như trên | Core | Implemented | changelog W2-01; `EquipmentCostChainTests` |
| BAD-009 (D2-3) | 21/12/2026 | Chi phí thiết bị và nhân công chịu cổng WBS đã quyết toán và dự án đã đóng / hủy (PROJECT_NOT_OPEN) | như trên | Core | Implemented | changelog W2-01, W2-02; `LaborCostGateTests`, `EquipmentCostChainTests` |
| BAD-010 (D2-4) | 21/12/2026 | Lãi vay (LOAN_INTEREST) định khoản vào chi phí tài chính qua vai trò tài khoản INTEREST_EXPENSE của tenant; không gán vai trò → báo ROLE_MISSING | như trên | Configurable (sơ đồ tài khoản tenant) | Implemented | changelog W2-07 |
| BAD-011 (D2-5) | 21/12/2026 | Trùng chi phí chắc chắn thì chặn; nghi trùng chỉ cảnh báo | như trên | Core | Implemented | changelog W2-01 |
| BAD-012 | 21/12/2026 | Business Process Center: danh mục quy trình là mã tĩnh có test, số liệu đếm từ bảng nghiệp vụ thật theo quyền và phạm vi dữ liệu; không tạo bảng trùng | Nhóm triển khai | Core (cách hiển thị) | Under Review (đang làm Đợt 3) | `docs/conbase-audit/03_BUSINESS_PROCESS_CENTER.md` |
| BAD-013 | 21/12/2026 | Cấu hình doanh nghiệp dùng lại `core.Setting`, `core.LookupValue`, `core.NumberSequence`; áp gói loại hình chỉ thêm, không xóa; tắt phân hệ không xóa dữ liệu, có xem trước | Nhóm triển khai | Configurable | Proposed | `docs/conbase-audit/05_ENTERPRISE_BUSINESS_CONFIGURATION.md` |
| BAD-014 | 21/12/2026 | Không thay CHECK trạng thái gốc của chứng từ tài chính; bước nghiệp vụ bổ sung (vd. "Chờ TVGS ký") cấu hình bằng bước duyệt `wf`; nhãn trạng thái theo tenant chỉ đổi chữ hiển thị | Nhóm triển khai | Core + Configurable | Proposed | `docs/conbase-audit/07_GROUP_CONSOLIDATION.md` §4 |
| BAD-015 | 21/12/2026 | Báo cáo hợp nhất tập đoàn chỉ đọc, chỉ gồm công ty người xem được gán; khác tiền hạch toán thì từ chối cộng (GROUP_CURRENCY_MISMATCH); loại trừ nội bộ qua `core.Partner.LinkedCompanyId`, không tự sinh bút toán | Nhóm triển khai | Core | Proposed | `docs/conbase-audit/07_GROUP_CONSOLIDATION.md` §1 |
| BAD-016 | 21/12/2026 | EAC: dòng quyết toán đơn hàng (PO_SETTLEMENT) cùng nhóm cam kết với đơn (P:); cam kết mở = max(cam kết − thực hiện, 0) cho cam kết dương | Nhóm triển khai (giải quyết xung đột C-001) | Core | Verified | `CostControlEacTests` (unit + integration), `ProcurementCostIntegrityTests` |
| BAD-017 | 21/12/2026 | Thiết bị: chi phí nhập tay vào dự án đã đóng / hủy bị chặn; thu hồi máy vẫn tính nốt đơn giá ngày (không chặn ReturnAsync, tránh kẹt máy IN_USE) | Nhóm triển khai (giải quyết câu hỏi AQ-07-01) | Core | Implemented | `EquipmentCostChainTests.Operating_cost_is_refused_on_a_closed_or_cancelled_project_but_allowed_on_a_completed_one` |
| BAD-018 (P01) | 21/12/2026 | Không cho chuyển dự án Hoàn thành / Đóng khi còn thiết bị đang điều động (mở rộng Q1) | Chủ sản phẩm | Core | Approved | pending-decisions.md BAD-P01 |
| BAD-019 (P02) | 21/12/2026 | NCR có hạng mục WBS (tùy chọn, mặc định từ phiếu kiểm tra); NCR mở có WBS được xét khi nghiệm thu | Chủ sản phẩm | Core | Approved | BAD-P02 |
| BAD-020 (P03) | 21/12/2026 | Điều động thiết bị có WBS tùy chọn; đơn giá ngày, bảo dưỡng lấy WBS của điều động | Chủ sản phẩm | Configurable | Approved | BAD-P03 |
| BAD-021 (P04) | 21/12/2026 | Hàng giao thẳng ghi chi phí thực hiện khi công trường xác nhận nhận hàng; quyết toán chỉ ghi chênh lệch | Chủ sản phẩm | Core | Approved | BAD-P04 |
| BAD-022 (P05) | 21/12/2026 | Chênh lệch giá hóa đơn của phần hàng còn tồn điều chỉnh giá trị tồn kho; chỉ phần đã xuất vào chi phí | Chủ sản phẩm | Core | Approved | BAD-P05 |
| BAD-023 (P06) | 21/12/2026 | Giữ chỗ tồn một phần không tự bổ sung; báo người lập khi có hàng nhập kho cấp | Chủ sản phẩm | Configurable | Approved | BAD-P06 |
| BAD-024 (P07) | 21/12/2026 | Không sửa bút toán lãi vay đã ghi 811; kế toán điều chỉnh thủ công theo báo cáo rà soát | Chủ sản phẩm | Core | Approved (không cần mã mới) | BAD-P07 |
| BAD-025 (P08) | 21/12/2026 | Đối chiếu nghiệm thu với CĐT định giá theo BOQ của hợp đồng doanh thu | Chủ sản phẩm | Core | Approved | BAD-P08 |

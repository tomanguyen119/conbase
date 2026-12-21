# Quyết định đã duyệt / đã triển khai

Theo mẫu BUSINESS ARCHITECTURE DECISION (rút gọn: mỗi mục ghi đủ 12 phần, phần dài dẫn sang changelog có bằng chứng).
Danh sách đầy đủ và trạng thái: `decision-log.md`.

---

## BAD-001 – Điều kiện hoàn thành / đóng dự án (Q1)
- **Question:** Q1 (khảo sát H-08, M-09). **Responsible:** Agent 02 (Dự án). **Affected:** Dự án, Nghiệm thu, Thanh toán, Chất lượng, Quyết toán chi phí.
1. **Vấn đề:** dự án chuyển Hoàn thành / Đóng khi còn chứng từ mở → nghiệm thu, thanh toán phát sinh sau khi đóng.
2. **Thực tế:** đóng dự án là bước cuối sau khi đã nghiệm thu, thanh toán, khắc phục lỗi và quyết toán. Dự án tạm dừng (ON_HOLD) vẫn phải hoàn tất các hồ sơ đã lập trước khi dừng.
3. **Quyết định:** chặn COMPLETED / CLOSED khi còn nghiệm thu, hồ sơ thanh toán, NCR, quyết toán mở; ON_HOLD cho trình / duyệt nghiệm thu lập trước khi dừng.
4. **Logic:** kiểm tra khi đổi trạng thái; lỗi `PROJECT_HAS_OPEN_ITEMS` kèm danh sách (tối đa 20 mỗi loại + tổng số).
5. **Workflow:** đổi trạng thái dự án → kiểm mục mở → cho / chặn.
6. **Data flow:** đọc trạng thái chứng từ nguồn; không lưu bản sao.
7. **Cross-module:** Nghiệm thu, Hồ sơ thanh toán, NCR, Quyết toán chi phí WBS.
8. **Customization:** Core.
9. **Implementation:** `Projects.cs` (ProjectHasOpenItemsException), không migration.
10. **Test:** `ProjectOpenItemsDetailTests`, test Đợt 1 D1-03.
11. **Acceptance:** không đóng được khi còn mục mở; thông báo nêu rõ chứng từ.
12. **Status:** Verified (Đợt 1, cả hai chế độ SQL).

## BAD-002 – Nghiệm thu vượt khối lượng hiện trường (Q2)
1–3. Nghiệm thu vượt KL hiện trường đã xác nhận làm thanh toán vượt thực tế. Thực tế: KL nghiệm thu ≤ KL thực hiện được xác nhận, trừ trường hợp có căn cứ. **Quyết định:** chặn mặc định; theo dự án cho phép vượt khi có lý do + người duyệt thứ hai khác người lập.
4. `OverSiteRule` BLOCK / SECOND_APPROVER trong chính sách dự án; lý do bắt buộc. 7. Hiện trường, Nghiệm thu, Thanh toán. 8. **Configurable** (theo dự án), mặc định Core-an toàn. 9. V102. 10. test D1-02, W2-05. 12. **Verified.**

## BAD-003 – QC đạt có điều kiện / không đạt (Q3)
1–3. Hàng FAIL vẫn xuất kho được. Thực tế: vật liệu không đạt phải cách ly / trả lại; đạt có điều kiện được dùng theo điều kiện ghi nhận. **Quyết định:** CONDITIONAL xuất được, ghi điều kiện; FAIL khóa tồn (QcHoldQuantity), chỉ chuyển kho cách ly hoặc trả NCC.
7. Kho, Chất lượng, Mua sắm. 8. **Core.** 9. V105. 10. `InventoryQcConditionTests`. 12. **Verified.**

## BAD-004 – Nợ gốc vay, thuế không là chi phí dự án (Q4)
3. Chỉ lãi vay được phân bổ theo chính sách. 7. Tiền, Chi phí dự án, Kế toán. 8. **Core.** 10. test D1-05; rà soát dữ liệu cũ `database/checks/W2_loan_tax_allocations_review.sql`. 12. **Verified.**

## BAD-005 – Không điền sẵn tỷ lệ chi phí (Q5)
3. Bỏ 6,5 / 5,5 / 8%; bắt buộc mẫu tổng hợp kinh phí doanh nghiệp khai báo (`ESTIMATE_CALC_TEMPLATE_REQUIRED`). 8. **Core** (không ghi cứng giá trị pháp lý). 10. D1-08, `Dot2FinanceEstimateTests`. 12. **Verified.**

## BAD-006 – Giá ghi giảm khi trả vật tư từ công trường (Q6)
3. Theo giá của lần xuất gốc. 8. **Core.** 10. D1-06. 12. **Verified.**

## BAD-016 – EAC khi có quyết toán đơn hàng (giải quyết xung đột C-001)
1. Hai bản sửa độc lập (D1-04 tách cam kết mở theo nhóm, D1-05 thêm dòng PO_SETTLEMENT) cộng lại làm EAC trừ hai lần: thực tế 8,9 tr thay vì 9,2 tr.
3. PO_SETTLEMENT thuộc cùng nhóm cam kết `P:` với dòng PO; cam kết mở = max(cam kết − thực hiện, 0) khi cam kết dương, min(…, 0) khi âm.
9. `CostControlRepository.CommitmentPools`, `CostControl.OpenCommitments`. 10. `CostControlEacTests` (unit + integration), `ProcurementCostIntegrityTests` (FAIL 8,9 tr → PASS 9,2 tr). 12. **Verified.**

## BAD-017 – Chi phí thiết bị vào dự án đã đóng / hủy
- **Question:** AQ-07-01. **Responsible:** Agent 07.
3. Chi phí thiết bị nhập tay bị chặn (`PROJECT_NOT_OPEN`) khi dự án CLOSED / CANCELLED; COMPLETED, ON_HOLD vẫn nhận chi phí đến muộn. Thu hồi máy không bị chặn (xem R-005); vấn đề gốc chuyển sang BAD-P01.
10. `EquipmentCostChainTests.Operating_cost_is_refused_on_a_closed_or_cancelled_project_but_allowed_on_a_completed_one`. 12. **Implemented** (chờ chạy toàn bộ bộ test).

## BAD-007…BAD-011 (D2-1…D2-5)
Đã triển khai theo mặc định an toàn trong Đợt 2, chi tiết trong `docs/conbase-audit/changelog/W2-01…W2-07.md`. Chủ sản phẩm xác nhận ngày 21/12/2026 (BAD-P09) – trạng thái **Implemented**, chuyển Verified sau khi toàn bộ bộ test Đợt 2 PASS ở cả hai chế độ.

## BAD-018…BAD-025 (P01…P08)
Đã duyệt 21/12/2026. Phân tích và phương án so sánh: `pending-decisions.md` (BAD-P01…P08). Triển khai ở đợt sửa "Đợt 2b"; mỗi mục cập nhật trạng thái khi có test FAIL → PASS.

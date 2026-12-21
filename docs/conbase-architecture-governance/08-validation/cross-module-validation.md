# Kiểm tra tính nhất quán liên phân hệ

Danh sách kiểm tra Agent 11 chạy sau mỗi đợt triển khai trước khi xác nhận "Verified". Mỗi mục phải có bằng chứng (test tự động hoặc kết quả mô phỏng), không dựa vào xem mã.

| # | Bất biến | Cách kiểm | Kết quả gần nhất |
|---|---|---|---|
| V-01 | Mỗi dòng chứng từ nguồn chỉ ghi sổ chi phí một lần cho mỗi giai đoạn | Unique index sổ chi phí dự án (`SchemaGuardTests`) + test trùng chi phí (W2-01 D3) | PASS (Đợt 1; Đợt 2 đang chạy toàn bộ) |
| V-02 | Tổng chi phí theo WBS = tổng chi phí dự án (không lọt dòng chưa phân bổ ngoài báo cáo) | `PurchaseCostLedgerTests` (W2-03), báo cáo phân bổ | PASS (nhánh W2-03) |
| V-03 | EAC không trừ / cộng hai lần cam kết | `CostControlEacTests`, `ProcurementCostIntegrityTests` | PASS (Đợt 1) |
| V-04 | KL nghiệm thu ≤ HĐ + VO; vượt KL hiện trường theo chính sách dự án | test D1-02, `AcceptanceQualityLinkTests` | PASS |
| V-05 | Không thanh toán hai lần; người xác nhận chi khác người lập | `Subcontract_acceptance_to_claim_to_payment_cannot_pay_twice_and_only_a_second_user_confirms_cash_out` | PASS |
| V-06 | Tồn kho không âm, hàng FAIL không xuất được | `InventoryQcConditionTests`, CHECK CSDL | PASS |
| V-07 | Dự án đóng / hủy không nhận chi phí mới (nhân công, thiết bị) | `LaborCostGateTests`, `EquipmentCostChainTests` | PASS (test riêng); toàn bộ bộ test Đợt 2 đang chạy |
| V-08 | Dự toán đã bị thay thế không làm nguồn cho ngân sách mới | `Dot2FinanceEstimateTests` | PASS (nhánh W2-07) |
| V-09 | TenantId / CompanyId lấy từ danh tính, không từ client | `BusinessTests.Company_header_for_foreign_company_is_rejected`, test bảo mật | PASS |
| V-10 | Chạy được trên SQL Server 2014 | Toàn bộ bộ test với `CONBASE_TEST_SQLCOMPAT=legacy` | Đợt 1: 1283/1283 PASS; Đợt 2: đang chạy |
| V-11 | Luồng 10 dự án chạy hết các chặng | `node sim/run.cjs all all` trên CSDL mới | **PASS (21/12/2026, mã sau Đợt 2b/3/4/5, CSDL mới, chế độ SQL 2014 legacy):** 10/10 dự án chạy hết 10 chặng. Lần chạy đầu 7/10 dừng ở dự toán do lỗi script mô phỏng (các dự án song song cùng tạo mẫu tổng hợp kinh phí) – đã sửa script, không phải lỗi sản phẩm. Các bước phụ bị từ chối (không làm dừng chặng): (a) QS không có `tnd.package.manage` để trình giá, KD/admin mô phỏng không có `prj.project.create` – như các lần trước, thuộc phân quyền vai trò mẫu; (b) 5 lần `EQUIPMENT_RENTAL_DUPLICATE` – quy tắc mới W2-01 chặn nhập tay chi phí thuê trùng ngày đã tính đơn giá ngày, đúng thiết kế, script cần cập nhật; (c) `ESG_FACTOR_OVERLAP`, `TAX_PERIOD_OVERLAP` – các dự án song song cùng tạo dữ liệu cấp công ty, lỗi script. Chưa chạy lại sau Đợt 7. |

Khi một mục FAIL: không đánh dấu đợt hoàn thành, ghi vào `../07-conflicts/agent-conflicts.md` nếu do hai thay đổi chồng nhau, hoặc mở câu hỏi mới ở `../05-agent-questions/`.

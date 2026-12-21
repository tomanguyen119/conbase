# Kiểm thử tính linh hoạt (Master Prompt Agent 11 – mục XVI)

Đánh giá dựa trên test tự động có trong `tests/Conbase.Tests` và mô phỏng `sim/` (10 dự án, 20 nhân viên). "Có" chỉ ghi khi có test chạy được; "Một phần" ghi rõ phần thiếu; "Chưa" là khoảng trống cần bổ sung.

| # | Tình huống | Đánh giá | Bằng chứng | Còn thiếu / việc cần làm |
|---|---|---|---|---|
| 1 | Tổng thầu quản lý 50 dự án đồng thời | Một phần | Mô phỏng 10 dự án 20 tỷ – 2.000 tỷ (`sim/run.cjs`); test hiệu năng dữ liệu lớn dự toán (20.000 định mức) | Chưa có kịch bản 50 dự án; cần chạy mô phỏng mở rộng và đo thời gian các báo cáo danh mục dự án |
| 2 | Nhà thầu phụ chỉ quản lý nhân công và khối lượng | Một phần | D6-04: tổ đội / chấm công duyệt qua wf, nhật ký lấy nhân lực từ chấm công, chi phí khoán tùy chọn (`SiteCrewSubcontractTests.Crew_attendance_*`) | Cần cấu hình loại hình + tắt phân hệ (Đợt 5, `05_ENTERPRISE_BUSINESS_CONFIGURATION.md`) rồi kiểm luồng nhân công → khối lượng → nghiệm thu không phụ thuộc kho / mua sắm |
| 3 | Doanh nghiệp MEP có quy trình nghiệm thu riêng | Một phần | Quy trình duyệt theo loại chứng từ + công ty / dự án + điều kiện (`WorkflowDesignTests`, `BusinessTests.Workflow_definition_is_versioned`) | Chưa có test quy trình nghiệm thu riêng theo loại công trình (điều kiện theo loại công trình chưa có – xem `03-business-rules/business-rule-engine.md`) |
| 4 | Hạ tầng quản lý khối lượng theo tuyến và lý trình | Chưa | Không có cột / thực thể lý trình trong migrations | Cần thiết kế: lý trình là thuộc tính của WBS / dòng khối lượng (Đợt 6) |
| 5 | Dân dụng quản lý theo căn hộ / block | Một phần | WBS tới 10 cấp có thể biểu diễn block / tầng / căn | Chưa có test và chưa có báo cáo tổng hợp theo cấp WBS dạng block |
| 6 | Công nghiệp quản lý nhiều gói thầu | Một phần | Gói thầu → RFQ thầu phụ → hợp đồng + VO (`ProcurementTests.Work_package_to_subcontract_rfq_to_contract_with_variation_keeps_contract_value_and_ledger_in_step`); D6-04: thầu phụ – lệnh giao việc → khối lượng báo cáo theo HĐ thầu phụ → nghiệm thu không vượt KL đã xác nhận của chính HĐ (`SiteCrewSubcontractTests.Scenario6_work_order_then_quantity_by_subcontract_then_acceptance_not_exceeding_the_contract_site_quantity`, chạy thường + `CONBASE_TEST_SQLCOMPAT=legacy`) | Chưa có test báo cáo chi phí / tiến độ tổng hợp theo gói thầu |
| 7 | Tập đoàn nhiều công ty dùng chung hệ thống | Một phần | Cô lập công ty (`BusinessTests.Company_header_for_foreign_company_is_rejected`, test kiểm toán theo công ty, số chứng từ theo công ty V096) | Chưa có hợp nhất / giao dịch nội bộ (Đợt 7, `07_GROUP_CONSOLIDATION.md`) |
| 8 | Hai dự án có quy trình phê duyệt khác nhau | Có | `wf.WorkflowDefinition` theo dự án + độ ưu tiên; `WorkflowDesignTests` | – |
| 9 | Dự án thay đổi ngân sách trong khi thi công | Có | `CostControlTests.Budget_comes_from_an_approved_estimate_or_excel_with_monthly_phasing_copied_to_the_next_version`; ngân sách theo phiên bản | Ngân sách REVISED sao chép từ ngân sách hiện hành không bị kiểm dự toán nguồn (W2-07, rủi ro ghi nhận) |
| 10 | Hợp đồng đổi giá trị nhưng giữ lịch sử | Có | VO chỉ ghi chênh lệch (`ProcurementTests.A_variation_on_a_contract_line_keeps_the_contract_price_so_the_lines_always_add_up_to_the_current_value`); phân bổ hợp đồng theo phiên bản (`Contract_split_is_versioned_inherited_by_acceptances_and_never_changes_the_ledger_totals`) | – |
| 11 | Phát sinh khối lượng ngoài hợp đồng | Có | `A_variation_item_of_the_project_boq_not_yet_on_the_contract_becomes_a_contract_line_that_can_be_accepted`; `Accepted_quantity_can_never_exceed_contract_plus_variation` | – |
| 12 | Nhiều nhà thầu phụ cùng thi công một hạng mục | Một phần | `CostControlEacTests.Subcontract_committed_unallocated_and_accepted_on_a_wbs_counts_once_in_the_eac` (một thầu phụ) | Chưa có test hai thầu phụ cùng WBS: tổng cam kết / nghiệm thu / EAC không cộng trùng |
| 13 | Đổi quy trình phê duyệt không ảnh hưởng chứng từ cũ | Có | `WorkflowDesignTests.Existing_definitions_behave_as_before_and_running_requests_keep_their_version` | – |
| 14 | Vật tư nhập kho chưa dùng hết | Có | Nhập kho không ghi chi phí; chi phí khi xuất; trả về theo giá xuất gốc (Q6, D1-06); `ProcurementCostIntegrityTests` | Chênh lệch giá của phần còn tồn vẫn vào chi phí (BAD-P05) |
| 15 | Một giao dịch phân bổ chi phí cho nhiều WBS | Có | `CostLineSpreadTests.A_line_split_overrides_the_document_split_for_that_line_only_and_groups_receive_no_cost`; W2-03 quyết toán đơn kế thừa phân bổ | – |

## Việc tiếp theo
- Viết test cho #12 (hai thầu phụ cùng WBS) và #6 (báo cáo theo gói thầu) – không cần quyết định nghiệp vụ, đưa vào Đợt 6.
- #2, #4, #7 phụ thuộc thiết kế Đợt 5, 6, 7.
- Sau mỗi đợt, cập nhật bảng này với kết quả chạy thật.

# 17 – Test case Đợt 1

Mỗi lỗi của Đợt 1 có ít nhất một test tích hợp chạy qua API thật trên CSDL SQL Server riêng cho mỗi lượt (không dùng dữ liệu mẫu cố định, không giả lập API).
Bảng test case chi tiết (điều kiện, bước, kết quả mong đợi, trạng thái trước/sau sửa) nằm trong `changelog/D1-xx.md` của từng nhóm; tài liệu này là chỉ mục theo lớp test.
Cách chạy: `dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~<Lớp>"`; chế độ SQL 2014: thêm biến môi trường `CONBASE_TEST_SQLCOMPAT=legacy`.

## D1-01 – xem `changelog/D1-01.md`

**`tests/Conbase.Tests/Integration/ProjectLifecycleGuardTests.cs`** (mới, 3 test)

- `Cancelling_a_project_withdraws_its_pending_activation_and_it_cannot_be_reactivated`
- `Approving_activation_of_a_project_no_longer_in_planning_is_refused`
- `Project_cannot_be_completed_or_closed_while_documents_are_open`

## D1-02 – xem `changelog/D1-02.md`

**`tests/Conbase.Tests/Integration/AcceptanceGuardTests.cs`** (mới, 3 test)

- `H08_existing_acceptance_can_be_edited_submitted_and_approved_on_hold_but_none_is_created_and_closed_projects_are_refused`
- `M07_internal_acceptances_are_rechecked_against_the_boq_at_submit_and_at_approval`
- `M08_acceptance_is_capped_by_the_verified_site_quantity_unless_overridden_with_a_reason_and_a_second_approver`

## D1-03 – xem `changelog/D1-03.md`

**`tests/Conbase.Tests/Integration/ProgressGuardTests.cs`** (mới, 5 test)

- `M10_stopped_wbs_branch_is_not_weighted_in_project_progress`
- `M11_progress_entry_refuses_a_boq_item_of_another_wbs_item`
- `Bug07_deleted_draft_does_not_block_children_or_deleting_the_wbs_item`
- `Bug08_progress_of_a_project_that_is_not_open_cannot_be_verified`
- `Bug10_zero_percent_report_does_not_set_actual_start`

**`tests/Conbase.Tests/Integration/EquipmentCostTests.cs`** (mới, 3 test)

- `M20_daily_rate_is_charged_to_the_project_once_per_period_and_on_return`
- `Bug07_future_assignment_is_planned_and_does_not_lock_the_equipment`
- `M04_equipment_cost_respects_the_settlement_gate`

## D1-04 – xem `changelog/D1-04.md`

**`tests/Conbase.Tests/Integration/CostControlEacTests.cs`** (mới, 3 test)

- `Subcontract_committed_unallocated_and_accepted_on_a_wbs_counts_once_in_the_eac`
- `Order_committed_on_one_wbs_and_issued_to_another_counts_once_in_the_eac`
- `Block_rule_checks_contract_and_variation_commitments_on_the_cost_code_of_their_split`

**`tests/Conbase.Tests/Unit/CostControlEacTests.cs`** (mới, 5 test)

- `Contract_committed_without_wbs_and_accepted_on_a_wbs_is_counted_once`
- `Cost_beyond_the_commitment_and_cost_of_other_sources_add_up`
- `Open_commitment_is_spread_on_the_cells_of_the_pool_by_their_commitment_and_adds_up_exactly`
- `Budget_remaining_and_cpi_never_go_below_incurred_plus_open_commitment`
- `Commitment_lands_on_the_cost_code_of_its_line_split_document_split_or_contract_split`

**`tests/Conbase.Tests/Integration/BudgetFromEstimateTests.cs`** (mới, 1 test)

- `Analysed_items_are_split_by_element_onto_the_mapped_cost_codes_and_overhead_can_be_a_budget_line`

**`tests/Conbase.Tests/Unit/BudgetFromEstimateTests.cs`** (mới, 2 test)

- `Analysed_parts_take_the_code_of_their_element_and_other_lines_keep_theirs`
- `Estimates_without_an_element_split_behave_as_before`

**`tests/Conbase.Tests/Integration/CostAcceptanceTests.cs`** (bổ sung assertion vào test có sẵn, 2 test)

- `Material_is_committed_at_the_order_and_incurred_once_at_the_issue_on_its_wbs_in_its_own_project`
- `Labour_is_split_after_import_and_several_contracts_add_up_on_one_wbs_with_an_audit_trail`

## D1-05 – xem `changelog/D1-05.md`

**`tests/Conbase.Tests/Integration/ProcurementCostIntegrityTests.cs`** (mới, 3 test)

- `H06_non_po_invoice_of_goods_received_by_manual_receipt_is_not_costed_twice`
- `M02_M06_settlement_relieves_the_unreceived_commitment_and_brings_the_discount_into_incurred_cost`
- `M03_cash_for_order_invoices_never_exceeds_the_goods_received`

## D1-06 – xem `changelog/D1-06.md`

**`tests/Conbase.Tests/Integration/InventoryQcTests.cs`** (mới, 3 test)

- `Failed_qc_stock_cannot_be_issued_or_transferred_except_to_quarantine_or_back_to_the_supplier`
- `Conditional_qc_is_issuable_and_kept_as_its_own_status`
- `Receipt_waiting_for_inspection_stays_issuable_and_a_later_fail_holds_only_what_is_left`

**`tests/Conbase.Tests/Integration/SiteReturnCostTests.cs`** (mới, 2 test)

- `Return_from_site_is_valued_at_the_original_issue_cost`
- `Return_without_issue_history_keeps_the_previous_rule`

**`tests/Conbase.Tests/Integration/InventoryConcurrencyTests.cs`** (mới, 3 test)

- `Two_parallel_issues_of_the_last_stock_post_only_one`
- `Parallel_issues_without_serials_cannot_both_take_the_unserialised_units`
- `Pending_count_freezes_only_the_materials_with_differences`

## D1-07 – xem `changelog/D1-07.md`

**`tests/Conbase.Tests/Integration/EstimateImportTests.cs`** (mới, 1 test)

- `Formula_results_with_many_decimals_are_rounded_with_a_warning_and_only_invalid_rows_are_refused`

**`tests/Conbase.Tests/Integration/EstimateVersionTests.cs`** (mới, 3 test)

- `New_estimate_of_the_same_scope_gets_the_next_version_and_its_approval_supersedes_the_previous_one`
- `Estimate_made_while_the_boq_changes_underneath_is_a_409_conflict_not_a_500`
- `Export_shows_the_status_label_of_the_estimate`

## D1-08 – xem `changelog/D1-08.md`

**`tests/Conbase.Tests/Integration/UnitPriceAnalysisGuardTests.cs`** (mới, 5 test)

- `Norm_unit_multiplier_is_read_and_incompatible_units_have_no_factor`
- `Norm_per_100m3_is_converted_to_the_line_unit_and_incompatible_units_are_blocked`
- `Norm_consumption_is_read_on_the_server_and_component_types_must_match_the_resource`
- `Draft_norm_sets_and_price_sets_out_of_period_or_archived_are_not_used`
- `Hand_priced_labour_lines_feed_NC_and_template_estimates_show_overhead_profit_and_vat`

**`tests/Conbase.Tests/Integration/EstimateAnalysisTests.cs`** (bổ sung assertion vào test có sẵn, 2 test)

- `Analysis_from_a_norm_priced_by_price_books_locks_the_sheet_price_and_reprices_with_a_preview`
- `Templates_have_no_rate_of_their_own_and_estimates_keep_the_former_numbers`

**`tests/Conbase.Tests/Integration/EstimateReportTests.cs`** (bổ sung assertion vào test có sẵn, 2 test)

- `The_estimate_keeps_a_snapshot_whose_direct_cost_lines_add_up_to_the_boq_and_whose_resources_are_summarised`
- `Exports_are_made_on_the_server_from_the_snapshot_logged_with_their_checksum_and_refused_when_the_snapshot_was_altered`

## D1-09 – xem `changelog/D1-09.md`

**`tests/Conbase.Tests/Integration/CashVoucherIntegrityTests.cs`** (mới, 5 test)

- `M17_foreign_currency_voucher_takes_the_currency_minor_units_and_vnd_stays_whole`
- `M18_same_idempotency_key_returns_the_first_voucher_and_moves_the_money_once`
- `M18_same_idempotency_key_returns_the_first_expense_request_and_payment_order`
- `M05_loan_principal_and_tax_are_never_project_cost_but_loan_interest_is`
- `M04_salary_voucher_and_hronline_labour_of_one_project_and_period_need_an_explicit_choice`

**`tests/Conbase.Tests/Integration/CashAllocationCountTests.cs`** (bổ sung assertion vào test có sẵn, 2 test)

- `Bank_fees_and_interest_are_charged_to_projects_and_reversed_on_reallocation_or_cancel`
- `A_cash_count_records_the_difference_and_one_voucher_settles_it`

## D1-10 – xem `changelog/D1-10.md`

**`tests/Conbase.Tests/Integration/AuditScopeTests.cs`** (mới, 6 test)

- `Audit_rows_of_a_project_carry_the_project_id`
- `A_company_scoped_auditor_sees_only_their_company_and_never_tenant_level_rows`
- `A_project_scoped_auditor_sees_only_rows_of_their_project`
- `A_tenant_scoped_auditor_and_the_tenant_admin_see_every_row_of_the_tenant`
- `The_director_template_no_longer_grants_the_audit_log`
- `A_new_tenant_director_role_has_no_audit_permission`

**`tests/Conbase.Tests/Integration/NumberingDateTests.cs`** (mới, 1 test)

- `A_document_dated_last_year_gets_a_number_of_last_year_and_its_own_counter`

**`tests/Conbase.Tests/Integration/CrmTenderSyncTests.cs`** (mới, 4 test)

- `Won_or_lost_cannot_be_set_by_hand_while_the_linked_tender_is_running`
- `Without_a_running_tender_the_stage_can_still_be_closed_by_hand`
- `A_tender_result_that_contradicts_a_closed_opportunity_is_recorded_as_a_conflict_not_skipped`
- `A_tender_result_equal_to_the_closed_opportunity_is_not_a_conflict`

**`tests/Conbase.Tests/Integration/OutboxClaimTests.cs`** (mới, 1 test)

- `Two_dispatchers_never_claim_the_same_message`

## Web (Vitest)

- `web/src/__tests__/cashVoucherIntegrity.test.tsx` (mới) – D1-09: số lẻ theo loại tiền, khóa gửi trùng.
- `web/src/__tests__/estimateCalcDialog.test.tsx` (mới) – D1-08: hộp thoại lập dự toán không điền sẵn tỷ lệ, bắt buộc mẫu.
- `web/src/__tests__/estimateAnalysis.test.ts`, `cashCounts.test.ts` – cập nhật theo hành vi mới (bỏ assertion tỷ lệ mặc định).

## Kết quả

Xem mục "Kết quả kiểm thử" trong `19_IMPLEMENTATION_CHANGELOG.md`.

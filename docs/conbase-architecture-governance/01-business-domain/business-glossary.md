# Business Glossary – thuật ngữ chung cho mọi Agent

Quy ước: cột "Mã trong hệ thống" là bảng/cột/hằng số **đang có**; "chưa có" nghĩa là hệ thống chưa lưu khái niệm đó riêng.
Cột "Không được nhầm với" là ranh giới bắt buộc; vi phạm hoặc rủi ro tìm thấy trong mã ghi ở `04-data-governance/concept-separation-findings.md`.
Định nghĩa pháp lý (ví dụ phân loại dự toán, quyết toán theo quy định nhà nước) **cần xác minh căn cứ** – thuật ngữ ở đây là định nghĩa nghiệp vụ trong ConBase.

## 1. Sổ chi phí: giai đoạn ghi sổ và khái niệm kiểm soát chi phí

`fin.ProjectLedger.Stage` chỉ có 3 giá trị (CHECK `V002__tables.sql:3030`); hằng số `Domain/Commercial.cs:187-191`.

| Thuật ngữ | English | Mã | Định nghĩa trong ConBase | Không được nhầm với |
|---|---|---|---|---|
| Cam kết | Commitment / Committed cost | `Stage = COMMITTED` | Giá trị đã ràng buộc với bên thứ ba bằng chứng từ được duyệt: PO, HĐ chi phí (không phải HĐ nguyên tắc), VO, điều chỉnh khi quyết toán HĐ/PO. **Trước VAT** (`Purchasing/Ledger.cs:9`). Cộng dồn, không có trạng thái "còn mở" lưu sẵn – phần còn mở do Cost Control tính (`CostControl.cs:9-17`) | Thực tế; ngân sách; giá trị HĐ doanh thu (Category REVENUE) |
| Thực tế / thực hiện | Actual / Incurred cost | `Stage = INCURRED` | Chi phí đã phát sinh theo chứng từ thực hiện: xuất kho, nghiệm thu HĐ chi phí, nhân công, thiết bị, hóa đơn trực tiếp, phiếu chi phí, khấu hao. Trước VAT (trừ ngoại lệ phiếu chi khác – xem findings F-08) | "Phát sinh" theo nghĩa VO; đã chi; phải trả |
| Đã chi / đã thu | Settled (cash) | `Stage = SETTLED` | Tiền thực trả/thu đã xác nhận (lệnh chi CONFIRMED, phiếu thu, phiếu chi khác). **Gồm VAT, sau giữ lại** (`Ledger.cs:10`). Là tiền, không phải chi phí | Quyết toán HĐ (`SourceType = SETTLEMENT`); quyết toán chi phí (`fin.CostSettlement`); chi phí thực tế |
| Ngân sách | Budget | `fin.Budget`, `fin.BudgetLine` (WBS × CBS), `fin.BudgetLinePeriod` | Hạn mức chi phí được duyệt (workflow BUDGET), một bản hiện hành (`IsCurrent`, V003:1478) | Dự toán; giá trị HĐ; `prj.Project.BudgetAmount` (bản sao – xem SSOT) |
| Dự báo / ETC / EAC | Forecast / Estimate to complete / at completion | `fin.CostForecast` (ETC theo CBS, WBS – V065); EAC tính trong `CostControl.cs:145-162` theo FORECAST/COMMITTED/BUDGET_REMAINING/CPI | Ước tính chi phí đến khi hoàn thành; không phải sổ | Cam kết; ngân sách |
| Quyết toán chi phí (WBS/dự án) | Cost settlement | `fin.CostSettlement(+Line)` (V067) | Chốt số chi phí của một hạng mục WBS hoặc cả dự án; sau khi duyệt, cổng `WBS_SETTLED` chặn chi phí mới (`CostAllocation.cs:454-480`) | Stage SETTLED; quyết toán HĐ |

Ánh xạ khung quản trị Budget / Commitment / Actual / Forecast / Settlement ↔ ConBase:

| Khung | ConBase | Ghi chú |
|---|---|---|
| Budget | `fin.BudgetLine` của ngân sách hiện hành | Không phải `ProjectLedger` |
| Commitment | Ledger `COMMITTED` | |
| Actual | Ledger `INCURRED` | Accrued / recognized (trích trước, giá vốn ghi nhận) **chưa có** stage riêng (`discovery/D` B5, B6) |
| Forecast | `fin.CostForecast` + EAC tính | |
| Settlement (chốt chi phí) | `fin.CostSettlement` | **Khác** Stage `SETTLED` (= tiền) |
| Paid | Ledger `SETTLED` | |

## 2. Dự toán – Ngân sách – Hợp đồng

| Thuật ngữ | English | Mã | Định nghĩa | Không được nhầm với |
|---|---|---|---|---|
| Dự toán | Cost estimate | `est.Estimate` (`EstimateType` TENDER/BUDGET/REVISED, `VersionNo`, Status … SUPERSEDED) | Tính toán chi phí dự kiến từ BOQ × đơn giá / phân tích định mức | **Ngân sách** (dự toán là căn cứ; ngân sách là hạn mức được duyệt, có thể lập từ dự toán qua `fin.Budget.EstimateId`) |
| Dự toán ban đầu | Original estimate | `est.Estimate` có `VersionNo = 1` của phạm vi BOQ | Phiên bản đầu | Dự toán dự thầu (TENDER) chỉ khi đúng loại |
| Dự toán được duyệt | Approved estimate | `est.Estimate.Status = APPROVED` | Bản duyệt qua workflow; bản cũ chuyển SUPERSEDED (V106, `changelog/D1-07.md`) | Ngân sách đã duyệt |
| Dự toán điều chỉnh | Revised estimate | `EstimateType = REVISED` hoặc phiên bản mới | Loại chứng từ `ESTIMATE_ADJUSTMENT` có hằng số (`Constants.cs:85`) nhưng **chưa có** handler (findings F-13) | VO |
| Ngân sách ban đầu / điều chỉnh | Original / revised budget | `fin.Budget.BudgetType` ORIGINAL/REVISED, `VersionNo` | Ngân sách điều chỉnh là phiên bản mới, không sửa bản cũ | Dự toán điều chỉnh |
| Giá trị hợp đồng | Contract value | `ctr.Contract.OriginalValue`, `ApprovedVariationValue`, `CurrentValue` (cột tính) | Giá trị ký với đối tác + VO đã duyệt | **Ngân sách** (HĐ chi phí có thể thấp/cao hơn ngân sách); **giá trị thi công**; `prj.Project.ContractValue` (bản sao) |
| Giá trị HĐ doanh thu / chi phí | Revenue / cost contract value | `ctr.Contract.Direction` REVENUE/COST | | |
| Phát sinh hợp đồng (VO) được duyệt | Approved variation | `ctr.Variation.Status = APPROVED`, `ApprovedAmount` (= ProposedAmount khi duyệt, `ContractRepository.cs:430`) | Chỉ phần chênh được cộng vào HĐ và ghi COMMITTED (`Contracts.cs:697-700`) | **Phát sinh thi công**; Stage INCURRED (UI gọi là "Phát sinh" – F-06) |
| Phát sinh thi công / hiện trường | Site change / field variation | **chưa có** thực thể có khối lượng/giá trị; gần nhất: `ops.FieldIssue` (không có số tiền), `ctr.Claim` (`ClaimedAmount`, `AwardedAmount`) | Công việc ngoài phạm vi HĐ phát sinh tại hiện trường, chưa thành VO | VO được duyệt (chỉ VO mới làm đổi giá trị HĐ) |
| Khiếu nại HĐ | Contract claim | `ctr.Claim` (V011:238) | Yêu cầu thời gian/chi phí theo HĐ; AwardedAmount không tự vào giá trị HĐ (F-09) | VO |
| Giữ lại bảo hành | Retention | `ctr.Contract.RetentionPercent`, `acp.PaymentClaim.RetentionAmount`, payable `RETENTION_RELEASE` | | Khấu trừ (`Deductions`) |
| Tạm ứng | Advance payment | `fin.Payable/Receivable.SourceType = ADVANCE`; thu hồi `acp.PaymentClaim.AdvanceRecovery` | Tiền trả trước theo điều khoản HĐ; khi chi chỉ ghi **SETTLED**, không ghi INCURRED (`Payments.cs:501`) | **Chi phí** |

## 3. Khối lượng và giá trị theo chuỗi thực hiện → nghiệm thu → thanh toán → quyết toán

| Thuật ngữ | English | Mã | Định nghĩa | Không được nhầm với |
|---|---|---|---|---|
| Khối lượng thực hiện (hiện trường) | Executed / site quantity | `ops.ProgressEntry.Quantity` (Status VERIFIED) | Khối lượng hiện trường báo cáo và được người thứ hai xác nhận | **KL nghiệm thu** |
| Giá trị thực hiện / thi công | Executed (earned) value | Không lưu; tính ở `GET /api/acceptances/progress-reconciliation/{projectId}` (`changelog/W2-05.md:74`) và EV = ngân sách × % WBS (`CostControl.cs:55`) | Giá trị công việc đã làm | **Giá trị HĐ**; giá trị nghiệm thu |
| Khối lượng nghiệm thu | Accepted quantity | `acp.AcceptanceLine.CurrentQuantity` (lũy kế `CumulativeQuantity`); `ctr.ContractLine.AcceptedQuantity` | KL hai bên ký biên bản, duyệt qua workflow ACCEPTANCE | **KL thanh toán** |
| Giá trị nghiệm thu | Accepted value | `acp.AcceptanceLine.Amount`, `acp.Acceptance.TotalAmount` | Ghi INCURRED (cost/revenue theo chiều HĐ) khi duyệt (`Acceptance.cs:772-790`) | Giá trị thanh toán |
| Giá trị đề nghị / xác nhận thanh toán | Claimed / certified amount | `acp.PaymentClaim.GrossAmount` (= Σ nghiệm thu đã duyệt), `NetAmount`, `CertifiedAmount` (≤ NetAmount – `Claims.cs:210`) | Số được thanh toán của kỳ sau thu hồi tạm ứng, giữ lại, khấu trừ, cộng VAT | KL nghiệm thu (thanh toán không lưu theo khối lượng) |
| Giá trị quyết toán HĐ | Final account value | `acp.FinalSettlement.AcceptedValue`, `FinalValue` | Ghi COMMITTED điều chỉnh = AcceptedValue − CurrentValue (`Claims.cs:501-504`) | Quyết toán chi phí WBS; stage SETTLED |
| Hoàn thành công việc | Work / task completion | `prj.WbsItem.ProgressPercent` = 100, `ActualEnd`; `prj.ProjectTask` trạng thái | Kết quả thi công | **Hoàn thành nghiệm thu** (không có cờ "đã nghiệm thu" trên WBS; xem F-11) |
| Hoàn thành nghiệm thu | Acceptance completion | Suy ra: Σ `ContractLine.AcceptedQuantity` = `ContractQuantity + VariationQuantity` | | Hoàn thành công việc |

## 4. Mua sắm – Kho – Công nợ – Tiền

| Thuật ngữ | English | Mã | Định nghĩa | Không được nhầm với |
|---|---|---|---|---|
| Nhập kho | Goods receipt | `inv.StockDocument.DocType = RECEIPT`, `TRANSFER_IN` | Tăng tồn; **không** ghi chi phí dự án (không thuộc `StockDocType.ProjectCharging`, `Operations.cs:28`) | **Đã sử dụng** |
| Xuất kho cho dự án | Issue to project | `DocType = ISSUE` (+ RETURN_FROM_SITE, DAMAGE, ADJUSTMENT) | Ghi INCURRED theo giá bình quân (`Inventory.cs:711-716`) | **Toàn bộ chi phí khi vật tư còn tồn tại công trường** (F-07) |
| Tồn kho công trường | Site stock | `inv.Warehouse.WarehouseType = SITE` gắn `ProjectId` | Hàng đã chuyển ra công trường nhưng còn trong kho công trình – chưa phải chi phí | Hàng đã xuất |
| Phải trả | Payable | `fin.Payable.Amount`, `PaidAmount`, `OpenAmount` | Nghĩa vụ trả tiền đã ghi nhận (hóa đơn, hồ sơ thanh toán, tạm ứng, phiếu chi phí, hoàn giữ lại) | **Đã chi** (SETTLED) |
| Phải thu | Receivable | `fin.Receivable` | | Doanh thu đã thu |
| Lệnh chi | Payment order | `pay.PaymentOrder` (CONFIRMED → SETTLED) | | Kế hoạch chi `pay.PaymentPlanLine` |
| Mã chi phí (CBS) | Cost code / CBS | `est.CostCode` (tenant-wide, `CostElement`) | Trục "loại chi phí" | WBS (trục "phạm vi công việc") |
| WBS | Work breakdown structure | `prj.WbsItem` | Trục phạm vi công việc theo dự án | BOQ (danh mục khối lượng định giá) |

## 5. Trùng tên cần tránh

| Từ | Các nghĩa đang dùng trong ConBase | Quy ước bắt buộc |
|---|---|---|
| "Phát sinh" | (1) Stage INCURRED – nhãn UI `ledgerStage.INCURRED = 'Phát sinh'` (`web/src/utils/labels.ts:237`); (2) VO – "Phát sinh hợp đồng" (`web/src/layouts/navigation.ts:165`) | INCURRED = **"Thực hiện / chi phí thực tế"**; "Phát sinh" chỉ dùng cho VO / thay đổi phạm vi |
| "Quyết toán" / "Settlement" | (1) Stage SETTLED = tiền; (2) `SourceType SETTLEMENT` = quyết toán HĐ (`acp.FinalSettlement`); (3) `fin.CostSettlement` = quyết toán chi phí WBS; (4) `PO_SETTLEMENT` = quyết toán đơn hàng | SETTLED = **"Đã chi/Đã thu"**; luôn ghi kèm đối tượng: quyết toán HĐ / chi phí / đơn hàng |
| "Ngân sách" | `fin.Budget` và `prj.Project.BudgetAmount` | Chỉ `fin.Budget` hiện hành là ngân sách; `BudgetAmount` là số hiển thị |
| "Giá trị hợp đồng" | `ctr.Contract.CurrentValue` và `prj.Project.ContractValue` | Chỉ `ctr.Contract` là nguồn |
